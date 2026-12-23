using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
using TexasPortal.Infrastructure.Services;
using TexasPortal.Application.Sales.Queries;
using TexasPortal.Application.Sales.Visas;
using TexasPortal.Contracts.Common;
using TexasPortal.Contracts.Sales.Bookings;
using TexasPortal.Contracts.Sales.Heads;
using TexasPortal.Contracts.Sales.Receipts;
using TexasPortal.Contracts.Sales.Visas;
using TexasPortal.Domain.Entities;
using TexasPortal.Infrastructure.Persistence;

namespace TexasPortal.UnitTests.Sales;

public sealed class LiveVisaCheckTests
{
    private sealed class StubOpsStatusClient : IOperationalVisaStatusClient
    {
        public Task<OperationsProjectionLookupResult> GetVisaStatusProjectionAsync(long applicationId, CancellationToken ct = default)
            => Task.FromResult(new OperationsProjectionLookupResult(true, new OperationsVisaStatusProjectionDto(
                applicationId, "Operator Sara", "Processing", "NPRA", "Stale",
                DateTime.UtcNow.AddDays(-2), DateTime.UtcNow.AddDays(-2), null, false, false,
                Array.Empty<OperationsApplicantProjectionDto>(), Array.Empty<OperationsTimelineProjectionDto>())));

        public Task<OperationsBatchLookupResult> GetVisaStatusBatchAsync(IReadOnlyCollection<long> applicationIds, CancellationToken ct = default)
            => Task.FromResult(new OperationsBatchLookupResult(true, applicationIds.ToDictionary(id => id, id =>
                new OperationsVisaStatusBatchDto(id, "Operator Sara", "Processing", "Stale", DateTime.UtcNow.AddDays(-2), false))));
    }

    private sealed class StubAgentsClient : IAgentsApiClient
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

    private sealed class StubCheckerClient : IVisaCheckerHttpClient
    {
        public Func<VisaCheckerGatewayRequest, CancellationToken, Task<VisaCheckerGatewayResult>>? OnCheck { get; set; }
        public int Calls { get; private set; }

        public async Task<VisaCheckerGatewayResult> CheckLiveAsync(VisaCheckerGatewayRequest request, CancellationToken ct = default)
        {
            Calls++;
            if (OnCheck != null) return await OnCheck(request, ct);
            return new VisaCheckerGatewayResult(
                true, "Success", "Approved", "Approved", "https://www.evisa.gov.bh/VISA/visaInput?nav=E01&E01=e",
                DateTime.UtcNow, 150, false, true, null, "Live Bahrain status: Approved.",
                "https://www.evisa.gov.bh/VISA/visaInput?nav=E01&E01=e", null);
        }
    }

    private sealed class StubAiClient : IOperationalVisaAssistantClient
    {
        public List<string> CapturedMessages { get; } = new();

        public Task<OperationalAiCompletionResult> CompleteAssistantTurnAsync(
            string systemPrompt, IReadOnlyList<AssistantPromptMessage> messages, bool expectJson = true, CancellationToken ct = default)
        {
            foreach (var m in messages) CapturedMessages.Add(m.Content);
            return Task.FromResult(new OperationalAiCompletionResult(
                true, true, "gemma4:e2b", "Requires follow-up at portal desk.", null, 10));
        }
    }

    private static (SalesPortalDbContext WriteDb, SalesVisaReadOnlyDbContext ReadDb) CreateDbs()
    {
        var name = Guid.NewGuid().ToString();
        return (
            new SalesPortalDbContext(new DbContextOptionsBuilder<SalesPortalDbContext>().UseInMemoryDatabase(name).Options),
            new SalesVisaReadOnlyDbContext(new DbContextOptionsBuilder<SalesVisaReadOnlyDbContext>().UseInMemoryDatabase(name).Options));
    }

