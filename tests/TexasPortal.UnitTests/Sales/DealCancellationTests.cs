using Microsoft.EntityFrameworkCore;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using TexasPortal.Application.Common.Interfaces;
using TexasPortal.Application.Persistence;
using TexasPortal.Application.Sales;
using TexasPortal.Application.Sales.Accounts;
using TexasPortal.Application.Sales.Profit;
using TexasPortal.Application.Sales.Queries;
using TexasPortal.Application.Sales.Receivables;
using TexasPortal.Application.Sales.Services;
using TexasPortal.Contracts.Common;
using TexasPortal.Contracts.Sales.Bookings;
using TexasPortal.Contracts.Sales.Dashboard;
using TexasPortal.Contracts.Sales.Heads;
using TexasPortal.Contracts.Sales.Receipts;
using TexasPortal.Domain.Entities;
using TexasPortal.Domain.Enums;
using TexasPortal.Domain.Services;
using TexasPortal.Infrastructure.Persistence;
using Xunit;

namespace TexasPortal.UnitTests.Sales;

public class DealCancellationTests
{
    private static SalesPortalDbContext CreateInMemoryDb()
    {
        var options = new DbContextOptionsBuilder<SalesPortalDbContext>()
            .UseInMemoryDatabase($"DealCancelTests_{Guid.NewGuid():N}")
            .ConfigureWarnings(w => w.Ignore(Microsoft.EntityFrameworkCore.Diagnostics.InMemoryEventId.TransactionIgnoredWarning))
            .Options;
        return new SalesPortalDbContext(options);
    }

    private sealed class FakeQueueNotification : IOperationalQueueNotificationService
    {
        public Task PublishOperationalQueueChangedAsync(string referenceType, string referenceId, string queueType, long? assignedUserId = null, bool includeOperationsRole = true, CancellationToken cancellationToken = default)
            => Task.CompletedTask;
    }

    private sealed class FakeLedgerNotification : ILedgerNotificationService
    {
        public Task PublishLedgerChangedAsync(string referenceType, string referenceId, long? headId = null, long? agentId = null, CancellationToken cancellationToken = default)
            => Task.CompletedTask;

        public Task PublishLedgerChangedTargetsAsync(string referenceType, string referenceId, IEnumerable<LedgerTarget> targets, CancellationToken cancellationToken = default)
            => Task.CompletedTask;
    }

    private sealed class FakeWalletNotification : IWalletNotificationService
    {
        public Task PublishWalletChangedAsync(string referenceType, string referenceId, long ownerId, string ownerType, CancellationToken cancellationToken = default)
            => Task.CompletedTask;

        public Task PublishWalletChangedTargetsAsync(string referenceType, string referenceId, IEnumerable<WalletOwnerTarget> targets, CancellationToken cancellationToken = default)
            => Task.CompletedTask;
    }

    private sealed class FakeOutstandingNotification : IOutstandingNotificationService
    {
        public Task PublishOutstandingChangedAsync(string referenceType, string referenceId, long ownerId, string ownerType, CancellationToken cancellationToken = default)
            => Task.CompletedTask;

        public Task PublishOutstandingChangedTargetsAsync(string referenceType, string referenceId, IEnumerable<OutstandingOwnerTarget> targets, CancellationToken cancellationToken = default)
            => Task.CompletedTask;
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

    private sealed class FakeAgentsClient : IAgentsApiClient
    {
        public List<(long AgentId, decimal Amount, string Description)> Credits { get; } = new();

        public Task CreditAgentWalletAsync(long agentId, decimal amount, string description, CancellationToken ct)
        {
            Credits.Add((agentId, amount, description));
            return Task.CompletedTask;
        }

        public Task DebitAgentWalletAsync(long agentId, decimal amount, string description, CancellationToken ct) => Task.CompletedTask;
        public Task<List<HeadLookupResponse>> GetAgentsAsync(long salesmanId, string? search, int limit, CancellationToken ct) => Task.FromResult(new List<HeadLookupResponse>());
        public Task<HeadLookupResponse?> GetAgentByIdAsync(long agentId, CancellationToken ct) => Task.FromResult<HeadLookupResponse?>(null);
        public Task<List<BankResponse>> GetBanksAsync(CancellationToken ct) => Task.FromResult(new List<BankResponse>());
        public Task<List<SupplierResponse>> GetSuppliersAsync(CancellationToken ct) => Task.FromResult(new List<SupplierResponse>());
        public Task<List<VisaCountryMasterResponse>> GetVisaCountriesAsync(CancellationToken ct = default) => Task.FromResult(new List<VisaCountryMasterResponse>());
        public Task<List<VisaPackageMasterResponse>> GetVisaPackagesAsync(long? countryId = null, CancellationToken ct = default) => Task.FromResult(new List<VisaPackageMasterResponse>());
        public Task<PagedResponse<HeadLedgerEntryResponse>> GetAgentLedgerAsync(long agentId, int page, int pageSize, CancellationToken ct) => Task.FromResult(PagedResponse<HeadLedgerEntryResponse>.Create([], 0, page, pageSize));
        public Task CreateGovtSupplierPaymentAsync(long supplierId, decimal amount, string? referenceNumber, string? externalReference, string? serviceType, string? description, long? createdByUserId = null, CancellationToken ct = default) => Task.CompletedTask;
        public Task SyncGovtSupplierPaymentsAsync(string externalReference, string serviceType, long? createdByUserId, List<GovtFeeSyncItem> fees, CancellationToken ct = default) => Task.CompletedTask;
        public Task<(bool HasReturn, decimal? ReturnAmount, bool HasPurchaseReturn, decimal? PurchaseReturnAmount)> CheckSalesReturnAsync(string serviceType, string serviceId, CancellationToken ct = default) => Task.FromResult((false, (decimal?)null, false, (decimal?)null));
        public Task<BookingSupplierPaymentSummary?> GetBookingSupplierPaymentsAsync(string serviceType, string externalReference, CancellationToken ct = default) => Task.FromResult<BookingSupplierPaymentSummary?>(null);
        public Task<string?> GetBookingApproverAsync(string serviceType, string bookingId, string? docNumber = null, CancellationToken ct = default) => Task.FromResult<string?>(null);
    }

