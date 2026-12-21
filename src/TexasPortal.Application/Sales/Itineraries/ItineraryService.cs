using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.EntityFrameworkCore;
using TexasPortal.Application.Persistence;
using TexasPortal.Contracts.Common;
using TexasPortal.Contracts.Sales.Itineraries;
using TexasPortal.Domain.Common;
using TexasPortal.Domain.Entities;

namespace TexasPortal.Application.Sales.Itineraries;

public enum ItineraryMutationStatus
{
    Success,
    ValidationError,
    NotFound
}

public sealed record ItineraryMutationResult(
    ItineraryMutationStatus Status,
    ItineraryDetailResponse? Response = null,
    Dictionary<string, string[]>? Errors = null
)
{
    public static ItineraryMutationResult Ok(ItineraryDetailResponse response) =>
        new(ItineraryMutationStatus.Success, response);

    public static ItineraryMutationResult Invalid(Dictionary<string, string[]> errors) =>
        new(ItineraryMutationStatus.ValidationError, null, errors);

    public static ItineraryMutationResult Missing() =>
        new(ItineraryMutationStatus.NotFound);
}

public sealed class ItineraryService
{
    private static readonly HashSet<string> AllowedStatuses = new(StringComparer.OrdinalIgnoreCase)
    {
        "Draft",
        "Shared",
        "Accepted",
        "Archived"
    };

    private static readonly HashSet<string> AllowedCategories = new(StringComparer.OrdinalIgnoreCase)
    {
        "Flight",
        "Hotel",
        "Transfer",
        "Tour",
        "Meal",
        "Visa",
        "FreeTime",
        "Note"
    };

    private readonly ISalesPortalDbContext _db;
    private readonly IDocumentNumberGenerator _docGen;

    public ItineraryService(ISalesPortalDbContext db, IDocumentNumberGenerator docGen)
    {
        _db = db;
        _docGen = docGen;
    }

    public async Task<PagedResponse<ItinerarySummaryResponse>> GetItinerariesAsync(
        long userId,
        int page = 1,
        int pageSize = 10,
        string? searchTerm = null,
        string? status = null,
        bool? isTemplate = null,
        long? headId = null,
        CancellationToken ct = default)
    {
        var query = _db.Itineraries
            .AsNoTracking()
            .Where(x => x.UserId == userId && x.DeletedAt == null);

        if (isTemplate.HasValue)
        {
            query = query.Where(x => x.IsTemplate == isTemplate.Value);
        }

        if (!string.IsNullOrWhiteSpace(status) && !status.Equals("all", StringComparison.OrdinalIgnoreCase))
        {
            var normalizedStatus = NormalizeStatus(status);
            query = query.Where(x => x.Status == normalizedStatus);
        }

        if (headId.HasValue && headId.Value > 0)
        {
            query = query.Where(x => x.HeadId == headId.Value);
        }

        if (!string.IsNullOrWhiteSpace(searchTerm))
        {
            var tokens = searchTerm.Trim().Split(' ', StringSplitOptions.RemoveEmptyEntries);
            foreach (var tok in tokens)
            {
                var t = tok;
                query = query.Where(x =>
                    EF.Functions.Like(x.DocumentNumber, $"%{t}%") ||
                    EF.Functions.Like(x.Title, $"%{t}%") ||
                    EF.Functions.Like(x.ClientName, $"%{t}%") ||
                    (x.Destinations != null && EF.Functions.Like(x.Destinations, $"%{t}%")) ||
                    (x.TemplateName != null && EF.Functions.Like(x.TemplateName, $"%{t}%")));
            }
        }

        var total = await query.CountAsync(ct);
        var p = Math.Max(1, page);
        var ps = Math.Clamp(pageSize, 1, 100);

        var items = await query
            .OrderByDescending(x => x.UpdatedAt ?? x.CreatedAt)
            .ThenByDescending(x => x.Id)
            .Skip((p - 1) * ps)
            .Take(ps)
            .Select(x => new ItinerarySummaryResponse(
                x.Id,
                x.DocumentNumber,
                x.UserId,
                x.User != null ? x.User.Name : "Sales Representative",
                x.HeadId,
                x.AgentId,
                x.LeadId,
                x.QuotationId,
                x.ClientType,
                x.ClientName,
                x.ClientContact,
                x.ClientEmail,
                x.Title,
                x.Destinations,
                x.BannerImageUrl,
                x.StartDate,
                x.EndDate,
                x.DurationDays,
                x.Nights,
                x.AdultsCount,
                x.ChildrenCount,
                x.TravelType,
                x.HotelCategory,
                x.Currency,
                x.TotalEstimatedPrice,
                x.Status,
                x.IsTemplate,
                x.TemplateName,
                x.Days.Count,
                x.CreatedAt,
                x.UpdatedAt
            ))
            .ToListAsync(ct);

        return PagedResponse<ItinerarySummaryResponse>.Create(items, total, p, ps);
    }

