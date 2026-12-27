using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Sockets;
using System.Threading;
using System.Threading.Tasks;
using MailKit;
using MailKit.Net.Imap;
using MailKit.Net.Smtp;
using MailKit.Search;
using MailKit.Security;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.Logging;
using MimeKit;
using TexasPortal.Application.Sales.Email;
using TexasPortal.Contracts.Sales.Email;
using TexasPortal.Domain.Entities;

namespace TexasPortal.Infrastructure.Services.Email;

public sealed class ImapSmtpEmailClient : IEmailProviderClient
{
    private const int ClientTimeoutMs = 25_000;
    private const int TransientRetryDelayMs = 250;
    private static readonly ConcurrentDictionary<long, SemaphoreSlim> AccountLocks = new();
    private readonly IEmailCredentialProtector _protector;
    private readonly ILogger<ImapSmtpEmailClient> _logger;
    private readonly string? _webRootPath;

    public ImapSmtpEmailClient(
        IEmailCredentialProtector protector,
        ILogger<ImapSmtpEmailClient> logger,
        IWebHostEnvironment? env = null)
    {
        _protector = protector;
        _logger = logger;
        _webRootPath = env?.WebRootPath;
    }

    private static SecureSocketOptions ResolveSslOptions(int port, bool useSsl, int startTlsPort) =>
        useSsl
            ? (port == startTlsPort ? SecureSocketOptions.StartTls : SecureSocketOptions.SslOnConnect)
            : SecureSocketOptions.StartTlsWhenAvailable;

    private async Task<ImapClient> ConnectImapAsync(UserEmailAccount account, CancellationToken ct)
    {
        var password = _protector.Unprotect(account.EncryptedPassword ?? "");
        var client = new ImapClient
        {
            Timeout = ClientTimeoutMs,
            // CRL/OCSP network checks frequently stall inside containers against mail hosts.
            CheckCertificateRevocation = false
        };
        try
        {
            var port = account.ImapPort ?? 993;
            var sslOption = ResolveSslOptions(port, account.ImapUseSsl, 143);
            await client.ConnectAsync(account.ImapHost, port, sslOption, ct);
            await client.AuthenticateAsync(account.EmailAddress, password, ct);
            return client;
        }
        catch
        {
            client.Dispose();
            throw;
        }
    }

    private static bool IsTransientMailException(Exception ex) =>
        ex is IOException or SocketException or ImapProtocolException or SmtpProtocolException
            or ServiceNotConnectedException or ServiceNotAuthenticatedException or SslHandshakeException;

    private static bool IsSameFolder(IMailFolder? a, IMailFolder? b) =>
        a != null && b != null && string.Equals(a.FullName, b.FullName, StringComparison.OrdinalIgnoreCase);

    private static async Task SafeCloseAndDisconnectAsync(ImapClient client, IMailFolder? openFolder = null)
    {
        using var graceCts = new CancellationTokenSource(TimeSpan.FromSeconds(2));
        if (openFolder != null && openFolder.IsOpen)
        {
            try { await openFolder.CloseAsync(false, graceCts.Token); } catch { }
        }
        if (client.IsConnected)
        {
            try { await client.DisconnectAsync(true, graceCts.Token); } catch { }
        }
    }

    private static async Task SafeDisconnectSmtpAsync(SmtpClient smtp)
    {
        if (!smtp.IsConnected) return;
        using var graceCts = new CancellationTokenSource(TimeSpan.FromSeconds(2));
        try { await smtp.DisconnectAsync(true, graceCts.Token); } catch { }
    }

