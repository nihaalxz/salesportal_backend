using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.EntityFrameworkCore;
using TexasPortal.Application.Common.Interfaces;
using TexasPortal.Application.Persistence;
using TexasPortal.Application.Sales.Queries;
using TexasPortal.Domain.Entities;
using TexasPortal.Infrastructure.Persistence;
using Xunit;

namespace TexasPortal.UnitTests.Sales
{
    public class SalesOwnershipSecurityTests
    {
        private ISalesPortalDbContext CreateInMemoryDbContext()
        {
            var options = new DbContextOptionsBuilder<SalesPortalDbContext>()
                .UseInMemoryDatabase(databaseName: Guid.NewGuid().ToString())
                .Options;
            return new SalesPortalDbContext(options);
        }

        private class FakeAgentsApiClient : IAgentsApiClient
        {
            public Task<List<TexasPortal.Contracts.Sales.Heads.HeadLookupResponse>> GetAgentsAsync(long salesmanId, string? search, int limit, CancellationToken ct) => Task.FromResult(new List<TexasPortal.Contracts.Sales.Heads.HeadLookupResponse>());
            public Task<TexasPortal.Contracts.Sales.Heads.HeadLookupResponse?> GetAgentByIdAsync(long agentId, CancellationToken ct) => Task.FromResult<TexasPortal.Contracts.Sales.Heads.HeadLookupResponse?>(null);
            public Task<List<TexasPortal.Contracts.Sales.Receipts.BankResponse>> GetBanksAsync(CancellationToken ct) => Task.FromResult(new List<TexasPortal.Contracts.Sales.Receipts.BankResponse>());
            public Task<List<TexasPortal.Contracts.Sales.Receipts.SupplierResponse>> GetSuppliersAsync(CancellationToken ct) => Task.FromResult(new List<TexasPortal.Contracts.Sales.Receipts.SupplierResponse>());
            public Task<List<TexasPortal.Contracts.Sales.Bookings.VisaCountryMasterResponse>> GetVisaCountriesAsync(CancellationToken ct = default) => Task.FromResult(new List<TexasPortal.Contracts.Sales.Bookings.VisaCountryMasterResponse>());
            public Task<List<TexasPortal.Contracts.Sales.Bookings.VisaPackageMasterResponse>> GetVisaPackagesAsync(long? countryId = null, CancellationToken ct = default) => Task.FromResult(new List<TexasPortal.Contracts.Sales.Bookings.VisaPackageMasterResponse>());
            public Task CreditAgentWalletAsync(long agentId, decimal amount, string description, CancellationToken ct) => Task.CompletedTask;
            public Task DebitAgentWalletAsync(long agentId, decimal amount, string description, CancellationToken ct) => Task.CompletedTask;
            public Task<TexasPortal.Contracts.Common.PagedResponse<TexasPortal.Contracts.Sales.Heads.HeadLedgerEntryResponse>> GetAgentLedgerAsync(long agentId, int page, int pageSize, CancellationToken ct) => throw new NotImplementedException();
            public Task CreateGovtSupplierPaymentAsync(long supplierId, decimal amount, string? referenceNumber, string? externalReference, string? serviceType, string? description, long? createdByUserId = null, CancellationToken ct = default) => Task.CompletedTask;
            public Task SyncGovtSupplierPaymentsAsync(string externalReference, string serviceType, long? createdByUserId, List<GovtFeeSyncItem> fees, CancellationToken ct = default) => Task.CompletedTask;
            public Task<string?> GetBookingApproverAsync(string serviceType, string bookingId, string? docNumber = null, CancellationToken ct = default) => Task.FromResult<string?>(null);
            public Task<BookingSupplierPaymentSummary?> GetBookingSupplierPaymentsAsync(string serviceType, string externalReference, CancellationToken ct = default) => Task.FromResult<BookingSupplierPaymentSummary?>(null);
            public Task<(bool HasReturn, decimal? ReturnAmount, bool HasPurchaseReturn, decimal? PurchaseReturnAmount)> CheckSalesReturnAsync(string serviceType, string searchRef, CancellationToken ct = default) => Task.FromResult((false, (decimal?)null, false, (decimal?)null));
        }

