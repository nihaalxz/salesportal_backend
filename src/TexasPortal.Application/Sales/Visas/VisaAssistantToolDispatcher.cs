using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.EntityFrameworkCore;
using TexasPortal.Application.Persistence;
using TexasPortal.Application.Sales.Queries;
using TexasPortal.Contracts.Sales.Visas;
using TexasPortal.Domain.Entities;

namespace TexasPortal.Application.Sales.Visas;

/// <summary>
/// Strictly allowlisted, zero-write tool dispatcher for the Sales Visa AI Assistant.
/// Enforces salesmanUserId ownership on every single query and never executes mutating actions.
/// </summary>
public sealed class VisaAssistantToolDispatcher : IVisaAssistantToolDispatcher
{
    public static readonly IReadOnlySet<string> SupportedToolNames = new HashSet<string>(StringComparer.Ordinal)
    {
        "SearchMyVisaApplications",
        "GetVisaStatus",
        "GetApplicantDetails",
        "GetVisaTimeline",
        "GetPendingVisas",
        "GetApprovedVisas",
        "GetRejectedVisas",
        "GetMissingDocuments",
        "GetLastOperatorCheck",
        "GetAssignedOperator",
        "GetVisaSubmissionDetails",
        "GenerateCustomerReply",
        "GetVisaStatistics",
        "GetAvailableVisaDocuments",
        "CheckLiveGovernmentVisaStatus"
    };

    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    private readonly ISalesVisaReadOnlyDbContext _db;
    private readonly IVisaSelfServiceService _selfService;
    private readonly IAgentsApiClient _agentsApiClient;
    private readonly IBahrainLiveVisaService? _liveVisaService;

    public VisaAssistantToolDispatcher(
        ISalesVisaReadOnlyDbContext db,
        IVisaSelfServiceService selfService,
        IAgentsApiClient agentsApiClient,
        IBahrainLiveVisaService? liveVisaService = null)
    {
        _db = db;
        _selfService = selfService;
        _agentsApiClient = agentsApiClient;
        _liveVisaService = liveVisaService;
    }

    public IReadOnlySet<string> AllowedTools => SupportedToolNames;

    public async Task<VisaAssistantToolResult> ExecuteToolAsync(
        long salesmanUserId,
        string toolName,
        JsonElement arguments,
        CancellationToken ct = default)
    {
        if (salesmanUserId <= 0)
        {
            return Failure(toolName, "Authenticated salesman identity is required.");
        }

        if (string.IsNullOrWhiteSpace(toolName) || !SupportedToolNames.Contains(toolName))
        {
            return Failure(toolName ?? string.Empty, $"Tool '{toolName}' is not on the read-only allowlist.");
        }

        try
        {
            return toolName switch
            {
                "SearchMyVisaApplications" => await SearchMyVisaApplicationsAsync(salesmanUserId, arguments, ct),
                "GetVisaStatus" => await GetVisaStatusAsync(salesmanUserId, arguments, ct),
                "GetApplicantDetails" => await GetApplicantDetailsAsync(salesmanUserId, arguments, ct),
                "GetVisaTimeline" => await GetVisaTimelineAsync(salesmanUserId, arguments, ct),
                "GetPendingVisas" => await GetPendingVisasAsync(salesmanUserId, arguments, ct),
                "GetApprovedVisas" => await GetApprovedVisasAsync(salesmanUserId, arguments, ct),
                "GetRejectedVisas" => await GetRejectedVisasAsync(salesmanUserId, arguments, ct),
                "GetMissingDocuments" => await GetMissingDocumentsAsync(salesmanUserId, arguments, ct),
                "GetLastOperatorCheck" => await GetLastOperatorCheckAsync(salesmanUserId, arguments, ct),
                "GetAssignedOperator" => await GetAssignedOperatorAsync(salesmanUserId, arguments, ct),
                "GetVisaSubmissionDetails" => await GetVisaSubmissionDetailsAsync(salesmanUserId, arguments, ct),
                "GenerateCustomerReply" => await GenerateCustomerReplyAsync(salesmanUserId, arguments, ct),
                "GetVisaStatistics" => await GetVisaStatisticsAsync(salesmanUserId, ct),
                "GetAvailableVisaDocuments" => await GetAvailableVisaDocumentsAsync(salesmanUserId, arguments, ct),
                "CheckLiveGovernmentVisaStatus" => await CheckLiveGovernmentVisaStatusAsync(salesmanUserId, arguments, ct),
                _ => Failure(toolName, $"Tool '{toolName}' is not allowed.")
            };
        }
        catch (UnauthorizedAccessException)
        {
            return Failure(toolName, "Access denied: application belongs to another salesman.");
        }
    }