    private async Task<T> ExecuteImapAsync<T>(
        UserEmailAccount account,
        Func<ImapClient, Task<T>> action,
        CancellationToken ct)
    {
        var gate = account.Id > 0
            ? AccountLocks.GetOrAdd(account.Id, static _ => new SemaphoreSlim(1, 1))
            : null;

        if (gate != null)
            await gate.WaitAsync(ct);

        try
        {
            for (int attempt = 0; ; attempt++)
            {
                using var client = await ConnectImapAsync(account, ct);
                try
                {
                    var result = await action(client);
                    await SafeCloseAndDisconnectAsync(client);
                    return result;
                }
                catch (Exception ex) when (attempt == 0 && !ct.IsCancellationRequested && IsTransientMailException(ex))
                {
                    _logger.LogWarning(ex, "Transient IMAP failure for {Email}; retrying once.", account.EmailAddress);
                    await SafeCloseAndDisconnectAsync(client);
                    await Task.Delay(TransientRetryDelayMs, ct);
                }
                catch
                {
                    await SafeCloseAndDisconnectAsync(client);
                    throw;
                }
            }
        }
        finally
        {
            gate?.Release();
        }
    }

    public async Task TestConnectionAsync(UserEmailAccount account, string plainPassword, CancellationToken ct = default)
    {
        using var imap = new ImapClient
        {
            Timeout = ClientTimeoutMs,
            CheckCertificateRevocation = false
        };
        var imapPort = account.ImapPort ?? 993;
        var imapSsl = ResolveSslOptions(imapPort, account.ImapUseSsl, 143);
        await imap.ConnectAsync(account.ImapHost, imapPort, imapSsl, ct);
        await imap.AuthenticateAsync(account.EmailAddress, plainPassword, ct);
        await SafeCloseAndDisconnectAsync(imap);

        using var smtp = new SmtpClient
        {
            Timeout = ClientTimeoutMs,
            CheckCertificateRevocation = false
        };
        var smtpPort = account.SmtpPort ?? 465;
        var smtpSsl = ResolveSslOptions(smtpPort, account.SmtpUseSsl, 587);
        await smtp.ConnectAsync(account.SmtpHost, smtpPort, smtpSsl, ct);
        await smtp.AuthenticateAsync(account.EmailAddress, plainPassword, ct);
        await SafeDisconnectSmtpAsync(smtp);
    }

    private static IMailFolder? TryGetSpecialFolder(ImapClient client, SpecialFolder specialFolder)
    {
        try
        {
            return client.GetFolder(specialFolder);
        }
        catch
        {
            return null;
        }
    }

    private static IMailFolder ResolveFolder(ImapClient client, string folder)
    {
        var norm = (folder ?? "inbox").Trim().ToLowerInvariant();
        if (norm == "sent")
            return TryGetSpecialFolder(client, SpecialFolder.Sent) ?? TryFindFolder(client, "Sent", "Sent Items", "Sent Messages", "INBOX.Sent") ?? client.Inbox;
        if (norm == "drafts")
            return TryGetSpecialFolder(client, SpecialFolder.Drafts) ?? TryFindFolder(client, "Drafts", "Draft", "INBOX.Drafts") ?? client.Inbox;
        if (norm == "trash")
            return TryGetSpecialFolder(client, SpecialFolder.Trash) ?? TryFindFolder(client, "Trash", "Deleted Items", "Bin", "Deleted", "INBOX.Trash") ?? client.Inbox;
        if (norm == "starred")
            return TryGetSpecialFolder(client, SpecialFolder.Flagged) ?? client.Inbox;
        return client.Inbox;
    }

    private static IMailFolder? TryFindFolder(ImapClient client, params string[] names)
    {
        try
        {
            var candidates = new List<IMailFolder>();
            if (client.PersonalNamespaces.Count > 0)
            {
                var personal = client.GetFolder(client.PersonalNamespaces[0]);
                candidates.AddRange(personal.GetSubfolders(false));
            }
            if (client.Inbox != null)
            {
                candidates.AddRange(client.Inbox.GetSubfolders(false));
            }
            foreach (var name in names)
            {
                var match = candidates.FirstOrDefault(f =>
                    f.Name.Equals(name, StringComparison.OrdinalIgnoreCase) ||
                    f.FullName.Equals(name, StringComparison.OrdinalIgnoreCase));
                if (match != null) return match;
            }
        }
        catch { }
        return null;
    }

