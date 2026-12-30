using System;
using System.Collections.Generic;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Configuration;
using TexasPortal.Application.Sales.Queries;
using TexasPortal.Infrastructure.Services;
using Xunit;

namespace TexasPortal.UnitTests.Sales;

public class DirectBankGovtFeeClientTests
{
    private sealed class StubHandler : HttpMessageHandler
    {
        private readonly Func<HttpRequestMessage, HttpResponseMessage> _responder;
        public HttpRequestMessage? LastRequest { get; private set; }
        public string? LastRequestBody { get; private set; }

        public StubHandler(Func<HttpRequestMessage, HttpResponseMessage> responder)
        {
            _responder = responder;
        }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            LastRequest = request;
            if (request.Content != null)
            {
                LastRequestBody = await request.Content.ReadAsStringAsync(cancellationToken);
            }
            return _responder(request);
        }
    }

    private sealed class SingleHandlerFactory : IHttpClientFactory
    {
        private readonly HttpMessageHandler _handler;
        public SingleHandlerFactory(HttpMessageHandler handler) => _handler = handler;
        public HttpClient CreateClient(string name) => new(_handler, disposeHandler: false);
    }

    private static AgentsApiClient CreateClient(HttpMessageHandler handler)
    {
        var config = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["AccountsPortal:BaseUrl"] = "https://accounts.test.local",
                ["AccountsPortal:ApiKey"] = "test-key"
            })
            .Build();
        return new AgentsApiClient(new SingleHandlerFactory(handler), config, new MemoryCache(new MemoryCacheOptions()));
    }

    [Fact]
    public async Task GetOperationsBanksAsync_CallsOperationsEndpoint_AndDeserializesBalance()
    {
        var handler = new StubHandler(req =>
        {
            Assert.EndsWith("/api/public/banks/operations", req.RequestUri!.ToString());
            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(
                    """[{"id":3,"bankName":"BBK Corporate","accountNumber":"BH001","currentBalance":250.500}]""",
                    Encoding.UTF8,
                    "application/json")
            };
        });

        var client = CreateClient(handler);
        var banks = await client.GetOperationsBanksAsync(CancellationToken.None);

        Assert.Single(banks);
        Assert.Equal(3, banks[0].Id);
        Assert.Equal("BBK Corporate", banks[0].BankName);
        Assert.Equal(250.500m, banks[0].CurrentBalance);
    }

    [Fact]
    public async Task SyncGovtSupplierPaymentsStrictAsync_PropagatesErrorMessage_WhenBankInsufficient()
    {
        var handler = new StubHandler(_ => new HttpResponseMessage(HttpStatusCode.BadRequest)
        {
            Content = new StringContent(
                """{"message":"Insufficient balance in 'BBK Corporate'. Available: 5.000 BHD."}""",
                Encoding.UTF8,
                "application/json")
        });

        var client = CreateClient(handler);
        var res = await client.SyncGovtSupplierPaymentsStrictAsync(
            "49",
            "Visa",
            7,
            new List<GovtFeeSyncItem>
            {
                new GovtFeeSyncItem(13.000m, null, "Direct Bank - BBK Corporate", "GOV-49", "INITIAL PAYMENT", "rk-1", SourceBankId: 3, PayImmediatelyFromBank: true)
            },
            CancellationToken.None);

        Assert.False(res.Success);
        Assert.Equal(400, res.StatusCode);
        Assert.Equal("Insufficient balance in 'BBK Corporate'. Available: 5.000 BHD.", res.ErrorMessage);
        Assert.Contains("\"payImmediatelyFromBank\":true", handler.LastRequestBody!, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("\"sourceBankId\":3", handler.LastRequestBody!, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task SyncGovtSupplierPaymentsStrictAsync_ReturnsApprovedPaymentDetails_WhenBankPaymentSucceeds()
    {
        var handler = new StubHandler(_ => new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent(
                """{"success":true,"payments":[{"paymentId":901,"rowKey":"rk-1","amount":13.000,"status":"Approved","documentNumber":"TXSPAY-0001","sourceBankId":3,"sourceBankName":"BBK Corporate"}]}""",
                Encoding.UTF8,
                "application/json")
        });

        var client = CreateClient(handler);
        var res = await client.SyncGovtSupplierPaymentsStrictAsync(
            "49",
            "Visa",
            7,
            new List<GovtFeeSyncItem>
            {
                new GovtFeeSyncItem(13.000m, null, "Direct Bank - BBK Corporate", "GOV-49", "INITIAL PAYMENT", "rk-1", SourceBankId: 3, PayImmediatelyFromBank: true)
            },
            CancellationToken.None);

        Assert.True(res.Success);
        Assert.Single(res.Payments);
        Assert.Equal(901L, res.Payments[0].PaymentId);
        Assert.Equal("Approved", res.Payments[0].Status);
        Assert.Equal(3L, res.Payments[0].SourceBankId);
        Assert.Equal("BBK Corporate", res.Payments[0].SourceBankName);
    }
}
