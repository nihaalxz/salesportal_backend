using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http.Json;
using System.Reflection;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using MailKit.Net.Smtp;
using MimeKit;
using MailKit.Security;
using TexasPortal.Application.Persistence;
using TexasPortal.Application.Sales.Queries;
using TexasPortal.Domain.Entities;

namespace TexasPortal.Application.Sales.Notifications;

public static class NotificationHelper
{
    public static string SmtpServer { get; set; } = "";
    public static int SmtpPort { get; set; } = 465;
    public static string SenderEmail { get; set; } = "";
    public static string SenderPassword { get; set; } = "";
    public static bool EnableSsl { get; set; } = true;
    public static string AccountsPortalBaseUrl { get; set; } = "https://accountstexas.runasp.net";
    public static string AccountsPortalApiKey { get; set; } = "tx_secure_service_key_999_32chars_long";
    public static IServiceScopeFactory? ScopeFactory { get; set; }

    private const string EmbeddedEmailLogoResourceName = "TexasPortal.Application.Assets.texas-logo-email.png";
    private const string FallbackRemoteLogoUrl = "https://admin.texastravelsbh.com/assets/images/texas-logo.png";
    private const string LogoContentId = "texas-logo";

    public const string GoogleReviewUrl = "https://share.google/MB8rnNcspLCuVvKCN";
    public const string InstagramUrl = "https://www.instagram.com/texas_travel_tourism/?hl=en";
    public const string FacebookUrl = "https://www.facebook.com/texas.travel.tourism/";
    public const string LinkedInUrl = "https://www.linkedin.com/in/sharaf-thayyil-a076a4224/";

    private static readonly Lazy<byte[]?> CachedEmailLogoBytes = new(() => LoadEmbeddedAssetBytes(EmbeddedEmailLogoResourceName));
    private static readonly Lazy<byte[]?> CachedStarsBytes = new(() => LoadEmbeddedAssetBytes("TexasPortal.Application.Assets.email-stars.png"));
    private static readonly Lazy<byte[]?> CachedPlaneTrailBytes = new(() => LoadEmbeddedAssetBytes("TexasPortal.Application.Assets.email-plane-trail.png"));
    private static readonly Lazy<byte[]?> CachedGoogleGBytes = new(() => LoadEmbeddedAssetBytes("TexasPortal.Application.Assets.email-google-g.png"));
    private static readonly Lazy<byte[]?> CachedInstagramBytes = new(() => LoadEmbeddedAssetBytes("TexasPortal.Application.Assets.email-social-instagram.png"));
    private static readonly Lazy<byte[]?> CachedFacebookBytes = new(() => LoadEmbeddedAssetBytes("TexasPortal.Application.Assets.email-social-facebook.png"));
    private static readonly Lazy<byte[]?> CachedLinkedInBytes = new(() => LoadEmbeddedAssetBytes("TexasPortal.Application.Assets.email-social-linkedin.png"));

    private static byte[]? LoadEmbeddedAssetBytes(string resourceName)
    {
        try
        {
            var assembly = Assembly.GetExecutingAssembly();
            using var stream = assembly.GetManifestResourceStream(resourceName);
            if (stream != null)
            {
                using var ms = new MemoryStream();
                stream.CopyTo(ms);
                return ms.ToArray();
            }
        }
        catch
        {
            // Fall back gracefully when embedded resource is unavailable
        }
        return null;
    }

    private static bool IsVisaServiceType(string? serviceType)
    {
        var type = (serviceType ?? string.Empty).Trim().ToLowerInvariant();
        return type is "visa_application" or "visa" or "visas";
    }

    private static string? Truncate(string? value, int maxLength)
    {
        if (string.IsNullOrEmpty(value)) return value;
        return value.Length <= maxLength ? value : value[..maxLength];
    }

    public static async Task<string?> GetVisaApplicantNamesAsync(
        ISalesPortalDbContext db,
        long visaApplicationId,
        CancellationToken ct)
    {
        try
        {
            var applicants = await db.SalesVisaApplicants
                .AsNoTracking()
                .Where(a => a.SalesVisaApplicationId == visaApplicationId)
                .OrderBy(a => a.Id)
                .Select(a => new { a.FName, a.LName })
                .ToListAsync(ct);

            var names = applicants
                .Select(a => string.Join(" ", new[] { a.FName, a.LName }.Where(s => !string.IsNullOrWhiteSpace(s))).Trim())
                .Where(n => !string.IsNullOrWhiteSpace(n))
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToList();

            return names.Count > 0 ? string.Join(", ", names) : null;
        }
        catch
        {
            return null;
        }
    }

    public static List<(string Label, string Value, bool Emphasize)> BuildServiceDetailRows(
        string serviceLabel,
        string docNo,
        string? details,
        string? applicantNames = null,
        string? country = null,
        string countryLabel = "Visa Country")
    {
        var rows = new List<(string Label, string Value, bool Emphasize)>
        {
            ("Service Type", serviceLabel, false),
            ("Document Number", docNo, true)
        };

        if (!string.IsNullOrWhiteSpace(applicantNames))
        {
            rows.Add(("Applicant(s)", applicantNames, true));
        }

        if (!string.IsNullOrWhiteSpace(country))
        {
            rows.Add((countryLabel, country, true));
        }

        rows.Add(("Details", string.IsNullOrWhiteSpace(details) ? "—" : details, false));
        return rows;
    }

    private static async Task<long?> CreateEmailLogAsync(
        ISalesPortalDbContext db,
        string? notificationId,
        string serviceType,
        long serviceId,
        string? docNo,
        string? applicantNames,
        string triggerEvent,
        string recipientType,
        string? recipientName,
        string? recipientEmail,
        string subject,
        string status,
        string? errorMessage,
        CancellationToken ct,
        string? bodyHtml = null)
    {
        try
        {
            var now = DateTime.UtcNow;
            var log = new NotificationEmailLog
            {
                NotificationId = Truncate(notificationId, 64),
                ServiceType = Truncate(serviceType, 64) ?? "unknown",
                ServiceId = serviceId,
                DocumentNumber = Truncate(docNo, 64),
                ApplicantNames = Truncate(applicantNames, 500),
                TriggerEvent = Truncate(triggerEvent, 64) ?? "updated",
                RecipientType = Truncate(recipientType, 32) ?? "Unknown",
                RecipientName = Truncate(recipientName, 255),
                RecipientEmail = Truncate(recipientEmail, 255),
                Subject = Truncate(subject, 500) ?? string.Empty,
                BodyHtml = bodyHtml,
                Status = Truncate(status, 32) ?? "Pending",
                ErrorMessage = Truncate(errorMessage, 1000),
                SentAt = status == "Sent" ? now : null,
                CreatedAt = now,
                UpdatedAt = now
            };

            db.NotificationEmailLogs.Add(log);
            await db.SaveChangesAsync(ct);
            return log.Id;
        }
        catch (Exception ex)
        {
            Console.WriteLine($"[EMAIL LOG ERROR] Failed to create email log: {ex.Message}");
            return null;
        }
    }

    private static async Task UpdateEmailLogStatusAsync(
        long? logId,
        string status,
        string? errorMessage,
        DateTime? sentAt)
    {
        if (!logId.HasValue || ScopeFactory == null) return;

        try
        {
            using var scope = ScopeFactory.CreateScope();
            var db = scope.ServiceProvider.GetService<ISalesPortalDbContext>();
            if (db == null) return;

            var log = await db.NotificationEmailLogs.FirstOrDefaultAsync(x => x.Id == logId.Value, CancellationToken.None);
            if (log == null) return;

            log.Status = Truncate(status, 32) ?? log.Status;
            log.ErrorMessage = Truncate(errorMessage, 1000);
            log.SentAt = sentAt ?? log.SentAt;
            log.UpdatedAt = DateTime.UtcNow;

            await db.SaveChangesAsync(CancellationToken.None);
        }
        catch (Exception ex)
        {
            Console.WriteLine($"[EMAIL LOG ERROR] Failed to update email log #{logId.Value}: {ex.Message}");
        }
    }

    private static string ResolveStatusTone(string? status)
    {
        var s = (status ?? string.Empty).Trim().ToLowerInvariant();
        if (s is "success" or "approved" or "completed" or "printed") return "approved";
        if (s is "rejected" or "cancelled" or "deal_cancelled" or "deal cancelled") return "rejected";
        if (s is "document update requested" or "reject pending" or "pending") return "warning";
        return "brand";
    }

