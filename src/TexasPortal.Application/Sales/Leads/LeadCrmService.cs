using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.EntityFrameworkCore;
using TexasPortal.Application.Persistence;
using TexasPortal.Application.Sales.Heads.CreateHead;
using TexasPortal.Contracts.Sales.Heads;
using TexasPortal.Contracts.Sales.Leads;
using TexasPortal.Domain.Entities;

namespace TexasPortal.Application.Sales.Leads;

public enum LeadCrmOperationStatus
{
    Success,
    NotFound,
    ValidationError
}

public sealed record LeadCrmOperationResult(
    LeadCrmOperationStatus Status,
    LeadDetailResponse? Response = null,
    Dictionary<string, string[]>? Errors = null)
{
    public static LeadCrmOperationResult Ok(LeadDetailResponse response) =>
        new(LeadCrmOperationStatus.Success, response);

    public static LeadCrmOperationResult NotFound() =>
        new(LeadCrmOperationStatus.NotFound);

    public static LeadCrmOperationResult Invalid(Dictionary<string, string[]> errors) =>
        new(LeadCrmOperationStatus.ValidationError, null, errors);
}

public sealed class LeadCrmService
{
    private readonly ISalesPortalDbContext _db;
    private readonly CreateHeadHandler _createHeadHandler;

    public LeadCrmService(ISalesPortalDbContext db, CreateHeadHandler createHeadHandler)
    {
        _db = db;
        _createHeadHandler = createHeadHandler;
    }

    public async Task<LeadCrmOperationResult> FollowUpAsync(
        long currentUserId,
        long leadId,
        FollowUpLeadRequest request,
        CancellationToken ct = default)
    {
        var lead = await LoadOwnedLeadAsync(currentUserId, leadId, ct);
        if (lead is null) return LeadCrmOperationResult.NotFound();

        var now = DateTime.UtcNow;
        var nextStatus = string.IsNullOrWhiteSpace(request.NextStatus)
            ? "Followed Up"
            : LeadCrmRules.NormalizeStatus(request.NextStatus);

        if (!LeadCrmRules.AllowedStatuses.Contains(nextStatus, StringComparer.OrdinalIgnoreCase))
        {
            return LeadCrmOperationResult.Invalid(new Dictionary<string, string[]>
            {
                ["nextStatus"] = [$"Status must be one of: {string.Join(", ", LeadCrmRules.AllowedStatuses)}."]
            });
        }

        lead.Status = nextStatus;
        lead.LastFollowedUpAt = now;
        lead.FollowUpCount += 1;

        if (request.NextReminderDate.HasValue)
        {
            lead.ReminderDate = request.NextReminderDate.Value;
            lead.ReminderActive = !LeadCrmRules.IsTerminalStatus(nextStatus);
        }
        else if (request.ClearReminder || LeadCrmRules.IsTerminalStatus(nextStatus))
        {
            lead.ReminderDate = null;
            lead.ReminderActive = false;
        }

        if (!string.IsNullOrWhiteSpace(request.Note))
        {
            lead.NextActionNote = request.Note.Trim().Length > 500
                ? request.Note.Trim()[..500]
                : request.Note.Trim();
        }

        lead.UpdatedAt = now;

        var channelPrefix = string.IsNullOrWhiteSpace(request.Channel) ? string.Empty : $"[{request.Channel.Trim()}] ";
        var noteText = string.IsNullOrWhiteSpace(request.Note)
            ? $"{channelPrefix}Followed up with prospect."
            : $"{channelPrefix}{request.Note.Trim()}";

        var activity = new LeadActivity
        {
            LeadId = lead.Id,
            CreatedBy = currentUserId,
            ActivityType = "FollowUp",
            Outcome = string.IsNullOrWhiteSpace(request.Outcome) ? nextStatus : request.Outcome.Trim(),
            Note = noteText.Length > 1500 ? noteText[..1500] : noteText,
            NextReminderDate = request.NextReminderDate,
            CreatedAt = now
        };

        _db.LeadActivities.Add(activity);
        await _db.SaveChangesAsync(ct);

        var refreshed = await LoadOwnedLeadAsync(currentUserId, leadId, ct);
        return LeadCrmOperationResult.Ok(LeadCrmRules.ToDetailResponse(refreshed ?? lead));
    }

