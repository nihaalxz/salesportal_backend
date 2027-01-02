using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using TexasPortal.Application.Persistence;
using TexasPortal.Application.Sales.Profit;
using TexasPortal.Application.Sales.Queries;
using TexasPortal.Domain.Entities;
using TexasPortal.Domain.Enums;
using TexasPortal.Infrastructure.Persistence;
using Xunit;

namespace TexasPortal.UnitTests.Sales
{
    public class SalesmanProfitServiceTests
    {
        private class FakeAgentsApiClient : IAgentsApiClient
        {
            public BookingSupplierPaymentSummary? SupplierPaymentSummary { get; set; }
            public Func<string, string, (bool HasReturn, decimal? ReturnAmount, bool HasPurchaseReturn, decimal? PurchaseReturnAmount)>? OnCheckSalesReturn { get; set; }

            public Task<BookingSupplierPaymentSummary?> GetBookingSupplierPaymentsAsync(string serviceType, string externalReference, CancellationToken ct = default)
            {
                return Task.FromResult(SupplierPaymentSummary);
            }

            public Task<(bool HasReturn, decimal? ReturnAmount, bool HasPurchaseReturn, decimal? PurchaseReturnAmount)> CheckSalesReturnAsync(string serviceType, string searchRef, CancellationToken ct = default)
            {
                if (OnCheckSalesReturn != null)
                {
                    return Task.FromResult(OnCheckSalesReturn(serviceType, searchRef));
                }
                return Task.FromResult((false, (decimal?)null, false, (decimal?)null));
            }

            public Task<List<TexasPortal.Contracts.Sales.Heads.HeadLookupResponse>> GetAgentsAsync(long salesmanId, string? search, int limit, CancellationToken ct) => throw new NotImplementedException();
            public Task<TexasPortal.Contracts.Sales.Heads.HeadLookupResponse?> GetAgentByIdAsync(long agentId, CancellationToken ct) => throw new NotImplementedException();
            public Task<List<TexasPortal.Contracts.Sales.Receipts.BankResponse>> GetBanksAsync(CancellationToken ct) => throw new NotImplementedException();
            public Task<List<TexasPortal.Contracts.Sales.Receipts.SupplierResponse>> GetSuppliersAsync(CancellationToken ct) => throw new NotImplementedException();
            public Task<List<TexasPortal.Contracts.Sales.Bookings.VisaCountryMasterResponse>> GetVisaCountriesAsync(CancellationToken ct = default) => throw new NotImplementedException();
            public Task<List<TexasPortal.Contracts.Sales.Bookings.VisaPackageMasterResponse>> GetVisaPackagesAsync(long? countryId = null, CancellationToken ct = default) => throw new NotImplementedException();
            public Task CreditAgentWalletAsync(long agentId, decimal amount, string description, CancellationToken ct) => throw new NotImplementedException();
            public Task DebitAgentWalletAsync(long agentId, decimal amount, string description, CancellationToken ct) => throw new NotImplementedException();
            public Task<TexasPortal.Contracts.Common.PagedResponse<TexasPortal.Contracts.Sales.Heads.HeadLedgerEntryResponse>> GetAgentLedgerAsync(long agentId, int page, int pageSize, CancellationToken ct) => throw new NotImplementedException();
            public Task CreateGovtSupplierPaymentAsync(long supplierId, decimal amount, string? referenceNumber, string? externalReference, string? serviceType, string? description, long? createdByUserId = null, CancellationToken ct = default) => throw new NotImplementedException();
            public Task SyncGovtSupplierPaymentsAsync(string externalReference, string serviceType, long? createdByUserId, List<GovtFeeSyncItem> fees, CancellationToken ct = default) => throw new NotImplementedException();
            public Task<string?> GetBookingApproverAsync(string serviceType, string bookingId, string? docNumber = null, CancellationToken ct = default) => throw new NotImplementedException();
        }