    public async Task<ItineraryDetailResponse?> GetByIdAsync(long userId, string idOrDoc, CancellationToken ct = default)
    {
        var query = BuildLookupQuery(userId, idOrDoc);
        if (query == null) return null;

        var entity = await query
            .AsNoTracking()
            .Include(x => x.User)
            .Include(x => x.Days.OrderBy(d => d.DayNumber).ThenBy(d => d.SortOrder))
                .ThenInclude(d => d.Activities.OrderBy(a => a.SortOrder))
            .FirstOrDefaultAsync(ct);

        return entity == null ? null : MapToDetailResponse(entity);
    }

    public async Task<ItineraryMutationResult> CreateAsync(long userId, UpsertItineraryRequest request, CancellationToken ct = default)
    {
        var errors = ValidateRequest(request);
        if (errors.Count > 0) return ItineraryMutationResult.Invalid(errors);

        var docNo = await _docGen.GenerateDocumentNumberAsync("TXSITN", "ItinerarySequence", ct);
        var entity = new Itinerary
        {
            DocumentNumber = docNo,
            UserId = userId,
            CreatedAt = DateTime.UtcNow,
            UpdatedAt = DateTime.UtcNow
        };

        await ApplyRequestAsync(entity, request, userId, ct);

        _db.Itineraries.Add(entity);
        await _db.SaveChangesAsync(ct);

        if (entity.LeadId.HasValue && !entity.IsTemplate)
        {
            await TryLogLeadActivityAsync(
                entity.LeadId.Value,
                userId,
                "Itinerary",
                $"Built travel itinerary {entity.DocumentNumber}: {entity.Title} ({entity.DurationDays}D/{entity.Nights}N).",
                ct);
        }

        return await ReloadOkAsync(userId, entity.Id, ct);
    }

    public async Task<ItineraryMutationResult> UpdateAsync(long userId, long id, UpsertItineraryRequest request, CancellationToken ct = default)
    {
        var errors = ValidateRequest(request);
        if (errors.Count > 0) return ItineraryMutationResult.Invalid(errors);

        var entity = await _db.Itineraries
            .Include(x => x.Days)
                .ThenInclude(d => d.Activities)
            .FirstOrDefaultAsync(x => x.Id == id && x.UserId == userId && x.DeletedAt == null, ct);

        if (entity == null) return ItineraryMutationResult.Missing();

        if (entity.Days.Count > 0)
        {
            _db.ItineraryDays.RemoveRange(entity.Days);
            entity.Days.Clear();
        }

        entity.UpdatedAt = DateTime.UtcNow;
        await ApplyRequestAsync(entity, request, userId, ct);

        await _db.SaveChangesAsync(ct);
        return await ReloadOkAsync(userId, entity.Id, ct);
    }