    private async Task<VisaAssistantToolResult> SearchMyVisaApplicationsAsync(long salesmanUserId, JsonElement args, CancellationToken ct)
    {
        var query = GetStringArg(args, "query") ?? GetStringArg(args, "search") ?? string.Empty;
        var pageSize = ClampPageSize(GetIntArg(args, "pageSize", 10));
        var term = query.Trim().ToLowerInvariant();

        var q = _db.SalesVisaApplications
            .AsNoTracking()
            .Include(v => v.Head)
            .Include(v => v.Applicants)
            .Where(v => v.UserId == salesmanUserId);

        if (!string.IsNullOrWhiteSpace(term))
        {
            q = q.Where(v =>
                v.DocumentNumber.ToLower().Contains(term) ||
                (v.VisaPackName != null && v.VisaPackName.ToLower().Contains(term)) ||
                (v.Head != null && ((v.Head.FirstName + " " + v.Head.LastName).ToLower().Contains(term))) ||
                v.Applicants.Any(a =>
                    ((a.FName ?? "") + " " + (a.LName ?? "")).ToLower().Contains(term) ||
                    (a.VisaAppId != null && a.VisaAppId.ToLower().Contains(term)) ||
                    (a.GovtFeeReference != null && a.GovtFeeReference.ToLower().Contains(term))));
        }

        var matches = await q
            .OrderByDescending(v => v.CreatedAt ?? DateTime.MinValue)
            .Take(pageSize)
            .ToListAsync(ct);

        if (matches.Count == 0)
        {
            var emptySummary = string.IsNullOrWhiteSpace(query)
                ? "No visa applications found for your account."
                : $"No visa applications matching '{VisaAssistantRedactorAndValidator.RedactSensitiveText(query)}' were found in your account.";
            return Success("SearchMyVisaApplications", emptySummary, new { matches = Array.Empty<object>() }, Array.Empty<VisaAssistantCardDto>());
        }

        var cards = await BuildCardsWithBatchOpsAsync(salesmanUserId, matches, ct);

        if (matches.Count > 1 && !string.IsNullOrWhiteSpace(term))
        {
            var clarifications = cards.Select(c => new VisaAssistantClarificationOptionDto(
                c.ApplicationId, c.DocumentNumber, c.ApplicantName, c.ProcessingStatus, c.DestinationCountry)).ToList();

            var clarifyText = $"Found {matches.Count} visa applications matching '{VisaAssistantRedactorAndValidator.RedactSensitiveText(query)}'. Please select which application you mean.";
            return new VisaAssistantToolResult(
                true, "SearchMyVisaApplications", clarifyText,
                JsonSerializer.Serialize(new { ambiguous = true, count = cards.Count, applications = clarifications }, JsonOptions),
                cards, clarifications, null, null, cards.Any(c => c.OperationsReachable), Array.Empty<string>());
        }

        var msg = cards.Count == 1
            ? FormatSingleSummaryText(cards[0])
            : $"Found {cards.Count} visa applications.";
        return Success("SearchMyVisaApplications", msg, new { cards }, cards, cards.Any(c => c.OperationsReachable));
    }

    private async Task<VisaAssistantToolResult> GetVisaStatusAsync(long salesmanUserId, JsonElement args, CancellationToken ct)
    {
        var appId = GetLongArg(args, "applicationId");
        if (!appId.HasValue) return Failure("GetVisaStatus", "applicationId is required.");

        var summary = await _selfService.GetStatusSummaryAsync(salesmanUserId, appId.Value, ct);
        if (summary == null) return Failure("GetVisaStatus", $"Visa application #{appId} was not found.");

        var card = ToCard(summary);
        return Success("GetVisaStatus", FormatSingleSummaryText(card), new { card }, new[] { card }, summary.OperationsReachable,
            summary.FreshnessNotice != null ? new[] { summary.FreshnessNotice } : null);
    }

    private async Task<VisaAssistantToolResult> GetApplicantDetailsAsync(long salesmanUserId, JsonElement args, CancellationToken ct)
    {
        var appId = GetLongArg(args, "applicationId");
        if (!appId.HasValue) return Failure("GetApplicantDetails", "applicationId is required.");

        var app = await _db.SalesVisaApplications
            .AsNoTracking()
            .Include(v => v.Applicants)
            .FirstOrDefaultAsync(v => v.Id == appId.Value, ct);

        if (app == null) return Failure("GetApplicantDetails", $"Visa application #{appId} was not found.");
        if (app.UserId != salesmanUserId) throw new UnauthorizedAccessException();

        var summary = await _selfService.GetStatusSummaryAsync(salesmanUserId, appId.Value, ct);
        var card = summary != null ? ToCard(summary) : await BuildFallbackCardAsync(app, ct);

        var applicantsRedacted = app.Applicants.OrderBy(a => a.Id).Select(a =>
        {
            var statusInfo = summary?.Applicants.FirstOrDefault(x => x.ApplicantId == a.Id);
            return new
            {
                a.Id,
                FullName = BuildApplicantFullName(a),
                a.Nationality,
                HasDobOnFile = a.Dob.HasValue,
                MaskedPassport = VisaAssistantRedactorAndValidator.MaskPassport(a.PassportNo),
                HasPassportCopy = !string.IsNullOrWhiteSpace(a.PassportCopy),
                GovtApplicationNo = !string.IsNullOrWhiteSpace(a.VisaAppId) ? a.VisaAppId : a.GovtFeeReference,
                GovernmentStatus = statusInfo?.GovernmentStatus ?? card.GovernmentStatus,
                StatusFreshness = statusInfo?.StatusFreshness ?? card.StatusFreshness,
                MissingDocuments = statusInfo?.MissingDocuments ?? Array.Empty<string>()
            };
        }).ToList();

        var lines = applicantsRedacted.Select(a =>
            $"- {a.FullName} ({a.Nationality ?? "Nationality unknown"}): Passport {a.MaskedPassport}, Govt Ref: {a.GovtApplicationNo ?? "None"}, Govt Status: {a.GovernmentStatus} [{VisaAssistantRedactorAndValidator.ToFreshnessLabel(a.StatusFreshness)}]");
        var text = $"Applicants for {card.DocumentNumber}:\n{string.Join("\n", lines)}";

        return Success("GetApplicantDetails", text, new { card.DocumentNumber, applicants = applicantsRedacted }, new[] { card }, card.OperationsReachable);
    }

