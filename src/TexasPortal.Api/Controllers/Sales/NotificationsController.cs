using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using TexasPortal.Application.Common.Interfaces;
using TexasPortal.Application.Persistence;
using TexasPortal.Application.Sales.Notifications;
using TexasPortal.Application.Sales.Queries;
using TexasPortal.Contracts.Sales.Notifications;

using Microsoft.Extensions.DependencyInjection;

namespace TexasPortal.Api.Controllers.Sales;

[ApiController]
[Authorize(Roles = "Salesman")]
[Route("api/sales/notifications")]
[Produces("application/json")]
public sealed class NotificationsController : ControllerBase
{
    private readonly ICurrentUser _currentUser;

    private ISalesPortalDbContext _db => HttpContext.RequestServices.GetRequiredService<ISalesPortalDbContext>();

    public NotificationsController(ICurrentUser currentUser)
    {
        _currentUser = currentUser;
    }

    private bool TryGetUserId(out long userId)
    {
        userId = 0;
        if (!_currentUser.IsAuthenticated || _currentUser.UserId is null) return false;
        userId = _currentUser.UserId.Value;
        return true;
    }

    [HttpGet]
    [ProducesResponseType(typeof(IEnumerable<NotificationResponse>), 200)]
    [ProducesResponseType(401)]
    public async Task<IActionResult> GetNotifications(CancellationToken ct)
    {
        if (!TryGetUserId(out var userId)) return Unauthorized();

        var list = await _db.Notifications
            .AsNoTracking()
            .Where(n => n.NotifiableType == "User" && n.NotifiableId == userId)
            .OrderByDescending(n => n.CreatedAt)
            .Take(50)
            .Select(n => new NotificationResponse(
                n.Id,
                n.Type,
                n.NotifiableType,
                n.NotifiableId,
                n.Data,
                n.ReadAt,
                n.CreatedAt
            ))
            .ToListAsync(ct);

        // Patch legacy and existing notifications: resolve document numbers and rich metadata
        // (applicantName, headName, country) for booking notifications when missing.
        var agentsApiClient = HttpContext.RequestServices.GetService<IAgentsApiClient>();
        Dictionary<long, string>? visaCountryMap = null;
        var contextCache = new Dictionary<(string ServiceType, long ServiceId), NotificationHelper.ServiceNotificationContext>();

        var patched = new List<NotificationResponse>(list.Count);
        foreach (var notif in list)
        {
            try
            {
                using var doc = System.Text.Json.JsonDocument.Parse(notif.Data ?? "{}");
                var root = doc.RootElement;

                var hasDocNum = root.TryGetProperty("documentNumber", out var docNumProp)
                    && docNumProp.ValueKind == System.Text.Json.JsonValueKind.String
                    && !string.IsNullOrWhiteSpace(docNumProp.GetString());

                var hasApplicant = root.TryGetProperty("applicantName", out var appProp)
                    && appProp.ValueKind == System.Text.Json.JsonValueKind.String
                    && !string.IsNullOrWhiteSpace(appProp.GetString());

                var hasHead = root.TryGetProperty("headName", out var headProp)
                    && headProp.ValueKind == System.Text.Json.JsonValueKind.String
                    && !string.IsNullOrWhiteSpace(headProp.GetString());

                var hasCountry = root.TryGetProperty("country", out var countryProp)
                    && countryProp.ValueKind == System.Text.Json.JsonValueKind.String
                    && !string.IsNullOrWhiteSpace(countryProp.GetString());

                if (root.TryGetProperty("serviceType", out var stProp)
                    && root.TryGetProperty("serviceId", out var sidProp)
                    && sidProp.TryGetInt64(out var serviceId))
                {
                    var serviceType = stProp.GetString() ?? "";
                    var normalizedType = serviceType.Trim().ToLowerInvariant();
                    var needsEnrichment = normalizedType != "lead_reminder" && (!hasDocNum || !hasApplicant || !hasHead || !hasCountry);

                    if (needsEnrichment)
                    {
                        var isVisa = normalizedType is "visa_application" or "visa" or "visas";
                        if (isVisa && !hasCountry && visaCountryMap == null && agentsApiClient != null)
                        {
                            visaCountryMap = new Dictionary<long, string>();
                            try
                            {
                                var countries = await agentsApiClient.GetVisaCountriesAsync(ct);
                                if (countries != null)
                                {
                                    foreach (var c in countries) visaCountryMap[c.Id] = c.Name;
                                }
                            }
                            catch
                            {
                                // Fallback silently if master API is unavailable
                            }
                        }

                        var cacheKey = (normalizedType, serviceId);
                        if (!contextCache.TryGetValue(cacheKey, out var ctx))
                        {
                            ctx = await NotificationHelper.ResolveServiceNotificationContextAsync(
                                _db,
                                serviceType,
                                serviceId,
                                ct,
                                agentsApiClient,
                                visaCountryMap);
                            contextCache[cacheKey] = ctx;
                        }

                        var resolvedDocNo = !hasDocNum
                            ? (!string.IsNullOrWhiteSpace(ctx.DocumentNumber) ? ctx.DocumentNumber : await NotificationHelper.GetDocumentNumberAsync(_db, serviceType, serviceId, ct))
                            : null;

                        var changed = !hasDocNum
                            || (!hasApplicant && !string.IsNullOrWhiteSpace(ctx.ApplicantName))
                            || (!hasHead && !string.IsNullOrWhiteSpace(ctx.HeadName))
                            || (!hasCountry && !string.IsNullOrWhiteSpace(ctx.Country));

                        if (changed)
                        {
                            var rawId = $"#{serviceId}";
                            var docDisplay = !string.IsNullOrWhiteSpace(resolvedDocNo)
                                ? (resolvedDocNo.StartsWith("#") ? resolvedDocNo : $"#{resolvedDocNo}")
                                : null;

                            var patchedData = new Dictionary<string, object?>();
                            foreach (var prop in root.EnumerateObject())
                            {
                                if (prop.Name == "message" && docDisplay != null && prop.Value.ValueKind == System.Text.Json.JsonValueKind.String)
                                    patchedData[prop.Name] = prop.Value.GetString()!.Replace(rawId, docDisplay);
                                else
                                    patchedData[prop.Name] = prop.Value.Clone();
                            }

                            if (!hasDocNum && !string.IsNullOrWhiteSpace(resolvedDocNo))
                                patchedData["documentNumber"] = resolvedDocNo;
                            if (!hasApplicant && !string.IsNullOrWhiteSpace(ctx.ApplicantName))
                                patchedData["applicantName"] = ctx.ApplicantName;
                            if (!hasHead && !string.IsNullOrWhiteSpace(ctx.HeadName))
                                patchedData["headName"] = ctx.HeadName;
                            if (!hasCountry && !string.IsNullOrWhiteSpace(ctx.Country))
                                patchedData["country"] = ctx.Country;

                            var newData = System.Text.Json.JsonSerializer.Serialize(patchedData);
                            patched.Add(new NotificationResponse(
                                notif.Id, notif.Type, notif.NotifiableType, notif.NotifiableId,
                                newData, notif.ReadAt, notif.CreatedAt));
                            continue;
                        }
                    }
                }
            }
            catch { /* malformed JSON – return as-is */ }

            patched.Add(notif);
        }

        return Ok(patched);
    }