    public async Task<ItineraryMutationResult> DuplicateAsync(long userId, long id, DuplicateItineraryRequest? request, CancellationToken ct = default)
    {
        var source = await _db.Itineraries
            .AsNoTracking()
            .Include(x => x.Days.OrderBy(d => d.DayNumber).ThenBy(d => d.SortOrder))
                .ThenInclude(d => d.Activities.OrderBy(a => a.SortOrder))
            .FirstOrDefaultAsync(x => x.Id == id && x.UserId == userId && x.DeletedAt == null, ct);

        if (source == null) return ItineraryMutationResult.Missing();

        var asTemplate = request?.AsTemplate ?? false;
        var docNo = await _docGen.GenerateDocumentNumberAsync("TXSITN", "ItinerarySequence", ct);

        var cloneTitle = !string.IsNullOrWhiteSpace(request?.Title)
            ? request!.Title.Trim()
            : (asTemplate ? source.Title : $"{source.Title} (Copy)");

        var clone = new Itinerary
        {
            DocumentNumber = docNo,
            UserId = userId,
            HeadId = asTemplate ? null : (request?.HeadId ?? source.HeadId),
            AgentId = asTemplate ? null : (request?.AgentId ?? source.AgentId),
            LeadId = asTemplate ? null : (request?.LeadId ?? source.LeadId),
            QuotationId = null,
            ClientType = asTemplate ? "prospect" : NormalizeClientType(request?.ClientType ?? source.ClientType),
            ClientName = asTemplate
                ? "Package Template"
                : (!string.IsNullOrWhiteSpace(request?.ClientName) ? request!.ClientName.Trim() : source.ClientName),
            ClientContact = asTemplate ? null : (request?.ClientContact?.Trim() ?? source.ClientContact),
            ClientEmail = asTemplate ? null : (request?.ClientEmail?.Trim() ?? source.ClientEmail),
            Title = cloneTitle,
            Destinations = source.Destinations,
            BannerImageUrl = source.BannerImageUrl,
            StartDate = asTemplate ? null : source.StartDate,
            EndDate = asTemplate ? null : source.EndDate,
            DurationDays = source.DurationDays,
            Nights = source.Nights,
            AdultsCount = source.AdultsCount,
            ChildrenCount = source.ChildrenCount,
            TravelType = source.TravelType,
            HotelCategory = source.HotelCategory,
            Currency = source.Currency,
            PricePerPerson = source.PricePerPerson,
            TotalEstimatedPrice = source.TotalEstimatedPrice,
            ShowPricesInPdf = source.ShowPricesInPdf,
            InclusionsText = source.InclusionsText,
            ExclusionsText = source.ExclusionsText,
            TermsText = source.TermsText,
            InternalNotes = source.InternalNotes,
            Status = "Draft",
            IsTemplate = asTemplate,
            TemplateName = asTemplate
                ? (!string.IsNullOrWhiteSpace(request?.TemplateName) ? request!.TemplateName.Trim() : source.Title)
                : null,
            CreatedAt = DateTime.UtcNow,
            UpdatedAt = DateTime.UtcNow
        };

        foreach (var srcDay in source.Days.OrderBy(d => d.DayNumber).ThenBy(d => d.SortOrder))
        {
            var clonedDay = new ItineraryDay
            {
                DayNumber = srcDay.DayNumber,
                Date = asTemplate ? null : srcDay.Date,
                Title = srcDay.Title,
                City = srcDay.City,
                Summary = srcDay.Summary,
                AccommodationName = srcDay.AccommodationName,
                RoomType = srcDay.RoomType,
                MealPlan = srcDay.MealPlan,
                TransportSummary = srcDay.TransportSummary,
                ImageUrl = srcDay.ImageUrl,
                SortOrder = srcDay.SortOrder
            };

            foreach (var act in srcDay.Activities.OrderBy(a => a.SortOrder))
            {
                clonedDay.Activities.Add(new ItineraryActivity
                {
                    SortOrder = act.SortOrder,
                    TimeSlot = act.TimeSlot,
                    Category = act.Category,
                    Title = act.Title,
                    Description = act.Description,
                    Location = act.Location,
                    RefDetails = act.RefDetails,
                    IsIncluded = act.IsIncluded
                });
            }

            clone.Days.Add(clonedDay);
        }

        _db.Itineraries.Add(clone);
        await _db.SaveChangesAsync(ct);

        return await ReloadOkAsync(userId, clone.Id, ct);
    }

    public async Task<ItineraryMutationResult> UpdateStatusAsync(long userId, long id, string status, CancellationToken ct = default)
    {
        var trimmed = (status ?? string.Empty).Trim();
        if (!AllowedStatuses.Contains(trimmed))
        {
            return ItineraryMutationResult.Invalid(new Dictionary<string, string[]>
            {
                ["status"] = ["Status must be Draft, Shared, Accepted, or Archived."]
            });
        }

        var entity = await _db.Itineraries
            .FirstOrDefaultAsync(x => x.Id == id && x.UserId == userId && x.DeletedAt == null, ct);

        if (entity == null) return ItineraryMutationResult.Missing();

        var normalized = NormalizeStatus(trimmed);
        var changed = !string.Equals(entity.Status, normalized, StringComparison.OrdinalIgnoreCase);
        entity.Status = normalized;
        entity.UpdatedAt = DateTime.UtcNow;

        await _db.SaveChangesAsync(ct);

        if (changed && entity.LeadId.HasValue && (normalized == "Shared" || normalized == "Accepted"))
        {
            await TryLogLeadActivityAsync(
                entity.LeadId.Value,
                userId,
                "Itinerary",
                $"Itinerary {entity.DocumentNumber} ({entity.Title}) marked as {normalized}.",
                ct);
        }

        return await ReloadOkAsync(userId, entity.Id, ct);
    }

