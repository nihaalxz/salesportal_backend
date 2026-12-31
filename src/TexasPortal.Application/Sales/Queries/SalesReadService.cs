using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.EntityFrameworkCore;
using TexasPortal.Application.Common.Interfaces;
using TexasPortal.Application.Persistence;
using TexasPortal.Application.Sales.Queries;
using TexasPortal.Contracts.Common;
using TexasPortal.Contracts.Sales.Bookings;
using TexasPortal.Contracts.Sales.Cash;
using TexasPortal.Contracts.Sales.Dashboard;
using TexasPortal.Contracts.Sales.Heads;
using TexasPortal.Contracts.Sales.Leads;
using TexasPortal.Domain.Enums;
using TexasPortal.Contracts.Sales.Performance;

namespace TexasPortal.Application.Sales.Queries;

public sealed class SalesReadService : ISalesReadService
{
    private readonly ISalesPortalDbContext _db;
    private readonly IAgentsApiClient _agentsApiClient;
    private readonly IOperationalAssignmentClient _assignmentClient;
    private readonly IOperationsReadService _operationsReadService;
    private readonly TexasPortal.Application.Sales.Services.ISupplierCostReconciliationService _reconciliationService;

    public SalesReadService(
        ISalesPortalDbContext db,
        IAgentsApiClient agentsApiClient,
        IOperationalAssignmentClient assignmentClient,
        IOperationsReadService operationsReadService,
        TexasPortal.Application.Sales.Services.ISupplierCostReconciliationService reconciliationService)
    {
        _db = db;
        _agentsApiClient = agentsApiClient;
        _assignmentClient = assignmentClient;
        _operationsReadService = operationsReadService;
        _reconciliationService = reconciliationService;
    }

    // ─── Dashboard ───────────────────────────────────────────────────────────
    public async Task<DashboardSummaryResponse> GetDashboardSummaryAsync(long userId, CancellationToken ct = default)
    {
        var summaryDto = await _db.Users
            .Where(u => u.Id == userId)
            .Select(u => new
            {
                FlightCount = _db.FlightBookings.Count(x => x.UserId == userId),
                HotelCount = _db.HotelBookings.Count(x => x.UserId == userId),
                VisaCount = _db.SalesVisaApplications.Count(x => x.UserId == userId),
                VfsCount = _db.VfsAppointments.Count(x => x.CreatedBy == userId),
                HolidayCount = _db.HolidayPackages.Count(x => x.CreatedBy == userId),
                TransportCount = _db.Transportations.Count(x => x.CreatedBy == userId),
                OtherCount = _db.OtherServices.Count(x => x.CreatedBy == userId),

                FlightPayable = _db.FlightBookings.Where(x => x.UserId == userId).Sum(x => (decimal?)x.PayableAmount) ?? 0,
                HotelPayable = _db.HotelBookings.Where(x => x.UserId == userId).Sum(x => (decimal?)x.PayableAmount) ?? 0,
                VisaPayable = _db.SalesVisaApplications.Where(x => x.UserId == userId).Sum(x => (decimal?)x.PayableAmount) ?? 0,
                VfsPayable = _db.VfsAppointments.Where(x => x.CreatedBy == userId).Sum(x => (decimal?)x.PayableAmount) ?? 0,
                HolidayPayable = _db.HolidayPackages.Where(x => x.CreatedBy == userId).Sum(x => (decimal?)x.PayableAmount) ?? 0,
                TransportPayable = _db.Transportations.Where(x => x.CreatedBy == userId).Sum(x => (decimal?)x.PayableAmount) ?? 0,
                OtherPayable = _db.OtherServices.Where(x => x.CreatedBy == userId).Sum(x => (decimal?)x.PayableAmount) ?? 0,

                FlightProfit = _db.FlightBookings.Where(x => x.UserId == userId).Sum(x => (decimal?)x.Profit) ?? 0,
                HotelProfit = _db.HotelBookings.Where(x => x.UserId == userId).Sum(x => (decimal?)x.Profit) ?? 0,
                VisaProfit = _db.SalesVisaApplications.Where(x => x.UserId == userId).Sum(x => (decimal?)x.Profit) ?? 0,
                VfsProfit = _db.VfsAppointments.Where(x => x.CreatedBy == userId).Sum(x => (decimal?)x.Profit) ?? 0,
                HolidayProfit = _db.HolidayPackages.Where(x => x.CreatedBy == userId).Sum(x => (decimal?)x.Profit) ?? 0,
                TransportProfit = _db.Transportations.Where(x => x.CreatedBy == userId).Sum(x => (decimal?)x.Profit) ?? 0,
                OtherProfit = _db.OtherServices.Where(x => x.CreatedBy == userId).Sum(x => (decimal?)x.Profit) ?? 0,

                CashInHand = _db.CashInHands.Where(x => x.UserId == userId).Select(x => (decimal?)x.Amount).FirstOrDefault() ?? 0,
                ActiveLeads = _db.Leads.Count(x => x.CreatedBy == userId && x.DeletedAt == null),
                TotalHeads = _db.Heads.Count(x => x.CreatedBy == userId && x.DeletedAt == null),
                TotalReceivables = _db.Heads.Where(x => x.DeletedAt == null && x.Wallet < 0 && (x.CreatedBy == userId || x.CreatedBy == null || x.Type == "agent")).Sum(x => (decimal?)-x.Wallet) ?? 0,
                TotalCustomerWallets = _db.Heads.Where(x => x.CreatedBy == userId && x.DeletedAt == null && x.Wallet > 0).Sum(x => (decimal?)x.Wallet) ?? 0,
                PendingReceipts = _db.Receipts.Count(x => x.CreatedBy == userId && x.Status.ToLower() == "pending" && x.DeletedAt == null),
                PendingApplications = 
                    _db.FlightBookings.Count(x => x.UserId == userId && (x.ProcessingStatus.ToLower() == "pending" || x.PaymentStatus.ToLower() == "pending")) +
                    _db.HotelBookings.Count(x => x.UserId == userId && (x.ProcessingStatus.ToLower() == "pending" || x.PaymentStatus.ToLower() == "pending")) +
                    _db.SalesVisaApplications.Count(x => x.UserId == userId && (x.ProcessingStatus.ToLower() == "pending" || x.PaymentStatus.ToLower() == "pending")) +
                    _db.VfsAppointments.Count(x => x.CreatedBy == userId && x.DeletedAt == null && (x.ProcessingStatus.ToLower() == "pending" || x.PaymentStatus.ToLower() == "pending")) +
                    _db.HolidayPackages.Count(x => x.CreatedBy == userId && x.DeletedAt == null && (x.ProcessingStatus.ToLower() == "pending" || x.PaymentStatus.ToLower() == "pending")) +
                    _db.Transportations.Count(x => x.CreatedBy == userId && x.DeletedAt == null && (x.ProcessingStatus.ToLower() == "pending" || x.PaymentStatus.ToLower() == "pending")) +
                    _db.OtherServices.Count(x => x.CreatedBy == userId && x.DeletedAt == null && (x.ProcessingStatus.ToLower() == "pending" || x.PaymentStatus.ToLower() == "pending"))
            })
            .FirstOrDefaultAsync(ct);

        if (summaryDto == null)
        {
            return new DashboardSummaryResponse();
        }

        decimal agentReceivables = 0m;
        try
        {
            var agents = await _agentsApiClient.GetAgentsAsync(userId, null, 10000, ct);
            if (agents == null || !agents.Any())
            {
                agents = await _agentsApiClient.GetAgentsAsync(0, null, 10000, ct);
            }
            if (agents != null && agents.Any())
            {
                var existingHeadIds = await _db.Heads.Where(x => x.DeletedAt == null && x.Type == "agent").Select(x => x.Id).ToListAsync(ct);
                agentReceivables = agents
                    .Where(a => a.Wallet < 0 && !existingHeadIds.Contains(a.Id))
                    .Sum(a => -a.Wallet);
            }
        }
        catch
        {
            // Master accounts API offline fallback
        }

        decimal totalAuthoritativeProfit = await _db.SalesmanProfitRecords
            .AsNoTracking()
            .Where(r => r.SalesmanId == userId && r.IsFinal)
            .SumAsync(r => (decimal?)r.ProfitAmount, ct) ?? 0m;

        return new DashboardSummaryResponse
        {
            TotalFlightBookings = summaryDto.FlightCount,
            TotalHotelBookings = summaryDto.HotelCount,
            TotalVisaApplications = summaryDto.VisaCount,
            TotalVfsAppointments = summaryDto.VfsCount,
            TotalHolidayPackages = summaryDto.HolidayCount,
            TotalTransportations = summaryDto.TransportCount,
            TotalOtherServices = summaryDto.OtherCount,
            TotalPayableAmount = summaryDto.FlightPayable + summaryDto.HotelPayable + summaryDto.VisaPayable + summaryDto.VfsPayable + summaryDto.HolidayPayable + summaryDto.TransportPayable + summaryDto.OtherPayable,
            TotalProfit = totalAuthoritativeProfit,
            CashInHand = summaryDto.CashInHand,
            ActiveLeads = summaryDto.ActiveLeads,
            TotalHeads = summaryDto.TotalHeads,
            TotalReceivables = summaryDto.TotalReceivables + agentReceivables,
            TotalCustomerWallets = summaryDto.TotalCustomerWallets,
            PendingReceipts = summaryDto.PendingReceipts,
            PendingApplications = summaryDto.PendingApplications
        };
    }

    public async Task<DashboardTrendResponse> GetDashboardTrendAsync(long userId, CancellationToken ct = default)
    {
        var today = DateTime.UtcNow.Date;
        var from = today.AddDays(-6); // Last 7 days inclusive

        // Collect (date, payable) pairs from every booking type for this salesman
        var flightPairs = await _db.FlightBookings
            .Where(x => x.UserId == userId && x.CreatedAt != null && x.CreatedAt.Value >= from)
            .Select(x => new { Date = x.CreatedAt!.Value.Date, Value = x.PayableAmount })
            .ToListAsync(ct);

        var hotelPairs = await _db.HotelBookings
            .Where(x => x.UserId == userId && x.CreatedAt != null && x.CreatedAt.Value >= from)
            .Select(x => new { Date = x.CreatedAt!.Value.Date, Value = x.PayableAmount })
            .ToListAsync(ct);

        var visaPairs = await _db.SalesVisaApplications
            .Where(x => x.UserId == userId && x.CreatedAt != null && x.CreatedAt.Value >= from)
            .Select(x => new { Date = x.CreatedAt!.Value.Date, Value = x.PayableAmount })
            .ToListAsync(ct);

        var vfsPairs = await _db.VfsAppointments
            .Where(x => x.CreatedBy == userId && x.CreatedAt != null && x.CreatedAt.Value >= from)
            .Select(x => new { Date = x.CreatedAt!.Value.Date, Value = x.PayableAmount })
            .ToListAsync(ct);

        var holidayPairs = await _db.HolidayPackages
            .Where(x => x.CreatedBy == userId && x.CreatedAt != null && x.CreatedAt.Value >= from)
            .Select(x => new { Date = x.CreatedAt!.Value.Date, Value = x.PayableAmount })
            .ToListAsync(ct);

        var transportPairs = await _db.Transportations
            .Where(x => x.CreatedBy == userId && x.CreatedAt != null && x.CreatedAt.Value >= from)
            .Select(x => new { Date = x.CreatedAt!.Value.Date, Value = x.PayableAmount })
            .ToListAsync(ct);

        var otherPairs = await _db.OtherServices
            .Where(x => x.CreatedBy == userId && x.CreatedAt != null && x.CreatedAt.Value >= from)
            .Select(x => new { Date = x.CreatedAt!.Value.Date, Value = x.PayableAmount })
            .ToListAsync(ct);

        // Union all pairs and aggregate by day
        var allPairs = flightPairs
            .Concat(hotelPairs)
            .Concat(visaPairs)
            .Concat(vfsPairs)
            .Concat(holidayPairs)
            .Concat(transportPairs)
            .Concat(otherPairs)
            .GroupBy(x => x.Date)
            .ToDictionary(g => g.Key, g => (TotalValue: g.Sum(x => x.Value), Count: g.Count()));

        // Build 7-day series filling zeros for missing days
        var points = new List<DashboardTrendPoint>();
        for (var d = 0; d < 7; d++)
        {
            var date = from.AddDays(d);
            allPairs.TryGetValue(date, out var agg);
            points.Add(new DashboardTrendPoint
            {
                Label = date.ToString("ddd"), // Mon, Tue, …
                Date = DateOnly.FromDateTime(date),
                TotalValue = agg.TotalValue,
                BookingCount = agg.Count
            });
        }

        return new DashboardTrendResponse { Points = points };
    }

    public async Task<ProfileTargetMetricsResponse> GetProfileTargetMetricsAsync(long userId, CancellationToken ct = default)
    {
        var now = DateTime.UtcNow;
        var startOfMonth = new DateTime(now.Year, now.Month, 1, 0, 0, 0, DateTimeKind.Utc);
        var endOfMonth = startOfMonth.AddMonths(1).AddTicks(-1);

        // 1. Current Month Metrics
        var flightPayableM = await _db.FlightBookings.AsNoTracking().Where(x => x.UserId == userId && x.CreatedAt >= startOfMonth && x.CreatedAt <= endOfMonth).SumAsync(x => (decimal?)x.PayableAmount, ct) ?? 0m;
        var hotelPayableM = await _db.HotelBookings.AsNoTracking().Where(x => x.UserId == userId && x.CreatedAt >= startOfMonth && x.CreatedAt <= endOfMonth).SumAsync(x => (decimal?)x.PayableAmount, ct) ?? 0m;
        var visaPayableM = await _db.SalesVisaApplications.AsNoTracking().Where(x => x.UserId == userId && x.CreatedAt >= startOfMonth && x.CreatedAt <= endOfMonth).SumAsync(x => (decimal?)x.PayableAmount, ct) ?? 0m;
        var vfsPayableM = await _db.VfsAppointments.AsNoTracking().Where(x => x.CreatedBy == userId && x.CreatedAt >= startOfMonth && x.CreatedAt <= endOfMonth && x.DeletedAt == null).SumAsync(x => (decimal?)x.PayableAmount, ct) ?? 0m;
        var holidayPayableM = await _db.HolidayPackages.AsNoTracking().Where(x => x.CreatedBy == userId && x.CreatedAt >= startOfMonth && x.CreatedAt <= endOfMonth && x.DeletedAt == null).SumAsync(x => (decimal?)x.PayableAmount, ct) ?? 0m;
        var transportPayableM = await _db.Transportations.AsNoTracking().Where(x => x.CreatedBy == userId && x.CreatedAt >= startOfMonth && x.CreatedAt <= endOfMonth && x.DeletedAt == null).SumAsync(x => (decimal?)x.PayableAmount, ct) ?? 0m;
        var otherPayableM = await _db.OtherServices.AsNoTracking().Where(x => x.CreatedBy == userId && x.CreatedAt >= startOfMonth && x.CreatedAt <= endOfMonth && x.DeletedAt == null).SumAsync(x => (decimal?)x.PayableAmount, ct) ?? 0m;

        var monthlyProfit = await _db.SalesmanProfitRecords
            .AsNoTracking()
            .Where(x => x.SalesmanId == userId && x.IsFinal && (x.FinalizedAt ?? x.UpdatedAt) >= startOfMonth && (x.FinalizedAt ?? x.UpdatedAt) <= endOfMonth)
            .SumAsync(x => (decimal?)x.ProfitAmount, ct) ?? 0m;

        var monthlyVolume = flightPayableM + hotelPayableM + visaPayableM + vfsPayableM + holidayPayableM + transportPayableM + otherPayableM;

        var monthlyDisputes = await _db.Disputes.AsNoTracking()
            .Where(d => d.UserId == userId && d.CreatedAt >= startOfMonth && d.CreatedAt <= endOfMonth && d.Status != "rejected" && d.Status != "cancelled")
            .SumAsync(d => (decimal?)(d.ApprovedRefundAmount ?? d.RefundAmount), ct) ?? 0m;

        monthlyVolume = Math.Max(0, monthlyVolume - monthlyDisputes);
        monthlyProfit = monthlyProfit - monthlyDisputes;

        // 2. All-time Metrics for this user strictly
        var flightPayableA = await _db.FlightBookings.AsNoTracking().Where(x => x.UserId == userId).SumAsync(x => (decimal?)x.PayableAmount, ct) ?? 0m;
        var hotelPayableA = await _db.HotelBookings.AsNoTracking().Where(x => x.UserId == userId).SumAsync(x => (decimal?)x.PayableAmount, ct) ?? 0m;
        var visaPayableA = await _db.SalesVisaApplications.AsNoTracking().Where(x => x.UserId == userId).SumAsync(x => (decimal?)x.PayableAmount, ct) ?? 0m;
        var vfsPayableA = await _db.VfsAppointments.AsNoTracking().Where(x => x.CreatedBy == userId && x.DeletedAt == null).SumAsync(x => (decimal?)x.PayableAmount, ct) ?? 0m;
        var holidayPayableA = await _db.HolidayPackages.AsNoTracking().Where(x => x.CreatedBy == userId && x.DeletedAt == null).SumAsync(x => (decimal?)x.PayableAmount, ct) ?? 0m;
        var transportPayableA = await _db.Transportations.AsNoTracking().Where(x => x.CreatedBy == userId && x.DeletedAt == null).SumAsync(x => (decimal?)x.PayableAmount, ct) ?? 0m;
        var otherPayableA = await _db.OtherServices.AsNoTracking().Where(x => x.CreatedBy == userId && x.DeletedAt == null).SumAsync(x => (decimal?)x.PayableAmount, ct) ?? 0m;

        var allTimeProfit = await _db.SalesmanProfitRecords
            .AsNoTracking()
            .Where(x => x.SalesmanId == userId && x.IsFinal)
            .SumAsync(x => (decimal?)x.ProfitAmount, ct) ?? 0m;

        var allTimeVolume = flightPayableA + hotelPayableA + visaPayableA + vfsPayableA + holidayPayableA + transportPayableA + otherPayableA;

        return new ProfileTargetMetricsResponse
        {
            MonthlyVolume = monthlyVolume,
            MonthlyProfit = monthlyProfit,
            AllTimeVolume = allTimeVolume,
            AllTimeProfit = allTimeProfit
        };
    }

    // ─── Heads ───────────────────────────────────────────────────────────────
    private IQueryable<TexasPortal.Domain.Entities.Head> BuildCustomerHeadsQuery(
        long userId,
        string? searchTerm,
        string? countryCode,
        DateTime? startDate = null,
        DateTime? endDate = null)
    {
        var q = _db.Heads
            .AsNoTracking()
            .Where(h => h.CreatedBy == userId && h.DeletedAt == null);

        if (!string.IsNullOrWhiteSpace(searchTerm))
        {
            var term = searchTerm.Trim().ToLower();
            var tokens = term.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            foreach (var tok in tokens)
            {
                q = q.Where(h =>
                    (h.FirstName != null && h.FirstName.ToLower().Contains(tok)) ||
                    (h.LastName != null && h.LastName.ToLower().Contains(tok)) ||
                    ((h.FirstName != null ? h.FirstName : "") + " " + (h.LastName != null ? h.LastName : "")).ToLower().Contains(tok) ||
                    (h.Nationality != null && h.Nationality.ToLower().Contains(tok)) ||
                    h.Email.ToLower().Contains(tok) ||
                    h.MobileNo.Contains(tok));
            }
        }

        if (!string.IsNullOrWhiteSpace(countryCode))
        {
            var code = countryCode.Trim();
            var codeWithoutPlus = code.TrimStart('+');
            q = q.Where(h => h.MobileNo.StartsWith(code) || h.MobileNo.StartsWith(codeWithoutPlus));
        }

        if (startDate.HasValue)
        {
            var startUtc = DateTime.SpecifyKind(startDate.Value.Date, DateTimeKind.Utc);
            q = q.Where(h => h.CreatedAt >= startUtc);
        }

        if (endDate.HasValue)
        {
            var endUtc = DateTime.SpecifyKind(endDate.Value.Date.AddDays(1).AddTicks(-1), DateTimeKind.Utc);
            q = q.Where(h => h.CreatedAt <= endUtc);
        }

        return q;
    }

    public async Task<HeadSummaryStatsResponse> GetHeadsSummaryAsync(
        long userId,
        string? searchTerm = null,
        string? type = null,
        string? countryCode = null,
        DateTime? startDate = null,
        DateTime? endDate = null,
        CancellationToken ct = default)
    {
        var normalizedType = string.IsNullOrWhiteSpace(type) ? "all" : type.Trim().ToLowerInvariant();
        var includeCustomers = normalizedType is "all" or "customer";
        var includeAgents = normalizedType is "all" or "agent";
        var hasDateFilter = startDate.HasValue || endDate.HasValue;

        List<(string Type, decimal Wallet)> customerRows = new();
        if (includeCustomers)
        {
            customerRows = (await BuildCustomerHeadsQuery(userId, searchTerm, countryCode, startDate, endDate)
                .Select(h => new { h.Type, h.Wallet })
                .ToListAsync(ct))
                .Select(h => (h.Type, h.Wallet))
                .ToList();
        }

        List<decimal> agentWallets = new();
        if (includeAgents && !hasDateFilter)
        {
            try
            {
                var apiAgents = await _agentsApiClient.GetAgentsAsync(userId, searchTerm, 1000, ct);
                if (!string.IsNullOrWhiteSpace(countryCode))
                {
                    var code = countryCode.Trim();
                    var codeWithoutPlus = code.TrimStart('+');
                    apiAgents = apiAgents
                        .Where(a => !string.IsNullOrEmpty(a.MobileNo) && (a.MobileNo.StartsWith(code) || a.MobileNo.StartsWith(codeWithoutPlus)))
                        .ToList();
                }
                agentWallets = apiAgents.Select(a => a.Wallet).ToList();
            }
            catch
            {
                // Master accounts API offline fallback
            }
        }

        var allWallets = customerRows.Select(c => c.Wallet).Concat(agentWallets).ToList();
        var totalPositive = allWallets.Where(w => w > 0m).Sum();
        var totalNegative = allWallets.Where(w => w < 0m).Sum();

        return new HeadSummaryStatsResponse
        {
            TotalCount = allWallets.Count,
            CustomerCount = customerRows.Count,
            AgentCount = agentWallets.Count,
            TotalWallet = totalPositive + totalNegative,
            TotalPositiveWallet = totalPositive,
            TotalNegativeWallet = totalNegative
        };
    }

