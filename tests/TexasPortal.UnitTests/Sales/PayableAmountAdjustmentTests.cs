using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using TexasPortal.Application.Common.Interfaces;
using TexasPortal.Application.Persistence;
using TexasPortal.Application.Sales;
using TexasPortal.Application.Sales.Accounts;
using TexasPortal.Application.Sales.Notifications;
using TexasPortal.Application.Sales.Profit;
using TexasPortal.Application.Sales.Queries;
using TexasPortal.Application.Sales.Receivables;
using TexasPortal.Application.Sales.Services;
using TexasPortal.Contracts.Common;
using TexasPortal.Contracts.Sales.Bookings;
using TexasPortal.Contracts.Sales.Heads;
using TexasPortal.Contracts.Sales.Receipts;
using TexasPortal.Domain.Entities;
using TexasPortal.Domain.Enums;
using TexasPortal.Domain.Services;
using TexasPortal.Infrastructure.Persistence;
using Xunit;

namespace TexasPortal.UnitTests.Sales;

public class PayableAmountAdjustmentTests
{
    private sealed class FakeQueueNotification : IOperationalQueueNotificationService
    {
        public Task PublishOperationalQueueChangedAsync(string referenceType, string referenceId, string queueType, long? assignedUserId = null, bool includeOperationsRole = true, CancellationToken cancellationToken = default)
            => Task.CompletedTask;
    }

    private sealed class FakeLedgerNotification : ILedgerNotificationService
    {
        public int PublishCount { get; private set; }
        public Task PublishLedgerChangedAsync(string referenceType, string referenceId, long? headId = null, long? agentId = null, CancellationToken cancellationToken = default)
        {
            PublishCount++;
            return Task.CompletedTask;
        }

        public Task PublishLedgerChangedTargetsAsync(string referenceType, string referenceId, IEnumerable<LedgerTarget> targets, CancellationToken cancellationToken = default)
            => Task.CompletedTask;
    }

    private sealed class FakeWalletNotification : IWalletNotificationService
    {
        public int PublishCount { get; private set; }
        public Task PublishWalletChangedAsync(string referenceType, string referenceId, long ownerId, string ownerType, CancellationToken cancellationToken = default)
        {
            PublishCount++;
            return Task.CompletedTask;
        }

        public Task PublishWalletChangedTargetsAsync(string referenceType, string referenceId, IEnumerable<WalletOwnerTarget> targets, CancellationToken cancellationToken = default)
            => Task.CompletedTask;
    }

    private sealed class FakeOutstandingNotification : IOutstandingNotificationService
    {
        public int PublishCount { get; private set; }
        public Task PublishOutstandingChangedAsync(string referenceType, string referenceId, long ownerId, string ownerType, CancellationToken cancellationToken = default)
        {
            PublishCount++;
            return Task.CompletedTask;
        }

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
        public List<(long AgentId, decimal Amount, string Description)> Debits { get; } = new();

        public Task CreditAgentWalletAsync(long agentId, decimal amount, string description, CancellationToken ct)
        {
            Credits.Add((agentId, amount, description));
            return Task.CompletedTask;
        }

        public Task DebitAgentWalletAsync(long agentId, decimal amount, string description, CancellationToken ct)
        {
            Debits.Add((agentId, amount, description));
            return Task.CompletedTask;
        }

        public Task<List<HeadLookupResponse>> GetAgentsAsync(long salesmanId, string? search, int limit, CancellationToken ct) => Task.FromResult(new List<HeadLookupResponse>());
        public Task<HeadLookupResponse?> GetAgentByIdAsync(long agentId, CancellationToken ct) => Task.FromResult<HeadLookupResponse?>(null);
        public Task<List<BankResponse>> GetBanksAsync(CancellationToken ct) => Task.FromResult(new List<BankResponse>());
        public Task<List<SupplierResponse>> GetSuppliersAsync(CancellationToken ct) => Task.FromResult(new List<SupplierResponse>());
        public Task<List<VisaCountryMasterResponse>> GetVisaCountriesAsync(CancellationToken ct = default)
            => Task.FromResult(new List<VisaCountryMasterResponse> { new(1, "Bahrain", "BH", true, 5) });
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

