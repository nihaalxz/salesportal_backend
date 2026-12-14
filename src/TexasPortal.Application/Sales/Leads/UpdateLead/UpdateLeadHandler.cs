using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.EntityFrameworkCore;
using TexasPortal.Application.Persistence;
using TexasPortal.Contracts.Sales.Leads;
using TexasPortal.Domain.Entities;

namespace TexasPortal.Application.Sales.Leads.UpdateLead;

public sealed class UpdateLeadHandler
{
    private readonly ISalesPortalDbContext _db;

    public UpdateLeadHandler(ISalesPortalDbContext db)
    {
        _db = db;
    }

    public async Task<UpdateLeadResult> HandleAsync(
        UpdateLeadCommand command,
        CancellationToken ct = default)
    {
        var request = command.Request;
        var errors = new Dictionary<string, string[]>();

        // ── 1. Validation ─────────────────────────────────────────────────────
        if (string.IsNullOrWhiteSpace(request.Name))
            errors["name"] = ["Name is required."];
        else if (request.Name.Length > 255)
            errors["name"] = ["Name must not exceed 255 characters."];

        if (string.IsNullOrWhiteSpace(request.CountryCode))
            errors["countryCode"] = ["Country code is required."];
        else if (request.CountryCode.Length > 10)
            errors["countryCode"] = ["Country code must not exceed 10 characters."];

        if (string.IsNullOrWhiteSpace(request.MobileNo))
            errors["mobileNo"] = ["Mobile number is required."];
        else if (request.MobileNo.Length > 20)
            errors["mobileNo"] = ["Mobile number must not exceed 20 characters."];

        if (request.Services == null || request.Services.Length == 0)
            errors["services"] = ["At least one service must be selected."];

        if (string.IsNullOrWhiteSpace(request.LeadSource))
            errors["leadSource"] = ["Lead source is required."];

        if (!LeadCrmRules.AllowedStatuses.Contains(request.Status, StringComparer.OrdinalIgnoreCase))
            errors["status"] = [$"Status must be one of: {string.Join(", ", LeadCrmRules.AllowedStatuses)}."];

        if (!string.IsNullOrWhiteSpace(request.Email) && request.Email.Length > 255)
            errors["email"] = ["Email must not exceed 255 characters."];

        if (request.EstimatedValue is < 0)
            errors["estimatedValue"] = ["Estimated value cannot be negative."];

        if (errors.Count > 0)
            return UpdateLeadResult.ValidationError(errors);

        // Find Lead owned by the salesman
        var lead = await _db.Leads
            .Include(l => l.Activities)
            .ThenInclude(a => a.Creator)
            .FirstOrDefaultAsync(l => l.Id == command.LeadId && l.CreatedBy == command.CurrentUserId && l.DeletedAt == null, ct);

        if (lead == null)
            return UpdateLeadResult.NotFound();

        var previousStatus = lead.Status;
        var normalizedStatus = LeadCrmRules.NormalizeStatus(request.Status);
        var now = DateTime.UtcNow;

        // ── 2. Update Details ─────────────────────────────────────────────────
        lead.Name = request.Name.Trim();
        lead.Status = normalizedStatus;
        lead.CountryCode = request.CountryCode.Trim();
        lead.MobileNo = request.MobileNo.Trim();
        lead.Email = string.IsNullOrWhiteSpace(request.Email) ? null : request.Email.Trim();
        lead.Services = JsonSerializer.Serialize(request.Services);
        lead.LeadSource = request.LeadSource.Trim();
        lead.Description = request.Description?.Trim();
        if (!string.IsNullOrWhiteSpace(request.Priority))
            lead.Priority = LeadCrmRules.NormalizePriority(request.Priority);
        if (request.EstimatedValue.HasValue)
            lead.EstimatedValue = request.EstimatedValue;
        lead.LostReason = string.IsNullOrWhiteSpace(request.LostReason) ? null : request.LostReason.Trim();
        lead.NextActionNote = string.IsNullOrWhiteSpace(request.NextActionNote) ? null : request.NextActionNote.Trim();
        lead.ReminderDate = request.ReminderDate;
        lead.ReminderActive = request.ReminderDate.HasValue && !LeadCrmRules.IsTerminalStatus(normalizedStatus);

        if (string.Equals(normalizedStatus, "Followed Up", StringComparison.OrdinalIgnoreCase) &&
            !string.Equals(previousStatus, "Followed Up", StringComparison.OrdinalIgnoreCase))
        {
            lead.LastFollowedUpAt = now;
            lead.FollowUpCount += 1;
        }

        lead.UpdatedAt = now;

        if (!string.Equals(previousStatus, normalizedStatus, StringComparison.OrdinalIgnoreCase))
        {
            _db.LeadActivities.Add(new LeadActivity
            {
                LeadId = lead.Id,
                CreatedBy = command.CurrentUserId,
                ActivityType = "StatusChange",
                Outcome = normalizedStatus,
                Note = normalizedStatus == "Lost" && !string.IsNullOrWhiteSpace(lead.LostReason)
                    ? $"Stage changed from {previousStatus} to {normalizedStatus}. Reason: {lead.LostReason}"
                    : $"Stage changed from {previousStatus} to {normalizedStatus}.",
                NextReminderDate = lead.ReminderDate,
                CreatedAt = now
            });
        }

        await _db.SaveChangesAsync(ct);

        // ── 3. Build Response ─────────────────────────────────────────────────
        var response = LeadCrmRules.ToDetailResponse(lead);

        return UpdateLeadResult.Success(response);
    }
}
