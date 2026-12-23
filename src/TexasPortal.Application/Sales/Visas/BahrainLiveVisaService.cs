using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.EntityFrameworkCore;
using TexasPortal.Application.Persistence;
using TexasPortal.Application.Sales.Queries;
using TexasPortal.Contracts.Sales.Visas;
using TexasPortal.Domain.Entities;

namespace TexasPortal.Application.Sales.Visas;

public sealed class BahrainLiveVisaConcurrencyGate
{
    public SemaphoreSlim Gate { get; }

    public BahrainLiveVisaConcurrencyGate(int maxConcurrent = 1)
    {
        var bounded = Math.Clamp(maxConcurrent, 1, 4);
        Gate = new SemaphoreSlim(bounded, bounded);
    }
}

/// <summary>
/// Strictly read-only on-demand Bahrain live government eVisa enquiry service.
/// Never writes to any ERP table, never updates LastPortalCheckedAtUtc/GovernmentStatus/ProcessingStatus,
/// and never logs or forwards raw passport numbers or DOBs to Gemma.
/// </summary>
public sealed partial class BahrainLiveVisaService : IBahrainLiveVisaService
{
    [GeneratedRegex(@"^\d{1,10}$")]
    private static partial Regex DigitsOnlyAppNoRegex();

    [GeneratedRegex(@"^[A-Z0-9]{4,15}$")]
    private static partial Regex AlphaNumPassportRegex();

    private readonly ISalesVisaReadOnlyDbContext _db;
    private readonly IVisaSelfServiceService _selfService;
    private readonly IVisaCheckerHttpClient _checkerClient;
    private readonly IAgentsApiClient _agentsApiClient;
    private readonly IOperationalVisaAssistantClient? _aiClient;
    private readonly LiveVisaCheckerSettings _settings;
    private readonly BahrainLiveVisaConcurrencyGate _concurrencyGate;

    public BahrainLiveVisaService(
        ISalesVisaReadOnlyDbContext db,
        IVisaSelfServiceService selfService,
        IVisaCheckerHttpClient checkerClient,
        IAgentsApiClient agentsApiClient,
        LiveVisaCheckerSettings? settings = null,
        BahrainLiveVisaConcurrencyGate? concurrencyGate = null,
        IOperationalVisaAssistantClient? aiClient = null)
    {
        _db = db;
        _selfService = selfService;
        _checkerClient = checkerClient;
        _agentsApiClient = agentsApiClient;
        _settings = settings ?? new LiveVisaCheckerSettings();
        _concurrencyGate = concurrencyGate ?? new BahrainLiveVisaConcurrencyGate(_settings.MaxConcurrentChecks);
        _aiClient = aiClient;
    }