    public async Task<bool> DeleteAsync(long userId, long id, CancellationToken ct = default)
    {
        var entity = await _db.Itineraries
            .FirstOrDefaultAsync(x => x.Id == id && x.UserId == userId && x.DeletedAt == null, ct);

        if (entity == null) return false;

        entity.DeletedAt = DateTime.UtcNow;
        entity.UpdatedAt = DateTime.UtcNow;
        await _db.SaveChangesAsync(ct);
        return true;
    }

    private IQueryable<Itinerary>? BuildLookupQuery(long userId, string idOrDoc)
    {
        if (string.IsNullOrWhiteSpace(idOrDoc)) return null;
        var clean = idOrDoc.Trim();
        var isNum = long.TryParse(clean, out var parsedId);

        return _db.Itineraries.Where(x =>
            x.UserId == userId &&
            x.DeletedAt == null &&
            ((isNum && x.Id == parsedId) || x.DocumentNumber == clean));
    }

    private async Task<ItineraryMutationResult> ReloadOkAsync(long userId, long id, CancellationToken ct)
    {
        var detail = await GetByIdAsync(userId, id.ToString(), ct);
        return detail == null ? ItineraryMutationResult.Missing() : ItineraryMutationResult.Ok(detail);
    }

    private async Task ApplyRequestAsync(Itinerary entity, UpsertItineraryRequest request, long userId, CancellationToken ct)
    {
        var clientType = request.IsTemplate ? "prospect" : NormalizeClientType(request.ClientType);
        long? validHeadId = null;
        long? validAgentId = null;

        if (clientType == "customer" && request.HeadId.HasValue && request.HeadId.Value > 0)
        {
            var head = await _db.Heads.AsNoTracking()
                .FirstOrDefaultAsync(h => h.Id == request.HeadId.Value && h.DeletedAt == null, ct);
            if (head != null)
            {
                validHeadId = head.Id;
                entity.ClientName = !string.IsNullOrWhiteSpace(request.ClientName)
                    ? request.ClientName.Trim()
                    : $"{head.FirstName} {head.LastName}".Trim();
                entity.ClientContact = !string.IsNullOrWhiteSpace(request.ClientContact)
                    ? request.ClientContact.Trim()
                    : head.MobileNo;
                entity.ClientEmail = !string.IsNullOrWhiteSpace(request.ClientEmail)
                    ? request.ClientEmail.Trim()
                    : head.Email;
            }
        }
        else if (clientType == "agent" && request.AgentId.HasValue && request.AgentId.Value > 0)
        {
            validAgentId = request.AgentId.Value;
        }

        if (!validHeadId.HasValue)
        {
            entity.ClientName = request.IsTemplate && string.IsNullOrWhiteSpace(request.ClientName)
                ? "Package Template"
                : request.ClientName.Trim();
            entity.ClientContact = NullIfWhiteSpace(request.ClientContact);
            entity.ClientEmail = NullIfWhiteSpace(request.ClientEmail);
        }

        long? validLeadId = null;
        if (request.LeadId.HasValue && request.LeadId.Value > 0)
        {
            var leadExists = await _db.Leads.AsNoTracking()
                .AnyAsync(l => l.Id == request.LeadId.Value && l.CreatedBy == userId, ct);
            if (leadExists) validLeadId = request.LeadId.Value;
        }

        var orderedDays = (request.Days ?? new List<UpsertItineraryDayRequest>())
            .OrderBy(d => d.DayNumber)
            .ThenBy(d => d.SortOrder)
            .ToList();

        var durationDays = request.DurationDays > 0 ? request.DurationDays : Math.Max(1, orderedDays.Count);
        var nights = request.Nights >= 0 ? request.Nights : Math.Max(0, durationDays - 1);
        DateTime? startDate = request.StartDate?.Date;
        DateTime? endDate = request.EndDate?.Date;
        if (startDate.HasValue && !endDate.HasValue)
        {
            endDate = startDate.Value.AddDays(Math.Max(0, durationDays - 1));
        }

        entity.HeadId = validHeadId;
        entity.AgentId = validAgentId;
        entity.LeadId = validLeadId;
        entity.QuotationId = request.QuotationId;
        entity.ClientType = clientType;
        entity.Title = request.Title.Trim();
        entity.Destinations = NullIfWhiteSpace(request.Destinations);
        entity.BannerImageUrl = NullIfWhiteSpace(request.BannerImageUrl);
        entity.StartDate = startDate;
        entity.EndDate = endDate;
        entity.DurationDays = durationDays;
        entity.Nights = nights;
        entity.AdultsCount = Math.Max(1, request.AdultsCount);
        entity.ChildrenCount = Math.Max(0, request.ChildrenCount);
        entity.TravelType = NullIfWhiteSpace(request.TravelType);
        entity.HotelCategory = NullIfWhiteSpace(request.HotelCategory);
        entity.Currency = string.IsNullOrWhiteSpace(request.Currency) ? "BHD" : request.Currency.Trim().ToUpperInvariant();
        entity.PricePerPerson = request.PricePerPerson;
        entity.TotalEstimatedPrice = request.TotalEstimatedPrice;
        entity.ShowPricesInPdf = request.ShowPricesInPdf;
        entity.InclusionsText = NullIfWhiteSpace(request.InclusionsText);
        entity.ExclusionsText = NullIfWhiteSpace(request.ExclusionsText);
        entity.TermsText = NullIfWhiteSpace(request.TermsText);
        entity.InternalNotes = NullIfWhiteSpace(request.InternalNotes);
        entity.Status = string.IsNullOrWhiteSpace(request.Status) ? "Draft" : NormalizeStatus(request.Status);
        entity.IsTemplate = request.IsTemplate;
        entity.TemplateName = request.IsTemplate
            ? (NullIfWhiteSpace(request.TemplateName) ?? entity.Title)
            : null;

        for (var i = 0; i < orderedDays.Count; i++)
        {
            var srcDay = orderedDays[i];
            var dayNo = i + 1;
            var dayDate = srcDay.Date?.Date ?? (startDate.HasValue ? startDate.Value.AddDays(dayNo - 1) : (DateTime?)null);

            var dayEntity = new ItineraryDay
            {
                DayNumber = dayNo,
                Date = dayDate,
                Title = srcDay.Title.Trim(),
                City = NullIfWhiteSpace(srcDay.City),
                Summary = NullIfWhiteSpace(srcDay.Summary),
                AccommodationName = NullIfWhiteSpace(srcDay.AccommodationName),
                RoomType = NullIfWhiteSpace(srcDay.RoomType),
                MealPlan = NullIfWhiteSpace(srcDay.MealPlan),
                TransportSummary = NullIfWhiteSpace(srcDay.TransportSummary),
                ImageUrl = NullIfWhiteSpace(srcDay.ImageUrl),
                SortOrder = i + 1
            };

            var acts = (srcDay.Activities ?? new List<UpsertItineraryActivityRequest>())
                .OrderBy(a => a.SortOrder)
                .ToList();

            for (var j = 0; j < acts.Count; j++)
            {
                var srcAct = acts[j];
                if (string.IsNullOrWhiteSpace(srcAct.Title)) continue;

                dayEntity.Activities.Add(new ItineraryActivity
                {
                    SortOrder = j + 1,
                    TimeSlot = NullIfWhiteSpace(srcAct.TimeSlot),
                    Category = NormalizeCategory(srcAct.Category),
                    Title = srcAct.Title.Trim(),
                    Description = NullIfWhiteSpace(srcAct.Description),
                    Location = NullIfWhiteSpace(srcAct.Location),
                    RefDetails = NullIfWhiteSpace(srcAct.RefDetails),
                    IsIncluded = srcAct.IsIncluded
                });
            }

            entity.Days.Add(dayEntity);
        }
    }