    private async Task<VisaAssistantToolResult> GetVisaTimelineAsync(long salesmanUserId, JsonElement args, CancellationToken ct)
    {
        var appId = GetLongArg(args, "applicationId");
        if (!appId.HasValue) return Failure("GetVisaTimeline", "applicationId is required.");

        var pageSize = ClampPageSize(GetIntArg(args, "pageSize", 10));
        var summary = await _selfService.GetStatusSummaryAsync(salesmanUserId, appId.Value, ct);
        if (summary == null) return Failure("GetVisaTimeline", $"Visa application #{appId} was not found.");

        var history = await _selfService.GetStatusHistoryAsync(salesmanUserId, appId.Value, 1, pageSize, ct);
        var entries = history?.Items ?? Array.Empty<VisaTimelineEntryDto>();
        var card = ToCard(summary);

        var lines = entries.Select(e =>
            $"- {BahrainTimeHelper.ToBahrainTime(e.TimestampUtc):yyyy-MM-dd HH:mm} (BH): {e.Status} [{e.VerificationStatus} / {e.SourceType}]");
        var text = entries.Count == 0
            ? $"No timeline events recorded for {summary.ApplicationReference}."
            : $"Timeline for {summary.ApplicationReference} (latest {entries.Count}):\n{string.Join("\n", lines)}";

        return Success("GetVisaTimeline", text, new { applicationReference = summary.ApplicationReference, timeline = entries }, new[] { card }, summary.OperationsReachable);
    }

    private async Task<VisaAssistantToolResult> GetPendingVisasAsync(long salesmanUserId, JsonElement args, CancellationToken ct)
    {
        var minDays = Math.Max(0, GetIntArg(args, "minPendingDays", 0));
        var pageSize = ClampPageSize(GetIntArg(args, "pageSize", 15));
        var nowUtc = DateTime.UtcNow;

        var rows = await _db.SalesVisaApplications
            .AsNoTracking()
            .Include(v => v.Head)
            .Include(v => v.Applicants)
            .Where(v => v.UserId == salesmanUserId)
            .OrderBy(v => v.CreatedAt ?? DateTime.MaxValue)
            .ToListAsync(ct);

        var pending = rows.Where(v =>
        {
            var proc = NormalizeStatus(v.ProcessingStatus);
            if (proc is "approved" or "printed" or "rejected" or "cancelled" or "deal cancelled") return false;
            if (minDays > 0)
            {
                var created = v.CreatedAt ?? nowUtc;
                return BahrainTimeHelper.PendingCalendarDaysBahrain(created, nowUtc) >= minDays;
            }
            return true;
        }).ToList();

        var totalPending = pending.Count;
        var sliced = pending.Take(pageSize).ToList();
        var cards = sliced.Count > 0
            ? await BuildCardsWithBatchOpsAsync(salesmanUserId, sliced, ct)
            : Array.Empty<VisaAssistantCardDto>();

        var qualifier = minDays > 0 ? $" pending for at least {minDays} days (Bahrain local calendar)" : " currently pending";
        var text = totalPending == 0
            ? $"You have 0 visa applications{qualifier}."
            : $"You have {totalPending} visa application(s){qualifier} (showing {cards.Count}).";

        return Success("GetPendingVisas", text, new { totalMatching = totalPending, minPendingDays = minDays, applications = cards }, cards, cards.Any(c => c.OperationsReachable));
    }

    private async Task<VisaAssistantToolResult> GetApprovedVisasAsync(long salesmanUserId, JsonElement args, CancellationToken ct)
    {
        var todayOnly = GetBoolArg(args, "todayOnly", false);
        var pageSize = ClampPageSize(GetIntArg(args, "pageSize", 15));
        var bahrainToday = BahrainTimeHelper.TodayDateBahrain();

        var rows = await _db.SalesVisaApplications
            .AsNoTracking()
            .Include(v => v.Head)
            .Include(v => v.Applicants)
            .Where(v => v.UserId == salesmanUserId && (v.ProcessingStatus.ToLower() == "approved" || v.ProcessingStatus.ToLower() == "printed"))
            .OrderByDescending(v => v.UpdatedAt ?? v.CreatedAt ?? DateTime.MinValue)
            .ToListAsync(ct);

        if (todayOnly)
        {
            rows = rows.Where(v =>
            {
                var ts = v.UpdatedAt ?? v.CreatedAt;
                return ts.HasValue && BahrainTimeHelper.ToBahrainTime(ts.Value).Date == bahrainToday;
            }).ToList();
        }

        var totalApproved = rows.Count;
        var sliced = rows.Take(pageSize).ToList();
        var cards = sliced.Count > 0
            ? await BuildCardsWithBatchOpsAsync(salesmanUserId, sliced, ct)
            : Array.Empty<VisaAssistantCardDto>();

        var scopeText = todayOnly ? $"today ({bahrainToday:yyyy-MM-dd} Bahrain time)" : "in total";
        var text = totalApproved == 0
            ? $"No explicitly approved visa applications found {scopeText}."
            : $"Found {totalApproved} approved visa application(s) {scopeText} (showing {cards.Count}).";

        return Success("GetApprovedVisas", text, new { totalMatching = totalApproved, todayOnly, bahrainDate = bahrainToday, applications = cards }, cards, cards.Any(c => c.OperationsReachable));
    }

