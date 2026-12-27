using System;
using System.Collections.Generic;
using System.IO;
using System.Net.Http;
using System.Net.Sockets;
using System.Threading;
using System.Threading.Tasks;
using MailKit;
using MailKit.Net.Imap;
using MailKit.Net.Smtp;
using MailKit.Security;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Logging;
using TexasPortal.Application.Common.Interfaces;
using TexasPortal.Application.Sales.Email;
using TexasPortal.Contracts.Sales.Email;

namespace TexasPortal.Api.Controllers.Sales;

[ApiController]
[Authorize(Roles = "Salesman")]
[Route("api/sales/email")]
[Produces("application/json")]
public sealed class EmailController : ControllerBase
{
    private readonly IEmailService _emailService;
    private readonly IAiEmailDraftService _aiDraftService;
    private readonly ICurrentUser _currentUser;
    private readonly IWebHostEnvironment _env;
    private readonly ILogger<EmailController> _logger;

    public EmailController(
        IEmailService emailService,
        IAiEmailDraftService aiDraftService,
        ICurrentUser currentUser,
        IWebHostEnvironment env,
        ILogger<EmailController> logger)
    {
        _emailService = emailService;
        _aiDraftService = aiDraftService;
        _currentUser = currentUser;
        _env = env;
        _logger = logger;
    }

    private IActionResult MapEmailException(Exception ex, string title, long userId)
    {
        if (ex is OperationCanceledException && HttpContext?.RequestAborted.IsCancellationRequested == true)
        {
            _logger.LogDebug("Email operation '{Title}' cancelled by client for UserId={UserId}", title, userId);
            return StatusCode(499);
        }

        _logger.LogError(ex, "Email operation '{Title}' failed for UserId={UserId}", title, userId);
        return ex switch
        {
            ArgumentException or FormatException or MimeKit.ParseException =>
                Problem(detail: ex.Message, statusCode: StatusCodes.Status400BadRequest, title: title),
            AuthenticationException =>
                Problem(detail: $"Email server authentication failed: {ex.Message}", statusCode: StatusCodes.Status400BadRequest, title: title),
            SmtpCommandException or SmtpProtocolException =>
                Problem(detail: $"SMTP error: {ex.Message}", statusCode: StatusCodes.Status502BadGateway, title: title),
            ImapCommandException or ImapProtocolException =>
                Problem(detail: $"IMAP error: {ex.Message}", statusCode: StatusCodes.Status502BadGateway, title: title),
            SslHandshakeException =>
                Problem(detail: $"Email server TLS/SSL handshake failed: {ex.Message}", statusCode: StatusCodes.Status502BadGateway, title: title),
            ServiceNotConnectedException or ServiceNotAuthenticatedException =>
                Problem(detail: $"Mail server connection dropped unexpectedly: {ex.Message}", statusCode: StatusCodes.Status502BadGateway, title: title),
            OperationCanceledException or TimeoutException =>
                Problem(detail: "Mail server request timed out. Please try again.", statusCode: StatusCodes.Status504GatewayTimeout, title: title),
            IOException or SocketException or HttpRequestException =>
                Problem(detail: $"Unable to reach mail server: {ex.Message}", statusCode: StatusCodes.Status502BadGateway, title: title),
            InvalidOperationException =>
                Problem(detail: ex.Message, statusCode: StatusCodes.Status400BadRequest, title: title),
            _ =>
                Problem(detail: $"Email operation failed: {ex.Message}", statusCode: StatusCodes.Status500InternalServerError, title: title)
        };
    }

    private bool TryGetUserId(out long userId)
    {
        userId = 0;
        if (!_currentUser.IsAuthenticated || _currentUser.UserId is null) return false;
        userId = _currentUser.UserId.Value;
        return true;
    }

    [HttpGet("account")]
    public async Task<IActionResult> GetAccountStatus([FromQuery] long? accountId = null, CancellationToken ct = default)
    {
        if (!TryGetUserId(out var userId)) return Unauthorized();
        var res = await _emailService.GetAccountStatusAsync(userId, accountId, ct);
        return Ok(res);
    }

    [HttpPost("account/{accountId:long}/default")]
    public async Task<IActionResult> SetDefaultAccount([FromRoute] long accountId, CancellationToken ct = default)
    {
        if (!TryGetUserId(out var userId)) return Unauthorized();
        try
        {
            var res = await _emailService.SetDefaultAccountAsync(userId, accountId, ct);
            return Ok(res);
        }
        catch (InvalidOperationException ex)
        {
            return Problem(detail: ex.Message, statusCode: StatusCodes.Status404NotFound, title: "Account Not Found");
        }
    }