    private sealed class NoopProfitService : ISalesmanProfitService
    {
        public Task<SalesmanProfitRecord> CreateEstimatedProfitRecordAsync(long salesmanId, string bookingType, long bookingId, string? documentNumber, decimal payableAmount, decimal estimatedSupplierCost, bool isInhouse, DateTime bookingCreatedAt, CancellationToken ct = default) => throw new NotImplementedException();
        public Task<SalesmanProfitRecord?> FinalizeOrUpdateProfitAsync(string bookingType, long bookingId, CancellationToken ct = default) => Task.FromResult<SalesmanProfitRecord?>(null);
        public Task<SalesmanProfitRecord?> FinalizeOrUpdateProfitAsync(string bookingType, string bookingIdOrRef, CancellationToken ct = default) => Task.FromResult<SalesmanProfitRecord?>(null);
        public Task<SalesmanProfitRecord?> UnfinalizeProfitAsync(string bookingType, long bookingId, CancellationToken ct = default) => Task.FromResult<SalesmanProfitRecord?>(null);
        public Task<SalesmanProfitRecord?> UnfinalizeProfitAsync(string bookingType, string bookingIdOrRef, CancellationToken ct = default) => Task.FromResult<SalesmanProfitRecord?>(null);
        public Task<SalesmanProfitRecord?> RecordRejectionProfitAsync(long bookingId, decimal rejectionFee, CancellationToken ct = default) => Task.FromResult<SalesmanProfitRecord?>(null);
        public Task<SalesmanProfitRecord?> FinalizeRejectionProfitAsync(string bookingType, long bookingId, decimal rejectionFee, CancellationToken ct = default) => Task.FromResult<SalesmanProfitRecord?>(null);
        public Task<SalesmanProfitAdjustment> AddAdjustmentAsync(SalesmanProfitAdjustmentRequest request, CancellationToken ct = default) => throw new NotImplementedException();
        public Task<SalesmanProfitRecord?> ReconcileProfitAsync(string bookingType, long bookingId, CancellationToken ct = default) => Task.FromResult<SalesmanProfitRecord?>(null);
        public Task<SalesmanProfitRecord?> ReconcileProfitAsync(string bookingType, string bookingIdOrRef, CancellationToken ct = default) => Task.FromResult<SalesmanProfitRecord?>(null);
        public Task<ProfitReconciliationResult> ReconcileProfitDetailsAsync(string bookingType, string bookingIdOrRef, CancellationToken ct = default) => throw new NotImplementedException();
        public Task<ProfitDetailResponse?> GetProfitDetailAsync(string bookingType, string bookingIdOrRef, CancellationToken ct = default) => Task.FromResult<ProfitDetailResponse?>(null);
        public Task<decimal> GetTotalProfitAsync(long salesmanId, CancellationToken ct = default) => Task.FromResult(0m);
        public Task<decimal> GetMonthlyProfitAsync(long salesmanId, int year, int month, CancellationToken ct = default) => Task.FromResult(0m);
        public Task<SalesmanProfitSummary> GetProfitSummaryAsync(long salesmanId, CancellationToken ct = default) => throw new NotImplementedException();
        public Task<SalesmanServiceProfitSummary> GetProfitSummaryByServiceAsync(long salesmanId, CancellationToken ct = default) => throw new NotImplementedException();
        public Task<SalesmanProfitRecord?> GetBookingProfitAsync(string bookingType, long bookingId, CancellationToken ct = default) => Task.FromResult<SalesmanProfitRecord?>(null);
        public Task<SalesmanProfitRecord?> GetBookingProfitAsync(string bookingType, string bookingIdOrRef, CancellationToken ct = default) => Task.FromResult<SalesmanProfitRecord?>(null);
        public Task<IEnumerable<SalesmanProfitItemDto>> GetSalesmanProfitItemDtosAsync(long salesmanId, DateTime? startDate = null, DateTime? endDate = null, CancellationToken ct = default) => Task.FromResult<IEnumerable<SalesmanProfitItemDto>>([]);
        public Task<IEnumerable<SalesmanProfitRecord>> GetSalesmanProfitRecordsAsync(long salesmanId, DateTime? startDate = null, DateTime? endDate = null, CancellationToken ct = default) => Task.FromResult<IEnumerable<SalesmanProfitRecord>>([]);
        public Task EnsureSalesmanProfitRecordsAsync(long salesmanId, CancellationToken ct = default) => Task.CompletedTask;
        public Task<BackfillReport> BackfillAllProfitRecordsAsync(CancellationToken ct = default) => throw new NotImplementedException();
    }

    private sealed class FakeAssignmentClient : IOperationalAssignmentClient
    {
        public Task<IReadOnlyDictionary<long, OperationalAssignmentSummary>> GetActiveAssignmentsAsync(
            string entityType, IEnumerable<long> entityIds, CancellationToken ct = default)
            => Task.FromResult<IReadOnlyDictionary<long, OperationalAssignmentSummary>>(
                new Dictionary<long, OperationalAssignmentSummary>());
    }

    private sealed class SingleDbContextFactory : ISalesPortalDbContextFactory
    {
        private readonly ISalesPortalDbContext _db;
        public SingleDbContextFactory(ISalesPortalDbContext db) => _db = db;
        public ISalesPortalDbContext CreateDbContext() => _db;
    }

    private static OperationsWriteService CreateWriteService(SalesPortalDbContext db, FakeAgentsClient agentsClient)
    {
        var querySvc = new CustomerAccountQueryService(db, agentsClient);
        var recSvc = new ReceivableService(db, null!);
        var cmdSvc = new CustomerAccountCommandService(db, new PaymentAllocationEngine(), querySvc, recSvc, agentsClient);

        return new OperationsWriteService(
            db,
            new FakeQueueNotification(),
            new FakeReconciliationService(),
            new FakeLedgerNotification(),
            new FakeWalletNotification(),
            new NoopProfitService(),
            agentsClient,
            cmdSvc,
            new FakeOutstandingNotification());
    }

    [Fact]
    public async Task DealCancelBookingAsync_CustomerPendingVisa_RecreditsHeadAndReceivables_AndClosesDeal()
    {
        await using var db = CreateInMemoryDb();
        var agentsClient = new FakeAgentsClient();

        db.HeadsDbSet.Add(new Head { Id = 10, FirstName = "Ali", LastName = "Test", Email = "a@ex.com", MobileNo = "123", Address = "Manama", Balance = 50m, Type = "customer" });
        db.SalesVisaApplicationsDbSet.Add(new SalesVisaApplication
        {
            Id = 21,
            DocumentNumber = "TXSVISA-0021",
            UserId = 1,
            ClientType = "customer",
            HeadId = 10,
            ProcessingStatus = "pending",
            PaymentStatus = "success",
            PayableAmount = 120m,
            Profit = 30m,
            IsDealClosed = false,
            OperationClosed = false
        });
        db.CreditReceivablesDbSet.Add(new CreditReceivable
        {
            Id = 1,
            BookingId = "21",
            BookingNumber = "TXSVISA-0021",
            BookingModule = BookingModule.Visa,
            HeadId = 10,
            HeadType = HeadType.Customer,
            SalesmanId = 1,
            TotalAmount = 120m,
            CachedOutstandingAmount = 120m,
            Status = ReceivableStatus.Open
        });
        await db.SaveChangesAsync();

        var svc = CreateWriteService(db, agentsClient);
        var res = await svc.DealCancelBookingAsync("visa", 21, 99, "Customer cancelled deal", CancellationToken.None);

        Assert.True(res.Success);
        Assert.Equal("Deal Cancelled", res.ProcessingStatus);
        Assert.True(res.OperationClosed);
        Assert.True(res.IsDealClosed);
        Assert.Equal(120m, res.RecreditedAmount);

        var visa = await db.SalesVisaApplicationsDbSet.FindAsync(21L);
        Assert.Equal("Deal Cancelled", visa!.ProcessingStatus);
        Assert.True(visa.OperationClosed);
        Assert.True(visa.IsDealClosed);
        Assert.Equal(0m, visa.Profit);

        var head = await db.HeadsDbSet.FindAsync(10L);
        Assert.Equal(170m, head!.Balance);

        var rec = await db.CreditReceivablesDbSet.FindAsync(1L);
        Assert.Equal(0m, rec!.CachedOutstandingAmount);
        Assert.Equal(ReceivableStatus.Closed, rec.Status);

        var ledger = await db.HeadLedgersDbSet.FirstOrDefaultAsync(l => l.HeadId == 10 && l.ServiceType == "visa_application_deal_cancellation");
        Assert.NotNull(ledger);
        Assert.Equal(120m, ledger!.Credit);

        // Repeat call blocked
        var dup = await svc.DealCancelBookingAsync("visa", 21, 99, "Duplicate", CancellationToken.None);
        Assert.False(dup.Success);
        Assert.Equal(409, dup.StatusCode);
    }

