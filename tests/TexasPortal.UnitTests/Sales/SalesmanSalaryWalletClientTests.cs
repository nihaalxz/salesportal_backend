using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Configuration;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using TexasPortal.Contracts.Sales.Dashboard;
using TexasPortal.Infrastructure.Services;
using Xunit;

namespace TexasPortal.UnitTests.Sales;

public class SalesmanSalaryWalletClientTests
{
    private sealed class StubHttpMessageHandler : HttpMessageHandler
    {
        private readonly Func<HttpRequestMessage, HttpResponseMessage> _handler;

        public HttpRequestMessage? LastRequest { get; private set; }

        public StubHttpMessageHandler(Func<HttpRequestMessage, HttpResponseMessage> handler)
        {
            _handler = handler;
        }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            LastRequest = request;
            return Task.FromResult(_handler(request));
        }
    }

    private sealed class StubHttpClientFactory : IHttpClientFactory
    {
        private readonly HttpMessageHandler _handler;

        public StubHttpClientFactory(HttpMessageHandler handler)
        {
            _handler = handler;
        }

        public HttpClient CreateClient(string name) => new HttpClient(_handler, disposeHandler: false);
    }

    private static AgentsApiClient CreateClient(HttpMessageHandler handler)
    {
        var config = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["AccountsPortal:BaseUrl"] = "http://localhost:5002",
                ["AccountsPortal:ApiKey"] = "test_ops_key_123"
            })
            .Build();

        return new AgentsApiClient(new StubHttpClientFactory(handler), config, new MemoryCache(new MemoryCacheOptions()));
    }

    [Fact]
    public async Task GetStaffSalaryWalletAsync_ReturnsProfileAndTransactions_WhenAccountsPortalReturnsOk()
    {
        var payload = new
        {
            Profile = new SalesmanSalaryProfileSummaryResponse(
                SalaryProfileId: 12,
                PortalType: "Sales",
                PortalUserId: 7,
                EmployeeName: "Ali Salesman",
                EmployeeEmail: "ali@texas.com",
                EmployeeCode: "SAL-007",
                BasicSalary: 400m,
                DefaultMonthlyIncentive: 50m,
                Currency: "BHD",
                Wallet: -450m,
                WalletStatus: "Owed",
                EffectiveFrom: new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc),
                Status: "Active",
                LastAccruedMonth: 11,
                LastAccruedYear: 2026,
                LastTransactionAt: new DateTime(2026, 11, 30, 12, 0, 0, DateTimeKind.Utc),
                Designation: "Sales Executive"),
            Transactions = new List<SalesmanSalaryWalletTransactionResponse>
            {
                new(
                    Id: 91,
                    SalaryProfileId: 12,
                    TransactionType: "MonthlyAccrual",
                    Amount: -450m,
                    BalanceBefore: 0m,
                    BalanceAfter: -450m,
                    PayrollMonth: 11,
                    PayrollYear: 2026,
                    SalaryPaymentId: null,
                    FinancialTransactionId: null,
                    Description: "Nov 2026 salary accrual",
                    Remarks: null,
                    CreatedBy: 1,
                    CreatedAt: new DateTime(2026, 11, 30, 12, 0, 0, DateTimeKind.Utc))
            }
        };

        var handler = new StubHttpMessageHandler(_ => new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent(JsonSerializer.Serialize(payload), Encoding.UTF8, "application/json")
        });

        var client = CreateClient(handler);

        var result = await client.GetStaffSalaryWalletAsync(7, "ali@texas.com", month: 11, year: 2026, type: "MonthlyAccrual");

        Assert.NotNull(result);
        Assert.True(result!.HasProfile);
        Assert.NotNull(result.Profile);
        Assert.Equal("SAL-007", result.Profile!.EmployeeCode);
        Assert.Equal(-450m, result.Profile.Wallet);
        Assert.Single(result.Transactions);
        Assert.Equal("MonthlyAccrual", result.Transactions[0].TransactionType);

        Assert.NotNull(handler.LastRequest);
        var url = handler.LastRequest!.RequestUri!.ToString();
        Assert.Contains("/api/public/payroll/staff-wallet?", url);
        Assert.Contains("portalType=Sales", url);
        Assert.Contains("portalUserId=7", url);
        Assert.Contains("email=ali%40texas.com", url);
        Assert.Contains("month=11", url);
        Assert.Contains("year=2026", url);
        Assert.Contains("type=MonthlyAccrual", url);
        Assert.Equal("test_ops_key_123", handler.LastRequest.Headers.GetValues("X-OPS-KEY").Single());
    }

    [Fact]
    public async Task GetStaffSalaryWalletAsync_ReturnsHasProfileFalse_WhenAccountsPortalReturnsNotFound()
    {
        var handler = new StubHttpMessageHandler(_ => new HttpResponseMessage(HttpStatusCode.NotFound));
        var client = CreateClient(handler);

        var result = await client.GetStaffSalaryWalletAsync(99, "missing@texas.com");

        Assert.NotNull(result);
        Assert.False(result!.HasProfile);
        Assert.Null(result.Profile);
        Assert.Empty(result.Transactions);
    }
}
