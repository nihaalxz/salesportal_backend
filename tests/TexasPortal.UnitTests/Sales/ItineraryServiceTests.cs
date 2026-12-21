using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.EntityFrameworkCore;
using QuestPDF.Fluent;
using QuestPDF.Infrastructure;
using TexasPortal.Application.Persistence;
using TexasPortal.Application.Sales.Itineraries;
using TexasPortal.Contracts.Sales.Itineraries;
using TexasPortal.Domain.Common;
using TexasPortal.Domain.Entities;
using TexasPortal.Infrastructure.Pdf;
using TexasPortal.Infrastructure.Persistence;
using Xunit;

namespace TexasPortal.UnitTests.Sales;

public class ItineraryServiceTests
{
    private sealed class FakeDocGen : IDocumentNumberGenerator
    {
        private int _seq = 1;
        public Task<string> GenerateDocumentNumberAsync(string prefix, string sequenceName, CancellationToken ct = default)
            => Task.FromResult($"{prefix}{_seq++:D6}");
    }

    private static SalesPortalDbContext CreateInMemoryDbContext()
    {
        var options = new DbContextOptionsBuilder<SalesPortalDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .Options;
        return new SalesPortalDbContext(options);
    }

    private static UpsertItineraryRequest BuildSampleRequest(
        string title = "5N/6D Georgia Explorer",
        string clientType = "customer",
        long? headId = null,
        long? leadId = null,
        bool isTemplate = false) =>
        new(
            ClientType: clientType,
            HeadId: headId,
            AgentId: null,
            LeadId: leadId,
            QuotationId: null,
            ClientName: "Amina Noor",
            ClientContact: "+973 33112233",
            ClientEmail: "amina@example.com",
            Title: title,
            Destinations: "Georgia",
            BannerImageUrl: null,
            StartDate: new DateTime(2027, 1, 10),
            EndDate: null,
            DurationDays: 2,
            Nights: 1,
            AdultsCount: 2,
            ChildrenCount: 1,
            TravelType: "Family",
            HotelCategory: "4-Star",
            Currency: "BHD",
            PricePerPerson: 240m,
            TotalEstimatedPrice: 620m,
            ShowPricesInPdf: true,
            InclusionsText: "Return Flights\n4-Star Hotel with Breakfast",
            ExclusionsText: "Personal expenses",
            TermsText: "50% deposit upon confirmation.",
            InternalNotes: "Corner suite requested",
            Status: "Draft",
            IsTemplate: isTemplate,
            TemplateName: isTemplate ? title : null,
            Days: new List<UpsertItineraryDayRequest>
            {
                new(
                    DayNumber: 1,
                    Date: null,
                    Title: "Arrival in Tbilisi",
                    City: "Tbilisi",
                    Summary: "Airport welcome & check-in.",
                    AccommodationName: "Rooms Hotel Tbilisi",
                    RoomType: "Deluxe Twin",
                    MealPlan: "BB",
                    TransportSummary: "Private Vito Transfer",
                    ImageUrl: null,
                    SortOrder: 1,
                    Activities: new List<UpsertItineraryActivityRequest>
                    {
                        new(1, "14:00", "Transfer", "Airport Pickup", "Meet & greet at TBS.", "Tbilisi Airport", "GF-071", true),
                        new(2, "18:30", "Tour", "Old Town Evening Walk", "Peace Bridge & cable car.", "Old Tbilisi", null, true)
                    }
                ),
                new(
                    DayNumber: 2,
                    Date: null,
                    Title: "Kazbegi Mountain Excursion",
                    City: "Kazbegi",
                    Summary: "Full-day scenic mountain tour.",
                    AccommodationName: "Rooms Hotel Tbilisi",
                    RoomType: "Deluxe Twin",
                    MealPlan: "BB",
                    TransportSummary: "Private 4x4",
                    ImageUrl: null,
                    SortOrder: 2,
                    Activities: new List<UpsertItineraryActivityRequest>
                    {
                        new(1, "09:00", "Tour", "Ananuri & Gudauri Drive", "Panoramic mountain stops.", "Georgian Military Hwy", null, true)
                    }
                )
            }
        );

