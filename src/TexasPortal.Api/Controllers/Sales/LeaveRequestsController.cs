using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using System;
using System.Collections.Generic;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using TexasPortal.Application.Common.Interfaces;
using TexasPortal.Application.Persistence;

namespace TexasPortal.Api.Controllers.Sales;

[ApiController]
[Authorize(Roles = "Salesman")]
[Route("api/sales/leave-requests")]
public sealed class LeaveRequestsController : ControllerBase
{
    private const string DefaultHrBaseUrl = "http://localhost:5030";
    private const string DefaultSyncKey = "730f173df8e40c2284961c1b7e1333610f4158e2a2954fc3c2cfd908b43ffb5b";

    private readonly IHttpClientFactory _httpClientFactory;
    private readonly IConfiguration _configuration;
    private readonly ICurrentUser _currentUser;
    private readonly ISalesPortalDbContext _db;

    public LeaveRequestsController(
        IHttpClientFactory httpClientFactory,
        IConfiguration configuration,
        ICurrentUser currentUser,
        ISalesPortalDbContext db)
    {
        _httpClientFactory = httpClientFactory;
        _configuration = configuration;
        _currentUser = currentUser;
        _db = db;
    }

    [HttpGet]
    public async Task<IActionResult> GetMyLeaveRequests(CancellationToken ct = default)
    {
        if (!_currentUser.IsAuthenticated || _currentUser.UserId is not { } userId)
            return Unauthorized();

        var user = await _db.Users.AsNoTracking().FirstOrDefaultAsync(u => u.Id == userId, ct);
        using var client = CreateHrClient();
        var qs = $"portalType=Sales&portalUserId={userId}" +
                 (string.IsNullOrWhiteSpace(user?.Email) ? string.Empty : $"&staffEmail={Uri.EscapeDataString(user.Email)}");
        var res = await client.GetAsync($"api/internal/leave-requests?{qs}", ct);
        return await ForwardJsonResponseAsync(res, ct);
    }

    [HttpPost]
    [RequestSizeLimit(25 * 1024 * 1024)]
    public async Task<IActionResult> SubmitLeaveRequest(
        [FromForm] string leaveType,
        [FromForm] string durationType,
        [FromForm] string? halfDaySession,
        [FromForm] DateTime startDate,
        [FromForm] DateTime? endDate,
        [FromForm] decimal? totalDays,
        [FromForm] string description,
        [FromForm] List<IFormFile>? proofs,
        CancellationToken ct = default)
    {
        if (!_currentUser.IsAuthenticated || _currentUser.UserId is not { } userId)
            return Unauthorized();

        var user = await _db.Users.AsNoTracking().FirstOrDefaultAsync(u => u.Id == userId, ct);
        var staffName = user?.Name ?? $"Sales User #{userId}";
        var staffEmail = user?.Email ?? string.Empty;

        using var form = new MultipartFormDataContent();
        form.Add(new StringContent("Sales"), "portalType");
        form.Add(new StringContent(userId.ToString()), "portalUserId");
        form.Add(new StringContent(staffName), "staffName");
        form.Add(new StringContent(staffEmail), "staffEmail");
        form.Add(new StringContent(leaveType ?? string.Empty), "leaveType");
        form.Add(new StringContent(durationType ?? string.Empty), "durationType");
        if (!string.IsNullOrWhiteSpace(halfDaySession))
            form.Add(new StringContent(halfDaySession), "halfDaySession");
        form.Add(new StringContent(startDate.ToString("yyyy-MM-dd")), "startDate");
        if (endDate.HasValue)
            form.Add(new StringContent(endDate.Value.ToString("yyyy-MM-dd")), "endDate");
        if (totalDays.HasValue)
            form.Add(new StringContent(totalDays.Value.ToString(System.Globalization.CultureInfo.InvariantCulture)), "totalDays");
        form.Add(new StringContent(description ?? string.Empty), "description");

        var disposables = new List<IDisposable>();
        try
        {
            if (proofs != null)
            {
                foreach (var file in proofs)
                {
                    if (file == null || file.Length <= 0) continue;
                    var stream = file.OpenReadStream();
                    disposables.Add(stream);
                    var content = new StreamContent(stream);
                    content.Headers.ContentType = new MediaTypeHeaderValue(
                        string.IsNullOrWhiteSpace(file.ContentType) ? "application/octet-stream" : file.ContentType);
                    form.Add(content, "proofs", file.FileName);
                }
            }

            using var client = CreateHrClient();
            var res = await client.PostAsync("api/internal/leave-requests", form, ct);
            return await ForwardJsonResponseAsync(res, ct);
        }
        finally
        {
            foreach (var d in disposables) d.Dispose();
        }
    }