        private class FakeOperationalAssignmentClient : IOperationalAssignmentClient
        {
            public Task<IReadOnlyDictionary<long, OperationalAssignmentSummary>> GetActiveAssignmentsAsync(
                string entityType, IEnumerable<long> entityIds, CancellationToken ct = default)
            {
                return Task.FromResult<IReadOnlyDictionary<long, OperationalAssignmentSummary>>(new Dictionary<long, OperationalAssignmentSummary>());
            }
        }

        private class FakeSupplierCostReconciliationService : TexasPortal.Application.Sales.Services.ISupplierCostReconciliationService
        {
            public Task<TexasPortal.Application.Sales.Services.SupplierCostReconciliationResult> ReconcileVisaFeesAsync(
                long visaApplicationId, List<TexasPortal.Application.Sales.Services.ReconciledFeeItem> localFees, CancellationToken ct = default)
            {
                return Task.FromResult(new TexasPortal.Application.Sales.Services.SupplierCostReconciliationResult("Visa", "REF", 0m, 0m, new List<TexasPortal.Application.Sales.Services.ReconciledFeeItem>()));
            }

            public Task<TexasPortal.Application.Sales.Services.SupplierCostReconciliationResult> ReconcileVfsFeesAsync(
                long vfsAppointmentId, List<TexasPortal.Application.Sales.Services.ReconciledFeeItem> localFees, CancellationToken ct = default)
            {
                return Task.FromResult(new TexasPortal.Application.Sales.Services.SupplierCostReconciliationResult("Vfs", "REF", 0m, 0m, new List<TexasPortal.Application.Sales.Services.ReconciledFeeItem>()));
            }

            public Task<TexasPortal.Application.Sales.Services.SupplierCostReconciliationResult> ReconcileHolidayFeesAsync(
                long holidayPackageId, List<TexasPortal.Application.Sales.Services.ReconciledFeeItem> localFees, CancellationToken ct = default)
            {
                return Task.FromResult(new TexasPortal.Application.Sales.Services.SupplierCostReconciliationResult("Holiday", "REF", 0m, 0m, new List<TexasPortal.Application.Sales.Services.ReconciledFeeItem>()));
            }
        }

        [Fact]
        public async Task SalesmanCannotAccessOtherSalesmanFlightBooking()
        {
            var db = CreateInMemoryDbContext();
            var service = new SalesReadService(db, new FakeAgentsApiClient(), new FakeOperationalAssignmentClient(), null!, new FakeSupplierCostReconciliationService());

            db.FlightBookings.Add(new FlightBooking
            {
                Id = 101,
                DocumentNumber = "FLI-00101",
                UserId = 200,
                ClientType = "customer",
                PaymentStatus = "paid",
                ProcessingStatus = "pending",
                FromLocation = "BAH",
                ToLocation = "DXB",
                PaymentMethod = "cash"
            });
            await db.SaveChangesAsync(CancellationToken.None);

            var resultById = await service.GetFlightBookingByIdAsync(userId: 100, idOrDoc: "101");
            var resultByDoc = await service.GetFlightBookingByIdAsync(userId: 100, idOrDoc: "FLI-00101");

            Assert.Null(resultById);
            Assert.Null(resultByDoc);

            var ownerResult = await service.GetFlightBookingByIdAsync(userId: 200, idOrDoc: "101");
            Assert.NotNull(ownerResult);
            Assert.Equal("FLI-00101", ownerResult.DocumentNumber);
        }

