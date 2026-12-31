using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.EntityFrameworkCore;
using TexasPortal.Application.Common.Interfaces;
using TexasPortal.Application.Persistence;
using TexasPortal.Application.Sales;
using TexasPortal.Application.Sales.Queries;
using TexasPortal.Application.Sales.Services;
using TexasPortal.Contracts.Common;
using TexasPortal.Contracts.Sales.Bookings;
using TexasPortal.Contracts.Sales.Heads;
using TexasPortal.Contracts.Sales.Receipts;
using TexasPortal.Domain.Entities;
using TexasPortal.Infrastructure.Persistence;
using Xunit;

namespace TexasPortal.UnitTests.Sales;

public class DealCloseAutoStatusAndOpsFilterTests
{
    private sealed class FakeAgentsApiClient : IAgentsApiClient
    {
        public List<VisaCountryMasterResponse> Countries { get; set; } = new()
        {
            new VisaCountryMasterResponse(1, "BAHRAIN", "BH", true, 5, HandledByOperations: true),
            new VisaCountryMasterResponse(3, "QATAR", "QA", true, 2, HandledByOperations: false)
        };

        public Task<List<VisaCountryMasterResponse>> GetVisaCountriesAsync(CancellationToken ct = default)
            => Task.FromResult(Countries);

        public Task CreditAgentWalletAsync(long agentId, decimal amount, string description, CancellationToken ct) => Task.CompletedTask;
        public Task DebitAgentWalletAsync(long agentId, decimal amount, string description, CancellationToken ct) => Task.CompletedTask;
        public Task<List<HeadLookupResponse>> GetAgentsAsync(long salesmanId, string? search, int limit, CancellationToken ct) => Task.FromResult(new List<HeadLookupResponse>());
        public Task<HeadLookupResponse?> GetAgentByIdAsync(long agentId, CancellationToken ct) => Task.FromResult<HeadLookupResponse?>(null);
        public Task<List<BankResponse>> GetBanksAsync(CancellationToken ct) => Task.FromResult(new List<BankResponse>());
        public Task<List<SupplierResponse>> GetSuppliersAsync(CancellationToken ct) => Task.FromResult(new List<SupplierResponse>());
        public Task<List<VisaPackageMasterResponse>> GetVisaPackagesAsync(long? countryId = null, CancellationToken ct = default) => Task.FromResult(new List<VisaPackageMasterResponse>());
        public Task<PagedResponse<HeadLedgerEntryResponse>> GetAgentLedgerAsync(long agentId, int page, int pageSize, CancellationToken ct)
            => Task.FromResult(PagedResponse<HeadLedgerEntryResponse>.Create([], 0, page, pageSize));
        public Task CreateGovtSupplierPaymentAsync(long supplierId, decimal amount, string? referenceNumber, string? externalReference, string? serviceType, string? description, long? createdByUserId = null, CancellationToken ct = default) => Task.CompletedTask;
        public Task SyncGovtSupplierPaymentsAsync(string externalReference, string serviceType, long? createdByUserId, List<GovtFeeSyncItem> fees, CancellationToken ct = default) => Task.CompletedTask;
        public Task<(bool HasReturn, decimal? ReturnAmount, bool HasPurchaseReturn, decimal? PurchaseReturnAmount)> CheckSalesReturnAsync(string serviceType, string serviceId, CancellationToken ct = default)
            => Task.FromResult((false, (decimal?)null, false, (decimal?)null));
        public Task<BookingSupplierPaymentSummary?> GetBookingSupplierPaymentsAsync(string serviceType, string externalReference, CancellationToken ct = default)
            => Task.FromResult<BookingSupplierPaymentSummary?>(null);
        public Task<string?> GetBookingApproverAsync(string serviceType, string bookingId, string? docNumber = null, CancellationToken ct = default)
            => Task.FromResult<string?>(null);
    }

    private sealed class FakeAssignmentClient : IOperationalAssignmentClient
    {
        public Task<IReadOnlyDictionary<long, OperationalAssignmentSummary>> GetActiveAssignmentsAsync(
            string entityType, IEnumerable<long> entityIds, CancellationToken ct = default)
            => Task.FromResult<IReadOnlyDictionary<long, OperationalAssignmentSummary>>(new Dictionary<long, OperationalAssignmentSummary>());
    }

    private sealed class FakeReconciliationService : ISupplierCostReconciliationService
    {
        public Task<SupplierCostReconciliationResult> ReconcileVisaFeesAsync(long visaApplicationId, List<ReconciledFeeItem> localFees, CancellationToken ct = default)
            => Task.FromResult(new SupplierCostReconciliationResult("Visa", visaApplicationId.ToString(), 0m, 0m, localFees));
        public Task<SupplierCostReconciliationResult> ReconcileVfsFeesAsync(long vfsAppointmentId, List<ReconciledFeeItem> localFees, CancellationToken ct = default)
            => Task.FromResult(new SupplierCostReconciliationResult("VFS", vfsAppointmentId.ToString(), 0m, 0m, localFees));
        public Task<SupplierCostReconciliationResult> ReconcileHolidayFeesAsync(long holidayPackageId, List<ReconciledFeeItem> localFees, CancellationToken ct = default)
            => Task.FromResult(new SupplierCostReconciliationResult("Holiday", holidayPackageId.ToString(), 0m, 0m, localFees));
    }

