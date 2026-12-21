using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
using MimeKit;
using TexasPortal.Contracts.Sales.Email;
using TexasPortal.Domain.Entities;
using TexasPortal.Infrastructure.Persistence;
using TexasPortal.Infrastructure.Services.Email;
using Xunit;

namespace TexasPortal.UnitTests.Sales;

public class EmailSignatureTests
{
    private sealed class DummyHttpClientFactory : IHttpClientFactory
    {
        public HttpClient CreateClient(string name) => new();
    }

    private static SalesPortalDbContext CreateInMemoryDbContext()
    {
        var options = new DbContextOptionsBuilder<SalesPortalDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .Options;
        return new SalesPortalDbContext(options);
    }

    private static EmailService CreateEmailService(SalesPortalDbContext db)
    {
        var config = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Jwt:Key"] = "UnitTestSigningKeyMustBeAtLeast32CharsLong!"
            })
            .Build();
        var protector = new AesEmailCredentialProtector(config);
        var httpFactory = new DummyHttpClientFactory();
        var gmailClient = new GmailApiEmailClient(httpFactory, protector, db, config);
        var imapClient = new ImapSmtpEmailClient(protector, NullLogger<ImapSmtpEmailClient>.Instance);
        return new EmailService(db, protector, gmailClient, imapClient, httpFactory, config);
    }

    [Fact]
    public void Sanitizer_StripsDangerousHtmlAndGeneratesPlainText()
    {
        const string dirty = """
            <div>
              <strong>Ali Ahmed</strong><br/>
              <a href="javascript:alert(1)" onclick="steal()">Bad Link</a>
              <a href="https://texastravels.cloud">Website</a>
              <script>alert('xss')</script>
              <iframe src="https://evil.example"></iframe>
            </div>
            <!--TXSIG:eyJiRnVsbE5hbWUiOiJBbGkgQWhtZWQifQ==-->
            """;

        var sanitized = EmailSignatureSanitizer.SanitizeHtml(dirty);
        Assert.DoesNotContain("<script", sanitized, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("<iframe", sanitized, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("onclick", sanitized, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("javascript:", sanitized, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("<strong>Ali Ahmed</strong>", sanitized);
        Assert.Contains("https://texastravels.cloud", sanitized);
        Assert.Contains("<!--TXSIG:eyJiRnVsbE5hbWUiOiJBbGkgQWhtZWQifQ==-->", sanitized);

        var plain = EmailSignatureSanitizer.ToPlainText(sanitized);
        Assert.Contains("Ali Ahmed", plain);
        Assert.Contains("Website", plain);
        Assert.DoesNotContain("TXSIG", plain);
    }

    [Fact]
    public async Task EmailService_ManagesSignaturesPerUserAndPreservesOnAccountDisconnect()
    {
        await using var db = CreateInMemoryDbContext();
        db.UsersDbSet.AddRange(
            new User { Id = 1, Email = "sales1@texas.test", UserType = "Salesman", Name = "Sales One", Password = "x" },
            new User { Id = 2, Email = "sales2@texas.test", UserType = "Salesman", Name = "Sales Two", Password = "x" }
        );
        db.UserEmailAccounts.Add(new UserEmailAccount
        {
            Id = 10,
            UserId = 1,
            Provider = "ImapSmtp",
            Preset = "company_mail",
            EmailAddress = "sales1@texas.test",
            DisplayName = "Sales One",
            IsDefault = true,
            IsActive = true
        });
        await db.SaveChangesAsync();

        var service = CreateEmailService(db);

        // First signature automatically becomes default
        var sig1 = await service.CreateSignatureAsync(1, new UpsertEmailSignatureRequest(
            Name: "Global Default",
            UserEmailAccountId: null,
            HtmlBody: "<p>Best regards,<br/><strong>Sales One</strong></p>",
            TextBody: null,
            IsDefault: false,
            IncludeOnNew: true,
            IncludeOnReply: true
        ));
        Assert.True(sig1.IsDefault);
        Assert.Contains("Sales One", sig1.TextBody);

        // Scoped signature for account 10 can also be default for its account bucket without unsetting global default
        var sig2 = await service.CreateSignatureAsync(1, new UpsertEmailSignatureRequest(
            Name: "Work Account Signature",
            UserEmailAccountId: 10,
            HtmlBody: "<p><strong>Sales One</strong> | Texas Travels</p>",
            TextBody: "Sales One | Texas Travels",
            IsDefault: true,
            IncludeOnNew: true,
            IncludeOnReply: false
        ));
        Assert.True(sig2.IsDefault);
        Assert.Equal("sales1@texas.test", sig2.AccountEmailAddress);

        // User 2 cannot read or modify User 1's signatures
        Assert.Empty(await service.GetSignaturesAsync(2));
        await Assert.ThrowsAsync<InvalidOperationException>(() => service.SetDefaultSignatureAsync(2, sig1.Id));

        // Disconnecting account 10 preserves sig2 and clears its UserEmailAccountId
        await service.DisconnectAccountAsync(1, 10);
        var afterDisconnect = await service.GetSignaturesAsync(1);
        Assert.Equal(2, afterDisconnect.Count);
        var preserved = afterDisconnect.Single(s => s.Id == sig2.Id);
        Assert.Null(preserved.UserEmailAccountId);
    }

    [Fact]
    public void BuildMimeMessage_EmbedsSignatureUploadImagesAsInlineCidResources()
    {
        var tempRoot = Path.Combine(Path.GetTempPath(), "tx-sig-mime-" + Guid.NewGuid().ToString("N"));
        var sigDir = Path.Combine(tempRoot, "uploads", "email_signatures");
        var brandDir = Path.Combine(tempRoot, "email-signature-assets");
        Directory.CreateDirectory(sigDir);
        Directory.CreateDirectory(brandDir);

        try
        {
            var pngBytes = Convert.FromBase64String("iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mNk+A8AAQUBAScY42YAAAAASUVORK5CYII=");
            File.WriteAllBytes(Path.Combine(sigDir, "logo.png"), pngBytes);
            File.WriteAllBytes(Path.Combine(brandDir, "texas-ring-badge.png"), pngBytes);

            var account = new UserEmailAccount
            {
                Id = 1,
                UserId = 1,
                Provider = "ImapSmtp",
                Preset = "company_mail",
                EmailAddress = "rep@texas.test",
                DisplayName = "Rep"
            };

            var mime = GmailApiEmailClient.BuildMimeMessage(
                account,
                to: "client@example.com",
                cc: null,
                bcc: null,
                subject: "Itinerary",
                htmlBody: "<p>Hello</p><img src=\"/uploads/email_signatures/logo.png\" alt=\"Logo\" /><img src=\"/email-signature-assets/texas-ring-badge.png\" alt=\"Badge\" />",
                textBody: "Hello",
                inReplyTo: null,
                attachments: Array.Empty<EmailAttachmentUpload>(),
                requireRecipient: true,
                webRootPath: tempRoot
            );

            Assert.Contains("src=\"cid:", mime.HtmlBody);
            Assert.DoesNotContain("/uploads/email_signatures/logo.png", mime.HtmlBody);
            Assert.DoesNotContain("/email-signature-assets/texas-ring-badge.png", mime.HtmlBody);

            var related = mime.BodyParts.OfType<MimePart>().Where(p => p.ContentId != null).ToList();
            Assert.Equal(2, related.Count);
            Assert.Contains(related, r => r.FileName == "logo.png");
            Assert.Contains(related, r => r.FileName == "texas-ring-badge.png");
        }
        finally
        {
            try { Directory.Delete(tempRoot, true); } catch { }
        }
    }
}
