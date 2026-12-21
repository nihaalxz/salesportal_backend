using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using QuestPDF.Fluent;
using TexasPortal.Application.Common.Interfaces;
using TexasPortal.Application.Sales.Itineraries;
using TexasPortal.Contracts.Common;
using TexasPortal.Contracts.Sales.Itineraries;
using TexasPortal.Infrastructure.Pdf;

namespace TexasPortal.Api.Controllers.Sales;

[ApiController]
[Authorize(Roles = "Salesman")]
[Route("api/sales/itineraries")]
[Produces("application/json")]
public sealed class ItinerariesController : ControllerBase
{
    private readonly ItineraryService _itineraryService;
    private readonly ICurrentUser _currentUser;
    private readonly IWebHostEnvironment _env;

    public ItinerariesController(
        ItineraryService itineraryService,
        ICurrentUser currentUser,
        IWebHostEnvironment env)
    {
        _itineraryService = itineraryService;
        _currentUser = currentUser;
        _env = env;
    }

    private bool TryGetUserId(out long userId)
    {
        userId = 0;
        if (!_currentUser.IsAuthenticated || _currentUser.UserId is null) return false;
        userId = _currentUser.UserId.Value;
        return true;
    }

    [HttpGet]
    [ProducesResponseType(typeof(PagedResponse<ItinerarySummaryResponse>), 200)]
    [ProducesResponseType(400), ProducesResponseType(401)]
    public async Task<IActionResult> GetItineraries(
        [FromQuery] int page = 1,
        [FromQuery] int pageSize = 10,
        [FromQuery] string? searchTerm = null,
        [FromQuery] string? status = null,
        [FromQuery] bool? isTemplate = null,
        [FromQuery] long? headId = null,
        CancellationToken ct = default)
    {
        if (!TryGetUserId(out var userId)) return Unauthorized();
        if (page < 1 || pageSize is < 1 or > 100) return BadRequest("Invalid paging parameters.");

        var result = await _itineraryService.GetItinerariesAsync(userId, page, pageSize, searchTerm, status, isTemplate, headId, ct);
        return Ok(result);
    }

    [HttpGet("{idOrDoc}")]
    [ProducesResponseType(typeof(ItineraryDetailResponse), 200)]
    [ProducesResponseType(404), ProducesResponseType(401)]
    public async Task<IActionResult> GetItineraryById(string idOrDoc, CancellationToken ct = default)
    {
        if (!TryGetUserId(out var userId)) return Unauthorized();

        var result = await _itineraryService.GetByIdAsync(userId, idOrDoc, ct);
        return result == null ? NotFound("Itinerary not found.") : Ok(result);
    }

    [HttpPost]
    [ProducesResponseType(typeof(ItineraryDetailResponse), 201)]
    [ProducesResponseType(422), ProducesResponseType(401)]
    public async Task<IActionResult> CreateItinerary([FromBody] UpsertItineraryRequest request, CancellationToken ct = default)
    {
        if (!TryGetUserId(out var userId)) return Unauthorized();

        var result = await _itineraryService.CreateAsync(userId, request, ct);
        return result.Status switch
        {
            ItineraryMutationStatus.Success => Created($"/api/sales/itineraries/{result.Response!.Id}", result.Response),
            ItineraryMutationStatus.ValidationError => ValidationProblem(new ValidationProblemDetails(result.Errors!)),
            _ => StatusCode(500, "Failed to create itinerary.")
        };
    }

    [HttpPut("{id:long}")]
    [ProducesResponseType(typeof(ItineraryDetailResponse), 200)]
    [ProducesResponseType(404), ProducesResponseType(422), ProducesResponseType(401)]
    public async Task<IActionResult> UpdateItinerary(long id, [FromBody] UpsertItineraryRequest request, CancellationToken ct = default)
    {
        if (!TryGetUserId(out var userId)) return Unauthorized();

        var result = await _itineraryService.UpdateAsync(userId, id, request, ct);
        return result.Status switch
        {
            ItineraryMutationStatus.Success => Ok(result.Response),
            ItineraryMutationStatus.ValidationError => ValidationProblem(new ValidationProblemDetails(result.Errors!)),
            ItineraryMutationStatus.NotFound => NotFound("Itinerary not found."),
            _ => StatusCode(500, "Failed to update itinerary.")
        };
    }

