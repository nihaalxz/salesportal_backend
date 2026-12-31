using System;
using System.Collections.Generic;

namespace TexasPortal.Contracts.Sales.Visas;

public sealed record VisaApplicantStatusSummaryDto(
    long ApplicantId,
    string FullName,
    string? Nationality,
    string? GovtApplicationNo,
    string GovernmentStatus,
    string? GovernmentStatusSource,
    string StatusFreshness,
    DateTime? LastVerifiedGovernmentStatusUtc,
    bool RequiresManualReview,
    IReadOnlyList<string> MissingDocuments
);

public sealed record VisaTimelineEntryDto(
    DateTime TimestampUtc,
    string EventType,
    string Status,
    string SourceType,
    string VerificationStatus,
    string? Details
);

public sealed record VisaConsolidatedStatusSummaryResponse(
    long ApplicationId,
    string ApplicationReference,
    string ApplicantName,
    string? VisaType,
    string? DestinationCountry,
    string PaymentStatus,
    string ProcessingStatus,
    string? GovernmentApplicationNumber,
    string GovernmentStatus,
    string? GovernmentStatusSource,
    DateTime? SubmissionDateUtc,
    string? AssignedOperatorDisplayName,
    DateTime? LastGovernmentPortalCheckUtc,
    DateTime? LastVerifiedGovernmentStatusUtc,
    DateTime? NextScheduledCheckUtc,
    IReadOnlyList<string> MissingDocuments,
    string? PendingFollowUpRequest,
    string? AvailableApprovedVisaDocument,
    string? RejectionReason,
    string StatusFreshness,
    bool OperationsReachable,
    string? FreshnessNotice,
    IReadOnlyList<VisaApplicantStatusSummaryDto> Applicants,
    IReadOnlyList<VisaTimelineEntryDto> Timeline
);

public sealed record VisaBatchStatusIndicatorDto(
    long ApplicationId,
    string? GovernmentApplicationNumber,
    string GovernmentStatus,
    string StatusFreshness,
    string? AssignedOperatorDisplayName,
    DateTime? LastVerifiedGovernmentStatusUtc,
    int MissingDocumentsCount,
    bool HasApprovedVisaDocument,
    bool OperationsReachable
);

public sealed record VisaReplyTemplateOptionDto(
    string Key,
    string Label
);

public sealed record VisaCustomerReplyResponse(
    long ApplicationId,
    string ApplicationReference,
    string TemplateKey,
    string TemplateLabel,
    string StatusFreshness,
    string ReplyText,
    IReadOnlyList<string> VerifiedFactsUsed,
    IReadOnlyList<VisaReplyTemplateOptionDto> AvailableTemplates
);

public sealed record AiTrackedVisaItemDto(
    long ApplicationId,
    string DocumentNumber,
    string HeadName,
    string ClientType,
    string ApplicantNames,
    int ApplicantCount,
    string? VisaPackageName,
    string CountryName,
    string ProcessingStatus,
    string AiGovernmentStatus,
    bool CheckedByAi,
    DateTime? LastAiCheckedAtUtc,
    DateTime? CreatedAtUtc,
    string? ApplicantWithPassports = null,
    bool SharedToCustomer = false,
    DateTime? SharedToCustomerAtUtc = null,
    DateTime? ApprovedAtUtc = null,
    DateTime? PrintDeadlineUtc = null,
    string? HeadMobileNo = null,
    long? HeadId = null,
    long? AgentId = null,
    string? VisaGroupId = null,
    int? GroupTotalCount = null,
    int? GroupSequence = null,
    bool IsGroupVisa = false
);

public sealed record AiTrackedVisaSummaryCountsDto(
    int TotalTracked,
    int ApprovedCount,
    int RejectedCount,
    int PrintedCount = 0,
    int PendingPrintCount = 0,
    int SharedCount = 0,
    int ExpiringSoonCount = 0
);

public sealed record UpdateVisaSharedToCustomerRequest(
    bool SharedToCustomer
);

public sealed record UpdateVisaSharedToCustomerResponse(
    long ApplicationId,
    bool SharedToCustomer,
    DateTime? SharedToCustomerAtUtc
);

public sealed record AiTrackedVisaListResponse(
    IReadOnlyList<AiTrackedVisaItemDto> Items,
    int TotalCount,
    int Page,
    int PageSize,
    int TotalPages,
    bool OperationsReachable,
    AiTrackedVisaSummaryCountsDto Summary
);