        [Fact]
        public async Task SalesmanCannotAccessOtherSalesmanVisaBooking()
        {
            var db = CreateInMemoryDbContext();
            var service = new SalesReadService(db, new FakeAgentsApiClient(), new FakeOperationalAssignmentClient(), null!, new FakeSupplierCostReconciliationService());

            db.SalesVisaApplications.Add(new SalesVisaApplication
            {
                Id = 202,
                DocumentNumber = "VISA-00202",
                UserId = 200,
                ClientType = "customer",
                PaymentStatus = "paid",
                ProcessingStatus = "pending",
                CountryId = 1,
                VisaPackId = 1,
                VisaPackName = "Tourist Visa"
            });
            await db.SaveChangesAsync(CancellationToken.None);

            var accessDenied = await service.GetVisaApplicationByIdAsync(userId: 100, idOrDoc: "202");
            Assert.Null(accessDenied);

            var ownerAccess = await service.GetVisaApplicationByIdAsync(userId: 200, idOrDoc: "202");
            Assert.NotNull(ownerAccess);
            Assert.Equal("VISA-00202", ownerAccess.DocumentNumber);
        }

        [Fact]
        public async Task SalesmanCannotAccessOtherSalesmanHotelBooking()
        {
            var db = CreateInMemoryDbContext();
            var service = new SalesReadService(db, new FakeAgentsApiClient(), new FakeOperationalAssignmentClient(), null!, new FakeSupplierCostReconciliationService());

            db.HotelBookings.Add(new HotelBooking
            {
                Id = 303,
                DocumentNumber = "HOT-00303",
                UserId = 200,
                ClientType = "customer",
                PaymentStatus = "paid",
                ProcessingStatus = "pending",
                Country = "Bahrain",
                GuestName = "John Doe",
                PaymentMethod = "cash"
            });
            await db.SaveChangesAsync(CancellationToken.None);

            var accessDenied = await service.GetHotelBookingByIdAsync(userId: 100, idOrDoc: "303");
            Assert.Null(accessDenied);

            var ownerAccess = await service.GetHotelBookingByIdAsync(userId: 200, idOrDoc: "303");
            Assert.NotNull(ownerAccess);
            Assert.Equal("HOT-00303", ownerAccess.DocumentNumber);
        }

        [Fact]
        public async Task SalesmanCannotAccessOtherSalesmanVfsAppointment()
        {
            var db = CreateInMemoryDbContext();
            var service = new SalesReadService(db, new FakeAgentsApiClient(), new FakeOperationalAssignmentClient(), null!, new FakeSupplierCostReconciliationService());

            db.VfsAppointments.Add(new VfsAppointment
            {
                Id = 404,
                DocumentNumber = "VFS-00404",
                CreatedBy = 200,
                ClientType = "customer",
                PaymentStatus = "paid",
                ProcessingStatus = "pending",
                Country = "United Kingdom",
                Name = "Jane Doe",
                PaymentMode = "cash",
                Prefix = "Ms.",
                Supplier = "VFS Global",
                VisaType = "Standard Tourist"
            });
            await db.SaveChangesAsync(CancellationToken.None);

            var accessDenied = await service.GetVfsAppointmentByIdAsync(userId: 100, idOrDoc: "404");
            Assert.Null(accessDenied);

            var ownerAccess = await service.GetVfsAppointmentByIdAsync(userId: 200, idOrDoc: "404");
            Assert.NotNull(ownerAccess);
            Assert.Equal("VFS-00404", ownerAccess.DocumentNumber);
        }

        [Fact]
        public async Task SalesmanCannotAccessOtherSalesmanHolidayPackage()
        {
            var db = CreateInMemoryDbContext();
            var service = new SalesReadService(db, new FakeAgentsApiClient(), new FakeOperationalAssignmentClient(), null!, new FakeSupplierCostReconciliationService());

            db.HolidayPackages.Add(new HolidayPackage
            {
                Id = 505,
                DocumentNumber = "PKG-00505",
                CreatedBy = 200,
                ClientType = "customer",
                PaymentStatus = "paid",
                ProcessingStatus = "pending",
                Country = "Georgia",
                PassengerName = "Alice Doe",
                PaymentMode = "cash",
                Prefix = "Mrs.",
                Supplier = "Texas Travel"
            });
            await db.SaveChangesAsync(CancellationToken.None);

            var accessDenied = await service.GetHolidayPackageByIdAsync(userId: 100, idOrDoc: "505");
            Assert.Null(accessDenied);

            var ownerAccess = await service.GetHolidayPackageByIdAsync(userId: 200, idOrDoc: "505");
            Assert.NotNull(ownerAccess);
            Assert.Equal("PKG-00505", ownerAccess.DocumentNumber);
        }

