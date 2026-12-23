using System;
using System.Collections.Generic;

namespace TexasPortal.Contracts.Sales.Visas;

public sealed record LiveVisaStatusRequest(
    long? ApplicantId = null
);

public sealed record LiveVisaProgressStepDto(
    string Step,
    string Status,
    DateTime TimestampUtc
);

public sealed record LiveVisaStatusResponse(
    bool Success,
    long ApplicationId,
    long? ApplicantId,
    string DocumentNumber,
    string ApplicantName,
    string MaskedPassportNumber,
    string? GovernmentApplicationNumber,
    string ExistingErpProcessingStatus,
    string ExistingErpGovernmentStatus,
    bool HasStatusDiscrepancy,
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
    string? AssistedPortalUrl,
    string? AiInterpretationNote,
    IReadOnlyList<LiveVisaProgressStepDto> ExecutedSteps
);