    [Fact]
    public async Task DealCancelBookingAsync_AgentPendingHolidayAndVfs_RecreditsAgentWallet()
    {
        await using var db = CreateInMemoryDb();
        var agentsClient = new FakeAgentsClient();

        db.HolidayPackagesDbSet.Add(new HolidayPackage
        {
            Id = 1,
            DocumentNumber = "TXSHOL-0001",
            CreatedBy = 1,
            ClientType = "agent",
            Agent = "Agency Alpha",
            AgentId = 77,
            Prefix = "Mr",
            PassengerName = "John Doe",
            Supplier = "Direct",
            Country = "Turkey",
            Days = 5,
            PaymentMode = "wallet",
            PaymentStatus = "success",
            ProcessingStatus = "pending",
            PayableAmount = 450m,
            Profit = 80m
        });
        db.VfsAppointmentsDbSet.Add(new VfsAppointment
        {
            Id = 8,
            DocumentNumber = "TXSVFS-0008",
            CreatedBy = 1,
            ClientType = "walkin",
            HeadId = null,
            AgentId = null,
            Prefix = "Ms",
            Name = "Walkin User",
            Supplier = "Direct",
            Country = "UK",
            VisaType = "Tourist",
            PaymentMode = "cash",
            PaymentStatus = "success",
            ProcessingStatus = "pending",
            PayableAmount = 60m
        });
        await db.SaveChangesAsync();

        var svc = CreateWriteService(db, agentsClient);

        var holRes = await svc.DealCancelBookingAsync("holiday", 1, 99, "Agent requested cancel", CancellationToken.None);
        Assert.True(holRes.Success);
        Assert.Single(agentsClient.Credits);
        Assert.Equal((77L, 450m), (agentsClient.Credits[0].AgentId, agentsClient.Credits[0].Amount));

        var walkinRes = await svc.DealCancelBookingAsync("vfs", 8, 99, "Walkin", CancellationToken.None);
        Assert.False(walkinRes.Success);
        Assert.Equal(400, walkinRes.StatusCode);
    }

    [Fact]
    public async Task DealCancelBookingAsync_UnderReviewVisa_DeductsApprovedFees_AndIgnoresRecordedFees()
    {
        await using var db = CreateInMemoryDb();
        var agentsClient = new FakeAgentsClient();

        db.HeadsDbSet.Add(new Head { Id = 20, FirstName = "Sara", LastName = "Head", Email = "s@ex.com", MobileNo = "123", Address = "Manama", Balance = 10m, Type = "customer" });
        db.SalesVisaApplicationsDbSet.Add(new SalesVisaApplication
        {
            Id = 22,
            DocumentNumber = "TXSVISA-0022",
            UserId = 1,
            ClientType = "customer",
            HeadId = 20,
            ProcessingStatus = "under review",
            PaymentStatus = "success",
            PayableAmount = 120m,
            ExpectedSupplierCost = 55m,
            Profit = 65m,
            Applicants = new List<SalesVisaApplicant>
            {
                new SalesVisaApplicant { Id = 2201, FName = "Sara", LName = "App" }
            }
        });
        db.SalesVisaGovtFeesDbSet.AddRange(
            new SalesVisaGovtFee
            {
                Id = 1,
                SalesVisaApplicantId = 2201,
                Amount = 35m,
                Description = "Approved Embassy Fee",
                Status = "verified",
                AccountsPaymentId = 5001
            },
            new SalesVisaGovtFee
            {
                Id = 2,
                SalesVisaApplicantId = 2201,
                Amount = 20m,
                Description = "Unapproved Draft Fee",
                Status = "recorded",
                AccountsPaymentId = null
            }
        );
        db.CreditReceivablesDbSet.Add(new CreditReceivable
        {
            Id = 2,
            BookingId = "22",
            BookingNumber = "TXSVISA-0022",
            BookingModule = BookingModule.Visa,
            HeadId = 20,
            HeadType = HeadType.Customer,
            SalesmanId = 1,
            TotalAmount = 120m,
            CachedOutstandingAmount = 120m,
            Status = ReceivableStatus.Open
        });
        await db.SaveChangesAsync();

        var svc = CreateWriteService(db, agentsClient);
        var res = await svc.DealCancelBookingAsync("visa", 22, 99, "Cancelled under review", CancellationToken.None);

        Assert.True(res.Success);
        Assert.Equal("Deal Cancelled", res.ProcessingStatus);
        Assert.True(res.OperationClosed);
        Assert.Equal(35m, res.ApprovedSupplierCost);
        Assert.Equal(85m, res.RecreditedAmount);

        var visa = await db.SalesVisaApplicationsDbSet.FindAsync(22L);
        Assert.Equal(35m, visa!.ExpectedSupplierCost);
        Assert.Equal(0m, visa.Profit);

        var head = await db.HeadsDbSet.FindAsync(20L);
        Assert.Equal(95m, head!.Balance);

        var rec = await db.CreditReceivablesDbSet.FindAsync(2L);
        Assert.Equal(35m, rec!.CachedOutstandingAmount);
        Assert.Equal(ReceivableStatus.PartiallyPaid, rec.Status);

        var ledger = await db.HeadLedgersDbSet.FirstOrDefaultAsync(l => l.HeadId == 20 && l.ServiceType == "visa_application_deal_cancellation");
        Assert.NotNull(ledger);
        Assert.Equal(85m, ledger!.Credit);
    }

    [Fact]
    public async Task DealCancelBookingAsync_UnderReviewVfsAndHoliday_DeductsApprovedFees_AndClampsZero()
    {
        await using var db = CreateInMemoryDb();
        var agentsClient = new FakeAgentsClient();

        db.HeadsDbSet.Add(new Head { Id = 30, FirstName = "Noor", LastName = "Cust", Email = "n@ex.com", MobileNo = "123", Address = "Manama", Balance = 0m, Type = "customer" });
        db.VfsAppointmentsDbSet.Add(new VfsAppointment
        {
            Id = 9,
            DocumentNumber = "TXSVFS-0009",
            CreatedBy = 1,
            ClientType = "customer",
            HeadId = 30,
            Prefix = "Ms",
            Name = "Noor",
            Supplier = "VFS",
            Country = "Spain",
            VisaType = "Tourist",
            PaymentMode = "wallet",
            PaymentStatus = "success",
            ProcessingStatus = "under review",
            PayableAmount = 80m,
            ExpectedSupplierCost = 25m,
            Profit = 55m
        });
        db.VfsAppointmentGovtFeesDbSet.AddRange(
            new VfsAppointmentGovtFee { Id = 11, VfsAppointmentId = 9, Amount = 25m, Status = "paid", AccountsPaymentId = 6001 },
            new VfsAppointmentGovtFee { Id = 12, VfsAppointmentId = 9, Amount = 10m, Status = "recorded", AccountsPaymentId = null }
        );

        db.HolidayPackagesDbSet.Add(new HolidayPackage
        {
            Id = 2,
            DocumentNumber = "TXSHOL-0002",
            CreatedBy = 1,
            ClientType = "agent",
            Agent = "Agency Beta",
            AgentId = 88,
            Prefix = "Mr",
            PassengerName = "Omar",
            Supplier = "Supplier X",
            Country = "Georgia",
            Days = 4,
            PaymentMode = "wallet",
            PaymentStatus = "success",
            ProcessingStatus = "under_review",
            PayableAmount = 100m,
            ExpectedSupplierCost = 120m,
            Profit = -20m
        });
        db.HolidayPackageGovtFeesDbSet.Add(
            new HolidayPackageGovtFee { Id = 21, HolidayPackageId = 2, Amount = 120m, Description = "Non-refundable Hotel", Status = "verified", AccountsPaymentId = 7001 }
        );
        await db.SaveChangesAsync();

        var svc = CreateWriteService(db, agentsClient);

        var vfsRes = await svc.DealCancelBookingAsync("vfs", 9, 99, "VFS under review cancel", CancellationToken.None);
        Assert.True(vfsRes.Success);
        Assert.True(vfsRes.IsDealClosed);
        Assert.Equal(25m, vfsRes.ApprovedSupplierCost);
        Assert.Equal(55m, vfsRes.RecreditedAmount);
        var vfsEntity = await db.VfsAppointmentsDbSet.FindAsync(9L);
        Assert.True(vfsEntity!.IsDealClosed);
        var head = await db.HeadsDbSet.FindAsync(30L);
        Assert.Equal(55m, head!.Balance);

        var holRes = await svc.DealCancelBookingAsync("holiday", 2, 99, "Approved fee exceeds payable", CancellationToken.None);
        Assert.True(holRes.Success);
        Assert.True(holRes.IsDealClosed);
        Assert.Equal(120m, holRes.ApprovedSupplierCost);
        Assert.Equal(0m, holRes.RecreditedAmount);
        Assert.Empty(agentsClient.Credits);

        var holiday = await db.HolidayPackagesDbSet.FindAsync(2L);
        Assert.Equal("Deal Cancelled", holiday!.ProcessingStatus);
        Assert.True(holiday.OperationClosed);
        Assert.True(holiday.IsDealClosed);
        Assert.Equal(120m, holiday.ExpectedSupplierCost);
        Assert.Equal(0m, holiday.Profit);
    }