        [Fact]
        public async Task SalesmanCannotAccessOtherSalesmanTransportation()
        {
            var db = CreateInMemoryDbContext();
            var service = new SalesReadService(db, new FakeAgentsApiClient(), new FakeOperationalAssignmentClient(), null!, new FakeSupplierCostReconciliationService());

            db.Transportations.Add(new Transportation
            {
                Id = 606,
                DocumentNumber = "TRN-00606",
                CreatedBy = 200,
                ClientType = "customer",
                PaymentStatus = "paid",
                ProcessingStatus = "pending",
                Name = "Bob Doe",
                PaymentMethod = "cash",
                Prefix = "Mr.",
                Supplier = "Texas Fleet",
                Pickup = "Airport",
                Drop = "Hotel"
            });
            await db.SaveChangesAsync(CancellationToken.None);

            var accessDenied = await service.GetTransportationByIdAsync(userId: 100, idOrDoc: "606");
            Assert.Null(accessDenied);

            var ownerAccess = await service.GetTransportationByIdAsync(userId: 200, idOrDoc: "606");
            Assert.NotNull(ownerAccess);
            Assert.Equal("TRN-00606", ownerAccess.DocumentNumber);
        }

        [Fact]
        public async Task SalesmanCannotAccessOtherSalesmanOtherService()
        {
            var db = CreateInMemoryDbContext();
            var service = new SalesReadService(db, new FakeAgentsApiClient(), new FakeOperationalAssignmentClient(), null!, new FakeSupplierCostReconciliationService());

            db.OtherServices.Add(new OtherService
            {
                Id = 707,
                DocumentNumber = "OTH-00707",
                CreatedBy = 200,
                ClientType = "customer",
                PaymentStatus = "paid",
                ProcessingStatus = "pending",
                PaymentMethod = "cash",
                ServiceName = "Document Translation",
                Prefix = "Mr.",
                Name = "David Doe"
            });
            await db.SaveChangesAsync(CancellationToken.None);

            var accessDenied = await service.GetOtherServiceByIdAsync(userId: 100, idOrDoc: "707");
            Assert.Null(accessDenied);

            var ownerAccess = await service.GetOtherServiceByIdAsync(userId: 200, idOrDoc: "707");
            Assert.NotNull(ownerAccess);
            Assert.Equal("OTH-00707", ownerAccess.DocumentNumber);
        }

        [Fact]
        public async Task SalesmanCannotAccessOtherSalesmanReceipt()
        {
            var db = CreateInMemoryDbContext();
            var service = new SalesReadService(db, new FakeAgentsApiClient(), new FakeOperationalAssignmentClient(), null!, new FakeSupplierCostReconciliationService());

            db.Receipts.Add(new Receipt
            {
                Id = 808,
                ReceiptId = "RCP-00808",
                CreatedBy = 200,
                Status = "approved",
                PaymentMode = "cash",
                Service = "Flight Booking",
                Narration = "Settlement"
            });
            await db.SaveChangesAsync(CancellationToken.None);

            var accessDenied = await service.GetReceiptByIdAsync(userId: 100, idOrDoc: "808");
            Assert.Null(accessDenied);

            var ownerAccess = await service.GetReceiptByIdAsync(userId: 200, idOrDoc: "808");
            Assert.NotNull(ownerAccess);
            Assert.Equal("RCP-00808", ownerAccess.ReceiptId);
        }

