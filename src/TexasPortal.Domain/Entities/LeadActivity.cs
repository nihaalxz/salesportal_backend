using System;

namespace TexasPortal.Domain.Entities;

public class LeadActivity
{
    public long Id { get; set; }
    public long LeadId { get; set; }
    public long CreatedBy { get; set; }
    public string ActivityType { get; set; } = "Note"; // FollowUp, Call, WhatsApp, Email, Note, StatusChange, Quotation, Converted
    public string? Outcome { get; set; }
    public string? Note { get; set; }
    public DateTime? NextReminderDate { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;

    public Lead Lead { get; set; } = null!;
    public User Creator { get; set; } = null!;
}