    [Fact]
    public async Task CompleteOperatorVisaWorkAsync_RequiresAccountsApprovedFee_AndAllowsDealCancelAfterward()
    {
        await using var db = CreateInMemoryDb();
        var agentsClient = new FakeAgentsClient();

        db.HeadsDbSet.Add(new Head { Id = 40, FirstName = "Zainab", LastName = "Cust", Email = "z@ex.com", MobileNo = "123", Address = "Manama", Balance = 0m, Type = "customer" });
        db.SalesVisaApplicationsDbSet.Add(new SalesVisaApplication
        {
            Id = 31,
            DocumentNumber = "TXSVISA-0031",
            UserId = 1,
            ClientType = "customer",
            HeadId = 40,
            ProcessingStatus = "under review",
            PaymentStatus = "success",
            PayableAmount = 100m,
            Applicants = new List<SalesVisaApplicant>
            {
                new SalesVisaApplicant { Id = 3101, FName = "Zainab", LName = "App" }
            }
        });
        var fee = new SalesVisaGovtFee
        {
            Id = 310,
            SalesVisaApplicantId = 3101,
            Amount = 25m,
            Description = "INITIAL PAYMENT",
            Status = "recorded",
            AccountsPaymentId = 9001
        };
        db.SalesVisaGovtFeesDbSet.Add(fee);
        await db.SaveChangesAsync();

        var svc = CreateWriteService(db, agentsClient);

        // Unapproved (recorded) initial fee cannot complete operator work even with AccountsPaymentId set
        var blocked = await svc.CompleteOperatorVisaWorkAsync(31, 99, CancellationToken.None);
        Assert.False(blocked.Success);
        Assert.Equal(400, blocked.StatusCode);

        // Once Accounts Portal approves (status = verified), Operator Work Complete succeeds
        fee.Status = "verified";
        await db.SaveChangesAsync();

        var completed = await svc.CompleteOperatorVisaWorkAsync(31, 99, CancellationToken.None);
        Assert.True(completed.Success);
        Assert.Equal("Operator Work Complete", completed.ProcessingStatus);
        Assert.Equal(25m, completed.ApprovedInitialFee);

        // Deal Cancel remains allowed while in Operator Work Complete and deducts the 25m approved fee
        var cancelRes = await svc.DealCancelBookingAsync("visa", 31, 99, "Cancelled before receptionist decision", 0m, CancellationToken.None);
        Assert.True(cancelRes.Success);
        Assert.Equal(25m, cancelRes.ApprovedSupplierCost);
        Assert.Equal(75m, cancelRes.RecreditedAmount);
    }

    private sealed class CapturingProfitService : ISalesmanProfitService
    {
        public List<(string BookingType, long BookingId, decimal RejectionFee)> FinalizedRejections { get; } = new();
        public Task<SalesmanProfitRecord> CreateEstimatedProfitRecordAsync(long salesmanId, string bookingType, long bookingId, string? documentNumber, decimal payableAmount, decimal estimatedSupplierCost, bool isInhouse, DateTime bookingCreatedAt, CancellationToken ct = default) => throw new NotImplementedException();
        public Task<SalesmanProfitRecord?> FinalizeOrUpdateProfitAsync(string bookingType, long bookingId, CancellationToken ct = default) => Task.FromResult<SalesmanProfitRecord?>(null);
        public Task<SalesmanProfitRecord?> FinalizeOrUpdateProfitAsync(string bookingType, string bookingIdOrRef, CancellationToken ct = default) => Task.FromResult<SalesmanProfitRecord?>(null);
        public Task<SalesmanProfitRecord?> UnfinalizeProfitAsync(string bookingType, long bookingId, CancellationToken ct = default) => Task.FromResult<SalesmanProfitRecord?>(null);
        public Task<SalesmanProfitRecord?> UnfinalizeProfitAsync(string bookingType, string bookingIdOrRef, CancellationToken ct = default) => Task.FromResult<SalesmanProfitRecord?>(null);
        public Task<SalesmanProfitRecord?> RecordRejectionProfitAsync(long bookingId, decimal rejectionFee, CancellationToken ct = default) => Task.FromResult<SalesmanProfitRecord?>(null);
        public Task<SalesmanProfitRecord?> FinalizeRejectionProfitAsync(string bookingType, long bookingId, decimal rejectionFee, CancellationToken ct = default)
        {
            FinalizedRejections.Add((bookingType, bookingId, rejectionFee));
            return Task.FromResult<SalesmanProfitRecord?>(null);
        }
        public Task<SalesmanProfitAdjustment> AddAdjustmentAsync(SalesmanProfitAdjustmentRequest request, CancellationToken ct = default) => throw new NotImplementedException();
        public Task<SalesmanProfitRecord?> ReconcileProfitAsync(string bookingType, long bookingId, CancellationToken ct = default) => Task.FromResult<SalesmanProfitRecord?>(null);
        public Task<SalesmanProfitRecord?> ReconcileProfitAsync(string bookingType, string bookingIdOrRef, CancellationToken ct = default) => Task.FromResult<SalesmanProfitRecord?>(null);
        public Task<ProfitReconciliationResult> ReconcileProfitDetailsAsync(string bookingType, string bookingIdOrRef, CancellationToken ct = default) => throw new NotImplementedException();
        public Task<ProfitDetailResponse?> GetProfitDetailAsync(string bookingType, string bookingIdOrRef, CancellationToken ct = default) => Task.FromResult<ProfitDetailResponse?>(null);
        public Task<decimal> GetTotalProfitAsync(long salesmanId, CancellationToken ct = default) => Task.FromResult(0m);
        public Task<decimal> GetMonthlyProfitAsync(long salesmanId, int year, int month, CancellationToken ct = default) => Task.FromResult(0m);
        public Task<SalesmanProfitSummary> GetProfitSummaryAsync(long salesmanId, CancellationToken ct = default) => throw new NotImplementedException();
        public Task<SalesmanServiceProfitSummary> GetProfitSummaryByServiceAsync(long salesmanId, CancellationToken ct = default) => throw new NotImplementedException();
        public Task<SalesmanProfitRecord?> GetBookingProfitAsync(string bookingType, long bookingId, CancellationToken ct = default) => Task.FromResult<SalesmanProfitRecord?>(null);
        public Task<SalesmanProfitRecord?> GetBookingProfitAsync(string bookingType, string bookingIdOrRef, CancellationToken ct = default) => Task.FromResult<SalesmanProfitRecord?>(null);
        public Task<IEnumerable<SalesmanProfitItemDto>> GetSalesmanProfitItemDtosAsync(long salesmanId, DateTime? startDate = null, DateTime? endDate = null, CancellationToken ct = default) => Task.FromResult<IEnumerable<SalesmanProfitItemDto>>([]);
        public Task<IEnumerable<SalesmanProfitRecord>> GetSalesmanProfitRecordsAsync(long salesmanId, DateTime? startDate = null, DateTime? endDate = null, CancellationToken ct = default) => Task.FromResult<IEnumerable<SalesmanProfitRecord>>([]);
        public Task EnsureSalesmanProfitRecordsAsync(long salesmanId, CancellationToken ct = default) => Task.CompletedTask;
        public Task<BackfillReport> BackfillAllProfitRecordsAsync(CancellationToken ct = default) => throw new NotImplementedException();
    }