        [Fact]
        public async Task GetAllBookings_AggregatesAllSevenServices_EnforcesOwnershipSoftDeleteAndFilters()
        {
            var db = CreateInMemoryDbContext();
            var service = new SalesReadService(db, new FakeAgentsApiClient(), new FakeOperationalAssignmentClient(), null!, new FakeSupplierCostReconciliationService());
            var now = DateTime.UtcNow;

            db.FlightBookings.Add(new FlightBooking
            {
                Id = 1, DocumentNumber = "TXSFLT001", UserId = 200, ClientType = "customer",
                PaymentStatus = "paid", ProcessingStatus = "confirmed", FromLocation = "BAH", ToLocation = "DXB",
                PaymentMethod = "cash", PayableAmount = 120m, CreatedAt = now.AddMinutes(-7)
            });
            db.FlightBookings.Add(new FlightBooking
            {
                Id = 2, DocumentNumber = "TXSFLT-OTHER", UserId = 999, ClientType = "customer",
                PaymentStatus = "paid", ProcessingStatus = "confirmed", FromLocation = "BAH", ToLocation = "LON",
                PaymentMethod = "cash", PayableAmount = 999m, CreatedAt = now
            });
            db.HotelBookings.Add(new HotelBooking
            {
                Id = 3, DocumentNumber = "TXSHOTL001", UserId = 200, ClientType = "customer",
                PaymentStatus = "pending", ProcessingStatus = "pending", Country = "UAE", HotelName = "Hilton",
                GuestName = "Omar", Days = 3, CheckInDate = now.AddDays(5), PaymentMethod = "cash", PayableAmount = 220m, CreatedAt = now.AddMinutes(-6)
            });
            db.SalesVisaApplications.Add(new SalesVisaApplication
            {
                Id = 4, DocumentNumber = "TXSVISA001", UserId = 200, ClientType = "customer",
                PaymentStatus = "paid", ProcessingStatus = "processing", CountryId = 1, VisaPackId = 1,
                VisaPackName = "Schengen Tourist", PayableAmount = 95m, CreatedAt = now.AddMinutes(-5)
            });
            db.VfsAppointments.Add(new VfsAppointment
            {
                Id = 5, DocumentNumber = "TXSVFS001", CreatedBy = 200, ClientType = "customer",
                PaymentStatus = "paid", ProcessingStatus = "confirmed", Country = "UK", Name = "Jane Doe",
                PaymentMode = "cash", Prefix = "Ms.", Supplier = "VFS", VisaType = "Visit", PayableAmount = 60m, CreatedAt = now.AddMinutes(-4)
            });
            db.VfsAppointments.Add(new VfsAppointment
            {
                Id = 6, DocumentNumber = "TXSVFS-DELETED", CreatedBy = 200, DeletedAt = now, ClientType = "customer",
                PaymentStatus = "paid", ProcessingStatus = "confirmed", Country = "UK", Name = "Deleted User",
                PaymentMode = "cash", Prefix = "Ms.", Supplier = "VFS", VisaType = "Visit", PayableAmount = 60m, CreatedAt = now
            });
            db.HolidayPackages.Add(new HolidayPackage
            {
                Id = 7, DocumentNumber = "TXSHOL001", CreatedBy = 200, ClientType = "customer",
                PaymentStatus = "paid", ProcessingStatus = "success", Country = "Georgia", PassengerName = "Alice",
                Days = 5, PaymentMode = "cash", Prefix = "Mrs.", Supplier = "Texas Travel", PayableAmount = 350m, CreatedAt = now.AddMinutes(-3)
            });
            db.Transportations.Add(new Transportation
            {
                Id = 8, DocumentNumber = "TXSTRANS001", CreatedBy = 200, ClientType = "customer",
                PaymentStatus = "paid", ProcessingStatus = "confirmed", Name = "Bob", PaymentMethod = "cash",
                Prefix = "Mr.", Supplier = "Texas Fleet", Pickup = "Airport", Drop = "Downtown", PayableAmount = 40m, CreatedAt = now.AddMinutes(-2)
            });
            db.OtherServices.Add(new OtherService
            {
                Id = 9, DocumentNumber = "TXSOTHR001", CreatedBy = 200, ClientType = "customer",
                PaymentStatus = "paid", ProcessingStatus = "confirmed", PaymentMethod = "cash",
                ServiceName = "Insurance", Prefix = "Mr.", Name = "David", PayableAmount = 15m, CreatedAt = now.AddMinutes(-1)
            });

            await db.SaveChangesAsync(CancellationToken.None);

            // All 7 owned & non-deleted services returned sorted descending by CreatedAt
            var page1 = await service.GetAllBookingsAsync(200, new AllBookingsListQuery(Page: 1, PageSize: 4));
            Assert.Equal(7, page1.TotalCount);
            Assert.NotNull(page1.ServiceCounts);
            Assert.Equal(7, page1.ServiceCounts!["all"]);
            Assert.Equal(1, page1.ServiceCounts["flights"]);
            Assert.Equal(1, page1.ServiceCounts["hotels"]);
            Assert.Equal(1, page1.ServiceCounts["visas"]);
            Assert.Equal(1, page1.ServiceCounts["vfs"]);
            Assert.Equal(1, page1.ServiceCounts["holidays"]);
            Assert.Equal(1, page1.ServiceCounts["transport"]);
            Assert.Equal(1, page1.ServiceCounts["other-services"]);
            Assert.Equal(4, page1.Items.Count);
            Assert.Equal(new[] { "TXSOTHR001", "TXSTRANS001", "TXSHOL001", "TXSVFS001" }, page1.Items.Select(x => x.DocumentNumber).ToArray());

            var page2 = await service.GetAllBookingsAsync(200, new AllBookingsListQuery(Page: 2, PageSize: 4));
            Assert.Equal(7, page2.TotalCount);
            Assert.Equal(new[] { "TXSVISA001", "TXSHOTL001", "TXSFLT001" }, page2.Items.Select(x => x.DocumentNumber).ToArray());

            // ServiceType filter still preserves full per-service counts under active filters
            var hotelsOnly = await service.GetAllBookingsAsync(200, new AllBookingsListQuery(Page: 1, PageSize: 10, ServiceType: "hotels"));
            var hotel = Assert.Single(hotelsOnly.Items);
            Assert.Equal("TXSHOTL001", hotel.DocumentNumber);
            Assert.Equal("hotels", hotel.ServiceType);
            Assert.NotNull(hotelsOnly.ServiceCounts);
            Assert.Equal(7, hotelsOnly.ServiceCounts!["all"]);
            Assert.Equal(1, hotelsOnly.ServiceCounts["hotels"]);

            // SearchTerm filter across services
            var searchRes = await service.GetAllBookingsAsync(200, new AllBookingsListQuery(Page: 1, PageSize: 10, SearchTerm: "Georgia"));
            var hol = Assert.Single(searchRes.Items);
            Assert.Equal("TXSHOL001", hol.DocumentNumber);
        }

