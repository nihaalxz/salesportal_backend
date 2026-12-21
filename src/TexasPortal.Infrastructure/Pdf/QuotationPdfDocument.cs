using System;
using System.IO;
using System.Linq;
using QuestPDF.Fluent;
using QuestPDF.Helpers;
using QuestPDF.Infrastructure;
using TexasPortal.Contracts.Documents;

namespace TexasPortal.Infrastructure.Pdf;

public class QuotationPdfDocument : IDocument
{
    private readonly QuotationPdfRequest _request;
    private readonly string? _webRootPath;

    private const string PrimaryColor = "#573C97";
    private const string DarkTextColor = "#0f172a";
    private const string MutedTextColor = "#64748b";
    private const string BorderColor = "#cbd5e1";
    private const string LightBgColor = "#f8fafc";

    private const string CompanyName = "TEXAS TRAVEL AND TOURISM W.L.L";
    private const string OfficeDetails = "SHOP NO. 82 , BUILDING 363, ROAD 1705, BLOCK 317, DIPLOMATIC AREA";
    private const string CrAndPhone = "CR: 148457, Tel: +973 77990010";
    private const string ContactDetails = "info@texastravelsbh.com | www.texastravelsbh.com";

    public QuotationPdfDocument(QuotationPdfRequest request, string? webRootPath = null)
    {
        _request = request;
        _webRootPath = webRootPath;
    }

    public DocumentMetadata GetMetadata() => DocumentMetadata.Default;

    public void Compose(IDocumentContainer container)
    {
        container
            .Page(page =>
            {
                page.Size(PageSizes.A4);
                page.Margin(24);
                page.PageColor(Colors.White);
                page.DefaultTextStyle(x => x.FontSize(8.5f).FontColor(DarkTextColor).FontFamily("Roboto"));

                page.Content().Column(col =>
                {
                    col.Item().Element(ComposeHeader);
                    col.Item().PaddingTop(10).Element(ComposeCustomerAndMeta);
                    col.Item().PaddingTop(12).Element(ComposeTable);
                    col.Item().PaddingTop(12).Element(ComposeTotalsAndNotes);
                    col.Item().PaddingTop(24).Element(ComposeSignatures);
                });

                page.Footer().PaddingTop(8).Element(ComposeFooter);
            });
    }

    private void ComposeHeader(IContainer container)
    {
        container.Column(col =>
        {
            // Left: Company Details, Right: Texas Logo (matches reference PDF header hierarchy)
            col.Item().Row(row =>
            {
                row.RelativeItem().Column(compCol =>
                {
                    compCol.Item().Text(CompanyName).Bold().FontSize(13).FontColor("#111827");
                    compCol.Item().PaddingTop(2).Text(OfficeDetails).FontSize(8f).FontColor("#334155");
                    compCol.Item().PaddingTop(1).Text(CrAndPhone).FontSize(8.5f).FontColor("#334155");
                    compCol.Item().PaddingTop(1).Text(ContactDetails).FontSize(8.5f).FontColor("#334155");
                });

                row.ConstantItem(16);

                row.ConstantItem(150).AlignRight().AlignMiddle().Column(logoCol =>
                {
                    byte[]? logoBytes = ResolveLogoBytes();
                    if (logoBytes != null && logoBytes.Length > 0)
                    {
                        logoCol.Item().AlignRight().Width(145).Image(logoBytes);
                    }
                    else
                    {
                        logoCol.Item().AlignRight().Text(CompanyName).Bold().FontSize(12).FontColor(PrimaryColor);
                    }
                });
            });

            col.Item().PaddingTop(10).PaddingBottom(8).LineHorizontal(1.5f).LineColor(PrimaryColor);

            // Document Title
            col.Item().PaddingTop(4).AlignCenter().Column(titleCol =>
            {
                titleCol.Item().AlignCenter().Text("QUOTATION").Bold().FontSize(15f).FontColor(PrimaryColor);
                titleCol.Item().AlignCenter().PaddingTop(2).Text("OFFICIAL PRICE ESTIMATE").Bold().FontSize(9f).FontColor(MutedTextColor);
            });
        });
    }

