using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.EntityFrameworkCore;
using MimeKit;
using TexasPortal.Application.Persistence;
using TexasPortal.Application.Sales.Notifications;
using TexasPortal.Domain.Entities;
using TexasPortal.Infrastructure.Persistence;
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

    private static SalesPortalDbContext CreateInMemoryDbContext()
    {
        var options = new DbContextOptionsBuilder<SalesPortalDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .Options;
        return new SalesPortalDbContext(options);
    }

    [Fact]
    public void BuildServiceDetailRows_IncludesApplicantsRowOnlyWhenProvided()
    {
        var withApplicants = NotificationHelper.BuildServiceDetailRows(
            "Visa Application",
            "TXSVISA-101",
            "Schengen Tourist Visa",
            "Ali Hassan, Sara Ahmed");

        Assert.Equal(4, withApplicants.Count);
        Assert.Contains(withApplicants, r => r.Label == "Applicant(s)" && r.Value == "Ali Hassan, Sara Ahmed" && r.Emphasize);

        var withoutApplicants = NotificationHelper.BuildServiceDetailRows(
            "Flight Booking",
            "TXSFLT-202",
            "BAH -> DXB",
            null);

        Assert.Equal(3, withoutApplicants.Count);
        Assert.DoesNotContain(withoutApplicants, r => r.Label == "Applicant(s)");
    }

    [Fact]
    public async Task GetVisaApplicantNamesAsync_ResolvesFormattedNamesInOrder()
    {
        using var context = CreateInMemoryDbContext();
        ISalesPortalDbContext db = context;
        db.SalesVisaApplicants.AddRange(
            new SalesVisaApplicant { Id = 1, SalesVisaApplicationId = 55, FName = "Ali", LName = "Hassan" },
            new SalesVisaApplicant { Id = 2, SalesVisaApplicationId = 55, FName = "Sara", LName = "Ahmed" },
            new SalesVisaApplicant { Id = 3, SalesVisaApplicationId = 99, FName = "Other", LName = "Person" }
        );
        await db.SaveChangesAsync(CancellationToken.None);

        var result = await NotificationHelper.GetVisaApplicantNamesAsync(db, 55, CancellationToken.None);

        Assert.Equal("Ali Hassan, Sara Ahmed", result);
    }

    [Fact]
    public async Task SendHeadEmailNotificationAsync_LogsSkippedWithApplicantNames_WhenSmtpOrEmailMissing()
    {
        using var context = CreateInMemoryDbContext();
        ISalesPortalDbContext db = context;
        var prevServer = NotificationHelper.SmtpServer;
        var prevSender = NotificationHelper.SenderEmail;

        try
        {
            NotificationHelper.SmtpServer = "";
            NotificationHelper.SenderEmail = "";

            db.Heads.Add(new Head
            {
                Id = 10,
                FirstName = "Ahmed",
                LastName = "Customer",
                Email = "ahmed@example.com",
                MobileNo = "33000000",
                Address = "Manama",
                Type = "customer"
            });
            db.SalesVisaApplications.Add(new SalesVisaApplication
            {
                Id = 77,
                DocumentNumber = "TXSVISA-77",
                UserId = 1,
                ClientType = "customer",
                HeadId = 10,
                VisaPackName = "UK Visitor"
            });
            db.SalesVisaApplicants.Add(new SalesVisaApplicant
            {
                Id = 1,
                SalesVisaApplicationId = 77,
                FName = "Fatima",
                LName = "Noor"
            });
            await db.SaveChangesAsync(CancellationToken.None);

            await NotificationHelper.SendHeadEmailNotificationAsync(
                db, 10, null, "visa_application", 77, "submitted", 150m,
                "UK Visitor (1 applicant(s))", CancellationToken.None, "TXSVISA-77", isCreation: true);

            var log = await db.NotificationEmailLogs.SingleAsync();
            Assert.Equal("Skipped", log.Status);
            Assert.Equal("visa_application", log.ServiceType);
            Assert.Equal(77, log.ServiceId);
            Assert.Equal("TXSVISA-77", log.DocumentNumber);
            Assert.Equal("Fatima Noor", log.ApplicantNames);
            Assert.Equal("ahmed@example.com", log.RecipientEmail);
            Assert.Contains("SMTP", log.ErrorMessage);
        }
        finally
        {
            NotificationHelper.SmtpServer = prevServer;
            NotificationHelper.SenderEmail = prevSender;
        }
    }
}
