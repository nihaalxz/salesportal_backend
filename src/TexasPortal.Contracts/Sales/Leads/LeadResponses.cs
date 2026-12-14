using System;
using System.Collections.Generic;

namespace TexasPortal.Contracts.Sales.Leads;

public sealed class LeadActivityResponse
{
    public long Id { get; init; }
    public long LeadId { get; init; }
    public string ActivityType { get; init; } = null!;
    public string? Outcome { get; init; }
    public string? Note { get; init; }
    public DateTime? NextReminderDate { get; init; }
    public DateTime CreatedAt { get; init; }
    public long CreatedById { get; init; }
    public string? CreatedByName { get; init; }
}

public class LeadSummaryResponse
{
    public long Id { get; init; }
    public string Name { get; init; } = null!;
    public string CountryCode { get; init; } = null!;
    public string MobileNo { get; init; } = null!;
    public string? Email { get; init; }
    public string? Services { get; init; }
    public string? Description { get; init; }
    public string? LeadSource { get; init; }
    public string Status { get; init; } = null!;
    public string Priority { get; init; } = "Warm";
    public decimal? EstimatedValue { get; init; }
    public string? NextActionNote { get; init; }
    public DateTime? LastFollowedUpAt { get; init; }
    public int FollowUpCount { get; init; }
    public long? ConvertedHeadId { get; init; }
    public DateTime? ConvertedAt { get; init; }
    public bool ReminderActive { get; init; }
    public DateTime? ReminderDate { get; init; }
    public DateTime? CreatedAt { get; init; }

    /// <summary>Name of the salesman who owns this lead (set by OperationsReadService for accountant-side views).</summary>
    public string? CreatedByName { get; init; }

    /// <summary>ID of the salesman who owns this lead.</summary>
    public long CreatedById { get; init; }
}

public sealed class LeadDetailResponse : LeadSummaryResponse
{
    public string? LostReason { get; init; }
    public List<LeadActivityResponse> Activities { get; init; } = [];
}
