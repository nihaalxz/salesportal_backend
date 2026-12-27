using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using TexasPortal.Contracts.Common;
using TexasPortal.Contracts.Sales.Visas;

namespace TexasPortal.Application.Sales.Visas;

public sealed record OperationsApplicantProjectionDto(
    long ApplicantId,
    string GovernmentStatus,
    string? GovernmentStatusSource,
    string FreshnessCategory,
    DateTime? LastVerifiedAtUtc,
    bool RequiresManualReview,
    bool HasPendingProposal
);

public sealed record OperationsTimelineProjectionDto(
    DateTime TimestampUtc,
    string SourceType,
    string Status,
    string VerificationStatus
);

public sealed record OperationsVisaStatusProjectionDto(
    long EntityId,
    string? AssignedOperatorDisplayName,
    string GovernmentStatus,
    string? GovernmentStatusSource,
    string FreshnessCategory,
    DateTime? LastGovernmentPortalCheckUtc,
    DateTime? LastVerifiedGovernmentStatusUtc,
    DateTime? NextScheduledCheckUtc,
    bool AwaitingOperatorConfirmation,
    bool RequiresManualReview,
    IReadOnlyList<OperationsApplicantProjectionDto> Applicants,
    IReadOnlyList<OperationsTimelineProjectionDto> Timeline
);

public sealed record OperationsVisaStatusBatchDto(
    long EntityId,
    string? AssignedOperatorDisplayName,
    string GovernmentStatus,
    string FreshnessCategory,
    DateTime? LastVerifiedGovernmentStatusUtc,
    bool AwaitingOperatorConfirmation,
    bool CheckedByAi = false,
    DateTime? NextScheduledCheckUtc = null,
    bool RequiresManualReview = false,
    DateTime? ApprovedAtUtc = null
);

public sealed record OperationsProjectionLookupResult(
    bool Reachable,
    OperationsVisaStatusProjectionDto? Projection
);

public sealed record OperationsBatchLookupResult(
    bool Reachable,
    IReadOnlyDictionary<long, OperationsVisaStatusBatchDto> Items
);

public interface IOperationalVisaStatusClient
{
    Task<OperationsProjectionLookupResult> GetVisaStatusProjectionAsync(long applicationId, CancellationToken ct = default);

    Task<OperationsBatchLookupResult> GetVisaStatusBatchAsync(IReadOnlyCollection<long> applicationIds, CancellationToken ct = default);
}

public interface IVisaSelfServiceService
{
    Task<VisaConsolidatedStatusSummaryResponse?> GetStatusSummaryAsync(
        long salesmanUserId,
        long applicationId,
        CancellationToken ct = default);

    Task<PagedResponse<VisaTimelineEntryDto>?> GetStatusHistoryAsync(
        long salesmanUserId,
        long applicationId,
        int page,
        int pageSize,
        CancellationToken ct = default);

    Task<VisaCustomerReplyResponse?> GetCustomerReplyAsync(
        long salesmanUserId,
        long applicationId,
        string? templateKey,
        CancellationToken ct = default);

    Task<IReadOnlyList<VisaBatchStatusIndicatorDto>> GetBatchStatusIndicatorsAsync(
        long salesmanUserId,
        IReadOnlyCollection<long> applicationIds,
        CancellationToken ct = default);

    Task<AiTrackedVisaListResponse> GetAiTrackedVisasAsync(
        long salesmanUserId,
        string? aiStatus = null,
        string? searchTerm = null,
        int page = 1,
        int pageSize = 20,
        CancellationToken ct = default,
        long? headId = null,
        long? agentId = null);
}
