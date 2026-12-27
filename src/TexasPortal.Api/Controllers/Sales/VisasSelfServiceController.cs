using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using TexasPortal.Application.Common.Interfaces;
using TexasPortal.Application.Persistence;
using TexasPortal.Application.Sales.Visas;
using TexasPortal.Contracts.Common;
using TexasPortal.Contracts.Sales.Visas;

namespace TexasPortal.Api.Controllers.Sales;

[ApiController]
[Authorize(Roles = "Salesman")]
[Route("api/sales/visas")]
[Produces("application/json")]
public sealed class VisasSelfServiceController : ControllerBase
{
    private readonly IVisaSelfServiceService _selfService;
    private readonly IBahrainLiveVisaService _liveVisaService;
    private readonly ICurrentUser _currentUser;
    private readonly ISalesPortalDbContext _writeDb;

    public VisasSelfServiceController(
        IVisaSelfServiceService selfService,
        IBahrainLiveVisaService liveVisaService,
        ICurrentUser currentUser,
        ISalesPortalDbContext writeDb)
    {
        _selfService = selfService;
        _liveVisaService = liveVisaService;
        _currentUser = currentUser;
        _writeDb = writeDb;
    }

    private bool TryGetUserId(out long userId)
    {
        userId = 0;
        if (!_currentUser.IsAuthenticated || _currentUser.UserId is null) return false;
        userId = _currentUser.UserId.Value;
        return true;
    }

    [HttpGet("system-tracked")]
    [HttpGet("ai-tracked")]
    [ProducesResponseType(typeof(AiTrackedVisaListResponse), 200)]
    [ProducesResponseType(400), ProducesResponseType(401)]
    public async Task<IActionResult> GetAiTrackedVisas(
        [FromQuery] string? aiStatus = null,
        [FromQuery] string? searchTerm = null,
        [FromQuery] int page = 1,
        [FromQuery] int pageSize = 20,
        [FromQuery] long? headId = null,
        [FromQuery] long? agentId = null,
        CancellationToken ct = default)
    {
        if (!TryGetUserId(out var userId)) return Unauthorized();
        if (page < 1 || pageSize is < 1 or > 100)
            return BadRequest(new { message = "Invalid paging parameters." });

        Response.Headers["Cache-Control"] = "no-store";
        var result = await _selfService.GetAiTrackedVisasAsync(userId, aiStatus, searchTerm, page, pageSize, ct, headId, agentId);
        return Ok(result);
    }

    [HttpPatch("{id:long}/shared-to-customer")]
    [ProducesResponseType(typeof(UpdateVisaSharedToCustomerResponse), 200)]
    [ProducesResponseType(400), ProducesResponseType(401), ProducesResponseType(403), ProducesResponseType(404)]
    public async Task<IActionResult> UpdateSharedToCustomer(
        [FromRoute] long id,
        [FromBody] UpdateVisaSharedToCustomerRequest request,
        CancellationToken ct = default)
    {
        if (!TryGetUserId(out var userId)) return Unauthorized();
        if (request == null) return BadRequest(new { message = "Request body is required." });

        var app = await _writeDb.SalesVisaApplications.FirstOrDefaultAsync(x => x.Id == id, ct);
        if (app == null) return NotFound(new { message = "Visa application not found." });
        if (app.UserId != userId) return Forbid();

        var nowUtc = DateTime.UtcNow;
        app.SharedToCustomer = request.SharedToCustomer;
        app.SharedToCustomerAtUtc = request.SharedToCustomer ? nowUtc : null;
        app.SharedToCustomerByUserId = request.SharedToCustomer ? userId : null;
        app.UpdatedAt = nowUtc;

        await _writeDb.SaveChangesAsync(ct);

        return Ok(new UpdateVisaSharedToCustomerResponse(
            ApplicationId: app.Id,
            SharedToCustomer: app.SharedToCustomer,
            SharedToCustomerAtUtc: app.SharedToCustomerAtUtc.HasValue
                ? DateTime.SpecifyKind(app.SharedToCustomerAtUtc.Value, DateTimeKind.Utc)
                : null));
    }

    [HttpGet("{id:long}/status-summary")]
    [ProducesResponseType(typeof(VisaConsolidatedStatusSummaryResponse), 200)]
    [ProducesResponseType(401), ProducesResponseType(403), ProducesResponseType(404)]
    public async Task<IActionResult> GetStatusSummary([FromRoute] long id, CancellationToken ct = default)
    {
        if (!TryGetUserId(out var userId)) return Unauthorized();

        try
        {
            var summary = await _selfService.GetStatusSummaryAsync(userId, id, ct);
            return summary == null ? NotFound(new { message = "Visa application not found." }) : Ok(summary);
        }
        catch (UnauthorizedAccessException)
        {
            return Forbid();
        }
    }