    public Task<EmailFoldersResponse> GetFoldersAsync(UserEmailAccount account, CancellationToken ct = default) =>
        ExecuteImapAsync(account, async client =>
        {
            await client.Inbox.OpenAsync(FolderAccess.ReadOnly, ct);
            var unreadUids = await client.Inbox.SearchAsync(SearchQuery.NotSeen, ct);
            int inboxUnread = unreadUids.Count;
            try { await client.Inbox.CloseAsync(false, ct); } catch { }

            int draftsCount = 0;
            var draftsFolder = ResolveFolder(client, "drafts");
            if (!IsSameFolder(draftsFolder, client.Inbox))
            {
                try
                {
                    await draftsFolder.OpenAsync(FolderAccess.ReadOnly, ct);
                    draftsCount = draftsFolder.Count;
                    try { await draftsFolder.CloseAsync(false, ct); } catch { }
                }
                catch (Exception ex) when (!ct.IsCancellationRequested)
                {
                    _logger.LogDebug(ex, "Unable to open Drafts folder for {Email}; defaulting count to 0.", account.EmailAddress);
                }
            }

            return new EmailFoldersResponse(inboxUnread, draftsCount);
        }, ct);

    public Task<EmailMessageListResponse> ListMessagesAsync(UserEmailAccount account, string folder, int page, int pageSize, string? query, CancellationToken ct = default) =>
        ExecuteImapAsync(account, async client =>
        {
            var targetFolder = ResolveFolder(client, folder);
            await targetFolder.OpenAsync(FolderAccess.ReadOnly, ct);

            var skip = Math.Max(0, (page - 1) * pageSize);
            bool filterStarredInInbox = string.Equals(folder, "starred", StringComparison.OrdinalIgnoreCase) && IsSameFolder(targetFolder, client.Inbox);
            bool hasTextQuery = !string.IsNullOrWhiteSpace(query);

            int total;
            IList<IMessageSummary> summaries = Array.Empty<IMessageSummary>();
            var itemsToFetch = MessageSummaryItems.UniqueId | MessageSummaryItems.Envelope | MessageSummaryItems.Flags | MessageSummaryItems.InternalDate | MessageSummaryItems.BodyStructure;
            var fallbackItemsToFetch = MessageSummaryItems.UniqueId | MessageSummaryItems.Envelope | MessageSummaryItems.Flags | MessageSummaryItems.InternalDate;

            if (!filterStarredInInbox && !hasTextQuery)
            {
                // Fetch only the requested sequence window without scanning every UID in large mailboxes
                total = targetFolder.Count;
                if (total > 0 && skip < total)
                {
                    int maxIdx = total - 1 - skip;
                    int minIdx = Math.Max(0, maxIdx - pageSize + 1);
                    summaries = await FetchRangeWithFallbackAsync(targetFolder, minIdx, maxIdx, itemsToFetch, fallbackItemsToFetch, ct);
                }
            }
            else
            {
                SearchQuery searchQuery = filterStarredInInbox ? SearchQuery.Flagged : SearchQuery.All;
                if (hasTextQuery)
                {
                    var q = query!.Trim();
                    var textQuery = SearchQuery.SubjectContains(q)
                        .Or(SearchQuery.FromContains(q))
                        .Or(SearchQuery.BodyContains(q));
                    searchQuery = searchQuery == SearchQuery.All ? textQuery : searchQuery.And(textQuery);
                }

                var uids = await targetFolder.SearchAsync(searchQuery, ct);
                total = uids.Count;
                var pageUids = uids.Reverse().Skip(skip).Take(pageSize).ToList();
                if (pageUids.Count > 0)
                {
                    summaries = await FetchUidsWithFallbackAsync(targetFolder, pageUids, itemsToFetch, fallbackItemsToFetch, ct);
                }
            }

            var items = new List<EmailMessageSummary>(summaries.Count);
            foreach (var s in summaries.OrderByDescending(x => x.Date))
            {
                var fromMb = s.Envelope?.From?.Mailboxes?.FirstOrDefault();
                var fromEmail = fromMb?.Address ?? "";
                var fromName = !string.IsNullOrWhiteSpace(fromMb?.Name) ? fromMb.Name : fromEmail;
                var toText = s.Envelope?.To != null ? string.Join(", ", s.Envelope.To.Mailboxes.Select(m => m.Address)) : "";
                var isRead = s.Flags?.HasFlag(MessageFlags.Seen) ?? false;
                var isStarred = s.Flags?.HasFlag(MessageFlags.Flagged) ?? false;
                var hasAttachments = s.Attachments?.Any() ?? false;

                items.Add(new EmailMessageSummary(
                    Id: s.UniqueId.Id.ToString(),
                    ThreadId: s.Envelope?.MessageId,
                    From: fromEmail,
                    FromName: fromName,
                    To: toText,
                    Subject: string.IsNullOrWhiteSpace(s.Envelope?.Subject) ? "(No Subject)" : s.Envelope.Subject,
                    Snippet: "",
                    DateUtc: s.Date.UtcDateTime,
                    IsRead: isRead,
                    IsStarred: isStarred,
                    HasAttachments: hasAttachments,
                    Folder: folder
                ));
            }

            try { await targetFolder.CloseAsync(false, ct); } catch { }
            return new EmailMessageListResponse(items, page, pageSize, total, total > skip + pageSize);
        }, ct);