    [Fact]
    public async Task ValidDiscrepancy_MissingFields_MultiApplicant_CrossSalesman_AndZeroMutations()
    {
        var (db, readDb) = CreateDbs();
        using var _1 = db;
        using var _2 = readDb;

        db.HeadsDbSet.Add(new Head { Id = 1, CreatedBy = 100, FirstName = "C", LastName = "One", Email = "c@x.com", MobileNo = "1", Nationality = "BH", Address = "A", Status = "active" });

        // 1. Valid Bahrain visa (ERP says processing, Live returns Approved -> Discrepancy!)
        db.SalesVisaApplicationsDbSet.Add(new SalesVisaApplication
        {
            Id = 701, DocumentNumber = "TXSVISA-00701", UserId = 100, HeadId = 1, CountryId = 1, VisaPackId = 1, VisaPackName = "Bahrain 30D",
            ClientType = "customer", ProcessingStatus = "processing", PaymentStatus = "paid", CreatedAt = DateTime.UtcNow.AddDays(-2),
            Applicants = { new SalesVisaApplicant { Id = 7011, FName = "Imran", LName = "Ali", PassportNo = "PP998877", Nationality = "Pakistani", Dob = new DateTime(1990, 4, 20), VisaAppId = "202670100" } }
        });

        // 2. Multiple applicants without selection
        db.SalesVisaApplicationsDbSet.Add(new SalesVisaApplication
        {
            Id = 702, DocumentNumber = "TXSVISA-00702", UserId = 100, HeadId = 1, CountryId = 1, VisaPackId = 1, VisaPackName = "Bahrain 30D",
            ClientType = "customer", ProcessingStatus = "processing", PaymentStatus = "paid", CreatedAt = DateTime.UtcNow.AddDays(-2),
            Applicants =
            {
                new SalesVisaApplicant { Id = 7021, FName = "AppOne", PassportNo = "AA111111", Nationality = "Indian", Dob = new DateTime(1991, 1, 1), VisaAppId = "202670201" },
                new SalesVisaApplicant { Id = 7022, FName = "AppTwo", PassportNo = "BB222222", Nationality = "Indian", Dob = new DateTime(1992, 2, 2), VisaAppId = "202670202" }
            }
        });

        // 3. UAE destination -> unsupported country for Bahrain checker
        db.SalesVisaApplicationsDbSet.Add(new SalesVisaApplication
        {
            Id = 703, DocumentNumber = "TXSVISA-00703", UserId = 100, HeadId = 1, CountryId = 2, VisaPackId = 2, VisaPackName = "Dubai 30D",
            ClientType = "customer", ProcessingStatus = "processing", PaymentStatus = "paid", CreatedAt = DateTime.UtcNow.AddDays(-1),
            Applicants = { new SalesVisaApplicant { Id = 7031, FName = "UaeApp", PassportNo = "CC333333", Nationality = "Indian", Dob = new DateTime(1992, 2, 2), VisaAppId = "202670301" } }
        });

        // 4. Other salesman's visa
        db.SalesVisaApplicationsDbSet.Add(new SalesVisaApplication
        {
            Id = 704, DocumentNumber = "TXSVISA-00704", UserId = 200, HeadId = 1, CountryId = 1, VisaPackId = 1, VisaPackName = "Bahrain 30D",
            ClientType = "customer", ProcessingStatus = "processing", PaymentStatus = "paid", CreatedAt = DateTime.UtcNow.AddDays(-1),
            Applicants = { new SalesVisaApplicant { Id = 7041, FName = "Hidden", PassportNo = "DD444444", Nationality = "Indian", Dob = new DateTime(1992, 2, 2), VisaAppId = "202670401" } }
        });

        await db.SaveChangesAsync();
        db.ChangeTracker.Clear();

        var selfSvc = new VisaSelfServiceService(readDb, new StubOpsStatusClient(), new StubAgentsClient());
        var checkerClient = new StubCheckerClient();
        var enabledSettings = new LiveVisaCheckerSettings(Enabled: true, AutomatedSubmissionEnabled: true);
        var liveSvc = new BahrainLiveVisaService(readDb, selfSvc, checkerClient, new StubAgentsClient(), enabledSettings, new BahrainLiveVisaConcurrencyGate(1), new StubAiClient());

        // Check valid live response + discrepancy warning + masked passport + unchanged ERP status
        var res701 = await liveSvc.CheckLiveStatusAsync(100, 701);
        Assert.NotNull(res701);
        Assert.True(res701!.Success);
        Assert.Equal("Approved", res701.GovernmentStatus);
        Assert.Equal("processing", res701.ExistingErpProcessingStatus); // untouched!
        Assert.True(res701.HasStatusDiscrepancy);
        Assert.Equal("****8877", res701.MaskedPassportNumber);
        Assert.Equal("processing", (await db.SalesVisaApplicationsDbSet.AsNoTracking().FirstAsync(v => v.Id == 701)).ProcessingStatus);

        // Multiple applicants: omitted -> asks to select; explicit applicantId -> succeeds
        var multiMissing = await liveSvc.CheckLiveStatusAsync(100, 702, null);
        Assert.False(multiMissing!.Success);
        Assert.Equal("MULTIPLE_APPLICANTS", multiMissing.ErrorCode);

        var multiSelected = await liveSvc.CheckLiveStatusAsync(100, 702, 7022);
        Assert.True(multiSelected!.Success);
        Assert.Equal("202670202", multiSelected.GovernmentApplicationNumber);

        // Foreign applicantId -> IdentityMismatch
        var wrongAppId = await liveSvc.CheckLiveStatusAsync(100, 702, 7011);
        Assert.Equal("IdentityMismatch", wrongAppId!.LookupOutcome);

        // Non-Bahrain destination -> rejected cleanly without calling gateway
        var beforeCalls = checkerClient.Calls;
        var uaeRes = await liveSvc.CheckLiveStatusAsync(100, 703);
        Assert.False(uaeRes!.Success);
        Assert.Equal("UNSUPPORTED_COUNTRY", uaeRes.ErrorCode);
        Assert.Equal(beforeCalls, checkerClient.Calls);

        // Cross-salesman -> UnauthorizedAccessException without calling gateway
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => liveSvc.CheckLiveStatusAsync(100, 704));
        Assert.Equal(beforeCalls, checkerClient.Calls);