    [HttpGet("{id:long}/status-history")]
    [ProducesResponseType(typeof(PagedResponse<VisaTimelineEntryDto>), 200)]
    [ProducesResponseType(400), ProducesResponseType(401), ProducesResponseType(403), ProducesResponseType(404)]
    public async Task<IActionResult> GetStatusHistory(
        [FromRoute] long id,
        [FromQuery] int page = 1,
        [FromQuery] int pageSize = 20,
        CancellationToken ct = default)
    {
        if (!TryGetUserId(out var userId)) return Unauthorized();
        if (page < 1 || pageSize is < 1 or > 100)
            return BadRequest(new { message = "Invalid paging parameters." });

        try
        {
            var history = await _selfService.GetStatusHistoryAsync(userId, id, page, pageSize, ct);
            return history == null ? NotFound(new { message = "Visa application not found." }) : Ok(history);
        }
        catch (UnauthorizedAccessException)
        {
            return Forbid();
        }
    }

    [HttpGet("{id:long}/customer-reply")]
    [ProducesResponseType(typeof(VisaCustomerReplyResponse), 200)]
    [ProducesResponseType(401), ProducesResponseType(403), ProducesResponseType(404)]
    public async Task<IActionResult> GetCustomerReply(
        [FromRoute] long id,
        [FromQuery] string? template = null,
        CancellationToken ct = default)
    {
        if (!TryGetUserId(out var userId)) return Unauthorized();

        try
        {
            var reply = await _selfService.GetCustomerReplyAsync(userId, id, template, ct);
            return reply == null ? NotFound(new { message = "Visa application not found." }) : Ok(reply);
        }
        catch (UnauthorizedAccessException)
        {
            return Forbid();
        }
    }

    [HttpGet("status-summaries")]
    [ProducesResponseType(typeof(IReadOnlyList<VisaBatchStatusIndicatorDto>), 200)]
    [ProducesResponseType(401)]
    public async Task<IActionResult> GetBatchStatusSummaries(
        [FromQuery] string? ids = null,
        CancellationToken ct = default)
    {
        if (!TryGetUserId(out var userId)) return Unauthorized();
        if (string.IsNullOrWhiteSpace(ids))
        {
            return Ok(Array.Empty<VisaBatchStatusIndicatorDto>());
        }

        var idList = new List<long>();
        foreach (var part in ids.Split(',', StringSplitOptions.RemoveEmptyEntries))
        {
            if (long.TryParse(part.Trim(), out var parsed) && parsed > 0)
            {
                idList.Add(parsed);
            }
        }

        var items = await _selfService.GetBatchStatusIndicatorsAsync(userId, idList, ct);
        return Ok(items);
    }

    [HttpPost("{id:long}/live-status")]
    [ProducesResponseType(typeof(LiveVisaStatusResponse), 200)]
    [ProducesResponseType(401), ProducesResponseType(403), ProducesResponseType(404)]
    public async Task<IActionResult> CheckLiveStatus(
        [FromRoute] long id,
        [FromBody] LiveVisaStatusRequest? request = null,
        CancellationToken ct = default)
    {
        if (!TryGetUserId(out var userId)) return Unauthorized();

        Response.Headers["Cache-Control"] = "no-store";
        try
        {
            var result = await _liveVisaService.CheckLiveStatusAsync(userId, id, request?.ApplicantId, null, ct);
            return result == null ? NotFound(new { message = "Visa application not found." }) : Ok(result);
        }
        catch (UnauthorizedAccessException)
        {
            return Forbid();
        }
    }

    [HttpPost("{id:long}/live-status/stream")]
    [Produces("text/event-stream")]
    public async Task CheckLiveStatusStream(
        [FromRoute] long id,
        [FromBody] LiveVisaStatusRequest? request = null,
        CancellationToken ct = default)
    {
        if (!TryGetUserId(out var userId))
        {
            Response.StatusCode = 401;
            return;
        }

        Response.ContentType = "text/event-stream";
        Response.Headers["Cache-Control"] = "no-store";
        Response.Headers["X-Accel-Buffering"] = "no";

        async Task WriteEventAsync(string eventName, object payload)
        {
            var json = System.Text.Json.JsonSerializer.Serialize(payload, new System.Text.Json.JsonSerializerOptions(System.Text.Json.JsonSerializerDefaults.Web));
            var bytes = System.Text.Encoding.UTF8.GetBytes($"event: {eventName}\ndata: {json}\n\n");
            await Response.Body.WriteAsync(bytes, ct);
            await Response.Body.FlushAsync(ct);
        }

        try
        {
            var result = await _liveVisaService.CheckLiveStatusAsync(
                userId,
                id,
                request?.ApplicantId,
                async step => await WriteEventAsync("progress", step),
                ct);

            if (result == null)
            {
                await WriteEventAsync("error", new { message = "Visa application not found." });
                return;
            }

            await WriteEventAsync("complete", result);
        }
        catch (UnauthorizedAccessException)
        {
            await WriteEventAsync("error", new { message = "Unauthorized access." });
        }
    }
}