    [HttpGet("oauth/google/start")]
    public async Task<IActionResult> StartGoogleOAuth([FromQuery] string? frontendOrigin, CancellationToken ct)
    {
        if (!TryGetUserId(out var userId)) return Unauthorized();
        try
        {
            var res = await _emailService.StartGoogleOAuthAsync(userId, frontendOrigin, ct);
            return Ok(res);
        }
        catch (InvalidOperationException ex)
        {
            return Problem(detail: ex.Message, statusCode: StatusCodes.Status400BadRequest, title: "Google OAuth Unavailable");
        }
    }

    [AllowAnonymous]
    [HttpGet("oauth/google/callback")]
    public async Task<IActionResult> GoogleOAuthCallback([FromQuery] string? code, [FromQuery] string? state, [FromQuery] string? error, CancellationToken ct)
    {
        if (!string.IsNullOrWhiteSpace(error))
            return BadRequest(new { Message = $"Google authorization failed: {error}" });
        if (string.IsNullOrWhiteSpace(code) || string.IsNullOrWhiteSpace(state))
            return BadRequest(new { Message = "Missing OAuth code or state." });

        try
        {
            var redirectUrl = await _emailService.HandleGoogleOAuthCallbackAsync(code, state, ct);
            return Redirect(redirectUrl);
        }
        catch (Exception ex)
        {
            return Problem(detail: ex.Message, statusCode: StatusCodes.Status400BadRequest, title: "Google OAuth Callback Failed");
        }
    }

    [HttpPost("account/imap")]
    public async Task<IActionResult> ConnectImapAccount([FromBody] ConnectImapAccountRequest request, CancellationToken ct)
    {
        if (!TryGetUserId(out var userId)) return Unauthorized();
        try
        {
            var res = await _emailService.ConnectImapAccountAsync(userId, request, ct);
            return Ok(res);
        }
        catch (Exception ex)
        {
            return Problem(detail: ex.Message, statusCode: StatusCodes.Status400BadRequest, title: "Email Connection Failed");
        }
    }

    [HttpGet("ai/status")]
    public async Task<IActionResult> GetAiStatus(CancellationToken ct = default)
    {
        if (!TryGetUserId(out _)) return Unauthorized();
        var res = await _aiDraftService.GetStatusAsync(ct);
        return Ok(res);
    }

    [HttpPost("ai/draft")]
    public async Task<IActionResult> GenerateAiDraft([FromBody] AiDraftEmailRequest request, CancellationToken ct = default)
    {
        if (!TryGetUserId(out _)) return Unauthorized();
        try
        {
            var senderName = User?.Identity?.Name;
            var res = await _aiDraftService.GenerateDraftAsync(request, senderName, ct);
            return Ok(res);
        }
        catch (InvalidOperationException ex)
        {
            return Problem(detail: ex.Message, statusCode: StatusCodes.Status400BadRequest, title: "AI Draft Failed");
        }
    }

    [HttpDelete("account")]
    public async Task<IActionResult> DisconnectAccount([FromQuery] long? accountId = null, CancellationToken ct = default)
    {
        if (!TryGetUserId(out var userId)) return Unauthorized();
        await _emailService.DisconnectAccountAsync(userId, accountId, ct);
        return NoContent();
    }

    [HttpGet("folders")]
    public async Task<IActionResult> GetFolders([FromQuery] long? accountId = null, CancellationToken ct = default)
    {
        if (!TryGetUserId(out var userId)) return Unauthorized();
        try
        {
            var res = await _emailService.GetFoldersAsync(userId, accountId, ct);
            return Ok(res);
        }
        catch (Exception ex)
        {
            return MapEmailException(ex, "Load Folders Failed", userId);
        }
    }

    [HttpGet("messages")]
    public async Task<IActionResult> ListMessages(
        [FromQuery] string folder = "inbox",
        [FromQuery] int page = 1,
        [FromQuery] int pageSize = 25,
        [FromQuery] string? q = null,
        [FromQuery] long? accountId = null,
        CancellationToken ct = default)
    {
        if (!TryGetUserId(out var userId)) return Unauthorized();
        page = Math.Max(1, page);
        pageSize = Math.Clamp(pageSize, 1, 50);
        try
        {
            var res = await _emailService.ListMessagesAsync(userId, folder, page, pageSize, q, accountId, ct);
            return Ok(res);
        }
        catch (Exception ex)
        {
            return MapEmailException(ex, "List Messages Failed", userId);
        }
    }