        private ISalesPortalDbContext CreateInMemoryDbContext()
        {
            var options = new DbContextOptionsBuilder<SalesPortalDbContext>()
                .UseInMemoryDatabase(databaseName: Guid.NewGuid().ToString())
                .Options;
            return new SalesPortalDbContext(options);
        }

        [Fact]
        public void CalculateInhouseProfit_WithPayableAmount_ReturnsPayableMinusCostPlusAdjustments()
        {
            // Business Rule: When approved / supplier cost is 0, profit should be the sale amount + adjustments
            var profit = SalesmanProfitService.CalculateInhouseProfit(8.000m, 0.000m, 0m);
            Assert.Equal(8.000m, profit);

            var profitWithAdjustments = SalesmanProfitService.CalculateInhouseProfit(8.000m, 0.000m, 2.500m);
            Assert.Equal(10.500m, profitWithAdjustments);
        }

        [Fact]
        public void CalculateNormalProfit_WithZeroSupplierCost_ReturnsFullPayableAmount()
        {
            var profit = SalesmanProfitService.CalculateNormalProfit(8.000m, 0.000m);
            Assert.Equal(8.000m, profit);
        }

        [Fact]
        public async Task FinalizeOrUpdateProfitAsync_WhenApprovedCostIsZero_RecognizesFullSaleAmountAsProfit()
        {
            // Arrange
            using var db = CreateInMemoryDbContext();
            var fakeClient = new FakeAgentsApiClient
            {
                SupplierPaymentSummary = new BookingSupplierPaymentSummary(
                    ServiceType: "Visa",
                    ExternalReference: "368",
                    ApprovedTotal: 0.000m,
                    Payments: new List<ApprovedSupplierPaymentItem>
                    {
                        new(
                            Id: 592,
                            Amount: 0.000m,
                            Reference: "TXSPAY124861",
                            Description: "Supplier Payment for Visa Application TXSVISA416750",
                            Status: "approved",
                            ApprovedAt: DateTime.UtcNow
                        )
                    }
                )
            };

            var user = new User
            {
                Id = 5,
                Name = "GEETHESH",
                Email = "geethesh@texas.com",
                Password = "hashed_secret_password",
                UserType = "Salesman",
                ProfitGenerated = 0m
            };
            db.Users.Add(user);

            var visa = new SalesVisaApplication
            {
                Id = 368,
                UserId = 5,
                ClientType = "Walk-in",
                DocumentNumber = "TXSVISA416750",
                PayableAmount = 8.000m,
                ExpectedSupplierCost = 0.000m,
                Profit = 0.000m,
                ProcessingStatus = "approved",
                IsDealClosed = true,
                IsInhouse = true
            };
            db.SalesVisaApplications.Add(visa);
            await db.SaveChangesAsync(default);

            var service = new SalesmanProfitService(db, fakeClient, NullLogger<SalesmanProfitService>.Instance);

            // Act
            var record = await service.FinalizeOrUpdateProfitAsync("Visa", "368");

            // Assert
            Assert.NotNull(record);
            Assert.Equal(8.000m, record.PayableAmount);
            Assert.Equal(0.000m, record.FinalSupplierCost);
            Assert.Equal(8.000m, record.ProfitAmount); // Full sale recognized
            Assert.Equal(ProfitType.Normal, record.ProfitType);
            Assert.Equal(SupplierCostSource.Approved, record.SupplierCostSource);
            Assert.Equal(0.000m, record.AccountsApprovedTotal);

            // Verify synced to booking entity
            var updatedVisa = await db.SalesVisaApplications.FirstOrDefaultAsync(x => x.Id == 368L);
            Assert.NotNull(updatedVisa);
            Assert.Equal(8.000m, updatedVisa.Profit);

            // Verify user total profit updated
            var updatedUser = await db.Users.FirstOrDefaultAsync(x => x.Id == 5L);
            Assert.NotNull(updatedUser);
            Assert.Equal(8.000m, updatedUser.ProfitGenerated);
        }