    private async Task<VisaAssistantToolResult> GetRejectedVisasAsync(long salesmanUserId, JsonElement args, CancellationToken ct)
    {
        var todayOnly = GetBoolArg(args, "todayOnly", false);
        var pageSize = ClampPageSize(GetIntArg(args, "pageSize", 15));
        var bahrainToday = BahrainTimeHelper.TodayDateBahrain();

        // Exclude "reject pending" — only explicitly finalized rejections
        var rows = await _db.SalesVisaApplications
            .AsNoTracking()
            .Include(v => v.Head)
            .Include(v => v.Applicants)
            .Where(v => v.UserId == salesmanUserId && v.ProcessingStatus.ToLower() == "rejected")
            .OrderByDescending(v => v.UpdatedAt ?? v.CreatedAt ?? DateTime.MinValue)
            .ToListAsync(ct);

        if (todayOnly)
        {
            rows = rows.Where(v =>
            {
                var ts = v.UpdatedAt ?? v.CreatedAt;
                return ts.HasValue && BahrainTimeHelper.ToBahrainTime(ts.Value).Date == bahrainToday;
            }).ToList();
        }

        var total = rows.Count;
        var sliced = rows.Take(pageSize).ToList();
        var cards = sliced.Count > 0
            ? await BuildCardsWithBatchOpsAsync(salesmanUserId, sliced, ct)
            : Array.Empty<VisaAssistantCardDto>();

        var scopeText = todayOnly ? $"today ({bahrainToday:yyyy-MM-dd} Bahrain time)" : "in total";
        var text = total == 0
            ? $"No finalized rejected visa applications found {scopeText}."
            : $"Found {total} rejected visa application(s) {scopeText} (showing {cards.Count}).";

        return Success("GetRejectedVisas", text, new { totalMatching = total, todayOnly, applications = cards }, cards, cards.Any(c => c.OperationsReachable));
    }

    private async Task<VisaAssistantToolResult> GetMissingDocumentsAsync(long salesmanUserId, JsonElement args, CancellationToken ct)
    {
        var appId = GetLongArg(args, "applicationId");
        if (appId.HasValue)
        {
            var summary = await _selfService.GetStatusSummaryAsync(salesmanUserId, appId.Value, ct);
            if (summary == null) return Failure("GetMissingDocuments", $"Visa application #{appId} was not found.");

            var card = ToCard(summary);
            var text = summary.MissingDocuments.Count == 0
                ? $"No missing documents flagged for {summary.ApplicationReference} ({summary.ApplicantName})."
                : $"Missing documents for {summary.ApplicationReference} ({summary.ApplicantName}):\n- {string.Join("\n- ", summary.MissingDocuments)}";
            return Success("GetMissingDocuments", text, new { card.DocumentNumber, card.MissingDocuments }, new[] { card }, summary.OperationsReachable);
        }

        var pageSize = ClampPageSize(GetIntArg(args, "pageSize", 15));
        var activeRows = await _db.SalesVisaApplications
            .AsNoTracking()
            .Include(v => v.Head)
            .Include(v => v.Applicants)
            .Where(v => v.UserId == salesmanUserId)
            .OrderByDescending(v => v.CreatedAt ?? DateTime.MinValue)
            .ToListAsync(ct);

        var withMissing = activeRows
            .Where(v =>
            {
                var proc = NormalizeStatus(v.ProcessingStatus);
                if (proc is "approved" or "printed" or "rejected" or "cancelled" or "deal cancelled") return false;
                if (!string.IsNullOrWhiteSpace(v.DocumentRequestNote)) return true;
                if (v.Applicants.Count == 0) return true;
                return v.Applicants.Any(a =>
                    string.IsNullOrWhiteSpace(a.PassportNo) ||
                    string.IsNullOrWhiteSpace(a.Nationality) ||
                    !a.Dob.HasValue ||
                    string.IsNullOrWhiteSpace(a.PassportCopy));
            })
            .ToList();

        var totalMissing = withMissing.Count;
        var sliced = withMissing.Take(pageSize).ToList();
        var cards = sliced.Count > 0
            ? await BuildCardsWithBatchOpsAsync(salesmanUserId, sliced, ct)
            : Array.Empty<VisaAssistantCardDto>();

        var msg = totalMissing == 0
            ? "All your active visa applications have required passport and applicant details on file."
            : $"Found {totalMissing} active application(s) with missing or requested documents (showing {cards.Count}).";

        return Success("GetMissingDocuments", msg, new { totalMatching = totalMissing, applications = cards }, cards, cards.Any(c => c.OperationsReachable));
    }

    private async Task<VisaAssistantToolResult> GetLastOperatorCheckAsync(long salesmanUserId, JsonElement args, CancellationToken ct)
    {
        var appId = GetLongArg(args, "applicationId");
        if (!appId.HasValue) return Failure("GetLastOperatorCheck", "applicationId is required.");

        var summary = await _selfService.GetStatusSummaryAsync(salesmanUserId, appId.Value, ct);
        if (summary == null) return Failure("GetLastOperatorCheck", $"Visa application #{appId} was not found.");

        var card = ToCard(summary);
        var portalCheckDisplay = summary.LastGovernmentPortalCheckUtc.HasValue
            ? $"{BahrainTimeHelper.ToBahrainTime(summary.LastGovernmentPortalCheckUtc.Value):yyyy-MM-dd HH:mm} (Bahrain time)"
            : "Not recorded";
        var verifiedDisplay = summary.LastVerifiedGovernmentStatusUtc.HasValue
            ? $"{BahrainTimeHelper.ToBahrainTime(summary.LastVerifiedGovernmentStatusUtc.Value):yyyy-MM-dd HH:mm} (Bahrain time)"
            : "Not verified yet";
        var opName = summary.AssignedOperatorDisplayName ?? "Unassigned";

        var text = $"For {summary.ApplicationReference} ({summary.ApplicantName}): Assigned operator is {opName}. Last recorded portal check timestamp: {portalCheckDisplay} (Note: a portal check timestamp alone does not prove government approval or processing). Last verified government status timestamp: {verifiedDisplay}. Freshness: {VisaAssistantRedactorAndValidator.ToFreshnessLabel(summary.StatusFreshness)}.";

        return Success("GetLastOperatorCheck", text, new
        {
            summary.ApplicationReference,
            AssignedOperator = opName,
            summary.LastGovernmentPortalCheckUtc,
            summary.LastVerifiedGovernmentStatusUtc,
            summary.StatusFreshness,
            summary.OperationsReachable
        }, new[] { card }, summary.OperationsReachable);
    }