    [Fact]
    public async Task DealCancelBookingAsync_VisaAdditionalDeduction_ReducesRecredit_AndRetainsSalesmanProfit()
    {
        await using var db = CreateInMemoryDb();
        var agentsClient = new FakeAgentsClient();
        var profitSpy = new CapturingProfitService();
        var querySvc = new CustomerAccountQueryService(db, agentsClient);
        var recSvc = new ReceivableService(db, null!);
        var cmdSvc = new CustomerAccountCommandService(db, new PaymentAllocationEngine(), querySvc, recSvc, agentsClient);

        var svc = new OperationsWriteService(
            db,
            new FakeQueueNotification(),
            new FakeReconciliationService(),
            new FakeLedgerNotification(),
            new FakeWalletNotification(),
            profitSpy,
            agentsClient,
            cmdSvc,
            new FakeOutstandingNotification());

        db.HeadsDbSet.Add(new Head { Id = 50, FirstName = "Mahes", LastName = "Kt", Email = "m@ex.com", MobileNo = "123", Address = "Manama", Balance = 10m, Type = "customer" });
        db.SalesVisaApplicationsDbSet.Add(new SalesVisaApplication
        {
            Id = 41,
            DocumentNumber = "TXSVISA-0041",
            UserId = 7,
            ClientType = "customer",
            HeadId = 50,
            ProcessingStatus = "under review",
            PaymentStatus = "success",
            PayableAmount = 50m,
            Profit = 20m,
            Applicants = new List<SalesVisaApplicant>
            {
                new SalesVisaApplicant { Id = 4101, FName = "App", LName = "One" },
                new SalesVisaApplicant { Id = 4102, FName = "App", LName = "Two" }
            }
        });
        db.SalesVisaGovtFeesDbSet.Add(new SalesVisaGovtFee
        {
            Id = 410,
            SalesVisaApplicantId = 4101,
            Amount = 5m,
            Description = "INITIAL PAYMENT",
            Status = "verified",
            AccountsPaymentId = 9100
        });
        db.VfsAppointmentsDbSet.Add(new VfsAppointment
        {
            Id = 19,
            DocumentNumber = "TXSVFS-0019",
            CreatedBy = 7,
            ClientType = "customer",
            HeadId = 50,
            Prefix = "Mr",
            Name = "Vfs Cust",
            Supplier = "VFS",
            Country = "UK",
            VisaType = "Tourist",
            PaymentMode = "wallet",
            PaymentStatus = "success",
            ProcessingStatus = "pending",
            PayableAmount = 50m
        });
        await db.SaveChangesAsync();

        // Deduction exceeding remaining refundable amount (50 - 5 = 45) is rejected
        var tooHigh = await svc.DealCancelBookingAsync("visa", 41, 99, "Excessive fee", 46m, CancellationToken.None);
        Assert.False(tooHigh.Success);
        Assert.Equal(400, tooHigh.StatusCode);

        // Additional deduction is now supported across non-Visa services as well (VFS #19 Payable = 50, Cost = 0, Deduction = 2 => Recredit = 48)
        var vfsWithDeduction = await svc.DealCancelBookingAsync("vfs", 19, 99, "Retain VFS admin fee", 2m, CancellationToken.None);
        Assert.True(vfsWithDeduction.Success);
        Assert.Equal(2m, vfsWithDeduction.AdditionalDeduction);
        Assert.Equal(48m, vfsWithDeduction.RecreditedAmount);

        // Valid 3.000 BHD deduction on Visa keeps 3.000 BHD profit and recredits 42.000 BHD
        var ok = await svc.DealCancelBookingAsync("visa", 41, 99, "Retain admin/sales margin", 3m, CancellationToken.None);
        Assert.True(ok.Success);
        Assert.Equal(5m, ok.ApprovedSupplierCost);
        Assert.Equal(3m, ok.AdditionalDeduction);
        Assert.Equal(42m, ok.RecreditedAmount);

        var visa = await db.SalesVisaApplicationsDbSet.Include(x => x.Applicants).FirstAsync(x => x.Id == 41L);
        Assert.Equal("Deal Cancelled", visa.ProcessingStatus);
        Assert.Equal(5m, visa.ExpectedSupplierCost);
        Assert.Equal(3m, visa.RejectionFee);
        Assert.Equal(3m, visa.Profit);
        Assert.All(visa.Applicants, a => Assert.Equal(1.5m, a.Profit));

        var head = await db.HeadsDbSet.FindAsync(50L);
        Assert.Equal(100m, head!.Balance); // 10 + 48 (VFS) + 42 (Visa) recredit

        var ledger = await db.HeadLedgersDbSet.FirstOrDefaultAsync(l => l.HeadId == 50 && l.ServiceType == "visa_application_deal_cancellation");
        Assert.NotNull(ledger);
        Assert.Equal(42m, ledger!.Credit);
        Assert.Contains("additional deduction: 3.000 BHD", ledger.Description);

        Assert.Equal(2, profitSpy.FinalizedRejections.Count);
        Assert.Equal(("VFS", 19L, 2m), profitSpy.FinalizedRejections[0]);
        Assert.Equal(("Visa", 41L, 3m), profitSpy.FinalizedRejections[1]);
    }

    [Fact]
    public async Task DealCancelBookingAsync_DocumentUpdateRequestedVisa_Succeeds()
    {
        await using var db = CreateInMemoryDb();
        var agentsClient = new FakeAgentsClient();

        db.HeadsDbSet.Add(new Head { Id = 60, FirstName = "Doc", LastName = "Cust", Email = "d@ex.com", MobileNo = "123", Address = "Manama", Balance = 0m, Type = "customer" });
        db.SalesVisaApplicationsDbSet.Add(new SalesVisaApplication
        {
            Id = 1550,
            DocumentNumber = "TXSVISA-1550",
            UserId = 1,
            ClientType = "customer",
            HeadId = 60,
            ProcessingStatus = "document_update_requested",
            PaymentStatus = "success",
            PayableAmount = 80m,
            Applicants = new List<SalesVisaApplicant>
            {
                new SalesVisaApplicant { Id = 15501, FName = "Doc", LName = "App" }
            }
        });
        await db.SaveChangesAsync();

        var svc = CreateWriteService(db, agentsClient);
        var res = await svc.DealCancelBookingAsync("visa", 1550, 99, "Cancelled during document update request", 0m, CancellationToken.None);

        Assert.True(res.Success);
        Assert.Equal(80m, res.RecreditedAmount);
        var visa = await db.SalesVisaApplicationsDbSet.FindAsync(1550L);
        Assert.Equal("Deal Cancelled", visa!.ProcessingStatus);
    }

