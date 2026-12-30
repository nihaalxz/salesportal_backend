using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Http.Json;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
using TexasPortal.Application.Sales.Queries;
using TexasPortal.Application.Sales.Visas;
using TexasPortal.Contracts.Common;
using TexasPortal.Contracts.Sales.Bookings;
using TexasPortal.Contracts.Sales.Heads;
using TexasPortal.Contracts.Sales.Receipts;
using TexasPortal.Contracts.Sales.Visas;
using TexasPortal.Domain.Entities;
using TexasPortal.Infrastructure;
using TexasPortal.Infrastructure.Persistence;
using TexasPortal.Infrastructure.Services;

namespace TexasPortal.UnitTests.Sales;

public sealed class VisaSelfServiceTests
{
    private sealed class StubOpsClient : IOperationalVisaStatusClient
    {
        public int SingleCallCount { get; private set; }
        public int BatchCallCount { get; private set; }
        public Func<long, OperationsProjectionLookupResult>? OnSingle { get; set; }
        public Func<IReadOnlyCollection<long>, OperationsBatchLookupResult>? OnBatch { get; set; }

        public Task<OperationsProjectionLookupResult> GetVisaStatusProjectionAsync(long applicationId, CancellationToken ct = default)
        {
            SingleCallCount++;
            if (OnSingle != null) return Task.FromResult(OnSingle(applicationId));
            return Task.FromResult(new OperationsProjectionLookupResult(false, null));
        }

        public Task<OperationsBatchLookupResult> GetVisaStatusBatchAsync(IReadOnlyCollection<long> applicationIds, CancellationToken ct = default)
        {
            BatchCallCount++;
            if (OnBatch != null) return Task.FromResult(OnBatch(applicationIds));
            return Task.FromResult(new OperationsBatchLookupResult(false, new Dictionary<long, OperationsVisaStatusBatchDto>()));
        }
    }

    private sealed class StubAgentsApiClient : IAgentsApiClient
    {
        public Task<List<VisaCountryMasterResponse>> GetVisaCountriesAsync(CancellationToken ct = default) =>
            Task.FromResult(new List<VisaCountryMasterResponse>
            {
                new(1, "Bahrain", "BH", true, 1, false),
                new(2, "United Arab Emirates", "AE", true, 1, false)
            });

        public Task<List<HeadLookupResponse>> GetAgentsAsync(long salesmanId, string? search, int limit, CancellationToken ct) => Task.FromResult(new List<HeadLookupResponse>());
        public Task<HeadLookupResponse?> GetAgentByIdAsync(long agentId, CancellationToken ct) => Task.FromResult<HeadLookupResponse?>(null);
        public Task<List<BankResponse>> GetBanksAsync(CancellationToken ct) => Task.FromResult(new List<BankResponse>());
        public Task<List<SupplierResponse>> GetSuppliersAsync(CancellationToken ct) => Task.FromResult(new List<SupplierResponse>());
        public Task<List<VisaPackageMasterResponse>> GetVisaPackagesAsync(long? countryId = null, CancellationToken ct = default) => Task.FromResult(new List<VisaPackageMasterResponse>());
        public Task CreditAgentWalletAsync(long agentId, decimal amount, string description, CancellationToken ct) => Task.CompletedTask;
        public Task DebitAgentWalletAsync(long agentId, decimal amount, string description, CancellationToken ct) => Task.CompletedTask;
        public Task<PagedResponse<HeadLedgerEntryResponse>> GetAgentLedgerAsync(long agentId, int page, int pageSize, CancellationToken ct) => throw new NotImplementedException();
        public Task CreateGovtSupplierPaymentAsync(long supplierId, decimal amount, string? referenceNumber, string? externalReference, string? serviceType, string? description, long? createdByUserId = null, CancellationToken ct = default) => Task.CompletedTask;
        public Task SyncGovtSupplierPaymentsAsync(string externalReference, string serviceType, long? createdByUserId, List<GovtFeeSyncItem> fees, CancellationToken ct = default) => Task.CompletedTask;
        public Task<string?> GetBookingApproverAsync(string serviceType, string bookingId, string? docNumber = null, CancellationToken ct = default) => Task.FromResult<string?>(null);
        public Task<BookingSupplierPaymentSummary?> GetBookingSupplierPaymentsAsync(string serviceType, string externalReference, CancellationToken ct = default) => Task.FromResult<BookingSupplierPaymentSummary?>(null);
        public Task<(bool HasReturn, decimal? ReturnAmount, bool HasPurchaseReturn, decimal? PurchaseReturnAmount)> CheckSalesReturnAsync(string serviceType, string searchRef, CancellationToken ct = default) => Task.FromResult((false, (decimal?)null, false, (decimal?)null));
    }

    private static (SalesPortalDbContext WriteDb, SalesVisaReadOnlyDbContext ReadDb) CreateDbs()
    {
        var dbName = Guid.NewGuid().ToString();
        var writeOpts = new DbContextOptionsBuilder<SalesPortalDbContext>()
            .UseInMemoryDatabase(dbName)
            .Options;
        var readOpts = new DbContextOptionsBuilder<SalesVisaReadOnlyDbContext>()
            .UseInMemoryDatabase(dbName)
            .Options;
        return (new SalesPortalDbContext(writeOpts), new SalesVisaReadOnlyDbContext(readOpts));
    }