    [HttpPost("{id}/read")]
    [ProducesResponseType(204)]
    [ProducesResponseType(401), ProducesResponseType(404)]
    public async Task<IActionResult> MarkAsRead([FromRoute] string id, CancellationToken ct)
    {
        if (!TryGetUserId(out var userId)) return Unauthorized();

        var notif = await _db.Notifications
            .FirstOrDefaultAsync(n => n.Id == id && n.NotifiableType == "User" && n.NotifiableId == userId, ct);

        if (notif == null) return NotFound();

        notif.ReadAt = DateTime.UtcNow;
        notif.UpdatedAt = DateTime.UtcNow;

        await _db.SaveChangesAsync(ct);
        return NoContent();
    }

    [HttpPost("read-all")]
    [ProducesResponseType(204)]
    [ProducesResponseType(401)]
    public async Task<IActionResult> MarkAllAsRead(CancellationToken ct)
    {
        if (!TryGetUserId(out var userId)) return Unauthorized();

        var unread = await _db.Notifications
            .Where(n => n.NotifiableType == "User" && n.NotifiableId == userId && n.ReadAt == null)
            .ToListAsync(ct);

        foreach (var notif in unread)
        {
            notif.ReadAt = DateTime.UtcNow;
            notif.UpdatedAt = DateTime.UtcNow;
        }

        await _db.SaveChangesAsync(ct);
        return NoContent();
    }

    [HttpDelete("{id}")]
    [ProducesResponseType(204)]
    [ProducesResponseType(401), ProducesResponseType(404)]
    public async Task<IActionResult> DeleteNotification([FromRoute] string id, CancellationToken ct)
    {
        if (!TryGetUserId(out var userId)) return Unauthorized();

        var notif = await _db.Notifications
            .FirstOrDefaultAsync(n => n.Id == id && n.NotifiableType == "User" && n.NotifiableId == userId, ct);

        if (notif == null) return NotFound();

        _db.Notifications.Remove(notif);
        await _db.SaveChangesAsync(ct);
        return NoContent();
    }

    [HttpDelete("clear-all")]
    [HttpDelete]
    [ProducesResponseType(204)]
    [ProducesResponseType(401)]
    public async Task<IActionResult> ClearAllNotifications(CancellationToken ct)
    {
        if (!TryGetUserId(out var userId)) return Unauthorized();

        var notifs = await _db.Notifications
            .Where(n => n.NotifiableType == "User" && n.NotifiableId == userId)
            .ToListAsync(ct);

        if (notifs.Count > 0)
        {
            _db.Notifications.RemoveRange(notifs);
            await _db.SaveChangesAsync(ct);
        }

        return NoContent();
    }

}