    [HttpGet("messages/{folder}/{messageId}")]
    public async Task<IActionResult> GetMessage(
        [FromRoute] string folder,
        [FromRoute] string messageId,
        [FromQuery] bool markAsRead = true,
        [FromQuery] long? accountId = null,
        CancellationToken ct = default)
    {
        if (!TryGetUserId(out var userId)) return Unauthorized();
        try
        {
            var res = await _emailService.GetMessageAsync(userId, folder, messageId, markAsRead, accountId, ct);
            return res == null ? NotFound() : Ok(res);
        }
        catch (Exception ex)
        {
            return MapEmailException(ex, "Load Message Failed", userId);
        }
    }

    [HttpGet("messages/{folder}/{messageId}/attachments/{attachmentId}")]
    public async Task<IActionResult> DownloadAttachment(
        [FromRoute] string folder,
        [FromRoute] string messageId,
        [FromRoute] string attachmentId,
        [FromQuery] long? accountId = null,
        CancellationToken ct = default)
    {
        if (!TryGetUserId(out var userId)) return Unauthorized();
        try
        {
            var res = await _emailService.GetAttachmentAsync(userId, folder, messageId, attachmentId, accountId, ct);
            if (res == null) return NotFound();
            return File(res.Value.Content, res.Value.ContentType, res.Value.FileName);
        }
        catch (Exception ex)
        {
            return MapEmailException(ex, "Download Attachment Failed", userId);
        }
    }

    [HttpPost("messages/send")]
    [RequestSizeLimit(25 * 1024 * 1024)]
    public async Task<IActionResult> SendMessage(
        [FromForm] string to,
        [FromForm] string? cc,
        [FromForm] string? bcc,
        [FromForm] string subject,
        [FromForm] string? htmlBody,
        [FromForm] string? textBody,
        [FromForm] string? inReplyTo,
        [FromForm] string? threadId,
        [FromForm] string? draftIdToDelete,
        [FromForm] List<IFormFile>? attachments,
        [FromQuery] long? accountId = null,
        CancellationToken ct = default)
    {
        if (!TryGetUserId(out var userId)) return Unauthorized();
        try
        {
            var uploads = await ReadAttachmentsAsync(attachments, ct);
            await _emailService.SendMessageAsync(
                userId,
                new SendEmailCommandRequest(to, cc, bcc, subject, htmlBody, textBody, inReplyTo, threadId, draftIdToDelete, uploads),
                accountId,
                ct);
            return Ok(new { Sent = true });
        }
        catch (Exception ex)
        {
            return MapEmailException(ex, "Send Email Failed", userId);
        }
    }

    [HttpPost("drafts")]
    [RequestSizeLimit(25 * 1024 * 1024)]
    public async Task<IActionResult> SaveDraft(
        [FromForm] string? draftId,
        [FromForm] string? to,
        [FromForm] string? cc,
        [FromForm] string? bcc,
        [FromForm] string? subject,
        [FromForm] string? htmlBody,
        [FromForm] string? textBody,
        [FromForm] List<IFormFile>? attachments,
        [FromQuery] long? accountId = null,
        CancellationToken ct = default)
    {
        if (!TryGetUserId(out var userId)) return Unauthorized();
        try
        {
            var uploads = await ReadAttachmentsAsync(attachments, ct);
            var res = await _emailService.SaveDraftAsync(
                userId,
                new SaveDraftCommandRequest(draftId, to, cc, bcc, subject, htmlBody, textBody, uploads),
                accountId,
                ct);
            return Ok(res);
        }
        catch (Exception ex)
        {
            return MapEmailException(ex, "Save Draft Failed", userId);
        }
    }

    [HttpPatch("messages/{folder}/{messageId}/flags")]
    public async Task<IActionResult> UpdateFlags(
        [FromRoute] string folder,
        [FromRoute] string messageId,
        [FromBody] UpdateEmailFlagsRequest request,
        [FromQuery] long? accountId = null,
        CancellationToken ct = default)
    {
        if (!TryGetUserId(out var userId)) return Unauthorized();
        try
        {
            await _emailService.UpdateFlagsAsync(userId, folder, messageId, request, accountId, ct);
            return NoContent();
        }
        catch (Exception ex)
        {
            return MapEmailException(ex, "Update Email Flags Failed", userId);
        }
    }

    [HttpPost("messages/{folder}/{messageId}/trash")]
    public async Task<IActionResult> MoveToTrash(
        [FromRoute] string folder,
        [FromRoute] string messageId,
        [FromQuery] long? accountId = null,
        CancellationToken ct = default)
    {
        if (!TryGetUserId(out var userId)) return Unauthorized();
        try
        {
            await _emailService.MoveToTrashAsync(userId, folder, messageId, accountId, ct);
            return NoContent();
        }
        catch (Exception ex)
        {
            return MapEmailException(ex, "Move Email to Trash Failed", userId);
        }
    }

