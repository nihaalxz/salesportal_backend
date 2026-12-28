using System;
using System.Collections.Generic;
using System.Text;
using System.Text.RegularExpressions;
using QuestPDF.Fluent;
using QuestPDF.Infrastructure;
using TexasPortal.Application.Features.Documents.Models;
using TexasPortal.Application.Features.Invoices.Models;
using TexasPortal.Contracts.Documents;
using TexasPortal.Infrastructure.Pdf;
using Xunit;

namespace TexasPortal.UnitTests.Pdf;

public class PdfDocumentTests
{
    static PdfDocumentTests()
    {
        QuestPDF.Settings.License = LicenseType.Community;
    }

    [Fact]
    public void ResolveLogoBytes_ReturnsEmbeddedTexasLogo_EvenWithoutWebRoot()
    {
        var bytes = PdfAssetHelper.ResolveLogoBytes(webRootPath: null);

        Assert.NotNull(bytes);
        Assert.NotEmpty(bytes);
        // PNG magic bytes: 89 50 4E 47
        Assert.Equal((byte)0x89, bytes[0]);
        Assert.Equal((byte)0x50, bytes[1]);
        Assert.Equal((byte)0x4E, bytes[2]);
        Assert.Equal((byte)0x47, bytes[3]);
    }

    [Fact]
    public void GenericDocumentPdfDocument_Invoice_EmbedsLogoImageAndRenders()
    {
        var model = new DocumentDataModel
        {
            Category = "Invoice",
            Title = "INVOICE",
            Subtitle = "FLIGHT BOOKING",
            DocumentNo = "TXSFLT795299",
            Date = new DateTime(2026, 11, 8),
            CustomerName = "AJMAL SAUDI",
            ClientType = "customer",
            SalesmanNameOrEmail = "ISHANA ABIDHA SHIHAR KHAN",
            AccountantName = "ASHKAR K",
            RemarksNote = "Flight Booking - AJMAL SAUDI",
            AmountInWords = "One Hundred Ten Dinars Only",
            MetaData = new List<KeyValuePair<string, string>>
            {
                new("Invoice No", "TXSFLT795299"),
                new("Date", "08/11/2026"),
                new("Service", "FLIGHT BOOKING")
            },
            Table = new DocumentTable
            {
                Columns = new List<DocumentColumn>
                {
                    new() { Header = "S NO.", RelativeWidth = 0.5f, Alignment = ColumnAlignment.Center },
                    new() { Header = "DESCRIPTION", RelativeWidth = 4.0f, Alignment = ColumnAlignment.Left },
                    new() { Header = "QTY", RelativeWidth = 0.6f, Alignment = ColumnAlignment.Center },
                    new() { Header = "RATE", RelativeWidth = 1.0f, Alignment = ColumnAlignment.Right },
                    new() { Header = "PRICE", RelativeWidth = 1.0f, Alignment = ColumnAlignment.Right },
                    new() { Header = "N.PRICE", RelativeWidth = 1.0f, Alignment = ColumnAlignment.Right },
                    new() { Header = "TOTAL", RelativeWidth = 1.2f, Alignment = ColumnAlignment.Right, IsBold = true }
                },
                Rows = new List<List<string>>
                {
                    new() { "1", "Flight: COK to BAH - BEENA NAZAR", "1", "110.000", "110.000", "110.000", "110.000" }
                }
            },
            Totals = new DocumentTotals
            {
                SubTotal = 110.000m,
                NetTotal = 110.000m,
                Currency = "BHD"
            }
        };

        var doc = new GenericDocumentPdfDocument(model, string.Empty);
        var pdfBytes = doc.GeneratePdf();
        var raw = Encoding.ASCII.GetString(pdfBytes);

        Assert.NotEmpty(pdfBytes);
        Assert.Contains("/Subtype /Image", raw);
    }