    private async Task<VisaAssistantToolResult> GetAssignedOperatorAsync(long salesmanUserId, JsonElement args, CancellationToken ct)
    {
        var appId = GetLongArg(args, "applicationId");
        if (!appId.HasValue) return Failure("GetAssignedOperator", "applicationId is required.");

        var summary = await _selfService.GetStatusSummaryAsync(salesmanUserId, appId.Value, ct);
        if (summary == null) return Failure("GetAssignedOperator", $"Visa application #{appId} was not found.");

        var card = ToCard(summary);
        var text = !summary.OperationsReachable
            ? $"Operations portal is temporarily unavailable, so the assigned operator for {summary.ApplicationReference} cannot be retrieved right now."
            : string.IsNullOrWhiteSpace(summary.AssignedOperatorDisplayName)
                ? $"No operator is currently assigned to {summary.ApplicationReference} in Operations."
                : $"The assigned operator for {summary.ApplicationReference} ({summary.ApplicantName}) is {summary.AssignedOperatorDisplayName}.";

        return Success("GetAssignedOperator", text, new { summary.ApplicationReference, summary.AssignedOperatorDisplayName, summary.OperationsReachable }, new[] { card }, summary.OperationsReachable);
    }

    private async Task<VisaAssistantToolResult> GetVisaSubmissionDetailsAsync(long salesmanUserId, JsonElement args, CancellationToken ct)
    {
        var appId = GetLongArg(args, "applicationId");
        if (!appId.HasValue) return Failure("GetVisaSubmissionDetails", "applicationId is required.");

        var summary = await _selfService.GetStatusSummaryAsync(salesmanUserId, appId.Value, ct);
        if (summary == null) return Failure("GetVisaSubmissionDetails", $"Visa application #{appId} was not found.");

        var card = ToCard(summary);
        var normProc = NormalizeStatus(summary.ProcessingStatus);
        var normGov = NormalizeStatus(summary.GovernmentStatus);
        var isVerifiedGov = string.Equals(summary.StatusFreshness, "Verified", StringComparison.OrdinalIgnoreCase);
        var hasGovRef = !string.IsNullOrWhiteSpace(summary.GovernmentApplicationNumber);
        var isSubmitted = hasGovRef ||
                          normProc is "operator work complete" or "govt portal processing" or "approved" or "rejected" ||
                          (isVerifiedGov && normGov is "submitted" or "submitted to government" or "processing" or "under processing" or "approved" or "rejected");

        var text = isSubmitted
            ? $"Yes — {summary.ApplicationReference} ({summary.ApplicantName}) shows government submission evidence (Processing status: {summary.ProcessingStatus}, Govt Ref: {summary.GovernmentApplicationNumber ?? "Not listed"}, Govt Status: {summary.GovernmentStatus} [{VisaAssistantRedactorAndValidator.ToFreshnessLabel(summary.StatusFreshness)}])."
            : $"Not yet confirmed as submitted — {summary.ApplicationReference} ({summary.ApplicantName}) has Sales status '{summary.ProcessingStatus}' and no recorded government application reference yet.";

        return Success("GetVisaSubmissionDetails", text, new
        {
            summary.ApplicationReference,
            IsSubmitted = isSubmitted,
            summary.ProcessingStatus,
            summary.GovernmentApplicationNumber,
            summary.GovernmentStatus,
            summary.StatusFreshness,
            summary.SubmissionDateUtc
        }, new[] { card }, summary.OperationsReachable);
    }

    private async Task<VisaAssistantToolResult> GenerateCustomerReplyAsync(long salesmanUserId, JsonElement args, CancellationToken ct)
    {
        var appId = GetLongArg(args, "applicationId");
        if (!appId.HasValue) return Failure("GenerateCustomerReply", "applicationId is required.");

        var templateKey = GetStringArg(args, "templateKey");
        var reply = await _selfService.GetCustomerReplyAsync(salesmanUserId, appId.Value, templateKey, ct);
        if (reply == null) return Failure("GenerateCustomerReply", $"Visa application #{appId} was not found.");

        var summary = await _selfService.GetStatusSummaryAsync(salesmanUserId, appId.Value, ct);
        var cards = summary != null ? new[] { ToCard(summary) } : Array.Empty<VisaAssistantCardDto>();

        var text = $"Prepared a verified WhatsApp-ready reply for {reply.ApplicationReference} using template '{reply.TemplateLabel}' (never auto-sent).";
        return new VisaAssistantToolResult(
            true, "GenerateCustomerReply", text,
            JsonSerializer.Serialize(new { reply.ApplicationReference, reply.TemplateKey, reply.TemplateLabel, reply.StatusFreshness }, JsonOptions),
            cards, Array.Empty<VisaAssistantClarificationOptionDto>(), reply, null,
            summary?.OperationsReachable ?? false, Array.Empty<string>());
    }