    [HttpDelete("messages/{folder}/{messageId}")]
    public async Task<IActionResult> DeletePermanently(
        [FromRoute] string folder,
        [FromRoute] string messageId,
        [FromQuery] long? accountId = null,
        CancellationToken ct = default)
    {
        if (!TryGetUserId(out var userId)) return Unauthorized();
        try
        {
            await _emailService.DeletePermanentlyAsync(userId, folder, messageId, accountId, ct);
            return NoContent();
        }
        catch (Exception ex)
        {
            return MapEmailException(ex, "Delete Email Failed", userId);
        }
    }

    [HttpGet("signatures")]
    public async Task<IActionResult> GetSignatures(CancellationToken ct = default)
    {
        if (!TryGetUserId(out var userId)) return Unauthorized();
        var items = await _emailService.GetSignaturesAsync(userId, ct);
        return Ok(items);
    }

    [HttpPost("signatures")]
    public async Task<IActionResult> CreateSignature([FromBody] UpsertEmailSignatureRequest request, CancellationToken ct = default)
    {
        if (!TryGetUserId(out var userId)) return Unauthorized();
        try
        {
            var created = await _emailService.CreateSignatureAsync(userId, request, ct);
            return Ok(created);
        }
        catch (Exception ex)
        {
            return MapEmailException(ex, "Create Signature Failed", userId);
        }
    }

    [HttpPut("signatures/{signatureId:long}")]
    public async Task<IActionResult> UpdateSignature(
        [FromRoute] long signatureId,
        [FromBody] UpsertEmailSignatureRequest request,
        CancellationToken ct = default)
    {
        if (!TryGetUserId(out var userId)) return Unauthorized();
        try
        {
            var updated = await _emailService.UpdateSignatureAsync(userId, signatureId, request, ct);
            return Ok(updated);
        }
        catch (Exception ex)
        {
            return MapEmailException(ex, "Update Signature Failed", userId);
        }
    }

    [HttpPost("signatures/{signatureId:long}/default")]
    public async Task<IActionResult> SetDefaultSignature([FromRoute] long signatureId, CancellationToken ct = default)
    {
        if (!TryGetUserId(out var userId)) return Unauthorized();
        try
        {
            var items = await _emailService.SetDefaultSignatureAsync(userId, signatureId, ct);
            return Ok(items);
        }
        catch (Exception ex)
        {
            return MapEmailException(ex, "Set Default Signature Failed", userId);
        }
    }

    [HttpDelete("signatures/{signatureId:long}")]
    public async Task<IActionResult> DeleteSignature([FromRoute] long signatureId, CancellationToken ct = default)
    {
        if (!TryGetUserId(out var userId)) return Unauthorized();
        await _emailService.DeleteSignatureAsync(userId, signatureId, ct);
        return NoContent();
    }

    [HttpPost("signatures/upload-image")]
    [Consumes("multipart/form-data")]
    [RequestSizeLimit(20 * 1024 * 1024)]
    public async Task<IActionResult> UploadSignatureImage(IFormFile? file, CancellationToken ct = default)
    {
        if (!TryGetUserId(out _)) return Unauthorized();
        if (file == null || file.Length == 0)
            return BadRequest(new { message = "No image file was uploaded." });

        try
        {
            var saved = await DocumentUploadHelper.SaveValidatedImageAsync(file, "email_signatures", _env.WebRootPath, ct);
            return Ok(new UploadEmailSignatureImageResponse(saved.RelativePath, saved.OriginalFileName, saved.FileSizeBytes));
        }
        catch (ArgumentException ex)
        {
            return BadRequest(new { message = ex.Message });
        }
    }

    private static async Task<IReadOnlyList<EmailAttachmentUpload>> ReadAttachmentsAsync(List<IFormFile>? files, CancellationToken ct)
    {
        if (files == null || files.Count == 0) return Array.Empty<EmailAttachmentUpload>();
        var list = new List<EmailAttachmentUpload>(files.Count);
        foreach (var f in files)
        {
            if (f.Length <= 0) continue;
            using var ms = new MemoryStream();
            await f.CopyToAsync(ms, ct);
            list.Add(new EmailAttachmentUpload(f.FileName, f.ContentType ?? "application/octet-stream", ms.ToArray()));
        }
        return list;
    }
}