    private async Task TryLogLeadActivityAsync(long leadId, long userId, string type, string note, CancellationToken ct)
    {
        try
        {
            var lead = await _db.Leads.FirstOrDefaultAsync(l => l.Id == leadId && l.CreatedBy == userId, ct);
            if (lead == null) return;

            _db.LeadActivities.Add(new LeadActivity
            {
                LeadId = leadId,
                CreatedBy = userId,
                ActivityType = type,
                Note = note,
                CreatedAt = DateTime.UtcNow
            });
            await _db.SaveChangesAsync(ct);
        }
        catch
        {
            // Do not fail itinerary mutation if lead activity log fails
        }
    }

    private static Dictionary<string, string[]> ValidateRequest(UpsertItineraryRequest request)
    {
        var errors = new Dictionary<string, string[]>();

        if (string.IsNullOrWhiteSpace(request.Title))
        {
            errors["title"] = ["Itinerary title is required."];
        }

        if (!request.IsTemplate && string.IsNullOrWhiteSpace(request.ClientName))
        {
            errors["clientName"] = ["Client name is required."];
        }

        if (!string.IsNullOrWhiteSpace(request.Status) && !AllowedStatuses.Contains(request.Status.Trim()))
        {
            errors["status"] = ["Status must be Draft, Shared, Accepted, or Archived."];
        }

        if (request.Days == null || request.Days.Count == 0)
        {
            errors["days"] = ["At least one itinerary day is required."];
        }
        else
        {
            for (var i = 0; i < request.Days.Count; i++)
            {
                if (string.IsNullOrWhiteSpace(request.Days[i].Title))
                {
                    errors[$"days_{i}_title"] = [$"Day #{i + 1}: Title is required."];
                }
            }
        }

        if (request.PricePerPerson.HasValue && request.PricePerPerson.Value < 0)
        {
            errors["pricePerPerson"] = ["Price per person cannot be negative."];
        }

        if (request.TotalEstimatedPrice.HasValue && request.TotalEstimatedPrice.Value < 0)
        {
            errors["totalEstimatedPrice"] = ["Total estimated price cannot be negative."];
        }

        return errors;
    }

