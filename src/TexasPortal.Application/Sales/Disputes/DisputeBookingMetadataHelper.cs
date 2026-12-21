using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.EntityFrameworkCore;
using TexasPortal.Application.Persistence;

namespace TexasPortal.Application.Sales.Disputes;

public static class DisputeBookingMetadataHelper
{
    public sealed record BookingMetadata(
        string? DocumentNumber,
        string? ClientType,
        long? HeadId,
        string? HeadName,
        string? AgentName,
        string? ApplicantName,
        decimal? PayableAmount,
        decimal? ExpectedSupplierCost);

    public static string NormalizeCategory(string? disputableType)
    {
        var dt = (disputableType ?? string.Empty).Trim().ToLowerInvariant();
        if (dt.Contains("flight")) return "flight";
        if (dt.Contains("hotel")) return "hotel";
        if (dt.Contains("visa")) return "visa";
        if (dt.Contains("vfs")) return "vfs";
        if (dt.Contains("holiday")) return "holiday";
        if (dt.Contains("transport")) return "transport";
        if (dt.Contains("other")) return "other";
        return dt;
    }

    public static string FormatNames(IEnumerable<string?> names, string? fallback = null)
    {
        var distinct = names
            .Select(n => (n ?? string.Empty).Trim())
            .Where(n => !string.IsNullOrEmpty(n))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

        if (distinct.Count > 0)
            return string.Join(", ", distinct);

        return string.IsNullOrWhiteSpace(fallback) ? string.Empty : fallback.Trim();
    }

    private static string? FormatHeadName(string? firstName, string? lastName)
    {
        var full = string.Join(" ", new[] { firstName, lastName }.Where(s => !string.IsNullOrWhiteSpace(s))).Trim();
        return string.IsNullOrWhiteSpace(full) ? null : full;
    }

