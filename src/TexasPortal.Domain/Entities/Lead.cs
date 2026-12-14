using System;
using System.Collections.Generic;
using TexasPortal.Domain.Common;

namespace TexasPortal.Domain.Entities;

public class Lead : ICreatorOwned
{
    public long Id { get; set; }
    public long CreatedBy { get; set; }
    long? ICreatorOwned.CreatedBy => CreatedBy;
    public string Name { get; set; } = null!;
    public string CountryCode { get; set; } = null!;
    public string MobileNo { get; set; } = null!;
    public string? Email { get; set; }
    public string? Services { get; set; } // JSON or serialized array
    public string? LeadSource { get; set; }
    public string? Description { get; set; }
    public string Status { get; set; } = null!;
    public string Priority { get; set; } = "Warm"; // Hot, Warm, Cold
    public decimal? EstimatedValue { get; set; }
    public string? LostReason { get; set; }
    public string? NextActionNote { get; set; }
    public DateTime? LastFollowedUpAt { get; set; }
    public int FollowUpCount { get; set; }
    public long? ConvertedHeadId { get; set; }
    public DateTime? ConvertedAt { get; set; }
    public DateTime? ReminderDate { get; set; }
    public bool ReminderActive { get; set; }
    public DateTime? DeletedAt { get; set; }
    public DateTime? CreatedAt { get; set; }
    public DateTime? UpdatedAt { get; set; }

    // Navigation properties
    public User Creator { get; set; } = null!;
    public Head? ConvertedHead { get; set; }
    public ICollection<LeadActivity> Activities { get; set; } = new List<LeadActivity>();
}
