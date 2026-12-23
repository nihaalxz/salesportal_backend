using System;
using System.Collections.Generic;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using TexasPortal.Application.Common.Interfaces;
using TexasPortal.Application.Sales.Visas;
using TexasPortal.Contracts.Sales.Visas;

namespace TexasPortal.Api.Controllers.Sales;

[ApiController]
[Authorize(Roles = "Salesman")]
[Route("api/sales/visa-assistant")]
[Produces("application/json")]
public sealed class VisaAssistantController : ControllerBase
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    private readonly IVisaAssistantService _assistantService;
    private readonly ICurrentUser _currentUser;

    public VisaAssistantController(
        IVisaAssistantService assistantService,
        ICurrentUser currentUser)
    {
        _assistantService = assistantService;
        _currentUser = currentUser;
    }

    private bool TryGetUserId(out long userId)
    {
        userId = 0;
        if (!_currentUser.IsAuthenticated || _currentUser.UserId is null) return false;
        userId = _currentUser.UserId.Value;
        return true;
    }

    [HttpPost("chat")]
    [ProducesResponseType(typeof(VisaAssistantChatResponse), 200)]
    [ProducesResponseType(400)]
    [ProducesResponseType(401)]
    [ProducesResponseType(403)]
    public async Task<IActionResult> Chat(
        [FromBody] VisaAssistantChatRequest? request,
        CancellationToken ct = default)
    {
        if (!TryGetUserId(out var userId)) return Unauthorized();
        if (request == null || string.IsNullOrWhiteSpace(request.Message))
        {
            return BadRequest(new { message = "Message is required." });
        }

        var response = await _assistantService.AskAsync(userId, request, ct);
        return Ok(response);
    }

    [HttpPost("chat/stream")]
    [Produces("text/event-stream")]
    public async Task ChatStream(
        [FromBody] VisaAssistantChatRequest? request,
        CancellationToken ct = default)
    {
        if (!TryGetUserId(out var userId))
        {
            Response.StatusCode = StatusCodes.Status401Unauthorized;
            return;
        }

        if (request == null || string.IsNullOrWhiteSpace(request.Message))
        {
            Response.StatusCode = StatusCodes.Status400BadRequest;
            return;
        }

        Response.ContentType = "text/event-stream";
        Response.Headers["Cache-Control"] = "no-cache";
        Response.Headers["X-Accel-Buffering"] = "no";

        await WriteSseEventAsync("status", new { message = "Reading your visa records..." }, ct);
        var result = await _assistantService.AskAsync(userId, request, ct);

        // Stream validated answer text in readable chunks while keeping verified structured cards authoritative
        var text = result.AnswerText ?? string.Empty;
        const int chunkSize = 48;
        for (int i = 0; i < text.Length && !ct.IsCancellationRequested; i += chunkSize)
        {
            var chunk = text.Substring(i, Math.Min(chunkSize, text.Length - i));
            await WriteSseEventAsync("chunk", new { text = chunk }, ct);
        }

        await WriteSseEventAsync("complete", result, ct);
    }

    private async Task WriteSseEventAsync(string eventName, object payload, CancellationToken ct)
    {
        var json = JsonSerializer.Serialize(payload, JsonOptions);
        var line = $"event: {eventName}\ndata: {json}\n\n";
        var bytes = Encoding.UTF8.GetBytes(line);
        await Response.Body.WriteAsync(bytes, ct);
        await Response.Body.FlushAsync(ct);
    }
}