    public async Task<LiveVisaStatusResponse?> CheckLiveStatusAsync(
        long salesmanUserId,
        long applicationId,
        long? applicantId = null,
        Func<LiveVisaProgressStepDto, Task>? onProgress = null,
        CancellationToken ct = default)
    {
        var steps = new List<LiveVisaProgressStepDto>();
        async Task EmitStepAsync(string step, string status = "Completed")
        {
            var dto = new LiveVisaProgressStepDto(step, status, DateTime.UtcNow);
            steps.Add(dto);
            if (onProgress != null)
            {
                await onProgress(dto);
            }
        }

        // 1. Read-only ERP lookup + ownership validation (server-side salesmanUserId)
        var app = await _db.SalesVisaApplications
            .AsNoTracking()
            .Include(x => x.Applicants)
            .FirstOrDefaultAsync(x => x.Id == applicationId, ct);

        if (app == null)
        {
            return null;
        }

        if (app.UserId != salesmanUserId)
        {
            throw new UnauthorizedAccessException($"Salesman {salesmanUserId} does not own visa application #{applicationId}.");
        }

        await EmitStepAsync("Retrieving applicant details");

        var erpSummary = await _selfService.GetStatusSummaryAsync(salesmanUserId, applicationId, ct);
        var existingErpProc = app.ProcessingStatus ?? "pending";
        var existingErpGov = erpSummary?.GovernmentStatus ?? "Unknown";

        // 2. Destination provider validation (Bahrain eVisa only)
        var countryName = erpSummary?.DestinationCountry;
        if (string.IsNullOrWhiteSpace(countryName) && app.CountryId > 0)
        {
            try
            {
                var countries = await _agentsApiClient.GetVisaCountriesAsync(ct);
                countryName = countries.FirstOrDefault(c => c.Id == app.CountryId)?.Name;
            }
            catch
            {
                // Non-fatal; check VisaPackName fallback below
            }
        }

        bool isBahrainSupported = (!string.IsNullOrWhiteSpace(countryName) &&
                                   countryName.Contains("Bahrain", StringComparison.OrdinalIgnoreCase)) ||
                                  (string.IsNullOrWhiteSpace(countryName) &&
                                   !string.IsNullOrWhiteSpace(app.VisaPackName) &&
                                   app.VisaPackName.Contains("Bahrain", StringComparison.OrdinalIgnoreCase));

        if (!string.IsNullOrWhiteSpace(countryName) && !countryName.Contains("Bahrain", StringComparison.OrdinalIgnoreCase))
        {
            return BuildLocalFailure(
                app, null, existingErpProc, existingErpGov, "MissingApplicantData", "UNSUPPORTED_COUNTRY",
                $"Live status checking is only supported for Bahrain eVisa applications (this booking is for '{countryName}').",
                steps);
        }

        // 3. Applicant selection & membership check
        var orderedApplicants = app.Applicants.OrderBy(a => a.Id).ToList();
        if (orderedApplicants.Count == 0)
        {
            return BuildLocalFailure(
                app, null, existingErpProc, existingErpGov, "MissingApplicantData", "NO_APPLICANTS",
                "No applicant records are attached to this visa application.",
                steps);
        }

        SalesVisaApplicant? targetApplicant;
        if (applicantId.HasValue)
        {
            targetApplicant = orderedApplicants.FirstOrDefault(a => a.Id == applicantId.Value);
            if (targetApplicant == null)
            {
                return BuildLocalFailure(
                    app, null, existingErpProc, existingErpGov, "IdentityMismatch", "APPLICANT_NOT_IN_APPLICATION",
                    $"Applicant #{applicantId.Value} does not belong to visa application {app.DocumentNumber}.",
                    steps);
            }
        }
        else if (orderedApplicants.Count == 1)
        {
            targetApplicant = orderedApplicants[0];
        }
        else
        {
            return BuildLocalFailure(
                app, null, existingErpProc, existingErpGov, "MissingApplicantData", "MULTIPLE_APPLICANTS",
                "This application has multiple applicants. Please select a specific applicant before running a live government check.",
                steps);
        }

        // 4. Required enquiry field validation (before hitting external portal)
        var cleanPassport = (targetApplicant.PassportNo ?? string.Empty).Trim().ToUpperInvariant();
        if (string.IsNullOrWhiteSpace(cleanPassport) || !AlphaNumPassportRegex().IsMatch(cleanPassport))
        {
            return BuildLocalFailure(
                app, targetApplicant, existingErpProc, existingErpGov, "MissingApplicantData", "MISSING_OR_INVALID_PASSPORT",
                "A valid alphanumeric passport number (4–15 characters) is required for Bahrain eVisa enquiry.",
                steps);
        }

        if (string.IsNullOrWhiteSpace(targetApplicant.Nationality))
        {
            return BuildLocalFailure(
                app, targetApplicant, existingErpProc, existingErpGov, "MissingApplicantData", "MISSING_NATIONALITY",
                "Applicant nationality is missing and required for Bahrain eVisa enquiry.",
                steps);
        }

        if (!targetApplicant.Dob.HasValue)
        {
            return BuildLocalFailure(
                app, targetApplicant, existingErpProc, existingErpGov, "MissingApplicantData", "MISSING_DOB",
                "Applicant date of birth is missing and required for Bahrain eVisa enquiry.",
                steps);
        }

        var govAppNo = !string.IsNullOrWhiteSpace(targetApplicant.VisaAppId)
            ? targetApplicant.VisaAppId.Trim()
            : (targetApplicant.GovtFeeReference ?? string.Empty).Trim();

        if (string.IsNullOrWhiteSpace(govAppNo) || !DigitsOnlyAppNoRegex().IsMatch(govAppNo))
        {
            return BuildLocalFailure(
                app, targetApplicant, existingErpProc, existingErpGov, "InvalidApplicationReference", "INVALID_GOV_APP_NO",
                "A numeric Bahrain government application reference (digits only, up to 10 digits) is missing or invalid.",
                steps);
        }

        if (!isBahrainSupported)
        {
            // Fallback guard when CountryId master resolution failed & pack name doesn't mention Bahrain
            return BuildLocalFailure(
                app, targetApplicant, existingErpProc, existingErpGov, "MissingApplicantData", "COUNTRY_UNVERIFIED",
                "Destination country could not be verified as Bahrain for automated enquiry.",
                steps);
        }

        // 5. Respect safe-disabled master switch before launching external browser check
        if (!_settings.Enabled)
        {
            await EmitStepAsync("Awaiting verification if required");
            return new LiveVisaStatusResponse(
                Success: false,
                ApplicationId: app.Id,
                ApplicantId: targetApplicant.Id,
                DocumentNumber: app.DocumentNumber,
                ApplicantName: BuildApplicantName(targetApplicant),
                MaskedPassportNumber: VisaAssistantRedactorAndValidator.MaskPassport(cleanPassport),
                GovernmentApplicationNumber: govAppNo,
                ExistingErpProcessingStatus: existingErpProc,
                ExistingErpGovernmentStatus: existingErpGov,
                HasStatusDiscrepancy: false,
                LookupOutcome: "VerificationRequired",
                GovernmentStatus: null,
                GovernmentStatusText: null,
                Source: _settings.OfficialEnquiryUrl,
                CheckedAtUtc: DateTime.UtcNow,
                ProcessingDurationMs: 0,
                VerificationRequired: true,
                IdentityMatched: false,
                ErrorCode: "LIVE_CHECKER_DISABLED",
                UserFriendlyMessage: "Live automated portal checking is disabled in configuration. Open the official Bahrain eVisa enquiry page to check interactively.",
                AssistedPortalUrl: _settings.OfficialEnquiryUrl,
                AiInterpretationNote: null,
                ExecutedSteps: steps
            );
        }

        // 6. Execute live browser check via isolated Playwright microservice (single concurrency gate + cancellation)
        await EmitStepAsync("Connecting to government portal");
        await _concurrencyGate.Gate.WaitAsync(ct);
        try
        {
            await EmitStepAsync("Preparing enquiry");
            var gatewayResult = await _checkerClient.CheckLiveAsync(new VisaCheckerGatewayRequest(
                ApplicationReference: app.DocumentNumber,
                PassportNumber: cleanPassport,
                Nationality: targetApplicant.Nationality.Trim(),
                DateOfBirth: targetApplicant.Dob.Value,
                GovernmentApplicationNo: govAppNo,
                AllowAutomatedSubmission: _settings.AutomatedSubmissionEnabled
            ), ct);

            if (gatewayResult.VerificationRequired)
            {
                await EmitStepAsync("Awaiting verification if required");
            }
            else if (gatewayResult.Success)
            {
                await EmitStepAsync("Retrieving government response");
                await EmitStepAsync("Validating result");
                await EmitStepAsync("Completed");
            }

            // Never interpret failed lookup as rejection or invent outcomes
            string? aiNote = null;
            if (gatewayResult.LookupOutcome == "UnrecognizedResponse" &&
                !string.IsNullOrWhiteSpace(gatewayResult.GovernmentStatusText) &&
                _aiClient != null)
            {
                aiNote = await TryInterpretSanitizedStatusTextAsync(gatewayResult.GovernmentStatusText, ct);
            }

            bool discrepancy = gatewayResult.Success &&
                               !string.IsNullOrWhiteSpace(gatewayResult.GovernmentStatus) &&
                               HasDiscrepancy(gatewayResult.GovernmentStatus!, existingErpProc, existingErpGov);

            return new LiveVisaStatusResponse(
                Success: gatewayResult.Success,
                ApplicationId: app.Id,
                ApplicantId: targetApplicant.Id,
                DocumentNumber: app.DocumentNumber,
                ApplicantName: BuildApplicantName(targetApplicant),
                MaskedPassportNumber: VisaAssistantRedactorAndValidator.MaskPassport(cleanPassport),
                GovernmentApplicationNumber: govAppNo,
                ExistingErpProcessingStatus: existingErpProc,
                ExistingErpGovernmentStatus: existingErpGov,
                HasStatusDiscrepancy: discrepancy,
                LookupOutcome: gatewayResult.LookupOutcome,
                GovernmentStatus: gatewayResult.Success ? gatewayResult.GovernmentStatus : null,
                GovernmentStatusText: VisaAssistantRedactorAndValidator.RedactSensitiveText(gatewayResult.GovernmentStatusText),
                Source: gatewayResult.Source,
                CheckedAtUtc: gatewayResult.CheckedAtUtc,
                ProcessingDurationMs: gatewayResult.ProcessingDurationMs,
                VerificationRequired: gatewayResult.VerificationRequired,
                IdentityMatched: gatewayResult.IdentityMatched,
                ErrorCode: gatewayResult.ErrorCode,
                UserFriendlyMessage: gatewayResult.UserFriendlyMessage,
                AssistedPortalUrl: gatewayResult.OfficialEnquiryUrl ?? _settings.OfficialEnquiryUrl,
                AiInterpretationNote: aiNote,
                ExecutedSteps: steps
            );
        }
        finally
        {
            _concurrencyGate.Gate.Release();
        }
    }