    private static async Task<SalesVisaApplication> SeedVisaAsync(
        SalesPortalDbContext db,
        long id,
        long ownerUserId,
        string processingStatus = "processing",
        string paymentStatus = "paid",
        string? approvalNote = "INTERNAL_PRIVATE_NOTE",
        string? rejectionNote = null,
        params SalesVisaApplicant[] applicants)
    {
        var head = new Head
        {
            CreatedBy = ownerUserId,
            FirstName = "Head",
            LastName = $"U{ownerUserId}",
            Email = $"head{id}@example.com",
            MobileNo = "9730000000",
            Nationality = "Bahraini",
            Address = "Manama",
            Status = "active"
        };
        db.HeadsDbSet.Add(head);
        await db.SaveChangesAsync();

        var app = new SalesVisaApplication
        {
            Id = id,
            DocumentNumber = $"TXSVISA-{id:D5}",
            UserId = ownerUserId,
            HeadId = head.Id,
            CountryId = 1,
            VisaPackId = 10,
            VisaPackName = "30 Days Visit Visa",
            ClientType = "customer",
            ProcessingStatus = processingStatus,
            PaymentStatus = paymentStatus,
            ApprovalNote = approvalNote,
            RejectionNote = rejectionNote,
            PayableAmount = 120m,
            CreatedAt = DateTime.UtcNow.AddDays(-3),
            UpdatedAt = DateTime.UtcNow.AddHours(-2)
        };
        foreach (var applicant in applicants)
        {
            app.Applicants.Add(applicant);
        }
        db.SalesVisaApplicationsDbSet.Add(app);
        await db.SaveChangesAsync();
        db.ChangeTracker.Clear();
        return app;
    }

