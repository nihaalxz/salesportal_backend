using System;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using TexasPortal.Application.Sales.Ocr;
using TexasPortal.Contracts.Sales.Ocr;

namespace TexasPortal.Infrastructure.Services.Ocr;

/// <summary>
/// Routes IPassportOcrService calls according to PassportOcr:Provider ("Gemini" default, or "Sidecar"),
/// with optional fallback from Gemini to the legacy HTTP OCR sidecar when PassportOcr:Gemini:FallbackToSidecar is true.
/// </summary>
public sealed class RoutingPassportOcrService : IPassportOcrService
{
    private readonly GeminiPassportOcrService _gemini;
    private readonly HttpPassportOcrService _sidecar;
    private readonly IConfiguration _config;
    private readonly ILogger<RoutingPassportOcrService> _logger;

    public RoutingPassportOcrService(
        GeminiPassportOcrService gemini,
        HttpPassportOcrService sidecar,
        IConfiguration config,
        ILogger<RoutingPassportOcrService> logger)
    {
        _gemini = gemini;
        _sidecar = sidecar;
        _config = config;
        _logger = logger;
    }

    private bool UseSidecarPrimary =>
        string.Equals(_config["PassportOcr:Provider"]?.Trim(), "Sidecar", StringComparison.OrdinalIgnoreCase);

    private bool FallbackToSidecar =>
        bool.TryParse(_config["PassportOcr:Gemini:FallbackToSidecar"], out var enabled) && enabled;

    public Task<PassportOcrStatusResponse> GetStatusAsync(CancellationToken ct = default)
        => UseSidecarPrimary ? _sidecar.GetStatusAsync(ct) : _gemini.GetStatusAsync(ct);

    public async Task<PassportOcrResultDto> ExtractPassportAsync(
        byte[] fileBytes,
        string fileName,
        string? contentType,
        CancellationToken ct = default)
    {
        if (UseSidecarPrimary)
            return await _sidecar.ExtractPassportAsync(fileBytes, fileName, contentType, ct);

        try
        {
            return await _gemini.ExtractPassportAsync(fileBytes, fileName, contentType, ct);
        }
        catch (Exception ex) when (FallbackToSidecar && ex is not ArgumentException)
        {
            _logger.LogWarning(ex, "Gemini passport OCR failed; falling back to HTTP OCR sidecar.");
            return await _sidecar.ExtractPassportAsync(fileBytes, fileName, contentType, ct);
        }
    }
}