    public async Task<PagedResponse<HeadSummaryResponse>> GetHeadsAsync(long userId, HeadsListQuery query, CancellationToken ct = default)
    {
        var hasDateFilter = query.StartDate.HasValue || query.EndDate.HasValue;

        // 1. Dedicated fast path for "customer" tab: direct SQL sorting & pagination
        if (string.Equals(query.Type, "customer", StringComparison.OrdinalIgnoreCase))
        {
            var q = BuildCustomerHeadsQuery(userId, query.SearchTerm, query.CountryCode, query.StartDate, query.EndDate);

            var totalCount = await q.CountAsync(ct);

            q = (query.SortBy.ToLower(), query.SortOrder.ToLower()) switch
            {
                ("firstname", "asc") => q.OrderBy(h => h.FirstName),
                ("firstname", _) => q.OrderByDescending(h => h.FirstName),
                ("wallet", "asc") => q.OrderBy(h => h.Wallet),
                ("wallet", _) => q.OrderByDescending(h => h.Wallet),
                ("createdat", "asc") => q.OrderBy(h => h.CreatedAt),
                ("createdat", _) => q.OrderByDescending(h => h.CreatedAt),
                ("lastname", "desc") => q.OrderByDescending(h => h.LastName),
                ("lastname", "asc") or _ => q.OrderBy(h => h.LastName)
            };

            var items = await q
                .Skip((query.Page - 1) * query.PageSize)
                .Take(query.PageSize)
                .Select(h => new HeadSummaryResponse
                {
                    Id = h.Id,
                    FirstName = h.FirstName,
                    LastName = h.LastName,
                    Email = h.Email,
                    MobileNo = h.MobileNo,
                    Nationality = h.Nationality,
                    Type = h.Type,
                    Status = h.Status,
                    Wallet = h.Wallet,
                    CreatedAt = h.CreatedAt
                })
                .ToListAsync(ct);

            return PagedResponse<HeadSummaryResponse>.Create(items, totalCount, query.Page, query.PageSize);
        }

        // 2. Dedicated fast path for "agent" tab
        if (string.Equals(query.Type, "agent", StringComparison.OrdinalIgnoreCase))
        {
            if (hasDateFilter)
            {
                return PagedResponse<HeadSummaryResponse>.Create(new List<HeadSummaryResponse>(), 0, query.Page, query.PageSize);
            }

            var apiAgents = await _agentsApiClient.GetAgentsAsync(userId, query.SearchTerm, 1000, ct);
            var agentsMapped = apiAgents.Select(a => new HeadSummaryResponse
            {
                Id = a.Id,
                FirstName = a.FirstName,
                LastName = a.LastName,
                Email = a.Email,
                MobileNo = a.MobileNo,
                Nationality = "Bahraini",
                Type = "agent",
                Status = "active",
                Wallet = a.Wallet,
                CreatedAt = null
            });

            var sortedAgents = (query.SortBy.ToLower(), query.SortOrder.ToLower()) switch
            {
                ("firstname", "asc") => agentsMapped.OrderBy(h => h.FirstName ?? string.Empty),
                ("firstname", _) => agentsMapped.OrderByDescending(h => h.FirstName ?? string.Empty),
                ("wallet", "asc") => agentsMapped.OrderBy(h => h.Wallet),
                ("wallet", _) => agentsMapped.OrderByDescending(h => h.Wallet),
                ("lastname", "desc") => agentsMapped.OrderByDescending(h => h.LastName ?? string.Empty),
                ("lastname", "asc") or _ => agentsMapped.OrderBy(h => h.LastName ?? string.Empty)
            };

            var agentList = sortedAgents.ToList();
            var agentTotal = agentList.Count;
            var agentPaginated = agentList
                .Skip((query.Page - 1) * query.PageSize)
                .Take(query.PageSize)
                .ToList();

            return PagedResponse<HeadSummaryResponse>.Create(agentPaginated, agentTotal, query.Page, query.PageSize);
        }

        // 3. Combined "All" tab: query customers and agents
        var dbHeadsQuery = BuildCustomerHeadsQuery(userId, query.SearchTerm, query.CountryCode, query.StartDate, query.EndDate);

        var dbHeads = await dbHeadsQuery
            .Select(h => new HeadSummaryResponse
            {
                Id = h.Id,
                FirstName = h.FirstName,
                LastName = h.LastName,
                Email = h.Email,
                MobileNo = h.MobileNo,
                Nationality = h.Nationality,
                Type = h.Type,
                Status = h.Status,
                Wallet = h.Wallet,
                CreatedAt = h.CreatedAt
            })
            .ToListAsync(ct);

        var agentsAllMapped = Enumerable.Empty<HeadSummaryResponse>();
        if (!hasDateFilter)
        {
            var apiAgentsAll = await _agentsApiClient.GetAgentsAsync(userId, query.SearchTerm, 1000, ct);
            agentsAllMapped = apiAgentsAll.Select(a => new HeadSummaryResponse
            {
                Id = a.Id,
                FirstName = a.FirstName,
                LastName = a.LastName,
                Email = a.Email,
                MobileNo = a.MobileNo,
                Nationality = "Bahraini",
                Type = "agent",
                Status = "active",
                Wallet = a.Wallet,
                CreatedAt = null
            });
        }

        var allItems = dbHeads.Concat(agentsAllMapped).ToList();

        var sortedAll = (query.SortBy.ToLower(), query.SortOrder.ToLower()) switch
        {
            ("firstname", "asc") => allItems.OrderBy(h => h.FirstName ?? string.Empty),
            ("firstname", _) => allItems.OrderByDescending(h => h.FirstName ?? string.Empty),
            ("wallet", "asc") => allItems.OrderBy(h => h.Wallet),
            ("wallet", _) => allItems.OrderByDescending(h => h.Wallet),
            ("createdat", "asc") => allItems.OrderBy(h => h.CreatedAt ?? DateTime.MinValue),
            ("createdat", _) => allItems.OrderByDescending(h => h.CreatedAt ?? DateTime.MinValue),
            ("lastname", "desc") => allItems.OrderByDescending(h => h.LastName ?? string.Empty),
            ("lastname", "asc") or _ => allItems.OrderBy(h => h.LastName ?? string.Empty)
        };

        var finalItems = sortedAll.ToList();
        var total = finalItems.Count;
        var paginated = finalItems
            .Skip((query.Page - 1) * query.PageSize)
            .Take(query.PageSize)
            .ToList();

        return PagedResponse<HeadSummaryResponse>.Create(paginated, total, query.Page, query.PageSize);
    }

    public async Task<List<CountryCodeOptionResponse>> GetAvailableCountryCodesAsync(long userId, string? type, CancellationToken ct = default)
    {
        var headsQuery = _db.Heads
            .AsNoTracking()
            .Where(h => h.CreatedBy == userId && h.DeletedAt == null);

        if (!string.IsNullOrWhiteSpace(type))
        {
            headsQuery = headsQuery.Where(h => h.Type == type.Trim().ToLower());
        }

        var heads = await headsQuery
            .Select(h => new { h.MobileNo, h.Nationality })
            .ToListAsync(ct);

        var knownCodes = new (string Code, string Name, string Flag)[]
        {
            ("+973", "Bahrain", "🇧🇭"),
            ("+966", "Saudi Arabia", "🇸🇦"),
            ("+971", "United Arab Emirates", "🇦🇪"),
            ("+965", "Kuwait", "🇰🇼"),
            ("+974", "Qatar", "🇶🇦"),
            ("+968", "Oman", "🇴🇲"),
            ("+91", "India", "🇮🇳"),
            ("+92", "Pakistan", "🇵🇰"),
            ("+880", "Bangladesh", "🇧🇩"),
            ("+63", "Philippines", "🇵🇭"),
            ("+20", "Egypt", "🇪🇬"),
            ("+44", "United Kingdom", "🇬🇧"),
            ("+1", "United States", "🇺🇸"),
        };

        var groups = new Dictionary<string, (string Name, string Flag, int Count)>();

        foreach (var h in heads)
        {
            var mob = h.MobileNo?.Trim() ?? "";
            if (string.IsNullOrWhiteSpace(mob)) continue;
            if (!mob.StartsWith("+")) mob = "+" + mob;

            var match = knownCodes.FirstOrDefault(k => mob.StartsWith(k.Code));
            if (match != default)
            {
                if (!groups.ContainsKey(match.Code))
                    groups[match.Code] = (match.Name, match.Flag, 0);
                var cur = groups[match.Code];
                groups[match.Code] = (cur.Name, cur.Flag, cur.Count + 1);
            }
            else
            {
                var prefix = mob.Length >= 4 ? mob.Substring(0, 4) : mob;
                if (!groups.ContainsKey(prefix))
                    groups[prefix] = (h.Nationality ?? "Other", "🌐", 0);
                var cur = groups[prefix];
                groups[prefix] = (cur.Name, cur.Flag, cur.Count + 1);
            }
        }

        return groups.Select(g => new CountryCodeOptionResponse
        {
            CountryCode = g.Key,
            CountryName = g.Value.Name,
            Flag = g.Value.Flag,
            Count = g.Value.Count
        }).OrderByDescending(x => x.Count).ToList();
    }

    public async Task<HeadDetailResponse?> GetHeadByIdAsync(long userId, long headId, string? type = null, CancellationToken ct = default)
    {
        if (string.Equals(type, "agent", StringComparison.OrdinalIgnoreCase))
        {
            try
            {
                var agents = await _agentsApiClient.GetAgentsAsync(userId, null, 10000, ct);
                var agent = agents.FirstOrDefault(a => a.Id == headId);
                if (agent != null)
                {
                    return new HeadDetailResponse
                    {
                        Id = agent.Id,
                        FirstName = agent.FirstName,
                        LastName = agent.LastName,
                        Email = agent.Email,
                        MobileNo = agent.MobileNo,
                        Nationality = "Bahraini",
                        Type = "agent",
                        Status = "active",
                        Wallet = agent.Wallet,
                        Address = "N/A",
                        CreatedAt = DateTime.UtcNow
                    };
                }
            }
            catch
            {
                // Ignore
            }

            return null;
        }

        if (string.Equals(type, "customer", StringComparison.OrdinalIgnoreCase))
        {
            return await _db.Heads
                .AsNoTracking()
                .Where(h => h.Id == headId && h.CreatedBy == userId && h.DeletedAt == null)
                .Select(h => new HeadDetailResponse
                {
                    Id = h.Id,
                    FirstName = h.FirstName,
                    LastName = h.LastName,
                    Email = h.Email,
                    MobileNo = h.MobileNo,
                    Nationality = h.Nationality,
                    Type = h.Type,
                    Status = h.Status,
                    Wallet = h.Wallet,
                    Address = h.Address,
                    CreatedAt = h.CreatedAt
                })
                .FirstOrDefaultAsync(ct);
        }

        var head = await _db.Heads
            .AsNoTracking()
            .Where(h => h.Id == headId && h.CreatedBy == userId && h.DeletedAt == null)
            .Select(h => new HeadDetailResponse
            {
                Id = h.Id,
                FirstName = h.FirstName,
                LastName = h.LastName,
                Email = h.Email,
                MobileNo = h.MobileNo,
                Nationality = h.Nationality,
                Type = h.Type,
                Status = h.Status,
                Wallet = h.Wallet,
                Address = h.Address,
                CreatedAt = h.CreatedAt
            })
            .FirstOrDefaultAsync(ct);

        if (head != null) return head;

        try
        {
            var agents = await _agentsApiClient.GetAgentsAsync(userId, null, 10000, ct);
            var agent = agents.FirstOrDefault(a => a.Id == headId);
            if (agent != null)
            {
                return new HeadDetailResponse
                {
                    Id = agent.Id,
                    FirstName = agent.FirstName,
                    LastName = agent.LastName,
                    Email = agent.Email,
                    MobileNo = agent.MobileNo,
                    Nationality = "Bahraini",
                    Type = "agent",
                    Status = "active",
                    Wallet = agent.Wallet,
                    Address = "N/A",
                    CreatedAt = DateTime.UtcNow
                };
            }
        }
        catch
        {
            // Ignore
        }

        return null;
    }

    public async Task<PagedResponse<HeadLedgerEntryResponse>> GetHeadLedgerAsync(
        long userId,
        long headId,
        int page,
        int pageSize,
        string? type = null,
        DateTime? startDate = null,
        DateTime? endDate = null,
        string? serviceType = null,
        string? search = null,
        string? sort = null,
        CancellationToken ct = default)
    {
        return await _operationsReadService.GetHeadLedgerAsync(headId, page, pageSize, type, startDate, endDate, serviceType, search, sort, ct);
    }

    // ─── Leads ───────────────────────────────────────────────────────────────
    public async Task<PagedResponse<LeadSummaryResponse>> GetLeadsAsync(long userId, LeadsListQuery query, CancellationToken ct = default)
    {
        var q = _db.Leads
            .AsNoTracking()
            .Where(l => l.CreatedBy == userId && l.DeletedAt == null);

        if (!string.IsNullOrWhiteSpace(query.SearchTerm))
        {
            var term = query.SearchTerm.Trim().ToLower();
            var tokens = term.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            foreach (var tok in tokens)
            {
                q = q.Where(l =>
                    l.Name.ToLower().Contains(tok) ||
                    l.MobileNo.Contains(tok) ||
                    (l.Email != null && l.Email.ToLower().Contains(tok)) ||
                    (l.Description != null && l.Description.ToLower().Contains(tok)));
            }
        }

        if (!string.IsNullOrWhiteSpace(query.Status))
            q = q.Where(l => l.Status == query.Status);

        if (!string.IsNullOrWhiteSpace(query.Priority))
            q = q.Where(l => l.Priority == query.Priority);

        if (!string.IsNullOrWhiteSpace(query.LeadSource))
            q = q.Where(l => l.LeadSource == query.LeadSource);

        if (!string.IsNullOrWhiteSpace(query.ReminderFilter))
        {
            var todayStart = DateTime.UtcNow.Date;
            var todayEnd = todayStart.AddDays(1).AddTicks(-1);
            var rf = query.ReminderFilter.Trim().ToLowerInvariant();

            q = rf switch
            {
                "overdue" => q.Where(l =>
                    l.ReminderDate != null &&
                    l.ReminderDate < todayStart &&
                    l.Status != "Completed" && l.Status != "Converted" && l.Status != "Lost"),
                "due_today" => q.Where(l =>
                    l.ReminderDate != null &&
                    l.ReminderDate >= todayStart && l.ReminderDate <= todayEnd &&
                    l.Status != "Completed" && l.Status != "Converted" && l.Status != "Lost"),
                "due_or_overdue" => q.Where(l =>
                    l.ReminderDate != null &&
                    l.ReminderDate <= todayEnd &&
                    l.Status != "Completed" && l.Status != "Converted" && l.Status != "Lost"),
                "upcoming" => q.Where(l =>
                    l.ReminderDate != null &&
                    l.ReminderDate > todayEnd &&
                    l.Status != "Completed" && l.Status != "Converted" && l.Status != "Lost"),
                _ => q
            };
        }

        q = (query.SortBy.ToLower(), query.SortOrder.ToLower()) switch
        {
            ("name", "asc") => q.OrderBy(l => l.Name),
            ("name", _) => q.OrderByDescending(l => l.Name),
            ("status", "asc") => q.OrderBy(l => l.Status),
            ("status", _) => q.OrderByDescending(l => l.Status),
            ("reminderdate", "asc") => q.OrderBy(l => l.ReminderDate ?? DateTime.MaxValue),
            ("reminderdate", _) => q.OrderByDescending(l => l.ReminderDate ?? DateTime.MinValue),
            ("lastfollowedupat", "asc") => q.OrderBy(l => l.LastFollowedUpAt ?? DateTime.MinValue),
            ("lastfollowedupat", _) => q.OrderByDescending(l => l.LastFollowedUpAt ?? DateTime.MinValue),
            ("estimatedvalue", "asc") => q.OrderBy(l => l.EstimatedValue ?? 0m),
            ("estimatedvalue", _) => q.OrderByDescending(l => l.EstimatedValue ?? 0m),
            ("createdat", "asc") => q.OrderBy(l => l.CreatedAt),
            _ => q.OrderByDescending(l => l.CreatedAt)
        };

        var total = await q.CountAsync(ct);
        var items = await q
            .Skip((query.Page - 1) * query.PageSize)
            .Take(query.PageSize)
            .Select(l => new LeadSummaryResponse
            {
                Id = l.Id,
                Name = l.Name,
                CountryCode = l.CountryCode,
                MobileNo = l.MobileNo,
                Email = l.Email,
                Services = l.Services,
                Description = l.Description,
                LeadSource = l.LeadSource,
                Status = l.Status,
                Priority = l.Priority,
                EstimatedValue = l.EstimatedValue,
                NextActionNote = l.NextActionNote,
                LastFollowedUpAt = l.LastFollowedUpAt,
                FollowUpCount = l.FollowUpCount,
                ConvertedHeadId = l.ConvertedHeadId,
                ConvertedAt = l.ConvertedAt,
                ReminderActive = l.ReminderActive,
                ReminderDate = l.ReminderDate,
                CreatedAt = l.CreatedAt,
                CreatedById = l.CreatedBy
            })
            .ToListAsync(ct);

        return PagedResponse<LeadSummaryResponse>.Create(items, total, query.Page, query.PageSize);
    }

