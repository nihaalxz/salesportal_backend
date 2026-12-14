using System;

namespace TexasPortal.Contracts.Sales.Leads;

public sealed record CreateLeadRequest(
    string Name,
    string CountryCode,
    string MobileNo,
    string[] Services,
    string LeadSource,
    string? Description,
    DateTime? ReminderDate,
    string? Email = null,
    string? Priority = null,
    decimal? EstimatedValue = null,
    string? NextActionNote = null
);

public sealed record UpdateLeadRequest(
    string Name,
    string Status, // Pending, Followed Up, Qualified, Quotation Sent, Completed, Converted, Lost
    string CountryCode,
    string MobileNo,
    string[] Services,
    string LeadSource,
    string? Description,
    DateTime? ReminderDate,
    string? Email = null,
    string? Priority = null,
    decimal? EstimatedValue = null,
    string? LostReason = null,
    string? NextActionNote = null
);

public sealed record FollowUpLeadRequest(
    string? Note = null,
    string? Channel = null,
    string? Outcome = null,
    DateTime? NextReminderDate = null,
    bool ClearReminder = true,
    string? NextStatus = null
);

public sealed record LogLeadActivityRequest(
    string ActivityType,
    string? Outcome = null,
    string? Note = null,
    DateTime? NextReminderDate = null
);

public sealed record UpdateLeadStageRequest(
    string Status,
    string? LostReason = null,
    string? Note = null
);

public sealed record ConvertLeadRequest(
    long? ExistingHeadId = null,
    string? FirstName = null,
    string? LastName = null,
    string? Email = null,
    string? Nationality = null,
    string? Address = null
);
