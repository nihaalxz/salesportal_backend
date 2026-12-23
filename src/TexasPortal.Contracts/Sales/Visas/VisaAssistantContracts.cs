using System;
using System.Collections.Generic;

namespace TexasPortal.Contracts.Sales.Visas;

public sealed record VisaAssistantTurnDto(
    string Role,
    string Content
);

public sealed record VisaAssistantChatRequest(
    string Message,
    long? ContextApplicationId = null,
    string? PreferredLanguage = null,
    IReadOnlyList<VisaAssistantTurnDto>? ConversationHistory = null
);

public sealed record VisaAssistantCardDto(
    long ApplicationId,
    string DocumentNumber,
    string ApplicantName,
    string? VisaType,
    string? DestinationCountry,
    string PaymentStatus,
    string ProcessingStatus,
    string GovernmentStatus,
    string StatusFreshness,
    string FreshnessLabel,
    DateTime? LastVerifiedGovernmentStatusUtc,
    DateTime? LastOperatorCheckUtc,
    string? AssignedOperatorDisplayName,
    string? GovernmentApplicationNumber,
    IReadOnlyList<string> MissingDocuments,
    string? AvailableVisaDocument,
    string? RejectionReason,
    bool OperationsReachable,
    DateTime CreatedAtUtc
);

public sealed record VisaAssistantClarificationOptionDto(
    long ApplicationId,
    string DocumentNumber,
    string ApplicantName,
    string ProcessingStatus,
    string? DestinationCountry
);

public sealed record VisaAssistantStatisticsDto(
    int TotalVisas,
    int PendingVisas,
    int PendingOverFiveDays,
    int AwaitingDocuments,
    int ApprovedTotal,
    int ApprovedTodayBahrain,
    int RejectedTotal,
    int RejectPendingTotal,
    int WithGovtReference,
    DateTime BahrainDate
);

public sealed record VisaAssistantChatResponse(
    string AnswerText,
    string Mode,
    bool UsedAi,
    bool OperationsReachable,
    string? FreshnessSummary,
    IReadOnlyList<string> ToolsExecuted,
    IReadOnlyList<VisaAssistantCardDto> ApplicationCards,
    IReadOnlyList<VisaAssistantClarificationOptionDto> ClarificationOptions,
    VisaCustomerReplyResponse? CustomerReplyDraft,
    VisaAssistantStatisticsDto? Statistics,
    IReadOnlyList<string> VerificationNotices,
    LiveVisaStatusResponse? LiveCheckResult = null
);