        [Fact]
        public async Task FinalizeOrUpdateProfitAsync_InhouseWithoutApprovedPayment_RecognizesFullSaleAmountAsProfit()
        {
            // Arrange
            using var db = CreateInMemoryDbContext();
            var fakeClient = new FakeAgentsApiClient
            {
                SupplierPaymentSummary = null // No approved supplier payment
            };

            var user = new User
            {
                Id = 10,
                Name = "Salesman A",
                Email = "salesmanA@texas.com",
                Password = "hashed_secret_password",
                UserType = "Salesman",
                ProfitGenerated = 0m
            };
            db.Users.Add(user);

            var visa = new SalesVisaApplication
            {
                Id = 100,
                UserId = 10,
                ClientType = "Walk-in",
                DocumentNumber = "TXSVISA999999",
                PayableAmount = 15.000m,
                ExpectedSupplierCost = 0.000m,
                Profit = 0.000m,
                ProcessingStatus = "completed",
                IsDealClosed = true,
                IsInhouse = true
            };
            db.SalesVisaApplications.Add(visa);
            await db.SaveChangesAsync(default);

            var service = new SalesmanProfitService(db, fakeClient, NullLogger<SalesmanProfitService>.Instance);

            // Act
            var record = await service.FinalizeOrUpdateProfitAsync("Visa", "100");

            // Assert
            Assert.NotNull(record);
            Assert.Equal(15.000m, record.PayableAmount);
            Assert.Equal(0.000m, record.FinalSupplierCost);
            Assert.Equal(15.000m, record.ProfitAmount); // Full sale recognized
            Assert.Equal(ProfitType.Inhouse, record.ProfitType);
            Assert.Equal(SupplierCostSource.Estimated, record.SupplierCostSource);

            // Synced to booking
            var updatedVisa = await db.SalesVisaApplications.FirstOrDefaultAsync(x => x.Id == 100L);
            Assert.NotNull(updatedVisa);
            Assert.Equal(15.000m, updatedVisa.Profit);
            Assert.False(record.IsFinal);
        }

        [Fact]
        public async Task FinalizeOrUpdateProfitAsync_NonApprovedCostClosedWithExpectedCost_DoesNotCountFullSaleOrFinalize()
        {
            // Arrange
            using var db = CreateInMemoryDbContext();
            var fakeClient = new FakeAgentsApiClient
            {
                SupplierPaymentSummary = new BookingSupplierPaymentSummary("Visa", "101", 0m, new List<ApprovedSupplierPaymentItem>()) // Accounts responded with 0 approved payments
            };

            var user = new User
            {
                Id = 11,
                Name = "Salesman B",
                Email = "salesmanB@texas.com",
                Password = "hashed_secret_password",
                UserType = "Salesman",
                ProfitGenerated = 0m
            };
            db.Users.Add(user);

            var visa = new SalesVisaApplication
            {
                Id = 101,
                UserId = 11,
                ClientType = "Walk-in",
                DocumentNumber = "TXSVISA999915",
                PayableAmount = 50.000m,
                ExpectedSupplierCost = 5.000m,
                Profit = 45.000m,
                ProcessingStatus = "completed",
                IsDealClosed = true,
                IsInhouse = true // Even if flagged inhouse, ExpectedSupplierCost must not be discarded
            };
            db.SalesVisaApplications.Add(visa);
            await db.SaveChangesAsync(default);

            var service = new SalesmanProfitService(db, fakeClient, NullLogger<SalesmanProfitService>.Instance);

            // Act
            var record = await service.FinalizeOrUpdateProfitAsync("Visa", "101");

            // Assert
            Assert.NotNull(record);
            Assert.Equal(50.000m, record.PayableAmount);
            Assert.Equal(5.000m, record.FinalSupplierCost);
            Assert.Equal(45.000m, record.ProfitAmount);
            Assert.Equal(ProfitType.Normal, record.ProfitType);
            Assert.Equal(SupplierCostSource.Estimated, record.SupplierCostSource);
            Assert.Null(record.AccountsApprovedTotal);
            Assert.False(record.IsFinal);
        }