        [Fact]
        public async Task GetOtherServiceById_ReturnsOrderedDocuments_WhenOwned()
        {
            var db = CreateInMemoryDbContext();
            var service = new SalesReadService(db, new FakeAgentsApiClient(), new FakeOperationalAssignmentClient(), null!, new FakeSupplierCostReconciliationService());
            var now = DateTime.UtcNow;

            db.OtherServices.Add(new OtherService
            {
                Id = 50,
                DocumentNumber = "TXSOTHR050",
                CreatedBy = 200,
                ClientType = "customer",
                ServiceName = "Travel Package Addons",
                PaymentMethod = "cash",
                PaymentStatus = "paid",
                ProcessingStatus = "pending",
                PayableAmount = 100m,
                CreatedAt = now
            });
            db.OtherServiceDocuments.AddRange(
                new OtherServiceDocument
                {
                    Id = 1,
                    OtherServiceId = 50,
                    DocumentType = "NOC",
                    FileName = "noc.pdf",
                    DocumentPath = "/uploads/other_service_documents/noc.pdf",
                    ContentType = "application/pdf",
                    FileSizeBytes = 2048,
                    UploadedBy = 200,
                    CreatedAt = now.AddMinutes(1)
                },
                new OtherServiceDocument
                {
                    Id = 2,
                    OtherServiceId = 50,
                    DocumentType = "Dummy Ticket",
                    FileName = "dummy-ticket.pdf",
                    DocumentPath = "/uploads/other_service_documents/dummy.pdf",
                    ContentType = "application/pdf",
                    FileSizeBytes = 1024,
                    UploadedBy = 200,
                    CreatedAt = now
                }
            );
            await db.SaveChangesAsync(CancellationToken.None);

            var detail = await service.GetOtherServiceByIdAsync(200, "50");
            Assert.NotNull(detail);
            Assert.Equal(2, detail!.Documents.Count);
            Assert.Equal(new[] { "Dummy Ticket", "NOC" }, detail.Documents.Select(d => d.DocumentType).ToArray());
            Assert.Equal("dummy-ticket.pdf", detail.Documents[0].FileName);

            var otherUserDetail = await service.GetOtherServiceByIdAsync(999, "50");
            Assert.Null(otherUserDetail);
        }