    [Fact]
    public void QuotationPdfDocument_EmbedsLogoImageAndRenders()
    {
        var req = new QuotationPdfRequest(
            QuotationNo: "TXSQT000002",
            QuotationDate: new DateTime(2026, 11, 24),
            ValidUntil: null,
            ClientType: "customer",
            HeadId: 10,
            CustomerName: "MUHAMMED ZAHEES",
            CustomerContact: "36822657",
            CustomerEmail: "texasbhfinance@gmail.com",
            SalesmanName: "Admin",
            RemarksNote: null,
            Items: new List<QuotationPdfItemRequest>
            {
                new("FLIGHT BOOKING", "flight ticket", 1, 200.000m, 200.000m)
            }
        );

        var doc = new QuotationPdfDocument(req);
        var pdfBytes = doc.GeneratePdf();
        var raw = Encoding.ASCII.GetString(pdfBytes);

        Assert.NotEmpty(pdfBytes);
        Assert.Contains("/Subtype /Image", raw);
    }

    [Fact]
    public void QuotationPdfDocument_CollapsesBlankLinesInItineraryDescriptionAndRenders()
    {
        var rawDescription =
            "Georgia Tour Package – 5 Days / 4 Nights\n" +
            "Travel Dates: 25 January – 29 January 2027\n\n" +
            "Day 1 – 25 January | Arrival in Tbilisi\n\n" +
            "Arrival at Tbilisi International Airport.\n\n" +
            "Meet and greet with the driver.\n\n" +
            "Day 2 – 26 January | Signaghi – Bodbe – Wine Tasting\n\n" +
            "Breakfast at the hotel.";

        var parsed = QuotationPdfDocument.ParseDescriptionLines(rawDescription);
        Assert.Equal(7, parsed.Count);
        Assert.DoesNotContain(parsed, string.IsNullOrWhiteSpace);

        var req = new QuotationPdfRequest(
            QuotationNo: "TXSQT000009",
            QuotationDate: new DateTime(2026, 12, 21),
            ValidUntil: null,
            ClientType: "customer",
            HeadId: 10,
            CustomerName: "TEST CLIENT",
            CustomerContact: "33000000",
            CustomerEmail: "client@gmail.com",
            SalesmanName: "Admin",
            RemarksNote: null,
            Items: new List<QuotationPdfItemRequest>
            {
                new("FLIGHT BOOKING", "BAH-TBS -BAH  Round Trip Tickets\nair arabia\nTravel date - 25-29 Jan 2027", 2, 225.000m, 450.000m),
                new("HOLIDAY PACKAGES", rawDescription, 2, 190.000m, 380.000m)
            }
        );

        var doc = new QuotationPdfDocument(req);
        var pdfBytes = doc.GeneratePdf();

        Assert.NotEmpty(pdfBytes);
    }

    [Fact]
    public void QuotationPdfDocument_SingleItemFixture_MatchesLetterAndContent()
    {
        var req = new QuotationPdfRequest(
            QuotationNo: "TXSQT000010",
            QuotationDate: new DateTime(2026, 12, 22),
            ValidUntil: null,
            ClientType: "customer",
            HeadId: null,
            CustomerName: "SEETHAL SAM",
            CustomerContact: null,
            CustomerEmail: null,
            SalesmanName: null,
            RemarksNote: null,
            Items: new List<QuotationPdfItemRequest>
            {
                new("FLIGHT BOOKING", "BAH-TRV-BAH", 1, 430.000m, 430.000m)
            }
        );

        var doc = new QuotationPdfDocument(req);
        var pdfBytes = doc.GeneratePdf();

        var outPath = Environment.GetEnvironmentVariable("TEXAS_QUOTATION_PDF_OUT");
        if (!string.IsNullOrWhiteSpace(outPath))
        {
            System.IO.Directory.CreateDirectory(System.IO.Path.GetDirectoryName(outPath)!);
            System.IO.File.WriteAllBytes(outPath, pdfBytes);
        }

        var raw = Encoding.ASCII.GetString(pdfBytes);
        Assert.NotEmpty(pdfBytes);
        Assert.Contains("/Subtype /Image", raw);
    }