    [Fact]
    public async Task MarkVisaRejectPendingAsync_FromOperatorWorkComplete_SetsRejectPending_AndAllowsFinalRejection()
    {
        await using var db = CreateInMemoryDb();
        var agentsClient = new FakeAgentsClient();

        db.HeadsDbSet.Add(new Head { Id = 70, FirstName = "Rej", LastName = "Cust", Email = "r@ex.com", MobileNo = "123", Address = "Manama", Balance = 5m, Type = "customer" });
        db.SalesVisaApplicationsDbSet.Add(new SalesVisaApplication
        {
            Id = 1600,
            DocumentNumber = "TXSVISA-1600",
            UserId = 2,
            ClientType = "customer",
            HeadId = 70,
            ProcessingStatus = "Operator Work Complete",
            PaymentStatus = "success",
            PayableAmount = 60m,
            Applicants = new List<SalesVisaApplicant>
            {
                new SalesVisaApplicant { Id = 16001, FName = "Rej", LName = "App" }
            }
        });
        db.SalesVisaGovtFeesDbSet.Add(new SalesVisaGovtFee
        {
            Id = 1601,
            SalesVisaApplicantId = 16001,
            Amount = 10m,
            Description = "INITIAL PAYMENT",
            Status = "verified",
            AccountsPaymentId = 550
        });
        await db.SaveChangesAsync();

        var svc = CreateWriteService(db, agentsClient);

        var pendingRes = await svc.MarkVisaRejectPendingAsync(1600, "Embassy refused visa", 88, CancellationToken.None);
        Assert.True(pendingRes.Success);
        Assert.Equal("Reject Pending", pendingRes.ProcessingStatus);

        var visaAfterPending = await db.SalesVisaApplicationsDbSet.FindAsync(1600L);
        Assert.Equal("Reject Pending", visaAfterPending!.ProcessingStatus);
        Assert.Equal("Embassy refused visa", visaAfterPending.RejectionNote);
        Assert.Equal(5m, (await db.HeadsDbSet.FindAsync(70L))!.Balance); // Balance untouched before Accounts settlement

        var finalRes = await svc.RejectVisaAsync(1600, null, "", "Refund after rejection", 5m, 55m, 99, CancellationToken.None);
        Assert.True(finalRes.Success);
        Assert.Equal("rejected", finalRes.Status);
        Assert.Equal(55m, finalRes.PayableAmount);
        Assert.Equal(10m, finalRes.GovernmentFeesPaid);
        Assert.Equal(5m, finalRes.RejectionFee);
        Assert.Equal(40m, finalRes.BalanceAdjustment); // 55 - 10 - 5

        var visaFinal = await db.SalesVisaApplicationsDbSet.FindAsync(1600L);
        Assert.Equal("rejected", visaFinal!.ProcessingStatus);
        Assert.Equal("Embassy refused visa", visaFinal.RejectionNote); // Preserved when final note empty
        Assert.Equal("Refund after rejection", visaFinal.RefundNote);
        Assert.Equal(5m, visaFinal.Profit);
        Assert.Equal(45m, (await db.HeadsDbSet.FindAsync(70L))!.Balance); // 5 + 40 recredit
    }

    [Fact]
    public async Task TryAutoCompleteOperatorVisaWorkAsync_WithZeroVerifiedFee_TransitionsUnderReviewToOperatorWorkComplete()
    {
        await using var db = CreateInMemoryDb();
        var agentsClient = new FakeAgentsClient();

        db.SalesVisaApplicationsDbSet.Add(new SalesVisaApplication
        {
            Id = 1605,
            DocumentNumber = "TXSVISA-1605",
            UserId = 2,
            ClientType = "customer",
            HeadId = 70,
            ProcessingStatus = "under review",
            PaymentStatus = "success",
            PayableAmount = 40m,
            Applicants = new List<SalesVisaApplicant>
            {
                new SalesVisaApplicant { Id = 16051, FName = "Zero", LName = "Fee" }
            }
        });
        db.SalesVisaGovtFeesDbSet.Add(new SalesVisaGovtFee
        {
            Id = 1606,
            SalesVisaApplicantId = 16051,
            Amount = 0m,
            Description = "INITIAL PAYMENT",
            Status = "verified",
            AccountsPaymentId = 551
        });
        await db.SaveChangesAsync();

        var svc = CreateWriteService(db, agentsClient);

        var transitioned = await svc.TryAutoCompleteOperatorVisaWorkAsync("1605", CancellationToken.None);
        Assert.True(transitioned);

        var visa = await db.SalesVisaApplicationsDbSet.FindAsync(1605L);
        Assert.Equal("Operator Work Complete", visa!.ProcessingStatus);

        // Calling manual CompleteOperatorVisaWorkAsync when status is already Operator Work Complete returns idempotent 409;
        // also verify manual CompleteOperatorVisaWorkAsync works directly for 0 BHD verified fee from under review:
        visa.ProcessingStatus = "under review";
        await db.SaveChangesAsync();

        var manualRes = await svc.CompleteOperatorVisaWorkAsync(1605, 88, CancellationToken.None);
        Assert.True(manualRes.Success);
        Assert.Equal("Operator Work Complete", manualRes.ProcessingStatus);
        Assert.Equal(0m, manualRes.ApprovedInitialFee);
    }

    [Fact]
    public async Task DealCancelBookingAsync_ApprovedVisa_Succeeds()
    {
        await using var db = CreateInMemoryDb();
        var agentsClient = new FakeAgentsClient();
        var profitSpy = new CapturingProfitService();
        var querySvc = new CustomerAccountQueryService(db, agentsClient);
        var recSvc = new ReceivableService(db, null!);
        var cmdSvc = new CustomerAccountCommandService(db, new PaymentAllocationEngine(), querySvc, recSvc, agentsClient);

        var svc = new OperationsWriteService(
            db,
            new FakeQueueNotification(),
            new FakeReconciliationService(),
            new FakeLedgerNotification(),
            new FakeWalletNotification(),
            profitSpy,
            agentsClient,
            cmdSvc,
            new FakeOutstandingNotification());

        db.HeadsDbSet.Add(new Head { Id = 80, FirstName = "App", LastName = "Cust", Email = "app@ex.com", MobileNo = "123", Address = "Manama", Balance = 10m, Type = "customer" });
        db.SalesVisaApplicationsDbSet.Add(new SalesVisaApplication
        {
            Id = 701,
            DocumentNumber = "TXSVISA-0701",
            UserId = 1,
            ClientType = "customer",
            HeadId = 80,
            ProcessingStatus = "approved",
            PaymentStatus = "success",
            PayableAmount = 95m,
            ExpectedSupplierCost = 15m,
            Profit = 80m,
            OperationClosed = false,
            Applicants = new List<SalesVisaApplicant>
            {
                new SalesVisaApplicant { Id = 7011, FName = "Approved", LName = "Visa" }
            }
        });
        db.SalesVisaGovtFeesDbSet.Add(new SalesVisaGovtFee
        {
            Id = 7012,
            SalesVisaApplicantId = 7011,
            Amount = 15m,
            Description = "INITIAL PAYMENT",
            Status = "verified",
            AccountsPaymentId = 901
        });
        await db.SaveChangesAsync();

        var res = await svc.DealCancelBookingAsync("visa", 701, 99, "Cancelled after approval", 5m, CancellationToken.None);

        Assert.True(res.Success);
        Assert.Equal("Deal Cancelled", res.ProcessingStatus);
        Assert.True(res.OperationClosed);
        Assert.Equal(15m, res.ApprovedSupplierCost);
        Assert.Equal(5m, res.AdditionalDeduction);
        Assert.Equal(75m, res.RecreditedAmount);

        var visa = await db.SalesVisaApplicationsDbSet.FindAsync(701L);
        Assert.Equal("Deal Cancelled", visa!.ProcessingStatus);
        Assert.True(visa.OperationClosed);
        Assert.True(visa.IsDealClosed);
        Assert.Equal(5m, visa.Profit);

        var head = await db.HeadsDbSet.FindAsync(80L);
        Assert.Equal(85m, head!.Balance); // 10 + 75 recredit
        Assert.Single(profitSpy.FinalizedRejections);
        Assert.Equal(("Visa", 701L, 5m), profitSpy.FinalizedRejections[0]);
    }