    [HttpPost("{id:long}/duplicate")]
    [ProducesResponseType(typeof(ItineraryDetailResponse), 201)]
    [ProducesResponseType(404), ProducesResponseType(401)]
    public async Task<IActionResult> DuplicateItinerary(
        long id,
        [FromBody] DuplicateItineraryRequest? request = null,
        CancellationToken ct = default)
    {
        if (!TryGetUserId(out var userId)) return Unauthorized();

        var result = await _itineraryService.DuplicateAsync(userId, id, request, ct);
        return result.Status switch
        {
            ItineraryMutationStatus.Success => Created($"/api/sales/itineraries/{result.Response!.Id}", result.Response),
            ItineraryMutationStatus.NotFound => NotFound("Itinerary not found."),
            _ => StatusCode(500, "Failed to duplicate itinerary.")
        };
    }

    [HttpPost("{id:long}/status")]
    [ProducesResponseType(typeof(ItineraryDetailResponse), 200)]
    [ProducesResponseType(404), ProducesResponseType(422), ProducesResponseType(401)]
    public async Task<IActionResult> UpdateItineraryStatus(
        long id,
        [FromBody] UpdateItineraryStatusRequest request,
        CancellationToken ct = default)
    {
        if (!TryGetUserId(out var userId)) return Unauthorized();

        var result = await _itineraryService.UpdateStatusAsync(userId, id, request.Status, ct);
        return result.Status switch
        {
            ItineraryMutationStatus.Success => Ok(result.Response),
            ItineraryMutationStatus.ValidationError => ValidationProblem(new ValidationProblemDetails(result.Errors!)),
            ItineraryMutationStatus.NotFound => NotFound("Itinerary not found."),
            _ => StatusCode(500, "Failed to update status.")
        };
    }

    [HttpDelete("{id:long}")]
    [ProducesResponseType(204)]
    [ProducesResponseType(404), ProducesResponseType(401)]
    public async Task<IActionResult> DeleteItinerary(long id, CancellationToken ct = default)
    {
        if (!TryGetUserId(out var userId)) return Unauthorized();

        var deleted = await _itineraryService.DeleteAsync(userId, id, ct);
        return deleted ? NoContent() : NotFound("Itinerary not found.");
    }

    [HttpGet("{idOrDoc}/pdf")]
    [Produces("application/pdf")]
    [ProducesResponseType(typeof(FileContentResult), 200)]
    [ProducesResponseType(404), ProducesResponseType(401)]
    public async Task<IActionResult> GetItineraryPdf(string idOrDoc, CancellationToken ct = default)
    {
        if (!TryGetUserId(out var userId)) return Unauthorized();

        var detail = await _itineraryService.GetByIdAsync(userId, idOrDoc, ct);
        if (detail == null) return NotFound("Itinerary not found.");

        var pdfDoc = new ItineraryPdfDocument(detail, _env.WebRootPath);
        var pdfBytes = pdfDoc.GeneratePdf();
        return File(pdfBytes, "application/pdf", $"{detail.DocumentNumber}.pdf");
    }

    [HttpPost("upload-image")]
    [Consumes("multipart/form-data")]
    [RequestSizeLimit(20 * 1024 * 1024)]
    [ProducesResponseType(200)]
    [ProducesResponseType(400), ProducesResponseType(401)]
    public async Task<IActionResult> UploadItineraryImage([FromForm] IFormFile? file, CancellationToken ct = default)
    {
        if (!TryGetUserId(out _)) return Unauthorized();
        if (file == null || file.Length == 0)
        {
            return BadRequest(new { message = "No image file was uploaded." });
        }

        try
        {
            var saved = await DocumentUploadHelper.SaveValidatedImageAsync(file, "itinerary_images", _env.WebRootPath, ct);
            return Ok(new
            {
                url = saved.RelativePath,
                fileName = saved.OriginalFileName,
                contentType = saved.ContentType,
                size = saved.FileSizeBytes
            });
        }
        catch (ArgumentException ex)
        {
            return BadRequest(new { message = ex.Message });
        }
    }
}