    [HttpPut("{id:long}/cancel")]
    public async Task<IActionResult> CancelLeaveRequest([FromRoute] long id, CancellationToken ct = default)
    {
        if (!_currentUser.IsAuthenticated || _currentUser.UserId is not { } userId)
            return Unauthorized();

        var user = await _db.Users.AsNoTracking().FirstOrDefaultAsync(u => u.Id == userId, ct);
        using var client = CreateHrClient();
        var res = await client.PutAsJsonAsync(
            $"api/internal/leave-requests/{id}/cancel",
            new { portalType = "Sales", portalUserId = userId, staffEmail = user?.Email },
            ct);
        return await ForwardJsonResponseAsync(res, ct);
    }

    [HttpGet("{id:long}/proofs/{proofId:long}")]
    public async Task<IActionResult> ViewProof([FromRoute] long id, [FromRoute] long proofId, CancellationToken ct = default)
    {
        if (!_currentUser.IsAuthenticated) return Unauthorized();

        using var client = CreateHrClient();
        var res = await client.GetAsync($"api/internal/leave-requests/{id}/proofs/{proofId}", ct);
        if (!res.IsSuccessStatusCode)
            return StatusCode((int)res.StatusCode);

        var bytes = await res.Content.ReadAsByteArrayAsync(ct);
        var contentType = res.Content.Headers.ContentType?.MediaType ?? "application/octet-stream";
        var fileName = res.Content.Headers.ContentDisposition?.FileNameStar
            ?? res.Content.Headers.ContentDisposition?.FileName?.Trim('"')
            ?? $"proof-{proofId}";
        Response.Headers.Append("Content-Disposition", $"inline; filename=\"{fileName}\"");
        return File(bytes, contentType);
    }

    private HttpClient CreateHrClient()
    {
        var baseUrl = _configuration["HrPortal:BaseUrl"];
        if (string.IsNullOrWhiteSpace(baseUrl)) baseUrl = DefaultHrBaseUrl;
        var syncKey = _configuration["HrPortal:SyncKey"];
        if (string.IsNullOrWhiteSpace(syncKey)) syncKey = DefaultSyncKey;

        var client = _httpClientFactory.CreateClient();
        client.BaseAddress = new Uri(baseUrl.TrimEnd('/') + "/");
        client.Timeout = TimeSpan.FromSeconds(30);
        client.DefaultRequestHeaders.Add("X-SYNC-KEY", syncKey);
        return client;
    }

    private async Task<IActionResult> ForwardJsonResponseAsync(HttpResponseMessage res, CancellationToken ct)
    {
        var raw = await res.Content.ReadAsStringAsync(ct);
        if (res.IsSuccessStatusCode)
        {
            if (string.IsNullOrWhiteSpace(raw)) return Ok();
            return Content(raw, "application/json");
        }

        try
        {
            using var doc = JsonDocument.Parse(raw);
            return StatusCode((int)res.StatusCode, doc.RootElement.Clone());
        }
        catch
        {
            return StatusCode((int)res.StatusCode, new { Message = string.IsNullOrWhiteSpace(raw) ? $"HR Portal returned HTTP {(int)res.StatusCode}" : raw });
        }
    }
}