    public static bool ShouldSendEmailForEvent(string? serviceType, string? status, bool isCreation)
    {
        var normalizedType = (serviceType ?? string.Empty).Trim().ToLowerInvariant();
        if (normalizedType is "receipt" or "receipts")
        {
            if (isCreation) return false;
            var normalizedStatus = (status ?? string.Empty).Trim().ToLowerInvariant();
            return normalizedStatus is "approved" or "success";
        }

        return true;
    }

    private static string BuildFriendlyHeading(string serviceLabel, string status, bool isCreation)
    {
        if (isCreation)
        {
            return $"{serviceLabel} Submitted";
        }

        var normalized = (status ?? string.Empty).Replace("_", " ").Trim();
        var titleStatus = string.IsNullOrWhiteSpace(normalized)
            ? "Updated"
            : System.Globalization.CultureInfo.CurrentCulture.TextInfo.ToTitleCase(normalized.ToLowerInvariant());

        return $"{serviceLabel} {titleStatus}";
    }

    public static MimeEntity BuildBrandedEmailBody(
        string categoryLabel,
        string headingText,
        string badgeText,
        string badgeTone,
        string recipientName,
        string introText,
        IReadOnlyList<(string Label, string Value, bool Emphasize)> detailRows,
        string? highlightLabel = null,
        string? highlightValue = null) =>
        BuildBrandedEmailContent(
            categoryLabel,
            headingText,
            badgeText,
            badgeTone,
            recipientName,
            introText,
            detailRows,
            highlightLabel,
            highlightValue).Body;