    private async Task<VisaAssistantToolResult> GetVisaStatisticsAsync(long salesmanUserId, CancellationToken ct)
    {
        var nowUtc = DateTime.UtcNow;
        var bahrainToday = BahrainTimeHelper.TodayDateBahrain(nowUtc);

        var rows = await _db.SalesVisaApplications
            .AsNoTracking()
            .Include(v => v.Applicants)
            .Where(v => v.UserId == salesmanUserId)
            .ToListAsync(ct);

        int pending = 0, pendingOver5 = 0, awaitingDocs = 0, approvedTotal = 0, approvedToday = 0, rejectedTotal = 0, rejectPending = 0, withGovRef = 0;

        foreach (var v in rows)
        {
            var proc = NormalizeStatus(v.ProcessingStatus);
            if (proc is "approved" or "printed")
            {
                approvedTotal++;
                var ts = v.UpdatedAt ?? v.CreatedAt;
                if (ts.HasValue && BahrainTimeHelper.ToBahrainTime(ts.Value).Date == bahrainToday)
                    approvedToday++;
            }
            else if (proc == "rejected")
            {
                rejectedTotal++;
            }
            else if (proc is not ("cancelled" or "deal cancelled"))
            {
                pending++;
                if (proc == "reject pending") rejectPending++;
                if (v.CreatedAt.HasValue && BahrainTimeHelper.PendingCalendarDaysBahrain(v.CreatedAt.Value, nowUtc) > 5)
                    pendingOver5++;
                if (!string.IsNullOrWhiteSpace(v.DocumentRequestNote) ||
                    v.Applicants.Count == 0 ||
                    v.Applicants.Any(a => string.IsNullOrWhiteSpace(a.PassportNo) || string.IsNullOrWhiteSpace(a.PassportCopy)))
                    awaitingDocs++;
            }

            if (v.Applicants.Any(a => !string.IsNullOrWhiteSpace(a.VisaAppId) || !string.IsNullOrWhiteSpace(a.GovtFeeReference)))
                withGovRef++;
        }

        var stats = new VisaAssistantStatisticsDto(
            TotalVisas: rows.Count,
            PendingVisas: pending,
            PendingOverFiveDays: pendingOver5,
            AwaitingDocuments: awaitingDocs,
            ApprovedTotal: approvedTotal,
            ApprovedTodayBahrain: approvedToday,
            RejectedTotal: rejectedTotal,
            RejectPendingTotal: rejectPending,
            WithGovtReference: withGovRef,
            BahrainDate: bahrainToday);

        var text = $"Your visa portfolio summary (Bahrain date {bahrainToday:yyyy-MM-dd}): Total {stats.TotalVisas}, Pending {stats.PendingVisas} ({stats.PendingOverFiveDays} pending > 5 days, {stats.AwaitingDocuments} missing/requested docs), Approved {stats.ApprovedTotal} ({stats.ApprovedTodayBahrain} today), Rejected {stats.RejectedTotal}, Pending rejection confirmation {stats.RejectPendingTotal}.";
        return new VisaAssistantToolResult(
            true, "GetVisaStatistics", text,
            JsonSerializer.Serialize(stats, JsonOptions),
            Array.Empty<VisaAssistantCardDto>(), Array.Empty<VisaAssistantClarificationOptionDto>(), null, stats, true, Array.Empty<string>());
    }

    private async Task<VisaAssistantToolResult> GetAvailableVisaDocumentsAsync(long salesmanUserId, JsonElement args, CancellationToken ct)
    {
        var appId = GetLongArg(args, "applicationId");
        if (!appId.HasValue) return Failure("GetAvailableVisaDocuments", "applicationId is required.");

        var summary = await _selfService.GetStatusSummaryAsync(salesmanUserId, appId.Value, ct);
        if (summary == null) return Failure("GetAvailableVisaDocuments", $"Visa application #{appId} was not found.");

        var card = ToCard(summary);
        var hasDoc = !string.IsNullOrWhiteSpace(summary.AvailableApprovedVisaDocument);
        var text = hasDoc
            ? $"Approved visa document is available for {summary.ApplicationReference} ({summary.ApplicantName}). Use the Download Visa action on the card to open it."
            : $"No approved visa document has been uploaded yet for {summary.ApplicationReference} (current status: {summary.ProcessingStatus}).";

        return Success("GetAvailableVisaDocuments", text, new { summary.ApplicationReference, HasApprovedDocument = hasDoc }, new[] { card }, summary.OperationsReachable);
    }

    private async Task<VisaAssistantToolResult> CheckLiveGovernmentVisaStatusAsync(long salesmanUserId, JsonElement args, CancellationToken ct)
    {
        if (_liveVisaService == null)
        {
            return Failure("CheckLiveGovernmentVisaStatus", "Live government visa checker service is not configured.");
        }

        var appId = GetLongArg(args, "applicationId");
        if (!appId.HasValue) return Failure("CheckLiveGovernmentVisaStatus", "applicationId is required for a live government visa check.");

        var applicantId = GetLongArg(args, "applicantId");
        var live = await _liveVisaService.CheckLiveStatusAsync(salesmanUserId, appId.Value, applicantId, null, ct);
        if (live == null)
        {
            return Failure("CheckLiveGovernmentVisaStatus", $"Visa application #{appId} was not found.");
        }

        var summary = await _selfService.GetStatusSummaryAsync(salesmanUserId, appId.Value, ct);
        var cards = summary != null ? new[] { ToCard(summary) } : Array.Empty<VisaAssistantCardDto>();

        var livePart = live.Success
            ? $"Live Bahrain eVisa result ({live.LookupOutcome}): {live.GovernmentStatus} (Checked UTC: {live.CheckedAtUtc:yyyy-MM-dd HH:mm})."
            : $"Live Bahrain eVisa enquiry outcome ({live.LookupOutcome}): {live.UserFriendlyMessage}";
        var erpPart = $"Saved ERP record (unchanged): Sales='{live.ExistingErpProcessingStatus}', Operations='{live.ExistingErpGovernmentStatus}'.";
        var discrepancyNote = live.HasStatusDiscrepancy
            ? " NOTICE: Live government status differs from saved ERP status."
            : string.Empty;

        var fullText = $"{live.DocumentNumber} ({live.ApplicantName} — Passport {live.MaskedPassportNumber}): {livePart} {erpPart}{discrepancyNote}";

        // Strictly redacted JSON payload for Gemma (NEVER send raw passport numbers, DOB, or raw HTML!)
        var modelPayload = new
        {
            live.DocumentNumber,
            live.ApplicantName,
            live.MaskedPassportNumber,
            live.GovernmentApplicationNumber,
            live.ExistingErpProcessingStatus,
            live.ExistingErpGovernmentStatus,
            live.Success,
            live.LookupOutcome,
            LiveGovernmentStatus = live.GovernmentStatus,
            live.HasStatusDiscrepancy,
            live.VerificationRequired,
            live.CheckedAtUtc,
            live.Source,
            live.UserFriendlyMessage
        };

        var notices = new List<string>
        {
            "Live enquiry executed on demand; saved ERP database records were NOT modified."
        };
        if (!string.IsNullOrWhiteSpace(live.AiInterpretationNote))
        {
            notices.Add(live.AiInterpretationNote);
        }

        return new VisaAssistantToolResult(
            true,
            "CheckLiveGovernmentVisaStatus",
            fullText,
            JsonSerializer.Serialize(modelPayload, JsonOptions),
            cards,
            Array.Empty<VisaAssistantClarificationOptionDto>(),
            null,
            null,
            summary?.OperationsReachable ?? false,
            notices,
            null,
            live);
    }