    [Fact]
    public async Task GetVisaApplicationByIdAsync_WithVerifiedFeeAndUnderReviewStatus_RemainsUnderReviewUntilManualCompletion()
    {
        await using var db = CreateInMemoryDb();
        var agentsClient = new FakeAgentsClient();
        var writeSvc = CreateWriteService(db, agentsClient);

        db.UsersDbSet.Add(new User { Id = 2, Name = "Test Salesman", Email = "sales@ex.com", Password = "hash" });
        db.HeadsDbSet.Add(new Head { Id = 81, FirstName = "Sabith", LastName = "M", Email = "s@ex.com", MobileNo = "123", Address = "Manama", Balance = 0m, Type = "customer" });
        db.SalesVisaApplicationsDbSet.Add(new SalesVisaApplication
        {
            Id = 1610,
            DocumentNumber = "TXSVISA270602",
            UserId = 2,
            ClientType = "customer",
            HeadId = 81,
            VisaPackName = "14 - DAYS VISIT VISA SINGLE ENTRY",
            ProcessingStatus = "under review",
            PaymentStatus = "success",
            PayableAmount = 13m,
            ExpectedSupplierCost = 10m,
            Profit = 3m,
            OperationClosed = false,
            Applicants = new List<SalesVisaApplicant>
            {
                new SalesVisaApplicant { Id = 16101, FName = "Ahmad Sharoof", LName = "", PayableAmount = 13m }
            }
        });
        db.SalesVisaGovtFeesDbSet.Add(new SalesVisaGovtFee
        {
            Id = 16102,
            SalesVisaApplicantId = 16101,
            Amount = 5m,
            Description = "INITIAL PAYMENT",
            Status = "verified",
            AccountsPaymentId = 13181
        });
        await db.SaveChangesAsync();

        var readSvc = new OperationsReadService(
            db,
            new SingleDbContextFactory(db),
            agentsClient,
            new FakeAssignmentClient(),
            new FakeReconciliationService(),
            logger: null,
            writeService: writeSvc);

        var detail = await readSvc.GetVisaApplicationByIdAsync(1610, CancellationToken.None);

        Assert.NotNull(detail);
        Assert.Equal("under review", detail!.ProcessingStatus);

        var visa = await db.SalesVisaApplicationsDbSet.FindAsync(1610L);
        Assert.Equal("under review", visa!.ProcessingStatus);

        var manualRes = await writeSvc.CompleteOperatorVisaWorkAsync(1610, 99, CancellationToken.None);
        Assert.True(manualRes.Success);
        Assert.Equal("Operator Work Complete", manualRes.ProcessingStatus);
    }

    [Fact]
    public async Task GetSalesmanProfitItemDtosAsync_DateOnlyEndDate_IncludesSameDayBookings()
    {
        await using var db = CreateInMemoryDb();
        var agentsClient = new FakeAgentsClient();
        var createdMidDay = new DateTime(2026, 12, 10, 14, 42, 52, DateTimeKind.Utc);

        db.HeadsDbSet.Add(new Head { Id = 90, FirstName = "Customer", LastName = "A", Email = "c@ex.com", MobileNo = "123", Address = "Manama", Balance = 0m, Type = "customer" });
        db.FlightBookingsDbSet.Add(new FlightBooking
        {
            Id = 283,
            DocumentNumber = "TXSFLT624630",
            UserId = 8,
            ClientType = "customer",
            HeadId = 90,
            FromLocation = "BAH",
            ToLocation = "DXB",
            PaymentMethod = "credit",
            PaymentStatus = "success",
            ProcessingStatus = "success",
            PayableAmount = 118.000m,
            ExpectedSupplierCost = 0m,
            Profit = 3.731m,
            CreatedAt = createdMidDay
        });
        db.SalesmanProfitRecordsDbSet.Add(new SalesmanProfitRecord
        {
            Id = 12283,
            SalesmanId = 8,
            BookingType = "Flight",
            BookingId = 283,
            DocumentNumber = "TXSFLT624630",
            PayableAmount = 118.000m,
            FinalSupplierCost = 114.269m,
            ProfitAmount = 3.731m,
            ProfitType = ProfitType.Normal,
            SupplierCostSource = SupplierCostSource.Approved,
            AccountsApprovedTotal = 114.269m,
            IsFinal = true,
            BookingCreatedAt = createdMidDay,
            FinalizedAt = createdMidDay,
            LastReconciledAt = createdMidDay,
            CreatedAt = createdMidDay,
            UpdatedAt = createdMidDay
        });
        await db.SaveChangesAsync();

        var profitSvc = new SalesmanProfitService(
            db,
            agentsClient,
            Microsoft.Extensions.Logging.Abstractions.NullLogger<SalesmanProfitService>.Instance);

        var startDate = new DateTime(2026, 12, 10);
        var endDate = new DateTime(2026, 12, 10);

        var dtos = (await profitSvc.GetSalesmanProfitItemDtosAsync(8, startDate, endDate, CancellationToken.None)).ToList();
        var records = (await profitSvc.GetSalesmanProfitRecordsAsync(8, startDate, endDate, CancellationToken.None)).ToList();

        Assert.Single(dtos);
        Assert.Equal(114.269m, dtos[0].AccountsApprovedTotal);
        Assert.Single(records);
        Assert.Equal(114.269m, records[0].FinalSupplierCost);
    }

    [Fact]
    public async Task DealCancelBookingAsync_FlightHotelTransportOther_WithAdditionalDeduction_RecreditsHeadAndAgent()
    {
        await using var db = CreateInMemoryDb();
        var agentsClient = new FakeAgentsClientWithSummary();

        db.HeadsDbSet.Add(new Head { Id = 201, FirstName = "Customer", LastName = "One", Email = "c1@ex.com", MobileNo = "123", Address = "Manama", Balance = 10m, Type = "customer" });

        db.FlightBookingsDbSet.Add(new FlightBooking
        {
            Id = 501, DocumentNumber = "TXSFLT501", UserId = 3, ClientType = "customer", HeadId = 201,
            FromLocation = "BAH", ToLocation = "DXB", PaymentMethod = "credit", PaymentStatus = "success",
            ProcessingStatus = "pending", PayableAmount = 100m
        });
        db.HotelBookingsDbSet.Add(new HotelBooking
        {
            Id = 502, DocumentNumber = "TXSHOTL502", UserId = 3, ClientType = "customer", HeadId = 201,
            GuestName = "Alice", Country = "UAE", Days = 2, CheckInDate = DateTime.UtcNow, PaymentMethod = "credit",
            PaymentStatus = "success", ProcessingStatus = "pending", PayableAmount = 80m
        });
        db.TransportationsDbSet.Add(new Transportation
        {
            Id = 503, DocumentNumber = "TXSTRANS503", CreatedBy = 3, ClientType = "agent", AgentId = 88,
            Name = "Airport Pickup", Pickup = "BAH", Drop = "Hotel", PaymentMethod = "wallet",
            PaymentStatus = "success", ProcessingStatus = "pending", PayableAmount = 40m
        });
        db.OtherServicesDbSet.Add(new OtherService
        {
            Id = 504, DocumentNumber = "TXSOTHR504", CreatedBy = 3, ClientType = "customer", HeadId = 201,
            Name = "VIP Lounge", ServiceName = "Meet & Greet", PaymentMethod = "credit",
            PaymentStatus = "success", ProcessingStatus = "confirmed", PayableAmount = 30m
        });

        agentsClient.Summaries[("Flight", "501")] = new BookingSupplierPaymentSummary("Flight", "501", 25m, new List<ApprovedSupplierPaymentItem> { new(1, 25m, null, null, "Approved", DateTime.UtcNow) });
        agentsClient.Summaries[("Hotel", "502")] = new BookingSupplierPaymentSummary("Hotel", "502", 10m, new List<ApprovedSupplierPaymentItem> { new(2, 10m, null, null, "Approved", DateTime.UtcNow) });
        agentsClient.Summaries[("Transport", "503")] = new BookingSupplierPaymentSummary("Transport", "503", 5m, new List<ApprovedSupplierPaymentItem> { new(3, 5m, null, null, "Approved", DateTime.UtcNow) });
        await db.SaveChangesAsync();

        var querySvc = new CustomerAccountQueryService(db, agentsClient);
        var recSvc = new ReceivableService(db, null!);
        var cmdSvc = new CustomerAccountCommandService(db, new PaymentAllocationEngine(), querySvc, recSvc, agentsClient);
        var profitSpy = new NoopProfitService();
        var svc = new OperationsWriteService(
            db, new FakeQueueNotification(), new FakeReconciliationService(),
            new FakeLedgerNotification(), new FakeWalletNotification(), profitSpy,
            agentsClient, cmdSvc, new FakeOutstandingNotification());

        // Flight: 100 - 25 approved cost - 5 deduction = 70 recredit
        var flt = await svc.DealCancelBookingAsync("flight", 501, 1, "Cancelled flight", 5m, CancellationToken.None);
        Assert.True(flt.Success);
        Assert.Equal("Flight", flt.ServiceType);
        Assert.Equal(25m, flt.ApprovedSupplierCost);
        Assert.Equal(5m, flt.AdditionalDeduction);
        Assert.Equal(70m, flt.RecreditedAmount);

        // Hotel: 80 - 10 - 0 = 70 recredit
        var hot = await svc.DealCancelBookingAsync("hotel", 502, 1, "Cancelled hotel", 0m, CancellationToken.None);
        Assert.True(hot.Success);
        Assert.Equal(70m, hot.RecreditedAmount);

        // Transport (Agent): 40 - 5 - 3 = 32 agent wallet credit
        var trn = await svc.DealCancelBookingAsync("transport", 503, 1, "Cancelled transport", 3m, CancellationToken.None);
        Assert.True(trn.Success);
        Assert.Equal("agent", trn.RecipientType);
        Assert.Equal(32m, trn.RecreditedAmount);
        Assert.Contains(agentsClient.Credits, c => c.AgentId == 88 && c.Amount == 32m);

        // Other: 30 - 0 - 4 = 26 recredit
        var oth = await svc.DealCancelBookingAsync("other", 504, 1, "Cancelled other", 4m, CancellationToken.None);
        Assert.True(oth.Success);
        Assert.Equal(26m, oth.RecreditedAmount);

        var head = await db.HeadsDbSet.FindAsync(201L);
        Assert.Equal(10m + 70m + 70m + 26m, head!.Balance);

        // Duplicate blocked
        var dup = await svc.DealCancelBookingAsync("flight", 501, 1, "Again", 0m, CancellationToken.None);
        Assert.False(dup.Success);
        Assert.Equal(409, dup.StatusCode);
    }