    private void ComposeCustomerAndMeta(IContainer container)
    {
        container.Row(row =>
        {
            // Left: Client / Recipient Info (borderless reference layout)
            row.RelativeItem(1.2f).Column(clientCol =>
            {
                clientCol.Item().Text("QUOTATION TO:").Bold().FontSize(8.5f).FontColor("#111827");
                clientCol.Item().PaddingTop(3).Text(string.IsNullOrWhiteSpace(_request.CustomerName) ? "Valued Client" : _request.CustomerName.ToUpper()).Bold().FontSize(10.5f).FontColor(DarkTextColor);

                clientCol.Item().PaddingTop(3).Text(t =>
                {
                    t.Span("Client Segment: ").FontSize(8.5f).FontColor("#475569");
                    t.Span(string.Equals(_request.ClientType, "agent", StringComparison.OrdinalIgnoreCase) ? "Agent" : "Customer").Bold().FontSize(8.5f).FontColor(DarkTextColor);
                });

                if (!string.IsNullOrWhiteSpace(_request.CustomerContact))
                {
                    clientCol.Item().PaddingTop(1).Text(t =>
                    {
                        t.Span("Contact No: ").FontSize(8.5f).FontColor("#475569");
                        t.Span(_request.CustomerContact).FontSize(8.5f).FontColor(DarkTextColor);
                    });
                }

                if (!string.IsNullOrWhiteSpace(_request.CustomerEmail))
                {
                    clientCol.Item().PaddingTop(1).Text(t =>
                    {
                        t.Span("Email: ").FontSize(8.5f).FontColor("#475569");
                        t.Span(_request.CustomerEmail).FontSize(8.5f).FontColor(DarkTextColor);
                    });
                }
            });

            row.ConstantItem(14);

            // Right: Quotation Metadata (borderless reference layout)
            row.RelativeItem(1.0f).Column(metaCol =>
            {
                var quotationNo = _request.QuotationNo ?? "TXSQT" + (DateTime.UtcNow.Ticks % 100000).ToString("D5");
                var issueDate = (_request.QuotationDate ?? DateTime.UtcNow).ToString("dd-MM-yyyy");

                metaCol.Item().AlignRight().Text("Quotation Details").Bold().FontSize(8.5f).FontColor("#111827");
                metaCol.Item().PaddingTop(3).AlignRight().Text(t =>
                {
                    t.Span("Quotation No : ").FontSize(8.5f).FontColor("#475569");
                    t.Span(quotationNo).Bold().FontSize(9f).FontColor(PrimaryColor);
                });
                metaCol.Item().PaddingTop(2).AlignRight().Text(t =>
                {
                    t.Span("Issue Date : ").FontSize(8.5f).FontColor("#475569");
                    t.Span(issueDate).Bold().FontSize(8.5f).FontColor(DarkTextColor);
                });
            });
        });
    }

    private void ComposeTable(IContainer container)
    {
        var items = _request.Items ?? new System.Collections.Generic.List<QuotationPdfItemRequest>();

        container.Table(table =>
        {
            table.ColumnsDefinition(columns =>
            {
                columns.ConstantColumn(22);   // #
                columns.ConstantColumn(86);   // Service
                columns.RelativeColumn();     // Description
                columns.ConstantColumn(30);   // Qty
                columns.ConstantColumn(60);   // Unit Price
                columns.ConstantColumn(68);   // Total (BHD)
            });

            // Table Header
            table.Header(header =>
            {
                header.Cell().Background(PrimaryColor).PaddingVertical(6).PaddingHorizontal(4).AlignCenter().Text("#").Bold().FontSize(7.5f).FontColor(Colors.White);
                header.Cell().Background(PrimaryColor).PaddingVertical(6).PaddingHorizontal(5).Text("SERVICE").Bold().FontSize(7.5f).FontColor(Colors.White);
                header.Cell().Background(PrimaryColor).PaddingVertical(6).PaddingHorizontal(6).Text("DESCRIPTION").Bold().FontSize(7.5f).FontColor(Colors.White);
                header.Cell().Background(PrimaryColor).PaddingVertical(6).PaddingHorizontal(4).AlignCenter().Text("QTY").Bold().FontSize(7.5f).FontColor(Colors.White);
                header.Cell().Background(PrimaryColor).PaddingVertical(6).PaddingHorizontal(5).AlignRight().Text("RATE (BHD)").Bold().FontSize(7.5f).FontColor(Colors.White);
                header.Cell().Background(PrimaryColor).PaddingVertical(6).PaddingHorizontal(5).AlignRight().Text("AMOUNT (BHD)").Bold().FontSize(7.5f).FontColor(Colors.White);
            });

            // Table Rows (clean white rows with subtle horizontal dividers)
            int index = 1;
            foreach (var item in items)
            {
                decimal itemTotal = item.TotalAmount > 0 ? item.TotalAmount : (item.UnitPrice * Math.Max(1, item.Quantity));
                var lines = ParseDescriptionLines(item.Description);

                table.Cell().Background(Colors.White).BorderBottom(0.5f).BorderColor(BorderColor).PaddingVertical(7).PaddingHorizontal(4).AlignCenter().Text(index.ToString()).FontSize(8.5f).FontColor(MutedTextColor);
                table.Cell().Background(Colors.White).BorderBottom(0.5f).BorderColor(BorderColor).PaddingVertical(7).PaddingHorizontal(5).Text(item.ServiceType?.ToUpper() ?? "").Bold().FontSize(8f).FontColor(DarkTextColor);
                table.Cell().Background(Colors.White).BorderBottom(0.5f).BorderColor(BorderColor).PaddingVertical(7).PaddingHorizontal(6).Column(descCol =>
                {
                    if (lines.Count == 0)
                    {
                        descCol.Item().Text("-").FontSize(8.5f).FontColor("#334155");
                        return;
                    }

                    for (int i = 0; i < lines.Count; i++)
                    {
                        var line = lines[i];
                        var isDayOrSectionHeading = IsSectionHeading(line);
                        var isTitleLine = i == 0 && lines.Count > 1;
                        var topPad = i == 0 ? 0f : (isDayOrSectionHeading ? 5f : 1.5f);

                        var textItem = descCol.Item().PaddingTop(topPad).Text(line)
                            .FontSize(8.2f)
                            .LineHeight(1.22f);

                        if (isDayOrSectionHeading || isTitleLine)
                        {
                            textItem.SemiBold().FontColor(DarkTextColor);
                        }
                        else
                        {
                            textItem.FontColor("#334155");
                        }
                    }
                });
                table.Cell().Background(Colors.White).BorderBottom(0.5f).BorderColor(BorderColor).PaddingVertical(7).PaddingHorizontal(4).AlignCenter().Text(item.Quantity.ToString()).FontSize(8.5f);
                table.Cell().Background(Colors.White).BorderBottom(0.5f).BorderColor(BorderColor).PaddingVertical(7).PaddingHorizontal(5).AlignRight().Text($"{item.UnitPrice:0.000}").FontSize(8.5f);
                table.Cell().Background(Colors.White).BorderBottom(0.5f).BorderColor(BorderColor).PaddingVertical(7).PaddingHorizontal(5).AlignRight().Text($"{itemTotal:0.000}").Bold().FontSize(8.5f).FontColor(DarkTextColor);

                index++;
            }
        });
    }

