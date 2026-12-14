using System;
using System.Collections.Generic;
using System.Linq;
using TexasPortal.Contracts.Sales.Leads;
using TexasPortal.Domain.Entities;

namespace TexasPortal.Application.Sales.Leads;

public static class LeadCrmRules
{
    public static readonly string[] AllowedStatuses =
    [
        "Pending",
        "Followed Up",
        "Qualified",
        "Quotation Sent",
        "Completed",
        "Converted",
        "Lost",
        "new",
        "contacted",
        "qualified",
        "converted",
        "lost"
    ];

    public static readonly string[] AllowedPriorities = ["Hot", "Warm", "Cold"];

    public static readonly string[] AllowedActivityTypes =
    [
        "FollowUp",
        "Call",
        "WhatsApp",
        "Email",
        "Note",
        "StatusChange",
        "Quotation",
        "Converted"
    ];

    public static bool IsTerminalStatus(string? status)
    {
        if (string.IsNullOrWhiteSpace(status)) return false;
        var s = status.Trim().ToLowerInvariant();
        return s is "completed" or "converted" or "lost";
    }

    public static string NormalizePriority(string? priority)
    {
        var match = AllowedPriorities.FirstOrDefault(p =>
            string.Equals(p, priority?.Trim(), StringComparison.OrdinalIgnoreCase));
        return match ?? "Warm";
    }

    public static string NormalizeStatus(string? status)
    {
        var trimmed = status?.Trim() ?? "Pending";
        return trimmed.ToLowerInvariant() switch
        {
            "pending" or "new" => "Pending",
            "followed up" or "followed_up" or "contacted" => "Followed Up",
            "qualified" => "Qualified",
            "quotation sent" or "quotation_sent" => "Quotation Sent",
            "completed" => "Completed",
            "converted" => "Converted",
            "lost" => "Lost",
            _ => trimmed
        };
    }

    public static LeadDetailResponse ToDetailResponse(Lead lead, IEnumerable<LeadActivity>? activities = null)
    {
        var orderedActivities = (activities ?? lead.Activities ?? [])
            .OrderByDescending(a => a.CreatedAt)
            .Select(a => new LeadActivityResponse
            {
                Id = a.Id,
                LeadId = a.LeadId,
                ActivityType = a.ActivityType,
                Outcome = a.Outcome,
                Note = a.Note,
                NextReminderDate = a.NextReminderDate,
                CreatedAt = a.CreatedAt,
                CreatedById = a.CreatedBy,
                CreatedByName = a.Creator?.Name
            })
            .ToList();

        return new LeadDetailResponse
        {
            Id = lead.Id,
            Name = lead.Name,
            CountryCode = lead.CountryCode,
            MobileNo = lead.MobileNo,
            Email = lead.Email,
            Services = lead.Services,
            LeadSource = lead.LeadSource,
            Status = lead.Status,
            Priority = string.IsNullOrWhiteSpace(lead.Priority) ? "Warm" : lead.Priority,
            EstimatedValue = lead.EstimatedValue,
            NextActionNote = lead.NextActionNote,
            LastFollowedUpAt = lead.LastFollowedUpAt,
            FollowUpCount = lead.FollowUpCount,
            ConvertedHeadId = lead.ConvertedHeadId,
            ConvertedAt = lead.ConvertedAt,
            ReminderActive = lead.ReminderActive,
            ReminderDate = lead.ReminderDate,
            CreatedAt = lead.CreatedAt,
            CreatedById = lead.CreatedBy,
            CreatedByName = lead.Creator?.Name,
            Description = lead.Description,
            LostReason = lead.LostReason,
            Activities = orderedActivities
        };
    }
}