    private async Task<IReadOnlyList<VisaAssistantCardDto>> BuildCardsWithBatchOpsAsync(
        long salesmanUserId,
        IReadOnlyList<SalesVisaApplication> apps,
        CancellationToken ct)
    {
        var batchIndicators = await _selfService.GetBatchStatusIndicatorsAsync(
            salesmanUserId, apps.Select(a => a.Id).ToList(), ct);
        var opsMap = batchIndicators.ToDictionary(b => b.ApplicationId);
        var countryMap = await ResolveCountryMapAsync(ct);

        var list = new List<VisaAssistantCardDto>(apps.Count);
        foreach (var app in apps)
        {
            opsMap.TryGetValue(app.Id, out var ind);
            countryMap.TryGetValue(app.CountryId, out var countryName);
            var applicantNames = string.Join(", ", app.Applicants.OrderBy(a => a.Id).Select(BuildApplicantFullName));
            if (string.IsNullOrWhiteSpace(applicantNames) && app.Head != null)
                applicantNames = $"{app.Head.FirstName} {app.Head.LastName}".Trim();

            var missing = BuildMissingDocList(app);
            var freshness = ind?.StatusFreshness ?? "TemporarilyUnavailable";
            var rejReason = string.Equals(NormalizeStatus(app.ProcessingStatus), "rejected", StringComparison.OrdinalIgnoreCase)
                ? VisaAssistantRedactorAndValidator.RedactSensitiveText(app.RejectionNote)
                : null;

            list.Add(new VisaAssistantCardDto(
                ApplicationId: app.Id,
                DocumentNumber: app.DocumentNumber,
                ApplicantName: string.IsNullOrWhiteSpace(applicantNames) ? $"Application #{app.Id}" : applicantNames,
                VisaType: app.VisaPackName,
                DestinationCountry: countryName,
                PaymentStatus: app.PaymentStatus ?? "pending",
                ProcessingStatus: app.ProcessingStatus ?? "pending",
                GovernmentStatus: ind?.GovernmentStatus ?? "Unknown",
                StatusFreshness: freshness,
                FreshnessLabel: VisaAssistantRedactorAndValidator.ToFreshnessLabel(freshness),
                LastVerifiedGovernmentStatusUtc: ind?.LastVerifiedGovernmentStatusUtc,
                LastOperatorCheckUtc: null,
                AssignedOperatorDisplayName: ind?.AssignedOperatorDisplayName,
                GovernmentApplicationNumber: ind?.GovernmentApplicationNumber,
                MissingDocuments: missing,
                AvailableVisaDocument: app.VisaDocument,
                RejectionReason: rejReason,
                OperationsReachable: ind?.OperationsReachable ?? false,
                CreatedAtUtc: DateTime.SpecifyKind(app.CreatedAt ?? DateTime.UtcNow, DateTimeKind.Utc)
            ));
        }

        return list;
    }

    private async Task<VisaAssistantCardDto> BuildFallbackCardAsync(SalesVisaApplication app, CancellationToken ct)
    {
        var countryMap = await ResolveCountryMapAsync(ct);
        countryMap.TryGetValue(app.CountryId, out var countryName);
        var applicantNames = string.Join(", ", app.Applicants.OrderBy(a => a.Id).Select(BuildApplicantFullName));
        return new VisaAssistantCardDto(
            app.Id,
            app.DocumentNumber,
            string.IsNullOrWhiteSpace(applicantNames) ? $"Application #{app.Id}" : applicantNames,
            app.VisaPackName,
            countryName,
            app.PaymentStatus ?? "pending",
            app.ProcessingStatus ?? "pending",
            "Unknown",
            "TemporarilyUnavailable",
            "Temporarily Unavailable",
            null,
            null,
            null,
            app.Applicants.Select(a => !string.IsNullOrWhiteSpace(a.VisaAppId) ? a.VisaAppId : a.GovtFeeReference).FirstOrDefault(x => !string.IsNullOrWhiteSpace(x)),
            BuildMissingDocList(app),
            app.VisaDocument,
            null,
            false,
            DateTime.SpecifyKind(app.CreatedAt ?? DateTime.UtcNow, DateTimeKind.Utc));
    }

