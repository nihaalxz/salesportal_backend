using System;

namespace TexasPortal.Domain.Entities;

/// <summary>
/// Tracks delivery status of automated notification emails (Head/Agent, Salesman, Lead Reminder).
/// </summary>
public class NotificationEmailLog
{
    public long Id { get; set; }
    public string? NotificationId { get; set; }
    public string ServiceType { get; set; } = string.Empty;
    public long ServiceId { get; set; }
    public string? DocumentNumber { get; set; }
    public string? ApplicantNames { get; set; }
    public string TriggerEvent { get; set; } = string.Empty;
    public string RecipientType { get; set; } = string.Empty;
    public string? RecipientName { get; set; }
    public string? RecipientEmail { get; set; }
    public string Subject { get; set; } = string.Empty;
    public string? BodyHtml { get; set; }
    public string Status { get; set; } = "Pending"; // Pending | Sent | Failed | Skipped
    public string? ErrorMessage { get; set; }
    public DateTime? SentAt { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public DateTime UpdatedAt { get; set; } = DateTime.UtcNow;
}