    private static async Task<IList<IMessageSummary>> FetchRangeWithFallbackAsync(
        IMailFolder folder,
        int minIdx,
        int maxIdx,
        MessageSummaryItems primaryItems,
        MessageSummaryItems fallbackItems,
        CancellationToken ct)
    {
        try
        {
            return await folder.FetchAsync(minIdx, maxIdx, primaryItems, ct);
        }
        catch (Exception ex) when (ex is ImapProtocolException or FormatException && !ct.IsCancellationRequested)
        {
            return await folder.FetchAsync(minIdx, maxIdx, fallbackItems, ct);
        }
    }

    private static async Task<IList<IMessageSummary>> FetchUidsWithFallbackAsync(
        IMailFolder folder,
        IList<UniqueId> uids,
        MessageSummaryItems primaryItems,
        MessageSummaryItems fallbackItems,
        CancellationToken ct)
    {
        try
        {
            return await folder.FetchAsync(uids, primaryItems, ct);
        }
        catch (Exception ex) when (ex is ImapProtocolException or FormatException && !ct.IsCancellationRequested)
        {
            return await folder.FetchAsync(uids, fallbackItems, ct);
        }
    }

    public async Task<EmailMessageDetailResponse?> GetMessageAsync(UserEmailAccount account, string folder, string messageId, bool markAsRead, CancellationToken ct = default)
    {
        if (!uint.TryParse(messageId, out var uidVal)) return null;
        var uid = new UniqueId(uidVal);

        return await ExecuteImapAsync(account, async client =>
        {
            var targetFolder = ResolveFolder(client, folder);
            await targetFolder.OpenAsync(markAsRead ? FolderAccess.ReadWrite : FolderAccess.ReadOnly, ct);

            var summaryList = await targetFolder.FetchAsync(new[] { uid }, MessageSummaryItems.Flags | MessageSummaryItems.UniqueId, ct);
            var summary = summaryList.FirstOrDefault();
            if (summary == null)
            {
                try { await targetFolder.CloseAsync(false, ct); } catch { }
                return null;
            }

            var mime = await targetFolder.GetMessageAsync(uid, ct);
            bool isRead = summary.Flags?.HasFlag(MessageFlags.Seen) ?? false;
            bool isStarred = summary.Flags?.HasFlag(MessageFlags.Flagged) ?? false;

            if (markAsRead && !isRead)
            {
                await targetFolder.AddFlagsAsync(uid, MessageFlags.Seen, true, ct);
                isRead = true;
            }

            var fromMb = mime.From.Mailboxes.FirstOrDefault();
            var fromEmail = fromMb?.Address ?? "";
            var fromName = !string.IsNullOrWhiteSpace(fromMb?.Name) ? fromMb.Name : fromEmail;

            var attachments = new List<EmailAttachmentDto>();
            int idx = 0;
            foreach (var att in mime.Attachments)
            {
                var fileName = att.ContentDisposition?.FileName ?? att.ContentType?.Name ?? $"attachment-{idx}";
                long size = att.ContentDisposition?.Size ?? 0;
                if (size <= 0 && att is MimePart part && part.Content != null)
                {
                    using var counter = new CountingStream();
                    await part.Content.DecodeToAsync(counter, ct);
                    size = counter.Length;
                }
                attachments.Add(new EmailAttachmentDto(idx.ToString(), fileName, att.ContentType?.MimeType ?? "application/octet-stream", size));
                idx++;
            }

            try { await targetFolder.CloseAsync(false, ct); } catch { }

            return new EmailMessageDetailResponse(
                Id: messageId,
                ThreadId: mime.MessageId,
                From: fromEmail,
                FromName: fromName,
                To: string.Join(", ", mime.To.Mailboxes.Select(m => m.Address)),
                Cc: mime.Cc.Count > 0 ? string.Join(", ", mime.Cc.Mailboxes.Select(m => m.Address)) : null,
                Bcc: mime.Bcc.Count > 0 ? string.Join(", ", mime.Bcc.Mailboxes.Select(m => m.Address)) : null,
                Subject: string.IsNullOrWhiteSpace(mime.Subject) ? "(No Subject)" : mime.Subject,
                HtmlBody: mime.HtmlBody,
                TextBody: mime.TextBody,
                DateUtc: mime.Date.UtcDateTime,
                IsRead: isRead,
                IsStarred: isStarred,
                Folder: folder,
                MessageIdHeader: mime.MessageId,
                Attachments: attachments
            );
        }, ct);
    }