    [Fact]
    public async Task DealCancelBookingAsync_LongOperatorReason_TruncatesHeadLedgerDescriptionTo255_AndPreservesFullRefundNote()
    {
        await using var db = CreateInMemoryDb();
        var agentsClient = new FakeAgentsClient();
        var svc = CreateWriteService(db, agentsClient);

        db.HeadsDbSet.Add(new Head { Id = 301, FirstName = "RIYAS", LastName = "DAMMAM", Email = "riyas@ex.com", MobileNo = "123", Address = "Dammam", Balance = 0m, Type = "customer" });
        db.SalesVisaApplicationsDbSet.Add(new SalesVisaApplication
        {
            Id = 3321,
            DocumentNumber = "TXSVISA332165",
            UserId = 2,
            ClientType = "customer",
            HeadId = 301,
            VisaPackName = "Bahrain 14D",
            ProcessingStatus = "approved",
            PaymentStatus = "success",
            PayableAmount = 13m,
            ExpectedSupplierCost = 0m,
            Profit = 0m,
            OperationClosed = false,
            Applicants = new List<SalesVisaApplicant>
            {
                new SalesVisaApplicant { Id = 33211, FName = "Applicant", LName = "One", PayableAmount = 13m }
            }
        });
        await db.SaveChangesAsync();

        var longReason = "Your application cannot be processed. Please contact us through available channels for further assistance in your application. Please supply your application number (0009585695) to allow us to identify your application quickly.";
        var res = await svc.DealCancelBookingAsync("Visa", 3321, 1, longReason, 0m, CancellationToken.None);

        Assert.True(res.Success);
        Assert.Equal(13m, res.RecreditedAmount);
        Assert.Equal("Deal Cancelled", res.ProcessingStatus);

        var head = await db.HeadsDbSet.FindAsync(301L);
        Assert.Equal(13m, head!.Balance);

        var ledger = await db.HeadLedgersDbSet.SingleAsync(l => l.ServiceType == "visa_application_deal_cancellation" && l.ServiceId == 3321);
        Assert.NotNull(ledger.Description);
        Assert.True(ledger.Description!.Length <= 255, $"Expected <= 255 chars, got {ledger.Description.Length}");
        Assert.EndsWith("...", ledger.Description);

        var visa = await db.SalesVisaApplicationsDbSet.FindAsync(3321L);
        Assert.Equal(longReason, visa!.RefundNote);
    }

    private sealed class FakeAgentsClientWithSummary : IAgentsApiClient
    {
        public Dictionary<(string, string), BookingSupplierPaymentSummary> Summaries { get; } = new();
        public List<(long AgentId, decimal Amount, string Description)> Credits { get; } = new();

        public Task CreditAgentWalletAsync(long agentId, decimal amount, string description, CancellationToken ct)
        {
            Credits.Add((agentId, amount, description));
            return Task.CompletedTask;
        }
        public Task DebitAgentWalletAsync(long agentId, decimal amount, string description, CancellationToken ct) => Task.CompletedTask;
        public Task<List<HeadLookupResponse>> GetAgentsAsync(long salesmanId, string? search, int limit, CancellationToken ct) => Task.FromResult(new List<HeadLookupResponse>());
        public Task<HeadLookupResponse?> GetAgentByIdAsync(long agentId, CancellationToken ct) => Task.FromResult<HeadLookupResponse?>(null);
        public Task<List<BankResponse>> GetBanksAsync(CancellationToken ct) => Task.FromResult(new List<BankResponse>());
        public Task<List<SupplierResponse>> GetSuppliersAsync(CancellationToken ct) => Task.FromResult(new List<SupplierResponse>());
        public Task<List<VisaCountryMasterResponse>> GetVisaCountriesAsync(CancellationToken ct = default) => Task.FromResult(new List<VisaCountryMasterResponse>());
        public Task<List<VisaPackageMasterResponse>> GetVisaPackagesAsync(long? countryId = null, CancellationToken ct = default) => Task.FromResult(new List<VisaPackageMasterResponse>());
        public Task<PagedResponse<HeadLedgerEntryResponse>> GetAgentLedgerAsync(long agentId, int page, int pageSize, CancellationToken ct) => Task.FromResult(PagedResponse<HeadLedgerEntryResponse>.Create([], 0, page, pageSize));
        public Task CreateGovtSupplierPaymentAsync(long supplierId, decimal amount, string? referenceNumber, string? externalReference, string? serviceType, string? description, long? createdByUserId = null, CancellationToken ct = default) => Task.CompletedTask;
        public Task SyncGovtSupplierPaymentsAsync(string externalReference, string serviceType, long? createdByUserId, List<GovtFeeSyncItem> fees, CancellationToken ct = default) => Task.CompletedTask;
        public Task<(bool HasReturn, decimal? ReturnAmount, bool HasPurchaseReturn, decimal? PurchaseReturnAmount)> CheckSalesReturnAsync(string serviceType, string serviceId, CancellationToken ct = default) => Task.FromResult((false, (decimal?)null, false, (decimal?)null));
        public Task<BookingSupplierPaymentSummary?> GetBookingSupplierPaymentsAsync(string serviceType, string externalReference, CancellationToken ct = default)
        {
            if (Summaries.TryGetValue((serviceType, externalReference), out var sum)) return Task.FromResult<BookingSupplierPaymentSummary?>(sum);
            return Task.FromResult<BookingSupplierPaymentSummary?>(null);
        }
        public Task<string?> GetBookingApproverAsync(string serviceType, string bookingId, string? docNumber = null, CancellationToken ct = default) => Task.FromResult<string?>(null);
    }
}