    public async Task<LeadCrmOperationResult> AddActivityAsync(
        long currentUserId,
        long leadId,
        LogLeadActivityRequest request,
        CancellationToken ct = default)
    {
        var lead = await LoadOwnedLeadAsync(currentUserId, leadId, ct);
        if (lead is null) return LeadCrmOperationResult.NotFound();

        var activityType = LeadCrmRules.AllowedActivityTypes.FirstOrDefault(t =>
            string.Equals(t, request.ActivityType?.Trim(), StringComparison.OrdinalIgnoreCase));

        if (activityType is null)
        {
            return LeadCrmOperationResult.Invalid(new Dictionary<string, string[]>
            {
                ["activityType"] = [$"Activity type must be one of: {string.Join(", ", LeadCrmRules.AllowedActivityTypes)}."]
            });
        }

        var now = DateTime.UtcNow;

        if (request.NextReminderDate.HasValue)
        {
            lead.ReminderDate = request.NextReminderDate.Value;
            lead.ReminderActive = !LeadCrmRules.IsTerminalStatus(lead.Status);
        }

        if (activityType is "FollowUp" or "Call" or "WhatsApp" or "Email")
        {
            lead.LastFollowedUpAt = now;
            lead.FollowUpCount += 1;
        }

        lead.UpdatedAt = now;

        _db.LeadActivities.Add(new LeadActivity
        {
            LeadId = lead.Id,
            CreatedBy = currentUserId,
            ActivityType = activityType,
            Outcome = string.IsNullOrWhiteSpace(request.Outcome) ? null : request.Outcome.Trim(),
            Note = string.IsNullOrWhiteSpace(request.Note) ? null : request.Note.Trim(),
            NextReminderDate = request.NextReminderDate,
            CreatedAt = now
        });

        await _db.SaveChangesAsync(ct);

        var refreshed = await LoadOwnedLeadAsync(currentUserId, leadId, ct);
        return LeadCrmOperationResult.Ok(LeadCrmRules.ToDetailResponse(refreshed ?? lead));
    }

    public async Task<LeadCrmOperationResult> UpdateStageAsync(
        long currentUserId,
        long leadId,
        UpdateLeadStageRequest request,
        CancellationToken ct = default)
    {
        var lead = await LoadOwnedLeadAsync(currentUserId, leadId, ct);
        if (lead is null) return LeadCrmOperationResult.NotFound();

        if (!LeadCrmRules.AllowedStatuses.Contains(request.Status, StringComparer.OrdinalIgnoreCase))
        {
            return LeadCrmOperationResult.Invalid(new Dictionary<string, string[]>
            {
                ["status"] = [$"Status must be one of: {string.Join(", ", LeadCrmRules.AllowedStatuses)}."]
            });
        }

        var previous = lead.Status;
        var normalized = LeadCrmRules.NormalizeStatus(request.Status);
        var now = DateTime.UtcNow;

        lead.Status = normalized;
        if (!string.IsNullOrWhiteSpace(request.LostReason))
            lead.LostReason = request.LostReason.Trim();

        if (string.Equals(normalized, "Followed Up", StringComparison.OrdinalIgnoreCase))
        {
            lead.LastFollowedUpAt = now;
            lead.FollowUpCount += 1;
        }

        if (LeadCrmRules.IsTerminalStatus(normalized))
        {
            lead.ReminderActive = false;
        }

        lead.UpdatedAt = now;

        var note = string.IsNullOrWhiteSpace(request.Note)
            ? $"Stage changed from {previous} to {normalized}."
            : request.Note.Trim();
        if (normalized == "Lost" && !string.IsNullOrWhiteSpace(lead.LostReason))
            note = $"{note} Reason: {lead.LostReason}";

        _db.LeadActivities.Add(new LeadActivity
        {
            LeadId = lead.Id,
            CreatedBy = currentUserId,
            ActivityType = "StatusChange",
            Outcome = normalized,
            Note = note.Length > 1500 ? note[..1500] : note,
            CreatedAt = now
        });

        await _db.SaveChangesAsync(ct);

        var refreshed = await LoadOwnedLeadAsync(currentUserId, leadId, ct);
        return LeadCrmOperationResult.Ok(LeadCrmRules.ToDetailResponse(refreshed ?? lead));
    }