        [Fact]
        public async Task FinalizeOrUpdateProfitAsync_ZeroCostDealClosedWithoutAccountsPayment_AutoApprovesZeroCostAndFinalizes()
        {
            // Arrange
            using var db = CreateInMemoryDbContext();
            var fakeClient = new FakeAgentsApiClient
            {
                SupplierPaymentSummary = new BookingSupplierPaymentSummary("Other", "33", 0m, new List<ApprovedSupplierPaymentItem>()) // Accounts responded with 0 approved payments
            };

            var user = new User
            {
                Id = 14,
                Name = "SAHIRDHEEN",
                Email = "sahir@texas.com",
                Password = "hashed_secret_password",
                UserType = "Salesman",
                ProfitGenerated = 0m
            };
            db.Users.Add(user);

            var other = new OtherService
            {
                Id = 33,
                CreatedBy = 14,
                Prefix = "Ms",
                Name = "Kaneez Fatima",
                Supplier = "Inhouse",
                ServiceName = "Typing",
                PaymentMethod = "cash",
                DocumentNumber = "TXSOTHR016135",
                PayableAmount = 5.000m,
                ExpectedSupplierCost = 0.000m,
                Profit = 5.000m,
                ProcessingStatus = "pending",
                IsDealClosed = true,
                IsInhouse = true
            };
            db.OtherServices.Add(other);
            await db.SaveChangesAsync(default);

            var service = new SalesmanProfitService(db, fakeClient, NullLogger<SalesmanProfitService>.Instance);

            // Act
            var record = await service.FinalizeOrUpdateProfitAsync("Other", "33");

            // Assert
            Assert.NotNull(record);
            Assert.Equal(5.000m, record.PayableAmount);
            Assert.Equal(0.000m, record.FinalSupplierCost);
            Assert.Equal(5.000m, record.ProfitAmount);
            Assert.Equal(0.000m, record.AccountsApprovedTotal);
            Assert.Equal(SupplierCostSource.Approved, record.SupplierCostSource);
            Assert.True(record.IsFinal);

            // Act 2: Unlock deal -> Unfinalize reverts implicit 0.000 approved total
            other.IsDealClosed = false;
            await db.SaveChangesAsync(default);
            var unlocked = await service.UnfinalizeProfitAsync("Other", "33");

            Assert.NotNull(unlocked);
            Assert.False(unlocked.IsFinal);
            Assert.Null(unlocked.AccountsApprovedTotal);
            Assert.Equal(SupplierCostSource.Estimated, unlocked.SupplierCostSource);
        }

        [Fact]
        public async Task FinalizeOrUpdateProfitAsync_AccountsApiUnavailable_PreservesExistingApprovedTotal()
        {
            // Arrange
            using var db = CreateInMemoryDbContext();
            var fakeClient = new FakeAgentsApiClient
            {
                SupplierPaymentSummary = null // Simulates Accounts API timeout/failure
            };

            var user = new User
            {
                Id = 12,
                Name = "Salesman C",
                Email = "salesmanC@texas.com",
                Password = "hashed_secret_password",
                UserType = "Salesman",
                ProfitGenerated = 0m
            };
            db.Users.Add(user);

            var visa = new SalesVisaApplication
            {
                Id = 828,
                UserId = 12,
                ClientType = "Walk-in",
                DocumentNumber = "TXSVISA686305",
                PayableAmount = 25.000m,
                ExpectedSupplierCost = 17.000m,
                Profit = 8.000m,
                ProcessingStatus = "completed",
                IsDealClosed = true,
                IsInhouse = false
            };
            db.SalesVisaApplications.Add(visa);
            db.SalesmanProfitRecords.Add(new SalesmanProfitRecord
            {
                SalesmanId = 12,
                BookingType = "Visa",
                BookingId = 828,
                DocumentNumber = "TXSVISA686305",
                PayableAmount = 25.000m,
                FinalSupplierCost = 17.000m,
                ProfitAmount = 8.000m,
                AccountsApprovedTotal = 17.000m,
                SupplierCostSource = SupplierCostSource.Approved,
                IsFinal = true,
                BookingCreatedAt = DateTime.UtcNow
            });
            await db.SaveChangesAsync(default);

            var service = new SalesmanProfitService(db, fakeClient, NullLogger<SalesmanProfitService>.Instance);

            // Act
            var record = await service.FinalizeOrUpdateProfitAsync("Visa", "828");

            // Assert
            Assert.NotNull(record);
            Assert.Equal(17.000m, record.AccountsApprovedTotal);
            Assert.Equal(17.000m, record.FinalSupplierCost);
            Assert.Equal(8.000m, record.ProfitAmount);
            Assert.Equal(SupplierCostSource.Approved, record.SupplierCostSource);
            Assert.True(record.IsFinal);
        }