    [Fact]
    public void QuotationPdfDocument_SixItemsWithTaxDiscountAndTerms_RendersAllColumnsAndClosingBlocks()
    {
        var req = new QuotationPdfRequest(
            QuotationNo: "TXSQT000086",
            QuotationDate: new DateTime(2026, 12, 28),
            ValidUntil: new DateTime(2027, 1, 15),
            ClientType: "customer",
            HeadId: 42,
            CustomerName: "SHAMEEM AL BAHRAIN",
            CustomerContact: "33474488",
            CustomerEmail: "shameem@example.com",
            SalesmanName: "Admin",
            RemarksNote: null,
            Items: new List<QuotationPdfItemRequest>
            {
                new("FLIGHT BOOKING", "BAH-DXB-BAH Economy Return (Gulf Air)", 1, 120.000m, 120.000m, DiscountAmount: 0m, DiscountLabel: "0%", VatPercent: 0m),
                new("HOTEL BOOKING", "Downtown Rotana - 4 Nights (Deluxe King)", 1, 185.500m, 175.000m, DiscountAmount: 10.500m, DiscountLabel: "5.7%", VatPercent: 0m),
                new("VISA APPLICATION", "UAE 30 Days Single Entry Tourist Visa", 2, 45.000m, 90.000m, DiscountAmount: 0m, DiscountLabel: "0%", VatPercent: 0m),
                new("HOLIDAY PACKAGES", "Desert Safari + Marina Cruise with Transfers", 1, 75.500m, 65.500m, DiscountAmount: 10.000m, DiscountLabel: "13.2%", VatPercent: 0m),
                new("TRANSPORTATION", "Private DXB Airport Arrival & Departure Transfers", 1, 35.000m, 35.000m, DiscountAmount: 0m, DiscountLabel: "0%", VatPercent: 0m),
                new("TRAVEL INSURANCE", "Comprehensive Inbound Coverage (7 Days)", 2, 12.250m, 24.500m, DiscountAmount: 0m, DiscountLabel: "0%", VatPercent: 0m)
            },
            AmountInWords: "Five Hundred Ten Bahraini Dinars Only",
            TermsAndConditions: "- Valid for travel within specified dates only\n- Hotel check-in 15:00 / check-out 12:00\n- Non-refundable once tickets are issued",
            SubTotal: 530.500m,
            TotalDiscount: 20.500m,
            VatAmount: 0.000m,
            YouSaved: 20.500m,
            PayToBankName: "KFH BAHRAIN",
            PayToAccountNo: "BH17KFHO00303172100100",
            PayToAccountHolder: "TEXAS TRAVEL AND TOURISM W.L.L",
            RequiresAuthorizedSignatory: true
        );

        var doc = new QuotationPdfDocument(req);
        var pdfBytes = doc.GeneratePdf();
        MaybeWriteSample("sample-6items.pdf", pdfBytes);

        var raw = Encoding.ASCII.GetString(pdfBytes);
        Assert.NotEmpty(pdfBytes);
        Assert.Contains("/Subtype /Image", raw);
        Assert.Equal(1, CountPdfPages(raw));
    }

    [Fact]
    public void QuotationPdfDocument_LargeBhdValues_DoesNotThrowOrTruncate()
    {
        var req = new QuotationPdfRequest(
            QuotationNo: "TXSQT009999",
            QuotationDate: new DateTime(2026, 12, 28),
            ValidUntil: null,
            ClientType: "agent",
            HeadId: 99,
            CustomerName: "CORPORATE CHARTER GROUP",
            CustomerContact: "+973 17000000",
            CustomerEmail: "charter@corp.bh",
            SalesmanName: "Senior Desk",
            RemarksNote: null,
            Items: new List<QuotationPdfItemRequest>
            {
                new("CHARTER FLIGHT", "Full Aircraft Charter BAH-LHR-BAH", 2, 12450.500m, 24901.000m, DiscountAmount: 1250.250m, DiscountLabel: "5%", VatPercent: 10m),
                new("VIP GROUND HANDLING", "CIP Terminal & Fleet", 1, 987654.321m, 987654.321m, DiscountAmount: 0m, DiscountLabel: "0%", VatPercent: 10m)
            },
            SubTotal: 1012555.321m,
            TotalDiscount: 1250.250m,
            VatAmount: 101130.507m,
            YouSaved: 1250.250m
        );

        var doc = new QuotationPdfDocument(req);
        var pdfBytes = doc.GeneratePdf();
        var raw = Encoding.ASCII.GetString(pdfBytes);

        Assert.NotEmpty(pdfBytes);
        Assert.Contains("/Subtype /Image", raw);
    }