    private sealed class SingleDbContextFactory : ISalesPortalDbContextFactory
    {
        private readonly DbContextOptions<SalesPortalDbContext> _options;
        public SingleDbContextFactory(DbContextOptions<SalesPortalDbContext> options) => _options = options;
        public ISalesPortalDbContext CreateDbContext() => new SalesPortalDbContext(_options);
    }

    private static (ISalesPortalDbContext Db, OperationsReadService ReadSvc, FakeAgentsApiClient Agents) CreateHarness()
    {
        var options = new DbContextOptionsBuilder<SalesPortalDbContext>()
            .UseInMemoryDatabase($"DealCloseOpsTests_{Guid.NewGuid()}")
            .ConfigureWarnings(w => w.Ignore(Microsoft.EntityFrameworkCore.Diagnostics.InMemoryEventId.TransactionIgnoredWarning))
            .Options;

        var rawDb = new SalesPortalDbContext(options);
        ISalesPortalDbContext db = rawDb;
        var agents = new FakeAgentsApiClient();
        var readSvc = new OperationsReadService(
            db,
            new SingleDbContextFactory(options),
            agents,
            new FakeAssignmentClient(),
            new FakeReconciliationService());

        return (db, readSvc, agents);
    }

    [Theory]
    [InlineData("Pending", false, "", true, "success", "success")]
    [InlineData("confirmed", false, "", true, "completed", "completed")]
    [InlineData("Under Review", false, "", true, "completed", "completed")]
    [InlineData("Pending", false, "", true, "approved", "approved")]
    [InlineData("Under Review", false, "", true, null, null)]
    [InlineData("rejected", false, "", true, "approved", null)]
    [InlineData("deal_cancelled", false, "", true, "approved", null)]
    [InlineData("deal cancelled", false, "", true, "completed", null)]
    [InlineData("reject pending", false, "", true, "approved", null)]
    [InlineData("completed", false, "", false, null, null)]
    [InlineData("Pending", true, "approved", true, "completed", "approved")]
    public void BookingProcessingStatusPolicy_ResolvesStatusAndPreservesTerminalStates(
        string? currentStatus,
        bool shouldUpdateDirect,
        string directStatus,
        bool targetClosed,
        string? targetProcessingStatus,
        string? expectedResult)
    {
        var result = BookingProcessingStatusPolicy.ResolveUpdatedProcessingStatus(
            currentStatus, shouldUpdateDirect, directStatus, targetClosed, targetProcessingStatus);

        Assert.Equal(expectedResult, result);
    }

    [Theory]
    [InlineData("Deal Cancelled", true)]
    [InlineData("deal_cancelled", true)]
    [InlineData(" deal cancelled ", true)]
    [InlineData("approved", false)]
    [InlineData("completed", false)]
    [InlineData(null, false)]
    public void BookingProcessingStatusPolicy_IdentifiesDealCancelledStatus(string? status, bool expected)
    {
        Assert.Equal(expected, BookingProcessingStatusPolicy.IsDealCancelledStatus(status));
    }

    [Fact]
    public async Task OperationsReadService_HandledByOperationsOnly_FiltersOpsVisasAndCounts_WithoutAffectingUnfilteredAccountsQueries()
    {
        var (db, readSvc, _) = CreateHarness();
        var user = new User { Id = 1, Name = "Salesman", Email = "sales@test.com", Password = "hash", IsActive = true };
        db.Users.Add(user);

        db.SalesVisaApplications.AddRange(
            new SalesVisaApplication { Id = 101, UserId = 1, User = user, CountryId = 1, ClientType = "customer", VisaPackName = "Bahrain 14D", DocumentNumber = "TXSVISA-BH", ProcessingStatus = "Pending", PaymentStatus = "success", CreatedAt = DateTime.UtcNow },
            new SalesVisaApplication { Id = 102, UserId = 1, User = user, CountryId = 3, ClientType = "customer", VisaPackName = "Qatar 30D", DocumentNumber = "TXSVISA-QA-1", ProcessingStatus = "Pending", PaymentStatus = "success", CreatedAt = DateTime.UtcNow },
            new SalesVisaApplication { Id = 103, UserId = 1, User = user, CountryId = 3, ClientType = "customer", VisaPackName = "Qatar 90D", DocumentNumber = "TXSVISA-QA-2", ProcessingStatus = "Under Review", PaymentStatus = "success", CreatedAt = DateTime.UtcNow }
        );
        await db.SaveChangesAsync(CancellationToken.None);

        // Unfiltered (Accounts Portal) sees all 3 visas
        var allVisas = await readSvc.GetVisaApplicationsAsync(1, 20, status: null, search: null, ct: CancellationToken.None);
        Assert.Equal(3, allVisas.TotalCount);

        var allCounts = await readSvc.GetOperationalStatusCountsAsync(handledByOperationsOnly: null, CancellationToken.None);
        Assert.Equal(2, allCounts.PendingVisasCount);
        Assert.Equal(1, allCounts.UnderReviewVisasCount);

        // Filtered (Operations Portal) sees ONLY Bahrain (#1, HandledByOperations = true)
        var opsVisas = await readSvc.GetVisaApplicationsAsync(1, 20, status: null, search: null, handledByOperationsOnly: true, ct: CancellationToken.None);
        var onlyVisa = Assert.Single(opsVisas.Items);
        Assert.Equal(101, onlyVisa.Id);

        var opsCounts = await readSvc.GetOperationalStatusCountsAsync(handledByOperationsOnly: true, CancellationToken.None);
        Assert.Equal(1, opsCounts.PendingVisasCount);
        Assert.Equal(0, opsCounts.UnderReviewVisasCount);
    }
}
