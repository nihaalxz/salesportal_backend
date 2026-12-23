using System;
using System.Collections.Generic;
using System.Net.Http;
using System.Net.Http.Json;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using TexasPortal.Application.Sales.Visas;

namespace TexasPortal.Infrastructure.Services;

public sealed class OperationalVisaAssistantClient : IOperationalVisaAssistantClient
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    private readonly IHttpClientFactory _httpClientFactory;
    private readonly IConfiguration _config;
    private readonly ILogger<OperationalVisaAssistantClient> _logger;

    public OperationalVisaAssistantClient(
        IHttpClientFactory httpClientFactory,
        IConfiguration config,
        ILogger<OperationalVisaAssistantClient> logger)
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

    public async Task<OperationalAiCompletionResult> CompleteAssistantTurnAsync(
        string systemPrompt,
        IReadOnlyList<AssistantPromptMessage> messages,
        bool expectJson = true,
        CancellationToken ct = default)
    {
        var baseUrl = BaseUrl;
        var apiKey = ApiKey;
        if (string.IsNullOrWhiteSpace(baseUrl) || string.IsNullOrWhiteSpace(apiKey))
        {
            _logger.LogWarning("Sales AI assistant skipped Operations inference: missing BaseUrl or InternalProjectionApiKey.");
            return new OperationalAiCompletionResult(false, false, "gemma4:e2b", string.Empty,
                "Internal Operations AI credentials are not configured.", 0);
        }

        var timeoutSec = int.TryParse(_config["VisaAssistant:TimeoutSeconds"], out var parsed)
            ? Math.Clamp(parsed, 5, 180)
            : 60;

        try
        {
            using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeoutCts.CancelAfter(TimeSpan.FromSeconds(timeoutSec));

            var client = _httpClientFactory.CreateClient(OperationalVisaStatusClient.HttpClientName);
            using var req = new HttpRequestMessage(HttpMethod.Post, $"{baseUrl}/api/internal/visa-status/ai-complete");
            req.Headers.Add("X-SALES-KEY", apiKey);
            req.Content = JsonContent.Create(new
            {
                SystemPrompt = systemPrompt,
                Messages = messages,
                ExpectJson = expectJson
            });

            using var resp = await client.SendAsync(req, timeoutCts.Token);
            if (!resp.IsSuccessStatusCode)
            {
                _logger.LogWarning("Operations AI completion returned HTTP {StatusCode}", (int)resp.StatusCode);
                return new OperationalAiCompletionResult(false, false, "gemma4:e2b", string.Empty,
                    $"Operations AI endpoint returned HTTP {(int)resp.StatusCode}.", 0);
            }

            var result = await resp.Content.ReadFromJsonAsync<OperationalAiCompletionResult>(JsonOptions, timeoutCts.Token);
            return result ?? new OperationalAiCompletionResult(false, false, "gemma4:e2b", string.Empty,
                "Empty response from Operations AI endpoint.", 0);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Operations AI completion unreachable or timed out.");
            return new OperationalAiCompletionResult(false, false, "gemma4:e2b", string.Empty,
                "Operations AI inference is temporarily unavailable.", 0);
        }
    }
}