    public async Task<(byte[] Content, string FileName, string ContentType)?> GetAttachmentAsync(UserEmailAccount account, string folder, string messageId, string attachmentId, CancellationToken ct = default)
    {
        if (!uint.TryParse(messageId, out var uidVal)) return null;
        if (!int.TryParse(attachmentId, out var attIdx)) return null;

        return await ExecuteImapAsync(account, async client =>
        {
            var targetFolder = ResolveFolder(client, folder);
            await targetFolder.OpenAsync(FolderAccess.ReadOnly, ct);

            var mime = await targetFolder.GetMessageAsync(new UniqueId(uidVal), ct);
            var att = mime.Attachments.ElementAtOrDefault(attIdx);
            if (att == null)
            {
                try { await targetFolder.CloseAsync(false, ct); } catch { }
                return ((byte[] Content, string FileName, string ContentType)?)null;
            }

            var fileName = att.ContentDisposition?.FileName ?? att.ContentType?.Name ?? $"attachment-{attIdx}";
            var contentType = att.ContentType?.MimeType ?? "application/octet-stream";

            using var ms = new MemoryStream();
            if (att is MimePart part && part.Content != null)
                await part.Content.DecodeToAsync(ms, ct);
            else
                await att.WriteToAsync(ms, ct);

            try { await targetFolder.CloseAsync(false, ct); } catch { }
            return (ms.ToArray(), fileName, contentType);
        }, ct);
    }

