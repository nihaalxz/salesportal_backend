using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.EntityFrameworkCore;
using TexasPortal.Application.Persistence;
using TexasPortal.Application.Sales.Queries;
using TexasPortal.Domain.Entities;
using TexasPortal.Domain.Enums;
using TexasPortal.Infrastructure.Persistence;
using Xunit;

namespace TexasPortal.UnitTests.Sales
{
    public class OperationalBookingFinancialsSummaryTests
    {
        private sealed class InMemoryDbFactory : ISalesPortalDbContextFactory
        {
            private readonly DbContextOptions<SalesPortalDbContext> _options;

            public InMemoryDbFactory(DbContextOptions<SalesPortalDbContext> options)
            {
                _options = options;
            }

            public ISalesPortalDbContext CreateDbContext() => new SalesPortalDbContext(_options);
        }

        [Fact]
        public async Task GetBookingFinancialsSummaryAsync_ExcludesRefundedCancellations_AlignsCarryoversAndOpenDeals_AndPreservesRevMinusCostEqualsProfit()
        {
            var options = new DbContextOptionsBuilder<SalesPortalDbContext>()
                .UseInMemoryDatabase($"OpFinSummary_{Guid.NewGuid():N}")
                .Options;

            await using var rawDb = new SalesPortalDbContext(options);
            ISalesPortalDbContext db = rawDb;
            var factory = new InMemoryDbFactory(options);

            // 1. Normal finalized booking created and finalized in Dec (Bahrain UTC+3: 2026-12-01 01:00 = 2026-11-30 22:00 UTC)
            var decUtc1 = new DateTime(2026, 11, 30, 22, 0, 0, DateTimeKind.Utc);
            db.FlightBookings.Add(new FlightBooking
            {
                Id = 1,
                UserId = 10,
                DocumentNumber = "TXSFLT000001",
                FromLocation = "BAH",
                ToLocation = "DXB",
                PaymentMethod = "cash",
                PayableAmount = 100.000m,
                ExpectedSupplierCost = 80.000m,
                Profit = 20.000m,
                ProcessingStatus = "completed",
                IsDealClosed = true,
                IsInhouse = false,
                CreatedAt = decUtc1
            });
            db.SalesmanProfitRecords.Add(new SalesmanProfitRecord
            {
                Id = 1,
                SalesmanId = 10,
                BookingType = "Flight",
                BookingId = 1,
                DocumentNumber = "TXSFLT000001",
                PayableAmount = 100.000m,
                FinalSupplierCost = 80.000m,
                AccountsApprovedTotal = 80.000m,
                ProfitAmount = 20.000m,
                ProfitType = ProfitType.Normal,
                IsFinal = true,
                BookingCreatedAt = decUtc1,
                FinalizedAt = decUtc1.AddHours(2),
                CreatedAt = decUtc1,
                UpdatedAt = decUtc1.AddHours(2)
            });

            // 2. Returned flight booking: 100 Payable, 90 paid - 80 PR = 10 net cost, 70 SR => Sales 30, Cost 10, Profit 20
            var decMid = new DateTime(2026, 12, 10, 12, 0, 0, DateTimeKind.Utc);
            db.FlightBookings.Add(new FlightBooking
            {
                Id = 2,
                UserId = 10,
                DocumentNumber = "TXSFLT000002",
                FromLocation = "BAH",
                ToLocation = "BOM",
                PaymentMethod = "cash",
                PayableAmount = 100.000m,
                ExpectedSupplierCost = 10.000m,
                Profit = 20.000m,
                ProcessingStatus = "completed",
                IsDealClosed = true,
                IsInhouse = false,
                CreatedAt = decMid
            });
            db.SalesmanProfitRecords.Add(new SalesmanProfitRecord
            {
                Id = 2,
                SalesmanId = 10,
                BookingType = "Flight",
                BookingId = 2,
                DocumentNumber = "TXSFLT000002",
                PayableAmount = 100.000m,
                FinalSupplierCost = 10.000m,
                AccountsApprovedTotal = 10.000m,
                ProfitAmount = 20.000m,
                ProfitType = ProfitType.Normal,
                IsFinal = true,
                BookingCreatedAt = decMid,
                FinalizedAt = decMid.AddHours(1),
                CreatedAt = decMid,
                UpdatedAt = decMid.AddHours(1)
            });
            db.SalesmanProfitAdjustments.Add(new SalesmanProfitAdjustment
            {
                Id = 1,
                SalesmanProfitRecordId = 2,
                SalesmanId = 10,
                BookingType = "Flight",
                BookingId = 2,
                DocumentNumber = "TXSFLT000002",
                AdjustmentType = SalesmanProfitAdjustmentType.SalesReturn,
                Amount = -70.000m,
                ReferenceType = "SalesReturn",
                ReferenceId = "TXSFLT000002",
                Description = "Sales Return refund of 70.000 BHD",
                IdempotencyKey = "SALES-RETURN-Flight-2",
                CreatedAt = decMid.AddHours(1)
            });

            // 3. Deal Cancelled Hotel booking (full 150 BHD refund, 0 cost, 0 fee) -> 0 sales, 0 cost, 0 profit
            db.HotelBookings.Add(new HotelBooking
            {
                Id = 3,
                UserId = 10,
                DocumentNumber = "TXSHOTL000003",
                GuestName = "Cancelled Guest",
                Country = "UAE",
                PaymentMethod = "wallet",
                PayableAmount = 150.000m,
                ExpectedSupplierCost = 0m,
                Profit = 0m,
                ProcessingStatus = "Deal Cancelled",
                IsDealClosed = true,
                IsInhouse = false,
                CreatedAt = decMid
            });
            db.SalesmanProfitRecords.Add(new SalesmanProfitRecord
            {
                Id = 3,
                SalesmanId = 10,
                BookingType = "Hotel",
                BookingId = 3,
                DocumentNumber = "TXSHOTL000003",
                PayableAmount = 150.000m,
                FinalSupplierCost = 0m,
                AccountsApprovedTotal = 0m,
                ProfitAmount = 0m,
                ProfitType = ProfitType.Rejection,
                IsFinal = true,
                BookingCreatedAt = decMid,
                FinalizedAt = decMid.AddHours(1),
                CreatedAt = decMid,
                UpdatedAt = decMid.AddHours(1)
            });

            // 4. Carryover Nov Visa finalized in Dec (Payable 20, Cost 5 => Profit 15; Sales & Cost MUST both appear in Dec!)
            var novDate = new DateTime(2026, 11, 20, 10, 0, 0, DateTimeKind.Utc);
            db.SalesmanProfitRecords.Add(new SalesmanProfitRecord
            {
                Id = 4,
                SalesmanId = 10,
                BookingType = "Visa",
                BookingId = 4,
                DocumentNumber = "TXSVISA000004",
                PayableAmount = 20.000m,
                FinalSupplierCost = 5.000m,
                AccountsApprovedTotal = 5.000m,
                ProfitAmount = 15.000m,
                ProfitType = ProfitType.Normal,
                IsFinal = true,
                BookingCreatedAt = novDate,
                FinalizedAt = decMid,
                CreatedAt = novDate,
                UpdatedAt = decMid
            });

            // 5. Rejected Visa in Dec (Payable 25, Cost 5, Fee 1 => 19 refunded; retained Sales = 6, Cost = 5, Profit = 1)
            db.SalesVisaApplications.Add(new SalesVisaApplication
            {
                Id = 5,
                UserId = 10,
                ClientType = "customer",
                DocumentNumber = "TXSVISA000005",
                PayableAmount = 25.000m,
                ExpectedSupplierCost = 5.000m,
                RejectionFee = 1.000m,
                Profit = 1.000m,
                ProcessingStatus = "rejected",
                IsDealClosed = false,
                IsInhouse = false,
                CreatedAt = decMid
            });
            db.SalesmanProfitRecords.Add(new SalesmanProfitRecord
            {
                Id = 5,
                SalesmanId = 10,
                BookingType = "Visa",
                BookingId = 5,
                DocumentNumber = "TXSVISA000005",
                PayableAmount = 25.000m,
                FinalSupplierCost = 5.000m,
                AccountsApprovedTotal = 5.000m,
                RejectionFee = 1.000m,
                ProfitAmount = 1.000m,
                ProfitType = ProfitType.Rejection,
                IsFinal = true,
                BookingCreatedAt = decMid,
                FinalizedAt = decMid.AddHours(2),
                CreatedAt = decMid,
                UpdatedAt = decMid.AddHours(2)
            });

            // 6. Open unfinalized VFS booking in Dec (Payable 50, ExpectedCost 30, EstProfit 20) -> only in Open Deals Est.
            db.VfsAppointments.Add(new VfsAppointment
            {
                Id = 6,
                CreatedBy = 10,
                ClientType = "customer",
                Prefix = "Mr",
                Name = "Open VFS",
                Supplier = "VFS Global",
                Country = "UK",
                VisaType = "Visit",
                PaymentMode = "cash",
                PayableAmount = 50.000m,
                ExpectedSupplierCost = 30.000m,
                Profit = 20.000m,
                ProcessingStatus = "pending",
                IsDealClosed = false,
                IsInhouse = false,
                CreatedAt = decMid
            });

            await db.SaveChangesAsync(CancellationToken.None);

            var service = new OperationsReadService(db, factory, null!, null!, null!);

            // Bahrain Dec 1 00:00 (2026-11-30 21:00Z) .. Dec 31 23:59:59.9999999 (2026-12-31 20:59:59.9999999Z)
            var decStartUtc = new DateTime(2026, 11, 30, 21, 0, 0, DateTimeKind.Utc);
            var decEndUtc = new DateTime(2026, 12, 31, 20, 59, 59, DateTimeKind.Utc).AddTicks(9999999);

            var result = await service.GetBookingFinancialsSummaryAsync(decStartUtc, decEndUtc, dealStatus: "all", salesmanId: null, CancellationToken.None);

            // Flights: (100 - 80 = 20) + (30 - 10 = 20) => Sales 130, Cost 90, FinalProfit 40
            var flights = result.ServiceBreakdown.Single(x => x.ServiceType == "Flight");
            Assert.Equal(2, flights.BookingCount);
            Assert.Equal(130.000m, flights.SalesAmount);
            Assert.Equal(90.000m, flights.CostAmount);
            Assert.Equal(40.000m, flights.FinalProfitAmount);

            // Hotels: Cancelled full refund => Sales 0, Cost 0, FinalProfit 0
            var hotels = result.ServiceBreakdown.Single(x => x.ServiceType == "Hotel");
            Assert.Equal(1, hotels.BookingCount);
            Assert.Equal(0m, hotels.SalesAmount);
            Assert.Equal(0m, hotels.CostAmount);
            Assert.Equal(0m, hotels.FinalProfitAmount);

            // Visas: Carryover (20 / 5 / 15) + Rejected (6 / 5 / 1) => Sales 26, Cost 10, FinalProfit 16
            var visas = result.ServiceBreakdown.Single(x => x.ServiceType == "Visa");
            Assert.Equal(2, visas.BookingCount);
            Assert.Equal(26.000m, visas.SalesAmount);
            Assert.Equal(10.000m, visas.CostAmount);
            Assert.Equal(16.000m, visas.FinalProfitAmount);

            // VFS: Open deal excluded from Sales/Cost/FinalProfit, captured in Open Est (ProfitAmount - FinalProfitAmount = 20)
            var vfs = result.ServiceBreakdown.Single(x => x.ServiceType == "VFS");
            Assert.Equal(0, vfs.BookingCount);
            Assert.Equal(0m, vfs.SalesAmount);
            Assert.Equal(0m, vfs.CostAmount);
            Assert.Equal(0m, vfs.FinalProfitAmount);
            Assert.Equal(20.000m, vfs.ProfitAmount - vfs.FinalProfitAmount);

            // Grand identity: TotalSalesValue - TotalSupplierCost == TotalFinalProfit (156 - 100 == 56)
            Assert.Equal(156.000m, result.TotalSalesValue);
            Assert.Equal(100.000m, result.TotalSupplierCost);
            Assert.Equal(56.000m, result.TotalFinalProfit);
            Assert.Equal(result.TotalSalesValue - result.TotalSupplierCost, result.TotalFinalProfit);
            Assert.Equal(20.000m, result.TotalEstimatedProfit);
        }
    }
}
