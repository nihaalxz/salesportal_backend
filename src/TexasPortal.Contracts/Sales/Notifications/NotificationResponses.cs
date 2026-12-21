using System;

namespace TexasPortal.Contracts.Sales.Notifications;

public record NotificationResponse(
    string Id,
    string Type,
    string NotifiableType,
    long NotifiableId,
    string Data,
    DateTime? ReadAt,
    DateTime? CreatedAt
);

public record NotificationEmailLogResponse(
    long Id,
    string? NotificationId,
    string ServiceType,
    long ServiceId,
    string? DocumentNumber,
    string? ApplicantNames,
    string TriggerEvent,
    string RecipientType,
    string? RecipientName,
    string? RecipientEmail,
    string Subject,
    string Status,
    string? ErrorMessage,
    DateTime? SentAt,
    DateTime CreatedAt,
    DateTime UpdatedAt,
    string? BodyHtml = null
);
