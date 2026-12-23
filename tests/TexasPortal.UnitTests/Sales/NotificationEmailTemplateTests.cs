using System;
using System.Linq;
using MimeKit;
using TexasPortal.Application.Sales.Notifications;

namespace TexasPortal.UnitTests.Sales;

public sealed class NotificationEmailTemplateTests
{
    [Fact]
    public void BuildBrandedEmailContent_IncludesGoogleReviewCardAndAllSocialLinks_WithInlinePngResources()
    {
        var rows = NotificationHelper.BuildServiceDetailRows(
            serviceLabel: "Visa",
            docNo: "VISA-2026-0418",
            details: "Schengen Tourist Visa (2 Applicants), Ready for Collection",
            applicantNames: "Ahmed Al-Mansoor");

        var (body, previewHtml) = NotificationHelper.BuildBrandedEmailContent(
            categoryLabel: "Service Status Update",
            headingText: "Visa Approved",
            badgeText: "Approved",
            badgeTone: "approved",
            recipientName: "Ahmed Al-Mansoor",
            introText: "Great news! The status of your visa (#VISA-2026-0418) has been updated to APPROVED.",
            detailRows: rows,
            highlightLabel: "Total Amount",
            highlightValue: "145.000 BHD");

        var multipart = Assert.IsAssignableFrom<Multipart>(body);
        var related = Assert.IsType<MultipartRelated>(multipart.OfType<MultipartRelated>().Single());
        var textPart = multipart.OfType<TextPart>().Single();

        var cids = related
            .OfType<MimePart>()
            .Select(p => p.ContentId)
            .Where(id => !string.IsNullOrWhiteSpace(id))
            .ToHashSet(StringComparer.Ordinal);

        Assert.Contains("texas-logo", cids);
        Assert.Contains("email-stars", cids);
        Assert.Contains("email-plane-trail", cids);
        Assert.Contains("email-google-g", cids);
        Assert.Contains("email-social-instagram", cids);
        Assert.Contains("email-social-facebook", cids);
        Assert.Contains("email-social-linkedin", cids);

        var htmlPart = related.OfType<TextPart>().Single();
        var emailHtml = htmlPart.Text;

        Assert.Contains("How was your experience?", emailHtml);
        Assert.Contains("Your feedback helps us improve.", emailHtml);
        Assert.Contains("Rate us on Google", emailHtml);
        Assert.Contains("Follow us on social media", emailHtml);
        Assert.Contains("https://share.google/MB8rnNcspLCuVvKCN", emailHtml);
        Assert.Contains("https://www.instagram.com/texas_travel_tourism/?hl=en", emailHtml);
        Assert.Contains("https://www.facebook.com/texas.travel.tourism/", emailHtml);
        Assert.Contains("https://www.linkedin.com/in/sharaf-thayyil-a076a4224/", emailHtml);
        Assert.Contains("This is an automated notification. Do not reply to this email.", emailHtml);

        // Preview HTML stored for portal logs should resolve all cid: images to inline data URIs / remote logo
        Assert.DoesNotContain("cid:", previewHtml, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("data:image/png;base64,", previewHtml);

        // Plain-text fallback also includes review & social URLs
        Assert.Contains("https://share.google/MB8rnNcspLCuVvKCN", textPart.Text);
        Assert.Contains("https://www.instagram.com/texas_travel_tourism/?hl=en", textPart.Text);
        Assert.Contains("https://www.facebook.com/texas.travel.tourism/", textPart.Text);
        Assert.Contains("https://www.linkedin.com/in/sharaf-thayyil-a076a4224/", textPart.Text);
    }
}