        [Fact]
        public async Task GetReceiptsAsync_FiltersByHeadIdAndAgentId()
        {
            var db = CreateInMemoryDbContext();
            var service = new SalesReadService(db, new FakeAgentsApiClient(), new FakeOperationalAssignmentClient(), null!, new FakeSupplierCostReconciliationService());
            var now = DateTime.UtcNow;

            db.Heads.AddRange(
                new Head { Id = 11, CreatedBy = 200, FirstName = "Ali", LastName = "Khan", Email = "ali@test.com", MobileNo = "123", Nationality = "BH", Address = "Manama", Status = "active" },
                new Head { Id = 12, CreatedBy = 200, FirstName = "Sara", LastName = "Noor", Email = "sara@test.com", MobileNo = "456", Nationality = "BH", Address = "Manama", Status = "active" }
            );
            db.Receipts.AddRange(
                new Receipt { Id = 1, CreatedBy = 200, ReceiptId = "R-1", DocumentNumber = "TXSRCPT1", HeadId = 11, PaymentMode = "cash", Service = "visas", Amount = 50m, Narration = "Payment 1", Status = "success", CreatedAt = now.AddMinutes(-2) },
                new Receipt { Id = 2, CreatedBy = 200, ReceiptId = "R-2", DocumentNumber = "TXSRCPT2", HeadId = 12, PaymentMode = "cash", Service = "visas", Amount = 75m, Narration = "Payment 2", Status = "success", CreatedAt = now.AddMinutes(-1) },
                new Receipt { Id = 3, CreatedBy = 200, ReceiptId = "R-3", DocumentNumber = "TXSRCPT3", AgentId = 88, PaymentMode = "online", Service = "flights", Amount = 120m, Narration = "Payment 3", Status = "success", CreatedAt = now }
            );
            await db.SaveChangesAsync(CancellationToken.None);

            var byHead = await service.GetReceiptsAsync(200, new ReceiptsListQuery(Page: 1, PageSize: 10, HeadId: 11));
            var headMatch = Assert.Single(byHead.Items);
            Assert.Equal("TXSRCPT1", headMatch.DocumentNumber);

            var byAgent = await service.GetReceiptsAsync(200, new ReceiptsListQuery(Page: 1, PageSize: 10, AgentId: 88));
            var agentMatch = Assert.Single(byAgent.Items);
            Assert.Equal("TXSRCPT3", agentMatch.DocumentNumber);
        }
    }
}
