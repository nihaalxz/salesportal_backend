using System;
using System.Collections.Generic;
using System.Linq;
using System.Net.Http;
using System.Net.Http.Json;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using TexasPortal.Application.Sales.Visas;

namespace TexasPortal.Infrastructure.Services;

public sealed class OperationalVisaStatusClient : IOperationalVisaStatusClient
{
    public const string HttpClientName = "OperationalVisaStatusClient";
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    private readonly IHttpClientFactory _httpClientFactory;
    private readonly IConfiguration _config;
    private readonly ILogger<OperationalVisaStatusClient> _logger;

    public OperationalVisaStatusClient(
        IHttpClientFactory httpClientFactory,
        IConfiguration config,
        ILogger<OperationalVisaStatusClient> logger)
    {
        _httpClientFactory = httpClientFactory;
        _config = config;
        _logger = logger;
    }

    private string? BaseUrl
    {
        get
        {
            var raw = _config["OperationalPortal:BaseUrl"];
            return string.IsNullOrWhiteSpace(raw) ? null : raw.TrimEnd('/');
        }
    }

    private string? ApiKey =>
        !string.IsNullOrWhiteSpace(_config["OperationalPortal:InternalProjectionApiKey"])
            ? _config["OperationalPortal:InternalProjectionApiKey"]
            : _config["OperationalPortal:ApiKey"];

    public async Task<OperationsProjectionLookupResult> GetVisaStatusProjectionAsync(
        long applicationId,
        CancellationToken ct = default)
    {
        var baseUrl = BaseUrl;
        var apiKey = ApiKey;
        if (applicationId <= 0 || string.IsNullOrWhiteSpace(baseUrl) || string.IsNullOrWhiteSpace(apiKey))
        {
            if (applicationId > 0 && (string.IsNullOrWhiteSpace(baseUrl) || string.IsNullOrWhiteSpace(apiKey)))
            {
                _logger.LogWarning("Operations visa status projection client skipped call: missing required BaseUrl or InternalProjectionApiKey.");
            }
            return new OperationsProjectionLookupResult(false, null);
        }

        try
        {
            using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeoutCts.CancelAfter(TimeSpan.FromMilliseconds(2500));

            var client = _httpClientFactory.CreateClient(HttpClientName);
            using var req = new HttpRequestMessage(HttpMethod.Get, $"{baseUrl}/api/internal/visa-status/{applicationId}");
            req.Headers.Add("X-SALES-KEY", apiKey);

            using var resp = await client.SendAsync(req, timeoutCts.Token);
            if (!resp.IsSuccessStatusCode)
            {
                _logger.LogWarning("Operations visa status projection returned HTTP {StatusCode} for Visa#{Id}",
                    (int)resp.StatusCode, applicationId);
                return new OperationsProjectionLookupResult(false, null);
            }

            var projection = await resp.Content.ReadFromJsonAsync<OperationsVisaStatusProjectionDto>(JsonOptions, timeoutCts.Token);
            return new OperationsProjectionLookupResult(projection != null, projection);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Operations visa status projection unreachable for Visa#{Id}", applicationId);
            return new OperationsProjectionLookupResult(false, null);
        }
    }

    public async Task<OperationsBatchLookupResult> GetVisaStatusBatchAsync(
        IReadOnlyCollection<long> applicationIds,
        CancellationToken ct = default)
    {
        var ids = applicationIds.Where(id => id > 0).Distinct().Take(100).ToList();
        if (ids.Count == 0)
        {
            return new OperationsBatchLookupResult(true, new Dictionary<long, OperationsVisaStatusBatchDto>());
        }

        var baseUrl = BaseUrl;
        var apiKey = ApiKey;
        if (string.IsNullOrWhiteSpace(baseUrl) || string.IsNullOrWhiteSpace(apiKey))
        {
            _logger.LogWarning("Operations visa status batch client skipped call: missing required BaseUrl or InternalProjectionApiKey.");
            return new OperationsBatchLookupResult(false, new Dictionary<long, OperationsVisaStatusBatchDto>());
        }

        try
        {
            using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeoutCts.CancelAfter(TimeSpan.FromMilliseconds(2500));

            var client = _httpClientFactory.CreateClient(HttpClientName);
            var idsQuery = string.Join(",", ids);
            using var req = new HttpRequestMessage(HttpMethod.Get, $"{baseUrl}/api/internal/visa-status/batch?ids={idsQuery}");
            req.Headers.Add("X-SALES-KEY", apiKey);

            using var resp = await client.SendAsync(req, timeoutCts.Token);
            if (!resp.IsSuccessStatusCode)
            {
                _logger.LogWarning("Operations batch visa status returned HTTP {StatusCode}", (int)resp.StatusCode);
                return new OperationsBatchLookupResult(false, new Dictionary<long, OperationsVisaStatusBatchDto>());
            }

            var list = await resp.Content.ReadFromJsonAsync<List<OperationsVisaStatusBatchDto>>(JsonOptions, timeoutCts.Token)
                ?? new List<OperationsVisaStatusBatchDto>();

            var map = list.GroupBy(i => i.EntityId).ToDictionary(g => g.Key, g => g.First());
            return new OperationsBatchLookupResult(true, map);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Operations batch visa status unreachable.");
            return new OperationsBatchLookupResult(false, new Dictionary<long, OperationsVisaStatusBatchDto>());
        }
    }
}