        [Fact]
        public async Task FinalizeOrUpdateProfitAsync_RejectionRecord_DoesNotDoubleCountRejectionFeeAdjustment()
        {
            // Arrange
            using var db = CreateInMemoryDbContext();
            var fakeClient = new FakeAgentsApiClient
            {
                SupplierPaymentSummary = new BookingSupplierPaymentSummary("Visa", "870", 0m, new List<ApprovedSupplierPaymentItem>())
            };

            var user = new User
            {
                Id = 8,
                Name = "SHARAFUDHEEN",
                Email = "sharaf@texas.com",
                Password = "hashed_secret_password",
                UserType = "Salesman",
                ProfitGenerated = 0m
            };
            db.Users.Add(user);

            var visa = new SalesVisaApplication
            {
                Id = 870,
                UserId = 8,
                ClientType = "Walk-in",
                DocumentNumber = "TXSVISA172350",
                PayableAmount = 18.000m,
                ExpectedSupplierCost = 5.000m,
                RejectionFee = 7.000m,
                Profit = 7.000m,
                ProcessingStatus = "rejected",
                IsDealClosed = false,
                IsInhouse = false
            };
            db.SalesVisaApplications.Add(visa);
            await db.SaveChangesAsync(default);

            var service = new SalesmanProfitService(db, fakeClient, NullLogger<SalesmanProfitService>.Instance);

            // Act 1: Record rejection profit (creates RejectionProfit audit adjustment row of 7.000)
            var rejected = await service.FinalizeRejectionProfitAsync("Visa", 870, 7.000m);
            Assert.NotNull(rejected);
            Assert.Equal(7.000m, rejected.ProfitAmount);

            // Act 2: Re-evaluate during backfill / reconciliation
            var updated = await service.FinalizeOrUpdateProfitAsync("Visa", "870");

            // Assert: Must remain 7.000, NOT 14.000
            Assert.NotNull(updated);
            Assert.Equal(7.000m, updated.ProfitAmount);
            Assert.True(updated.IsFinal);
        }

        [Fact]
        public async Task MonthlyAndPeriodFinalizedProfit_UsesClosedDateInsteadOfBookingDate()
        {
            using var db = CreateInMemoryDbContext();
            var fakeClient = new FakeAgentsApiClient();

            var novBookingDate = new DateTime(2026, 11, 20, 10, 0, 0, DateTimeKind.Utc);
            var decClosedDate = new DateTime(2026, 12, 5, 14, 30, 0, DateTimeKind.Utc);

            db.SalesmanProfitRecords.Add(new SalesmanProfitRecord
            {
                SalesmanId = 21,
                BookingType = "Visa",
                BookingId = 9901,
                DocumentNumber = "TXSVISA-NOV-DEC",
                PayableAmount = 100.000m,
                FinalSupplierCost = 80.000m,
                ProfitAmount = 20.000m,
                IsFinal = true,
                BookingCreatedAt = novBookingDate,
                FinalizedAt = decClosedDate,
                CreatedAt = novBookingDate,
                UpdatedAt = decClosedDate
            });
            await db.SaveChangesAsync(default);

            var service = new SalesmanProfitService(db, fakeClient, NullLogger<SalesmanProfitService>.Instance);

            var novProfit = await service.GetMonthlyProfitAsync(21, 2026, 11);
            var decProfit = await service.GetMonthlyProfitAsync(21, 2026, 12);

            var novRecords = (await service.GetSalesmanProfitRecordsAsync(21, new DateTime(2026, 11, 1), new DateTime(2026, 11, 30))).ToList();
            var decRecords = (await service.GetSalesmanProfitRecordsAsync(21, new DateTime(2026, 12, 1), new DateTime(2026, 12, 31))).ToList();

            Assert.Equal(0m, novProfit);
            Assert.Equal(20.000m, decProfit);
            Assert.Empty(novRecords);
            Assert.Single(decRecords);
        }