        // Zero DB mutations
        Assert.False(db.ChangeTracker.HasChanges());
        Assert.False(readDb.ChangeTracker.HasChanges());
    }

    [Fact]
    public async Task Concurrency_Cancellation_Timeout_AiRedaction_AndAssistantIntegration()
    {
        var (db, readDb) = CreateDbs();
        using var _1 = db;
        using var _2 = readDb;

        db.HeadsDbSet.Add(new Head { Id = 1, CreatedBy = 100, FirstName = "C", LastName = "One", Email = "c@x.com", MobileNo = "1", Nationality = "BH", Address = "A", Status = "active" });
        db.SalesVisaApplicationsDbSet.Add(new SalesVisaApplication
        {
            Id = 801, DocumentNumber = "TXSVISA-00801", UserId = 100, HeadId = 1, CountryId = 1, VisaPackId = 1, VisaPackName = "Bahrain 14D",
            ClientType = "customer", ProcessingStatus = "govt_portal_processing", PaymentStatus = "paid", CreatedAt = DateTime.UtcNow.AddDays(-1),
            Applicants = { new SalesVisaApplicant { Id = 8011, FName = "Mariam", LName = "Noor", PassportNo = "AB801999", Nationality = "Egyptian", Dob = new DateTime(1995, 1, 1), VisaAppId = "202680100" } }
        });
        await db.SaveChangesAsync();
        db.ChangeTracker.Clear();

        var selfSvc = new VisaSelfServiceService(readDb, new StubOpsStatusClient(), new StubAgentsClient());
        var aiStub = new StubAiClient();
        int active = 0, maxActive = 0;

        var checker = new StubCheckerClient
        {
            OnCheck = async (_, ct) =>
            {
                var cur = Interlocked.Increment(ref active);
                maxActive = Math.Max(maxActive, cur);
                await Task.Delay(35, ct);
                Interlocked.Decrement(ref active);
                return new VisaCheckerGatewayResult(
                    false, "UnrecognizedResponse", null, "Unusual desk code SECRETPASSWORD=abc passport AB801999",
                    "https://www.evisa.gov.bh/VISA/visaInput?nav=E01&E01=e", DateTime.UtcNow, 35,
                    false, true, "UNRECOGNIZED", "Portal returned unfamiliar status text.", null, null);
            }
        };

        var liveSvc = new BahrainLiveVisaService(
            readDb, selfSvc, checker, new StubAgentsClient(),
            new LiveVisaCheckerSettings(Enabled: true, AutomatedSubmissionEnabled: true, MaxConcurrentChecks: 1),
            new BahrainLiveVisaConcurrencyGate(1),
            aiStub);

        // Concurrent calls serialized cleanly + AI never sees raw passport or DOB!
        var t1 = liveSvc.CheckLiveStatusAsync(100, 801);
        var t2 = liveSvc.CheckLiveStatusAsync(100, 801);
        var results = await Task.WhenAll(t1, t2);
        Assert.Equal(1, maxActive);
        Assert.All(results, r => Assert.Equal("UnrecognizedResponse", r!.LookupOutcome));
        Assert.All(results, r => Assert.StartsWith("AI Suggestion", r!.AiInterpretationNote));
        Assert.DoesNotContain(aiStub.CapturedMessages, m => m.Contains("AB801999") || m.Contains("1995-01-01"));

        // Assistant integration: regular ERP status query must NOT invoke CheckLiveGovernmentVisaStatus
        var dispatcher = new VisaAssistantToolDispatcher(readDb, selfSvc, new StubAgentsClient(), liveSvc);
        var assistant = new VisaAssistantService(dispatcher, new StubAiClient(), new VisaAssistantConcurrencyGate(1));

        var normalResp = await assistant.AskAsync(100, new VisaAssistantChatRequest("What is the status of Mariam's visa?"));
        Assert.DoesNotContain("CheckLiveGovernmentVisaStatus", normalResp.ToolsExecuted);
        Assert.Null(normalResp.LiveCheckResult);

        // Explicit live-check request (including Manglish) MUST invoke CheckLiveGovernmentVisaStatus cleanly
        var callsBeforeLive = checker.Calls;
        var liveAssistantResp = await assistant.AskAsync(100, new VisaAssistantChatRequest("Mariam visa government site il live check cheyyu", ContextApplicationId: 801));
        Assert.Contains("CheckLiveGovernmentVisaStatus", liveAssistantResp.ToolsExecuted);
        Assert.Equal(callsBeforeLive + 1, checker.Calls);
        Assert.NotNull(liveAssistantResp.LiveCheckResult);
        Assert.DoesNotContain("AB801999", liveAssistantResp.AnswerText);

        // Cancellation propagation
        using var cts = new CancellationTokenSource();
        cts.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => liveSvc.CheckLiveStatusAsync(100, 801, null, null, cts.Token));
    }

    private sealed class RecordingHttpClientFactory : IHttpClientFactory
    {
        private readonly HttpClient _client;
        public RecordingHttpClientFactory(HttpClient client) => _client = client;
        public HttpClient CreateClient(string name) => _client;
    }

    private sealed class StubHttpMessageHandler : HttpMessageHandler
    {
        private readonly Func<HttpRequestMessage, HttpResponseMessage> _responder;
        public HttpRequestMessage? LastRequest { get; private set; }
        public string? LastHeaderInternalKey { get; private set; }

        public StubHttpMessageHandler(Func<HttpRequestMessage, HttpResponseMessage> responder)
            => _responder = responder;

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            LastRequest = request;
            LastHeaderInternalKey = request.Headers.TryGetValues("X-INTERNAL-KEY", out var vals)
                ? vals.FirstOrDefault()
                : null;
            return Task.FromResult(_responder(request));
        }
    }

    [Fact]
    public async Task VisaCheckerHttpClient_SendsInternalKey_DeserializesResponse_AndFailsClosed()
    {
        var req = new VisaCheckerGatewayRequest(
            "TXSVISA-00900", "P998877", "India",
            new DateTime(1991, 6, 15), "202699001", false);

        // 1. Missing key fails closed without outgoing HTTP call
        var emptyConfig = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["LiveVisaChecker:BaseUrl"] = "http://localhost:8089",
            ["LiveVisaChecker:ApiKey"] = ""
        }).Build();
        var unusedHandler = new StubHttpMessageHandler(_ => throw new InvalidOperationException("Must not call HTTP when unconfigured"));
        var unconfiguredClient = new VisaCheckerHttpClient(
            new RecordingHttpClientFactory(new HttpClient(unusedHandler)),
            emptyConfig,
            NullLogger<VisaCheckerHttpClient>.Instance);

        var missingKeyResult = await unconfiguredClient.CheckLiveAsync(req);
        Assert.False(missingKeyResult.Success);
        Assert.Equal("CHECKER_CREDENTIALS_MISSING", missingKeyResult.ErrorCode);
        Assert.Null(unusedHandler.LastRequest);

        // 2. Configured client sends POST /internal/visa-check with X-INTERNAL-KEY and parses response
        var okHandler = new StubHttpMessageHandler(_ => new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent(
                """
                {
                  "success": true,
                  "lookupOutcome": "Success",
                  "governmentStatus": "Approved",
                  "governmentStatusText": "Visa Issued - Valid",
                  "source": "https://www.evisa.gov.bh/VISA/visaInput?nav=E01&E01=e",
                  "checkedAtUtc": "2026-12-22T09:00:00Z",
                  "processingDurationMs": 310,
                  "verificationRequired": false,
                  "identityMatched": true,
                  "errorCode": null,
                  "userFriendlyMessage": "Live Bahrain status: Approved.",
                  "officialEnquiryUrl": "https://www.evisa.gov.bh/VISA/visaInput?nav=E01&E01=e",
                  "executedSteps": null
                }
                """,
                Encoding.UTF8,
                "application/json")
        });

        var validConfig = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["LiveVisaChecker:BaseUrl"] = "http://localhost:8089/",
            ["LiveVisaChecker:ApiKey"] = "ephemeral-test-key",
            ["LiveVisaChecker:TimeoutSeconds"] = "180"
        }).Build();

        var configuredClient = new VisaCheckerHttpClient(
            new RecordingHttpClientFactory(new HttpClient(okHandler)),
            validConfig,
            NullLogger<VisaCheckerHttpClient>.Instance);

        var okResult = await configuredClient.CheckLiveAsync(req);
        Assert.Equal(HttpMethod.Post, okHandler.LastRequest!.Method);
        Assert.Equal("http://localhost:8089/internal/visa-check", okHandler.LastRequest.RequestUri!.ToString());
        Assert.Equal("ephemeral-test-key", okHandler.LastHeaderInternalKey);
        Assert.True(okResult.Success);
        Assert.Equal("Approved", okResult.GovernmentStatus);
        Assert.True(okResult.IdentityMatched);
        Assert.Equal("Success", okResult.LookupOutcome);

        // 3. Unauthorized gateway response degrades cleanly to WebsiteUnavailable
        var unauthorizedHandler = new StubHttpMessageHandler(_ => new HttpResponseMessage(HttpStatusCode.Unauthorized));
        var unauthorizedClient = new VisaCheckerHttpClient(
            new RecordingHttpClientFactory(new HttpClient(unauthorizedHandler)),
            validConfig,
            NullLogger<VisaCheckerHttpClient>.Instance);

        var unauthorizedResult = await unauthorizedClient.CheckLiveAsync(req);
        Assert.False(unauthorizedResult.Success);
        Assert.Equal("WebsiteUnavailable", unauthorizedResult.LookupOutcome);
        Assert.Equal("HTTP_401", unauthorizedResult.ErrorCode);
    }
}