    private sealed class SingleDbContextFactory : ISalesPortalDbContextFactory
    {
        private readonly DbContextOptions<SalesPortalDbContext> _options;
        public SingleDbContextFactory(DbContextOptions<SalesPortalDbContext> options) => _options = options;
        public ISalesPortalDbContext CreateDbContext() => new SalesPortalDbContext(_options);
    }

    private static (ISalesPortalDbContext Db, OperationsWriteService WriteSvc, OperationsReadService ReadSvc, FakeAgentsClient AgentsClient, FakeLedgerNotification LedgerNotif) CreateHarness()
    {
        var options = new DbContextOptionsBuilder<SalesPortalDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .ConfigureWarnings(w => w.Ignore(Microsoft.EntityFrameworkCore.Diagnostics.InMemoryEventId.TransactionIgnoredWarning))
            .Options;

        var rawDb = new SalesPortalDbContext(options);
        ISalesPortalDbContext db = rawDb;
        var agentsClient = new FakeAgentsClient();
        var querySvc = new CustomerAccountQueryService(db, agentsClient);
        var recSvc = new ReceivableService(db, new CreditPolicyService(db));
        var cmdSvc = new CustomerAccountCommandService(db, new PaymentAllocationEngine(), querySvc, recSvc, agentsClient);
        var profitSvc = new SalesmanProfitService(rawDb, agentsClient, NullLogger<SalesmanProfitService>.Instance);
        var ledgerNotif = new FakeLedgerNotification();
        var reconcil = new FakeReconciliationService();

        var writeSvc = new OperationsWriteService(
            db,
            new FakeQueueNotification(),
            reconcil,
            ledgerNotif,
            new FakeWalletNotification(),
            profitSvc,
            agentsClient,
            cmdSvc,
            new FakeOutstandingNotification());

        var readSvc = new OperationsReadService(
            db,
            new SingleDbContextFactory(options),
            agentsClient,
            new FakeAssignmentClient(),
            reconcil);

        return (db, writeSvc, readSvc, agentsClient, ledgerNotif);
    }

