using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using TexasPortal.Contracts.Sales.Visas;

namespace TexasPortal.Application.Sales.Visas;

public sealed record LiveVisaCheckerSettings(
    bool Enabled = false,
    bool AutomatedSubmissionEnabled = false,
    int TimeoutSeconds = 60,
    int MaxConcurrentChecks = 1,
    bool PersistResults = false,
    string OfficialEnquiryUrl = "https://www.evisa.gov.bh/VISA/visaInput?nav=E01&E01=e"
);

public sealed record VisaCheckerGatewayRequest(
    string ApplicationReference,
    string PassportNumber,
    string Nationality,
    DateTime DateOfBirth,
    string GovernmentApplicationNo,
    bool AllowAutomatedSubmission
);

public sealed record VisaCheckerGatewayResult(
    bool Success,
    string LookupOutcome,
    string? GovernmentStatus,
    string? GovernmentStatusText,
    string Source,
    DateTime CheckedAtUtc,
    long ProcessingDurationMs,
    bool VerificationRequired,
    bool IdentityMatched,
    string? ErrorCode,
    string UserFriendlyMessage,
    string? OfficialEnquiryUrl,
    IReadOnlyList<LiveVisaProgressStepDto>? ExecutedSteps
);

public interface IVisaCheckerHttpClient
{
    Task<VisaCheckerGatewayResult> CheckLiveAsync(
        VisaCheckerGatewayRequest request,
        CancellationToken ct = default);
}

public interface IBahrainLiveVisaService
{
    Task<LiveVisaStatusResponse?> CheckLiveStatusAsync(
        long salesmanUserId,
        long applicationId,
        long? applicantId = null,
        Func<LiveVisaProgressStepDto, Task>? onProgress = null,
        CancellationToken ct = default);
}