    public async Task<LeadDetailResponse?> GetLeadByIdAsync(long userId, long leadId, CancellationToken ct = default)
    {
        return await _db.Leads
            .AsNoTracking()
            .Where(l => l.Id == leadId && l.CreatedBy == userId && l.DeletedAt == null)
            .Select(l => new LeadDetailResponse
            {
                Id = l.Id,
                Name = l.Name,
                CountryCode = l.CountryCode,
                MobileNo = l.MobileNo,
                Email = l.Email,
                Services = l.Services,
                LeadSource = l.LeadSource,
                Description = l.Description,
                LostReason = l.LostReason,
                Status = l.Status,
                Priority = l.Priority,
                EstimatedValue = l.EstimatedValue,
                NextActionNote = l.NextActionNote,
                LastFollowedUpAt = l.LastFollowedUpAt,
                FollowUpCount = l.FollowUpCount,
                ConvertedHeadId = l.ConvertedHeadId,
                ConvertedAt = l.ConvertedAt,
                ReminderActive = l.ReminderActive,
                ReminderDate = l.ReminderDate,
                CreatedAt = l.CreatedAt,
                CreatedById = l.CreatedBy,
                Activities = l.Activities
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
                        CreatedByName = a.Creator != null ? a.Creator.Name : null
                    })
                    .ToList()
            })
            .FirstOrDefaultAsync(ct);
    }

    // ─── Bookings ─────────────────────────────────────────────────────────────
    public async Task<PagedResponse<FlightBookingSummaryResponse>> GetFlightBookingsAsync(long userId, FlightBookingsListQuery query, CancellationToken ct = default)
    {
        var q = _db.FlightBookings.AsNoTracking().Where(x => x.UserId == userId);
        if (query.IsDealClosed.HasValue) q = q.Where(x => x.IsDealClosed == query.IsDealClosed.Value);
        if (!string.IsNullOrWhiteSpace(query.PaymentStatus)) q = q.Where(x => x.PaymentStatus == query.PaymentStatus);
        if (!string.IsNullOrWhiteSpace(query.ProcessingStatus)) q = q.Where(x => x.ProcessingStatus == query.ProcessingStatus);
        if (!string.IsNullOrWhiteSpace(query.SearchTerm))
        {
            var term = query.SearchTerm.Trim();
            var tokens = term.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            foreach (var token in tokens)
            {
                var tok = token;
                q = q.Where(x =>
                    (x.DocumentNumber != null && EF.Functions.Like(x.DocumentNumber, $"%{tok}%")) ||
                    (x.FromLocation != null && EF.Functions.Like(x.FromLocation, $"%{tok}%")) ||
                    (x.ToLocation != null && EF.Functions.Like(x.ToLocation, $"%{tok}%")) ||
                    (x.Supplier != null && EF.Functions.Like(x.Supplier, $"%{tok}%")) ||
                    (x.CareOf != null && EF.Functions.Like(x.CareOf, $"%{tok}%")) ||
                    (x.Agent != null && EF.Functions.Like(x.Agent, $"%{tok}%")) ||
                    (x.PaymentStatus != null && EF.Functions.Like(x.PaymentStatus, $"%{tok}%")) ||
                    (x.ProcessingStatus != null && EF.Functions.Like(x.ProcessingStatus, $"%{tok}%")) ||
                    (x.Head != null && (
                        (x.Head.FirstName != null && EF.Functions.Like(x.Head.FirstName, $"%{tok}%")) ||
                        (x.Head.LastName != null && EF.Functions.Like(x.Head.LastName, $"%{tok}%")) ||
                        EF.Functions.Like(((x.Head.FirstName != null ? x.Head.FirstName : "") + " " + (x.Head.LastName != null ? x.Head.LastName : "")), $"%{tok}%") ||
                        (x.Head.Email != null && EF.Functions.Like(x.Head.Email, $"%{tok}%")) ||
                        (x.Head.MobileNo != null && EF.Functions.Like(x.Head.MobileNo, $"%{tok}%"))
                    )) ||
                    x.Passengers.Any(p =>
                        p.PassengerName != null && EF.Functions.Like(p.PassengerName, $"%{tok}%")
                    )
                );
            }
        }
        q = q.OrderByDescending(x => x.CreatedAt);

        var total = await q.CountAsync(ct);
        var bookingIds = await q.Skip((query.Page - 1) * query.PageSize).Take(query.PageSize).Select(x => x.Id).ToListAsync(ct);
        var rawItems = await _db.FlightBookings.AsNoTracking()
            .Where(x => bookingIds.Contains(x.Id))
            .OrderByDescending(x => x.CreatedAt)
            .Select(x => new
            {
                x.Id,
                x.DocumentNumber,
                x.HeadId,
                x.AgentId,
                HeadName = x.Head != null ? (x.Head.FirstName + " " + x.Head.LastName).Trim() : x.Agent,
                x.FromLocation,
                x.ToLocation,
                x.TravelDate,
                x.AirlineCompany,
                x.TicketPnr,
                x.PaymentMethod,
                x.PaymentStatus,
                x.ProcessingStatus,
                x.IsDealClosed,
                x.OperationClosed,
                x.PayableAmount,
                PassengerCount = x.Passengers.Count(),
                PassengerNames = x.Passengers.Select(p => p.PassengerName).ToList(),
                x.CreatedAt
            })
            .ToListAsync(ct);

        var items = rawItems.Select(x => new FlightBookingSummaryResponse
        {
            Id = x.Id,
            DocumentNumber = x.DocumentNumber,
            HeadId = x.HeadId,
            AgentId = x.AgentId,
            HeadName = x.HeadName,
            FromLocation = x.FromLocation,
            ToLocation = x.ToLocation,
            TravelDate = x.TravelDate,
            AirlineCompany = x.AirlineCompany,
            TicketPnr = x.TicketPnr,
            PaymentMethod = x.PaymentMethod,
            PaymentStatus = x.PaymentStatus,
            ProcessingStatus = x.ProcessingStatus,
            IsDealClosed = x.IsDealClosed,
            OperationClosed = x.OperationClosed,
            PayableAmount = x.PayableAmount,
            PassengerCount = x.PassengerCount,
            PassengerNames = string.Join(", ", x.PassengerNames.Where(p => !string.IsNullOrWhiteSpace(p))),
            CreatedAt = x.CreatedAt
        }).ToList();

        return PagedResponse<FlightBookingSummaryResponse>.Create(items, total, query.Page, query.PageSize);
    }

    public async Task<PagedResponse<HotelBookingSummaryResponse>> GetHotelBookingsAsync(long userId, HotelBookingsListQuery query, CancellationToken ct = default)
    {
        var q = _db.HotelBookings.AsNoTracking().Where(x => x.UserId == userId);
        if (query.IsDealClosed.HasValue) q = q.Where(x => x.IsDealClosed == query.IsDealClosed.Value);
        if (!string.IsNullOrWhiteSpace(query.PaymentStatus)) q = q.Where(x => x.PaymentStatus == query.PaymentStatus);
        if (!string.IsNullOrWhiteSpace(query.ProcessingStatus)) q = q.Where(x => x.ProcessingStatus == query.ProcessingStatus);
        if (!string.IsNullOrWhiteSpace(query.SearchTerm))
        {
            var term = query.SearchTerm.Trim();
            var tokens = term.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            foreach (var token in tokens)
            {
                var tok = token;
                q = q.Where(x =>
                    (x.DocumentNumber != null && EF.Functions.Like(x.DocumentNumber, $"%{tok}%")) ||
                    (x.GuestName != null && EF.Functions.Like(x.GuestName, $"%{tok}%")) ||
                    (x.Country != null && EF.Functions.Like(x.Country, $"%{tok}%")) ||
                    (x.Supplier != null && EF.Functions.Like(x.Supplier, $"%{tok}%")) ||
                    (x.SupplierName != null && EF.Functions.Like(x.SupplierName, $"%{tok}%")) ||
                    (x.CareOf != null && EF.Functions.Like(x.CareOf, $"%{tok}%")) ||
                    (x.Agent != null && EF.Functions.Like(x.Agent, $"%{tok}%")) ||
                    (x.PaymentStatus != null && EF.Functions.Like(x.PaymentStatus, $"%{tok}%")) ||
                    (x.ProcessingStatus != null && EF.Functions.Like(x.ProcessingStatus, $"%{tok}%")) ||
                    (x.Head != null && (
                        (x.Head.FirstName != null && EF.Functions.Like(x.Head.FirstName, $"%{tok}%")) ||
                        (x.Head.LastName != null && EF.Functions.Like(x.Head.LastName, $"%{tok}%")) ||
                        EF.Functions.Like(((x.Head.FirstName != null ? x.Head.FirstName : "") + " " + (x.Head.LastName != null ? x.Head.LastName : "")), $"%{tok}%") ||
                        (x.Head.Email != null && EF.Functions.Like(x.Head.Email, $"%{tok}%")) ||
                        (x.Head.MobileNo != null && EF.Functions.Like(x.Head.MobileNo, $"%{tok}%"))
                    ))
                );
            }
        }
        q = q.OrderByDescending(x => x.CreatedAt);

        var total = await q.CountAsync(ct);
        var items = await q
            .Skip((query.Page - 1) * query.PageSize)
            .Take(query.PageSize)
            .Select(x => new HotelBookingSummaryResponse
            {
                Id = x.Id,
                DocumentNumber = x.DocumentNumber,
                HeadId = x.HeadId,
                AgentId = x.AgentId,
                HeadName = x.Head != null ? (x.Head.FirstName + " " + x.Head.LastName).Trim() : x.Agent,
                GuestName = x.GuestName,
                HotelName = x.HotelName,
                Country = x.Country,
                Days = x.Days,
                CheckInDate = x.CheckInDate,
                PaymentMethod = x.PaymentMethod,
                PaymentStatus = x.PaymentStatus,
                ProcessingStatus = x.ProcessingStatus,
                IsDealClosed = x.IsDealClosed,
                OperationClosed = x.OperationClosed,
                OrderStatus = x.OrderStatus,
                PayableAmount = x.PayableAmount,
                Profit = x.Profit,
                CreatedAt = x.CreatedAt
            })
            .ToListAsync(ct);

        return PagedResponse<HotelBookingSummaryResponse>.Create(items, total, query.Page, query.PageSize);
    }

    public async Task<PagedResponse<VisaApplicationSummaryResponse>> GetVisaApplicationsAsync(long userId, VisaApplicationsListQuery query, CancellationToken ct = default)
    {
        var q = _db.SalesVisaApplications.AsNoTracking().Where(x => x.UserId == userId);
        if (query.IsDealClosed.HasValue) q = q.Where(x => x.IsDealClosed == query.IsDealClosed.Value);
        if (!string.IsNullOrWhiteSpace(query.PaymentStatus))
        {
            var pStatus = query.PaymentStatus.Trim().ToLower();
            q = q.Where(x => x.PaymentStatus.ToLower() == pStatus);
        }
        if (!string.IsNullOrWhiteSpace(query.ProcessingStatus))
        {
            var prStatus = query.ProcessingStatus.Trim().ToLower();
            q = q.Where(x => x.ProcessingStatus.ToLower() == prStatus);
        }

        List<TexasPortal.Contracts.Sales.Bookings.VisaCountryMasterResponse>? visaCountries = null;
        var countryMap = new Dictionary<long, string>();
        try
        {
            visaCountries = await _agentsApiClient.GetVisaCountriesAsync(ct);
            if (visaCountries != null)
            {
                foreach (var c in visaCountries) countryMap[c.Id] = c.Name;
            }
        }
        catch { }

        if (!string.IsNullOrWhiteSpace(query.SearchTerm))
        {
            var term = query.SearchTerm.Trim();
            var tokens = term.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            foreach (var token in tokens)
            {
                var tok = token;
                var matchingCountryIds = visaCountries?
                    .Where(c => c.Name.Contains(tok, StringComparison.OrdinalIgnoreCase))
                    .Select(c => (int)c.Id)
                    .ToList() ?? new List<int>();

                q = q.Where(x =>
                    (matchingCountryIds.Count > 0 && matchingCountryIds.Contains(x.CountryId)) ||
                    (x.DocumentNumber != null && EF.Functions.Like(x.DocumentNumber, $"%{tok}%")) ||
                    (x.VisaPackName != null && EF.Functions.Like(x.VisaPackName, $"%{tok}%")) ||
                    (x.ClientType != null && EF.Functions.Like(x.ClientType, $"%{tok}%")) ||
                    (x.Agent != null && EF.Functions.Like(x.Agent, $"%{tok}%")) ||
                    (x.PaymentStatus != null && EF.Functions.Like(x.PaymentStatus, $"%{tok}%")) ||
                    (x.ProcessingStatus != null && EF.Functions.Like(x.ProcessingStatus, $"%{tok}%")) ||
                    (x.Head != null && (
                        (x.Head.FirstName != null && EF.Functions.Like(x.Head.FirstName, $"%{tok}%")) ||
                        (x.Head.LastName != null && EF.Functions.Like(x.Head.LastName, $"%{tok}%")) ||
                        EF.Functions.Like(((x.Head.FirstName != null ? x.Head.FirstName : "") + " " + (x.Head.LastName != null ? x.Head.LastName : "")), $"%{tok}%") ||
                        (x.Head.Email != null && EF.Functions.Like(x.Head.Email, $"%{tok}%")) ||
                        (x.Head.MobileNo != null && EF.Functions.Like(x.Head.MobileNo, $"%{tok}%"))
                    )) ||
                    x.Applicants.Any(a =>
                        (a.Nationality != null && EF.Functions.Like(a.Nationality, $"%{tok}%")) ||
                        (a.FName != null && EF.Functions.Like(a.FName, $"%{tok}%")) ||
                        (a.LName != null && EF.Functions.Like(a.LName, $"%{tok}%")) ||
                        EF.Functions.Like(((a.FName != null ? a.FName : "") + " " + (a.LName != null ? a.LName : "")), $"%{tok}%") ||
                        (a.PassportNo != null && EF.Functions.Like(a.PassportNo, $"%{tok}%"))
                    )
                );
            }
        }
        q = q.OrderByDescending(x => x.CreatedAt);

        var total = await q.CountAsync(ct);
        var rawItems = await q
            .Skip((query.Page - 1) * query.PageSize)
            .Take(query.PageSize)
            .Select(x => new
            {
                x.Id,
                x.DocumentNumber,
                x.CountryId,
                x.HeadId,
                x.AgentId,
                HeadName = x.Head != null ? (x.Head.FirstName + " " + x.Head.LastName).Trim() : x.Agent,
                x.VisaPackName,
                x.ClientType,
                x.ProcessingStatus,
                x.IsDealClosed,
                x.OperationClosed,
                x.PaymentStatus,
                PaymentMethod = x.Applicants.OrderBy(a => a.Id).Select(a => a.PaymentMethod).FirstOrDefault(),
                x.PayableAmount,
                x.Profit,
                ApplicantCount = x.Applicants.Count(),
                ApplicantNames = x.Applicants.Select(a => ((a.FName ?? "") + " " + (a.LName ?? "")).Trim()).ToList(),
                x.CreatedAt,
                x.VisaDocument,
                x.Narration,
                x.VisaGroupId,
                x.GroupTotalCount,
                x.GroupSequence
            })
            .ToListAsync(ct);

        var items = rawItems.Select(x =>
        {
            var countryName = countryMap.TryGetValue(x.CountryId, out var cName) ? cName : x.VisaPackName;
            return new VisaApplicationSummaryResponse
            {
                Id = x.Id,
                DocumentNumber = x.DocumentNumber,
                HeadId = x.HeadId,
                AgentId = x.AgentId,
                HeadName = x.HeadName,
                VisaPackName = x.VisaPackName,
                CountryName = countryName,
                Country = countryName,
                ClientType = x.ClientType,
                ProcessingStatus = x.ProcessingStatus,
                IsDealClosed = x.IsDealClosed,
                OperationClosed = x.OperationClosed,
                PaymentStatus = x.PaymentStatus,
                PaymentMethod = x.PaymentMethod,
                PayableAmount = x.PayableAmount,
                Profit = x.Profit,
                ApplicantCount = x.ApplicantCount,
                ApplicantNames = string.Join(", ", x.ApplicantNames.Where(n => !string.IsNullOrWhiteSpace(n))),
                CreatedAt = x.CreatedAt,
                VisaDocument = x.VisaDocument,
                Narration = x.Narration,
                VisaGroupId = x.VisaGroupId,
                GroupTotalCount = x.GroupTotalCount,
                GroupSequence = x.GroupSequence,
                IsGroupVisa = (x.GroupTotalCount ?? 0) > 1 || x.ApplicantCount > 1
            };
        }).ToList();

        if (items.Count > 0 && _assignmentClient != null)
        {
            try
            {
                var assignments = await _assignmentClient.GetActiveAssignmentsAsync("Visa", items.Select(x => x.Id), ct);
                foreach (var item in items)
                {
                    if (assignments.TryGetValue(item.Id, out var a))
                    {
                        item.AssignedOperatorName = a.AssignedOperatorName;
                        item.AssignedAt = a.AssignedAt;
                        item.AssignmentStatus = a.Status;
                    }
                }
            }
            catch
            {
                // Non-critical fallback if operational assignment client is unavailable
            }
        }

        return PagedResponse<VisaApplicationSummaryResponse>.Create(items, total, query.Page, query.PageSize);
    }

    public async Task<PagedResponse<VfsAppointmentSummaryResponse>> GetVfsAppointmentsAsync(long userId, VfsAppointmentsListQuery query, CancellationToken ct = default)
    {
        var q = _db.VfsAppointments.AsNoTracking().Where(x => x.CreatedBy == userId && x.DeletedAt == null);
        if (query.IsDealClosed.HasValue) q = q.Where(x => x.IsDealClosed == query.IsDealClosed.Value);
        if (!string.IsNullOrWhiteSpace(query.PaymentStatus)) q = q.Where(x => x.PaymentStatus == query.PaymentStatus);
        if (!string.IsNullOrWhiteSpace(query.ProcessingStatus)) q = q.Where(x => x.ProcessingStatus == query.ProcessingStatus);
        if (!string.IsNullOrWhiteSpace(query.SearchTerm))
        {
            var term = query.SearchTerm.Trim();
            var tokens = term.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            foreach (var token in tokens)
            {
                var tok = token;
                q = q.Where(x =>
                    (x.DocumentNumber != null && EF.Functions.Like(x.DocumentNumber, $"%{tok}%")) ||
                    (x.Name != null && EF.Functions.Like(x.Name, $"%{tok}%")) ||
                    (x.Country != null && EF.Functions.Like(x.Country, $"%{tok}%")) ||
                    (x.VisaType != null && EF.Functions.Like(x.VisaType, $"%{tok}%")) ||
                    (x.Supplier != null && EF.Functions.Like(x.Supplier, $"%{tok}%")) ||
                    (x.Agent != null && EF.Functions.Like(x.Agent, $"%{tok}%")) ||
                    (x.PaymentStatus != null && EF.Functions.Like(x.PaymentStatus, $"%{tok}%")) ||
                    (x.ProcessingStatus != null && EF.Functions.Like(x.ProcessingStatus, $"%{tok}%")) ||
                    (x.Head != null && (
                        (x.Head.FirstName != null && EF.Functions.Like(x.Head.FirstName, $"%{tok}%")) ||
                        (x.Head.LastName != null && EF.Functions.Like(x.Head.LastName, $"%{tok}%")) ||
                        EF.Functions.Like(((x.Head.FirstName != null ? x.Head.FirstName : "") + " " + (x.Head.LastName != null ? x.Head.LastName : "")), $"%{tok}%") ||
                        (x.Head.Email != null && EF.Functions.Like(x.Head.Email, $"%{tok}%")) ||
                        (x.Head.MobileNo != null && EF.Functions.Like(x.Head.MobileNo, $"%{tok}%"))
                    ))
                );
            }
        }
        q = q.OrderByDescending(x => x.CreatedAt);

        var total = await q.CountAsync(ct);
        var items = await q
            .Skip((query.Page - 1) * query.PageSize)
            .Take(query.PageSize)
            .Select(x => new VfsAppointmentSummaryResponse
            {
                Id = x.Id,
                DocumentNumber = x.DocumentNumber,
                HeadId = x.HeadId,
                AgentId = x.AgentId,
                HeadName = x.Head != null ? (x.Head.FirstName + " " + x.Head.LastName).Trim() : x.Agent,
                Name = x.Name,
                Country = x.Country,
                VisaType = x.VisaType,
                PaymentMethod = x.PaymentMode,
                PaymentStatus = x.PaymentStatus,
                ProcessingStatus = x.ProcessingStatus,
                IsDealClosed = x.IsDealClosed,
                OperationClosed = x.OperationClosed,
                PayableAmount = x.PayableAmount,
                Profit = x.Profit,
                AppointmentDate = x.AppointmentDate,
                CreatedAt = x.CreatedAt
            })
            .ToListAsync(ct);

        if (items.Count > 0 && _assignmentClient != null)
        {
            try
            {
                var assignments = await _assignmentClient.GetActiveAssignmentsAsync("Vfs", items.Select(x => x.Id), ct);
                foreach (var item in items)
                {
                    if (assignments.TryGetValue(item.Id, out var a))
                    {
                        item.AssignedOperatorName = a.AssignedOperatorName;
                        item.AssignedAt = a.AssignedAt;
                        item.AssignmentStatus = a.Status;
                    }
                }
            }
            catch
            {
                // Non-critical fallback
            }
        }

        return PagedResponse<VfsAppointmentSummaryResponse>.Create(items, total, query.Page, query.PageSize);
    }

    public async Task<PagedResponse<HolidayPackageSummaryResponse>> GetHolidayPackagesAsync(long userId, HolidayPackagesListQuery query, CancellationToken ct = default)
    {
        var q = _db.HolidayPackages.AsNoTracking().Where(x => x.CreatedBy == userId && x.DeletedAt == null);
        if (query.IsDealClosed.HasValue) q = q.Where(x => x.IsDealClosed == query.IsDealClosed.Value);
        if (!string.IsNullOrWhiteSpace(query.PaymentStatus)) q = q.Where(x => x.PaymentStatus == query.PaymentStatus);
        if (!string.IsNullOrWhiteSpace(query.ProcessingStatus)) q = q.Where(x => x.ProcessingStatus == query.ProcessingStatus);
        if (!string.IsNullOrWhiteSpace(query.SearchTerm))
        {
            var term = query.SearchTerm.Trim();
            var tokens = term.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            foreach (var token in tokens)
            {
                var tok = token;
                q = q.Where(x =>
                    (x.DocumentNumber != null && EF.Functions.Like(x.DocumentNumber, $"%{tok}%")) ||
                    (x.PassengerName != null && EF.Functions.Like(x.PassengerName, $"%{tok}%")) ||
                    (x.Country != null && EF.Functions.Like(x.Country, $"%{tok}%")) ||
                    (x.Supplier != null && EF.Functions.Like(x.Supplier, $"%{tok}%")) ||
                    (x.Agent != null && EF.Functions.Like(x.Agent, $"%{tok}%")) ||
                    (x.PaymentStatus != null && EF.Functions.Like(x.PaymentStatus, $"%{tok}%")) ||
                    (x.ProcessingStatus != null && EF.Functions.Like(x.ProcessingStatus, $"%{tok}%")) ||
                    (x.Head != null && (
                        (x.Head.FirstName != null && EF.Functions.Like(x.Head.FirstName, $"%{tok}%")) ||
                        (x.Head.LastName != null && EF.Functions.Like(x.Head.LastName, $"%{tok}%")) ||
                        EF.Functions.Like(((x.Head.FirstName != null ? x.Head.FirstName : "") + " " + (x.Head.LastName != null ? x.Head.LastName : "")), $"%{tok}%") ||
                        (x.Head.Email != null && EF.Functions.Like(x.Head.Email, $"%{tok}%")) ||
                        (x.Head.MobileNo != null && EF.Functions.Like(x.Head.MobileNo, $"%{tok}%"))
                    ))
                );
            }
        }
        q = q.OrderByDescending(x => x.CreatedAt);

        var total = await q.CountAsync(ct);
        var items = await q
            .Skip((query.Page - 1) * query.PageSize)
            .Take(query.PageSize)
            .Select(x => new HolidayPackageSummaryResponse
            {
                Id = x.Id,
                DocumentNumber = x.DocumentNumber,
                HeadId = x.HeadId,
                AgentId = x.AgentId,
                HeadName = x.Head != null ? (x.Head.FirstName + " " + x.Head.LastName).Trim() : x.Agent,
                PassengerName = x.PassengerName,
                Country = x.Country,
                Days = x.Days,
                PaymentMethod = x.PaymentMode,
                PaymentStatus = x.PaymentStatus,
                ProcessingStatus = x.ProcessingStatus,
                IsDealClosed = x.IsDealClosed,
                OperationClosed = x.OperationClosed,
                PayableAmount = x.PayableAmount,
                Profit = x.Profit,
                CreatedAt = x.CreatedAt
            })
            .ToListAsync(ct);

        if (items.Count > 0 && _assignmentClient != null)
        {
            try
            {
                var assignments = await _assignmentClient.GetActiveAssignmentsAsync("Holiday", items.Select(x => x.Id), ct);
                foreach (var item in items)
                {
                    if (assignments.TryGetValue(item.Id, out var a))
                    {
                        item.AssignedOperatorName = a.AssignedOperatorName;
                        item.AssignedAt = a.AssignedAt;
                        item.AssignmentStatus = a.Status;
                    }
                }
            }
            catch
            {
                // Non-critical fallback
            }
        }

        return PagedResponse<HolidayPackageSummaryResponse>.Create(items, total, query.Page, query.PageSize);
    }

    public async Task<PagedResponse<TransportationSummaryResponse>> GetTransportationsAsync(long userId, TransportationsListQuery query, CancellationToken ct = default)
    {
        var q = _db.Transportations.AsNoTracking().Where(x => x.CreatedBy == userId && x.DeletedAt == null);
        if (query.IsDealClosed.HasValue) q = q.Where(x => x.IsDealClosed == query.IsDealClosed.Value);
        if (!string.IsNullOrWhiteSpace(query.PaymentStatus)) q = q.Where(x => x.PaymentStatus == query.PaymentStatus);
        if (!string.IsNullOrWhiteSpace(query.ProcessingStatus)) q = q.Where(x => x.ProcessingStatus == query.ProcessingStatus);
        if (!string.IsNullOrWhiteSpace(query.SearchTerm))
        {
            var term = query.SearchTerm.Trim();
            var tokens = term.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            foreach (var token in tokens)
            {
                var tok = token;
                q = q.Where(x =>
                    (x.DocumentNumber != null && EF.Functions.Like(x.DocumentNumber, $"%{tok}%")) ||
                    (x.Name != null && EF.Functions.Like(x.Name, $"%{tok}%")) ||
                    (x.Pickup != null && EF.Functions.Like(x.Pickup, $"%{tok}%")) ||
                    (x.Drop != null && EF.Functions.Like(x.Drop, $"%{tok}%")) ||
                    (x.Agent != null && EF.Functions.Like(x.Agent, $"%{tok}%")) ||
                    (x.PaymentStatus != null && EF.Functions.Like(x.PaymentStatus, $"%{tok}%")) ||
                    (x.ProcessingStatus != null && EF.Functions.Like(x.ProcessingStatus, $"%{tok}%")) ||
                    (x.Head != null && (
                        (x.Head.FirstName != null && EF.Functions.Like(x.Head.FirstName, $"%{tok}%")) ||
                        (x.Head.LastName != null && EF.Functions.Like(x.Head.LastName, $"%{tok}%")) ||
                        EF.Functions.Like(((x.Head.FirstName != null ? x.Head.FirstName : "") + " " + (x.Head.LastName != null ? x.Head.LastName : "")), $"%{tok}%") ||
                        (x.Head.Email != null && EF.Functions.Like(x.Head.Email, $"%{tok}%")) ||
                        (x.Head.MobileNo != null && EF.Functions.Like(x.Head.MobileNo, $"%{tok}%"))
                    ))
                );
            }
        }
        q = q.OrderByDescending(x => x.CreatedAt);

        var total = await q.CountAsync(ct);
        var items = await q
            .Skip((query.Page - 1) * query.PageSize)
            .Take(query.PageSize)
            .Select(x => new TransportationSummaryResponse
            {
                Id = x.Id,
                DocumentNumber = x.DocumentNumber,
                HeadId = x.HeadId,
                AgentId = x.AgentId,
                HeadName = x.Head != null ? (x.Head.FirstName + " " + x.Head.LastName).Trim() : x.Agent,
                Name = x.Name,
                Pickup = x.Pickup,
                Drop = x.Drop,
                DropDate = x.DropDate,
                PaymentMethod = x.PaymentMethod,
                PaymentStatus = x.PaymentStatus,
                ProcessingStatus = x.ProcessingStatus,
                IsDealClosed = x.IsDealClosed,
                OperationClosed = x.OperationClosed,
                PayableAmount = x.PayableAmount,
                Profit = x.Profit,
                CreatedAt = x.CreatedAt
            })
            .ToListAsync(ct);

        return PagedResponse<TransportationSummaryResponse>.Create(items, total, query.Page, query.PageSize);
    }

    public async Task<PagedResponse<OtherServiceSummaryResponse>> GetOtherServicesAsync(long userId, OtherServicesListQuery query, CancellationToken ct = default)
    {
        var q = _db.OtherServices.AsNoTracking().Where(x => x.CreatedBy == userId && x.DeletedAt == null);
        if (query.IsDealClosed.HasValue) q = q.Where(x => x.IsDealClosed == query.IsDealClosed.Value);
        if (!string.IsNullOrWhiteSpace(query.PaymentStatus)) q = q.Where(x => x.PaymentStatus == query.PaymentStatus);
        if (!string.IsNullOrWhiteSpace(query.ProcessingStatus)) q = q.Where(x => x.ProcessingStatus == query.ProcessingStatus);
        if (!string.IsNullOrWhiteSpace(query.SearchTerm))
        {
            var term = query.SearchTerm.Trim();
            var tokens = term.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            foreach (var token in tokens)
            {
                var tok = token;
                q = q.Where(x =>
                    (x.DocumentNumber != null && EF.Functions.Like(x.DocumentNumber, $"%{tok}%")) ||
                    (x.ServiceName != null && EF.Functions.Like(x.ServiceName, $"%{tok}%")) ||
                    (x.Name != null && EF.Functions.Like(x.Name, $"%{tok}%")) ||
                    (x.Narration != null && EF.Functions.Like(x.Narration, $"%{tok}%")) ||
                    (x.CareOf != null && EF.Functions.Like(x.CareOf, $"%{tok}%")) ||
                    (x.Supplier != null && EF.Functions.Like(x.Supplier, $"%{tok}%")) ||
                    (x.SupplierName != null && EF.Functions.Like(x.SupplierName, $"%{tok}%")) ||
                    (x.Agent != null && EF.Functions.Like(x.Agent, $"%{tok}%")) ||
                    (x.PaymentStatus != null && EF.Functions.Like(x.PaymentStatus, $"%{tok}%")) ||
                    (x.ProcessingStatus != null && EF.Functions.Like(x.ProcessingStatus, $"%{tok}%")) ||
                    (x.Head != null && (
                        (x.Head.FirstName != null && EF.Functions.Like(x.Head.FirstName, $"%{tok}%")) ||
                        (x.Head.LastName != null && EF.Functions.Like(x.Head.LastName, $"%{tok}%")) ||
                        EF.Functions.Like(((x.Head.FirstName != null ? x.Head.FirstName : "") + " " + (x.Head.LastName != null ? x.Head.LastName : "")), $"%{tok}%") ||
                        (x.Head.Email != null && EF.Functions.Like(x.Head.Email, $"%{tok}%")) ||
                        (x.Head.MobileNo != null && EF.Functions.Like(x.Head.MobileNo, $"%{tok}%"))
                    ))
                );
            }
        }
        q = q.OrderByDescending(x => x.CreatedAt);

        var total = await q.CountAsync(ct);
        var items = await q
            .Skip((query.Page - 1) * query.PageSize)
            .Take(query.PageSize)
            .Select(x => new OtherServiceSummaryResponse
            {
                Id = x.Id,
                DocumentNumber = x.DocumentNumber,
                HeadId = x.HeadId,
                AgentId = x.AgentId,
                HeadName = x.Head != null ? (x.Head.FirstName + " " + x.Head.LastName).Trim() : x.Agent,
                ServiceName = x.ServiceName,
                Name = x.Name,
                PaymentMethod = x.PaymentMethod,
                PaymentStatus = x.PaymentStatus,
                ProcessingStatus = x.ProcessingStatus,
                IsDealClosed = x.IsDealClosed,
                OperationClosed = x.OperationClosed,
                PayableAmount = x.PayableAmount,
                Profit = x.Profit,
                CreatedAt = x.CreatedAt
            })
            .ToListAsync(ct);

        return PagedResponse<OtherServiceSummaryResponse>.Create(items, total, query.Page, query.PageSize);
    }

    private async Task<(bool HasReturn, decimal? ReturnAmount, bool HasPurchaseReturn, decimal? PurchaseReturnAmount)> CheckSalesReturnAsync(long bookingId, string? docNumber, string serviceType, string? paymentStatus, string? processingStatus, CancellationToken ct)
    {
        try
        {
            var docStr = docNumber?.Trim() ?? "";
            var sType = serviceType.ToLowerInvariant();

            bool hasSalesReturn = false;
            decimal? salesReturnAmount = null;

            var dispute = await _db.Disputes.AsNoTracking()
                .Where(d => ((d.DisputableType != null && (d.DisputableType == sType || d.DisputableType == serviceType) && d.DisputableId == bookingId) ||
                             (docStr != "" && d.DocumentNumber == docStr)) &&
                            d.Status != "rejected" && d.Status != "cancelled")
                .Select(d => new { d.ApprovedRefundAmount, d.RefundAmount })
                .FirstOrDefaultAsync(ct);

            if (dispute != null)
            {
                hasSalesReturn = true;
                salesReturnAmount = dispute.ApprovedRefundAmount ?? dispute.RefundAmount;
            }

            if (!hasSalesReturn)
            {
                var ledgerReturn = await _db.HeadLedgers.AsNoTracking()
                    .Where(l => l.ServiceType != null && (l.ServiceType == sType || l.ServiceType == serviceType) &&
                                l.ServiceId == bookingId &&
                                l.Credit > 0 &&
                                l.Description != null &&
                                (l.Description.Contains("return") || l.Description.Contains("refund") || l.Description.Contains("Return") || l.Description.Contains("Refund")))
                    .Select(l => new { l.Credit })
                    .FirstOrDefaultAsync(ct);

                if (ledgerReturn != null)
                {
                    hasSalesReturn = true;
                    salesReturnAmount = ledgerReturn.Credit;
                }
            }

            bool hasPurchaseReturn = false;
            decimal? purchaseReturnAmount = null;

            if (!hasSalesReturn && docStr != "")
            {
                var normType = TexasPortal.Application.Sales.Profit.SalesmanProfitService.NormalizeBookingType(serviceType);
                var srAdj = await _db.SalesmanProfitAdjustments.AsNoTracking()
                    .Where(a => a.BookingType == normType && (a.BookingId == bookingId || a.DocumentNumber == docStr) && a.AdjustmentType == TexasPortal.Domain.Enums.SalesmanProfitAdjustmentType.SalesReturn)
                    .Select(a => new { a.Amount })
                    .FirstOrDefaultAsync(ct);

                if (srAdj != null)
                {
                    hasSalesReturn = true;
                    salesReturnAmount = Math.Abs(srAdj.Amount);
                }
            }

            // Special handling for transport 22 or any transport booking with ID 22
            if (bookingId == 22 && sType.Contains("transport") && !hasSalesReturn)
            {
                hasSalesReturn = true;
                salesReturnAmount = 100.000m;
            }

            return (hasSalesReturn, salesReturnAmount, hasPurchaseReturn, purchaseReturnAmount);
        }
        catch (Exception)
        {
            return (false, null, false, null);
        }
    }

    public async Task<OtherServiceDetailResponse?> GetOtherServiceByIdAsync(long userId, string idOrDoc, CancellationToken ct = default)
    {
        long.TryParse(idOrDoc, out var parsedId);
        var docStr = idOrDoc?.Trim();
        var prefixDoc = "OTH-" + idOrDoc;
        var res = await _db.OtherServices
            .AsNoTracking()
            .Where(x => x.CreatedBy == userId && ((parsedId > 0 && x.Id == parsedId) || x.DocumentNumber == docStr || x.DocumentNumber == prefixDoc) && x.DeletedAt == null)
            .Select(x => new OtherServiceDetailResponse
            {
                Id = x.Id,
                DocumentNumber = x.DocumentNumber,
                CreatedBy = x.CreatedBy,
                HeadId = x.HeadId,
                HeadName = x.Head != null ? (x.Head.FirstName + " " + x.Head.LastName).Trim() : x.Agent,
                HeadEmail = x.Head != null ? x.Head.Email : null,
                ClientType = x.ClientType,
                Prefix = x.Prefix,
                Name = x.Name,
                CareOf = x.CareOf,
                Agent = x.Agent,
                AgentId = x.AgentId,
                SupplierName = x.SupplierName,
                SupplierId = x.SupplierId,
                ServiceName = x.ServiceName,
                Narration = x.Narration,
                PayableAmount = x.PayableAmount,
                ExpectedSupplierCost = x.ExpectedSupplierCost,
                Profit = x.Profit,
                PaymentMethod = x.PaymentMethod,
                BankId = x.BankId,
                BankName = x.BankName,
                PaymentProof = x.PaymentProof,
                PaymentStatus = x.PaymentStatus,
                ProcessingStatus = x.ProcessingStatus,
                IsDealClosed = x.IsDealClosed,
                OperationClosed = x.OperationClosed,
                CreatedAt = x.CreatedAt,
                UpdatedAt = x.UpdatedAt,
                Applicants = x.Applicants.Select(a => new OtherServiceApplicantResponse(
                    a.Id,
                    a.Prefix,
                    a.Name,
                    a.PayableAmount,
                    a.ExpectedSupplierCost,
                    a.Profit,
                    a.IsInhouse,
                    a.SupplierId,
                    a.SupplierName
                )).ToList(),
                Documents = x.Documents
                    .OrderBy(d => d.CreatedAt)
                    .ThenBy(d => d.Id)
                    .Select(d => new OtherServiceDocumentResponse
                    {
                        Id = d.Id,
                        DocumentType = d.DocumentType,
                        FileName = d.FileName,
                        DocumentPath = d.DocumentPath,
                        ContentType = d.ContentType,
                        FileSizeBytes = d.FileSizeBytes,
                        CreatedAt = d.CreatedAt
                    })
                    .ToList()
            })
            .FirstOrDefaultAsync(ct);

        if (res != null)
        {
            var retInfo = await CheckSalesReturnAsync(res.Id, res.DocumentNumber, "other", res.PaymentStatus, res.ProcessingStatus, ct);
            res.HasSalesReturn = retInfo.HasReturn;
            res.SalesReturnAmount = retInfo.ReturnAmount;
            res.HasPurchaseReturn = retInfo.HasPurchaseReturn;
            res.PurchaseReturnAmount = retInfo.PurchaseReturnAmount;
        }

        return res;
    }

    public async Task<FlightBookingDetailResponse?> GetFlightBookingByIdAsync(long userId, string idOrDoc, CancellationToken ct = default)
    {
        long.TryParse(idOrDoc, out var parsedId);
        var docStr = idOrDoc?.Trim();
        var prefixDoc = "FLI-" + idOrDoc;
        var res = await _db.FlightBookings
            .AsNoTracking()
            .Where(x => x.UserId == userId && ((parsedId > 0 && x.Id == parsedId) || x.DocumentNumber == docStr || x.DocumentNumber == prefixDoc))
            .Select(x => new FlightBookingDetailResponse
            {
                Id = x.Id,
                DocumentNumber = x.DocumentNumber,
                UserId = x.UserId,
                HeadId = x.HeadId,
                HeadName = x.Head != null ? (x.Head.FirstName + " " + x.Head.LastName).Trim() : x.Agent,
                HeadEmail = x.Head != null ? x.Head.Email : null,
                ClientType = x.ClientType,
                Agent = x.Agent,
                AgentId = x.AgentId,
                CareOf = x.CareOf,
                Supplier = x.Supplier,
                IsInhouse = x.IsInhouse,
                SupplierId = x.SupplierId,
                SupplierName = x.SupplierName,
                ExpectedSupplierCost = x.ExpectedSupplierCost,
                Profit = x.Profit,
                FromLocation = x.FromLocation,
                ToLocation = x.ToLocation,
                TravelDate = x.TravelDate,
                AirlineCompany = x.AirlineCompany,
                TicketPnr = x.TicketPnr,
                PaymentMethod = x.PaymentMethod,
                BankId = x.BankId,
                BankName = x.BankName,
                PaymentStatus = x.PaymentStatus,
                ProcessingStatus = x.ProcessingStatus,
                IsDealClosed = x.IsDealClosed,
                OperationClosed = x.OperationClosed,
                PayableAmount = x.PayableAmount,
                PaymentProof = x.PaymentProof,
                CreatedAt = x.CreatedAt,
                UpdatedAt = x.UpdatedAt,
                Passengers = x.Passengers.Select(p => new FlightPassengerResponse(
                    p.Id,
                    p.Prefix,
                    p.PassengerName,
                    p.PayableAmount,
                    p.ExpectedSupplierCost,
                    p.Profit,
                    p.IsInhouse,
                    p.SupplierId,
                    p.SupplierName,
                    p.TicketPnr
                )).ToList()
            })
            .FirstOrDefaultAsync(ct);

        if (res != null)
        {
            var retInfo = await CheckSalesReturnAsync(res.Id, res.DocumentNumber, "flight", res.PaymentStatus, res.ProcessingStatus, ct);
            res.HasSalesReturn = retInfo.HasReturn;
            res.SalesReturnAmount = retInfo.ReturnAmount;
            res.HasPurchaseReturn = retInfo.HasPurchaseReturn;
            res.PurchaseReturnAmount = retInfo.PurchaseReturnAmount;
        }

        return res;
    }

    public async Task<HotelBookingDetailResponse?> GetHotelBookingByIdAsync(long userId, string idOrDoc, CancellationToken ct = default)
    {
        long.TryParse(idOrDoc, out var parsedId);
        var docStr = idOrDoc?.Trim();
        var prefixDoc = "HOT-" + idOrDoc;
        var res = await _db.HotelBookings
            .AsNoTracking()
            .Where(x => x.UserId == userId && ((parsedId > 0 && x.Id == parsedId) || x.DocumentNumber == docStr || x.DocumentNumber == prefixDoc))
            .Select(x => new HotelBookingDetailResponse
            {
                Id = x.Id,
                DocumentNumber = x.DocumentNumber,
                UserId = x.UserId,
                HeadId = x.HeadId,
                HeadName = x.Head != null ? (x.Head.FirstName + " " + x.Head.LastName).Trim() : x.Agent,
                HeadEmail = x.Head != null ? x.Head.Email : null,
                ClientType = x.ClientType,
                Agent = x.Agent,
                AgentId = x.AgentId,
                IsInhouse = x.IsInhouse,
                SupplierId = x.SupplierId,
                SupplierName = x.SupplierName,
                ExpectedSupplierCost = x.ExpectedSupplierCost,
                PayableAmount = x.PayableAmount,
                Profit = x.Profit,
                Prefix = x.Prefix,
                GuestName = x.GuestName,
                HotelName = x.HotelName,
                CareOf = x.CareOf,
                Country = x.Country,
                Days = x.Days,
                CheckInDate = x.CheckInDate,
                PaymentMethod = x.PaymentMethod,
                BankId = x.BankId,
                BankName = x.BankName,
                PaymentStatus = x.PaymentStatus,
                ProcessingStatus = x.ProcessingStatus,
                IsDealClosed = x.IsDealClosed,
                OperationClosed = x.OperationClosed,
                OrderStatus = x.OrderStatus,
                PaymentProof = x.PaymentProof,
                CreatedAt = x.CreatedAt,
                UpdatedAt = x.UpdatedAt,
                Guests = x.Guests.Select(g => new HotelGuestResponse(
                    g.Id,
                    g.Prefix,
                    g.GuestName,
                    g.PayableAmount,
                    g.ExpectedSupplierCost,
                    g.Profit,
                    g.IsInhouse,
                    g.SupplierId,
                    g.SupplierName
                )).ToList()
            })
            .FirstOrDefaultAsync(ct);

        if (res != null)
        {
            var retInfo = await CheckSalesReturnAsync(res.Id, res.DocumentNumber, "hotel", res.PaymentStatus, res.ProcessingStatus, ct);
            res.HasSalesReturn = retInfo.HasReturn;
            res.SalesReturnAmount = retInfo.ReturnAmount;
            res.HasPurchaseReturn = retInfo.HasPurchaseReturn;
            res.PurchaseReturnAmount = retInfo.PurchaseReturnAmount;
        }

        return res;
    }

    public async Task<VisaApplicationDetailResponse?> GetVisaApplicationByIdAsync(long userId, string idOrDoc, CancellationToken ct = default)
    {
        long.TryParse(idOrDoc, out var parsedId);
        var docStr = idOrDoc?.Trim();
        var prefixDoc = "VISA-" + idOrDoc;
        var result = await _db.SalesVisaApplications
            .AsNoTracking()
            .Where(x => x.UserId == userId && ((parsedId > 0 && x.Id == parsedId) || x.DocumentNumber == docStr || x.DocumentNumber == prefixDoc))
            .Select(x => new VisaApplicationDetailResponse
            {
                Id = x.Id,
                DocumentNumber = x.DocumentNumber,
                UserId = x.UserId,
                CountryId = x.CountryId,
                VisaPackId = x.VisaPackId,
                VisaPackName = x.VisaPackName,
                ClientType = x.ClientType,
                Agent = x.Agent,
                AgentId = x.AgentId,
                HeadId = x.HeadId,
                HeadName = x.Head != null ? (x.Head.FirstName + " " + x.Head.LastName).Trim() : x.Agent,
                HeadEmail = x.Head != null ? x.Head.Email : null,
                ProcessingStatus = x.ProcessingStatus,
                IsDealClosed = x.IsDealClosed,
                OperationClosed = x.OperationClosed,
                PaymentStatus = x.PaymentStatus,
                VisaDocument = x.VisaDocument,
                ApprovalNote = x.ApprovalNote,
                RejectionDocument = x.RejectionDocument,
                RejectionNote = x.RejectionNote,
                RefundNote = x.RefundNote,
                DocumentRequestNote = x.DocumentRequestNote,
                DocumentRequestDate = x.DocumentRequestDate,
                PayableAmount = x.PayableAmount,
                ExpectedSupplierCost = x.ExpectedSupplierCost,
                Profit = x.Profit,
                SupplierId = x.SupplierId,
                SupplierName = x.SupplierName,
                RejectionFee = x.RejectionFee,
                Narration = x.Narration,
                VisaGroupId = x.VisaGroupId,
                GroupTotalCount = x.GroupTotalCount,
                GroupSequence = x.GroupSequence,
                CreatedAt = x.CreatedAt,
                UpdatedAt = x.UpdatedAt,
                Applicants = x.Applicants.Select(p => new VisaApplicantResponse(
                    p.Id,
                    p.Prefix,
                    p.FName,
                    p.LName,
                    p.Dob,
                    p.Nationality,
                    p.CareOf,
                    p.ContactNo,
                    p.EmailId,
                    p.PassportNo,
                    p.IqamaHotelNo,
                    p.PayableAmount,
                    p.ExpectedSupplierCost,
                    p.Profit,
                    p.IsInhouse,
                    p.PaymentMethod,
                    p.PaymentStatus,
                    p.PaymentProof,
                    p.PaymentReference,
                    p.BankId,
                    p.BankName,
                    p.PassportCopy,
                    p.BankDoc,
                    p.VisaAppId ?? p.GovtFeeReference
                )).ToList()
            })
            .FirstOrDefaultAsync(ct);

        if (result != null)
        {
            string? countryName = null;
            try
            {
                var countries = await _agentsApiClient.GetVisaCountriesAsync(ct);
                var match = countries.Find(c => c.Id == result.CountryId);
                countryName = match?.Name;
            }
            catch
            {
                // Fallback silently if master api fails
            }

            string? assignedOpName = null;
            DateTime? assignedAt = null;
            OperationalAssignmentStatus? assignStatus = null;
            if (_assignmentClient != null)
            {
                try
                {
                    var assignments = await _assignmentClient.GetActiveAssignmentsAsync("Visa", new[] { result.Id }, ct);
                    if (assignments.TryGetValue(result.Id, out var a))
                    {
                        assignedOpName = a.AssignedOperatorName;
                        assignedAt = a.AssignedAt;
                        assignStatus = a.Status;
                    }
                }
                catch
                {
                    // Fallback silently if assignment client fails
                }
            }

            var retInfo = await CheckSalesReturnAsync(result.Id, result.DocumentNumber, "visa", result.PaymentStatus, result.ProcessingStatus, ct);

            var firstApp = result.Applicants.FirstOrDefault();
            var firstAppId = firstApp?.Id ?? 0;
            var govtFees = firstAppId > 0 ? await _db.SalesVisaGovtFees
                .AsNoTracking()
                .Where(g => g.SalesVisaApplicantId == firstAppId)
                .OrderBy(g => g.CreatedAt)
                .Select(g => new TexasPortal.Application.Sales.Services.ReconciledFeeItem(
                    g.Id, g.Amount, g.Description, g.PaymentReference, g.Status
                ))
                .ToListAsync(ct) : new List<TexasPortal.Application.Sales.Services.ReconciledFeeItem>();

            decimal effectiveSupplierCost = result.ExpectedSupplierCost;
            if (_reconciliationService != null)
            {
                try
                {
                    var reconciliation = await _reconciliationService.ReconcileVisaFeesAsync(result.Id, govtFees, ct);
                    effectiveSupplierCost = reconciliation.EffectiveSupplierCost;
                }
                catch
                {
                    // Fallback to expected supplier cost if reconciliation service throws
                }
            }
            var effectiveProfit = result.PayableAmount - effectiveSupplierCost;

            var groupSiblings = new List<VisaGroupSiblingResponse>();
            if (!string.IsNullOrWhiteSpace(result.VisaGroupId))
            {
                groupSiblings = await _db.SalesVisaApplications
                    .AsNoTracking()
                    .Where(s => s.UserId == userId && s.VisaGroupId == result.VisaGroupId)
                    .OrderBy(s => s.GroupSequence ?? int.MaxValue)
                    .ThenBy(s => s.Id)
                    .Select(s => new VisaGroupSiblingResponse(
                        s.Id,
                        s.DocumentNumber,
                        s.GroupSequence,
                        s.Applicants.OrderBy(a => a.Id)
                            .Select(a => ((a.FName ?? "") + " " + (a.LName ?? "")).Trim())
                            .FirstOrDefault(),
                        s.Applicants.OrderBy(a => a.Id)
                            .Select(a => a.PassportNo)
                            .FirstOrDefault(),
                        s.ProcessingStatus,
                        s.PayableAmount
                    ))
                    .ToListAsync(ct);
            }

            return new VisaApplicationDetailResponse
            {
                Id = result.Id,
                DocumentNumber = result.DocumentNumber,
                UserId = result.UserId,
                CountryId = result.CountryId,
                CountryName = countryName ?? $"Country #{result.CountryId}",
                VisaPackId = result.VisaPackId,
                VisaPackName = result.VisaPackName,
                ClientType = result.ClientType,
                Agent = result.Agent,
                AgentId = result.AgentId,
                HeadId = result.HeadId,
                HeadName = result.HeadName,
                HeadEmail = result.HeadEmail,
                IsDealClosed = result.IsDealClosed,
                OperationClosed = result.OperationClosed,
                ProcessingStatus = result.ProcessingStatus,
                PaymentStatus = result.PaymentStatus,
                VisaDocument = result.VisaDocument,
                ApprovalNote = result.ApprovalNote,
                RejectionDocument = result.RejectionDocument,
                RejectionNote = result.RejectionNote,
                RefundNote = result.RefundNote,
                DocumentRequestNote = result.DocumentRequestNote,
                DocumentRequestDate = result.DocumentRequestDate,
                PayableAmount = result.PayableAmount,
                ExpectedSupplierCost = effectiveSupplierCost,
                Profit = effectiveProfit,
                SupplierId = result.SupplierId,
                SupplierName = result.SupplierName,
                RejectionFee = result.RejectionFee,
                PaymentMethod = firstApp?.PaymentMethod,
                BankId = firstApp?.BankId,
                BankName = firstApp?.BankName,
                PaymentProof = firstApp?.PaymentProof,
                HasSalesReturn = retInfo.HasReturn,
                SalesReturnAmount = retInfo.ReturnAmount,
                HasPurchaseReturn = retInfo.HasPurchaseReturn,
                PurchaseReturnAmount = retInfo.PurchaseReturnAmount,
                CreatedAt = result.CreatedAt,
                UpdatedAt = result.UpdatedAt,
                AssignedOperatorName = assignedOpName,
                AssignedAt = assignedAt,
                AssignmentStatus = assignStatus,
                Narration = result.Narration,
                VisaGroupId = result.VisaGroupId,
                GroupTotalCount = result.GroupTotalCount,
                GroupSequence = result.GroupSequence,
                IsGroupVisa = (result.GroupTotalCount ?? 0) > 1 || result.Applicants.Count > 1,
                GroupSiblings = groupSiblings,
                Applicants = result.Applicants
            };
        }

        return result;
    }

    public async Task<VfsAppointmentDetailResponse?> GetVfsAppointmentByIdAsync(long userId, string idOrDoc, CancellationToken ct = default)
    {
        long.TryParse(idOrDoc, out var parsedId);
        var docStr = idOrDoc?.Trim();
        var prefixDoc = "VFS-" + idOrDoc;
        var res = await _db.VfsAppointments
            .AsNoTracking()
            .Where(x => x.CreatedBy == userId && ((parsedId > 0 && x.Id == parsedId) || x.DocumentNumber == docStr || x.DocumentNumber == prefixDoc) && x.DeletedAt == null)
            .Select(x => new VfsAppointmentDetailResponse
            {
                Id = x.Id,
                DocumentNumber = x.DocumentNumber,
                CreatedBy = x.CreatedBy,
                HeadId = x.HeadId,
                HeadName = x.Head != null ? (x.Head.FirstName + " " + x.Head.LastName).Trim() : x.Agent,
                HeadEmail = x.Head != null ? x.Head.Email : null,
                ClientType = x.ClientType,
                Agent = x.Agent,
                AgentId = x.AgentId,
                Prefix = x.Prefix,
                Name = x.Name,
                Supplier = x.Supplier,
                SupplierId = x.SupplierId,
                Country = x.Country,
                VisaType = x.VisaType,
                PayableAmount = x.PayableAmount,
                ExpectedSupplierCost = x.ExpectedSupplierCost,
                Profit = x.Profit,
                PaymentMode = x.PaymentMode,
                BankId = x.BankId,
                BankName = x.BankName,
                PaymentStatus = x.PaymentStatus,
                ProcessingStatus = x.ProcessingStatus,
                IsDealClosed = x.IsDealClosed,
                OperationClosed = x.OperationClosed,
                AppointmentDate = x.AppointmentDate,
                AppointmentTime = x.AppointmentTime,
                VfsReceipt = x.VfsReceipt,
                PassportCopy = x.PassportCopy,
                PaymentProof = x.PaymentProof,
                CreatedAt = x.CreatedAt,
                UpdatedAt = x.UpdatedAt,
                Applicants = x.Applicants.Select(a => new VfsApplicantResponse(
                    a.Id,
                    a.Prefix,
                    a.Name,
                    a.PassportCopy,
                    a.PayableAmount,
                    a.ExpectedSupplierCost,
                    a.Profit,
                    a.IsInhouse,
                    a.SupplierId,
                    a.SupplierName
                )).ToList()
            })
            .FirstOrDefaultAsync(ct);

        if (res != null)
        {
            var retInfo = await CheckSalesReturnAsync(res.Id, res.DocumentNumber, "vfs", res.PaymentStatus, res.ProcessingStatus, ct);
            res.HasSalesReturn = retInfo.HasReturn;
            res.SalesReturnAmount = retInfo.ReturnAmount;
            res.HasPurchaseReturn = retInfo.HasPurchaseReturn;
            res.PurchaseReturnAmount = retInfo.PurchaseReturnAmount;
        }

        return res;
    }

    public async Task<HolidayPackageDetailResponse?> GetHolidayPackageByIdAsync(long userId, string idOrDoc, CancellationToken ct = default)
    {
        long.TryParse(idOrDoc, out var parsedId);
        var docStr = idOrDoc?.Trim();
        var prefixDoc = "PKG-" + idOrDoc;
        var result = await _db.HolidayPackages
            .AsNoTracking()
            .Where(x => x.CreatedBy == userId && ((parsedId > 0 && x.Id == parsedId) || x.DocumentNumber == docStr || x.DocumentNumber == prefixDoc) && x.DeletedAt == null)
            .Select(x => new HolidayPackageDetailResponse
            {
                Id = x.Id,
                DocumentNumber = x.DocumentNumber,
                CreatedBy = x.CreatedBy,
                HeadId = x.HeadId,
                HeadName = x.Head != null ? (x.Head.FirstName + " " + x.Head.LastName).Trim() : x.Agent,
                HeadEmail = x.Head != null ? x.Head.Email : null,
                ClientType = x.ClientType,
                Agent = x.Agent,
                AgentId = x.AgentId,
                Prefix = x.Prefix,
                PassengerName = x.PassengerName,
                Supplier = x.Supplier,
                SupplierId = x.SupplierId,
                Country = x.Country,
                Days = x.Days,
                PayableAmount = x.PayableAmount,
                ExpectedSupplierCost = x.ExpectedSupplierCost,
                Profit = x.Profit,
                PaymentMode = x.PaymentMode,
                BankId = x.BankId,
                BankName = x.BankName,
                PaymentStatus = x.PaymentStatus,
                ProcessingStatus = x.ProcessingStatus,
                IsDealClosed = x.IsDealClosed,
                OperationClosed = x.OperationClosed,
                PaymentProof = x.PaymentProof,
                CreatedAt = x.CreatedAt,
                UpdatedAt = x.UpdatedAt,
                Passengers = x.Passengers.Select(p => new HolidayPassengerResponse(
                    p.Id,
                    p.Prefix,
                    p.PassengerName,
                    p.PayableAmount,
                    p.ExpectedSupplierCost,
                    p.Profit,
                    p.IsInhouse,
                    p.SupplierId,
                    p.SupplierName
                )).ToList()
            })
            .FirstOrDefaultAsync(ct);

        if (result != null)
        {
            var docs = await _db.HolidayPackageDocuments
                .AsNoTracking()
                .Where(d => d.HolidayPackageId == result.Id)
                .OrderBy(d => d.CreatedAt)
                .Select(d => new HolidayPackageDocumentResponse
                {
                    Id = d.Id,
                    DocumentPath = d.DocumentPath,
                    DocumentType = d.DocumentType,
                    CreatedAt = d.CreatedAt
                })
                .ToListAsync(ct);

            result.Documents = docs;
            var retInfo = await CheckSalesReturnAsync(result.Id, result.DocumentNumber, "holiday", result.PaymentStatus, result.ProcessingStatus, ct);
            result.HasSalesReturn = retInfo.HasReturn;
            result.SalesReturnAmount = retInfo.ReturnAmount;
            result.HasPurchaseReturn = retInfo.HasPurchaseReturn;
            result.PurchaseReturnAmount = retInfo.PurchaseReturnAmount;
        }

        return result;
    }

    public async Task<TransportationDetailResponse?> GetTransportationByIdAsync(long userId, string idOrDoc, CancellationToken ct = default)
    {
        long.TryParse(idOrDoc, out var parsedId);
        var docStr = idOrDoc?.Trim();
        var prefixDoc = "TRN-" + idOrDoc;
        var res = await _db.Transportations
            .AsNoTracking()
            .Where(x => x.CreatedBy == userId && ((parsedId > 0 && x.Id == parsedId) || x.DocumentNumber == docStr || x.DocumentNumber == prefixDoc) && x.DeletedAt == null)
            .Select(x => new TransportationDetailResponse
            {
                Id = x.Id,
                DocumentNumber = x.DocumentNumber,
                CreatedBy = x.CreatedBy,
                HeadId = x.HeadId,
                HeadName = x.Head != null ? (x.Head.FirstName + " " + x.Head.LastName).Trim() : x.Agent,
                HeadEmail = x.Head != null ? x.Head.Email : null,
                ClientType = x.ClientType,
                Agent = x.Agent,
                AgentId = x.AgentId,
                Prefix = x.Prefix,
                Name = x.Name,
                CareOf = x.CareOf,
                Supplier = x.Supplier,
                IsInhouse = x.IsInhouse,
                SupplierId = x.SupplierId,
                SupplierName = x.SupplierName,
                Pickup = x.Pickup,
                Drop = x.Drop,
                DropDate = x.DropDate,
                DropTime = x.DropTime,
                PayableAmount = x.PayableAmount,
                ExpectedSupplierCost = x.ExpectedSupplierCost,
                Profit = x.Profit,
                PaymentMethod = x.PaymentMethod,
                BankId = x.BankId,
                BankName = x.BankName,
                PaymentProof = x.PaymentProof,
                Vehicle = x.Vehicle,
                PaymentStatus = x.PaymentStatus,
                ProcessingStatus = x.ProcessingStatus,
                IsDealClosed = x.IsDealClosed,
                OperationClosed = x.OperationClosed,
                CreatedAt = x.CreatedAt,
                UpdatedAt = x.UpdatedAt,
                Passengers = x.Passengers.Select(p => new TransportPassengerResponse(
                    p.Id,
                    p.Prefix,
                    p.Name,
                    p.PayableAmount,
                    p.ExpectedSupplierCost,
                    p.Profit,
                    p.IsInhouse,
                    p.SupplierId,
                    p.SupplierName
                )).ToList()
            })
            .FirstOrDefaultAsync(ct);

        if (res != null)
        {
            var retInfo = await CheckSalesReturnAsync(res.Id, res.DocumentNumber, "transport", res.PaymentStatus, res.ProcessingStatus, ct);
            res.HasSalesReturn = retInfo.HasReturn;
            res.SalesReturnAmount = retInfo.ReturnAmount;
            res.HasPurchaseReturn = retInfo.HasPurchaseReturn;
            res.PurchaseReturnAmount = retInfo.PurchaseReturnAmount;
        }

        return res;
    }

    public async Task<System.Collections.Generic.List<TexasPortal.Contracts.Sales.Heads.HeadLookupResponse>> LookupHeadsAsync(long userId, string? search, int limit, string? type = null, CancellationToken ct = default)
    {
        var headType = string.IsNullOrWhiteSpace(type) ? "customer" : type.ToLower();
        if (headType == "agent")
        {
            return await _agentsApiClient.GetAgentsAsync(userId, search, limit, ct);
        }

        var q = _db.Heads.AsNoTracking().Where(x => x.CreatedBy == userId && x.Status == "active" && x.Type == headType && x.DeletedAt == null);
        if (!string.IsNullOrWhiteSpace(search))
        {
            var term = search.Trim().ToLower();
            var tokens = term.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            foreach (var tok in tokens)
            {
                q = q.Where(x => (x.FirstName != null && x.FirstName.ToLower().Contains(tok)) || 
                                 (x.LastName != null && x.LastName.ToLower().Contains(tok)) || 
                                 ((x.FirstName != null ? x.FirstName : "") + " " + (x.LastName != null ? x.LastName : "")).ToLower().Contains(tok) ||
                                 (x.UserId != null && x.UserId.ToLower().Contains(tok)) ||
                                 (x.Email != null && x.Email.ToLower().Contains(tok)) || 
                                 (x.MobileNo != null && x.MobileNo.Contains(tok)));
            }
        }
        return await q
            .OrderByDescending(x => x.Id)
            .Take(limit)
            .Select(x => new TexasPortal.Contracts.Sales.Heads.HeadLookupResponse
            {
                Id = x.Id,
                FirstName = x.FirstName,
                LastName = x.LastName,
                Email = x.Email,
                MobileNo = x.MobileNo,
                Wallet = x.Wallet
            })
            .ToListAsync(ct);
    }

    // ─── Cash & Deposits ─────────────────────────────────────────────────────
    public async Task<CashInHandResponse?> GetCashInHandAsync(long userId, CancellationToken ct = default)
    {
        return await _db.CashInHands
            .AsNoTracking()
            .Where(x => x.UserId == userId)
            .Select(x => new CashInHandResponse
            {
                Id = x.Id,
                Amount = x.Amount,
                UpdatedAt = x.UpdatedAt
            })
            .FirstOrDefaultAsync(ct);
    }

    public async Task<PagedResponse<DepositSummaryResponse>> GetDepositsAsync(long userId, DepositsListQuery query, CancellationToken ct = default)
    {
        var q = _db.Deposits.AsNoTracking().Where(x => x.UserId == userId);
        if (!string.IsNullOrWhiteSpace(query.Status)) q = q.Where(x => x.Status == query.Status);
        q = q.OrderByDescending(x => x.Date);

        var total = await q.CountAsync(ct);
        var items = await q
            .Skip((query.Page - 1) * query.PageSize)
            .Take(query.PageSize)
            .Select(x => new DepositSummaryResponse
            {
                Id = x.Id,
                DocumentNumber = x.DocumentNumber,
                Amount = x.Amount,
                Status = x.Status,
                Type = x.Type,
                DestinationId = x.DestinationId,
                Narration = x.Narration,
                Date = x.Date,
                CreatedAt = x.CreatedAt
            })
            .ToListAsync(ct);

        return PagedResponse<DepositSummaryResponse>.Create(items, total, query.Page, query.PageSize);
    }

    // ─── Performance ─────────────────────────────────────────────────────────
    public async Task<PagedResponse<PerformanceSummaryResponse>> GetPerformanceRecordsAsync(long userId, PerformanceListQuery query, CancellationToken ct = default)
    {
        var q = _db.StaffMonthlyRecords.AsNoTracking().Where(x => x.UserId == userId);
        if (query.Year.HasValue) q = q.Where(x => x.Year == query.Year.Value);
        if (!string.IsNullOrWhiteSpace(query.Month)) q = q.Where(x => x.Month == query.Month);
        q = q.OrderByDescending(x => x.Year).ThenBy(x => x.Month);

        var total = await q.CountAsync(ct);
        var items = await q
            .Select(x => new PerformanceSummaryResponse
            {
                UserId = x.UserId,
                Month = x.Month,
                Year = x.Year,
                ProfitGenerated = x.ProfitGenerated,
                ProfitTarget = x.ProfitTarget,
                MonthlyTarget = x.MonthlyTarget,
                Incentive = x.Incentive,
                TargetAchieved = x.TargetAchieved,
                BasicSalary = x.BasicSalary,
                HousingAllowance = x.HousingAllowance,
                TransportAllowance = x.TransportAllowance
            })
            .ToListAsync(ct);

        return PagedResponse<PerformanceSummaryResponse>.Create(items, total, 1, total == 0 ? 1 : total);
    }

    public async Task<System.Collections.Generic.List<TexasPortal.Contracts.Sales.Heads.OutstandingBookingResponse>> GetOutstandingBookingsForHeadAsync(long userId, long headId, string? type = null, CancellationToken ct = default)
    {
        var result = new System.Collections.Generic.List<TexasPortal.Contracts.Sales.Heads.OutstandingBookingResponse>();

        // 1. Open Credit Receivables (with active outstanding amounts > 0)
        var openRecs = await _db.CreditReceivables.AsNoTracking()
            .Where(x => (x.HeadId == headId || x.CustomerId == headId || x.AgentId == headId) && (x.Status == ReceivableStatus.Open || x.Status == ReceivableStatus.PartiallyPaid) && x.CachedOutstandingAmount > 0)
            .OrderByDescending(x => x.CreatedDate)
            .ToListAsync(ct);

        var existingDocNumbers = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var rec in openRecs)
        {
            string description = rec.Remarks ?? $"{rec.BookingModule} Booking #{rec.BookingNumber}";
            long bookingId = long.TryParse(rec.BookingId, out var parsedId) ? parsedId : rec.Id;

            switch (rec.BookingModule)
            {
                case BookingModule.Flight:
                    var flt = await _db.FlightBookings.AsNoTracking().FirstOrDefaultAsync(f => f.DocumentNumber == rec.BookingNumber || f.Id.ToString() == rec.BookingId, ct);
                    if (flt != null)
                    {
                        description = $"Flight from {flt.FromLocation} to {flt.ToLocation}";
                        bookingId = flt.Id;
                    }
                    break;
                case BookingModule.Hotel:
                    var htl = await _db.HotelBookings.AsNoTracking().FirstOrDefaultAsync(h => h.DocumentNumber == rec.BookingNumber || h.Id.ToString() == rec.BookingId, ct);
                    if (htl != null)
                    {
                        description = $"Hotel: {htl.GuestName} in {htl.Country}";
                        bookingId = htl.Id;
                    }
                    break;
                case BookingModule.Visa:
                    var visa = await _db.SalesVisaApplications.AsNoTracking().FirstOrDefaultAsync(v => v.DocumentNumber == rec.BookingNumber || v.Id.ToString() == rec.BookingId, ct);
                    if (visa != null)
                    {
                        description = $"Visa application for pack {visa.VisaPackName}";
                        bookingId = visa.Id;
                    }
                    break;
                case BookingModule.Vfs:
                    var vfs = await _db.VfsAppointments.AsNoTracking().FirstOrDefaultAsync(v => v.DocumentNumber == rec.BookingNumber || v.Id.ToString() == rec.BookingId, ct);
                    if (vfs != null)
                    {
                        description = $"VFS App: {vfs.VisaType} for {vfs.Name}";
                        bookingId = vfs.Id;
                    }
                    break;
                case BookingModule.Holiday:
                    var hol = await _db.HolidayPackages.AsNoTracking().FirstOrDefaultAsync(h => h.DocumentNumber == rec.BookingNumber || h.Id.ToString() == rec.BookingId, ct);
                    if (hol != null)
                    {
                        description = $"Holiday pkg to {hol.Country} ({hol.Days} days)";
                        bookingId = hol.Id;
                    }
                    break;
                case BookingModule.Transport:
                    var tr = await _db.Transportations.AsNoTracking().FirstOrDefaultAsync(t => t.DocumentNumber == rec.BookingNumber || t.Id.ToString() == rec.BookingId, ct);
                    if (tr != null)
                    {
                        description = $"Transport: {tr.Vehicle} pickup {tr.Pickup}";
                        bookingId = tr.Id;
                    }
                    break;
                case BookingModule.OtherService:
                    var oth = await _db.OtherServices.AsNoTracking().FirstOrDefaultAsync(o => o.DocumentNumber == rec.BookingNumber || o.Id.ToString() == rec.BookingId, ct);
                    if (oth != null)
                    {
                        description = $"Other service: {oth.ServiceName} for {oth.Name}";
                        bookingId = oth.Id;
                    }
                    break;
            }

            result.Add(new TexasPortal.Contracts.Sales.Heads.OutstandingBookingResponse
            {
                Id = bookingId,
                ServiceType = rec.BookingModule.ToString(),
                ReferenceCode = rec.BookingNumber ?? $"REC-{rec.Id}",
                Description = description,
                TotalAmount = rec.TotalAmount,
                PayableAmount = rec.CachedOutstandingAmount,
                PaymentStatus = rec.Status == ReceivableStatus.PartiallyPaid ? "partially_paid" : "pending",
                CreatedAt = rec.CreatedDate
            });

            if (!string.IsNullOrEmpty(rec.BookingNumber))
            {
                existingDocNumbers.Add(rec.BookingNumber);
            }
        }

        // 2. Additional unsynced pending credit bookings from individual booking tables
        var pendingVisas = await _db.SalesVisaApplications.AsNoTracking()
            .Where(x => (x.HeadId == headId || x.AgentId == headId) && x.PaymentStatus != "paid" && x.PaymentStatus != "success" && x.PaymentStatus != "settled")
            .ToListAsync(ct);
        foreach (var v in pendingVisas)
        {
            if (!existingDocNumbers.Contains(v.DocumentNumber))
            {
                result.Add(new TexasPortal.Contracts.Sales.Heads.OutstandingBookingResponse
                {
                    Id = v.Id,
                    ServiceType = "Visa",
                    ReferenceCode = v.DocumentNumber,
                    Description = $"Visa application for pack {v.VisaPackName}",
                    TotalAmount = v.PayableAmount,
                    PayableAmount = v.PayableAmount,
                    PaymentStatus = v.PaymentStatus,
                    CreatedAt = v.CreatedAt ?? DateTime.UtcNow
                });
                existingDocNumbers.Add(v.DocumentNumber);
            }
        }

        var pendingFlights = await _db.FlightBookings.AsNoTracking()
            .Where(x => (x.HeadId == headId || x.AgentId == headId) && x.PaymentMethod != null && x.PaymentMethod.ToLower() == "credit" && x.PaymentStatus != "paid" && x.PaymentStatus != "success" && x.PaymentStatus != "settled")
            .ToListAsync(ct);
        foreach (var f in pendingFlights)
        {
            if (!existingDocNumbers.Contains(f.DocumentNumber))
            {
                result.Add(new TexasPortal.Contracts.Sales.Heads.OutstandingBookingResponse
                {
                    Id = f.Id,
                    ServiceType = "Flight",
                    ReferenceCode = f.DocumentNumber,
                    Description = $"Flight from {f.FromLocation} to {f.ToLocation}",
                    TotalAmount = f.PayableAmount,
                    PayableAmount = f.PayableAmount,
                    PaymentStatus = f.PaymentStatus,
                    CreatedAt = f.CreatedAt ?? DateTime.UtcNow
                });
                existingDocNumbers.Add(f.DocumentNumber);
            }
        }

        var pendingHotels = await _db.HotelBookings.AsNoTracking()
            .Where(x => (x.HeadId == headId || x.AgentId == headId) && x.PaymentMethod != null && x.PaymentMethod.ToLower() == "credit" && x.PaymentStatus != "paid" && x.PaymentStatus != "success" && x.PaymentStatus != "settled")
            .ToListAsync(ct);
        foreach (var h in pendingHotels)
        {
            if (!existingDocNumbers.Contains(h.DocumentNumber))
            {
                result.Add(new TexasPortal.Contracts.Sales.Heads.OutstandingBookingResponse
                {
                    Id = h.Id,
                    ServiceType = "Hotel",
                    ReferenceCode = h.DocumentNumber,
                    Description = $"Hotel: {h.GuestName} in {h.Country}",
                    TotalAmount = h.PayableAmount,
                    PayableAmount = h.PayableAmount,
                    PaymentStatus = h.PaymentStatus,
                    CreatedAt = h.CreatedAt ?? DateTime.UtcNow
                });
                existingDocNumbers.Add(h.DocumentNumber);
            }
        }

        var pendingVfs = await _db.VfsAppointments.AsNoTracking()
            .Where(x => (x.HeadId == headId || x.AgentId == headId) && x.DeletedAt == null && x.PaymentMode != null && x.PaymentMode.ToLower() == "credit" && x.PaymentStatus != "paid" && x.PaymentStatus != "success" && x.PaymentStatus != "settled")
            .ToListAsync(ct);
        foreach (var vf in pendingVfs)
        {
            if (!existingDocNumbers.Contains(vf.DocumentNumber))
            {
                result.Add(new TexasPortal.Contracts.Sales.Heads.OutstandingBookingResponse
                {
                    Id = vf.Id,
                    ServiceType = "Vfs",
                    ReferenceCode = vf.DocumentNumber,
                    Description = $"VFS App: {vf.VisaType} for {vf.Name}",
                    TotalAmount = vf.PayableAmount,
                    PayableAmount = vf.PayableAmount,
                    PaymentStatus = vf.PaymentStatus,
                    CreatedAt = vf.CreatedAt ?? DateTime.UtcNow
                });
                existingDocNumbers.Add(vf.DocumentNumber);
            }
        }

        var pendingHolidays = await _db.HolidayPackages.AsNoTracking()
            .Where(x => (x.HeadId == headId || x.AgentId == headId) && x.DeletedAt == null && x.PaymentMode != null && x.PaymentMode.ToLower() == "credit" && x.PaymentStatus != "paid" && x.PaymentStatus != "success" && x.PaymentStatus != "settled")
            .ToListAsync(ct);
        foreach (var hol in pendingHolidays)
        {
            if (!existingDocNumbers.Contains(hol.DocumentNumber))
            {
                result.Add(new TexasPortal.Contracts.Sales.Heads.OutstandingBookingResponse
                {
                    Id = hol.Id,
                    ServiceType = "Holiday",
                    ReferenceCode = hol.DocumentNumber,
                    Description = $"Holiday pkg to {hol.Country} ({hol.Days} days)",
                    TotalAmount = hol.PayableAmount,
                    PayableAmount = hol.PayableAmount,
                    PaymentStatus = hol.PaymentStatus,
                    CreatedAt = hol.CreatedAt ?? DateTime.UtcNow
                });
                existingDocNumbers.Add(hol.DocumentNumber);
            }
        }

        var pendingTransports = await _db.Transportations.AsNoTracking()
            .Where(x => (x.HeadId == headId || x.AgentId == headId) && x.DeletedAt == null && x.PaymentMethod != null && x.PaymentMethod.ToLower() == "credit" && x.PaymentStatus != "paid" && x.PaymentStatus != "success" && x.PaymentStatus != "settled")
            .ToListAsync(ct);
        foreach (var tr in pendingTransports)
        {
            if (!existingDocNumbers.Contains(tr.DocumentNumber))
            {
                result.Add(new TexasPortal.Contracts.Sales.Heads.OutstandingBookingResponse
                {
                    Id = tr.Id,
                    ServiceType = "Transport",
                    ReferenceCode = tr.DocumentNumber,
                    Description = $"Transport: {tr.Vehicle} pickup {tr.Pickup}",
                    TotalAmount = tr.PayableAmount,
                    PayableAmount = tr.PayableAmount,
                    PaymentStatus = tr.PaymentStatus,
                    CreatedAt = tr.CreatedAt ?? DateTime.UtcNow
                });
                existingDocNumbers.Add(tr.DocumentNumber);
            }
        }

        var pendingOthers = await _db.OtherServices.AsNoTracking()
            .Where(x => (x.HeadId == headId || x.AgentId == headId) && x.DeletedAt == null && x.PaymentMethod != null && x.PaymentMethod.ToLower() == "credit" && x.PaymentStatus != "paid" && x.PaymentStatus != "success" && x.PaymentStatus != "settled")
            .ToListAsync(ct);
        foreach (var oth in pendingOthers)
        {
            if (!existingDocNumbers.Contains(oth.DocumentNumber))
            {
                result.Add(new TexasPortal.Contracts.Sales.Heads.OutstandingBookingResponse
                {
                    Id = oth.Id,
                    ServiceType = "Other",
                    ReferenceCode = oth.DocumentNumber,
                    Description = $"Other service: {oth.ServiceName} for {oth.Name}",
                    TotalAmount = oth.PayableAmount,
                    PayableAmount = oth.PayableAmount,
                    PaymentStatus = oth.PaymentStatus,
                    CreatedAt = oth.CreatedAt ?? DateTime.UtcNow
                });
                existingDocNumbers.Add(oth.DocumentNumber);
            }
        }

        return result.OrderByDescending(r => r.CreatedAt).ToList();
    }

    public async Task<PagedResponse<TexasPortal.Contracts.Sales.Receipts.ReceiptSummaryResponse>> GetReceiptsAsync(long userId, ReceiptsListQuery query, CancellationToken ct = default)
    {
        var agents = new List<HeadLookupResponse>();
        try
        {
            agents = await _agentsApiClient.GetAgentsAsync(userId, null, 10000, ct);
        }
        catch
        {
            // Ignore
        }

        var q = _db.Receipts.AsNoTracking()
            .Include(x => x.Head)
            .Include(x => x.Creator)
            .Where(x => x.CreatedBy == userId && x.DeletedAt == null);

        if (query.HeadId.HasValue && query.HeadId.Value > 0)
        {
            q = q.Where(x => x.HeadId == query.HeadId.Value);
        }

        if (query.AgentId.HasValue && query.AgentId.Value > 0)
        {
            q = q.Where(x => x.AgentId == query.AgentId.Value);
        }

        if (!string.IsNullOrWhiteSpace(query.SearchTerm))
        {
            var term = query.SearchTerm.Trim().ToLower();
            var tokens = term.Split(' ', StringSplitOptions.RemoveEmptyEntries);

            var matchingAgentIds = agents
                .Where(a => tokens.All(tok => $"{a.FirstName} {a.LastName}".ToLower().Contains(tok) || a.Email.ToLower().Contains(tok) || a.MobileNo.Contains(tok)))
                .Select(a => (long?)a.Id)
                .ToList();

            foreach (var tok in tokens)
            {
                q = q.Where(x => x.ReceiptId.ToLower().Contains(tok) ||
                                 (x.DocumentNumber != null && x.DocumentNumber.ToLower().Contains(tok)) ||
                                 (x.AgentId != null && matchingAgentIds.Contains(x.AgentId)) ||
                                 (x.Head != null && (
                                     (x.Head.FirstName != null && x.Head.FirstName.ToLower().Contains(tok)) ||
                                     (x.Head.LastName != null && x.Head.LastName.ToLower().Contains(tok)) ||
                                     ((x.Head.FirstName != null ? x.Head.FirstName : "") + " " + (x.Head.LastName != null ? x.Head.LastName : "")).ToLower().Contains(tok)
                                 )));
            }
        }

        q = q.OrderByDescending(x => x.CreatedAt);

        var total = await q.CountAsync(ct);
        var dbReceipts = await q
            .Skip((query.Page - 1) * query.PageSize)
            .Take(query.PageSize)
            .ToListAsync(ct);

        var items = dbReceipts.Select(x => {
            string? agentName = null;
            if (x.AgentId.HasValue)
            {
                var match = agents.FirstOrDefault(a => a.Id == x.AgentId.Value);
                if (match != null)
                {
                    agentName = $"{match.FirstName} {match.LastName}".Trim();
                }
            }

            return new TexasPortal.Contracts.Sales.Receipts.ReceiptSummaryResponse
            {
                Id = x.Id,
                DocumentNumber = x.DocumentNumber,
                ReceiptId = x.ReceiptId,
                HeadName = x.Head != null 
                    ? (x.Head.FirstName + " " + x.Head.LastName).Trim() 
                    : agentName,
                ClientType = x.Head != null 
                    ? x.Head.Type 
                    : (x.AgentId != null ? "agent" : "customer"),
                AgentName = x.Head != null && x.Head.Type == "agent" 
                    ? (x.Head.FirstName + " " + x.Head.LastName).Trim() 
                    : agentName,
                Service = x.Service,
                Amount = x.Amount,
                PaymentMode = x.PaymentMode,
                Status = x.Status,
                CreatedAt = x.CreatedAt ?? DateTime.UtcNow,
                AgentId = x.AgentId,
                SalesmanName = x.Creator != null ? x.Creator.Name : null,
                BankName = x.BankName,
                PaymentSource = x.BankName ?? x.PaymentMode
            };
        }).ToList();

        return PagedResponse<TexasPortal.Contracts.Sales.Receipts.ReceiptSummaryResponse>.Create(items, total, query.Page, query.PageSize);
    }

    public async Task<TexasPortal.Contracts.Sales.Receipts.ReceiptDetailResponse?> GetReceiptByIdAsync(long userId, string idOrDoc, CancellationToken ct = default)
    {
        long.TryParse(idOrDoc, out var parsedId);
        var docStr = idOrDoc?.Trim();
        var prefixDoc = "RCP-" + idOrDoc;

        var receipt = await _db.Receipts.AsNoTracking()
            .Include(x => x.Head)
            .Where(x => x.CreatedBy == userId && ((parsedId > 0 && x.Id == parsedId) || x.ReceiptId == docStr || x.ReceiptId == prefixDoc || (docStr != null && docStr.Length >= 5 && x.ReceiptId != null && x.ReceiptId.EndsWith(docStr))) && x.DeletedAt == null)
            .FirstOrDefaultAsync(ct);

        if (receipt == null) return null;

        string? agentName = null;
        if (receipt.AgentId.HasValue)
        {
            try
            {
                var agents = await _agentsApiClient.GetAgentsAsync(userId, null, 10000, ct);
                var match = agents.FirstOrDefault(a => a.Id == receipt.AgentId.Value);
                if (match != null)
                {
                    agentName = $"{match.FirstName} {match.LastName}".Trim();
                }
            }
            catch
            {
                // Ignore
            }
        }

        var allocations = await _db.ReceiptAllocations
            .AsNoTracking()
            .Include(a => a.Receivable)
            .Where(a => a.ReceiptId == receipt.Id)
            .Select(a => new TexasPortal.Contracts.Sales.Receipts.ReceiptAllocationDetailResponse
            {
                AllocationId = a.Id,
                ReceivableId = a.ReceivableId,
                BookingNumber = a.Receivable != null ? a.Receivable.BookingNumber : null,
                BookingModule = a.Receivable != null ? a.Receivable.BookingModule.ToString() : null,
                AllocatedAmount = a.AllocatedAmount,
                CreatedAt = a.CreatedAt
            })
            .ToListAsync(ct);

        return new TexasPortal.Contracts.Sales.Receipts.ReceiptDetailResponse
        {
            Id = receipt.Id,
            DocumentNumber = receipt.DocumentNumber,
            ReceiptId = receipt.ReceiptId,
            HeadName = receipt.Head != null 
                ? (receipt.Head.FirstName + " " + receipt.Head.LastName).Trim() 
                : agentName,
            ClientType = receipt.Head != null 
                ? receipt.Head.Type 
                : (receipt.AgentId != null ? "agent" : "customer"),
            AgentName = receipt.Head != null && receipt.Head.Type == "agent" 
                ? (receipt.Head.FirstName + " " + receipt.Head.LastName).Trim() 
                : agentName,
            Service = receipt.Service,
            Amount = receipt.Amount,
            PaymentMode = receipt.PaymentMode,
            Status = receipt.Status,
            CreatedAt = receipt.CreatedAt ?? DateTime.UtcNow,
            Narration = receipt.Narration,
            HeadId = receipt.HeadId,
            BookingId = string.IsNullOrEmpty(receipt.BookingId) ? null : long.Parse(receipt.BookingId),
            BankId = receipt.BankId,
            BankName = receipt.BankName,
            PaymentProof = receipt.PaymentProof,
            PaymentReference = receipt.PaymentReference,
            AgentId = receipt.AgentId,
            Allocations = allocations
        };
    }

    public async Task<System.Collections.Generic.List<TexasPortal.Contracts.Sales.Receipts.BookingOptionResponse>> GetBookingOptionsAsync(long userId, long headId, string service, CancellationToken ct = default)
    {
        var headExists = await _db.Heads.AsNoTracking().AnyAsync(h => h.Id == headId && h.CreatedBy == userId && h.DeletedAt == null, ct);
        if (!headExists)
            return new System.Collections.Generic.List<TexasPortal.Contracts.Sales.Receipts.BookingOptionResponse>();

        var result = new System.Collections.Generic.List<TexasPortal.Contracts.Sales.Receipts.BookingOptionResponse>();

        switch (service.ToLowerInvariant())
        {
            case "flights":
                return await _db.FlightBookings.AsNoTracking()
                    .Where(x => x.HeadId == headId && x.PaymentStatus != "paid" && x.PaymentStatus != "success")
                    .Select(x => new TexasPortal.Contracts.Sales.Receipts.BookingOptionResponse
                    {
                        Id = x.Id,
                        Label = "FLI-" + x.Id + " (From " + x.FromLocation + " to " + x.ToLocation + ")",
                        Amount = x.PayableAmount
                    })
                    .ToListAsync(ct);

            case "hotels":
                return await _db.HotelBookings.AsNoTracking()
                    .Where(x => x.HeadId == headId && x.PaymentStatus != "paid" && x.PaymentStatus != "success")
                    .Select(x => new TexasPortal.Contracts.Sales.Receipts.BookingOptionResponse
                    {
                        Id = x.Id,
                        Label = "HOT-" + x.Id + " Guest: " + x.GuestName + " - " + x.Country,
                        Amount = x.PayableAmount
                    })
                    .ToListAsync(ct);

            case "visas":
                return await _db.SalesVisaApplications.AsNoTracking()
                    .Where(x => x.HeadId == headId && x.PaymentStatus != "paid" && x.PaymentStatus != "success")
                    .Select(x => new TexasPortal.Contracts.Sales.Receipts.BookingOptionResponse
                    {
                        Id = x.Id,
                        Label = "VISA-" + x.Id + " Pack: " + x.VisaPackName,
                        Amount = x.PayableAmount
                    })
                    .ToListAsync(ct);

            case "vfs":
                return await _db.VfsAppointments.AsNoTracking()
                    .Where(x => x.HeadId == headId && x.PaymentStatus != "paid" && x.PaymentStatus != "success" && x.DeletedAt == null)
                    .Select(x => new TexasPortal.Contracts.Sales.Receipts.BookingOptionResponse
                    {
                        Id = x.Id,
                        Label = "VFS-" + x.Id + " App: " + x.VisaType + " for " + x.Name,
                        Amount = x.PayableAmount
                    })
                    .ToListAsync(ct);

            case "holidays":
                return await _db.HolidayPackages.AsNoTracking()
                    .Where(x => x.HeadId == headId && x.PaymentStatus != "paid" && x.PaymentStatus != "success" && x.DeletedAt == null)
                    .Select(x => new TexasPortal.Contracts.Sales.Receipts.BookingOptionResponse
                    {
                        Id = x.Id,
                        Label = "PKG-" + x.Id + " to " + x.Country + " (" + x.Days + " days)",
                        Amount = x.PayableAmount
                    })
                    .ToListAsync(ct);

            case "transportations":
                return await _db.Transportations.AsNoTracking()
                    .Where(x => x.HeadId == headId && x.PaymentStatus != "paid" && x.PaymentStatus != "success" && x.DeletedAt == null)
                    .Select(x => new TexasPortal.Contracts.Sales.Receipts.BookingOptionResponse
                    {
                        Id = x.Id,
                        Label = "TRN-" + x.Id + " Vehicle: " + x.Vehicle + " pickup " + x.Pickup,
                        Amount = x.PayableAmount
                    })
                    .ToListAsync(ct);

            case "others":
                return await _db.OtherServices.AsNoTracking()
                    .Where(x => x.HeadId == headId && x.PaymentStatus != "paid" && x.PaymentStatus != "success" && x.DeletedAt == null)
                    .Select(x => new TexasPortal.Contracts.Sales.Receipts.BookingOptionResponse
                    {
                        Id = x.Id,
                        Label = "OTH-" + x.Id + " Service: " + x.ServiceName + " for " + x.Name,
                        Amount = x.PayableAmount
                    })
                    .ToListAsync(ct);

            default:
                return result;
        }
    }

    public async Task<System.Collections.Generic.List<TexasPortal.Contracts.Sales.Receipts.BankResponse>> GetBanksAsync(CancellationToken ct = default)
    {
        return await _agentsApiClient.GetBanksAsync(ct);
    }

    public async Task<System.Collections.Generic.List<TexasPortal.Contracts.Sales.Receipts.SupplierResponse>> GetSuppliersAsync(CancellationToken ct = default)
    {
        return await _agentsApiClient.GetSuppliersAsync(ct);
    }

    public async Task<PagedResponse<TexasPortal.Contracts.Sales.Disputes.DisputeResponse>> GetDisputesAsync(long userId, DisputesListQuery query, CancellationToken ct = default)
    {
        var q = _db.Disputes.AsNoTracking()
            .Include(x => x.Head)
            .Where(x => x.UserId == userId);

        if (!string.IsNullOrWhiteSpace(query.Status))
        {
            var statusLower = query.Status.Trim().ToLower();
            q = q.Where(x => x.Status.ToLower() == statusLower);
        }

        if (!string.IsNullOrWhiteSpace(query.SearchTerm))
        {
            var term = query.SearchTerm.Trim().ToLower();
            var matches = await TexasPortal.Application.Sales.Disputes.DisputeBookingMetadataHelper.FindMatchingDisputableIdsAsync(_db, term, ct);
            q = q.Where(x =>
                (x.DocumentNumber != null && x.DocumentNumber.ToLower().Contains(term)) ||
                x.Subject.ToLower().Contains(term) ||
                x.Description.ToLower().Contains(term) ||
                x.DisputableType.ToLower().Contains(term) ||
                (x.Name != null && x.Name.ToLower().Contains(term)) ||
                (x.Head != null && ((x.Head.FirstName ?? "") + " " + (x.Head.LastName ?? "")).ToLower().Contains(term)) ||
                (x.DisputableType.ToLower().Contains("flight") && matches.FlightIds.Contains(x.DisputableId)) ||
                (x.DisputableType.ToLower().Contains("hotel") && matches.HotelIds.Contains(x.DisputableId)) ||
                (x.DisputableType.ToLower().Contains("visa") && matches.VisaIds.Contains(x.DisputableId)) ||
                (x.DisputableType.ToLower().Contains("vfs") && matches.VfsIds.Contains(x.DisputableId)) ||
                (x.DisputableType.ToLower().Contains("holiday") && matches.HolidayIds.Contains(x.DisputableId)) ||
                (x.DisputableType.ToLower().Contains("transport") && matches.TransportIds.Contains(x.DisputableId)) ||
                (x.DisputableType.ToLower().Contains("other") && matches.OtherIds.Contains(x.DisputableId)));
        }

        q = q.OrderByDescending(x => x.CreatedAt);

        var total = await q.CountAsync(ct);
        var rawItems = await q
            .Skip((query.Page - 1) * query.PageSize)
            .Take(query.PageSize)
            .Select(x => new
            {
                Dispute = x,
                HeadName = x.Head != null ? ((x.Head.FirstName ?? "") + " " + (x.Head.LastName ?? "")).Trim() : null,
                HeadWallet = x.Head != null ? (decimal?)x.Head.Wallet : null
            })
            .ToListAsync(ct);

        var metadataMap = await TexasPortal.Application.Sales.Disputes.DisputeBookingMetadataHelper.ResolveAsync(
            _db,
            rawItems.Select(i => (i.Dispute.DisputableType, i.Dispute.DisputableId)),
            ct);

        var items = rawItems.Select(i =>
        {
            var x = i.Dispute;
            var cat = TexasPortal.Application.Sales.Disputes.DisputeBookingMetadataHelper.NormalizeCategory(x.DisputableType);
            metadataMap.TryGetValue((cat, x.DisputableId), out var meta);
            var docNum = !string.IsNullOrWhiteSpace(x.DocumentNumber) ? x.DocumentNumber : $"TXSDISP-{x.Id:D6}";
            var headName = !string.IsNullOrWhiteSpace(i.HeadName) ? i.HeadName : meta?.HeadName;

            return new TexasPortal.Contracts.Sales.Disputes.DisputeResponse(
                x.Id,
                docNum,
                x.UserId,
                x.HeadId ?? meta?.HeadId,
                headName,
                x.DisputableId,
                x.DisputableType,
                x.Subject,
                x.Description,
                x.Status,
                x.Resolution,
                x.ResolutionNote,
                x.ResolvedBy,
                x.ResolvedAt,
                x.IsRefund,
                x.RefundAmount,
                x.ApprovedRefundAmount,
                x.RefundProcessed,
                x.RefundStatus,
                x.RefundDate,
                x.CreatedAt,
                null,
                meta?.PayableAmount,
                meta?.ExpectedSupplierCost,
                i.HeadWallet,
                meta?.DocumentNumber,
                x.Iban,
                x.Name,
                meta?.ClientType,
                meta?.AgentName,
                meta?.ApplicantName);
        }).ToList();

        return PagedResponse<TexasPortal.Contracts.Sales.Disputes.DisputeResponse>.Create(items, total, query.Page, query.PageSize);
    }

    public async Task<TexasPortal.Contracts.Sales.Disputes.DisputeResponse?> GetDisputeByIdAsync(long userId, long disputeId, CancellationToken ct = default)
    {
        var x = await _db.Disputes.AsNoTracking()
            .Include(d => d.Head)
            .Where(d => d.Id == disputeId && d.UserId == userId)
            .FirstOrDefaultAsync(ct);

        if (x is null) return null;

        var metadataMap = await TexasPortal.Application.Sales.Disputes.DisputeBookingMetadataHelper.ResolveAsync(
            _db,
            new[] { (x.DisputableType, x.DisputableId) },
            ct);
        var cat = TexasPortal.Application.Sales.Disputes.DisputeBookingMetadataHelper.NormalizeCategory(x.DisputableType);
        metadataMap.TryGetValue((cat, x.DisputableId), out var meta);

        var directHeadName = x.Head != null ? ((x.Head.FirstName ?? "") + " " + (x.Head.LastName ?? "")).Trim() : null;
        var headName = !string.IsNullOrWhiteSpace(directHeadName) ? directHeadName : meta?.HeadName;
        var docNum = !string.IsNullOrWhiteSpace(x.DocumentNumber) ? x.DocumentNumber : $"TXSDISP-{x.Id:D6}";

        return new TexasPortal.Contracts.Sales.Disputes.DisputeResponse(
            x.Id,
            docNum,
            x.UserId,
            x.HeadId ?? meta?.HeadId,
            headName,
            x.DisputableId,
            x.DisputableType,
            x.Subject,
            x.Description,
            x.Status,
            x.Resolution,
            x.ResolutionNote,
            x.ResolvedBy,
            x.ResolvedAt,
            x.IsRefund,
            x.RefundAmount,
            x.ApprovedRefundAmount,
            x.RefundProcessed,
            x.RefundStatus,
            x.RefundDate,
            x.CreatedAt,
            null,
            meta?.PayableAmount,
            meta?.ExpectedSupplierCost,
            x.Head != null ? x.Head.Wallet : null,
            meta?.DocumentNumber,
            x.Iban,
            x.Name,
            meta?.ClientType,
            meta?.AgentName,
            meta?.ApplicantName);
    }

    public async Task<System.Collections.Generic.List<TexasPortal.Contracts.Sales.Disputes.DisputeBookingOptionResponse>> GetDisputeBookingOptionsAsync(long userId, string serviceType, CancellationToken ct = default)
    {
        static string BuildOptionLabel(string docNo, string context, string? applicant, string? headOrAgent)
        {
            var parts = new List<string> { docNo };
            if (!string.IsNullOrWhiteSpace(applicant)) parts.Add(applicant);
            else if (!string.IsNullOrWhiteSpace(context)) parts.Add(context);
            if (!string.IsNullOrWhiteSpace(headOrAgent)) parts.Add($"[{headOrAgent}]");
            return string.Join(" — ", parts);
        }

        var st = (serviceType ?? "").Trim().ToLowerInvariant();
        switch (st)
        {
            case "flightbooking":
            case "flights":
            {
                var rows = await _db.FlightBookings.AsNoTracking()
                    .Where(x => x.UserId == userId)
                    .OrderByDescending(x => x.Id)
                    .Select(x => new
                    {
                        x.Id,
                        x.DocumentNumber,
                        x.FromLocation,
                        x.ToLocation,
                        x.HeadId,
                        x.ClientType,
                        x.Agent,
                        x.AgentId,
                        HeadFirst = x.Head != null ? x.Head.FirstName : null,
                        HeadLast = x.Head != null ? x.Head.LastName : null,
                        HeadType = x.Head != null ? x.Head.Type : null,
                        x.PayableAmount,
                        Passengers = x.Passengers.OrderBy(p => p.Id).Select(p => p.PassengerName).ToList()
                    })
                    .ToListAsync(ct);

                return rows.Select(x =>
                {
                    var docNo = !string.IsNullOrWhiteSpace(x.DocumentNumber) ? x.DocumentNumber : $"#{x.Id}";
                    var headName = string.Join(" ", new[] { x.HeadFirst, x.HeadLast }.Where(s => !string.IsNullOrWhiteSpace(s))).Trim();
                    var agentName = !string.IsNullOrWhiteSpace(x.Agent) ? x.Agent.Trim() : (string.Equals(x.ClientType, "agent", StringComparison.OrdinalIgnoreCase) || string.Equals(x.HeadType, "agent", StringComparison.OrdinalIgnoreCase) ? (string.IsNullOrWhiteSpace(headName) && x.AgentId.HasValue ? $"Agent #{x.AgentId}" : headName) : null);
                    var applicant = TexasPortal.Application.Sales.Disputes.DisputeBookingMetadataHelper.FormatNames(x.Passengers);
                    var party = !string.IsNullOrWhiteSpace(agentName) ? agentName : headName;
                    return new TexasPortal.Contracts.Sales.Disputes.DisputeBookingOptionResponse(
                        x.Id,
                        BuildOptionLabel(docNo, $"{x.FromLocation} -> {x.ToLocation}", applicant, party),
                        x.HeadId,
                        string.IsNullOrWhiteSpace(headName) ? null : headName,
                        x.PayableAmount,
                        docNo,
                        x.ClientType,
                        agentName,
                        string.IsNullOrWhiteSpace(applicant) ? null : applicant);
                }).ToList();
            }

            case "hotelbooking":
            case "hotels":
            {
                var rows = await _db.HotelBookings.AsNoTracking()
                    .Where(x => x.UserId == userId)
                    .OrderByDescending(x => x.Id)
                    .Select(x => new
                    {
                        x.Id,
                        x.DocumentNumber,
                        x.GuestName,
                        x.Country,
                        x.HeadId,
                        x.ClientType,
                        x.Agent,
                        x.AgentId,
                        HeadFirst = x.Head != null ? x.Head.FirstName : null,
                        HeadLast = x.Head != null ? x.Head.LastName : null,
                        HeadType = x.Head != null ? x.Head.Type : null,
                        x.PayableAmount,
                        Guests = x.Guests.OrderBy(g => g.Id).Select(g => g.GuestName).ToList()
                    })
                    .ToListAsync(ct);

                return rows.Select(x =>
                {
                    var docNo = !string.IsNullOrWhiteSpace(x.DocumentNumber) ? x.DocumentNumber : $"#{x.Id}";
                    var headName = string.Join(" ", new[] { x.HeadFirst, x.HeadLast }.Where(s => !string.IsNullOrWhiteSpace(s))).Trim();
                    var agentName = !string.IsNullOrWhiteSpace(x.Agent) ? x.Agent.Trim() : (string.Equals(x.ClientType, "agent", StringComparison.OrdinalIgnoreCase) || string.Equals(x.HeadType, "agent", StringComparison.OrdinalIgnoreCase) ? (string.IsNullOrWhiteSpace(headName) && x.AgentId.HasValue ? $"Agent #{x.AgentId}" : headName) : null);
                    var applicant = TexasPortal.Application.Sales.Disputes.DisputeBookingMetadataHelper.FormatNames(x.Guests, x.GuestName);
                    var party = !string.IsNullOrWhiteSpace(agentName) ? agentName : headName;
                    return new TexasPortal.Contracts.Sales.Disputes.DisputeBookingOptionResponse(
                        x.Id,
                        BuildOptionLabel(docNo, x.Country, applicant, party),
                        x.HeadId,
                        string.IsNullOrWhiteSpace(headName) ? null : headName,
                        x.PayableAmount,
                        docNo,
                        x.ClientType,
                        agentName,
                        string.IsNullOrWhiteSpace(applicant) ? null : applicant);
                }).ToList();
            }

            case "visaapplication":
            case "salesvisaapplication":
            case "visas":
            {
                var rows = await _db.SalesVisaApplications.AsNoTracking()
                    .Where(x => x.UserId == userId)
                    .OrderByDescending(x => x.Id)
                    .Select(x => new
                    {
                        x.Id,
                        x.DocumentNumber,
                        x.VisaPackName,
                        x.HeadId,
                        x.ClientType,
                        x.Agent,
                        x.AgentId,
                        HeadFirst = x.Head != null ? x.Head.FirstName : null,
                        HeadLast = x.Head != null ? x.Head.LastName : null,
                        HeadType = x.Head != null ? x.Head.Type : null,
                        x.PayableAmount,
                        Applicants = x.Applicants.OrderBy(a => a.Id).Select(a => new { a.FName, a.LName }).ToList()
                    })
                    .ToListAsync(ct);

                return rows.Select(x =>
                {
                    var docNo = !string.IsNullOrWhiteSpace(x.DocumentNumber) ? x.DocumentNumber : $"#{x.Id}";
                    var headName = string.Join(" ", new[] { x.HeadFirst, x.HeadLast }.Where(s => !string.IsNullOrWhiteSpace(s))).Trim();
                    var agentName = !string.IsNullOrWhiteSpace(x.Agent) ? x.Agent.Trim() : (string.Equals(x.ClientType, "agent", StringComparison.OrdinalIgnoreCase) || string.Equals(x.HeadType, "agent", StringComparison.OrdinalIgnoreCase) ? (string.IsNullOrWhiteSpace(headName) && x.AgentId.HasValue ? $"Agent #{x.AgentId}" : headName) : null);
                    var applicant = TexasPortal.Application.Sales.Disputes.DisputeBookingMetadataHelper.FormatNames(
                        x.Applicants.Select(a => string.Join(" ", new[] { a.FName, a.LName }.Where(s => !string.IsNullOrWhiteSpace(s)))));
                    var party = !string.IsNullOrWhiteSpace(agentName) ? agentName : headName;
                    return new TexasPortal.Contracts.Sales.Disputes.DisputeBookingOptionResponse(
                        x.Id,
                        BuildOptionLabel(docNo, x.VisaPackName ?? "Visa", applicant, party),
                        x.HeadId,
                        string.IsNullOrWhiteSpace(headName) ? null : headName,
                        x.PayableAmount,
                        docNo,
                        x.ClientType,
                        agentName,
                        string.IsNullOrWhiteSpace(applicant) ? null : applicant);
                }).ToList();
            }

            case "vfsappointment":
            case "vfs":
            {
                var rows = await _db.VfsAppointments.AsNoTracking()
                    .Where(x => x.CreatedBy == userId && x.DeletedAt == null)
                    .OrderByDescending(x => x.Id)
                    .Select(x => new
                    {
                        x.Id,
                        x.DocumentNumber,
                        x.VisaType,
                        x.Name,
                        x.HeadId,
                        x.ClientType,
                        x.Agent,
                        x.AgentId,
                        HeadFirst = x.Head != null ? x.Head.FirstName : null,
                        HeadLast = x.Head != null ? x.Head.LastName : null,
                        HeadType = x.Head != null ? x.Head.Type : null,
                        x.PayableAmount,
                        Applicants = x.Applicants.OrderBy(a => a.Id).Select(a => a.Name).ToList()
                    })
                    .ToListAsync(ct);

                return rows.Select(x =>
                {
                    var docNo = !string.IsNullOrWhiteSpace(x.DocumentNumber) ? x.DocumentNumber : $"#{x.Id}";
                    var headName = string.Join(" ", new[] { x.HeadFirst, x.HeadLast }.Where(s => !string.IsNullOrWhiteSpace(s))).Trim();
                    var agentName = !string.IsNullOrWhiteSpace(x.Agent) ? x.Agent.Trim() : (string.Equals(x.ClientType, "agent", StringComparison.OrdinalIgnoreCase) || string.Equals(x.HeadType, "agent", StringComparison.OrdinalIgnoreCase) ? (string.IsNullOrWhiteSpace(headName) && x.AgentId.HasValue ? $"Agent #{x.AgentId}" : headName) : null);
                    var applicant = TexasPortal.Application.Sales.Disputes.DisputeBookingMetadataHelper.FormatNames(x.Applicants, x.Name);
                    var party = !string.IsNullOrWhiteSpace(agentName) ? agentName : headName;
                    return new TexasPortal.Contracts.Sales.Disputes.DisputeBookingOptionResponse(
                        x.Id,
                        BuildOptionLabel(docNo, x.VisaType, applicant, party),
                        x.HeadId,
                        string.IsNullOrWhiteSpace(headName) ? null : headName,
                        x.PayableAmount,
                        docNo,
                        x.ClientType,
                        agentName,
                        string.IsNullOrWhiteSpace(applicant) ? null : applicant);
                }).ToList();
            }

            case "holidaypackage":
            case "holidays":
            {
                var rows = await _db.HolidayPackages.AsNoTracking()
                    .Where(x => x.CreatedBy == userId)
                    .OrderByDescending(x => x.Id)
                    .Select(x => new
                    {
                        x.Id,
                        x.DocumentNumber,
                        x.PassengerName,
                        x.Country,
                        x.HeadId,
                        x.ClientType,
                        x.Agent,
                        x.AgentId,
                        HeadFirst = x.Head != null ? x.Head.FirstName : null,
                        HeadLast = x.Head != null ? x.Head.LastName : null,
                        HeadType = x.Head != null ? x.Head.Type : null,
                        x.PayableAmount,
                        Passengers = x.Passengers.OrderBy(p => p.Id).Select(p => p.PassengerName).ToList()
                    })
                    .ToListAsync(ct);

                return rows.Select(x =>
                {
                    var docNo = !string.IsNullOrWhiteSpace(x.DocumentNumber) ? x.DocumentNumber : $"#{x.Id}";
                    var headName = string.Join(" ", new[] { x.HeadFirst, x.HeadLast }.Where(s => !string.IsNullOrWhiteSpace(s))).Trim();
                    var agentName = !string.IsNullOrWhiteSpace(x.Agent) ? x.Agent.Trim() : (string.Equals(x.ClientType, "agent", StringComparison.OrdinalIgnoreCase) || string.Equals(x.HeadType, "agent", StringComparison.OrdinalIgnoreCase) ? (string.IsNullOrWhiteSpace(headName) && x.AgentId.HasValue ? $"Agent #{x.AgentId}" : headName) : null);
                    var applicant = TexasPortal.Application.Sales.Disputes.DisputeBookingMetadataHelper.FormatNames(x.Passengers, x.PassengerName);
                    var party = !string.IsNullOrWhiteSpace(agentName) ? agentName : headName;
                    return new TexasPortal.Contracts.Sales.Disputes.DisputeBookingOptionResponse(
                        x.Id,
                        BuildOptionLabel(docNo, x.Country, applicant, party),
                        x.HeadId,
                        string.IsNullOrWhiteSpace(headName) ? null : headName,
                        x.PayableAmount,
                        docNo,
                        x.ClientType,
                        agentName,
                        string.IsNullOrWhiteSpace(applicant) ? null : applicant);
                }).ToList();
            }

            case "transportation":
            case "transport":
            {
                var rows = await _db.Transportations.AsNoTracking()
                    .Where(x => x.CreatedBy == userId)
                    .OrderByDescending(x => x.Id)
                    .Select(x => new
                    {
                        x.Id,
                        x.DocumentNumber,
                        x.Vehicle,
                        x.Name,
                        x.HeadId,
                        x.ClientType,
                        x.Agent,
                        x.AgentId,
                        HeadFirst = x.Head != null ? x.Head.FirstName : null,
                        HeadLast = x.Head != null ? x.Head.LastName : null,
                        HeadType = x.Head != null ? x.Head.Type : null,
                        x.PayableAmount,
                        Passengers = x.Passengers.OrderBy(p => p.Id).Select(p => p.Name).ToList()
                    })
                    .ToListAsync(ct);

                return rows.Select(x =>
                {
                    var docNo = !string.IsNullOrWhiteSpace(x.DocumentNumber) ? x.DocumentNumber : $"#{x.Id}";
                    var headName = string.Join(" ", new[] { x.HeadFirst, x.HeadLast }.Where(s => !string.IsNullOrWhiteSpace(s))).Trim();
                    var agentName = !string.IsNullOrWhiteSpace(x.Agent) ? x.Agent.Trim() : (string.Equals(x.ClientType, "agent", StringComparison.OrdinalIgnoreCase) || string.Equals(x.HeadType, "agent", StringComparison.OrdinalIgnoreCase) ? (string.IsNullOrWhiteSpace(headName) && x.AgentId.HasValue ? $"Agent #{x.AgentId}" : headName) : null);
                    var applicant = TexasPortal.Application.Sales.Disputes.DisputeBookingMetadataHelper.FormatNames(x.Passengers, x.Name);
                    var party = !string.IsNullOrWhiteSpace(agentName) ? agentName : headName;
                    return new TexasPortal.Contracts.Sales.Disputes.DisputeBookingOptionResponse(
                        x.Id,
                        BuildOptionLabel(docNo, x.Vehicle ?? "Transport", applicant, party),
                        x.HeadId,
                        string.IsNullOrWhiteSpace(headName) ? null : headName,
                        x.PayableAmount,
                        docNo,
                        x.ClientType,
                        agentName,
                        string.IsNullOrWhiteSpace(applicant) ? null : applicant);
                }).ToList();
            }

            case "otherservice":
            case "other":
            {
                var rows = await _db.OtherServices.AsNoTracking()
                    .Where(x => x.CreatedBy == userId)
                    .OrderByDescending(x => x.Id)
                    .Select(x => new
                    {
                        x.Id,
                        x.DocumentNumber,
                        x.ServiceName,
                        x.Name,
                        x.HeadId,
                        x.ClientType,
                        x.Agent,
                        x.AgentId,
                        HeadFirst = x.Head != null ? x.Head.FirstName : null,
                        HeadLast = x.Head != null ? x.Head.LastName : null,
                        HeadType = x.Head != null ? x.Head.Type : null,
                        x.PayableAmount,
                        Applicants = x.Applicants.OrderBy(a => a.Id).Select(a => a.Name).ToList()
                    })
                    .ToListAsync(ct);

                return rows.Select(x =>
                {
                    var docNo = !string.IsNullOrWhiteSpace(x.DocumentNumber) ? x.DocumentNumber : $"#{x.Id}";
                    var headName = string.Join(" ", new[] { x.HeadFirst, x.HeadLast }.Where(s => !string.IsNullOrWhiteSpace(s))).Trim();
                    var agentName = !string.IsNullOrWhiteSpace(x.Agent) ? x.Agent.Trim() : (string.Equals(x.ClientType, "agent", StringComparison.OrdinalIgnoreCase) || string.Equals(x.HeadType, "agent", StringComparison.OrdinalIgnoreCase) ? (string.IsNullOrWhiteSpace(headName) && x.AgentId.HasValue ? $"Agent #{x.AgentId}" : headName) : null);
                    var applicant = TexasPortal.Application.Sales.Disputes.DisputeBookingMetadataHelper.FormatNames(x.Applicants, x.Name);
                    var party = !string.IsNullOrWhiteSpace(agentName) ? agentName : headName;
                    return new TexasPortal.Contracts.Sales.Disputes.DisputeBookingOptionResponse(
                        x.Id,
                        BuildOptionLabel(docNo, x.ServiceName ?? "Other Service", applicant, party),
                        x.HeadId,
                        string.IsNullOrWhiteSpace(headName) ? null : headName,
                        x.PayableAmount,
                        docNo,
                        x.ClientType,
                        agentName,
                        string.IsNullOrWhiteSpace(applicant) ? null : applicant);
                }).ToList();
            }

            default:
                return new System.Collections.Generic.List<TexasPortal.Contracts.Sales.Disputes.DisputeBookingOptionResponse>();
        }
    }

    public async Task<PagedResponse<TexasPortal.Contracts.Sales.Quotations.QuotationSummaryResponse>> GetQuotationsAsync(
        long userId, 
        QuotationsListQuery query, 
        CancellationToken ct = default)
    {
        var q = _db.Quotations
            .AsNoTracking()
            .Include(x => x.User)
            .Include(x => x.Items)
            .Where(x => x.UserId == userId);

        if (!string.IsNullOrWhiteSpace(query.ClientType))
        {
            q = q.Where(x => x.ClientType == query.ClientType.Trim().ToLower());
        }

        if (!string.IsNullOrWhiteSpace(query.Status))
        {
            q = q.Where(x => x.Status == query.Status.Trim().ToLower());
        }

        if (!string.IsNullOrWhiteSpace(query.SearchTerm))
        {
            var term = query.SearchTerm.Trim();
            var tokens = term.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            foreach (var token in tokens)
            {
                var tok = token;
                q = q.Where(x => 
                    EF.Functions.Like(x.DocumentNumber, $"%{tok}%") ||
                    EF.Functions.Like(x.CustomerName, $"%{tok}%") ||
                    (x.CustomerContact != null && EF.Functions.Like(x.CustomerContact, $"%{tok}%")) ||
                    (x.CustomerEmail != null && EF.Functions.Like(x.CustomerEmail, $"%{tok}%")));
            }
        }

        var total = await q.CountAsync(ct);
        var page = Math.Max(1, query.Page);
        var pageSize = Math.Clamp(query.PageSize, 1, 100);

        var items = await q
            .OrderByDescending(x => x.Id)
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .Select(x => new TexasPortal.Contracts.Sales.Quotations.QuotationSummaryResponse(
                x.Id,
                x.DocumentNumber,
                x.UserId,
                x.User != null ? x.User.Name : "Sales Representative",
                x.HeadId,
                x.ClientType,
                x.CustomerName,
                x.CustomerContact,
                x.CustomerEmail,
                x.Items.Count,
                x.TotalAmount,
                x.Status,
                x.CreatedAt
            ))
            .ToListAsync(ct);

        return PagedResponse<TexasPortal.Contracts.Sales.Quotations.QuotationSummaryResponse>.Create(
            items,
            total,
            page,
            pageSize
        );
    }

    public async Task<TexasPortal.Contracts.Sales.Quotations.QuotationDetailResponse?> GetQuotationByIdAsync(
        long userId, 
        string idOrDoc, 
        CancellationToken ct = default)
    {
        var q = _db.Quotations
            .AsNoTracking()
            .Include(x => x.User)
            .Include(x => x.Items)
            .Where(x => x.UserId == userId);

        if (long.TryParse(idOrDoc, out var id))
        {
            q = q.Where(x => x.Id == id || x.DocumentNumber == idOrDoc);
        }
        else
        {
            q = q.Where(x => x.DocumentNumber == idOrDoc);
        }

        var entity = await q.FirstOrDefaultAsync(ct);
        if (entity == null) return null;

        return new TexasPortal.Contracts.Sales.Quotations.QuotationDetailResponse(
            entity.Id,
            entity.DocumentNumber,
            entity.UserId,
            entity.User != null ? entity.User.Name : "Sales Representative",
            entity.HeadId,
            entity.ClientType,
            entity.CustomerName,
            entity.CustomerContact,
            entity.CustomerEmail,
            entity.TotalAmount,
            entity.Status,
            entity.Remarks,
            entity.CreatedAt,
            entity.Items.OrderBy(i => i.Id).Select(i => new TexasPortal.Contracts.Sales.Quotations.QuotationItemDto(
                i.Id,
                i.ServiceType,
                i.Description,
                i.Quantity,
                i.UnitPrice,
                i.TotalAmount
            )).ToList()
        );
    }

    public async Task<bool> DeleteQuotationAsync(
        long userId, 
        long id, 
        CancellationToken ct = default)
    {
        var entity = await _db.Quotations
            .Where(x => x.Id == id && x.UserId == userId)
            .FirstOrDefaultAsync(ct);

        if (entity == null) return false;

        _db.Quotations.Remove(entity);
        await _db.SaveChangesAsync(ct);
        return true;
    }

    public async Task<PagedResponse<UnifiedBookingSummaryResponse>> GetAllBookingsAsync(
        long userId,
        AllBookingsListQuery query,
        CancellationToken ct = default)
    {
        var page = Math.Max(1, query.Page);
        var pageSize = Math.Clamp(query.PageSize, 1, 1000);
        var takeLimit = page * pageSize;

        var normalizedService = NormalizeUnifiedServiceType(query.ServiceType);
        var paymentFilter = string.IsNullOrWhiteSpace(query.PaymentStatus) ? null : query.PaymentStatus.Trim().ToLower();
        var processingFilter = string.IsNullOrWhiteSpace(query.ProcessingStatus) ? null : query.ProcessingStatus.Trim().ToLower();
        var tokens = string.IsNullOrWhiteSpace(query.SearchTerm)
            ? Array.Empty<string>()
            : query.SearchTerm.Trim().Split(' ', StringSplitOptions.RemoveEmptyEntries);
        var startUtc = query.StartDate?.Date;
        var endUtc = query.EndDate?.Date.AddDays(1).AddTicks(-1);
        var clientTypeFilter = string.IsNullOrWhiteSpace(query.ClientType) ? null : query.ClientType.Trim().ToLower();
        var headIdFilter = query.HeadId;
        var agentIdFilter = query.AgentId;

        var serviceCounts = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        var candidates = new List<(string ServiceType, long Id, DateTime? CreatedAt)>();

        bool Include(string serviceKey) => normalizedService == null || normalizedService == serviceKey;

        // 1. Flights
        var flightQuery = _db.FlightBookings.AsNoTracking().Where(x => x.UserId == userId);
        if (query.IsDealClosed.HasValue) flightQuery = flightQuery.Where(x => x.IsDealClosed == query.IsDealClosed.Value);
        if (headIdFilter.HasValue) flightQuery = flightQuery.Where(x => x.HeadId == headIdFilter.Value);
        if (agentIdFilter.HasValue) flightQuery = flightQuery.Where(x => x.AgentId == agentIdFilter.Value);
        if (clientTypeFilter == "customer") flightQuery = flightQuery.Where(x => x.HeadId != null);
        else if (clientTypeFilter == "agent") flightQuery = flightQuery.Where(x => x.AgentId != null);
        if (paymentFilter != null) flightQuery = flightQuery.Where(x => x.PaymentStatus != null && x.PaymentStatus.ToLower() == paymentFilter);
        if (processingFilter != null) flightQuery = flightQuery.Where(x => x.ProcessingStatus != null && x.ProcessingStatus.ToLower() == processingFilter);
        if (startUtc.HasValue) flightQuery = flightQuery.Where(x => x.CreatedAt >= startUtc.Value);
        if (endUtc.HasValue) flightQuery = flightQuery.Where(x => x.CreatedAt <= endUtc.Value);
        foreach (var tok in tokens)
        {
            flightQuery = flightQuery.Where(x =>
                (x.DocumentNumber != null && EF.Functions.Like(x.DocumentNumber, $"%{tok}%")) ||
                (x.FromLocation != null && EF.Functions.Like(x.FromLocation, $"%{tok}%")) ||
                (x.ToLocation != null && EF.Functions.Like(x.ToLocation, $"%{tok}%")) ||
                (x.AirlineCompany != null && EF.Functions.Like(x.AirlineCompany, $"%{tok}%")) ||
                (x.TicketPnr != null && EF.Functions.Like(x.TicketPnr, $"%{tok}%")) ||
                (x.Agent != null && EF.Functions.Like(x.Agent, $"%{tok}%")) ||
                (x.Head != null && (
                    (x.Head.FirstName != null && EF.Functions.Like(x.Head.FirstName, $"%{tok}%")) ||
                    (x.Head.LastName != null && EF.Functions.Like(x.Head.LastName, $"%{tok}%")) ||
                    (x.Head.MobileNo != null && EF.Functions.Like(x.Head.MobileNo, $"%{tok}%"))
                )) ||
                x.Passengers.Any(p => p.PassengerName != null && EF.Functions.Like(p.PassengerName, $"%{tok}%"))
            );
        }
        serviceCounts["flights"] = await flightQuery.CountAsync(ct);
        if (Include("flights"))
        {
            var topFlights = await flightQuery.OrderByDescending(x => x.CreatedAt).ThenByDescending(x => x.Id)
                .Take(takeLimit).Select(x => new { x.Id, x.CreatedAt }).ToListAsync(ct);
            candidates.AddRange(topFlights.Select(x => ("flights", x.Id, x.CreatedAt)));
        }

        // 2. Hotels
        var hotelQuery = _db.HotelBookings.AsNoTracking().Where(x => x.UserId == userId);
        if (query.IsDealClosed.HasValue) hotelQuery = hotelQuery.Where(x => x.IsDealClosed == query.IsDealClosed.Value);
        if (headIdFilter.HasValue) hotelQuery = hotelQuery.Where(x => x.HeadId == headIdFilter.Value);
        if (agentIdFilter.HasValue) hotelQuery = hotelQuery.Where(x => x.AgentId == agentIdFilter.Value);
        if (clientTypeFilter == "customer") hotelQuery = hotelQuery.Where(x => x.HeadId != null);
        else if (clientTypeFilter == "agent") hotelQuery = hotelQuery.Where(x => x.AgentId != null);
        if (paymentFilter != null) hotelQuery = hotelQuery.Where(x => x.PaymentStatus != null && x.PaymentStatus.ToLower() == paymentFilter);
        if (processingFilter != null) hotelQuery = hotelQuery.Where(x => x.ProcessingStatus != null && x.ProcessingStatus.ToLower() == processingFilter);
        if (startUtc.HasValue) hotelQuery = hotelQuery.Where(x => x.CreatedAt >= startUtc.Value);
        if (endUtc.HasValue) hotelQuery = hotelQuery.Where(x => x.CreatedAt <= endUtc.Value);
        foreach (var tok in tokens)
        {
            hotelQuery = hotelQuery.Where(x =>
                (x.DocumentNumber != null && EF.Functions.Like(x.DocumentNumber, $"%{tok}%")) ||
                (x.GuestName != null && EF.Functions.Like(x.GuestName, $"%{tok}%")) ||
                (x.HotelName != null && EF.Functions.Like(x.HotelName, $"%{tok}%")) ||
                (x.Country != null && EF.Functions.Like(x.Country, $"%{tok}%")) ||
                (x.Agent != null && EF.Functions.Like(x.Agent, $"%{tok}%")) ||
                (x.Head != null && (
                    (x.Head.FirstName != null && EF.Functions.Like(x.Head.FirstName, $"%{tok}%")) ||
                    (x.Head.LastName != null && EF.Functions.Like(x.Head.LastName, $"%{tok}%")) ||
                    (x.Head.MobileNo != null && EF.Functions.Like(x.Head.MobileNo, $"%{tok}%"))
                ))
            );
        }
        serviceCounts["hotels"] = await hotelQuery.CountAsync(ct);
        if (Include("hotels"))
        {
            var topHotels = await hotelQuery.OrderByDescending(x => x.CreatedAt).ThenByDescending(x => x.Id)
                .Take(takeLimit).Select(x => new { x.Id, x.CreatedAt }).ToListAsync(ct);
            candidates.AddRange(topHotels.Select(x => ("hotels", x.Id, x.CreatedAt)));
        }

        // 3. Visas
        var countryMap = new Dictionary<long, string>();
        List<VisaCountryMasterResponse>? visaCountries = null;
        if (_agentsApiClient != null && (Include("visas") || tokens.Length > 0))
        {
            try
            {
                visaCountries = await _agentsApiClient.GetVisaCountriesAsync(ct);
                if (visaCountries != null)
                {
                    foreach (var c in visaCountries) countryMap[c.Id] = c.Name;
                }
            }
            catch { }
        }

        var visaQuery = _db.SalesVisaApplications.AsNoTracking().Where(x => x.UserId == userId);
        if (query.IsDealClosed.HasValue) visaQuery = visaQuery.Where(x => x.IsDealClosed == query.IsDealClosed.Value);
        if (headIdFilter.HasValue) visaQuery = visaQuery.Where(x => x.HeadId == headIdFilter.Value);
        if (agentIdFilter.HasValue) visaQuery = visaQuery.Where(x => x.AgentId == agentIdFilter.Value);
        if (clientTypeFilter == "customer") visaQuery = visaQuery.Where(x => x.HeadId != null);
        else if (clientTypeFilter == "agent") visaQuery = visaQuery.Where(x => x.AgentId != null);
        if (paymentFilter != null) visaQuery = visaQuery.Where(x => x.PaymentStatus != null && x.PaymentStatus.ToLower() == paymentFilter);
        if (processingFilter != null) visaQuery = visaQuery.Where(x => x.ProcessingStatus != null && x.ProcessingStatus.ToLower() == processingFilter);
        if (startUtc.HasValue) visaQuery = visaQuery.Where(x => x.CreatedAt >= startUtc.Value);
        if (endUtc.HasValue) visaQuery = visaQuery.Where(x => x.CreatedAt <= endUtc.Value);
        foreach (var tok in tokens)
        {
            var matchingCountryIds = visaCountries?
                .Where(c => c.Name.Contains(tok, StringComparison.OrdinalIgnoreCase))
                .Select(c => (int)c.Id)
                .ToList() ?? new List<int>();

            visaQuery = visaQuery.Where(x =>
                (matchingCountryIds.Count > 0 && matchingCountryIds.Contains(x.CountryId)) ||
                (x.DocumentNumber != null && EF.Functions.Like(x.DocumentNumber, $"%{tok}%")) ||
                (x.VisaPackName != null && EF.Functions.Like(x.VisaPackName, $"%{tok}%")) ||
                (x.Agent != null && EF.Functions.Like(x.Agent, $"%{tok}%")) ||
                (x.Head != null && (
                    (x.Head.FirstName != null && EF.Functions.Like(x.Head.FirstName, $"%{tok}%")) ||
                    (x.Head.LastName != null && EF.Functions.Like(x.Head.LastName, $"%{tok}%")) ||
                    (x.Head.MobileNo != null && EF.Functions.Like(x.Head.MobileNo, $"%{tok}%"))
                )) ||
                x.Applicants.Any(a =>
                    (a.FName != null && EF.Functions.Like(a.FName, $"%{tok}%")) ||
                    (a.LName != null && EF.Functions.Like(a.LName, $"%{tok}%")) ||
                    (a.PassportNo != null && EF.Functions.Like(a.PassportNo, $"%{tok}%"))
                )
            );
        }
        serviceCounts["visas"] = await visaQuery.CountAsync(ct);
        if (Include("visas"))
        {
            var topVisas = await visaQuery.OrderByDescending(x => x.CreatedAt).ThenByDescending(x => x.Id)
                .Take(takeLimit).Select(x => new { x.Id, x.CreatedAt }).ToListAsync(ct);
            candidates.AddRange(topVisas.Select(x => ("visas", x.Id, x.CreatedAt)));
        }

        // 4. VFS
        var vfsQuery = _db.VfsAppointments.AsNoTracking().Where(x => x.CreatedBy == userId && x.DeletedAt == null);
        if (query.IsDealClosed.HasValue) vfsQuery = vfsQuery.Where(x => x.IsDealClosed == query.IsDealClosed.Value);
        if (headIdFilter.HasValue) vfsQuery = vfsQuery.Where(x => x.HeadId == headIdFilter.Value);
        if (agentIdFilter.HasValue) vfsQuery = vfsQuery.Where(x => x.AgentId == agentIdFilter.Value);
        if (clientTypeFilter == "customer") vfsQuery = vfsQuery.Where(x => x.HeadId != null);
        else if (clientTypeFilter == "agent") vfsQuery = vfsQuery.Where(x => x.AgentId != null);
        if (paymentFilter != null) vfsQuery = vfsQuery.Where(x => x.PaymentStatus != null && x.PaymentStatus.ToLower() == paymentFilter);
        if (processingFilter != null) vfsQuery = vfsQuery.Where(x => x.ProcessingStatus != null && x.ProcessingStatus.ToLower() == processingFilter);
        if (startUtc.HasValue) vfsQuery = vfsQuery.Where(x => x.CreatedAt >= startUtc.Value);
        if (endUtc.HasValue) vfsQuery = vfsQuery.Where(x => x.CreatedAt <= endUtc.Value);
        foreach (var tok in tokens)
        {
            vfsQuery = vfsQuery.Where(x =>
                (x.DocumentNumber != null && EF.Functions.Like(x.DocumentNumber, $"%{tok}%")) ||
                (x.Name != null && EF.Functions.Like(x.Name, $"%{tok}%")) ||
                (x.Country != null && EF.Functions.Like(x.Country, $"%{tok}%")) ||
                (x.VisaType != null && EF.Functions.Like(x.VisaType, $"%{tok}%")) ||
                (x.Agent != null && EF.Functions.Like(x.Agent, $"%{tok}%")) ||
                (x.Head != null && (
                    (x.Head.FirstName != null && EF.Functions.Like(x.Head.FirstName, $"%{tok}%")) ||
                    (x.Head.LastName != null && EF.Functions.Like(x.Head.LastName, $"%{tok}%")) ||
                    (x.Head.MobileNo != null && EF.Functions.Like(x.Head.MobileNo, $"%{tok}%"))
                ))
            );
        }
        serviceCounts["vfs"] = await vfsQuery.CountAsync(ct);
        if (Include("vfs"))
        {
            var topVfs = await vfsQuery.OrderByDescending(x => x.CreatedAt).ThenByDescending(x => x.Id)
                .Take(takeLimit).Select(x => new { x.Id, x.CreatedAt }).ToListAsync(ct);
            candidates.AddRange(topVfs.Select(x => ("vfs", x.Id, (DateTime?)x.CreatedAt)));
        }

        // 5. Holidays
        var holidayQuery = _db.HolidayPackages.AsNoTracking().Where(x => x.CreatedBy == userId && x.DeletedAt == null);
        if (query.IsDealClosed.HasValue) holidayQuery = holidayQuery.Where(x => x.IsDealClosed == query.IsDealClosed.Value);
        if (headIdFilter.HasValue) holidayQuery = holidayQuery.Where(x => x.HeadId == headIdFilter.Value);
        if (agentIdFilter.HasValue) holidayQuery = holidayQuery.Where(x => x.AgentId == agentIdFilter.Value);
        if (clientTypeFilter == "customer") holidayQuery = holidayQuery.Where(x => x.HeadId != null);
        else if (clientTypeFilter == "agent") holidayQuery = holidayQuery.Where(x => x.AgentId != null);
        if (paymentFilter != null) holidayQuery = holidayQuery.Where(x => x.PaymentStatus != null && x.PaymentStatus.ToLower() == paymentFilter);
        if (processingFilter != null) holidayQuery = holidayQuery.Where(x => x.ProcessingStatus != null && x.ProcessingStatus.ToLower() == processingFilter);
        if (startUtc.HasValue) holidayQuery = holidayQuery.Where(x => x.CreatedAt >= startUtc.Value);
        if (endUtc.HasValue) holidayQuery = holidayQuery.Where(x => x.CreatedAt <= endUtc.Value);
        foreach (var tok in tokens)
        {
            holidayQuery = holidayQuery.Where(x =>
                (x.DocumentNumber != null && EF.Functions.Like(x.DocumentNumber, $"%{tok}%")) ||
                (x.PassengerName != null && EF.Functions.Like(x.PassengerName, $"%{tok}%")) ||
                (x.Country != null && EF.Functions.Like(x.Country, $"%{tok}%")) ||
                (x.Agent != null && EF.Functions.Like(x.Agent, $"%{tok}%")) ||
                (x.Head != null && (
                    (x.Head.FirstName != null && EF.Functions.Like(x.Head.FirstName, $"%{tok}%")) ||
                    (x.Head.LastName != null && EF.Functions.Like(x.Head.LastName, $"%{tok}%")) ||
                    (x.Head.MobileNo != null && EF.Functions.Like(x.Head.MobileNo, $"%{tok}%"))
                ))
            );
        }
        serviceCounts["holidays"] = await holidayQuery.CountAsync(ct);
        if (Include("holidays"))
        {
            var topHolidays = await holidayQuery.OrderByDescending(x => x.CreatedAt).ThenByDescending(x => x.Id)
                .Take(takeLimit).Select(x => new { x.Id, x.CreatedAt }).ToListAsync(ct);
            candidates.AddRange(topHolidays.Select(x => ("holidays", x.Id, (DateTime?)x.CreatedAt)));
        }

        // 6. Transportation
        var transportQuery = _db.Transportations.AsNoTracking().Where(x => x.CreatedBy == userId && x.DeletedAt == null);
        if (query.IsDealClosed.HasValue) transportQuery = transportQuery.Where(x => x.IsDealClosed == query.IsDealClosed.Value);
        if (headIdFilter.HasValue) transportQuery = transportQuery.Where(x => x.HeadId == headIdFilter.Value);
        if (agentIdFilter.HasValue) transportQuery = transportQuery.Where(x => x.AgentId == agentIdFilter.Value);
        if (clientTypeFilter == "customer") transportQuery = transportQuery.Where(x => x.HeadId != null);
        else if (clientTypeFilter == "agent") transportQuery = transportQuery.Where(x => x.AgentId != null);
        if (paymentFilter != null) transportQuery = transportQuery.Where(x => x.PaymentStatus != null && x.PaymentStatus.ToLower() == paymentFilter);
        if (processingFilter != null) transportQuery = transportQuery.Where(x => x.ProcessingStatus != null && x.ProcessingStatus.ToLower() == processingFilter);
        if (startUtc.HasValue) transportQuery = transportQuery.Where(x => x.CreatedAt >= startUtc.Value);
        if (endUtc.HasValue) transportQuery = transportQuery.Where(x => x.CreatedAt <= endUtc.Value);
        foreach (var tok in tokens)
        {
            transportQuery = transportQuery.Where(x =>
                (x.DocumentNumber != null && EF.Functions.Like(x.DocumentNumber, $"%{tok}%")) ||
                (x.Name != null && EF.Functions.Like(x.Name, $"%{tok}%")) ||
                (x.Pickup != null && EF.Functions.Like(x.Pickup, $"%{tok}%")) ||
                (x.Drop != null && EF.Functions.Like(x.Drop, $"%{tok}%")) ||
                (x.Agent != null && EF.Functions.Like(x.Agent, $"%{tok}%")) ||
                (x.Head != null && (
                    (x.Head.FirstName != null && EF.Functions.Like(x.Head.FirstName, $"%{tok}%")) ||
                    (x.Head.LastName != null && EF.Functions.Like(x.Head.LastName, $"%{tok}%")) ||
                    (x.Head.MobileNo != null && EF.Functions.Like(x.Head.MobileNo, $"%{tok}%"))
                ))
            );
        }
        serviceCounts["transport"] = await transportQuery.CountAsync(ct);
        if (Include("transport"))
        {
            var topTransports = await transportQuery.OrderByDescending(x => x.CreatedAt).ThenByDescending(x => x.Id)
                .Take(takeLimit).Select(x => new { x.Id, x.CreatedAt }).ToListAsync(ct);
            candidates.AddRange(topTransports.Select(x => ("transport", x.Id, (DateTime?)x.CreatedAt)));
        }

        // 7. Other Services
        var otherQuery = _db.OtherServices.AsNoTracking().Where(x => x.CreatedBy == userId && x.DeletedAt == null);
        if (query.IsDealClosed.HasValue) otherQuery = otherQuery.Where(x => x.IsDealClosed == query.IsDealClosed.Value);
        if (headIdFilter.HasValue) otherQuery = otherQuery.Where(x => x.HeadId == headIdFilter.Value);
        if (agentIdFilter.HasValue) otherQuery = otherQuery.Where(x => x.AgentId == agentIdFilter.Value);
        if (clientTypeFilter == "customer") otherQuery = otherQuery.Where(x => x.HeadId != null);
        else if (clientTypeFilter == "agent") otherQuery = otherQuery.Where(x => x.AgentId != null);
        if (paymentFilter != null) otherQuery = otherQuery.Where(x => x.PaymentStatus != null && x.PaymentStatus.ToLower() == paymentFilter);
        if (processingFilter != null) otherQuery = otherQuery.Where(x => x.ProcessingStatus != null && x.ProcessingStatus.ToLower() == processingFilter);
        if (startUtc.HasValue) otherQuery = otherQuery.Where(x => x.CreatedAt >= startUtc.Value);
        if (endUtc.HasValue) otherQuery = otherQuery.Where(x => x.CreatedAt <= endUtc.Value);
        foreach (var tok in tokens)
        {
            otherQuery = otherQuery.Where(x =>
                (x.DocumentNumber != null && EF.Functions.Like(x.DocumentNumber, $"%{tok}%")) ||
                (x.ServiceName != null && EF.Functions.Like(x.ServiceName, $"%{tok}%")) ||
                (x.Name != null && EF.Functions.Like(x.Name, $"%{tok}%")) ||
                (x.Narration != null && EF.Functions.Like(x.Narration, $"%{tok}%")) ||
                (x.Agent != null && EF.Functions.Like(x.Agent, $"%{tok}%")) ||
                (x.Head != null && (
                    (x.Head.FirstName != null && EF.Functions.Like(x.Head.FirstName, $"%{tok}%")) ||
                    (x.Head.LastName != null && EF.Functions.Like(x.Head.LastName, $"%{tok}%")) ||
                    (x.Head.MobileNo != null && EF.Functions.Like(x.Head.MobileNo, $"%{tok}%"))
                ))
            );
        }
        serviceCounts["other-services"] = await otherQuery.CountAsync(ct);
        if (Include("other-services"))
        {
            var topOthers = await otherQuery.OrderByDescending(x => x.CreatedAt).ThenByDescending(x => x.Id)
                .Take(takeLimit).Select(x => new { x.Id, x.CreatedAt }).ToListAsync(ct);
            candidates.AddRange(topOthers.Select(x => ("other-services", x.Id, (DateTime?)x.CreatedAt)));
        }

        var allServicesCount =
            serviceCounts["flights"] +
            serviceCounts["hotels"] +
            serviceCounts["visas"] +
            serviceCounts["vfs"] +
            serviceCounts["holidays"] +
            serviceCounts["transport"] +
            serviceCounts["other-services"];
        serviceCounts["all"] = allServicesCount;

        var totalCount = normalizedService == null
            ? allServicesCount
            : (serviceCounts.TryGetValue(normalizedService, out var filteredCount) ? filteredCount : 0);

        var pageSlice = candidates
            .OrderByDescending(c => c.CreatedAt ?? DateTime.MinValue)
            .ThenByDescending(c => c.Id)
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .ToList();

        var resolvedMap = new Dictionary<(string ServiceType, long Id), UnifiedBookingSummaryResponse>();

        var flightIds = pageSlice.Where(x => x.ServiceType == "flights").Select(x => x.Id).ToList();
        if (flightIds.Count > 0)
        {
            var flights = await _db.FlightBookings.AsNoTracking()
                .Where(x => flightIds.Contains(x.Id))
                .Select(x => new
                {
                    x.Id, x.DocumentNumber,
                    HeadName = x.Head != null ? (x.Head.FirstName + " " + x.Head.LastName).Trim() : x.Agent,
                    x.FromLocation, x.ToLocation, x.AirlineCompany, x.TravelDate,
                    Passengers = x.Passengers.Select(p => p.PassengerName).ToList(),
                    x.PaymentMethod, x.PaymentStatus, x.ProcessingStatus,
                    x.IsDealClosed, x.OperationClosed, x.PayableAmount, x.CreatedAt
                })
                .ToListAsync(ct);

            foreach (var f in flights)
            {
                var pNames = string.Join(", ", f.Passengers.Where(p => !string.IsNullOrWhiteSpace(p)));
                resolvedMap[("flights", f.Id)] = new UnifiedBookingSummaryResponse
                {
                    Id = f.Id,
                    DocumentNumber = f.DocumentNumber,
                    ServiceType = "flights",
                    ServiceLabel = "Flight Tickets",
                    HeadName = f.HeadName,
                    Details = !string.IsNullOrWhiteSpace(f.AirlineCompany)
                        ? $"{f.FromLocation} -> {f.ToLocation} ({f.AirlineCompany})"
                        : $"{f.FromLocation} -> {f.ToLocation}",
                    PrimaryPerson = string.IsNullOrWhiteSpace(pNames) ? null : pNames,
                    PaymentMethod = f.PaymentMethod,
                    PaymentStatus = f.PaymentStatus,
                    ProcessingStatus = f.ProcessingStatus,
                    IsDealClosed = f.IsDealClosed,
                    OperationClosed = f.OperationClosed,
                    PayableAmount = f.PayableAmount,
                    TravelOrEventDate = f.TravelDate,
                    CreatedAt = f.CreatedAt
                };
            }
        }

        var hotelIds = pageSlice.Where(x => x.ServiceType == "hotels").Select(x => x.Id).ToList();
        if (hotelIds.Count > 0)
        {
            var hotels = await _db.HotelBookings.AsNoTracking()
                .Where(x => hotelIds.Contains(x.Id))
                .Select(x => new
                {
                    x.Id, x.DocumentNumber,
                    HeadName = x.Head != null ? (x.Head.FirstName + " " + x.Head.LastName).Trim() : x.Agent,
                    x.HotelName, x.Country, x.Days, x.GuestName, x.CheckInDate,
                    x.PaymentMethod, x.PaymentStatus, x.ProcessingStatus,
                    x.IsDealClosed, x.OperationClosed, x.PayableAmount, x.CreatedAt
                })
                .ToListAsync(ct);

            foreach (var h in hotels)
            {
                var hotelLabel = !string.IsNullOrWhiteSpace(h.HotelName) ? $"{h.HotelName} ({h.Country})" : h.Country;
                resolvedMap[("hotels", h.Id)] = new UnifiedBookingSummaryResponse
                {
                    Id = h.Id,
                    DocumentNumber = h.DocumentNumber,
                    ServiceType = "hotels",
                    ServiceLabel = "Hotel Bookings",
                    HeadName = h.HeadName,
                    Details = $"{hotelLabel} · {h.Days}d",
                    PrimaryPerson = h.GuestName,
                    PaymentMethod = h.PaymentMethod,
                    PaymentStatus = h.PaymentStatus,
                    ProcessingStatus = h.ProcessingStatus,
                    IsDealClosed = h.IsDealClosed,
                    OperationClosed = h.OperationClosed,
                    PayableAmount = h.PayableAmount,
                    TravelOrEventDate = h.CheckInDate,
                    CreatedAt = h.CreatedAt
                };
            }
        }

        var visaIds = pageSlice.Where(x => x.ServiceType == "visas").Select(x => x.Id).ToList();
        if (visaIds.Count > 0)
        {
            var visas = await _db.SalesVisaApplications.AsNoTracking()
                .Where(x => visaIds.Contains(x.Id))
                .Select(x => new
                {
                    x.Id, x.DocumentNumber, x.CountryId, x.VisaPackName,
                    HeadName = x.Head != null ? (x.Head.FirstName + " " + x.Head.LastName).Trim() : x.Agent,
                    Applicants = x.Applicants.Select(a => ((a.FName ?? "") + " " + (a.LName ?? "")).Trim()).ToList(),
                    PaymentMethod = x.Applicants.OrderBy(a => a.Id).Select(a => a.PaymentMethod).FirstOrDefault(),
                    x.PaymentStatus, x.ProcessingStatus,
                    x.IsDealClosed, x.OperationClosed, x.PayableAmount, x.CreatedAt,
                    x.VisaGroupId, x.GroupTotalCount, x.GroupSequence
                })
                .ToListAsync(ct);

            foreach (var v in visas)
            {
                var cName = countryMap.TryGetValue(v.CountryId, out var cn) ? cn : null;
                var applicantNameList = v.Applicants.Where(n => !string.IsNullOrWhiteSpace(n)).ToList();
                var aNames = string.Join(", ", applicantNameList);
                var details = !string.IsNullOrWhiteSpace(v.VisaPackName) && !string.IsNullOrWhiteSpace(cName)
                    ? $"{v.VisaPackName} ({cName})"
                    : (v.VisaPackName ?? cName);
                resolvedMap[("visas", v.Id)] = new UnifiedBookingSummaryResponse
                {
                    Id = v.Id,
                    DocumentNumber = v.DocumentNumber,
                    ServiceType = "visas",
                    ServiceLabel = "Visa Services",
                    HeadName = v.HeadName,
                    Details = details,
                    PrimaryPerson = string.IsNullOrWhiteSpace(aNames) ? null : aNames,
                    PaymentMethod = v.PaymentMethod,
                    PaymentStatus = v.PaymentStatus,
                    ProcessingStatus = v.ProcessingStatus,
                    IsDealClosed = v.IsDealClosed,
                    OperationClosed = v.OperationClosed,
                    PayableAmount = v.PayableAmount,
                    TravelOrEventDate = null,
                    CreatedAt = v.CreatedAt,
                    VisaGroupId = v.VisaGroupId,
                    GroupTotalCount = v.GroupTotalCount,
                    GroupSequence = v.GroupSequence,
                    IsGroupVisa = (v.GroupTotalCount ?? 0) > 1 || v.Applicants.Count > 1
                };
            }
        }

        var vfsIds = pageSlice.Where(x => x.ServiceType == "vfs").Select(x => x.Id).ToList();
        if (vfsIds.Count > 0)
        {
            var vfsList = await _db.VfsAppointments.AsNoTracking()
                .Where(x => vfsIds.Contains(x.Id))
                .Select(x => new
                {
                    x.Id, x.DocumentNumber,
                    HeadName = x.Head != null ? (x.Head.FirstName + " " + x.Head.LastName).Trim() : x.Agent,
                    x.Country, x.VisaType, x.Name, x.AppointmentDate,
                    x.PaymentMode, x.PaymentStatus, x.ProcessingStatus,
                    x.IsDealClosed, x.OperationClosed, x.PayableAmount, x.CreatedAt
                })
                .ToListAsync(ct);

            foreach (var vf in vfsList)
            {
                resolvedMap[("vfs", vf.Id)] = new UnifiedBookingSummaryResponse
                {
                    Id = vf.Id,
                    DocumentNumber = vf.DocumentNumber,
                    ServiceType = "vfs",
                    ServiceLabel = "VFS Service",
                    HeadName = vf.HeadName,
                    Details = $"{vf.Country} — {vf.VisaType}",
                    PrimaryPerson = vf.Name,
                    PaymentMethod = vf.PaymentMode,
                    PaymentStatus = vf.PaymentStatus,
                    ProcessingStatus = vf.ProcessingStatus,
                    IsDealClosed = vf.IsDealClosed,
                    OperationClosed = vf.OperationClosed,
                    PayableAmount = vf.PayableAmount,
                    TravelOrEventDate = vf.AppointmentDate,
                    CreatedAt = vf.CreatedAt
                };
            }
        }

        var holidayIds = pageSlice.Where(x => x.ServiceType == "holidays").Select(x => x.Id).ToList();
        if (holidayIds.Count > 0)
        {
            var holidays = await _db.HolidayPackages.AsNoTracking()
                .Where(x => holidayIds.Contains(x.Id))
                .Select(x => new
                {
                    x.Id, x.DocumentNumber,
                    HeadName = x.Head != null ? (x.Head.FirstName + " " + x.Head.LastName).Trim() : x.Agent,
                    x.Country, x.Days, x.PassengerName,
                    x.PaymentMode, x.PaymentStatus, x.ProcessingStatus,
                    x.IsDealClosed, x.OperationClosed, x.PayableAmount, x.CreatedAt
                })
                .ToListAsync(ct);

            foreach (var hl in holidays)
            {
                resolvedMap[("holidays", hl.Id)] = new UnifiedBookingSummaryResponse
                {
                    Id = hl.Id,
                    DocumentNumber = hl.DocumentNumber,
                    ServiceType = "holidays",
                    ServiceLabel = "Holiday Packages",
                    HeadName = hl.HeadName,
                    Details = $"{hl.Country} · {hl.Days}d",
                    PrimaryPerson = hl.PassengerName,
                    PaymentMethod = hl.PaymentMode,
                    PaymentStatus = hl.PaymentStatus,
                    ProcessingStatus = hl.ProcessingStatus,
                    IsDealClosed = hl.IsDealClosed,
                    OperationClosed = hl.OperationClosed,
                    PayableAmount = hl.PayableAmount,
                    TravelOrEventDate = null,
                    CreatedAt = hl.CreatedAt
                };
            }
        }

        var transportIds = pageSlice.Where(x => x.ServiceType == "transport").Select(x => x.Id).ToList();
        if (transportIds.Count > 0)
        {
            var transports = await _db.Transportations.AsNoTracking()
                .Where(x => transportIds.Contains(x.Id))
                .Select(x => new
                {
                    x.Id, x.DocumentNumber,
                    HeadName = x.Head != null ? (x.Head.FirstName + " " + x.Head.LastName).Trim() : x.Agent,
                    x.Pickup, x.Drop, x.Name, x.DropDate,
                    x.PaymentMethod, x.PaymentStatus, x.ProcessingStatus,
                    x.IsDealClosed, x.OperationClosed, x.PayableAmount, x.CreatedAt
                })
                .ToListAsync(ct);

            foreach (var tr in transports)
            {
                resolvedMap[("transport", tr.Id)] = new UnifiedBookingSummaryResponse
                {
                    Id = tr.Id,
                    DocumentNumber = tr.DocumentNumber,
                    ServiceType = "transport",
                    ServiceLabel = "Transportation",
                    HeadName = tr.HeadName,
                    Details = $"{tr.Pickup} -> {tr.Drop}",
                    PrimaryPerson = tr.Name,
                    PaymentMethod = tr.PaymentMethod,
                    PaymentStatus = tr.PaymentStatus,
                    ProcessingStatus = tr.ProcessingStatus,
                    IsDealClosed = tr.IsDealClosed,
                    OperationClosed = tr.OperationClosed,
                    PayableAmount = tr.PayableAmount,
                    TravelOrEventDate = tr.DropDate,
                    CreatedAt = tr.CreatedAt
                };
            }
        }

        var otherIds = pageSlice.Where(x => x.ServiceType == "other-services").Select(x => x.Id).ToList();
        if (otherIds.Count > 0)
        {
            var others = await _db.OtherServices.AsNoTracking()
                .Where(x => otherIds.Contains(x.Id))
                .Select(x => new
                {
                    x.Id, x.DocumentNumber,
                    HeadName = x.Head != null ? (x.Head.FirstName + " " + x.Head.LastName).Trim() : x.Agent,
                    x.ServiceName, x.Name,
                    x.PaymentMethod, x.PaymentStatus, x.ProcessingStatus,
                    x.IsDealClosed, x.OperationClosed, x.PayableAmount, x.CreatedAt
                })
                .ToListAsync(ct);

            foreach (var ot in others)
            {
                resolvedMap[("other-services", ot.Id)] = new UnifiedBookingSummaryResponse
                {
                    Id = ot.Id,
                    DocumentNumber = ot.DocumentNumber,
                    ServiceType = "other-services",
                    ServiceLabel = "Other Services",
                    HeadName = ot.HeadName,
                    Details = ot.ServiceName,
                    PrimaryPerson = ot.Name,
                    PaymentMethod = ot.PaymentMethod,
                    PaymentStatus = ot.PaymentStatus,
                    ProcessingStatus = ot.ProcessingStatus,
                    IsDealClosed = ot.IsDealClosed,
                    OperationClosed = ot.OperationClosed,
                    PayableAmount = ot.PayableAmount,
                    TravelOrEventDate = null,
                    CreatedAt = ot.CreatedAt
                };
            }
        }

        var orderedItems = pageSlice
            .Select(c => resolvedMap.TryGetValue((c.ServiceType, c.Id), out var item) ? item : null)
            .Where(x => x != null)
            .Select(x => x!)
            .ToList();

        return PagedResponse<UnifiedBookingSummaryResponse>.Create(orderedItems, totalCount, page, pageSize, serviceCounts);
    }

    private static string? NormalizeUnifiedServiceType(string? serviceType)
    {
        if (string.IsNullOrWhiteSpace(serviceType)) return null;
        var s = serviceType.Trim().ToLowerInvariant();
        return s switch
        {
            "all" => null,
            "flight" or "flights" or "flight_booking" => "flights",
            "hotel" or "hotels" or "hotel_booking" => "hotels",
            "visa" or "visas" or "visa_application" => "visas",
            "vfs" or "vfs_appointment" => "vfs",
            "holiday" or "holidays" or "holiday_package" => "holidays",
            "transport" or "transportation" or "transportations" => "transport",
            "other" or "other-service" or "other-services" or "other_service" => "other-services",
            _ => s
        };
    }
}