    public async Task<LeadCrmOperationResult> ConvertToHeadAsync(
        long currentUserId,
        long leadId,
        ConvertLeadRequest request,
        CancellationToken ct = default)
    {
        var lead = await LoadOwnedLeadAsync(currentUserId, leadId, ct);
        if (lead is null) return LeadCrmOperationResult.NotFound();

        long headId;
        var now = DateTime.UtcNow;

        if (request.ExistingHeadId.HasValue)
        {
            var existingHead = await _db.Heads
                .FirstOrDefaultAsync(h => h.Id == request.ExistingHeadId.Value && h.DeletedAt == null, ct);

            if (existingHead is null)
            {
                return LeadCrmOperationResult.Invalid(new Dictionary<string, string[]>
                {
                    ["existingHeadId"] = ["Selected customer head was not found."]
                });
            }

            headId = existingHead.Id;
        }
        else
        {
            var fullMobile = $"{lead.CountryCode}{lead.MobileNo}".Trim();
            var matchedHead = await _db.Heads
                .FirstOrDefaultAsync(h => h.DeletedAt == null && h.MobileNo == fullMobile, ct);

            if (matchedHead != null)
            {
                headId = matchedHead.Id;
            }
            else
            {
                var nameParts = (lead.Name ?? string.Empty).Trim().Split(' ', 2, StringSplitOptions.RemoveEmptyEntries);
                var firstName = !string.IsNullOrWhiteSpace(request.FirstName)
                    ? request.FirstName.Trim()
                    : (nameParts.Length > 0 ? nameParts[0] : "Customer");
                var lastName = !string.IsNullOrWhiteSpace(request.LastName)
                    ? request.LastName.Trim()
                    : (nameParts.Length > 1 ? nameParts[1] : null);

                var email = !string.IsNullOrWhiteSpace(request.Email)
                    ? request.Email.Trim()
                    : (!string.IsNullOrWhiteSpace(lead.Email)
                        ? lead.Email.Trim()
                        : $"lead{lead.Id}@texastravels.local");

                var nationality = string.IsNullOrWhiteSpace(request.Nationality) ? "Bahraini" : request.Nationality.Trim();
                var address = string.IsNullOrWhiteSpace(request.Address) ? "Bahrain" : request.Address.Trim();

                var createRes = await _createHeadHandler.HandleAsync(
                    new CreateHeadCommand(
                        currentUserId,
                        new CreateHeadRequest(firstName, lastName, "customer", fullMobile, email, nationality, address)),
                    ct);

                if (createRes.Status != CreateHeadResultStatus.Success || createRes.Response is null)
                {
                    return LeadCrmOperationResult.Invalid(createRes.Errors ?? new Dictionary<string, string[]>
                    {
                        ["convert"] = ["Unable to create customer head from lead."]
                    });
                }

                headId = createRes.Response.Id;
                if (string.IsNullOrWhiteSpace(lead.Email) && !email.EndsWith("@texastravels.local", StringComparison.OrdinalIgnoreCase))
                    lead.Email = email;
            }
        }

        lead.ConvertedHeadId = headId;
        lead.ConvertedAt ??= now;
        lead.Status = "Converted";
        lead.ReminderActive = false;
        lead.UpdatedAt = now;

        _db.LeadActivities.Add(new LeadActivity
        {
            LeadId = lead.Id,
            CreatedBy = currentUserId,
            ActivityType = "Converted",
            Outcome = "Converted",
            Note = $"Converted lead to Customer Head #{headId}.",
            CreatedAt = now
        });

        await _db.SaveChangesAsync(ct);

        var refreshed = await LoadOwnedLeadAsync(currentUserId, leadId, ct);
        return LeadCrmOperationResult.Ok(LeadCrmRules.ToDetailResponse(refreshed ?? lead));
    }

    private Task<Lead?> LoadOwnedLeadAsync(long currentUserId, long leadId, CancellationToken ct) =>
        _db.Leads
            .Include(l => l.Activities)
            .ThenInclude(a => a.Creator)
            .FirstOrDefaultAsync(l => l.Id == leadId && l.CreatedBy == currentUserId && l.DeletedAt == null, ct);
}