    private static string? ResolveAgentName(string? clientType, string? bookingAgent, long? agentId, string? headType, string? headName)
    {
        if (!string.IsNullOrWhiteSpace(bookingAgent))
            return bookingAgent.Trim();

        if (string.Equals(clientType, "agent", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(headType, "agent", StringComparison.OrdinalIgnoreCase))
        {
            if (!string.IsNullOrWhiteSpace(headName))
                return headName;
            if (agentId.HasValue && agentId.Value > 0)
                return $"Agent #{agentId.Value}";
        }

        return null;
    }

    public static async Task<Dictionary<(string Category, long Id), BookingMetadata>> ResolveAsync(
        ISalesPortalDbContext db,
        IEnumerable<(string DisputableType, long DisputableId)> refs,
        CancellationToken ct)
    {
        var result = new Dictionary<(string Category, long Id), BookingMetadata>();
        var grouped = refs
            .Select(r => (Category: NormalizeCategory(r.DisputableType), Id: r.DisputableId))
            .Where(r => r.Id > 0 && !string.IsNullOrEmpty(r.Category))
            .Distinct()
            .GroupBy(r => r.Category)
            .ToDictionary(g => g.Key, g => g.Select(x => x.Id).Distinct().ToList());

        if (grouped.TryGetValue("flight", out var flightIds) && flightIds.Count > 0)
        {
            var flights = await db.FlightBookings.AsNoTracking()
                .Where(b => flightIds.Contains(b.Id))
                .Select(b => new
                {
                    b.Id,
                    b.DocumentNumber,
                    b.ClientType,
                    b.HeadId,
                    HeadFirst = b.Head != null ? b.Head.FirstName : null,
                    HeadLast = b.Head != null ? b.Head.LastName : null,
                    HeadType = b.Head != null ? b.Head.Type : null,
                    b.Agent,
                    b.AgentId,
                    b.PayableAmount,
                    b.ExpectedSupplierCost,
                    Passengers = b.Passengers.OrderBy(p => p.Id).Select(p => p.PassengerName).ToList()
                })
                .ToListAsync(ct);

            foreach (var b in flights)
            {
                var headName = FormatHeadName(b.HeadFirst, b.HeadLast);
                var applicant = FormatNames(b.Passengers);
                result[("flight", b.Id)] = new BookingMetadata(
                    b.DocumentNumber,
                    b.ClientType,
                    b.HeadId,
                    headName,
                    ResolveAgentName(b.ClientType, b.Agent, b.AgentId, b.HeadType, headName),
                    string.IsNullOrWhiteSpace(applicant) ? null : applicant,
                    b.PayableAmount,
                    b.ExpectedSupplierCost);
            }
        }

        if (grouped.TryGetValue("hotel", out var hotelIds) && hotelIds.Count > 0)
        {
            var hotels = await db.HotelBookings.AsNoTracking()
                .Where(b => hotelIds.Contains(b.Id))
                .Select(b => new
                {
                    b.Id,
                    b.DocumentNumber,
                    b.ClientType,
                    b.HeadId,
                    HeadFirst = b.Head != null ? b.Head.FirstName : null,
                    HeadLast = b.Head != null ? b.Head.LastName : null,
                    HeadType = b.Head != null ? b.Head.Type : null,
                    b.Agent,
                    b.AgentId,
                    b.GuestName,
                    b.PayableAmount,
                    b.ExpectedSupplierCost,
                    Guests = b.Guests.OrderBy(g => g.Id).Select(g => g.GuestName).ToList()
                })
                .ToListAsync(ct);

            foreach (var b in hotels)
            {
                var headName = FormatHeadName(b.HeadFirst, b.HeadLast);
                var applicant = FormatNames(b.Guests, b.GuestName);
                result[("hotel", b.Id)] = new BookingMetadata(
                    b.DocumentNumber,
                    b.ClientType,
                    b.HeadId,
                    headName,
                    ResolveAgentName(b.ClientType, b.Agent, b.AgentId, b.HeadType, headName),
                    string.IsNullOrWhiteSpace(applicant) ? null : applicant,
                    b.PayableAmount,
                    b.ExpectedSupplierCost);
            }
        }

        if (grouped.TryGetValue("visa", out var visaIds) && visaIds.Count > 0)
        {
            var visas = await db.SalesVisaApplications.AsNoTracking()
                .Where(b => visaIds.Contains(b.Id))
                .Select(b => new
                {
                    b.Id,
                    b.DocumentNumber,
                    b.ClientType,
                    b.HeadId,
                    HeadFirst = b.Head != null ? b.Head.FirstName : null,
                    HeadLast = b.Head != null ? b.Head.LastName : null,
                    HeadType = b.Head != null ? b.Head.Type : null,
                    b.Agent,
                    b.AgentId,
                    b.PayableAmount,
                    b.ExpectedSupplierCost,
                    Applicants = b.Applicants.OrderBy(a => a.Id).Select(a => new { a.FName, a.LName }).ToList()
                })
                .ToListAsync(ct);

            foreach (var b in visas)
            {
                var headName = FormatHeadName(b.HeadFirst, b.HeadLast);
                var applicant = FormatNames(b.Applicants.Select(a =>
                    string.Join(" ", new[] { a.FName, a.LName }.Where(s => !string.IsNullOrWhiteSpace(s)))));
                result[("visa", b.Id)] = new BookingMetadata(
                    b.DocumentNumber,
                    b.ClientType,
                    b.HeadId,
                    headName,
                    ResolveAgentName(b.ClientType, b.Agent, b.AgentId, b.HeadType, headName),
                    string.IsNullOrWhiteSpace(applicant) ? null : applicant,
                    b.PayableAmount,
                    b.ExpectedSupplierCost);
            }
        }

        if (grouped.TryGetValue("vfs", out var vfsIds) && vfsIds.Count > 0)
        {
            var vfsList = await db.VfsAppointments.AsNoTracking()
                .Where(b => vfsIds.Contains(b.Id))
                .Select(b => new
                {
                    b.Id,
                    b.DocumentNumber,
                    b.ClientType,
                    b.HeadId,
                    HeadFirst = b.Head != null ? b.Head.FirstName : null,
                    HeadLast = b.Head != null ? b.Head.LastName : null,
                    HeadType = b.Head != null ? b.Head.Type : null,
                    b.Agent,
                    b.AgentId,
                    b.Name,
                    b.PayableAmount,
                    b.ExpectedSupplierCost,
                    Applicants = b.Applicants.OrderBy(a => a.Id).Select(a => a.Name).ToList()
                })
                .ToListAsync(ct);

            foreach (var b in vfsList)
            {
                var headName = FormatHeadName(b.HeadFirst, b.HeadLast);
                var applicant = FormatNames(b.Applicants, b.Name);
                result[("vfs", b.Id)] = new BookingMetadata(
                    b.DocumentNumber,
                    b.ClientType,
                    b.HeadId,
                    headName,
                    ResolveAgentName(b.ClientType, b.Agent, b.AgentId, b.HeadType, headName),
                    string.IsNullOrWhiteSpace(applicant) ? null : applicant,
                    b.PayableAmount,
                    b.ExpectedSupplierCost);
            }
        }

        if (grouped.TryGetValue("holiday", out var holidayIds) && holidayIds.Count > 0)
        {
            var holidays = await db.HolidayPackages.AsNoTracking()
                .Where(b => holidayIds.Contains(b.Id))
                .Select(b => new
                {
                    b.Id,
                    b.DocumentNumber,
                    b.ClientType,
                    b.HeadId,
                    HeadFirst = b.Head != null ? b.Head.FirstName : null,
                    HeadLast = b.Head != null ? b.Head.LastName : null,
                    HeadType = b.Head != null ? b.Head.Type : null,
                    b.Agent,
                    b.AgentId,
                    b.PassengerName,
                    b.PayableAmount,
                    b.ExpectedSupplierCost,
                    Passengers = b.Passengers.OrderBy(p => p.Id).Select(p => p.PassengerName).ToList()
                })
                .ToListAsync(ct);

            foreach (var b in holidays)
            {
                var headName = FormatHeadName(b.HeadFirst, b.HeadLast);
                var applicant = FormatNames(b.Passengers, b.PassengerName);
                result[("holiday", b.Id)] = new BookingMetadata(
                    b.DocumentNumber,
                    b.ClientType,
                    b.HeadId,
                    headName,
                    ResolveAgentName(b.ClientType, b.Agent, b.AgentId, b.HeadType, headName),
                    string.IsNullOrWhiteSpace(applicant) ? null : applicant,
                    b.PayableAmount,
                    b.ExpectedSupplierCost);
            }
        }

        if (grouped.TryGetValue("transport", out var transportIds) && transportIds.Count > 0)
        {
            var transports = await db.Transportations.AsNoTracking()
                .Where(b => transportIds.Contains(b.Id))
                .Select(b => new
                {
                    b.Id,
                    b.DocumentNumber,
                    b.ClientType,
                    b.HeadId,
                    HeadFirst = b.Head != null ? b.Head.FirstName : null,
                    HeadLast = b.Head != null ? b.Head.LastName : null,
                    HeadType = b.Head != null ? b.Head.Type : null,
                    b.Agent,
                    b.AgentId,
                    b.Name,
                    b.PayableAmount,
                    b.ExpectedSupplierCost,
                    Passengers = b.Passengers.OrderBy(p => p.Id).Select(p => p.Name).ToList()
                })
                .ToListAsync(ct);

            foreach (var b in transports)
            {
                var headName = FormatHeadName(b.HeadFirst, b.HeadLast);
                var applicant = FormatNames(b.Passengers, b.Name);
                result[("transport", b.Id)] = new BookingMetadata(
                    b.DocumentNumber,
                    b.ClientType,
                    b.HeadId,
                    headName,
                    ResolveAgentName(b.ClientType, b.Agent, b.AgentId, b.HeadType, headName),
                    string.IsNullOrWhiteSpace(applicant) ? null : applicant,
                    b.PayableAmount,
                    b.ExpectedSupplierCost);
            }
        }

        if (grouped.TryGetValue("other", out var otherIds) && otherIds.Count > 0)
        {
            var others = await db.OtherServices.AsNoTracking()
                .Where(b => otherIds.Contains(b.Id))
                .Select(b => new
                {
                    b.Id,
                    b.DocumentNumber,
                    b.ClientType,
                    b.HeadId,
                    HeadFirst = b.Head != null ? b.Head.FirstName : null,
                    HeadLast = b.Head != null ? b.Head.LastName : null,
                    HeadType = b.Head != null ? b.Head.Type : null,
                    b.Agent,
                    b.AgentId,
                    b.Name,
                    b.PayableAmount,
                    b.ExpectedSupplierCost,
                    Applicants = b.Applicants.OrderBy(a => a.Id).Select(a => a.Name).ToList()
                })
                .ToListAsync(ct);

            foreach (var b in others)
            {
                var headName = FormatHeadName(b.HeadFirst, b.HeadLast);
                var applicant = FormatNames(b.Applicants, b.Name);
                result[("other", b.Id)] = new BookingMetadata(
                    b.DocumentNumber,
                    b.ClientType,
                    b.HeadId,
                    headName,
                    ResolveAgentName(b.ClientType, b.Agent, b.AgentId, b.HeadType, headName),
                    string.IsNullOrWhiteSpace(applicant) ? null : applicant,
                    b.PayableAmount,
                    b.ExpectedSupplierCost);
            }
        }

        return result;
    }

    public sealed record MatchingDisputableIds(
        List<long> FlightIds,
        List<long> HotelIds,
        List<long> VisaIds,
        List<long> VfsIds,
        List<long> HolidayIds,
        List<long> TransportIds,
        List<long> OtherIds);

    public static async Task<MatchingDisputableIds> FindMatchingDisputableIdsAsync(
        ISalesPortalDbContext db,
        string rawTerm,
        CancellationToken ct)
    {
        var term = rawTerm.Trim().ToLower();

        var flightIds = await db.FlightBookings.AsNoTracking()
            .Where(b =>
                b.DocumentNumber.ToLower().Contains(term) ||
                (b.Agent != null && b.Agent.ToLower().Contains(term)) ||
                b.Passengers.Any(p => p.PassengerName.ToLower().Contains(term)))
            .Select(b => b.Id)
            .ToListAsync(ct);

        var hotelIds = await db.HotelBookings.AsNoTracking()
            .Where(b =>
                b.DocumentNumber.ToLower().Contains(term) ||
                (b.Agent != null && b.Agent.ToLower().Contains(term)) ||
                b.GuestName.ToLower().Contains(term) ||
                b.Guests.Any(g => g.GuestName.ToLower().Contains(term)))
            .Select(b => b.Id)
            .ToListAsync(ct);

        var visaIds = await db.SalesVisaApplications.AsNoTracking()
            .Where(b =>
                b.DocumentNumber.ToLower().Contains(term) ||
                (b.Agent != null && b.Agent.ToLower().Contains(term)) ||
                b.Applicants.Any(a => ((a.FName ?? "") + " " + (a.LName ?? "")).ToLower().Contains(term)))
            .Select(b => b.Id)
            .ToListAsync(ct);

        var vfsIds = await db.VfsAppointments.AsNoTracking()
            .Where(b =>
                b.DocumentNumber.ToLower().Contains(term) ||
                (b.Agent != null && b.Agent.ToLower().Contains(term)) ||
                b.Name.ToLower().Contains(term) ||
                b.Applicants.Any(a => a.Name.ToLower().Contains(term)))
            .Select(b => b.Id)
            .ToListAsync(ct);

        var holidayIds = await db.HolidayPackages.AsNoTracking()
            .Where(b =>
                b.DocumentNumber.ToLower().Contains(term) ||
                (b.Agent != null && b.Agent.ToLower().Contains(term)) ||
                b.PassengerName.ToLower().Contains(term) ||
                b.Passengers.Any(p => p.PassengerName.ToLower().Contains(term)))
            .Select(b => b.Id)
            .ToListAsync(ct);

        var transportIds = await db.Transportations.AsNoTracking()
            .Where(b =>
                b.DocumentNumber.ToLower().Contains(term) ||
                (b.Agent != null && b.Agent.ToLower().Contains(term)) ||
                (b.Name != null && b.Name.ToLower().Contains(term)) ||
                b.Passengers.Any(p => p.Name.ToLower().Contains(term)))
            .Select(b => b.Id)
            .ToListAsync(ct);

        var otherIds = await db.OtherServices.AsNoTracking()
            .Where(b =>
                b.DocumentNumber.ToLower().Contains(term) ||
                (b.Agent != null && b.Agent.ToLower().Contains(term)) ||
                (b.Name != null && b.Name.ToLower().Contains(term)) ||
                b.Applicants.Any(a => a.Name.ToLower().Contains(term)))
            .Select(b => b.Id)
            .ToListAsync(ct);

        return new MatchingDisputableIds(flightIds, hotelIds, visaIds, vfsIds, holidayIds, transportIds, otherIds);
    }
}