        [Fact]
        public async Task FinalizeOrUpdateProfitAsync_WithPurchaseAndPartialSalesReturns_UpdatesNetCostAndLossAccurately()
        {
            using var db = CreateInMemoryDbContext();

            // Example: 100 Payable, 90 Supplier Paid, 80 Purchase Return (Net Cost = 10), 70 Sales Return (Net Rev = 30) => Profit = 20
            decimal currentSalesReturnByDoc = 70.000m;
            var fakeClient = new FakeAgentsApiClient
            {
                SupplierPaymentSummary = new BookingSupplierPaymentSummary(
                    ServiceType: "Flight",
                    ExternalReference: "1201",
                    ApprovedTotal: 10.000m,
                    Payments: new List<ApprovedSupplierPaymentItem>
                    {
                        new(1, 90.000m, "TXSPAY-1201", "Airline ticket payment", "approved", DateTime.UtcNow)
                    }
                ),
                OnCheckSalesReturn = (_, refStr) =>
                    string.Equals(refStr, "TXSFLT001201", StringComparison.OrdinalIgnoreCase)
                        ? (true, currentSalesReturnByDoc, true, 80.000m)
                        : (false, null, false, null)
            };

            var user = new User
            {
                Id = 31,
                Name = "Salesman Returns",
                Email = "sales31@texas.com",
                Password = "hash",
                UserType = "Salesman",
                ProfitGenerated = 0m
            };
            db.Users.Add(user);

            db.FlightBookings.Add(new FlightBooking
            {
                Id = 1201,
                UserId = 31,
                DocumentNumber = "TXSFLT001201",
                FromLocation = "BAH",
                ToLocation = "DXB",
                PaymentMethod = "credit",
                PayableAmount = 100.000m,
                ExpectedSupplierCost = 90.000m,
                Profit = 10.000m,
                ProcessingStatus = "completed",
                IsDealClosed = true,
                IsInhouse = false,
                CreatedAt = DateTime.UtcNow
            });
            await db.SaveChangesAsync(default);

            var service = new SalesmanProfitService(db, fakeClient, NullLogger<SalesmanProfitService>.Instance);

            var first = await service.FinalizeOrUpdateProfitAsync("Flight", 1201);
            Assert.NotNull(first);
            Assert.Equal(10.000m, first.FinalSupplierCost);
            Assert.Equal(20.000m, first.ProfitAmount);
            Assert.Equal(20.000m, (await db.Users.FirstAsync(u => u.Id == 31)).ProfitGenerated);

            // Second partial sales return increases total SalesReturns from 70.000 to 95.000 => Profit = (100 - 10) - 95 = -5.000
            currentSalesReturnByDoc = 95.000m;
            var second = await service.FinalizeOrUpdateProfitAsync("Flight", 1201);
            Assert.NotNull(second);
            Assert.Equal(-5.000m, second.ProfitAmount);
            Assert.Equal(-5.000m, (await db.Users.FirstAsync(u => u.Id == 31)).ProfitGenerated);
            Assert.Single(await db.SalesmanProfitAdjustments.ToListAsync());
        }
    }
}