    [Fact]
    public async Task CrossSalesmanAccess_ThrowsBeforeCallingOperations_AndMutatesNothing()
    {
        var (db, readDb) = CreateDbs();
        using var _1 = db;
        using var _2 = readDb;
        await SeedVisaAsync(db, 10, ownerUserId: 100, applicants: new SalesVisaApplicant
        {
            Id = 1001,
            FName = "Tariq",
            LName = "Nasser",
            PassportNo = "P9876543",
            Nationality = "Indian",
            Dob = new DateTime(1992, 5, 1),
            PassportCopy = "passport.pdf"
        });

        var opsClient = new StubOpsClient();
        var service = new VisaSelfServiceService(readDb, opsClient, new StubAgentsApiClient());

        await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
            service.GetStatusSummaryAsync(salesmanUserId: 200, applicationId: 10));
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
            service.GetStatusHistoryAsync(salesmanUserId: 200, applicationId: 10, page: 1, pageSize: 10));
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
            service.GetCustomerReplyAsync(salesmanUserId: 200, applicationId: 10, templateKey: null));

        Assert.Equal(0, opsClient.SingleCallCount);
        Assert.False(db.ChangeTracker.HasChanges());
        Assert.False(readDb.ChangeTracker.HasChanges());
    }

    [Fact]
    public async Task OperationsUnavailable_GracefullyDegradesToSalesDataWithTemporarilyUnavailable()
    {
        var (db, readDb) = CreateDbs();
        using var _1 = db;
        using var _2 = readDb;
        await SeedVisaAsync(db, 20, ownerUserId: 100, processingStatus: "processing", paymentStatus: "paid",
            applicants: new SalesVisaApplicant
            {
                Id = 2001,
                FName = "Sara",
                LName = "Khan",
                VisaAppId = "BH2026999",
                PassportNo = "X5554443",
                Nationality = "Pakistani",
                Dob = new DateTime(1995, 3, 12),
                PassportCopy = "p.jpg"
            });

        var opsClient = new StubOpsClient
        {
            OnSingle = _ => new OperationsProjectionLookupResult(false, null)
        };
        var service = new VisaSelfServiceService(readDb, opsClient, new StubAgentsApiClient());

        var summary = await service.GetStatusSummaryAsync(100, 20);

        Assert.NotNull(summary);
        Assert.False(summary!.OperationsReachable);
        Assert.Equal("TemporarilyUnavailable", summary.StatusFreshness);
        Assert.Equal("Unknown", summary.GovernmentStatus);
        Assert.Equal("BH2026999", summary.GovernmentApplicationNumber);
        Assert.Equal("Bahrain", summary.DestinationCountry);
        Assert.Single(summary.Applicants);
        Assert.False(db.ChangeTracker.HasChanges());
        Assert.False(readDb.ChangeTracker.HasChanges());
    }

    [Fact]
    public async Task MultipleApplicantsAndStaleUnknownFreshness_ConsolidatedWithoutMutations()
    {
        var (db, readDb) = CreateDbs();
        using var _1 = db;
        using var _2 = readDb;
        await SeedVisaAsync(db, 30, ownerUserId: 100, applicants:
            new[]
            {
                new SalesVisaApplicant
                {
                    Id = 3001,
                    FName = "Ali",
                    LName = "Hasan",
                    VisaAppId = "BH-A1",
                    PassportNo = "A1111111",
                    Nationality = "Indian",
                    Dob = new DateTime(1988, 1, 1),
                    PassportCopy = "a.pdf"
                },
                new SalesVisaApplicant
                {
                    Id = 3002,
                    FName = "Fatima",
                    LName = "Hasan",
                    VisaAppId = "BH-A2",
                    PassportNo = null, // missing passport no
                    Nationality = "Indian",
                    Dob = null, // missing dob
                    PassportCopy = null // missing copy
                }
            });

        var opsClient = new StubOpsClient
        {
            OnSingle = id => new OperationsProjectionLookupResult(
                true,
                new OperationsVisaStatusProjectionDto(
                    EntityId: id,
                    AssignedOperatorDisplayName: "Operator Zain",
                    GovernmentStatus: "Under Processing",
                    GovernmentStatusSource: "NPRA Portal",
                    FreshnessCategory: "Stale",
                    LastGovernmentPortalCheckUtc: DateTime.UtcNow.AddHours(-30),
                    LastVerifiedGovernmentStatusUtc: DateTime.UtcNow.AddHours(-30),
                    NextScheduledCheckUtc: DateTime.UtcNow.AddHours(1),
                    AwaitingOperatorConfirmation: false,
                    RequiresManualReview: false,
                    Applicants: new[]
                    {
                        new OperationsApplicantProjectionDto(3001, "Approved", "Government Email", "Verified", DateTime.UtcNow.AddHours(-1), false, false),
                        new OperationsApplicantProjectionDto(3002, "Unknown", null, "Unknown", null, true, false)
                    },
                    Timeline: new[]
                    {
                        new OperationsTimelineProjectionDto(DateTime.UtcNow.AddHours(-1), "Government Email", "Approved", "Verified")
                    }
                ))
        };

        var beforeApps = await db.SalesVisaApplicationsDbSet.CountAsync();
        var beforeApplicants = await db.SalesVisaApplicantsDbSet.CountAsync();
        var beforeNotifs = await db.NotificationsDbSet.CountAsync();
        var beforeOutbox = await db.OutboxMessagesDbSet.CountAsync();

        var service = new VisaSelfServiceService(readDb, opsClient, new StubAgentsApiClient());
        var summary = await service.GetStatusSummaryAsync(100, 30);
        var history = await service.GetStatusHistoryAsync(100, 30, 1, 10);

        Assert.NotNull(summary);
        Assert.Equal("Operator Zain", summary!.AssignedOperatorDisplayName);
        Assert.Equal("Stale", summary.StatusFreshness);
        Assert.Equal(2, summary.Applicants.Count);
        Assert.Equal("Verified", summary.Applicants[0].StatusFreshness);
        Assert.Equal("Approved", summary.Applicants[0].GovernmentStatus);
        Assert.Equal("Unknown", summary.Applicants[1].StatusFreshness);
        Assert.Equal(3, summary.Applicants[1].MissingDocuments.Count);
        Assert.NotNull(history);
        Assert.True(history!.TotalCount >= 2);

        // Zero DB mutations across every operation
        Assert.False(db.ChangeTracker.HasChanges());
        Assert.False(readDb.ChangeTracker.HasChanges());
        Assert.Equal(beforeApps, await db.SalesVisaApplicationsDbSet.CountAsync());
        Assert.Equal(beforeApplicants, await db.SalesVisaApplicantsDbSet.CountAsync());
        Assert.Equal(beforeNotifs, await db.NotificationsDbSet.CountAsync());
        Assert.Equal(beforeOutbox, await db.OutboxMessagesDbSet.CountAsync());
    }

    [Fact]
    public async Task BatchLookup_UsesSingleOperationsCall_AndFiltersToOwnedVisas()
    {
        var (db, readDb) = CreateDbs();
        using var _1 = db;
        using var _2 = readDb;
        await SeedVisaAsync(db, 41, ownerUserId: 100, applicants: new SalesVisaApplicant
        {
            Id = 4101, FName = "One", PassportNo = "P1", Nationality = "IN", Dob = DateTime.UtcNow.AddYears(-25), PassportCopy = "p1.pdf", VisaAppId = "BH41"
        });
        await SeedVisaAsync(db, 42, ownerUserId: 200, applicants: new SalesVisaApplicant
        {
            Id = 4201, FName = "Two", PassportNo = "P2", Nationality = "IN", Dob = DateTime.UtcNow.AddYears(-25), PassportCopy = "p2.pdf", VisaAppId = "BH42"
        });

        IReadOnlyCollection<long>? capturedIds = null;
        var opsClient = new StubOpsClient
        {
            OnBatch = ids =>
            {
                capturedIds = ids;
                return new OperationsBatchLookupResult(true, new Dictionary<long, OperationsVisaStatusBatchDto>
                {
                    [41] = new(41, "Op Sam", "Processing", "Verified", DateTime.UtcNow.AddMinutes(-20), false)
                });
            }
        };

        var service = new VisaSelfServiceService(readDb, opsClient, new StubAgentsApiClient());
        var batch = await service.GetBatchStatusIndicatorsAsync(100, new long[] { 41, 42 });

        Assert.Equal(1, opsClient.BatchCallCount);
        Assert.NotNull(capturedIds);
        Assert.Equal(new[] { 41L }, capturedIds!.ToArray());
        var item = Assert.Single(batch);
        Assert.Equal(41, item.ApplicationId);
        Assert.Equal("Op Sam", item.AssignedOperatorDisplayName);
        Assert.Equal("Processing", item.GovernmentStatus);
        Assert.False(db.ChangeTracker.HasChanges());
        Assert.False(readDb.ChangeTracker.HasChanges());
    }

    [Fact]
    public async Task CustomerReplyGenerator_WorksWithoutAi_EnforcesVerifiedClaims_AndExcludesSecrets()
    {
        var (db, readDb) = CreateDbs();
        using var _1 = db;
        using var _2 = readDb;

        // 1. Approved visa supports approved / submitted_to_government / application_received / status_currently_unavailable, and refuses rejected / awaiting_payment
        await SeedVisaAsync(
            db,
            50,
            ownerUserId: 100,
            processingStatus: "approved",
            paymentStatus: "paid",
            approvalNote: "SECRET_PRIVATE_OPERATOR_MEMO",
            rejectionNote: null,
            applicants: new SalesVisaApplicant
            {
                Id = 5001,
                FName = "Yusuf",
                LName = "Ibrahim",
                VisaAppId = "BH2026500",
                PassportNo = "SECRET_PASSPORT_998877",
                Nationality = "Egyptian",
                Dob = new DateTime(1990, 6, 15),
                PassportCopy = "p.jpg"
            });

        // 2. Pending / unpaid / no govt ref visa MUST refuse approved, rejected, submitted_to_government, under_processing
        await SeedVisaAsync(
            db,
            51,
            ownerUserId: 100,
            processingStatus: "pending",
            paymentStatus: "pending",
            approvalNote: null,
            rejectionNote: null,
            applicants: new SalesVisaApplicant
            {
                Id = 5101,
                FName = "Nadia",
                LName = "Salem",
                VisaAppId = null,
                PassportNo = "SECRET_PASSPORT_111",
                Nationality = "Bahraini",
                Dob = new DateTime(1994, 4, 10),
                PassportCopy = null
            });

        // 3. Awaiting operator confirmation MUST NOT claim approved even if unconfirmed AI says Approved
        await SeedVisaAsync(
            db,
            52,
            ownerUserId: 100,
            processingStatus: "processing",
            paymentStatus: "paid",
            approvalNote: null,
            rejectionNote: null,
            applicants: new SalesVisaApplicant
            {
                Id = 5201,
                FName = "Rami",
                LName = "Tariq",
                VisaAppId = "BH2026520",
                PassportNo = "PASS520",
                Nationality = "Jordanian",
                Dob = new DateTime(1991, 8, 20),
                PassportCopy = "p52.jpg"
            });

        var opsClient = new StubOpsClient
        {
            OnSingle = id => id switch
            {
                50 => new OperationsProjectionLookupResult(true, new OperationsVisaStatusProjectionDto(
                    id, "Operator Lina", "Approved", "NPRA", "Verified", DateTime.UtcNow, DateTime.UtcNow, null, false, false,
                    Array.Empty<OperationsApplicantProjectionDto>(), Array.Empty<OperationsTimelineProjectionDto>())),
                52 => new OperationsProjectionLookupResult(true, new OperationsVisaStatusProjectionDto(
                    id, "Operator Lina", "Approved", "Email", "AwaitingOperatorConfirmation", DateTime.UtcNow, null, null, true, true,
                    Array.Empty<OperationsApplicantProjectionDto>(), Array.Empty<OperationsTimelineProjectionDto>())),
                _ => new OperationsProjectionLookupResult(true, new OperationsVisaStatusProjectionDto(
                    id, null, "Unknown", null, "Unknown", null, null, null, false, false,
                    Array.Empty<OperationsApplicantProjectionDto>(), Array.Empty<OperationsTimelineProjectionDto>()))
            }
        };

        var service = new VisaSelfServiceService(readDb, opsClient, new StubAgentsApiClient());
        Assert.Equal(10, VisaCustomerReplyGenerator.AllTemplates.Count);

        var approvedRes = await service.GetCustomerReplyAsync(100, 50, "approved");
        Assert.Equal("approved", approvedRes!.TemplateKey);
        Assert.DoesNotContain("SECRET_PASSPORT_998877", approvedRes.ReplyText);
        Assert.DoesNotContain("SECRET_PRIVATE_OPERATOR_MEMO", approvedRes.ReplyText);
        Assert.DoesNotContain("expected approval", approvedRes.ReplyText, StringComparison.OrdinalIgnoreCase);

        var spoofedRejected = await service.GetCustomerReplyAsync(100, 50, "rejected");
        Assert.Equal("approved", spoofedRejected!.TemplateKey);
        Assert.DoesNotContain("rejected", spoofedRejected.AvailableTemplates.Select(t => t.Key));

        // On pending visa #51, claiming approved/rejected/submitted must be blocked
        foreach (var forbidden in new[] { "approved", "rejected", "submitted_to_government", "under_processing" })
        {
            var guarded = await service.GetCustomerReplyAsync(100, 51, forbidden);
            Assert.NotEqual(forbidden, guarded!.TemplateKey);
            Assert.DoesNotContain("has been approved", guarded.ReplyText, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("was not approved", guarded.ReplyText, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("has been submitted", guarded.ReplyText, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("SECRET_PASSPORT_111", guarded.ReplyText);
        }

        // On awaiting operator confirmation #52, claiming approved must be blocked
        var unconfirmedApproved = await service.GetCustomerReplyAsync(100, 52, "approved");
        Assert.Equal("awaiting_operator_confirmation", unconfirmedApproved!.TemplateKey);
        Assert.DoesNotContain("has been approved", unconfirmedApproved.ReplyText, StringComparison.OrdinalIgnoreCase);

        // 4. "completed" workflow string MUST NOT infer approved
        await SeedVisaAsync(db, 53, ownerUserId: 100, processingStatus: "completed", paymentStatus: "paid",
            applicants: new SalesVisaApplicant { Id = 5301, FName = "K", LName = "M", PassportNo = "PP53", Nationality = "IN", Dob = DateTime.UtcNow.AddYears(-25), PassportCopy = "c.jpg" });
        var completedReply = await service.GetCustomerReplyAsync(100, 53, "approved");
        Assert.NotEqual("approved", completedReply!.TemplateKey);
        Assert.DoesNotContain("has been approved", completedReply.ReplyText, StringComparison.OrdinalIgnoreCase);

        // 5. "reject pending" MUST map to awaiting_operator_confirmation and refuse rejected
        await SeedVisaAsync(db, 54, ownerUserId: 100, processingStatus: "reject pending", paymentStatus: "paid",
            applicants: new SalesVisaApplicant { Id = 5401, FName = "L", LName = "N", VisaAppId = "BH54", PassportNo = "PP54", Nationality = "IN", Dob = DateTime.UtcNow.AddYears(-25), PassportCopy = "d.jpg" });
        var rejectPendingReply = await service.GetCustomerReplyAsync(100, 54, "rejected");
        Assert.Equal("awaiting_operator_confirmation", rejectPendingReply!.TemplateKey);
        Assert.DoesNotContain("was not approved", rejectPendingReply.ReplyText, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("rejected", rejectPendingReply.AvailableTemplates.Select(t => t.Key));

        // 6. Conflicting Sales approved vs verified Gov Rejected MUST return awaiting_operator_confirmation
        var conflictSummary = new VisaConsolidatedStatusSummaryResponse(
            55, "TXSVISA-00055", "Conflict Test", "30D", "Bahrain", "paid", "approved", "BH55",
            "Rejected", "NPRA", DateTime.UtcNow, "Op", DateTime.UtcNow, DateTime.UtcNow, null,
            Array.Empty<string>(), null, null, null, "Verified", true, null,
            Array.Empty<VisaApplicantStatusSummaryDto>(), Array.Empty<VisaTimelineEntryDto>());
        var conflictReply = VisaCustomerReplyGenerator.Generate(conflictSummary, "approved");
        Assert.Equal("awaiting_operator_confirmation", conflictReply.TemplateKey);
        Assert.DoesNotContain("approved", conflictReply.AvailableTemplates.Select(t => t.Key));
        Assert.DoesNotContain("rejected", conflictReply.AvailableTemplates.Select(t => t.Key));

        Assert.False(db.ChangeTracker.HasChanges());
        Assert.False(readDb.ChangeTracker.HasChanges());
    }

    private sealed class MockHttpFactory : IHttpClientFactory
    {
        private readonly HttpMessageHandler _handler;
        public MockHttpFactory(HttpMessageHandler handler) => _handler = handler;
        public HttpClient CreateClient(string name) => new(_handler, disposeHandler: false);
    }

    private sealed class DelegateHandler : HttpMessageHandler
    {
        private readonly Func<HttpRequestMessage, Task<HttpResponseMessage>> _fn;
        public DelegateHandler(Func<HttpRequestMessage, Task<HttpResponseMessage>> fn) => _fn = fn;
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
            => _fn(request);
    }

    [Fact]
    public async Task OperationalVisaStatusClient_SendsSalesKeyAndDegradesGracefullyOnFailure()
    {
        string? capturedKey = null;
        string? capturedUri = null;

        var okHandler = new DelegateHandler(req =>
        {
            capturedUri = req.RequestUri?.ToString();
            capturedKey = req.Headers.TryGetValues("X-SALES-KEY", out var vals) ? vals.FirstOrDefault() : null;

            var payload = new OperationsVisaStatusProjectionDto(
                EntityId: 77,
                AssignedOperatorDisplayName: "Operator Noor",
                GovernmentStatus: "Approved",
                GovernmentStatusSource: "NPRA Portal",
                FreshnessCategory: "Verified",
                LastGovernmentPortalCheckUtc: DateTime.UtcNow,
                LastVerifiedGovernmentStatusUtc: DateTime.UtcNow,
                NextScheduledCheckUtc: null,
                AwaitingOperatorConfirmation: false,
                RequiresManualReview: false,
                Applicants: Array.Empty<OperationsApplicantProjectionDto>(),
                Timeline: Array.Empty<OperationsTimelineProjectionDto>());

            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = JsonContent.Create(payload)
            });
        });

        var config = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["OperationalPortal:BaseUrl"] = "http://ops.internal:5005",
                ["OperationalPortal:ApiKey"] = "unit_test_sales_key"
            })
            .Build();

        var client = new OperationalVisaStatusClient(
            new MockHttpFactory(okHandler),
            config,
            NullLogger<OperationalVisaStatusClient>.Instance);

        var okResult = await client.GetVisaStatusProjectionAsync(77);
        Assert.True(okResult.Reachable);
        Assert.NotNull(okResult.Projection);
        Assert.Equal("Operator Noor", okResult.Projection!.AssignedOperatorDisplayName);
        Assert.Equal("unit_test_sales_key", capturedKey);
        Assert.Equal("http://ops.internal:5005/api/internal/visa-status/77", capturedUri);

        // Non-2xx and network exception gracefully degrade to Reachable = false
        var failHandler = new DelegateHandler(_ => Task.FromResult(new HttpResponseMessage(HttpStatusCode.ServiceUnavailable)));
        var failClient = new OperationalVisaStatusClient(new MockHttpFactory(failHandler), config, NullLogger<OperationalVisaStatusClient>.Instance);
        var failSingle = await failClient.GetVisaStatusProjectionAsync(77);
        var failBatch = await failClient.GetVisaStatusBatchAsync(new[] { 77L, 78L });
        Assert.False(failSingle.Reachable);
        Assert.Null(failSingle.Projection);
        Assert.False(failBatch.Reachable);
        Assert.Empty(failBatch.Items);

        var exHandler = new DelegateHandler(_ => throw new HttpRequestException("Connection refused"));
        var exClient = new OperationalVisaStatusClient(new MockHttpFactory(exHandler), config, NullLogger<OperationalVisaStatusClient>.Instance);
        var exResult = await exClient.GetVisaStatusProjectionAsync(77);
        Assert.False(exResult.Reachable);
        Assert.Null(exResult.Projection);

        // Missing credentials / BaseUrl must FAIL CLOSED with zero HTTP calls
        var missingKeyCalls = 0;
        var countingHandler = new DelegateHandler(_ =>
        {
            missingKeyCalls++;
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK));
        });
        var noKeyConfig = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["OperationalPortal:BaseUrl"] = "http://ops.internal:5005"
            })
            .Build();
        var noKeyClient = new OperationalVisaStatusClient(new MockHttpFactory(countingHandler), noKeyConfig, NullLogger<OperationalVisaStatusClient>.Instance);
        Assert.False((await noKeyClient.GetVisaStatusProjectionAsync(77)).Reachable);
        Assert.False((await noKeyClient.GetVisaStatusBatchAsync(new[] { 77L })).Reachable);
        Assert.Equal(0, missingKeyCalls);
    }

    [Fact]
    public async Task StrictReadOnlyControls_FailClosedAndBlockMutations()
    {
        var (_, readDb) = CreateDbs();
        using var _ = readDb;

        await Assert.ThrowsAsync<InvalidOperationException>(() => readDb.SaveChangesAsync());
        Assert.Throws<InvalidOperationException>(() => readDb.SaveChanges());

        var missingConnConfig = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["ConnectionStrings:DefaultConnection"] = "Server=prod;Database=Sales;User Id=writer;",
                ["VisaSelfService:ReadOnlyDatabase:StrictReadOnlyMode"] = "true"
            })
            .Build();
        Assert.Throws<InvalidOperationException>(() => DependencyInjection.ResolveVisaSelfServiceReadOnlyConnectionString(missingConnConfig));

        var sameConnConfig = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["ConnectionStrings:DefaultConnection"] = "Server=prod;Database=Sales;User Id=writer;",
                ["ConnectionStrings:VisaSelfServiceReadOnlyConnection"] = "Server=prod;Database=Sales;User Id=writer;",
                ["VisaSelfService:ReadOnlyDatabase:StrictReadOnlyMode"] = "true"
            })
            .Build();
        Assert.Throws<InvalidOperationException>(() => DependencyInjection.ResolveVisaSelfServiceReadOnlyConnectionString(sameConnConfig));

        Assert.True(StrictReadOnlySqlInterceptor.ContainsMutatingSql("INSERT INTO [sales_visa_applications] VALUES (1)"));
        Assert.True(StrictReadOnlySqlInterceptor.ContainsMutatingSql("UPDATE [sales_visa_applications] SET [updated_at] = GETUTCDATE()"));
        Assert.True(StrictReadOnlySqlInterceptor.ContainsMutatingSql("DELETE FROM [sales_visa_applicants]"));
        Assert.True(StrictReadOnlySqlInterceptor.ContainsMutatingSql("MERGE [sales_visa_applications] AS t USING s ON 1=1 WHEN MATCHED THEN UPDATE SET t.x = 1;"));
        Assert.True(StrictReadOnlySqlInterceptor.ContainsMutatingSql("EXEC dbo.sp_MutateVisa"));
        Assert.False(StrictReadOnlySqlInterceptor.ContainsMutatingSql("SELECT [Id], [updated_at], [created_at] FROM [sales_visa_applications] WHERE [UserId] = @p0"));
    }

    private sealed class CustomBatchOpsClient : IOperationalVisaStatusClient
    {
        private readonly IReadOnlyDictionary<long, OperationsVisaStatusBatchDto> _items;
        public CustomBatchOpsClient(IReadOnlyDictionary<long, OperationsVisaStatusBatchDto> items) => _items = items;

        public Task<OperationsProjectionLookupResult> GetVisaStatusProjectionAsync(long applicationId, CancellationToken ct = default)
            => Task.FromResult(new OperationsProjectionLookupResult(true, null));

        public Task<OperationsBatchLookupResult> GetVisaStatusBatchAsync(IReadOnlyCollection<long> applicationIds, CancellationToken ct = default)
        {
            var filtered = applicationIds.Where(id => _items.ContainsKey(id)).ToDictionary(id => id, id => _items[id]);
            return Task.FromResult(new OperationsBatchLookupResult(true, filtered));
        }
    }

    [Fact]
    public async Task GetAiTrackedVisasAsync_ReturnsOnlySalesmanOwned_Bahrain_AiChecked_ApprovedOrRejected_ZeroWrites()
    {
        var (writeDb, readDb) = CreateDbs();
        using var _1 = writeDb;
        using var _2 = readDb;

        writeDb.HeadsDbSet.Add(new Head { Id = 1, CreatedBy = 10, FirstName = "Ali", LastName = "Hassan", MobileNo = "1", Email = "a@b.com", Nationality = "BH", Address = "Manama", Status = "active" });

        // 1. Owned Bahrain, AI Checked, Approved -> INCLUDED
        writeDb.SalesVisaApplicationsDbSet.Add(new SalesVisaApplication
        {
            Id = 501, DocumentNumber = "TXS-AI-501", UserId = 10, HeadId = 1, CountryId = 1, VisaPackId = 1, VisaPackName = "Bahrain 14D",
            ClientType = "customer", ProcessingStatus = "approved", PaymentStatus = "success", CreatedAt = DateTime.UtcNow,
            Applicants = { new SalesVisaApplicant { Id = 5011, FName = "Zaid", LName = "Noor", PassportNo = "P501" } }
        });

        // 2. Owned Bahrain, AI Checked, Rejected -> INCLUDED
        writeDb.SalesVisaApplicationsDbSet.Add(new SalesVisaApplication
        {
            Id = 502, DocumentNumber = "TXS-AI-502", UserId = 10, HeadId = 1, CountryId = 1, VisaPackId = 1, VisaPackName = "Bahrain 14D",
            ClientType = "customer", ProcessingStatus = "reject pending", PaymentStatus = "success", CreatedAt = DateTime.UtcNow,
            Applicants = { new SalesVisaApplicant { Id = 5021, FName = "Tariq", LName = "Saeed" } }
        });

        // 3. Owned Bahrain, AI Checked, Under Review -> EXCLUDED (only Approved/Rejected shown!)
        writeDb.SalesVisaApplicationsDbSet.Add(new SalesVisaApplication
        {
            Id = 503, DocumentNumber = "TXS-AI-503", UserId = 10, HeadId = 1, CountryId = 1, VisaPackId = 1, VisaPackName = "Bahrain 14D",
            ClientType = "customer", ProcessingStatus = "govt portal processing", PaymentStatus = "success", CreatedAt = DateTime.UtcNow,
            Applicants = { new SalesVisaApplicant { Id = 5031, FName = "Nasser", LName = "K" } }
        });

        // 4. Owned UAE, Approved -> EXCLUDED (Bahrain only!)
        writeDb.SalesVisaApplicationsDbSet.Add(new SalesVisaApplication
        {
            Id = 504, DocumentNumber = "TXS-AI-504", UserId = 10, HeadId = 1, CountryId = 2, VisaPackId = 2, VisaPackName = "Dubai 30D",
            ClientType = "customer", ProcessingStatus = "approved", PaymentStatus = "success", CreatedAt = DateTime.UtcNow,
            Applicants = { new SalesVisaApplicant { Id = 5041, FName = "Omar", LName = "U" } }
        });

        // 5. Other Salesman (#99) Bahrain Approved -> EXCLUDED (ownership isolation!)
        writeDb.SalesVisaApplicationsDbSet.Add(new SalesVisaApplication
        {
            Id = 505, DocumentNumber = "TXS-AI-505", UserId = 99, HeadId = 1, CountryId = 1, VisaPackId = 1, VisaPackName = "Bahrain 14D",
            ClientType = "customer", ProcessingStatus = "approved", PaymentStatus = "success", CreatedAt = DateTime.UtcNow,
            Applicants = { new SalesVisaApplicant { Id = 5051, FName = "Hidden", LName = "Sales" } }
        });

        // 6. Owned Bahrain Approved manually (CheckedByAi = false) -> EXCLUDED
        writeDb.SalesVisaApplicationsDbSet.Add(new SalesVisaApplication
        {
            Id = 506, DocumentNumber = "TXS-AI-506", UserId = 10, HeadId = 1, CountryId = 1, VisaPackId = 1, VisaPackName = "Bahrain 14D",
            ClientType = "customer", ProcessingStatus = "approved", PaymentStatus = "success", CreatedAt = DateTime.UtcNow,
            Applicants = { new SalesVisaApplicant { Id = 5061, FName = "Manual", LName = "Check" } }
        });

        // 7. Owned Bahrain, AI Checked, Printed -> INCLUDED (final Printed status!)
        writeDb.SalesVisaApplicationsDbSet.Add(new SalesVisaApplication
        {
            Id = 507, DocumentNumber = "TXS-AI-507", UserId = 10, HeadId = 1, CountryId = 1, VisaPackId = 1, VisaPackName = "Bahrain 14D",
            ClientType = "customer", ProcessingStatus = "printed", PaymentStatus = "success", CreatedAt = DateTime.UtcNow,
            Applicants = { new SalesVisaApplicant { Id = 5071, FName = "Kashim", LName = "Ansari" } }
        });

        await writeDb.SaveChangesAsync();

        var opsClient = new CustomBatchOpsClient(new Dictionary<long, OperationsVisaStatusBatchDto>
        {
            [501] = new(501, "Op1", "Approved", "Verified", DateTime.UtcNow, false, CheckedByAi: true),
            [502] = new(502, "Op1", "Rejected", "Verified", DateTime.UtcNow, false, CheckedByAi: true),
            [503] = new(503, "Op1", "Under Review", "Verified", DateTime.UtcNow, false, CheckedByAi: true),
            [504] = new(504, "Op1", "Approved", "Verified", DateTime.UtcNow, false, CheckedByAi: true),
            [505] = new(505, "Op1", "Approved", "Verified", DateTime.UtcNow, false, CheckedByAi: true),
            [506] = new(506, "Op1", "Approved", "Verified", DateTime.UtcNow, false, CheckedByAi: false),
            [507] = new(507, "Op1", "Printed", "Verified", DateTime.UtcNow, false, CheckedByAi: true)
        });

        var svc = new VisaSelfServiceService(readDb, opsClient, new StubAgentsApiClient());
        var allRes = await svc.GetAiTrackedVisasAsync(10);

        Assert.Equal(3, allRes.TotalCount);
        Assert.Equal(3, allRes.Summary.TotalTracked);
        Assert.Equal(2, allRes.Summary.ApprovedCount); // includes Approved + Printed
        Assert.Equal(1, allRes.Summary.PrintedCount);
        Assert.Equal(1, allRes.Summary.RejectedCount);
        Assert.Contains(allRes.Items, i => i.ApplicationId == 501 && i.HeadName == "Ali Hassan" && i.ApplicantNames == "Zaid Noor" && i.ApplicantWithPassports == "Zaid Noor (Passport: P501)" && i.VisaPackageName == "Bahrain 14D" && i.AiGovernmentStatus == "Approved");
        Assert.Contains(allRes.Items, i => i.ApplicationId == 502 && i.AiGovernmentStatus == "Rejected");
        Assert.Contains(allRes.Items, i => i.ApplicationId == 507 && i.ApplicantNames == "Kashim Ansari" && i.AiGovernmentStatus == "Printed");
        Assert.False(readDb.ChangeTracker.HasChanges());

        var approvedOnly = await svc.GetAiTrackedVisasAsync(10, aiStatus: "Approved");
        Assert.Single(approvedOnly.Items);
        Assert.Equal(501, approvedOnly.Items[0].ApplicationId);

        var printedOnly = await svc.GetAiTrackedVisasAsync(10, aiStatus: "Printed");
        Assert.Single(printedOnly.Items);
        Assert.Equal(507, printedOnly.Items[0].ApplicationId);
    }

    [Fact]
    public async Task GetAiTrackedVisasAsync_ApprovedTabComputes30DayPrintDeadlineAndSortsSoonestFirst()
    {
        var (writeDb, readDb) = CreateDbs();
        using var _1 = writeDb;
        using var _2 = readDb;

        writeDb.HeadsDbSet.Add(new Head { Id = 20, CreatedBy = 10, FirstName = "Ali", LastName = "Hassan", MobileNo = "1", Email = "a@b.com", Nationality = "BH", Address = "Manama", Status = "active" });

        var expiringApprovedAt = DateTime.UtcNow.AddDays(-26); // 4 days left (<= 7d warning)
        var freshApprovedAt = DateTime.UtcNow.AddDays(-2);     // 28 days left

        var vSoon = new SalesVisaApplication
        {
            Id = 601, DocumentNumber = "TXSVISA-601", UserId = 10, CountryId = 1, HeadId = 20,
            ClientType = "customer", ProcessingStatus = "approved", VisaPackName = "Bahrain 14D",
            SharedToCustomer = true, SharedToCustomerAtUtc = DateTime.UtcNow.AddHours(-3),
            CreatedAt = expiringApprovedAt
        };
        vSoon.Applicants.Add(new SalesVisaApplicant { Id = 6001, FName = "Soon", LName = "One", PassportNo = "PS601" });

        var vFresh = new SalesVisaApplication
        {
            Id = 602, DocumentNumber = "TXSVISA-602", UserId = 10, CountryId = 1, HeadId = 20,
            ClientType = "customer", ProcessingStatus = "approved", VisaPackName = "Bahrain 14D",
            SharedToCustomer = false,
            CreatedAt = freshApprovedAt
        };
        vFresh.Applicants.Add(new SalesVisaApplicant { Id = 6002, FName = "Fresh", LName = "Two", PassportNo = "PS602" });

        writeDb.SalesVisaApplicationsDbSet.AddRange(vSoon, vFresh);
        await writeDb.SaveChangesAsync();

        var opsClient = new CustomBatchOpsClient(new Dictionary<long, OperationsVisaStatusBatchDto>
        {
            [601] = new(601, "Op1", "Approved", "Verified", DateTime.UtcNow, false, CheckedByAi: true, ApprovedAtUtc: expiringApprovedAt),
            [602] = new(602, "Op1", "Approved", "Verified", DateTime.UtcNow, false, CheckedByAi: true, ApprovedAtUtc: freshApprovedAt)
        });

        var svc = new VisaSelfServiceService(readDb, opsClient, new StubAgentsApiClient());
        var res = await svc.GetAiTrackedVisasAsync(10, aiStatus: "Approved");

        Assert.Equal(2, res.Summary.PendingPrintCount);
        Assert.Equal(1, res.Summary.SharedCount);
        Assert.Equal(1, res.Summary.ExpiringSoonCount);
        Assert.Equal(2, res.Items.Count);
        Assert.Equal(601, res.Items[0].ApplicationId);
        Assert.True(res.Items[0].SharedToCustomer);
        Assert.Equal(expiringApprovedAt.AddDays(30), res.Items[0].PrintDeadlineUtc);
        Assert.Equal(602, res.Items[1].ApplicationId);
        Assert.False(res.Items[1].SharedToCustomer);
    }

    [Fact]
    public async Task GetAiTrackedVisasAsync_FiltersByHeadIdAndAgentId()
    {
        var (writeDb, readDb) = CreateDbs();
        await using var _write = writeDb;
        await using var _read = readDb;

        var headA = new Head
        {
            Id = 201, FirstName = "Alpha", LastName = "Customer",
            MobileNo = "33000201", Email = "alpha@example.com", Nationality = "Bahraini", Address = "Manama"
        };
        var headB = new Head
        {
            Id = 202, FirstName = "Beta", LastName = "Customer",
            MobileNo = "33000202", Email = "beta@example.com", Nationality = "Bahraini", Address = "Riffa"
        };
        writeDb.HeadsDbSet.AddRange(headA, headB);

        var custA = new SalesVisaApplication
        {
            Id = 701, DocumentNumber = "TXSVISA-701", UserId = 10, CountryId = 1, HeadId = 201,
            ClientType = "customer", ProcessingStatus = "approved", VisaPackName = "Bahrain 14D",
            CreatedAt = DateTime.UtcNow
        };
        custA.Applicants.Add(new SalesVisaApplicant { Id = 7001, FName = "App", LName = "One", PassportNo = "P701" });

        var custB = new SalesVisaApplication
        {
            Id = 702, DocumentNumber = "TXSVISA-702", UserId = 10, CountryId = 1, HeadId = 202,
            ClientType = "customer", ProcessingStatus = "approved", VisaPackName = "Bahrain 14D",
            CreatedAt = DateTime.UtcNow
        };
        custB.Applicants.Add(new SalesVisaApplicant { Id = 7002, FName = "App", LName = "Two", PassportNo = "P702" });

        var agentApp = new SalesVisaApplication
        {
            Id = 703, DocumentNumber = "TXSVISA-703", UserId = 10, CountryId = 1, HeadId = null, AgentId = 88,
            Agent = "Falcon Travels", ClientType = "agent", ProcessingStatus = "printed", VisaPackName = "Bahrain 14D",
            CreatedAt = DateTime.UtcNow
        };
        agentApp.Applicants.Add(new SalesVisaApplicant { Id = 7003, FName = "App", LName = "Three", PassportNo = "P703" });

        writeDb.SalesVisaApplicationsDbSet.AddRange(custA, custB, agentApp);
        await writeDb.SaveChangesAsync();

        var opsClient = new CustomBatchOpsClient(new Dictionary<long, OperationsVisaStatusBatchDto>
        {
            [701] = new(701, "Op1", "Approved", "Verified", DateTime.UtcNow, false, CheckedByAi: true),
            [702] = new(702, "Op1", "Approved", "Verified", DateTime.UtcNow, false, CheckedByAi: true),
            [703] = new(703, "Op1", "Printed", "Verified", DateTime.UtcNow, false, CheckedByAi: true)
        });

        var svc = new VisaSelfServiceService(readDb, opsClient, new StubAgentsApiClient());

        var byHead = await svc.GetAiTrackedVisasAsync(10, aiStatus: "all", headId: 201);
        var onlyHead = Assert.Single(byHead.Items);
        Assert.Equal(701, onlyHead.ApplicationId);
        Assert.Equal(1, byHead.Summary.TotalTracked);

        var byAgent = await svc.GetAiTrackedVisasAsync(10, aiStatus: "all", agentId: 88);
        var onlyAgent = Assert.Single(byAgent.Items);
        Assert.Equal(703, onlyAgent.ApplicationId);
        Assert.Equal(1, byAgent.Summary.PrintedCount);
    }

    [Fact]
    public async Task GetAiTrackedVisasAsync_ClassifiesVisaAsPrinted_WhenSalesProcessingStatusIsPrinted_EvenIfOpsStillSaysApproved()
    {
        var (writeDb, readDb) = CreateDbs();
        await using var _write = writeDb;
        await using var _read = readDb;

        writeDb.HeadsDbSet.Add(new Head
        {
            Id = 203, FirstName = "Bilal", LastName = "General",
            MobileNo = "33000203", Email = "bilal@example.com", Nationality = "Bahraini", Address = "Manama"
        });

        var printedInSales = new SalesVisaApplication
        {
            Id = 704, DocumentNumber = "TXSVISA404422", UserId = 10, CountryId = 1, HeadId = 203,
            ClientType = "customer", ProcessingStatus = "Printed", VisaPackName = "14 - DAYS VISIT VISA SINGLE ENTRY",
            CreatedAt = DateTime.UtcNow.AddDays(-10)
        };
        printedInSales.Applicants.Add(new SalesVisaApplicant { Id = 7004, Prefix = "Mr.", FName = "Mizba", LName = "Mohammed", PassportNo = "AT091792" });

        writeDb.SalesVisaApplicationsDbSet.Add(printedInSales);
        await writeDb.SaveChangesAsync();

        var opsClient = new CustomBatchOpsClient(new Dictionary<long, OperationsVisaStatusBatchDto>
        {
            [704] = new(704, "Shamjad", "Approved", "Verified", DateTime.UtcNow.AddDays(-3), false, CheckedByAi: true, ApprovedAtUtc: DateTime.UtcNow.AddDays(-3))
        });

        var svc = new VisaSelfServiceService(readDb, opsClient, new StubAgentsApiClient());

        var approvedTab = await svc.GetAiTrackedVisasAsync(10, aiStatus: "Approved");
        Assert.Empty(approvedTab.Items);
        Assert.Equal(0, approvedTab.Summary.PendingPrintCount);
        Assert.Equal(1, approvedTab.Summary.PrintedCount);

        var printedTab = await svc.GetAiTrackedVisasAsync(10, aiStatus: "Printed");
        var printedItem = Assert.Single(printedTab.Items);
        Assert.Equal("TXSVISA404422", printedItem.DocumentNumber);
        Assert.Equal("Printed", printedItem.AiGovernmentStatus);
        Assert.Null(printedItem.PrintDeadlineUtc);
        Assert.Equal("33000203", printedItem.HeadMobileNo);
        Assert.Equal(203L, printedItem.HeadId);
    }
}