    [Fact]
    public async Task UpdateVisaPayableAmountAsync_CreditBookingDecrease_AddsCreditLedgerRow_AndReducesWalletDebtAndProfit()
    {
        var (db, writeSvc, readSvc, _, ledgerNotif) = CreateHarness();

        var head = new Head
        {
            Id = 1,
            CreatedBy = 10,
            Type = "customer",
            FirstName = "Ali",
            LastName = "Hassan",
            Email = "ali@test.com",
            MobileNo = "+97333001122",
            Nationality = "Bahraini",
            Address = "Manama",
            Wallet = -100m
        };
        db.Heads.Add(head);

        var visa = new SalesVisaApplication
        {
            Id = 50,
            UserId = 10,
            HeadId = 1,
            ClientType = "customer",
            CountryId = 1,
            VisaPackName = "Tourist Visa",
            DocumentNumber = "TXSVISA-50",
            PayableAmount = 100m,
            ExpectedSupplierCost = 40m,
            Profit = 60m,
            PaymentStatus = "success",
            ProcessingStatus = "under review",
            CreatedAt = DateTime.UtcNow.AddDays(-1),
            Applicants = new List<SalesVisaApplicant>
            {
                new SalesVisaApplicant { Id = 500, FName = "Ali", LName = "Hassan", PaymentMethod = "credit", PayableAmount = 100m, UnpaidAmount = 100m, ExpectedSupplierCost = 40m, Profit = 60m }
            }
        };
        db.SalesVisaApplications.Add(visa);

        db.HeadLedgers.Add(new HeadLedger
        {
            Id = 1,
            HeadId = 1,
            ServiceType = "Visa",
            ServiceId = 50,
            Debit = 100m,
            Credit = 0m,
            Description = "Visa Booking #TXSVISA-50",
            CreatedAt = DateTime.UtcNow.AddDays(-1)
        });

        db.CreditReceivables.Add(new CreditReceivable
        {
            Id = 90,
            BookingId = "50",
            BookingNumber = "TXSVISA-50",
            BookingModule = BookingModule.Visa,
            HeadId = 1,
            CustomerId = 1,
            HeadType = HeadType.Customer,
            SalesmanId = 10,
            TotalAmount = 100m,
            CachedOutstandingAmount = 100m,
            Status = ReceivableStatus.Open
        });

        db.SalesmanProfitRecords.Add(new SalesmanProfitRecord
        {
            Id = 70,
            SalesmanId = 10,
            BookingType = "Visa",
            BookingId = 50,
            DocumentNumber = "TXSVISA-50",
            PayableAmount = 100m,
            FinalSupplierCost = 40m,
            ProfitAmount = 60m,
            IsFinal = false,
            BookingCreatedAt = DateTime.UtcNow.AddDays(-1)
        });
        await db.SaveChangesAsync(CancellationToken.None);

        var res = await writeSvc.UpdateVisaPayableAmountAsync(50, 80m);

        Assert.True(res.Found);
        Assert.Equal(80m, res.PayableAmount);
        Assert.Equal(20m, res.BalanceAdjustment);
        Assert.Equal("credit", res.AdjustmentDirection);
        Assert.Equal(1, ledgerNotif.PublishCount);

        var updatedHead = await db.Heads.FirstAsync(h => h.Id == 1);
        Assert.Equal(-80m, updatedHead.Wallet);

        var updatedApplicant = await db.SalesVisaApplicants.FirstAsync(a => a.Id == 500);
        Assert.Equal(80m, updatedApplicant.PayableAmount);
        Assert.Equal(80m, updatedApplicant.UnpaidAmount);

        var updatedRec = await db.CreditReceivables.FirstAsync(r => r.Id == 90);
        Assert.Equal(80m, updatedRec.CachedOutstandingAmount);

        var updatedProfit = await db.SalesmanProfitRecords.FirstAsync(r => r.Id == 70);
        Assert.Equal(80m, updatedProfit.PayableAmount);
        Assert.Equal(40m, updatedProfit.ProfitAmount);

        var ledger = await readSvc.GetHeadLedgerAsync(1, 1, 20);
        Assert.Equal(2, ledger.Items.Count);
        var netDebit = ledger.Items.Sum(i => i.Debit) - ledger.Items.Sum(i => i.Credit);
        Assert.Equal(80m, netDebit);
        Assert.Contains(ledger.Items, i => i.Type == "visa_application_payable_adjustment" && i.Credit == 20m && i.Debit == 0m);
    }