    private async Task<string?> TryInterpretSanitizedStatusTextAsync(string statusText, CancellationToken ct)
    {
        try
        {
            // NEVER pass passport details, DOB, or raw HTML to Gemma — only the short redacted status phrase!
            var safeSnippet = VisaAssistantRedactorAndValidator.RedactSensitiveText(statusText);
            if (safeSnippet.Length > 200) safeSnippet = safeSnippet[..200];

            var resp = await _aiClient!.CompleteAssistantTurnAsync(
                "Explain this brief Bahrain visa portal status phrase in 1 plain sentence. Do not claim approval or rejection unless explicit. Do not fabricate dates.",
                new[] { new AssistantPromptMessage("user", safeSnippet) },
                expectJson: false,
                ct);

            if (resp.Success && !string.IsNullOrWhiteSpace(resp.Content))
            {
                return $"AI Suggestion (Non-Authoritative): {VisaAssistantRedactorAndValidator.RedactSensitiveText(resp.Content)}";
            }
        }
        catch
        {
            // Graceful degradation when Gemma is offline
        }
        return null;
    }

    private static bool HasDiscrepancy(string liveGovStatus, string erpProc, string erpGov)
    {
        var liveNorm = liveGovStatus.Trim().ToLowerInvariant();
        var procNorm = erpProc.Trim().ToLowerInvariant().Replace("_", " ");
        var govNorm = erpGov.Trim().ToLowerInvariant();

        if (liveNorm == "approved" && procNorm != "approved" && govNorm != "approved") return true;
        if (liveNorm == "rejected" && procNorm != "rejected" && govNorm != "rejected") return true;
        if (liveNorm is "under processing" or "under review" && procNorm is "approved" or "rejected") return true;
        return false;
    }