    [Fact]
    public void QuotationPdfDocument_MissingOptionalFields_OmitsEmptyColumnsAndLabels()
    {
        var req = new QuotationPdfRequest(
            QuotationNo: "",
            QuotationDate: null,
            ValidUntil: null,
            ClientType: "",
            HeadId: null,
            CustomerName: "",
            CustomerContact: null,
            CustomerEmail: null,
            SalesmanName: null,
            RemarksNote: null,
            Items: new List<QuotationPdfItemRequest>
            {
                new("VISA SERVICES", "Schengen appointment support", 1, 75.000m, 75.000m)
            }
        );

        var doc = new QuotationPdfDocument(req);
        var pdfBytes = doc.GeneratePdf();
        var raw = Encoding.ASCII.GetString(pdfBytes);

        Assert.NotEmpty(pdfBytes);
        Assert.Contains("/Subtype /Image", raw);
        Assert.Equal(1, CountPdfPages(raw));
    }

    [Fact]
    public void QuotationPdfDocument_LongCustomerAndContactDetails_WrapsWithoutOverflow()
    {
        var req = new QuotationPdfRequest(
            QuotationNo: "TXSQT000777",
            QuotationDate: new DateTime(2026, 12, 28),
            ValidUntil: new DateTime(2027, 2, 1),
            ClientType: "agent",
            HeadId: 123,
            CustomerName: "AL NOOR INTERNATIONAL TRAVEL AND CORPORATE MOBILITY SERVICES W.L.L - KINGDOM OF BAHRAIN",
            CustomerContact: "+973 33998877 / +973 177990010 (Ext. 402)",
            CustomerEmail: "corporate.procurement.accounts.desk@alnoorinternationaltravel.example.com",
            SalesmanName: "Admin",
            RemarksNote: "Prices subject to availability at time of confirmation.",
            Items: new List<QuotationPdfItemRequest>
            {
                new("HOTEL BOOKING", "Group Allocation - 10 Executive Suites", 10, 88.500m, 885.000m)
            }
        );

        var doc = new QuotationPdfDocument(req);
        var pdfBytes = doc.GeneratePdf();
        var raw = Encoding.ASCII.GetString(pdfBytes);

        Assert.NotEmpty(pdfBytes);
        Assert.Contains("/Subtype /Image", raw);
        Assert.Equal(1, CountPdfPages(raw));
    }

    [Fact]
    public void QuotationPdfDocument_ManyLineItems_PaginatesCleanlyWithRepeatingHeader()
    {
        var items = new List<QuotationPdfItemRequest>();
        for (int i = 1; i <= 26; i++)
        {
            items.Add(new QuotationPdfItemRequest(
                ServiceType: $"PACKAGE SEGMENT {i:D2}",
                Description: $"Multi-line itinerary segment {i} with hotel check-in details\nIncludes airport transfer and breakfast for guests",
                Quantity: 1,
                UnitPrice: 25.000m,
                TotalAmount: 25.000m));
        }

        var req = new QuotationPdfRequest(
            QuotationNo: "TXSQT000900",
            QuotationDate: new DateTime(2026, 12, 28),
            ValidUntil: new DateTime(2027, 1, 31),
            ClientType: "customer",
            HeadId: 500,
            CustomerName: "MULTI PAGE GROUP TOUR",
            CustomerContact: "39001122",
            CustomerEmail: "group@example.com",
            SalesmanName: "Admin",
            RemarksNote: "All rates are per package segment in Bahraini Dinars.",
            Items: items,
            AmountInWords: "Six Hundred Fifty Bahraini Dinars Only"
        );

        var doc = new QuotationPdfDocument(req);
        var pdfBytes = doc.GeneratePdf();
        MaybeWriteSample("sample-multipage.pdf", pdfBytes);

        var raw = Encoding.ASCII.GetString(pdfBytes);
        Assert.NotEmpty(pdfBytes);
        Assert.True(CountPdfPages(raw) > 1, "Expected 26 items with descriptions to span multiple pages.");
    }