    public static (MimeEntity Body, string PreviewHtml) BuildBrandedEmailContent(
        string categoryLabel,
        string headingText,
        string badgeText,
        string badgeTone,
        string recipientName,
        string introText,
        IReadOnlyList<(string Label, string Value, bool Emphasize)> detailRows,
        string? highlightLabel = null,
        string? highlightValue = null)
    {
        var bodyBuilder = new BodyBuilder();
        var logoBytes = CachedEmailLogoBytes.Value;
        string logoSrc;
        if (logoBytes is { Length: > 0 })
        {
            var image = bodyBuilder.LinkedResources.Add("texas-logo.png", logoBytes, ContentType.Parse("image/png"));
            image.ContentId = LogoContentId;
            image.ContentDisposition = new ContentDisposition(ContentDisposition.Inline);
            logoSrc = $"cid:{LogoContentId}";
        }
        else
        {
            logoSrc = FallbackRemoteLogoUrl;
        }

        var previewReplacements = new Dictionary<string, string>(StringComparer.Ordinal);
        string? AttachPngResource(string fileName, string contentId, byte[]? bytes)
        {
            if (bytes is not { Length: > 0 }) return null;
            var res = bodyBuilder.LinkedResources.Add(fileName, bytes, ContentType.Parse("image/png"));
            res.ContentId = contentId;
            res.ContentDisposition = new ContentDisposition(ContentDisposition.Inline);
            var cidRef = $"cid:{contentId}";
            previewReplacements[cidRef] = $"data:image/png;base64,{Convert.ToBase64String(bytes)}";
            return cidRef;
        }

        var starsSrc = AttachPngResource("email-stars.png", "email-stars", CachedStarsBytes.Value);
        var planeSrc = AttachPngResource("email-plane-trail.png", "email-plane-trail", CachedPlaneTrailBytes.Value);
        var googleGSrc = AttachPngResource("email-google-g.png", "email-google-g", CachedGoogleGBytes.Value);
        var instagramSrc = AttachPngResource("email-social-instagram.png", "email-social-instagram", CachedInstagramBytes.Value);
        var facebookSrc = AttachPngResource("email-social-facebook.png", "email-social-facebook", CachedFacebookBytes.Value);
        var linkedInSrc = AttachPngResource("email-social-linkedin.png", "email-social-linkedin", CachedLinkedInBytes.Value);

        var encodedCategory = WebUtility.HtmlEncode(categoryLabel);
        var encodedHeading = WebUtility.HtmlEncode(headingText);
        var encodedRecipient = WebUtility.HtmlEncode(recipientName);
        var encodedIntro = WebUtility.HtmlEncode(introText);

        var starsHtml = starsSrc != null
            ? $@"<img src=""{starsSrc}"" alt=""5 Stars"" width=""116"" height=""21"" style=""display:block;border:0;height:auto;"">"
            : @"<span style=""font-size:18px;letter-spacing:2px;color:#fbbf24;"">&#9733;&#9733;&#9733;&#9733;&#9733;</span>";

        var planeHtml = planeSrc != null
            ? $@"<img src=""{planeSrc}"" alt="""" width=""116"" height=""32"" style=""display:block;border:0;height:auto;"">"
            : string.Empty;

        var googleIconHtml = googleGSrc != null
            ? $@"<td style=""vertical-align:middle;padding-right:8px;""><img src=""{googleGSrc}"" alt=""G"" width=""24"" height=""24"" style=""display:block;border:0;border-radius:50%;""></td>"
            : string.Empty;

        string BuildSocialIconHtml(string? src, string url, string label, string fallbackText)
        {
            var encodedUrl = WebUtility.HtmlEncode(url);
            var encodedLabel = WebUtility.HtmlEncode(label);
            var inner = src != null
                ? $@"<img src=""{src}"" alt=""{encodedLabel}"" width=""36"" height=""36"" style=""display:block;border:0;border-radius:50%;"">"
                : $@"<span style=""display:inline-block;width:36px;height:36px;line-height:36px;text-align:center;border-radius:50%;background:#ffffff;border:1px solid #e3defa;color:#3b2a8f;font-size:12px;font-weight:bold;"">{fallbackText}</span>";

            return $@"<td style=""padding:0 5px;vertical-align:middle;""><a href=""{encodedUrl}"" target=""_blank"" rel=""noopener noreferrer"" title=""{encodedLabel}"" style=""display:inline-block;text-decoration:none;"">{inner}</a></td>";
        }

        var socialIconsHtml =
            BuildSocialIconHtml(instagramSrc, InstagramUrl, "Follow us on Instagram", "IG") +
            BuildSocialIconHtml(facebookSrc, FacebookUrl, "Follow us on Facebook", "f") +
            BuildSocialIconHtml(linkedInSrc, LinkedInUrl, "Follow us on LinkedIn", "in");

        var rowsHtml = new StringBuilder();
        var plainRows = new StringBuilder();
        for (var i = 0; i < detailRows.Count; i++)
        {
            var (label, value, _) = detailRows[i];
            var borderStyle = i < detailRows.Count - 1 ? "border-bottom:1px solid #e3defa;" : string.Empty;
            var labelWidth = i == 0 ? " width=\"35%\"" : string.Empty;
            rowsHtml.Append($@"
        <tr>
          <td{labelWidth} style=""padding:14px;{borderStyle}font-size:12px;font-weight:bold;color:#6b668a;text-transform:uppercase;vertical-align:top;"">{WebUtility.HtmlEncode(label)}</td>
          <td align=""right"" style=""padding:14px;{borderStyle}font-size:15px;font-weight:bold;color:#1d1840;vertical-align:top;word-break:break-word;"">{WebUtility.HtmlEncode(value)}</td>
        </tr>");
            plainRows.AppendLine($"- {label}: {value}");
        }

        var highlightHtml = string.Empty;
        if (!string.IsNullOrWhiteSpace(highlightLabel) && !string.IsNullOrWhiteSpace(highlightValue))
        {
            highlightHtml = $@"
  <!-- Amount card -->
  <tr>
    <td style=""padding:16px 24px;"">
      <table role=""presentation"" width=""100%"" cellpadding=""0"" cellspacing=""0"" style=""background:#efeafd;border-radius:14px;"">
        <tr>
          <td style=""padding:22px;font-size:12px;font-weight:bold;letter-spacing:1px;color:#6b668a;text-transform:uppercase;"">{WebUtility.HtmlEncode(highlightLabel)}</td>
          <td align=""right"" style=""padding:22px;font-size:28px;font-weight:bold;color:#3b2a8f;white-space:nowrap;"">{WebUtility.HtmlEncode(highlightValue)}</td>
        </tr>
      </table>
    </td>
  </tr>";
            plainRows.Insert(0, $"{highlightLabel}: {highlightValue}{Environment.NewLine}");
        }

        bodyBuilder.TextBody =
            $"Texas Travels — {headingText}{Environment.NewLine}" +
            $"Status: {badgeText}{Environment.NewLine}{Environment.NewLine}" +
            $"Dear {recipientName},{Environment.NewLine}" +
            $"{introText}{Environment.NewLine}{Environment.NewLine}" +
            $"{plainRows}{Environment.NewLine}" +
            $"How was your experience? Rate us on Google: {GoogleReviewUrl}{Environment.NewLine}" +
            $"Follow us on social media:{Environment.NewLine}" +
            $"- Instagram: {InstagramUrl}{Environment.NewLine}" +
            $"- Facebook: {FacebookUrl}{Environment.NewLine}" +
            $"- LinkedIn: {LinkedInUrl}{Environment.NewLine}{Environment.NewLine}" +
            $"This is an automated notification. Do not reply to this email.";

        var htmlBody = $@"<!DOCTYPE html>
<html lang=""en"">
<head>
<meta charset=""utf-8"">
<meta name=""viewport"" content=""width=device-width, initial-scale=1"">
<title>{encodedHeading}</title>
</head>
<body style=""margin:0;padding:0;background:#f4f2fc;"">
<table role=""presentation"" width=""100%"" cellpadding=""0"" cellspacing=""0"" style=""background:#f4f2fc;"">
<tr><td align=""center"" style=""padding:16px 8px;"">

<table role=""presentation"" width=""600"" cellpadding=""0"" cellspacing=""0"" style=""width:100%;max-width:600px;background:#ffffff;font-family:'Trebuchet MS',Arial,sans-serif;border-radius:16px;overflow:hidden;"">

  <!-- Header -->
  <tr>
    <td align=""center"" bgcolor=""#3b2a8f"" style=""background:#3b2a8f;background-image:linear-gradient(135deg,#2a1b6e,#5b3fd0);padding:32px 24px 44px;"">
      <table role=""presentation"" cellpadding=""0"" cellspacing=""0"">
        <tr><td align=""center"" bgcolor=""#ffffff"" style=""background:#ffffff;border-radius:20px;padding:14px 20px;"">
          <img src=""{logoSrc}"" alt=""Texas Travel &amp; Tourism"" width=""190"" style=""display:block;border:0;height:auto;"">
        </td></tr>
      </table>
      <p style=""margin:34px 0 8px;font-size:13px;letter-spacing:3px;font-weight:bold;color:#9ff0e4;text-transform:uppercase;"">{encodedCategory}</p>
      <h1 style=""margin:0;font-family:Nunito,'Trebuchet MS',Arial,sans-serif;font-size:44px;line-height:1.1;color:#ffffff;"">{encodedHeading}</h1>
    </td>
  </tr>

  <!-- Body -->
  <tr>
    <td style=""padding:28px 24px 8px;"">
      <p style=""margin:0 0 8px;font-size:20px;font-weight:bold;color:#1d1840;"">Dear {encodedRecipient},</p>
      <p style=""margin:0;font-size:16px;line-height:1.5;color:#4a4568;"">{encodedIntro}</p>
    </td>
  </tr>

  {highlightHtml}

  <!-- Details -->
  <tr>
    <td style=""padding:12px 24px 24px;"">
      <table role=""presentation"" width=""100%"" cellpadding=""0"" cellspacing=""0"" style=""border:1px solid #e3defa;border-collapse:separate;border-radius:8px;"">{rowsHtml}
      </table>
    </td>
  </tr>

  <!-- Rate us on Google card -->
  <tr>
    <td style=""padding:4px 24px 20px;"">
      <table role=""presentation"" width=""100%"" cellpadding=""0"" cellspacing=""0"" bgcolor=""#f9f8fe"" style=""background:#f9f8fe;border:1px solid #e4dff8;border-radius:16px;"">
        <tr>
          <td style=""padding:16px 20px 6px;vertical-align:middle;"">{starsHtml}</td>
          <td align=""right"" style=""padding:10px 18px 2px;vertical-align:middle;"">{planeHtml}</td>
        </tr>
        <tr>
          <td colspan=""2"" style=""padding:0 20px 18px;"">
            <table role=""presentation"" width=""100%"" cellpadding=""0"" cellspacing=""0"">
              <tr>
                <td style=""vertical-align:middle;padding-right:12px;"">
                  <p style=""margin:0 0 3px;font-size:17px;font-weight:bold;line-height:1.25;color:#1d1840;"">How was your experience?</p>
                  <p style=""margin:0;font-size:13px;line-height:1.4;color:#5d5878;"">Your feedback helps us improve.</p>
                </td>
                <td align=""right"" style=""vertical-align:middle;white-space:nowrap;"">
                  <a href=""{GoogleReviewUrl}"" target=""_blank"" rel=""noopener noreferrer"" style=""display:inline-block;background:#4b2ec8;background-image:linear-gradient(135deg,#4d32cc,#6438dc);border-radius:999px;padding:9px 16px;text-decoration:none;color:#ffffff;"">
                    <table role=""presentation"" cellpadding=""0"" cellspacing=""0"">
                      <tr>
                        {googleIconHtml}
                        <td style=""vertical-align:middle;font-size:14px;font-weight:bold;color:#ffffff;white-space:nowrap;"">Rate us on Google &#8599;</td>
                      </tr>
                    </table>
                  </a>
                </td>
              </tr>
            </table>
          </td>
        </tr>
      </table>
    </td>
  </tr>

  <!-- Social Media -->
  <tr>
    <td align=""center"" style=""padding:2px 24px 26px;"">
      <table role=""presentation"" cellpadding=""0"" cellspacing=""0"">
        <tr>
          <td style=""vertical-align:middle;font-size:15px;font-weight:bold;color:#1d1840;"">Follow us on social media</td>
          <td style=""vertical-align:middle;padding:0 14px;font-size:20px;line-height:1;color:#8b5cf6;"">|</td>
          {socialIconsHtml}
        </tr>
      </table>
    </td>
  </tr>

  <!-- Footer -->
  <tr>
    <td align=""center"" bgcolor=""#1d1840"" style=""background:#1d1840;padding:22px 24px;font-size:13px;color:#ffffff;"">
      This is an automated notification. Do not reply to this email.
    </td>
  </tr>

</table>

</td></tr>
</table>
</body>
</html>";

        bodyBuilder.HtmlBody = htmlBody;
        var previewHtml = logoSrc == FallbackRemoteLogoUrl
            ? htmlBody
            : htmlBody.Replace($"src=\"{logoSrc}\"", $"src=\"{FallbackRemoteLogoUrl}\"", StringComparison.Ordinal);

        foreach (var (cidRef, dataUri) in previewReplacements)
        {
            previewHtml = previewHtml.Replace($"src=\"{cidRef}\"", $"src=\"{dataUri}\"", StringComparison.Ordinal);
        }

        return (bodyBuilder.ToMessageBody(), previewHtml);
    }

    public sealed record ServiceNotificationContext(
        string? DocumentNumber,
        string? ApplicantName,
        string? HeadName,
        string? Country);

    public static async Task<ServiceNotificationContext> ResolveServiceNotificationContextAsync(
        ISalesPortalDbContext db,
        string serviceType,
        long serviceId,
        CancellationToken ct,
        IAgentsApiClient? agentsApiClient = null,
        IReadOnlyDictionary<long, string>? visaCountryMap = null)
    {
        var type = (serviceType ?? string.Empty).Trim().ToLowerInvariant();
        if (string.IsNullOrEmpty(type) || serviceId <= 0 || type == "lead_reminder")
        {
            return new ServiceNotificationContext(null, null, null, null);
        }

        try
        {
            switch (type)
            {
                case "visa_application":
                case "visa":
                case "visas":
                {
                    var v = await db.SalesVisaApplications.AsNoTracking()
                        .Where(x => x.Id == serviceId)
                        .Select(x => new
                        {
                            x.DocumentNumber,
                            x.CountryId,
                            x.Agent,
                            x.HeadId,
                            x.AgentId,
                            HeadFirst = x.Head != null ? x.Head.FirstName : null,
                            HeadLast = x.Head != null ? x.Head.LastName : null
                        })
                        .FirstOrDefaultAsync(ct);

                    if (v == null) return new ServiceNotificationContext(null, null, null, null);

                    var applicantName = await GetVisaApplicantNamesAsync(db, serviceId, ct);
                    var headName = string.Join(" ", new[] { v.HeadFirst, v.HeadLast }.Where(s => !string.IsNullOrWhiteSpace(s))).Trim();
                    if (string.IsNullOrWhiteSpace(headName))
                    {
                        headName = await ResolveFallbackHeadOrAgentNameAsync(db, v.HeadId, v.AgentId, v.Agent, ct);
                    }

                    string? country = null;
                    if (visaCountryMap != null && visaCountryMap.TryGetValue(v.CountryId, out var mappedCountry))
                    {
                        country = mappedCountry;
                    }
                    else
                    {
                        var resolvedClient = agentsApiClient;
                        IServiceScope? tempScope = null;
                        try
                        {
                            if (resolvedClient == null && ScopeFactory != null)
                            {
                                tempScope = ScopeFactory.CreateScope();
                                resolvedClient = tempScope.ServiceProvider.GetService<IAgentsApiClient>();
                            }
                            if (resolvedClient != null)
                            {
                                var countries = await resolvedClient.GetVisaCountriesAsync(ct);
                                country = countries?.FirstOrDefault(c => c.Id == v.CountryId)?.Name;
                            }
                        }
                        catch
                        {
                            // Fallback silently when master API is unavailable
                        }
                        finally
                        {
                            tempScope?.Dispose();
                        }
                    }

                    return new ServiceNotificationContext(
                        v.DocumentNumber,
                        applicantName,
                        string.IsNullOrWhiteSpace(headName) ? null : headName,
                        string.IsNullOrWhiteSpace(country) ? null : country);
                }

                case "flight_booking":
                case "flights":
                case "flight":
                {
                    var f = await db.FlightBookings.AsNoTracking()
                        .Where(x => x.Id == serviceId)
                        .Select(x => new
                        {
                            x.DocumentNumber,
                            x.FromLocation,
                            x.ToLocation,
                            x.Agent,
                            x.HeadId,
                            x.AgentId,
                            HeadFirst = x.Head != null ? x.Head.FirstName : null,
                            HeadLast = x.Head != null ? x.Head.LastName : null,
                            Passengers = x.Passengers.OrderBy(p => p.Id).Select(p => p.PassengerName).ToList()
                        })
                        .FirstOrDefaultAsync(ct);

                    if (f == null) return new ServiceNotificationContext(null, null, null, null);

                    var paxNames = f.Passengers.Where(p => !string.IsNullOrWhiteSpace(p)).Select(p => p!.Trim()).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
                    var applicantName = paxNames.Count > 0 ? string.Join(", ", paxNames) : null;
                    var headName = string.Join(" ", new[] { f.HeadFirst, f.HeadLast }.Where(s => !string.IsNullOrWhiteSpace(s))).Trim();
                    if (string.IsNullOrWhiteSpace(headName)) headName = await ResolveFallbackHeadOrAgentNameAsync(db, f.HeadId, f.AgentId, f.Agent, ct);
                    var route = !string.IsNullOrWhiteSpace(f.FromLocation) || !string.IsNullOrWhiteSpace(f.ToLocation)
                        ? $"{f.FromLocation} -> {f.ToLocation}".Trim()
                        : null;

                    return new ServiceNotificationContext(f.DocumentNumber, applicantName, string.IsNullOrWhiteSpace(headName) ? null : headName, route);
                }

                case "hotel_booking":
                case "hotels":
                case "hotel":
                {
                    var ht = await db.HotelBookings.AsNoTracking()
                        .Where(x => x.Id == serviceId)
                        .Select(x => new
                        {
                            x.DocumentNumber,
                            x.GuestName,
                            x.Country,
                            x.Agent,
                            x.HeadId,
                            x.AgentId,
                            HeadFirst = x.Head != null ? x.Head.FirstName : null,
                            HeadLast = x.Head != null ? x.Head.LastName : null
                        })
                        .FirstOrDefaultAsync(ct);

                    if (ht == null) return new ServiceNotificationContext(null, null, null, null);

                    var headName = string.Join(" ", new[] { ht.HeadFirst, ht.HeadLast }.Where(s => !string.IsNullOrWhiteSpace(s))).Trim();
                    if (string.IsNullOrWhiteSpace(headName)) headName = await ResolveFallbackHeadOrAgentNameAsync(db, ht.HeadId, ht.AgentId, ht.Agent, ct);

                    return new ServiceNotificationContext(
                        ht.DocumentNumber,
                        string.IsNullOrWhiteSpace(ht.GuestName) ? null : ht.GuestName,
                        string.IsNullOrWhiteSpace(headName) ? null : headName,
                        string.IsNullOrWhiteSpace(ht.Country) ? null : ht.Country);
                }

                case "vfs_appointment":
                case "vfs":
                {
                    var vfs = await db.VfsAppointments.AsNoTracking()
                        .Where(x => x.Id == serviceId)
                        .Select(x => new
                        {
                            x.DocumentNumber,
                            x.Name,
                            x.Country,
                            x.Agent,
                            x.HeadId,
                            x.AgentId,
                            HeadFirst = x.Head != null ? x.Head.FirstName : null,
                            HeadLast = x.Head != null ? x.Head.LastName : null
                        })
                        .FirstOrDefaultAsync(ct);

                    if (vfs == null) return new ServiceNotificationContext(null, null, null, null);

                    var headName = string.Join(" ", new[] { vfs.HeadFirst, vfs.HeadLast }.Where(s => !string.IsNullOrWhiteSpace(s))).Trim();
                    if (string.IsNullOrWhiteSpace(headName)) headName = await ResolveFallbackHeadOrAgentNameAsync(db, vfs.HeadId, vfs.AgentId, vfs.Agent, ct);

                    return new ServiceNotificationContext(
                        vfs.DocumentNumber,
                        string.IsNullOrWhiteSpace(vfs.Name) ? null : vfs.Name,
                        string.IsNullOrWhiteSpace(headName) ? null : headName,
                        string.IsNullOrWhiteSpace(vfs.Country) ? null : vfs.Country);
                }

                case "holiday_package":
                case "holidays":
                case "holiday":
                {
                    var hl = await db.HolidayPackages.AsNoTracking()
                        .Where(x => x.Id == serviceId)
                        .Select(x => new
                        {
                            x.DocumentNumber,
                            x.PassengerName,
                            x.Country,
                            x.Agent,
                            x.HeadId,
                            x.AgentId,
                            HeadFirst = x.Head != null ? x.Head.FirstName : null,
                            HeadLast = x.Head != null ? x.Head.LastName : null
                        })
                        .FirstOrDefaultAsync(ct);

                    if (hl == null) return new ServiceNotificationContext(null, null, null, null);

                    var headName = string.Join(" ", new[] { hl.HeadFirst, hl.HeadLast }.Where(s => !string.IsNullOrWhiteSpace(s))).Trim();
                    if (string.IsNullOrWhiteSpace(headName)) headName = await ResolveFallbackHeadOrAgentNameAsync(db, hl.HeadId, hl.AgentId, hl.Agent, ct);

                    return new ServiceNotificationContext(
                        hl.DocumentNumber,
                        string.IsNullOrWhiteSpace(hl.PassengerName) ? null : hl.PassengerName,
                        string.IsNullOrWhiteSpace(headName) ? null : headName,
                        string.IsNullOrWhiteSpace(hl.Country) ? null : hl.Country);
                }

                case "transportation":
                case "transport":
                {
                    var tr = await db.Transportations.AsNoTracking()
                        .Where(x => x.Id == serviceId)
                        .Select(x => new
                        {
                            x.DocumentNumber,
                            x.Name,
                            x.Pickup,
                            x.Drop,
                            x.Agent,
                            x.HeadId,
                            x.AgentId,
                            HeadFirst = x.Head != null ? x.Head.FirstName : null,
                            HeadLast = x.Head != null ? x.Head.LastName : null
                        })
                        .FirstOrDefaultAsync(ct);

                    if (tr == null) return new ServiceNotificationContext(null, null, null, null);

                    var headName = string.Join(" ", new[] { tr.HeadFirst, tr.HeadLast }.Where(s => !string.IsNullOrWhiteSpace(s))).Trim();
                    if (string.IsNullOrWhiteSpace(headName)) headName = await ResolveFallbackHeadOrAgentNameAsync(db, tr.HeadId, tr.AgentId, tr.Agent, ct);
                    var route = !string.IsNullOrWhiteSpace(tr.Pickup) || !string.IsNullOrWhiteSpace(tr.Drop)
                        ? $"{tr.Pickup} -> {tr.Drop}".Trim()
                        : null;

                    return new ServiceNotificationContext(
                        tr.DocumentNumber,
                        string.IsNullOrWhiteSpace(tr.Name) ? null : tr.Name,
                        string.IsNullOrWhiteSpace(headName) ? null : headName,
                        route);
                }

                case "other_service":
                case "other-services":
                case "other":
                {
                    var ot = await db.OtherServices.AsNoTracking()
                        .Where(x => x.Id == serviceId)
                        .Select(x => new
                        {
                            x.DocumentNumber,
                            x.Name,
                            x.ServiceName,
                            x.Agent,
                            x.HeadId,
                            x.AgentId,
                            HeadFirst = x.Head != null ? x.Head.FirstName : null,
                            HeadLast = x.Head != null ? x.Head.LastName : null
                        })
                        .FirstOrDefaultAsync(ct);

                    if (ot == null) return new ServiceNotificationContext(null, null, null, null);

                    var headName = string.Join(" ", new[] { ot.HeadFirst, ot.HeadLast }.Where(s => !string.IsNullOrWhiteSpace(s))).Trim();
                    if (string.IsNullOrWhiteSpace(headName)) headName = await ResolveFallbackHeadOrAgentNameAsync(db, ot.HeadId, ot.AgentId, ot.Agent, ct);

                    return new ServiceNotificationContext(
                        ot.DocumentNumber,
                        string.IsNullOrWhiteSpace(ot.Name) ? null : ot.Name,
                        string.IsNullOrWhiteSpace(headName) ? null : headName,
                        string.IsNullOrWhiteSpace(ot.ServiceName) ? null : ot.ServiceName);
                }

                case "receipt":
                case "receipts":
                {
                    var rc = await db.Receipts.AsNoTracking()
                        .Where(x => x.Id == serviceId)
                        .Select(x => new
                        {
                            DocNo = x.DocumentNumber ?? x.ReceiptId,
                            x.HeadId,
                            x.AgentId,
                            HeadFirst = x.Head != null ? x.Head.FirstName : null,
                            HeadLast = x.Head != null ? x.Head.LastName : null
                        })
                        .FirstOrDefaultAsync(ct);

                    if (rc == null) return new ServiceNotificationContext(null, null, null, null);

                    var headName = string.Join(" ", new[] { rc.HeadFirst, rc.HeadLast }.Where(s => !string.IsNullOrWhiteSpace(s))).Trim();
                    if (string.IsNullOrWhiteSpace(headName)) headName = await ResolveFallbackHeadOrAgentNameAsync(db, rc.HeadId, rc.AgentId, null, ct);

                    return new ServiceNotificationContext(rc.DocNo, null, string.IsNullOrWhiteSpace(headName) ? null : headName, null);
                }
            }
        }
        catch
        {
            // Return empty context on transient DB failure
        }

        return new ServiceNotificationContext(null, null, null, null);
    }

    private static async Task<string?> ResolveFallbackHeadOrAgentNameAsync(
        ISalesPortalDbContext db,
        long? headId,
        long? agentId,
        string? fallbackAgentName,
        CancellationToken ct)
    {
        var lookupId = headId ?? agentId;
        if (lookupId.HasValue && lookupId.Value > 0)
        {
            var head = await db.Heads.AsNoTracking()
                .Where(h => h.Id == lookupId.Value)
                .Select(h => new { h.FirstName, h.LastName })
                .FirstOrDefaultAsync(ct);
            if (head != null)
            {
                var full = string.Join(" ", new[] { head.FirstName, head.LastName }.Where(s => !string.IsNullOrWhiteSpace(s))).Trim();
                if (!string.IsNullOrWhiteSpace(full)) return full;
            }
        }

        return !string.IsNullOrWhiteSpace(fallbackAgentName) ? fallbackAgentName.Trim() : null;
    }

    public static async Task<string> GetDocumentNumberAsync(
        ISalesPortalDbContext db,
        string serviceType,
        long serviceId,
        CancellationToken ct)
    {
        var type = serviceType?.ToLowerInvariant() ?? "";
        string? docNo = null;

        switch (type)
        {
            case "visa_application":
            case "visa":
            case "visas":
                docNo = await db.SalesVisaApplications.AsNoTracking().Where(x => x.Id == serviceId).Select(x => x.DocumentNumber).FirstOrDefaultAsync(ct);
                break;
            case "vfs_appointment":
            case "vfs":
                docNo = await db.VfsAppointments.AsNoTracking().Where(x => x.Id == serviceId).Select(x => x.DocumentNumber).FirstOrDefaultAsync(ct);
                break;
            case "holiday_package":
            case "holidays":
            case "holiday":
                docNo = await db.HolidayPackages.AsNoTracking().Where(x => x.Id == serviceId).Select(x => x.DocumentNumber).FirstOrDefaultAsync(ct);
                break;
            case "flight_booking":
            case "flights":
            case "flight":
                docNo = await db.FlightBookings.AsNoTracking().Where(x => x.Id == serviceId).Select(x => x.DocumentNumber).FirstOrDefaultAsync(ct);
                break;
            case "hotel_booking":
            case "hotels":
            case "hotel":
                docNo = await db.HotelBookings.AsNoTracking().Where(x => x.Id == serviceId).Select(x => x.DocumentNumber).FirstOrDefaultAsync(ct);
                break;
            case "transportation":
            case "transport":
                docNo = await db.Transportations.AsNoTracking().Where(x => x.Id == serviceId).Select(x => x.DocumentNumber).FirstOrDefaultAsync(ct);
                break;
            case "other_service":
            case "other-services":
            case "other":
                docNo = await db.OtherServices.AsNoTracking().Where(x => x.Id == serviceId).Select(x => x.DocumentNumber).FirstOrDefaultAsync(ct);
                break;
            case "receipt":
                docNo = await db.Receipts.AsNoTracking().Where(x => x.Id == serviceId).Select(x => x.DocumentNumber ?? x.ReceiptId).FirstOrDefaultAsync(ct);
                break;
        }

        return !string.IsNullOrWhiteSpace(docNo) ? docNo : $"#{serviceId}";
    }

    public static async Task<(long? HeadId, long? AgentId)> GetHeadAndAgentIdsAsync(
        ISalesPortalDbContext db,
        string serviceType,
        long serviceId,
        CancellationToken ct)
    {
        var type = serviceType?.ToLowerInvariant() ?? "";
        switch (type)
        {
            case "visa_application":
            case "visa":
            case "visas":
                var v = await db.SalesVisaApplications.AsNoTracking().Where(x => x.Id == serviceId).Select(x => new { x.HeadId, x.AgentId }).FirstOrDefaultAsync(ct);
                return (v?.HeadId, v?.AgentId);
            case "vfs_appointment":
            case "vfs":
                var vfs = await db.VfsAppointments.AsNoTracking().Where(x => x.Id == serviceId).Select(x => new { x.HeadId, x.AgentId }).FirstOrDefaultAsync(ct);
                return (vfs?.HeadId, vfs?.AgentId);
            case "holiday_package":
            case "holidays":
            case "holiday":
                var h = await db.HolidayPackages.AsNoTracking().Where(x => x.Id == serviceId).Select(x => new { x.HeadId, x.AgentId }).FirstOrDefaultAsync(ct);
                return (h?.HeadId, h?.AgentId);
            case "flight_booking":
            case "flights":
            case "flight":
                var f = await db.FlightBookings.AsNoTracking().Where(x => x.Id == serviceId).Select(x => new { x.HeadId, x.AgentId }).FirstOrDefaultAsync(ct);
                return (f?.HeadId, f?.AgentId);
            case "hotel_booking":
            case "hotels":
            case "hotel":
                var ht = await db.HotelBookings.AsNoTracking().Where(x => x.Id == serviceId).Select(x => new { x.HeadId, x.AgentId }).FirstOrDefaultAsync(ct);
                return (ht?.HeadId, ht?.AgentId);
            case "transportation":
            case "transport":
                var t = await db.Transportations.AsNoTracking().Where(x => x.Id == serviceId).Select(x => new { x.HeadId, x.AgentId }).FirstOrDefaultAsync(ct);
                return (t?.HeadId, t?.AgentId);
            case "other_service":
            case "other-services":
            case "other":
                var o = await db.OtherServices.AsNoTracking().Where(x => x.Id == serviceId).Select(x => new { x.HeadId, x.AgentId }).FirstOrDefaultAsync(ct);
                return (o?.HeadId, o?.AgentId);
            case "receipt":
                var r = await db.Receipts.AsNoTracking().Where(x => x.Id == serviceId).Select(x => new { x.HeadId, x.AgentId }).FirstOrDefaultAsync(ct);
                return (r?.HeadId, r?.AgentId);
        }
        return (null, null);
    }

    public static async Task<(string? Name, string? Email)> GetAgentFromAccountsApiAsync(long agentId, CancellationToken ct)
    {
        try
        {
            using var client = new System.Net.Http.HttpClient();
            client.Timeout = TimeSpan.FromSeconds(4);
            if (!string.IsNullOrWhiteSpace(AccountsPortalApiKey))
            {
                client.DefaultRequestHeaders.Add("X-OPS-KEY", AccountsPortalApiKey);
            }

            var baseUrl = (string.IsNullOrWhiteSpace(AccountsPortalBaseUrl) ? "https://accountstexas.runasp.net" : AccountsPortalBaseUrl).TrimEnd('/');

            try
            {
                using var cts1 = CancellationTokenSource.CreateLinkedTokenSource(ct);
                cts1.CancelAfter(TimeSpan.FromSeconds(3));
                var response = await client.GetAsync($"{baseUrl}/api/public/agents/{agentId}", cts1.Token);
                if (response.IsSuccessStatusCode)
                {
                    var agent = await response.Content.ReadFromJsonAsync<AccountsAgentDto>(cancellationToken: cts1.Token);
                    if (agent != null && !string.IsNullOrWhiteSpace(agent.EmailId))
                    {
                        var name = string.Join(" ", new[] { agent.FirstName, agent.LastName }.Where(s => !string.IsNullOrWhiteSpace(s))).Trim();
                        return (name, agent.EmailId);
                    }
                }
            }
            catch
            {
                // Fallback to bulk list
            }

            using var cts2 = CancellationTokenSource.CreateLinkedTokenSource(ct);
            cts2.CancelAfter(TimeSpan.FromSeconds(3));
            var listResponse = await client.GetAsync($"{baseUrl}/api/public/agents", cts2.Token);
            if (listResponse.IsSuccessStatusCode)
            {
                var agents = await listResponse.Content.ReadFromJsonAsync<System.Collections.Generic.List<AccountsAgentDto>>(cancellationToken: cts2.Token);
                var match = agents?.FirstOrDefault(a => a.Id == agentId);
                if (match != null && !string.IsNullOrWhiteSpace(match.EmailId))
                {
                    var name = string.Join(" ", new[] { match.FirstName, match.LastName }.Where(s => !string.IsNullOrWhiteSpace(s))).Trim();
                    return (name, match.EmailId);
                }
            }
        }
        catch
        {
            // Silently fallback on API error
        }
        return (null, null);
    }

    private sealed class AccountsAgentDto
    {
        public long Id { get; set; }
        public string FirstName { get; set; } = string.Empty;
        public string LastName { get; set; } = string.Empty;
        public string? EmailId { get; set; }
        public string? PhoneNo { get; set; }
    }

    public static async Task SendHeadEmailNotificationAsync(
        ISalesPortalDbContext db,
        long? headId,
        long? agentId,
        string serviceType,
        long serviceId,
        string status,
        decimal amount,
        string details,
        CancellationToken ct,
        string? documentNumber = null,
        bool isCreation = false,
        string? applicantNames = null,
        string? country = null)
    {
        try
        {
            if (!ShouldSendEmailForEvent(serviceType, status, isCreation))
            {
                return;
            }

            if (!headId.HasValue && !agentId.HasValue)
            {
                var (hId, aId) = await GetHeadAndAgentIdsAsync(db, serviceType, serviceId, ct);
                headId = hId;
                agentId = aId;
            }

            string? recipientEmail = null;
            string? recipientName = null;
            string recipientType = agentId.HasValue && !headId.HasValue ? "Agent" : "Head";

            // 1. Check local db.Heads table for Head or Agent entity
            Head? head = null;
            if (headId.HasValue)
            {
                head = await db.Heads.AsNoTracking().FirstOrDefaultAsync(h => h.Id == headId.Value && h.DeletedAt == null, ct);
            }
            if (head == null && agentId.HasValue)
            {
                head = await db.Heads.AsNoTracking().FirstOrDefaultAsync(h => h.Id == agentId.Value && h.DeletedAt == null, ct);
                if (head != null) recipientType = string.Equals(head.Type, "agent", StringComparison.OrdinalIgnoreCase) ? "Agent" : "Head";
            }

            if (head != null)
            {
                if (string.Equals(head.Type, "agent", StringComparison.OrdinalIgnoreCase))
                {
                    recipientType = "Agent";
                }
                if (!string.IsNullOrWhiteSpace(head.Email))
                {
                    recipientEmail = head.Email.Trim();
                    recipientName = string.Join(" ", new[] { head.FirstName, head.LastName }.Where(s => !string.IsNullOrWhiteSpace(s))).Trim();
                    if (string.IsNullOrWhiteSpace(recipientName))
                    {
                        recipientName = string.Equals(head.Type, "agent", StringComparison.OrdinalIgnoreCase) ? "Valued Agent" : "Valued Customer";
                    }
                }
            }

            // 2. If email was not resolved from db.Heads, lookup Agent in AccountsPortal API
            if (string.IsNullOrWhiteSpace(recipientEmail))
            {
                var targetAgentId = agentId ?? headId;
                if (targetAgentId.HasValue)
                {
                    var (apiAgentName, apiAgentEmail) = await GetAgentFromAccountsApiAsync(targetAgentId.Value, ct);
                    if (!string.IsNullOrWhiteSpace(apiAgentEmail))
                    {
                        recipientEmail = apiAgentEmail.Trim();
                        recipientName = !string.IsNullOrWhiteSpace(apiAgentName) ? apiAgentName : "Valued Agent";
                        recipientType = "Agent";
                    }
                }
            }

            var docNo = documentNumber;
            if (string.IsNullOrWhiteSpace(docNo))
            {
                docNo = await GetDocumentNumberAsync(db, serviceType, serviceId, ct);
            }

            if (IsVisaServiceType(serviceType) && (string.IsNullOrWhiteSpace(applicantNames) || string.IsNullOrWhiteSpace(country)))
            {
                var visaCtx = await ResolveServiceNotificationContextAsync(db, serviceType, serviceId, ct);
                if (string.IsNullOrWhiteSpace(applicantNames))
                {
                    applicantNames = visaCtx.ApplicantName;
                }
                if (string.IsNullOrWhiteSpace(country))
                {
                    country = visaCtx.Country;
                }
            }

            var serviceLabel = System.Globalization.CultureInfo.CurrentCulture.TextInfo.ToTitleCase(serviceType.Replace("_", " "));
            var statusText = status.Replace("_", " ").ToUpper();
            var eventSubject = isCreation ? $"[Texas Travels] New {serviceLabel} Record (#{docNo})" : $"[Texas Travels] {serviceLabel} Status Update: {statusText} (#{docNo})";

            if (string.IsNullOrWhiteSpace(recipientEmail))
            {
                await CreateEmailLogAsync(
                    db, null, serviceType, serviceId, docNo, applicantNames, status,
                    recipientType, recipientName, null, eventSubject,
                    "Skipped", "Recipient email address not found for Head/Agent.", ct);
                return;
            }

            var headName = recipientName ?? "Valued Customer / Agent";
            var headEmail = recipientEmail;

            var statusDisplay = status.Replace("_", " ").ToUpper();
            var badgeTone = ResolveStatusTone(status);
            var headingText = BuildFriendlyHeading(serviceLabel, status, isCreation);
            var introMessage = isCreation
                ? $"Your {serviceLabel.ToLower()} request (#{docNo}) has been successfully submitted and is currently being processed."
                : (badgeTone == "approved"
                    ? $"Great news! The status of your {serviceLabel.ToLower()} (#{docNo}) has been updated to {statusDisplay}."
                    : $"The status of your {serviceLabel.ToLower()} (#{docNo}) has been updated to {statusDisplay}.");

            var detailRows = BuildServiceDetailRows(
                serviceLabel,
                docNo,
                details,
                applicantNames,
                IsVisaServiceType(serviceType) ? country : null);

            var (emailBody, previewHtml) = BuildBrandedEmailContent(
                categoryLabel: isCreation ? "New Request Confirmation" : "Service Status Update",
                headingText: headingText,
                badgeText: statusDisplay,
                badgeTone: badgeTone,
                recipientName: headName,
                introText: introMessage,
                detailRows: detailRows,
                highlightLabel: "Total Amount",
                highlightValue: $"{amount:N3} BHD");

            if (string.IsNullOrWhiteSpace(SmtpServer) || string.IsNullOrWhiteSpace(SenderEmail))
            {
                await CreateEmailLogAsync(
                    db, null, serviceType, serviceId, docNo, applicantNames, status,
                    recipientType, headName, headEmail, eventSubject,
                    "Skipped", "SMTP server or sender email is not configured.", ct, previewHtml);
                return;
            }

            var validation = await NotificationEmailValidator.ValidateAsync(headEmail, ct);
            if (!validation.IsValid)
            {
                await CreateEmailLogAsync(
                    db, null, serviceType, serviceId, docNo, applicantNames, status,
                    recipientType, headName, headEmail, eventSubject,
                    "Failed", validation.ErrorMessage ?? "Invalid recipient email address.", ct, previewHtml);
                return;
            }

            var logId = await CreateEmailLogAsync(
                db, null, serviceType, serviceId, docNo, applicantNames, status,
                recipientType, headName, headEmail, eventSubject,
                "Pending", null, ct, previewHtml);

            var capturedHeadName = headName;
            var capturedHeadEmail = headEmail;
            var capturedSubject = eventSubject;
            var capturedEmailBody = emailBody;
            var capturedLogId = logId;

            _ = Task.Run(async () =>
            {
                try
                {
                    var emailMsg = new MimeMessage();
                    emailMsg.From.Add(new MailboxAddress("Texas Travels", SenderEmail));
                    emailMsg.To.Add(new MailboxAddress(capturedHeadName, capturedHeadEmail));
                    emailMsg.Subject = capturedSubject;
                    emailMsg.Body = capturedEmailBody;

                    using var client = new SmtpClient();
                    var secureSocketOption = EnableSsl ? SecureSocketOptions.SslOnConnect : SecureSocketOptions.StartTlsWhenAvailable;
                    await client.ConnectAsync(SmtpServer, SmtpPort, secureSocketOption, CancellationToken.None);
                    if (!string.IsNullOrWhiteSpace(SenderPassword))
                    {
                        await client.AuthenticateAsync(SenderEmail, SenderPassword, CancellationToken.None);
                    }
                    await client.SendAsync(emailMsg, CancellationToken.None);
                    await client.DisconnectAsync(true, CancellationToken.None);
                    await UpdateEmailLogStatusAsync(capturedLogId, "Sent", null, DateTime.UtcNow);
                    Console.WriteLine($"[SMTP SENT] Head notification sent to {capturedHeadEmail} ({capturedSubject})");
                }
                catch (Exception ex)
                {
                    await UpdateEmailLogStatusAsync(capturedLogId, "Failed", ex.Message, null);
                    Console.WriteLine($"[SMTP ERROR] Failed to send Head email notification: {ex.Message}");
                }
            });
        }
        catch (Exception ex)
        {
            Console.WriteLine($"[NOTIFICATION ERROR] Failed to prepare Head email notification: {ex.Message}");
        }
    }

    public static async Task CreateStatusChangedNotificationAsync(
        ISalesPortalDbContext db,
        long salesmanId,
        string serviceType,
        long serviceId,
        string status,
        decimal amount,
        string details,
        CancellationToken ct,
        string? documentNumber = null)
    {
        var context = await ResolveServiceNotificationContextAsync(db, serviceType, serviceId, ct);

        var docNo = documentNumber;
        if (string.IsNullOrWhiteSpace(docNo))
        {
            docNo = !string.IsNullOrWhiteSpace(context.DocumentNumber)
                ? context.DocumentNumber
                : await GetDocumentNumberAsync(db, serviceType, serviceId, ct);
        }

        var applicantNames = context.ApplicantName;
        if (string.IsNullOrWhiteSpace(applicantNames) && IsVisaServiceType(serviceType))
        {
            applicantNames = await GetVisaApplicantNamesAsync(db, serviceId, ct);
        }

        var docDisplay = docNo.StartsWith("#") ? docNo : $"#{docNo}";
        var statusLower = status.ToLowerInvariant().Replace("_", " ");
        var isDealCancelled = statusLower == "deal cancelled";
        var isRejectPending = statusLower == "reject pending";
        var isGovtPortalProcessing = statusLower == "govt portal processing";
        var isPrinted = statusLower == "printed";
        var action = statusLower == "success" || statusLower == "approved" || statusLower == "completed"
            ? "approved"
            : (statusLower == "document update requested"
                ? "document update requested"
                : (isDealCancelled
                    ? "deal cancelled"
                    : (isGovtPortalProcessing
                        ? "govt portal processing"
                        : (isPrinted
                            ? "printed"
                            : (isRejectPending ? "reject pending" : "rejected")))));
        var serviceLabel = serviceType.Replace("_", " ");
        var title = statusLower == "document update requested"
            ? $"{serviceLabel} Document Update Requested"
            : (isDealCancelled
                ? $"{serviceLabel} Deal Cancelled"
                : (isGovtPortalProcessing
                    ? $"{serviceLabel} Govt Portal Processing"
                    : (isPrinted ? $"{serviceLabel} Printed" : $"{serviceLabel} {action}")));
        var message = statusLower == "document update requested"
            ? $"Operations team requested a document update for {docDisplay}. Note: {details}"
            : (isDealCancelled
                ? $"Deal cancelled for {serviceLabel.ToLower()} {docDisplay}. Net recredit: {amount:N3} BHD."
                : (isGovtPortalProcessing
                    ? $"Your {serviceLabel.ToLower()} {docDisplay} status has been updated to Govt Portal Processing."
                    : (isPrinted
                        ? $"Your {serviceLabel.ToLower()} {docDisplay} status has been updated to Printed."
                        : $"Your {serviceLabel.ToLower()} {docDisplay} payment request has been {action} by the accountant (Amount: {amount:N3} BHD).")));

        var payload = new
        {
            title = title,
            message = message,
            serviceType = serviceType,
            serviceId = serviceId,
            documentNumber = docNo,
            status = status,
            amount = amount,
            details = details,
            applicantName = applicantNames,
            headName = context.HeadName,
            country = context.Country,
            createdAt = DateTime.UtcNow
        };

        var notification = new Notification
        {
            Id = Guid.NewGuid().ToString(),
            Type = "BookingPaymentStatusChanged",
            NotifiableType = "User",
            NotifiableId = salesmanId,
            Data = JsonSerializer.Serialize(payload),
            ReadAt = null,
            CreatedAt = DateTime.UtcNow,
            UpdatedAt = DateTime.UtcNow
        };

        db.Notifications.Add(notification);
        try { await db.SaveChangesAsync(ct); }
        catch (Exception ex) { Console.WriteLine($"[NOTIFICATION ERROR] Failed to save notification: {ex.Message}"); }

        if (!ShouldSendEmailForEvent(serviceType, status, isCreation: false))
        {
            return;
        }

        var visaCountry = IsVisaServiceType(serviceType) ? context.Country : null;

        // Also trigger Head email notification (Agent or Customer)
        await SendHeadEmailNotificationAsync(db, null, null, serviceType, serviceId, status, amount, details, ct, docNo, isCreation: false, applicantNames: applicantNames, country: visaCountry);

        // Pre-fetch user contact info while the DbContext is still alive (request-scoped).
        // Task.Run runs after the request ends and the DbContext will be disposed by then.
        string? recipientEmail = null;
        string? recipientName = null;
        try
        {
            var user = await db.Users.AsNoTracking()
                .Where(u => u.Id == salesmanId)
                .Select(u => new { u.Email, u.Name })
                .FirstOrDefaultAsync(ct);
            recipientEmail = user?.Email;
            recipientName = user?.Name;
        }
        catch { /* user lookup failed – skip email */ }

        var emailSubject = $"[Texas Travels] {title}";
        if (string.IsNullOrWhiteSpace(recipientEmail))
        {
            await CreateEmailLogAsync(
                db, notification.Id, serviceType, serviceId, docNo, applicantNames, status,
                "Salesman", recipientName, null, emailSubject,
                "Skipped", "Salesman email address not found.", ct);
            return;
        }

        var statusText = status.Replace("_", " ").ToUpper();
        var badgeTone = ResolveStatusTone(status);
        var formattedServiceLabel = System.Globalization.CultureInfo.CurrentCulture.TextInfo.ToTitleCase(serviceLabel);
        var headingText = BuildFriendlyHeading(formattedServiceLabel, status, isCreation: false);
        var detailRows = BuildServiceDetailRows(formattedServiceLabel, docNo, details, applicantNames, visaCountry);
        var (salesmanEmailBody, salesmanPreviewHtml) = BuildBrandedEmailContent(
            categoryLabel: "Service Status Update",
            headingText: headingText,
            badgeText: statusText,
            badgeTone: badgeTone,
            recipientName: recipientName ?? "",
            introText: message,
            detailRows: detailRows,
            highlightLabel: "Total Amount",
            highlightValue: $"{amount:N3} BHD");

        if (string.IsNullOrWhiteSpace(SmtpServer) || string.IsNullOrWhiteSpace(SenderEmail))
        {
            await CreateEmailLogAsync(
                db, notification.Id, serviceType, serviceId, docNo, applicantNames, status,
                "Salesman", recipientName, recipientEmail, emailSubject,
                "Skipped", "SMTP server or sender email is not configured.", ct, salesmanPreviewHtml);
            return;
        }

        var salesmanValidation = await NotificationEmailValidator.ValidateAsync(recipientEmail, ct);
        if (!salesmanValidation.IsValid)
        {
            await CreateEmailLogAsync(
                db, notification.Id, serviceType, serviceId, docNo, applicantNames, status,
                "Salesman", recipientName, recipientEmail, emailSubject,
                "Failed", salesmanValidation.ErrorMessage ?? "Invalid recipient email address.", ct, salesmanPreviewHtml);
            return;
        }

        var salesmanLogId = await CreateEmailLogAsync(
            db, notification.Id, serviceType, serviceId, docNo, applicantNames, status,
            "Salesman", recipientName, recipientEmail, emailSubject,
            "Pending", null, ct, salesmanPreviewHtml);

        {
            var capturedName    = recipientName ?? "";
            var capturedEmail   = recipientEmail;
            var capturedSubject = emailSubject;
            var capturedBody    = salesmanEmailBody;
            var capturedLogId   = salesmanLogId;

            // Fire-and-forget on a thread pool thread; DbContext is NOT used here.
            _ = Task.Run(async () =>
            {
                try
                {
                    await SendPreparedEmailNotificationAsync(
                        capturedName, capturedEmail,
                        capturedSubject, capturedBody,
                        capturedLogId, CancellationToken.None);
                }
                catch (Exception ex)
                {
                    await UpdateEmailLogStatusAsync(capturedLogId, "Failed", ex.Message, null);
                    Console.WriteLine($"[SMTP ERROR] Failed to send notification email: {ex.Message}");
                }
            });
        }
    }

    private static async Task SendPreparedEmailNotificationAsync(
        string userName,
        string userEmail,
        string subject,
        MimeEntity body,
        long? logId,
        CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(SmtpServer) || string.IsNullOrWhiteSpace(SenderEmail))
        {
            await UpdateEmailLogStatusAsync(logId, "Skipped", "SMTP server or sender email is not configured.", null);
            return; // Not configured
        }

        var emailMsg = new MimeMessage();
        emailMsg.From.Add(new MailboxAddress("Texas Travels", SenderEmail));
        emailMsg.To.Add(new MailboxAddress(userName, userEmail));
        emailMsg.Subject = subject;
        emailMsg.Body = body;

        using var client = new SmtpClient();
        var secureSocketOption = EnableSsl ? SecureSocketOptions.SslOnConnect : SecureSocketOptions.StartTlsWhenAvailable;
        await client.ConnectAsync(SmtpServer, SmtpPort, secureSocketOption, ct);
        if (!string.IsNullOrWhiteSpace(SenderPassword))
        {
            await client.AuthenticateAsync(SenderEmail, SenderPassword, ct);
        }
        await client.SendAsync(emailMsg, ct);
        await client.DisconnectAsync(true, ct);
        await UpdateEmailLogStatusAsync(logId, "Sent", null, DateTime.UtcNow);
        Console.WriteLine($"[SMTP SENT] Salesman status notification sent to {userEmail} ({subject})");
    }

    public static async Task SendLeadReminderNotificationAsync(
        ISalesPortalDbContext db,
        Lead lead,
        CancellationToken ct)
    {
        var title = $"Lead Follow-up Reminder: {lead.Name}";
        var message = $"Follow-up reminder due for prospect {lead.Name} ({lead.CountryCode} {lead.MobileNo}).";

        var payload = new
        {
            title = title,
            message = message,
            serviceType = "lead_reminder",
            serviceId = lead.Id,
            status = "Pending",
            details = $"Services: {lead.Services ?? "N/A"} | Source: {lead.LeadSource ?? "N/A"}",
            createdAt = DateTime.UtcNow
        };

        var notification = new Notification
        {
            Id = Guid.NewGuid().ToString(),
            Type = "LeadReminderDue",
            NotifiableType = "User",
            NotifiableId = lead.CreatedBy,
            Data = JsonSerializer.Serialize(payload),
            ReadAt = null,
            CreatedAt = DateTime.UtcNow,
            UpdatedAt = DateTime.UtcNow
        };

        db.Notifications.Add(notification);
        await db.SaveChangesAsync(ct);

        long? logId = null;
        try
        {
            var user = await db.Users.AsNoTracking().FirstOrDefaultAsync(u => u.Id == lead.CreatedBy, ct);
            var emailSubject = $"[Texas Travels] {title}";

            if (user == null || string.IsNullOrWhiteSpace(user.Email))
            {
                await CreateEmailLogAsync(
                    db, notification.Id, "lead_reminder", lead.Id, null, lead.Name, "Pending",
                    "LeadOwner", user?.Name, null, emailSubject,
                    "Skipped", "Lead owner email address not found.", ct);
                return;
            }

            var leadRows = new List<(string Label, string Value, bool Emphasize)>
            {
                ("Prospect Name", lead.Name, true),
                ("Contact Mobile", $"{lead.CountryCode} {lead.MobileNo}".Trim(), false),
                ("Lead Source", lead.LeadSource ?? "N/A", false),
                ("Status", lead.Status, false),
                ("Description / Notes", string.IsNullOrWhiteSpace(lead.Description) ? "No description provided." : lead.Description, false)
            };

            var (leadEmailBody, leadPreviewHtml) = BuildBrandedEmailContent(
                categoryLabel: "CRM Follow-Up Alert",
                headingText: "Lead Follow-up Reminder",
                badgeText: "REMINDER DUE TODAY",
                badgeTone: "warning",
                recipientName: user.Name,
                introText: $"This is an automated reminder to follow up with your sales prospect {lead.Name}.",
                detailRows: leadRows);

            if (string.IsNullOrWhiteSpace(SmtpServer) || string.IsNullOrWhiteSpace(SenderEmail))
            {
                await CreateEmailLogAsync(
                    db, notification.Id, "lead_reminder", lead.Id, null, lead.Name, "Pending",
                    "LeadOwner", user.Name, user.Email, emailSubject,
                    "Skipped", "SMTP server or sender email is not configured.", ct, leadPreviewHtml);
                return;
            }

            var leadEmailValidation = await NotificationEmailValidator.ValidateAsync(user.Email, ct);
            if (!leadEmailValidation.IsValid)
            {
                await CreateEmailLogAsync(
                    db, notification.Id, "lead_reminder", lead.Id, null, lead.Name, "Pending",
                    "LeadOwner", user.Name, user.Email, emailSubject,
                    "Failed", leadEmailValidation.ErrorMessage ?? "Invalid recipient email address.", ct, leadPreviewHtml);
                return;
            }

            logId = await CreateEmailLogAsync(
                db, notification.Id, "lead_reminder", lead.Id, null, lead.Name, "Pending",
                "LeadOwner", user.Name, user.Email, emailSubject,
                "Pending", null, ct, leadPreviewHtml);

            var emailMsg = new MimeMessage();
            emailMsg.From.Add(new MailboxAddress("Texas Travels", SenderEmail));
            emailMsg.To.Add(new MailboxAddress(user.Name, user.Email));
            emailMsg.Subject = emailSubject;
            emailMsg.Body = leadEmailBody;

            using var client = new SmtpClient();
            var secureSocketOption = EnableSsl ? SecureSocketOptions.SslOnConnect : SecureSocketOptions.StartTlsWhenAvailable;
            await client.ConnectAsync(SmtpServer, SmtpPort, secureSocketOption, ct);
            if (!string.IsNullOrWhiteSpace(SenderPassword))
            {
                await client.AuthenticateAsync(SenderEmail, SenderPassword, ct);
            }
            await client.SendAsync(emailMsg, ct);
            await client.DisconnectAsync(true, ct);
            await UpdateEmailLogStatusAsync(logId, "Sent", null, DateTime.UtcNow);
            Console.WriteLine($"[SMTP SENT] Lead reminder sent to {user.Email} ([Texas Travels] {title})");
        }
        catch (Exception ex)
        {
            await UpdateEmailLogStatusAsync(logId, "Failed", ex.Message, null);
            Console.WriteLine($"[SMTP ERROR] Failed to send lead reminder email: {ex.Message}");
        }
    }
}