    private static ItineraryDetailResponse MapToDetailResponse(Itinerary x) =>
        new(
            x.Id,
            x.DocumentNumber,
            x.UserId,
            x.User?.Name ?? "Sales Representative",
            x.HeadId,
            x.AgentId,
            x.LeadId,
            x.QuotationId,
            x.ClientType,
            x.ClientName,
            x.ClientContact,
            x.ClientEmail,
            x.Title,
            x.Destinations,
            x.BannerImageUrl,
            x.StartDate,
            x.EndDate,
            x.DurationDays,
            x.Nights,
            x.AdultsCount,
            x.ChildrenCount,
            x.TravelType,
            x.HotelCategory,
            x.Currency,
            x.PricePerPerson,
            x.TotalEstimatedPrice,
            x.ShowPricesInPdf,
            x.InclusionsText,
            x.ExclusionsText,
            x.TermsText,
            x.InternalNotes,
            x.Status,
            x.IsTemplate,
            x.TemplateName,
            x.CreatedAt,
            x.UpdatedAt,
            x.Days
                .OrderBy(d => d.DayNumber)
                .ThenBy(d => d.SortOrder)
                .Select(d => new ItineraryDayDto(
                    d.Id,
                    d.DayNumber,
                    d.Date,
                    d.Title,
                    d.City,
                    d.Summary,
                    d.AccommodationName,
                    d.RoomType,
                    d.MealPlan,
                    d.TransportSummary,
                    d.ImageUrl,
                    d.SortOrder,
                    d.Activities
                        .OrderBy(a => a.SortOrder)
                        .Select(a => new ItineraryActivityDto(
                            a.Id,
                            a.SortOrder,
                            a.TimeSlot,
                            a.Category,
                            a.Title,
                            a.Description,
                            a.Location,
                            a.RefDetails,
                            a.IsIncluded
                        ))
                        .ToList()
                ))
                .ToList()
        );

    private static string NormalizeClientType(string? clientType)
    {
        var t = (clientType ?? "prospect").Trim().ToLowerInvariant();
        return t is "customer" or "agent" ? t : "prospect";
    }

    private static string NormalizeStatus(string status)
    {
        var s = status.Trim().ToLowerInvariant();
        return s switch
        {
            "shared" => "Shared",
            "accepted" => "Accepted",
            "archived" => "Archived",
            _ => "Draft"
        };
    }

    private static string NormalizeCategory(string? category)
    {
        var c = (category ?? "Tour").Trim();
        return AllowedCategories.FirstOrDefault(x => x.Equals(c, StringComparison.OrdinalIgnoreCase)) ?? "Tour";
    }

    private static string? NullIfWhiteSpace(string? val) =>
        string.IsNullOrWhiteSpace(val) ? null : val.Trim();
}