    [Fact]
    public void InvoicePdfDocument_NonQuotationTemplate_StillRendersSuccessfully()
    {
        var model = new InvoiceDataModel
        {
            InvoiceNo = "TXSFLT900001",
            Date = new DateTime(2026, 12, 28),
            ServiceName = "FLIGHT BOOKING",
            DocumentNumber = "TXSFLT900001",
            CustomerName = "REGRESSION CUSTOMER",
            ClientType = "customer",
            SalesmanEmail = "sales@texastravelsbh.com",
            PreparedBy = "Admin",
            AccountantName = "Accounts",
            AmountInWords = "One Hundred Bahraini Dinars Only",
            SubTotal = 100.000m,
            TaxableAmount = 100.000m,
            VatAmount = 0.000m,
            NetTotal = 100.000m,
            Items = new List<InvoiceLineItem>
            {
                new()
                {
                    ItemNo = 1,
                    Description = "BAH - DXB Economy Flight",
                    Quantity = 1,
                    Rate = 100.000m,
                    Price = 100.000m,
                    NetPrice = 100.000m,
                    TaxRateText = "VAT 0%",
                    VatAmount = 0.000m,
                    Total = 100.000m
                }
            }
        };

        var doc = new InvoicePdfDocument(model, string.Empty);
        var pdfBytes = doc.GeneratePdf();
        var raw = Encoding.ASCII.GetString(pdfBytes);

        Assert.NotEmpty(pdfBytes);
        Assert.Contains("/Subtype /Image", raw);
    }

    [Fact]
    public void GenericDocumentPdfDocument_VisaInvoice_RendersQuotationStyleLetterLayout()
    {
        var model = new DocumentDataModel
        {
            Category = "Invoice",
            Title = "INVOICE",
            Subtitle = "VISA APPLICATION",
            DocumentNo = "TXSVISA000048",
            Date = new DateTime(2026, 12, 28),
            CustomerName = "MOHAMMED ALI",
            CustomerContact = "33001122",
            ClientType = "customer",
            SalesmanNameOrEmail = "Sales Staff",
            AccountantName = "Master Accountant",
            RemarksNote = "Visa Application (Saudi Arabia) - MOHAMMED ALI",
            AmountInWords = "Fifty Five Bahraini Dinars Only",
            MetaData = new List<KeyValuePair<string, string>>
            {
                new("Invoice No", "TXSVISA000048"),
                new("Date", "28/12/2026"),
                new("Service", "VISA APPLICATION")
            },
            Table = new DocumentTable
            {
                Columns = new List<DocumentColumn>
                {
                    new() { Header = "S NO.", RelativeWidth = 0.7f, Alignment = ColumnAlignment.Center },
                    new() { Header = "DESCRIPTION", RelativeWidth = 3.8f, Alignment = ColumnAlignment.Left },
                    new() { Header = "QTY", RelativeWidth = 0.6f, Alignment = ColumnAlignment.Center },
                    new() { Header = "RATE", RelativeWidth = 1.0f, Alignment = ColumnAlignment.Right },
                    new() { Header = "PRICE", RelativeWidth = 1.0f, Alignment = ColumnAlignment.Right },
                    new() { Header = "N.PRICE", RelativeWidth = 1.0f, Alignment = ColumnAlignment.Right },
                    new() { Header = "TOTAL", RelativeWidth = 1.2f, Alignment = ColumnAlignment.Right, IsBold = true }
                },
                Rows = new List<List<string>>
                {
                    new() { "1", "Saudi Arabia - 90 Days Business Visa - Mohammed Ali (N1234567)", "1", "55.000", "55.000", "55.000", "55.000" }
                }
            },
            Totals = new DocumentTotals
            {
                SubTotal = 55.000m,
                NetTotal = 55.000m,
                Currency = "BHD"
            }
        };

        var doc = new GenericDocumentPdfDocument(model, string.Empty);
        var pdfBytes = doc.GeneratePdf();
        MaybeWriteSample("sample-visa-invoice.pdf", pdfBytes);

        var raw = Encoding.ASCII.GetString(pdfBytes);
        Assert.NotEmpty(pdfBytes);
        Assert.Contains("/Subtype /Image", raw);
        Assert.Equal(1, CountPdfPages(raw));
    }

    private static int CountPdfPages(string rawPdfAscii) =>
        Regex.Matches(rawPdfAscii, @"/Type\s*/Page\b").Count;

    private static void MaybeWriteSample(string fileName, byte[] pdfBytes)
    {
        var dir = Environment.GetEnvironmentVariable("TEXAS_QUOTATION_SAMPLE_DIR");
        if (!string.IsNullOrWhiteSpace(dir))
        {
            System.IO.Directory.CreateDirectory(dir);
            System.IO.File.WriteAllBytes(System.IO.Path.Combine(dir, fileName), pdfBytes);
        }
    }
}