    [Fact]
    public async Task CreateUpdateDuplicateStatusDelete_RespectsOwnershipAndLogsLeadActivity()
    {
        using var db = CreateInMemoryDbContext();
        ISalesPortalDbContext ctx = db;

        db.UsersDbSet.Add(new User { Id = 10, Name = "Sara Sales", Email = "sara@texastravels.bh", UserType = "Salesman", Password = "hash" });
        db.HeadsDbSet.Add(new Head
        {
            Id = 50,
            FirstName = "Tariq",
            LastName = "Ali",
            Email = "tariq@example.com",
            MobileNo = "33001122",
            Address = "Manama",
            Type = "customer"
        });
        db.LeadsDbSet.Add(new Lead
        {
            Id = 77,
            CreatedBy = 10,
            Name = "Tariq Lead",
            CountryCode = "+973",
            MobileNo = "33001122",
            Status = "Qualified"
        });
        await db.SaveChangesAsync(CancellationToken.None);

        var service = new ItineraryService(ctx, new FakeDocGen());

        // Create
        var createRes = await service.CreateAsync(10, BuildSampleRequest(headId: 50, leadId: 77), CancellationToken.None);
        Assert.Equal(ItineraryMutationStatus.Success, createRes.Status);
        var created = createRes.Response!;
        Assert.Equal("TXSITN000001", created.DocumentNumber);
        Assert.Equal(2, created.Days.Count);
        Assert.Equal(new DateTime(2027, 1, 11), created.EndDate);
        Assert.Single(db.LeadActivitiesDbSet);

        // Other salesman cannot view
        var otherView = await service.GetByIdAsync(999, created.DocumentNumber, CancellationToken.None);
        Assert.Null(otherView);

        // Update replaces days & activities cleanly
        var updateReq = BuildSampleRequest(title: "Updated Georgia Escape", headId: 50, leadId: 77) with
        {
            Days = new List<UpsertItineraryDayRequest>
            {
                new(1, null, "Day 1 Only Revised", "Tbilisi", "Custom plan", null, null, null, null, null, 1, new List<UpsertItineraryActivityRequest>())
            }
        };
        var updateRes = await service.UpdateAsync(10, created.Id, updateReq, CancellationToken.None);
        Assert.Equal(ItineraryMutationStatus.Success, updateRes.Status);
        Assert.Equal("Updated Georgia Escape", updateRes.Response!.Title);
        Assert.Single(updateRes.Response.Days);

        // Duplicate as template
        var dupRes = await service.DuplicateAsync(10, created.Id, new DuplicateItineraryRequest(AsTemplate: true, TemplateName: "Georgia Quick Template"), CancellationToken.None);
        Assert.Equal(ItineraryMutationStatus.Success, dupRes.Status);
        Assert.True(dupRes.Response!.IsTemplate);
        Assert.Equal("Georgia Quick Template", dupRes.Response.TemplateName);

        // Status transition logs activity
        var statusRes = await service.UpdateStatusAsync(10, created.Id, "Shared", CancellationToken.None);
        Assert.Equal("Shared", statusRes.Response!.Status);
        Assert.Equal(2, db.LeadActivitiesDbSet.Count());

        // PDF renders non-empty bytes cleanly
        QuestPDF.Settings.License = LicenseType.Community;
        var pdfBytes = new ItineraryPdfDocument(created).GeneratePdf();
        Assert.NotNull(pdfBytes);
        Assert.True(pdfBytes.Length > 1000);

        // Soft delete hides from reads
        Assert.True(await service.DeleteAsync(10, created.Id, CancellationToken.None));
        Assert.Null(await service.GetByIdAsync(10, created.Id.ToString(), CancellationToken.None));
    }

    [Fact]
    public void ItineraryPdfDocument_RendersBannerAndDayImagesWithoutLayoutConflict()
    {
        QuestPDF.Settings.License = LicenseType.Community;
        var tempRoot = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "itn-pdf-test-" + Guid.NewGuid().ToString("N"));
        var uploadsDir = System.IO.Path.Combine(tempRoot, "uploads", "itinerary_images");
        System.IO.Directory.CreateDirectory(uploadsDir);

        try
        {
            // Minimal valid 1x1 PNG (and tall portrait image would previously fail FitWidth inside MaxHeight)
            var pngBytes = Convert.FromBase64String("iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mNk+A8AAQUBAScY42YAAAAASUVORK5CYII=");
            var bannerPath = System.IO.Path.Combine(uploadsDir, "banner.png");
            var dayPath = System.IO.Path.Combine(uploadsDir, "day1.png");
            System.IO.File.WriteAllBytes(bannerPath, pngBytes);
            System.IO.File.WriteAllBytes(dayPath, pngBytes);

            var detail = new ItineraryDetailResponse(
                Id: 1,
                DocumentNumber: "TXSITN000099",
                UserId: 1,
                SalesmanName: "Test Rep",
                HeadId: null,
                AgentId: null,
                LeadId: null,
                QuotationId: null,
                ClientType: "prospect",
                ClientName: "Test Client",
                ClientContact: null,
                ClientEmail: null,
                Title: "Discover Moscow",
                Destinations: "Russia",
                BannerImageUrl: "/uploads/itinerary_images/banner.png",
                StartDate: null,
                EndDate: null,
                DurationDays: 1,
                Nights: 0,
                AdultsCount: 2,
                ChildrenCount: 0,
                TravelType: "Family",
                HotelCategory: "4-Star",
                Currency: "BHD",
                PricePerPerson: 150m,
                TotalEstimatedPrice: 300m,
                ShowPricesInPdf: true,
                InclusionsText: "Hotel",
                ExclusionsText: "Visa",
                TermsText: "Standard",
                InternalNotes: null,
                Status: "Draft",
                IsTemplate: false,
                TemplateName: null,
                CreatedAt: DateTime.UtcNow,
                UpdatedAt: null,
                Days: new List<ItineraryDayDto>
                {
                    new(1, 1, null, "Arrival", "Moscow", "Check-in", "Hotel", null, "BB", null, "/uploads/itinerary_images/day1.png", 1, new List<ItineraryActivityDto>())
                }
            );

            var pdfBytes = new ItineraryPdfDocument(detail, tempRoot).GeneratePdf();
            Assert.NotNull(pdfBytes);
            Assert.True(pdfBytes.Length > 1000);

            // Also verify WebP banner + tall-ratio PNG render cleanly without QuestPDF constraint conflicts
            var webpBytes = Convert.FromBase64String("UklGRh4AAABXRUJQVlA4TBEAAAAvAAAAAAfQ//73v/+BiOh/AAA=");
            var webpBannerPath = System.IO.Path.Combine(uploadsDir, "banner.webp");
            System.IO.File.WriteAllBytes(webpBannerPath, webpBytes);
            var webpPdfBytes = new ItineraryPdfDocument(detail with { BannerImageUrl = "/uploads/itinerary_images/banner.webp" }, tempRoot).GeneratePdf();
            Assert.NotNull(webpPdfBytes);
            Assert.True(webpPdfBytes.Length > 1000);
        }
        finally
        {
            try { System.IO.Directory.Delete(tempRoot, true); } catch { }
        }
    }
}
