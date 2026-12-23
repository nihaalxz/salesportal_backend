using System;
using System.Collections.Generic;
using System.Net;
using System.Net.Http;
using System.Net.Http.Json;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using TexasPortal.Application.Sales.Visas;
using TexasPortal.Contracts.Sales.Visas;

namespace TexasPortal.Infrastructure.Services;

public sealed class VisaCheckerHttpClient : IVisaCheckerHttpClient
{
    public const string HttpClientName = "TexasVisaCheckerClient";
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    private readonly IHttpClientFactory _httpClientFactory;
    private readonly IConfiguration _config;
    private readonly ILogger<VisaCheckerHttpClient> _logger;

    public VisaCheckerHttpClient(
        IHttpClientFactory httpClientFactory,
        IConfiguration config,
        ILogger<VisaCheckerHttpClient> logger)
    {
        _httpClientFactory = httpClientFactory;
        _config = config;
        _logger = logger;
    }

    public async Task<VisaCheckerGatewayResult> CheckLiveAsync(
        VisaCheckerGatewayRequest request,
        CancellationToken ct = default)
    {
        var baseUrl = _config["LiveVisaChecker:BaseUrl"]?.Trim().TrimEnd('/');
        var apiKey = _config["LiveVisaChecker:ApiKey"];
        var officialUrl = _config["LiveVisaChecker:OfficialEnquiryUrl"] ?? "https://www.evisa.gov.bh/VISA/visaInput?nav=E01&E01=e";

        if (string.IsNullOrWhiteSpace(baseUrl) || string.IsNullOrWhiteSpace(apiKey))
        {
            _logger.LogWarning("Live visa checker client refused call: missing BaseUrl or internal ApiKey configuration.");
            return new VisaCheckerGatewayResult(
                false, "VerificationRequired", null, null, officialUrl, DateTime.UtcNow, 0,
                true, false, "CHECKER_CREDENTIALS_MISSING",
                "Live visa checker credentials are not configured. Please use the official Bahrain eVisa portal link.",
                officialUrl, null);
        }

        var timeoutSec = int.TryParse(_config["LiveVisaChecker:TimeoutSeconds"], out var parsedSec)
            ? Math.Clamp(parsedSec, 10, 300)
            : 60;

        try
        {
            using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeoutCts.CancelAfter(TimeSpan.FromSeconds(timeoutSec));

            var client = _httpClientFactory.CreateClient(HttpClientName);
            using var httpReq = new HttpRequestMessage(HttpMethod.Post, $"{baseUrl}/internal/visa-check");
            httpReq.Headers.Add("X-INTERNAL-KEY", apiKey);
            httpReq.Content = JsonContent.Create(request);

            using var resp = await client.SendAsync(httpReq, timeoutCts.Token);
            if (resp.StatusCode == HttpStatusCode.TooManyRequests)
            {
                return new VisaCheckerGatewayResult(
                    false, "RateLimited", null, null, officialUrl, DateTime.UtcNow, 0,
                    false, false, "RATE_LIMITED",
                    "Government visa check service is rate-limited right now.", officialUrl, null);
            }

            if (!resp.IsSuccessStatusCode)
            {
                _logger.LogWarning("Live visa checker returned HTTP {StatusCode} for {AppRef}",
                    (int)resp.StatusCode, request.ApplicationReference);
                return new VisaCheckerGatewayResult(
                    false, "WebsiteUnavailable", null, null, officialUrl, DateTime.UtcNow, 0,
                    false, false, $"HTTP_{(int)resp.StatusCode}",
                    "Live visa checker service is temporarily unavailable.", officialUrl, null);
            }

            var parsed = await resp.Content.ReadFromJsonAsync<VisaCheckerGatewayResult>(JsonOptions, timeoutCts.Token);
            return parsed ?? new VisaCheckerGatewayResult(
                false, "UnrecognizedResponse", null, null, officialUrl, DateTime.UtcNow, 0,
                false, false, "EMPTY_RESPONSE",
                "Live visa checker returned an empty response.", officialUrl, null);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (OperationCanceledException)
        {
            return new VisaCheckerGatewayResult(
                false, "Timeout", null, null, officialUrl, DateTime.UtcNow, timeoutSec * 1000L,
                false, false, "TIMEOUT",
                $"Live government visa check timed out after {timeoutSec}s.", officialUrl, null);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Live visa checker unreachable for {AppRef}", request.ApplicationReference);
            return new VisaCheckerGatewayResult(
                false, "WebsiteUnavailable", null, null, officialUrl, DateTime.UtcNow, 0,
                false, false, "SERVICE_UNREACHABLE",
                "Live visa checker service is currently unreachable.", officialUrl, null);
        }
    }
}