    public async Task SendMessageAsync(UserEmailAccount account, SendEmailCommandRequest request, CancellationToken ct = default)
    {
        var password = _protector.Unprotect(account.EncryptedPassword ?? "");
        var mime = GmailApiEmailClient.BuildMimeMessage(account, request.To, request.Cc, request.Bcc, request.Subject, request.HtmlBody, request.TextBody, request.InReplyTo, request.Attachments, webRootPath: _webRootPath);

        var smtpPort = account.SmtpPort ?? 465;
        var smtpSsl = ResolveSslOptions(smtpPort, account.SmtpUseSsl, 587);

        // Retry connect/authenticate once before transmitting to avoid duplicate sends.
        for (int attempt = 0; ; attempt++)
        {
            using var smtp = new SmtpClient
            {
                Timeout = ClientTimeoutMs,
                CheckCertificateRevocation = false
            };
            bool connectedAndAuthed = false;
            try
            {
                await smtp.ConnectAsync(account.SmtpHost, smtpPort, smtpSsl, ct);
                await smtp.AuthenticateAsync(account.EmailAddress, password, ct);
                connectedAndAuthed = true;
                await smtp.SendAsync(mime, ct);
                await SafeDisconnectSmtpAsync(smtp);
                break;
            }
            catch (Exception ex) when (attempt == 0 && !connectedAndAuthed && !ct.IsCancellationRequested && IsTransientMailException(ex))
            {
                _logger.LogWarning(ex, "Transient SMTP connect/auth failure for {Email}; retrying once.", account.EmailAddress);
                await SafeDisconnectSmtpAsync(smtp);
                await Task.Delay(TransientRetryDelayMs, ct);
            }
            catch
            {
                await SafeDisconnectSmtpAsync(smtp);
                throw;
            }
        }

        // Append to Sent folder if not Gmail (Gmail SMTP auto-saves Sent).
        // Best-effort: never fail the HTTP send request after SMTP has already accepted the message.
        bool isGmail = (account.SmtpHost ?? "").Contains("gmail.com", StringComparison.OrdinalIgnoreCase);
        if (!isGmail || !string.IsNullOrWhiteSpace(request.DraftIdToDelete))
        {
            try
            {
                await ExecuteImapAsync(account, async imap =>
                {
                    if (!isGmail)
                    {
                        var sentFolder = ResolveFolder(imap, "sent");
                        if (!IsSameFolder(sentFolder, imap.Inbox))
                        {
                            await sentFolder.OpenAsync(FolderAccess.ReadWrite, ct);
                            await sentFolder.AppendAsync(mime, MessageFlags.Seen, ct);
                            try { await sentFolder.CloseAsync(false, ct); } catch { }
                        }
                    }
                    if (!string.IsNullOrWhiteSpace(request.DraftIdToDelete) && uint.TryParse(request.DraftIdToDelete, out var draftUid))
                    {
                        var drafts = ResolveFolder(imap, "drafts");
                        if (!IsSameFolder(drafts, imap.Inbox))
                        {
                            await drafts.OpenAsync(FolderAccess.ReadWrite, ct);
                            await drafts.AddFlagsAsync(new UniqueId(draftUid), MessageFlags.Deleted, true, ct);
                            await drafts.ExpungeAsync(ct);
                            try { await drafts.CloseAsync(false, ct); } catch { }
                        }
                    }
                    return true;
                }, ct);
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "SMTP message sent for {Email}, but post-send IMAP Sent/Draft sync failed.", account.EmailAddress);
            }
        }
    }

    public Task<string> SaveDraftAsync(UserEmailAccount account, SaveDraftCommandRequest request, CancellationToken ct = default)
    {
        var mime = GmailApiEmailClient.BuildMimeMessage(account, request.To ?? "", request.Cc, request.Bcc, request.Subject ?? "", request.HtmlBody, request.TextBody, null, request.Attachments, webRootPath: _webRootPath);

        return ExecuteImapAsync(account, async client =>
        {
            var drafts = ResolveFolder(client, "drafts");
            await drafts.OpenAsync(FolderAccess.ReadWrite, ct);

            if (!string.IsNullOrWhiteSpace(request.DraftId) && uint.TryParse(request.DraftId, out var oldUid))
            {
                await drafts.AddFlagsAsync(new UniqueId(oldUid), MessageFlags.Deleted, true, ct);
                await drafts.ExpungeAsync(ct);
            }

            var appendedUid = await drafts.AppendAsync(mime, MessageFlags.Draft | MessageFlags.Seen, ct);
            try { await drafts.CloseAsync(false, ct); } catch { }
            return appendedUid?.Id.ToString() ?? "";
        }, ct);
    }

    public async Task UpdateFlagsAsync(UserEmailAccount account, string folder, string messageId, UpdateEmailFlagsRequest request, CancellationToken ct = default)
    {
        if (!uint.TryParse(messageId, out var uidVal)) return;
        var uid = new UniqueId(uidVal);

        await ExecuteImapAsync(account, async client =>
        {
            var targetFolder = ResolveFolder(client, folder);
            await targetFolder.OpenAsync(FolderAccess.ReadWrite, ct);

            if (request.IsRead.HasValue)
            {
                if (request.IsRead.Value) await targetFolder.AddFlagsAsync(uid, MessageFlags.Seen, true, ct);
                else await targetFolder.RemoveFlagsAsync(uid, MessageFlags.Seen, true, ct);
            }
            if (request.IsStarred.HasValue)
            {
                if (request.IsStarred.Value) await targetFolder.AddFlagsAsync(uid, MessageFlags.Flagged, true, ct);
                else await targetFolder.RemoveFlagsAsync(uid, MessageFlags.Flagged, true, ct);
            }

            try { await targetFolder.CloseAsync(false, ct); } catch { }
            return true;
        }, ct);
    }

    public async Task MoveToTrashAsync(UserEmailAccount account, string folder, string messageId, CancellationToken ct = default)
    {
        if (!uint.TryParse(messageId, out var uidVal)) return;
        var uid = new UniqueId(uidVal);

        await ExecuteImapAsync(account, async client =>
        {
            var sourceFolder = ResolveFolder(client, folder);
            var trashFolder = ResolveFolder(client, "trash");

            await sourceFolder.OpenAsync(FolderAccess.ReadWrite, ct);
            if (!IsSameFolder(trashFolder, sourceFolder) && !IsSameFolder(trashFolder, client.Inbox))
            {
                await sourceFolder.MoveToAsync(uid, trashFolder, ct);
            }
            else
            {
                await sourceFolder.AddFlagsAsync(uid, MessageFlags.Deleted, true, ct);
                await sourceFolder.ExpungeAsync(ct);
            }
            try { await sourceFolder.CloseAsync(false, ct); } catch { }
            return true;
        }, ct);
    }

    public async Task DeletePermanentlyAsync(UserEmailAccount account, string folder, string messageId, CancellationToken ct = default)
    {
        if (!uint.TryParse(messageId, out var uidVal)) return;
        var uid = new UniqueId(uidVal);

        await ExecuteImapAsync(account, async client =>
        {
            var targetFolder = ResolveFolder(client, folder);
            await targetFolder.OpenAsync(FolderAccess.ReadWrite, ct);
            await targetFolder.AddFlagsAsync(uid, MessageFlags.Deleted, true, ct);
            await targetFolder.ExpungeAsync(ct);
            try { await targetFolder.CloseAsync(false, ct); } catch { }
            return true;
        }, ct);
    }

    private sealed class CountingStream : Stream
    {
        private long _length;
        public override bool CanRead => false;
        public override bool CanSeek => false;
        public override bool CanWrite => true;
        public override long Length => _length;
        public override long Position { get => _length; set => throw new NotSupportedException(); }
        public override void Flush() { }
        public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => _length += count;
        public override void Write(ReadOnlySpan<byte> buffer) => _length += buffer.Length;
    }
}