    private LiveVisaStatusResponse BuildLocalFailure(
        SalesVisaApplication app,
        SalesVisaApplicant? applicant,
        string existingErpProc,
        string existingErpGov,
        string outcome,
        string errorCode,
        string message,
        IReadOnlyList<LiveVisaProgressStepDto> steps) => new(
        Success: false,
        ApplicationId: app.Id,
        ApplicantId: applicant?.Id,
        DocumentNumber: app.DocumentNumber,
        ApplicantName: applicant != null ? BuildApplicantName(applicant) : $"Application #{app.Id}",
        MaskedPassportNumber: VisaAssistantRedactorAndValidator.MaskPassport(applicant?.PassportNo),
        GovernmentApplicationNumber: applicant != null
            ? (!string.IsNullOrWhiteSpace(applicant.VisaAppId) ? applicant.VisaAppId : applicant.GovtFeeReference)
            : null,
        ExistingErpProcessingStatus: existingErpProc,
        ExistingErpGovernmentStatus: existingErpGov,
        HasStatusDiscrepancy: false,
        LookupOutcome: outcome,
        GovernmentStatus: null,
        GovernmentStatusText: null,
        Source: _settings.OfficialEnquiryUrl,
        CheckedAtUtc: DateTime.UtcNow,
        ProcessingDurationMs: 0,
        VerificationRequired: false,
        IdentityMatched: false,
        ErrorCode: errorCode,
        UserFriendlyMessage: message,
        AssistedPortalUrl: _settings.OfficialEnquiryUrl,
        AiInterpretationNote: null,
        ExecutedSteps: steps
    );

    private static string BuildApplicantName(SalesVisaApplicant a)
    {
        var full = string.Join(" ", new[] { a.Prefix, a.FName, a.LName }.Where(s => !string.IsNullOrWhiteSpace(s)).Select(s => s!.Trim()));
        return string.IsNullOrWhiteSpace(full) ? $"Applicant #{a.Id}" : full;
    }
}
