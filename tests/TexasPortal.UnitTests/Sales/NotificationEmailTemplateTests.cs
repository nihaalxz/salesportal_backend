using System.Collections.Generic;
using System.Linq;
using MimeKit;
using TexasPortal.Application.Sales.Notifications;
using Xunit;

namespace TexasPortal.UnitTests.Sales;

public class NotificationEmailTemplateTests
{
    [Fact]
    public void BuildBrandedEmailBody_EmbedsTexasLogoAndPurpleBlueTheme()
    {
        var entity = NotificationHelper.BuildBrandedEmailBody(
            categoryLabel: "New Request Confirmation",
            headingText: "Visa Submitted",
            badgeText: "PENDING",
            badgeTone: "warning",
            recipientName: "Ali <Test>",
            introText: "Your visa request (#VISA-101) has been submitted.",
            detailRows: new List<(string Label, string Value, bool Emphasize)>
            {
                ("Service Type", "Visa", false),
                ("Document Number", "VISA-101", true),
                ("Details", "Applicant <A&B>", false)
            },
            highlightLabel: "Total Amount",
            highlightValue: "125.000 BHD");

        var msg = new MimeMessage { Body = entity };

        Assert.Contains("#3b2a8f", msg.HtmlBody);
        Assert.Contains("#2a1b6e", msg.HtmlBody);
        Assert.Contains("#5b3fd0", msg.HtmlBody);
        Assert.Contains("#9ff0e4", msg.HtmlBody);
        Assert.Contains("#1d1840", msg.HtmlBody);
        Assert.Contains("#efeafd", msg.HtmlBody);
        Assert.Contains("cid:texas-logo", msg.HtmlBody);
        Assert.Contains("Contact support", msg.HtmlBody);
        Assert.Contains("mailto:", msg.HtmlBody);
        Assert.Contains("Ali &lt;Test&gt;", msg.HtmlBody);
        Assert.Contains("Applicant &lt;A&amp;B&gt;", msg.HtmlBody);
        Assert.Contains("125.000 BHD", msg.HtmlBody);
        Assert.Contains("Total Amount: 125.000 BHD", msg.TextBody);

        var linkedLogo = msg.BodyParts.OfType<MimePart>().FirstOrDefault(p => p.ContentId == "texas-logo");
        Assert.NotNull(linkedLogo);
        Assert.Equal("image/png", linkedLogo!.ContentType.MimeType);
    }

    [Theory]
    [InlineData("receipt", "pending", true, false)]
    [InlineData("receipt", "success", true, false)]
    [InlineData("receipt", "rejected", false, false)]
    [InlineData("receipt", "cancelled", false, false)]
    [InlineData("receipt", "pending", false, false)]
    [InlineData("receipt", "approved", false, true)]
    [InlineData("receipt", "success", false, true)]
    [InlineData("visa_application", "submitted", true, true)]
    [InlineData("visa_application", "rejected", false, true)]
    public void ShouldSendEmailForEvent_OnlyAllowsReceiptEmailsOnApproval(
        string serviceType,
        string status,
        bool isCreation,
        bool expected)
    {
        Assert.Equal(expected, NotificationHelper.ShouldSendEmailForEvent(serviceType, status, isCreation));
    }
}