    [Fact]
    public async Task UpdateVisaPayableAmountAsync_CreditBookingIncrease_AddsDebitLedgerRow_AndDebitsWalletAndReceivable()
    {
        var (db, writeSvc, readSvc, _, ledgerNotif) = CreateHarness();

        var head = new Head
        {
            Id = 2,
            CreatedBy = 10,
            Type = "customer",
            FirstName = "Omar",
            LastName = "Nasser",
            Email = "omar@test.com",
            MobileNo = "+97333001133",
            Nationality = "Bahraini",
            Address = "Manama",
            Wallet = -100m
        };
        db.Heads.Add(head);

        db.SalesVisaApplications.Add(new SalesVisaApplication
        {
            Id = 51,
            UserId = 10,
            HeadId = 2,
            ClientType = "customer",
            CountryId = 1,
            VisaPackName = "Business Visa",
            DocumentNumber = "TXSVISA-51",
            PayableAmount = 100m,
            ExpectedSupplierCost = 60m,
            Profit = 40m,
            PaymentStatus = "success",
            ProcessingStatus = "under review",
            CreatedAt = DateTime.UtcNow.AddDays(-1),
            Applicants = new List<SalesVisaApplicant>
            {
                new SalesVisaApplicant { Id = 501, FName = "Omar", LName = "Nasser", PaymentMethod = "credit", PayableAmount = 100m, UnpaidAmount = 100m, ExpectedSupplierCost = 60m, Profit = 40m }
            }
        });

        db.HeadLedgers.Add(new HeadLedger
        {
            Id = 2,
            HeadId = 2,
            ServiceType = "Visa",
            ServiceId = 51,
            Debit = 100m,
            Credit = 0m,
            Description = "Visa Booking #TXSVISA-51",
            CreatedAt = DateTime.UtcNow.AddDays(-1)
        });

        db.CreditReceivables.Add(new CreditReceivable
        {
            Id = 91,
            BookingId = "51",
            BookingNumber = "TXSVISA-51",
            BookingModule = BookingModule.Visa,
            HeadId = 2,
            CustomerId = 2,
            HeadType = HeadType.Customer,
            SalesmanId = 10,
            TotalAmount = 100m,
            CachedOutstandingAmount = 100m,
            Status = ReceivableStatus.Open
        });
        await db.SaveChangesAsync(CancellationToken.None);

        var res = await writeSvc.UpdateVisaPayableAmountAsync(51, 130m);

        Assert.True(res.Found);
        Assert.Equal(130m, res.PayableAmount);
        Assert.Equal(-30m, res.BalanceAdjustment);
        Assert.Equal("debit", res.AdjustmentDirection);
        Assert.Equal(1, ledgerNotif.PublishCount);

        var updatedHead = await db.Heads.FirstAsync(h => h.Id == 2);
        Assert.Equal(-130m, updatedHead.Wallet);

        var updatedApplicant = await db.SalesVisaApplicants.FirstAsync(a => a.Id == 501);
        Assert.Equal(130m, updatedApplicant.PayableAmount);
        Assert.Equal(130m, updatedApplicant.UnpaidAmount);

        var updatedRec = await db.CreditReceivables.FirstAsync(r => r.Id == 91);
        Assert.Equal(130m, updatedRec.TotalAmount);
        Assert.Equal(130m, updatedRec.CachedOutstandingAmount);

        var ledger = await readSvc.GetHeadLedgerAsync(2, 1, 20);
        Assert.Equal(2, ledger.Items.Count);
        var netDebit = ledger.Items.Sum(i => i.Debit) - ledger.Items.Sum(i => i.Credit);
        Assert.Equal(130m, netDebit);
        Assert.Contains(ledger.Items, i => i.Type == "visa_application_payable_adjustment" && i.Debit == 30m && i.Credit == 0m);
    }

