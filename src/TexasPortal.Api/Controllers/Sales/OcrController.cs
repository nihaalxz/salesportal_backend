using System;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using TexasPortal.Application.Sales.Ocr;
using TexasPortal.Infrastructure.Services.Ocr;

namespace TexasPortal.Api.Controllers.Sales;

[ApiController]
[Authorize(Roles = "Salesman")]
[Route("api/sales/ocr")]
[Produces("application/json")]
public sealed class OcrController : ControllerBase
{
    private static readonly string[] AllowedExtensions = { ".jpg", ".jpeg", ".png", ".webp", ".pdf" };
    private readonly IPassportOcrService _ocrService;

    public OcrController(IPassportOcrService ocrService)
    {
        _ocrService = ocrService;
    }

    [HttpGet("passport/status")]
    public async Task<IActionResult> GetStatus(CancellationToken ct = default)
    {
        var res = await _ocrService.GetStatusAsync(ct);
        return Ok(res);
    }

    [HttpPost("passport")]
    [RequestSizeLimit(15 * 1024 * 1024)]
    public async Task<IActionResult> ExtractPassport(IFormFile? file, CancellationToken ct = default)
    {
        if (file == null || file.Length == 0)
            return Problem(detail: "Please select a passport image or PDF file.", statusCode: StatusCodes.Status400BadRequest, title: "Invalid File");

        var ext = Path.GetExtension(file.FileName ?? "").ToLowerInvariant();
        if (!AllowedExtensions.Contains(ext))
            return Problem(detail: "Unsupported file type. Upload a JPG, PNG, WEBP, or PDF passport copy.", statusCode: StatusCodes.Status400BadRequest, title: "Unsupported Format");

        using var ms = new MemoryStream();
        await file.CopyToAsync(ms, ct);
        var bytes = ms.ToArray();

        try
        {
            var result = await _ocrService.ExtractPassportAsync(bytes, file.FileName, file.ContentType, ct);
            return Ok(result);
        }
        catch (PassportOcrTransientException ex)
        {
            return Problem(detail: ex.Message, statusCode: StatusCodes.Status503ServiceUnavailable, title: "Passport Scanner Busy");
        }
        catch (InvalidOperationException ex)
        {
            return Problem(detail: ex.Message, statusCode: StatusCodes.Status400BadRequest, title: "Passport OCR Failed");
        }
        catch (ArgumentException ex)
        {
            return Problem(detail: ex.Message, statusCode: StatusCodes.Status400BadRequest, title: "Invalid Passport File");
        }
    }
}
