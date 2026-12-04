using System;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Configuration;
using TexasPortal.Application.Sales.Ocr;
using TexasPortal.Contracts.Sales.Ocr;

namespace TexasPortal.Infrastructure.Services.Ocr;

public sealed class HttpPassportOcrService : IPassportOcrService
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);
    private readonly IHttpClientFactory _httpClientFactory;
    private readonly IConfiguration _config;

    public HttpPassportOcrService(IHttpClientFactory httpClientFactory, IConfiguration config)
    {
        _httpClientFactory = httpClientFactory;
        _config = config;
    }

    private string BaseUrl =>
        (_config["PassportOcr:BaseUrl"] ?? "http://localhost:8090").TrimEnd('/');

    private int TimeoutSeconds =>
        int.TryParse(_config["PassportOcr:TimeoutSeconds"], out var t) && t > 0 ? t : 30;

    private HttpClient CreateClient(int timeoutSec)
    {
        var client = _httpClientFactory.CreateClient();
        client.Timeout = TimeSpan.FromSeconds(timeoutSec);
        var apiKey = _config["PassportOcr:ApiKey"];
        if (!string.IsNullOrWhiteSpace(apiKey))
            client.DefaultRequestHeaders.Add("X-Ocr-Api-Key", apiKey);
        return client;
    }

    public async Task<PassportOcrStatusResponse> GetStatusAsync(CancellationToken ct = default)
    {
        try
        {
            using var client = CreateClient(4);
            using var resp = await client.GetAsync($"{BaseUrl}/health", ct);
            resp.EnsureSuccessStatusCode();
            var raw = await resp.Content.ReadAsStringAsync(ct);
            using var doc = JsonDocument.Parse(raw);

            var rapid = doc.RootElement.TryGetProperty("engines", out var eng) &&
                        eng.TryGetProperty("rapidocr", out var r) && r.GetBoolean();
            var tess = doc.RootElement.TryGetProperty("engines", out var eng2) &&
                       eng2.TryGetProperty("tesseract", out var t) && t.GetBoolean();

            return new PassportOcrStatusResponse(true, BaseUrl, rapid, tess);
        }
        catch (Exception ex)
        {
            return new PassportOcrStatusResponse(
                IsAvailable: false,
                Endpoint: BaseUrl,
                RapidOcrReady: false,
                TesseractReady: false,
                Error: $"Passport OCR service unreachable at {BaseUrl}: {ex.Message}"
            );
        }
    }

    public async Task<PassportOcrResultDto> ExtractPassportAsync(
        byte[] fileBytes,
        string fileName,
        string? contentType,
        CancellationToken ct = default)
    {
        if (fileBytes == null || fileBytes.Length == 0)
            throw new ArgumentException("Uploaded passport file is empty.");

        using var client = CreateClient(TimeoutSeconds);
        using var form = new MultipartFormDataContent();
        using var fileContent = new ByteArrayContent(fileBytes);
        fileContent.Headers.ContentType = MediaTypeHeaderValue.Parse(
            string.IsNullOrWhiteSpace(contentType) ? "application/octet-stream" : contentType);
        form.Add(fileContent, "file", string.IsNullOrWhiteSpace(fileName) ? "passport.jpg" : fileName);

        HttpResponseMessage resp;
        string raw;
        try
        {
            resp = await client.PostAsync($"{BaseUrl}/ocr/passport", form, ct);
            raw = await resp.Content.ReadAsStringAsync(ct);
        }
        catch (TaskCanceledException) when (!ct.IsCancellationRequested)
        {
            throw new InvalidOperationException($"Passport OCR timed out after {TimeoutSeconds}s.");
        }
        catch (HttpRequestException ex)
        {
            throw new InvalidOperationException(
                $"Passport OCR sidecar is not reachable at {BaseUrl}. Ensure the passport-ocr container/service is running. Details: {ex.Message}");
        }

        using (resp)
        {
            if (!resp.IsSuccessStatusCode)
            {
                string errMsg = raw;
                try
                {
                    using var errDoc = JsonDocument.Parse(raw);
                    if (errDoc.RootElement.TryGetProperty("detail", out var d))
                        errMsg = d.GetString() ?? raw;
                }
                catch { }
                throw new InvalidOperationException($"Passport OCR failed ({(int)resp.StatusCode}): {errMsg}");
            }
        }

        var result = JsonSerializer.Deserialize<PassportOcrResultDto>(raw, JsonOptions)
            ?? throw new InvalidOperationException("Invalid response returned by Passport OCR service.");

        return result;
    }
}