    private static VisaAssistantCardDto ToCard(VisaConsolidatedStatusSummaryResponse s) => new(
        ApplicationId: s.ApplicationId,
        DocumentNumber: s.ApplicationReference,
        ApplicantName: s.ApplicantName,
        VisaType: s.VisaType,
        DestinationCountry: s.DestinationCountry,
        PaymentStatus: s.PaymentStatus,
        ProcessingStatus: s.ProcessingStatus,
        GovernmentStatus: s.GovernmentStatus,
        StatusFreshness: s.StatusFreshness,
        FreshnessLabel: VisaAssistantRedactorAndValidator.ToFreshnessLabel(s.StatusFreshness),
        LastVerifiedGovernmentStatusUtc: s.LastVerifiedGovernmentStatusUtc,
        LastOperatorCheckUtc: s.LastGovernmentPortalCheckUtc,
        AssignedOperatorDisplayName: s.AssignedOperatorDisplayName,
        GovernmentApplicationNumber: s.GovernmentApplicationNumber,
        MissingDocuments: s.MissingDocuments,
        AvailableVisaDocument: s.AvailableApprovedVisaDocument,
        RejectionReason: s.RejectionReason,
        OperationsReachable: s.OperationsReachable,
        CreatedAtUtc: s.SubmissionDateUtc ?? DateTime.UtcNow
    );

    private static string FormatSingleSummaryText(VisaAssistantCardDto c) =>
        $"{c.DocumentNumber} ({c.ApplicantName}): Sales status '{c.ProcessingStatus}', Payment '{c.PaymentStatus}', Government status '{c.GovernmentStatus}' [{c.FreshnessLabel}], Govt Ref: {c.GovernmentApplicationNumber ?? "Not recorded"}, Operator: {c.AssignedOperatorDisplayName ?? (c.OperationsReachable ? "Unassigned" : "Operations unavailable")}.";

    private async Task<Dictionary<int, string>> ResolveCountryMapAsync(CancellationToken ct)
    {
        try
        {
            var countries = await _agentsApiClient.GetVisaCountriesAsync(ct);
            return countries.ToDictionary(c => (int)c.Id, c => c.Name);
        }
        catch
        {
            return new Dictionary<int, string>();
        }
    }

    private static List<string> BuildMissingDocList(SalesVisaApplication app)
    {
        var list = new List<string>();
        if (app.Applicants.Count == 0) list.Add("No applicant records attached");
        foreach (var a in app.Applicants)
        {
            var name = BuildApplicantFullName(a);
            if (string.IsNullOrWhiteSpace(a.PassportNo)) list.Add($"{name}: Passport number");
            if (string.IsNullOrWhiteSpace(a.Nationality)) list.Add($"{name}: Nationality");
            if (!a.Dob.HasValue) list.Add($"{name}: Date of birth");
            if (string.IsNullOrWhiteSpace(a.PassportCopy)) list.Add($"{name}: Passport copy");
        }
        if (!string.IsNullOrWhiteSpace(app.DocumentRequestNote)) list.Add($"Operator request: {VisaAssistantRedactorAndValidator.RedactSensitiveText(app.DocumentRequestNote)}");
        return list;
    }

    private static string BuildApplicantFullName(SalesVisaApplicant a)
    {
        var full = string.Join(" ", new[] { a.Prefix, a.FName, a.LName }.Where(s => !string.IsNullOrWhiteSpace(s)).Select(s => s!.Trim()));
        return string.IsNullOrWhiteSpace(full) ? $"Applicant #{a.Id}" : full;
    }

    private static string NormalizeStatus(string? raw) =>
        (raw ?? string.Empty).Trim().ToLowerInvariant().Replace("_", " ");

    private static int ClampPageSize(int requested) => Math.Clamp(requested <= 0 ? 10 : requested, 1, 20);

    private static string? GetStringArg(JsonElement args, string name) =>
        args.ValueKind == JsonValueKind.Object && args.TryGetProperty(name, out var prop) && prop.ValueKind == JsonValueKind.String
            ? prop.GetString()
            : null;

    private static long? GetLongArg(JsonElement args, string name)
    {
        if (args.ValueKind != JsonValueKind.Object || !args.TryGetProperty(name, out var prop)) return null;
        if (prop.ValueKind == JsonValueKind.Number && prop.TryGetInt64(out var n)) return n;
        if (prop.ValueKind == JsonValueKind.String && long.TryParse(prop.GetString(), out var s)) return s;
        return null;
    }

    private static int GetIntArg(JsonElement args, string name, int fallback)
    {
        if (args.ValueKind != JsonValueKind.Object || !args.TryGetProperty(name, out var prop)) return fallback;
        if (prop.ValueKind == JsonValueKind.Number && prop.TryGetInt32(out var n)) return n;
        if (prop.ValueKind == JsonValueKind.String && int.TryParse(prop.GetString(), out var s)) return s;
        return fallback;
    }

    private static bool GetBoolArg(JsonElement args, string name, bool fallback)
    {
        if (args.ValueKind != JsonValueKind.Object || !args.TryGetProperty(name, out var prop)) return fallback;
        if (prop.ValueKind == JsonValueKind.True) return true;
        if (prop.ValueKind == JsonValueKind.False) return false;
        if (prop.ValueKind == JsonValueKind.String && bool.TryParse(prop.GetString(), out var s)) return s;
        return fallback;
    }

    private static VisaAssistantToolResult Success(
        string toolName,
        string summaryText,
        object modelPayload,
        IReadOnlyList<VisaAssistantCardDto> cards,
        bool opsReachable = true,
        IReadOnlyList<string>? notices = null) =>
        new(true, toolName, summaryText, JsonSerializer.Serialize(modelPayload, JsonOptions), cards,
            Array.Empty<VisaAssistantClarificationOptionDto>(), null, null, opsReachable,
            notices ?? Array.Empty<string>());

    private static VisaAssistantToolResult Failure(string toolName, string error) =>
        new(false, toolName, error, JsonSerializer.Serialize(new { error }, JsonOptions),
            Array.Empty<VisaAssistantCardDto>(), Array.Empty<VisaAssistantClarificationOptionDto>(), null, null,
            false, Array.Empty<string>(), error);
}