    [Fact]
    public async Task UpdateVisaPayableAmountAsync_UnpaidCashBooking_AppendsLedgerAdjustmentWithoutMutatingWallet()
    {
        var (db, writeSvc, readSvc, _, _) = CreateHarness();

        db.Heads.Add(new Head
        {
            Id = 3,
            CreatedBy = 10,
            Type = "customer",
            FirstName = "Zaid",
            LastName = "Tariq",
            Email = "zaid@test.com",
            MobileNo = "+97333001144",
            Nationality = "Bahraini",
            Address = "Manama",
            Wallet = 0m
        });

        db.SalesVisaApplications.Add(new SalesVisaApplication
        {
            Id = 52,
            UserId = 10,
            HeadId = 3,
            ClientType = "customer",
            CountryId = 1,
            VisaPackName = "Visit Visa",
            DocumentNumber = "TXSVISA-52",
            PayableAmount = 100m,
            ExpectedSupplierCost = 50m,
            Profit = 50m,
            PaymentStatus = "pending",
            ProcessingStatus = "under review",
            CreatedAt = DateTime.UtcNow.AddDays(-1),
            Applicants = new List<SalesVisaApplicant>
            {
                new SalesVisaApplicant { Id = 502, FName = "Zaid", LName = "Tariq", PaymentMethod = "cash", PayableAmount = 100m }
            }
        });
        await db.SaveChangesAsync(CancellationToken.None);

        var res = await writeSvc.UpdateVisaPayableAmountAsync(52, 75m);

        Assert.Equal(75m, res.PayableAmount);
        Assert.Equal(0m, res.BalanceAdjustment);

        var updatedHead = await db.Heads.FirstAsync(h => h.Id == 3);
        Assert.Equal(0m, updatedHead.Wallet);

        // Even when primary HeadLedger row did not exist initially, primary + adjustment rows reflect 75 net debit
        var ledger = await readSvc.GetHeadLedgerAsync(3, 1, 20);
        Assert.Equal(2, ledger.Items.Count);
        var netDebit = ledger.Items.Sum(i => i.Debit) - ledger.Items.Sum(i => i.Credit);
        Assert.Equal(75m, netDebit);
    }

    [Fact]
    public async Task UpdateVisaPayableAmountAsync_PaidCashIncrease_FlagsPartiallyPaidAndCreatesReceivable()
    {
        var (db, writeSvc, readSvc, _, _) = CreateHarness();

        db.Heads.Add(new Head
        {
            Id = 4,
            CreatedBy = 10,
            Type = "customer",
            FirstName = "Huda",
            LastName = "Salem",
            Email = "huda@test.com",
            MobileNo = "+97333001155",
            Nationality = "Bahraini",
            Address = "Manama",
            Wallet = 0m
        });

        db.SalesVisaApplications.Add(new SalesVisaApplication
        {
            Id = 53,
            UserId = 10,
            HeadId = 4,
            ClientType = "customer",
            CountryId = 1,
            VisaPackName = "Work Visa",
            DocumentNumber = "TXSVISA-53",
            PayableAmount = 100m,
            ExpectedSupplierCost = 50m,
            Profit = 50m,
            PaymentStatus = "paid",
            ProcessingStatus = "under review",
            CreatedAt = DateTime.UtcNow.AddDays(-1),
            Applicants = new List<SalesVisaApplicant>
            {
                new SalesVisaApplicant { Id = 503, FName = "Huda", LName = "Salem", PaymentMethod = "cash", PayableAmount = 100m }
            }
        });

        db.HeadLedgers.Add(new HeadLedger
        {
            Id = 4,
            HeadId = 4,
            ServiceType = "Visa",
            ServiceId = 53,
            Debit = 100m,
            Credit = 0m,
            Description = "Visa Booking #TXSVISA-53",
            CreatedAt = DateTime.UtcNow.AddDays(-1)
        });
        await db.SaveChangesAsync(CancellationToken.None);

        var res = await writeSvc.UpdateVisaPayableAmountAsync(53, 125m);

        Assert.Equal(125m, res.PayableAmount);
        Assert.Equal(-25m, res.BalanceAdjustment);

        var updatedBooking = await db.SalesVisaApplications.FirstAsync(v => v.Id == 53);
        Assert.Equal("partially_paid", updatedBooking.PaymentStatus);

        var updatedHead = await db.Heads.FirstAsync(h => h.Id == 4);
        Assert.Equal(-25m, updatedHead.Wallet);

        var rec = await db.CreditReceivables.FirstOrDefaultAsync(r => r.HeadId == 4 && r.BookingId == "53");
        Assert.NotNull(rec);
        Assert.Equal(25m, rec.CachedOutstandingAmount);

        var ledger = await readSvc.GetHeadLedgerAsync(4, 1, 20);
        Assert.Equal(2, ledger.Items.Count);
        Assert.Equal(125m, ledger.Items.Sum(i => i.Debit) - ledger.Items.Sum(i => i.Credit));
    }
}
