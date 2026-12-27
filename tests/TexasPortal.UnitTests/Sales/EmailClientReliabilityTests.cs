using System;
using System.Collections.Generic;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using TexasPortal.Domain.Entities;
using TexasPortal.Infrastructure.Persistence;
using TexasPortal.Infrastructure.Services.Email;
using Xunit;

namespace TexasPortal.UnitTests.Sales;

public sealed class EmailClientReliabilityTests
{
    private sealed class StubHandler : HttpMessageHandler
    {
        private readonly Func<HttpRequestMessage, int, Task<HttpResponseMessage>> _responder;
        private readonly Dictionary<string, int> _attemptsByKey = new(StringComparer.Ordinal);
        private readonly object _lock = new();

        public int TokenCallCount { get; private set; }
        public int PeakConcurrentMetadataCount { get; private set; }
        private int _inFlightMetadata;

        public StubHandler(Func<HttpRequestMessage, int, Task<HttpResponseMessage>> responder)
        {
            _responder = responder;
        }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var url = request.RequestUri!.ToString();
            bool isMetadata = url.Contains("/messages/", StringComparison.Ordinal) && url.Contains("format=metadata", StringComparison.Ordinal);

            int attempt;
            lock (_lock)
            {
                if (url.Contains("oauth2.googleapis.com/token", StringComparison.Ordinal))
                    TokenCallCount++;

                _attemptsByKey.TryGetValue(url, out var prev);
                attempt = prev + 1;
                _attemptsByKey[url] = attempt;

                if (isMetadata)
                {
                    _inFlightMetadata++;
                    if (_inFlightMetadata > PeakConcurrentMetadataCount)
                        PeakConcurrentMetadataCount = _inFlightMetadata;
                }
            }

            try
            {
                return await _responder(request, attempt);
            }
            finally
            {
                if (isMetadata)
                {
                    lock (_lock)
                    {
                        _inFlightMetadata--;
                    }
                }
            }
        }
    }

    private sealed class HandlerHttpClientFactory(HttpMessageHandler handler) : IHttpClientFactory
    {
        public HttpClient CreateClient(string name) => new(handler, disposeHandler: false);
    }

    private static (SalesPortalDbContext Db, IConfiguration Config, AesEmailCredentialProtector Protector) CreateContext()
    {
        var db = new SalesPortalDbContext(new DbContextOptionsBuilder<SalesPortalDbContext>()
            .UseInMemoryDatabase($"EmailRel_{Guid.NewGuid()}")
            .Options);
        var config = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Jwt:Key"] = "UnitTestSigningKeyMustBeAtLeast32CharsLong!",
                ["EmailIntegration:Google:ClientId"] = "cid",
                ["EmailIntegration:Google:ClientSecret"] = "secret"
            })
            .Build();
        return (db, config, new AesEmailCredentialProtector(config));
    }

    [Fact]
    public async Task GmailClient_Retries429RateLimit_AndSerializesTokenRefresh()
    {
        var (db, config, protector) = CreateContext();
        await using var _ = db;

        var account = new UserEmailAccount
        {
            Id = 501,
            UserId = 10,
            Provider = "Google",
            Preset = "google_oauth",
            EmailAddress = "sales@gmail.com",
            EncryptedAccessToken = protector.Protect("expired-token"),
            EncryptedRefreshToken = protector.Protect("refresh-tok"),
            TokenExpiresAtUtc = DateTime.UtcNow.AddMinutes(-5),
            IsActive = true,
            IsDefault = true
        };
        db.UserEmailAccountsDbSet.Add(account);
        await db.SaveChangesAsync();

        var handler = new StubHandler(async (req, attempt) =>
        {
            var url = req.RequestUri!.ToString();
            if (url.Contains("oauth2.googleapis.com/token"))
            {
                await Task.Delay(25);
                return new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent("{\"access_token\":\"fresh-token\",\"expires_in\":3600}", Encoding.UTF8, "application/json")
                };
            }
            if (url.Contains("/labels/"))
            {
                return new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent("{\"messagesUnread\":2,\"messagesTotal\":4}", Encoding.UTF8, "application/json")
                };
            }
            if (url.Contains("/messages?labelIds="))
            {
                return new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent("{\"messages\":[{\"id\":\"m1\"},{\"id\":\"m2\"}],\"resultSizeEstimate\":2}", Encoding.UTF8, "application/json")
                };
            }
            if (url.Contains("/messages/m2") && attempt == 1)
            {
                return new HttpResponseMessage(HttpStatusCode.TooManyRequests);
            }
            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(
                    "{\"threadId\":\"t1\",\"snippet\":\"Hi\",\"labelIds\":[\"INBOX\"],\"payload\":{\"headers\":[{\"name\":\"Subject\",\"value\":\"Hello\"},{\"name\":\"From\",\"value\":\"Client <c@test.com>\"}]}}",
                    Encoding.UTF8, "application/json")
            };
        });

        var client = new GmailApiEmailClient(new HandlerHttpClientFactory(handler), protector, db, config);

        // Concurrent calls with expired token should refresh exactly once and retry 429 on m2 cleanly
        var foldersTask = client.GetFoldersAsync(account);
        var listTask = client.ListMessagesAsync(account, "inbox", 1, 25, null);
        await Task.WhenAll(foldersTask, listTask);

        Assert.Equal(1, handler.TokenCallCount);
        Assert.Equal(2, listTask.Result.Items.Count);
        Assert.Equal(2, foldersTask.Result.InboxUnread);
    }

    [Fact]
    public async Task GmailClient_CapsConcurrentMetadataFetches()
    {
        var (db, config, protector) = CreateContext();
        await using var _ = db;

        var account = new UserEmailAccount
        {
            Id = 502,
            UserId = 10,
            Provider = "Google",
            Preset = "google_oauth",
            EmailAddress = "sales@gmail.com",
            EncryptedAccessToken = protector.Protect("valid-token"),
            TokenExpiresAtUtc = DateTime.UtcNow.AddHours(1),
            IsActive = true,
            IsDefault = true
        };

        var msgEntries = new List<string>();
        for (int i = 1; i <= 12; i++) msgEntries.Add($"{{\"id\":\"m{i}\"}}");
        var listJson = $"{{\"messages\":[{string.Join(",", msgEntries)}],\"resultSizeEstimate\":12}}";

        var handler = new StubHandler(async (req, _) =>
        {
            var url = req.RequestUri!.ToString();
            if (url.Contains("/messages?labelIds="))
            {
                return new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent(listJson, Encoding.UTF8, "application/json")
                };
            }
            await Task.Delay(25);
            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(
                    "{\"threadId\":\"t\",\"snippet\":\"S\",\"labelIds\":[\"INBOX\"],\"payload\":{\"headers\":[{\"name\":\"Subject\",\"value\":\"Sub\"},{\"name\":\"From\",\"value\":\"a@test.com\"}]}}",
                    Encoding.UTF8, "application/json")
            };
        });

        var client = new GmailApiEmailClient(new HandlerHttpClientFactory(handler), protector, db, config);
        var res = await client.ListMessagesAsync(account, "inbox", 1, 25, null);

        Assert.Equal(12, res.Items.Count);
        Assert.InRange(handler.PeakConcurrentMetadataCount, 1, 5);
    }
}