    public static System.Collections.Generic.List<string> ParseDescriptionLines(string? description)
    {
        if (string.IsNullOrWhiteSpace(description))
            return new System.Collections.Generic.List<string>();

        return description
            .Replace("\r\n", "\n", StringComparison.Ordinal)
            .Replace('\r', '\n')
            .Split('\n', StringSplitOptions.RemoveEmptyEntries)
            .Select(line => System.Text.RegularExpressions.Regex.Replace(line.Trim(), @"[ \t]{2,}", " "))
            .Where(line => !string.IsNullOrWhiteSpace(line))
            .ToList();
    }

    private static bool IsSectionHeading(string line)
    {
        if (string.IsNullOrWhiteSpace(line)) return false;

        return System.Text.RegularExpressions.Regex.IsMatch(
            line,
            @"^(Day\s+\d+\b|Inclusions?\b|Exclusions?\b|Package\s+Includes?\b|Package\s+Excludes?\b|Hotel\s+Details?\b|Itinerary\b|Notes?\b)",
            System.Text.RegularExpressions.RegexOptions.IgnoreCase);
    }

    private void ComposeTotalsAndNotes(IContainer container)
    {
        var items = _request.Items ?? new System.Collections.Generic.List<QuotationPdfItemRequest>();
        decimal netTotal = items.Sum(x => x.TotalAmount > 0 ? x.TotalAmount : (x.UnitPrice * Math.Max(1, x.Quantity)));

        container.AlignRight().Width(240).Column(rightCol =>
        {
            rightCol.Item().Table(totTable =>
            {
                totTable.ColumnsDefinition(cols =>
                {
                    cols.RelativeColumn();
                    cols.RelativeColumn();
                });

                totTable.Cell().BorderBottom(0.5f).BorderColor("#e2e8f0").PaddingVertical(5).PaddingHorizontal(6).Text("Sub Total").FontSize(8.5f).FontColor("#334155");
                totTable.Cell().BorderBottom(0.5f).BorderColor("#e2e8f0").PaddingVertical(5).PaddingHorizontal(6).AlignRight().Text($"{netTotal:0.000} BHD").FontSize(8.5f).FontColor(DarkTextColor);

                totTable.Cell().Background(PrimaryColor).PaddingVertical(6).PaddingHorizontal(6).Text("Net Quotation").Bold().FontSize(9.5f).FontColor(Colors.White);
                totTable.Cell().Background(PrimaryColor).PaddingVertical(6).PaddingHorizontal(6).AlignRight().Text($"{netTotal:0.000} BHD").Bold().FontSize(9.5f).FontColor(Colors.White);
            });
        });
    }

    private void ComposeSignatures(IContainer container)
    {
        container.Row(row =>
        {
            row.RelativeItem().Column(col =>
            {
                col.Item().Text($"For : {CompanyName}").FontSize(8f).FontColor("#334155");
            });

            row.RelativeItem().Column(col =>
            {
                col.Item().AlignRight().Text("This is computer generated document no signature required").Italic().FontSize(7.5f).FontColor("#64748b");
            });
        });
    }

    private void ComposeFooter(IContainer container)
    {
        container.Row(row =>
        {
            row.RelativeItem().Text($"Quotation Document • Generated on: {DateTime.Now:dd-MM-yyyy HH:mm}").FontSize(7.5f).FontColor("#94a3b8");

            row.RelativeItem().AlignRight().Text(x =>
            {
                x.Span("Page ").FontSize(7.5f).FontColor("#94a3b8");
                x.CurrentPageNumber().FontSize(7.5f).FontColor("#94a3b8");
                x.Span(" of ").FontSize(7.5f).FontColor("#94a3b8");
                x.TotalPages().FontSize(7.5f).FontColor("#94a3b8");
            });
        });
    }

    private byte[]? ResolveLogoBytes() =>
        PdfAssetHelper.ResolveLogoBytes(_webRootPath);
}