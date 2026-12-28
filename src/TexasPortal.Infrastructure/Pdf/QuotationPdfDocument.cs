using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;
using QuestPDF.Fluent;
using QuestPDF.Helpers;
using QuestPDF.Infrastructure;
using TexasPortal.Contracts.Documents;

namespace TexasPortal.Infrastructure.Pdf;

public class QuotationPdfDocument : IDocument
{
    private readonly QuotationPdfRequest _request;
    private readonly string? _webRootPath;

    // Palette (exact Texas brand tokens)
    private const string PrimaryColor = "#573C97";
    private const string HeadingTextColor = "#111827";
    private const string DarkTextColor = "#0F172A";
    private const string SecondaryTextColor = "#334155";
    private const string MutedTextColor = "#64748B";
    private const string RuleColor = "#94A3B8";

    // Fixed Texas identity strings (preserved verbatim)
    private const string CompanyName = "TEXAS TRAVEL AND TOURISM W.L.L";
    private const string AddressLine1 = "CR: 148457, SHOP NO. 82, BUILDING 363, ROAD 1705,";
    private const string AddressLine2 = "BLOCK 317, DIPLOMATIC AREA";
    private const string TelephoneLine = "Tel: +973 77990010";
    private const string ContactLine = "info@texastravelsbh.com | www.texastravelsbh.com";

    // Page geometry (US Letter portrait: 612 x 792 pt)
    private const float MarginLeft = 34.44f;
    private const float MarginRight = 33.00f;
    private const float MarginTop = 25.63f;
    private const float MarginBottom = 21.00f;

    // Table & closing region column geometry (544.56 pt usable width)
    private const float CellInsetX = 3.50f;
    private const float ColIndexWidth = 25.86f;
    private const float ColQtyBaseWidth = 61.40f;
    private const float ColPriceBaseWidth = 73.10f;
    private const float ColDiscountWidth = 78.50f;
    private const float ColVatWidth = 51.10f;
    private const float ColAmountBaseWidth = 76.40f;
    private const float ClosingLeftWidth = 313.32f;
    private const float ClosingGapWidth = 26.88f;
    private const float ClosingRightWidth = 204.36f;

    public QuotationPdfDocument(QuotationPdfRequest request, string? webRootPath = null)
    {
        _request = request ?? throw new ArgumentNullException(nameof(request));
        _webRootPath = webRootPath;
        PdfFontRegistrar.EnsureRegistered();
    }

    public DocumentMetadata GetMetadata() => DocumentMetadata.Default;

    public void Compose(IDocumentContainer container)
    {
        container.Page(page =>
        {
            page.Size(PageSizes.Letter);
            page.MarginLeft(MarginLeft);
            page.MarginRight(MarginRight);
            page.MarginTop(MarginTop);
            page.MarginBottom(MarginBottom);
            page.PageColor(Colors.White);
            page.DefaultTextStyle(x => x
                .FontSize(10.65f)
                .FontColor(DarkTextColor)
                .FontFamily("Roboto"));

            page.Background()
                .PaddingLeft(20.00f)
                .PaddingRight(20.00f)
                .PaddingTop(18.00f)
                .PaddingBottom(14.00f)
                .Border(0.90f)
                .BorderColor(RuleColor);

            page.Content().Column(col =>
            {
                col.Item().Element(ComposeHeader);
                col.Item().PaddingTop(10.7f).Element(ComposeTitle);
                col.Item().PaddingTop(20.7f).Element(ComposeCustomerAndDetails);
                col.Item().PaddingTop(5.9f).Element(ComposeItemsAndTotals);
                col.Item().PaddingTop(15.5f).Element(ComposeLowerSection);
            });

            page.Footer().Element(ComposeFooter);
        });
    }

    private void ComposeHeader(IContainer container)
    {
        byte[]? logoBytes = ResolveLogoBytes();

        container.Column(outer =>
        {
            outer.Item().Row(row =>
            {
                row.RelativeItem()
                    .PaddingTop(10.67f)
                    .PaddingLeft(4.56f)
                    .PaddingRight(12f)
                    .Column(compCol =>
                    {
                        compCol.Item()
                            .Text(CompanyName)
                            .Bold()
                            .FontSize(16.00f)
                            .LineHeight(1.0f)
                            .FontColor(HeadingTextColor);

                        compCol.Item()
                            .PaddingTop(5.2f)
                            .Text(AddressLine1)
                            .FontSize(9.95f)
                            .LineHeight(1.1f)
                            .FontColor(SecondaryTextColor);

                        compCol.Item()
                            .PaddingTop(1.9f)
                            .Text(AddressLine2)
                            .FontSize(9.95f)
                            .LineHeight(1.1f)
                            .FontColor(SecondaryTextColor);

                        compCol.Item()
                            .PaddingTop(3.9f)
                            .Text(TelephoneLine)
                            .FontSize(9.95f)
                            .LineHeight(1.1f)
                            .FontColor(SecondaryTextColor);

                        compCol.Item()
                            .PaddingTop(4.6f)
                            .Text(ContactLine)
                            .FontSize(9.95f)
                            .LineHeight(1.1f)
                            .FontColor(SecondaryTextColor);
                    });

                if (logoBytes != null && logoBytes.Length > 0)
                {
                    row.ConstantItem(162f)
                        .AlignTop()
                        .Image(logoBytes)
                        .FitWidth();

                    row.ConstantItem(8.82f);
                }
            });

            outer.Item()
                .PaddingTop(1.08f)
                .Height(0.84f)
                .Background(PrimaryColor);
        });
    }

    private void ComposeTitle(IContainer container)
    {
        container.AlignCenter()
            .Text("Quotation")
            .Bold()
            .FontSize(17.85f)
            .LineHeight(1.0f)
            .FontColor(PrimaryColor);
    }

    private void ComposeCustomerAndDetails(IContainer container)
    {
        var quotationNo = string.IsNullOrWhiteSpace(_request.QuotationNo)
            ? "TXSQT" + (DateTime.UtcNow.Ticks % 100000).ToString("D5", CultureInfo.InvariantCulture)
            : _request.QuotationNo.Trim();
        var issueDate = (_request.QuotationDate ?? DateTime.UtcNow).ToString("dd-MM-yyyy", CultureInfo.InvariantCulture);

        var customerName = string.IsNullOrWhiteSpace(_request.CustomerName)
            ? "Valued Client"
            : _request.CustomerName.Trim().ToUpperInvariant();

        var segment = string.Equals(_request.ClientType, "agent", StringComparison.OrdinalIgnoreCase)
            ? "Agent"
            : "Customer";

        var hasContact = !string.IsNullOrWhiteSpace(_request.CustomerContact);
        var hasEmail = !string.IsNullOrWhiteSpace(_request.CustomerEmail);

        container.PaddingLeft(3.51f).PaddingRight(CellInsetX).Row(row =>
        {
            row.RelativeItem(1.15f).Column(leftCol =>
            {
                leftCol.Item()
                    .Text("Quotation For")
                    .Bold()
                    .FontSize(10.65f)
                    .LineHeight(1.0f)
                    .FontColor(HeadingTextColor);

                leftCol.Item()
                    .PaddingTop(9.38f)
                    .Text(customerName)
                    .Bold()
                    .FontSize(10.65f)
                    .LineHeight(1.15f)
                    .FontColor(HeadingTextColor);

                if (hasContact)
                {
                    leftCol.Item()
                        .PaddingTop(9.38f)
                        .Text($"Contact No. : {_request.CustomerContact!.Trim()}")
                        .FontSize(10.65f)
                        .LineHeight(1.15f)
                        .FontColor(HeadingTextColor);

                    leftCol.Item()
                        .PaddingTop(6.5f)
                        .Text($"Client Segment : {segment}")
                        .FontSize(10.65f)
                        .LineHeight(1.15f)
                        .FontColor(HeadingTextColor);
                }
                else
                {
                    leftCol.Item()
                        .PaddingTop(9.38f)
                        .Text($"Client Segment : {segment}")
                        .FontSize(10.65f)
                        .LineHeight(1.15f)
                        .FontColor(HeadingTextColor);
                }

                if (hasEmail)
                {
                    leftCol.Item()
                        .PaddingTop(6.5f)
                        .Text($"Email : {_request.CustomerEmail!.Trim()}")
                        .FontSize(10.65f)
                        .LineHeight(1.15f)
                        .FontColor(HeadingTextColor);
                }
            });

            row.ConstantItem(16f);

            row.RelativeItem(0.95f).Column(rightCol =>
            {
                rightCol.Item()
                    .AlignRight()
                    .Text("Quotation Details")
                    .Bold()
                    .FontSize(10.65f)
                    .LineHeight(1.0f)
                    .FontColor(HeadingTextColor);

                rightCol.Item()
                    .PaddingTop(9.38f)
                    .AlignRight()
                    .Text($"Quotation No. : {quotationNo}")
                    .FontSize(10.65f)
                    .LineHeight(1.15f)
                    .FontColor(HeadingTextColor);

                rightCol.Item()
                    .PaddingTop(9.38f)
                    .AlignRight()
                    .Text($"Date : {issueDate}")
                    .FontSize(10.65f)
                    .LineHeight(1.15f)
                    .FontColor(HeadingTextColor);

                if (_request.ValidUntil.HasValue)
                {
                    rightCol.Item()
                        .PaddingTop(6.5f)
                        .AlignRight()
                        .Text($"Valid Until : {_request.ValidUntil.Value:dd-MM-yyyy}")
                        .FontSize(10.65f)
                        .LineHeight(1.15f)
                        .FontColor(HeadingTextColor);
                }
            });
        });
    }

    private sealed record NormalizedLineItem(
        int Index,
        string ServiceTitle,
        List<string> DescriptionLines,
        int Quantity,
        decimal UnitPrice,
        decimal LineAmount,
        decimal? DiscountAmount,
        string? DiscountLabel,
        decimal? VatPercent);

    private void ComposeItemsAndTotals(IContainer container)
    {
        var rawItems = _request.Items ?? new List<QuotationPdfItemRequest>();
        var items = new List<NormalizedLineItem>(rawItems.Count);

        for (int i = 0; i < rawItems.Count; i++)
        {
            var src = rawItems[i];
            decimal lineAmt = src.TotalAmount > 0m || src.UnitPrice == 0m
                ? src.TotalAmount
                : src.UnitPrice * Math.Max(1, src.Quantity);

            items.Add(new NormalizedLineItem(
                Index: i + 1,
                ServiceTitle: string.IsNullOrWhiteSpace(src.ServiceType) ? "SERVICE" : src.ServiceType.Trim().ToUpperInvariant(),
                DescriptionLines: ParseDescriptionLines(src.Description),
                Quantity: src.Quantity,
                UnitPrice: src.UnitPrice,
                LineAmount: lineAmt,
                DiscountAmount: src.DiscountAmount,
                DiscountLabel: src.DiscountLabel,
                VatPercent: src.VatPercent));
        }

        bool showDiscountCol = items.Any(x => x.DiscountAmount.HasValue || !string.IsNullOrWhiteSpace(x.DiscountLabel));
        bool showVatCol = items.Any(x => x.VatPercent.HasValue);

        float qtyWidth = ColQtyBaseWidth;
        float priceWidth = ColPriceBaseWidth;
        float discountWidth = showDiscountCol ? ColDiscountWidth : 0f;
        float vatWidth = showVatCol ? ColVatWidth : 0f;
        float amountWidth = ColAmountBaseWidth + (showDiscountCol ? 0f : ColDiscountWidth) + (showVatCol ? 0f : ColVatWidth);

        // Give long monetary figures breathing room from the flexible Item name column before wrapping
        int maxPriceLen = items.Count > 0 ? items.Max(x => FormatMoney(x.UnitPrice).Length) : 10;
        if (maxPriceLen > 12)
        {
            priceWidth += Math.Min(32f, (maxPriceLen - 12) * 5.2f);
        }

        if (showDiscountCol)
        {
            int maxDiscLen = items.Max(x => FormatDiscountCell(x).Length);
            if (maxDiscLen > 13)
            {
                discountWidth += Math.Min(26f, (maxDiscLen - 13) * 4.5f);
            }
        }

        if (showDiscountCol && showVatCol)
        {
            int maxAmtLen = items.Max(x => FormatMoney(x.LineAmount).Length);
            if (maxAmtLen > 12)
            {
                amountWidth += Math.Min(30f, (maxAmtLen - 12) * 5.2f);
            }
        }

        container.Column(col =>
        {
            col.Item().Table(table =>
            {
                table.ColumnsDefinition(columns =>
                {
                    columns.ConstantColumn(ColIndexWidth);
                    columns.RelativeColumn();
                    columns.ConstantColumn(qtyWidth);
                    columns.ConstantColumn(priceWidth);
                    if (showDiscountCol) columns.ConstantColumn(discountWidth);
                    if (showVatCol) columns.ConstantColumn(vatWidth);
                    columns.ConstantColumn(amountWidth);
                });

                table.Header(header =>
                {
                    header.Cell().Element(HeaderCellStyle).PaddingLeft(3.51f).Text("#").Bold().FontSize(10.65f).LineHeight(1.0f).FontColor(Colors.White);
                    header.Cell().Element(HeaderCellStyle).PaddingLeft(CellInsetX).Text("Item name").Bold().FontSize(10.65f).LineHeight(1.0f).FontColor(Colors.White);
                    header.Cell().Element(HeaderCellStyle).PaddingRight(CellInsetX).AlignRight().Text("Quantity").Bold().FontSize(10.65f).LineHeight(1.0f).FontColor(Colors.White);
                    header.Cell().Element(HeaderCellStyle).PaddingRight(CellInsetX).AlignRight().Text("Price / Unit").Bold().FontSize(10.65f).LineHeight(1.0f).FontColor(Colors.White);
                    if (showDiscountCol)
                    {
                        header.Cell().Element(HeaderCellStyle).PaddingRight(CellInsetX).AlignRight().Text("Discount").Bold().FontSize(10.65f).LineHeight(1.0f).FontColor(Colors.White);
                    }
                    if (showVatCol)
                    {
                        header.Cell().Element(HeaderCellStyle).PaddingRight(CellInsetX).AlignRight().Text("VAT %").Bold().FontSize(10.65f).LineHeight(1.0f).FontColor(Colors.White);
                    }
                    header.Cell().Element(HeaderCellStyle).PaddingRight(CellInsetX).AlignRight().Text("Amount").Bold().FontSize(10.65f).LineHeight(1.0f).FontColor(Colors.White);
                });

                uint colSpan = 5u + (showDiscountCol ? 1u : 0u) + (showVatCol ? 1u : 0u);

                foreach (var item in items)
                {
                    var hasDesc = item.DescriptionLines.Count > 0;

                    table.Cell().ColumnSpan(colSpan).ShowEntire().Background(Colors.White).Row(itemRow =>
                    {
                        itemRow.ConstantItem(ColIndexWidth).PaddingVertical(4.5f).PaddingLeft(3.51f).AlignMiddle()
                            .Text(item.Index.ToString(CultureInfo.InvariantCulture))
                            .FontSize(10.65f)
                            .LineHeight(1.0f)
                            .FontColor(DarkTextColor);

                        itemRow.RelativeItem().PaddingTop(4.5f).PaddingBottom(4.5f).PaddingLeft(CellInsetX).PaddingRight(6f).AlignMiddle()
                            .Column(nameCol =>
                            {
                                nameCol.Item()
                                    .Text(item.ServiceTitle)
                                    .Bold()
                                    .FontSize(10.65f)
                                    .LineHeight(1.1f)
                                    .FontColor(DarkTextColor);

                                if (hasDesc)
                                {
                                    for (int idx = 0; idx < item.DescriptionLines.Count; idx++)
                                    {
                                        var line = item.DescriptionLines[idx];
                                        var isSection = IsSectionHeading(line);
                                        float topPad = idx == 0 ? 3.5f : (isSection ? 4.5f : 1.5f);

                                        var descText = nameCol.Item()
                                            .PaddingTop(topPad)
                                            .Text(line)
                                            .FontSize(8.55f)
                                            .LineHeight(1.28f);

                                        if (isSection)
                                        {
                                            descText.SemiBold().FontColor(DarkTextColor);
                                        }
                                        else
                                        {
                                            descText.FontColor(SecondaryTextColor);
                                        }
                                    }
                                }
                            });

                        itemRow.ConstantItem(qtyWidth).PaddingVertical(4.5f).PaddingRight(CellInsetX).AlignMiddle().AlignRight()
                            .Text(item.Quantity.ToString(CultureInfo.InvariantCulture))
                            .FontSize(10.65f)
                            .LineHeight(1.0f)
                            .FontColor(DarkTextColor);

                        itemRow.ConstantItem(priceWidth).PaddingVertical(4.5f).PaddingRight(CellInsetX).AlignMiddle().AlignRight()
                            .Text(FormatMoney(item.UnitPrice))
                            .FontSize(10.65f)
                            .LineHeight(1.0f)
                            .FontColor(DarkTextColor);

                        if (showDiscountCol)
                        {
                            itemRow.ConstantItem(discountWidth).PaddingVertical(4.5f).PaddingRight(CellInsetX).AlignMiddle().AlignRight()
                                .Text(FormatDiscountCell(item))
                                .FontSize(10.65f)
                                .LineHeight(1.15f)
                                .FontColor(DarkTextColor);
                        }

                        if (showVatCol)
                        {
                            string vatText = item.VatPercent.HasValue
                                ? $"{item.VatPercent.Value:0.##}%"
                                : "—";
                            itemRow.ConstantItem(vatWidth).PaddingVertical(4.5f).PaddingRight(CellInsetX).AlignMiddle().AlignRight()
                                .Text(vatText)
                                .FontSize(10.65f)
                                .LineHeight(1.0f)
                                .FontColor(DarkTextColor);
                        }

                        itemRow.ConstantItem(amountWidth).PaddingVertical(4.5f).PaddingRight(CellInsetX).AlignMiddle().AlignRight()
                            .Text(FormatMoney(item.LineAmount))
                            .FontSize(10.65f)
                            .LineHeight(1.0f)
                            .FontColor(DarkTextColor);
                    });
                }
            });

            // Table Total Row placed once after table (never in repeating table footer)
            int totalQty = items.Sum(x => x.Quantity);
            decimal totalDiscountSum = items.Sum(x => x.DiscountAmount ?? 0m);
            decimal linesSum = items.Sum(x => x.LineAmount);

            col.Item().ShowEntire().Column(totalBlock =>
            {
                totalBlock.Item().Height(0.84f).Background(RuleColor);

                totalBlock.Item().MinHeight(20.04f).Table(totRow =>
                {
                    totRow.ColumnsDefinition(columns =>
                    {
                        columns.ConstantColumn(ColIndexWidth);
                        columns.RelativeColumn();
                        columns.ConstantColumn(qtyWidth);
                        columns.ConstantColumn(priceWidth);
                        if (showDiscountCol) columns.ConstantColumn(discountWidth);
                        if (showVatCol) columns.ConstantColumn(vatWidth);
                        columns.ConstantColumn(amountWidth);
                    });

                    totRow.Cell().PaddingVertical(4.5f).Text(string.Empty);
                    totRow.Cell().PaddingVertical(4.5f).PaddingLeft(CellInsetX).AlignMiddle()
                        .Text("Total")
                        .Bold()
                        .FontSize(10.65f)
                        .LineHeight(1.0f)
                        .FontColor(DarkTextColor);
                    totRow.Cell().PaddingVertical(4.5f).PaddingRight(CellInsetX).AlignMiddle().AlignRight()
                        .Text(totalQty.ToString(CultureInfo.InvariantCulture))
                        .Bold()
                        .FontSize(10.65f)
                        .LineHeight(1.0f)
                        .FontColor(DarkTextColor);
                    totRow.Cell().PaddingVertical(4.5f).Text(string.Empty);
                    if (showDiscountCol)
                    {
                        totRow.Cell().PaddingVertical(4.5f).PaddingRight(CellInsetX).AlignMiddle().AlignRight()
                            .Text(FormatMoney(totalDiscountSum))
                            .Bold()
                            .FontSize(10.65f)
                            .LineHeight(1.0f)
                            .FontColor(DarkTextColor);
                    }
                    if (showVatCol)
                    {
                        totRow.Cell().PaddingVertical(4.5f).Text(string.Empty);
                    }
                    totRow.Cell().PaddingVertical(4.5f).PaddingRight(CellInsetX).AlignMiddle().AlignRight()
                        .Text(FormatMoney(linesSum))
                        .Bold()
                        .FontSize(10.65f)
                        .LineHeight(1.0f)
                        .FontColor(DarkTextColor);
                });

                totalBlock.Item().Height(0.84f).Background(RuleColor);
            });
        });

        static IContainer HeaderCellStyle(IContainer cell) =>
            cell.Background(PrimaryColor).MinHeight(21.05f).AlignMiddle();
    }

    private void ComposeLowerSection(IContainer container)
    {
        var rawItems = _request.Items ?? new List<QuotationPdfItemRequest>();
        decimal linesSum = rawItems.Sum(x => x.TotalAmount > 0m || x.UnitPrice == 0m
            ? x.TotalAmount
            : x.UnitPrice * Math.Max(1, x.Quantity));

        decimal itemsDiscountSum = rawItems.Sum(x => x.DiscountAmount ?? 0m);
        decimal effectiveDiscount = _request.TotalDiscount ?? itemsDiscountSum;
        decimal effectiveVat = _request.VatAmount ?? 0m;
        decimal subTotal = _request.SubTotal ?? (effectiveDiscount > 0m && _request.TotalDiscount.HasValue
            ? linesSum + effectiveDiscount
            : (itemsDiscountSum > 0m ? rawItems.Sum(x => x.UnitPrice * Math.Max(1, x.Quantity)) : linesSum));
        decimal netTotal = _request.SubTotal.HasValue || _request.TotalDiscount.HasValue || _request.VatAmount.HasValue
            ? Math.Max(0m, subTotal - effectiveDiscount + effectiveVat)
            : linesSum;

        var hasAmountInWords = !string.IsNullOrWhiteSpace(_request.AmountInWords);
        var termsLines = ParseTermsLines(_request.TermsAndConditions, _request.RemarksNote);
        var hasPayTo = !string.IsNullOrWhiteSpace(_request.PayToBankName) ||
                         !string.IsNullOrWhiteSpace(_request.PayToAccountNo) ||
                         !string.IsNullOrWhiteSpace(_request.PayToAccountHolder);

        container.Row(row =>
        {
            row.ConstantItem(ClosingLeftWidth).Column(leftCol =>
            {
                bool firstBlock = true;

                if (hasAmountInWords)
                {
                    leftCol.Item().Text("Quotation Amount In Words").Bold().FontSize(10.30f).FontColor(DarkTextColor);
                    leftCol.Item().PaddingTop(3f).Text(_request.AmountInWords!.Trim()).FontSize(9.50f).LineHeight(1.18f).FontColor(DarkTextColor);
                    firstBlock = false;
                }

                if (termsLines.Count > 0)
                {
                    leftCol.Item().PaddingTop(firstBlock ? 0f : 7.5f).Text("Terms and Conditions").Bold().FontSize(10.30f).FontColor(DarkTextColor);
                    leftCol.Item().PaddingTop(3f).Column(tcCol =>
                    {
                        for (int i = 0; i < termsLines.Count; i++)
                        {
                            tcCol.Item().PaddingTop(i == 0 ? 0f : 1.5f).Text(termsLines[i]).FontSize(9.30f).LineHeight(1.16f).FontColor(SecondaryTextColor);
                        }
                    });
                    firstBlock = false;
                }

                if (hasPayTo)
                {
                    leftCol.Item().PaddingTop(firstBlock ? 0f : 8f).Text("Pay To:").Bold().FontSize(10.30f).FontColor(DarkTextColor);
                    if (!string.IsNullOrWhiteSpace(_request.PayToBankName))
                    {
                        leftCol.Item().PaddingTop(3f).Text($"Bank Name : {_request.PayToBankName.Trim()}").FontSize(9.50f).FontColor(SecondaryTextColor);
                    }
                    if (!string.IsNullOrWhiteSpace(_request.PayToAccountNo))
                    {
                        leftCol.Item().PaddingTop(2f).Text($"Bank Account No. : {_request.PayToAccountNo.Trim()}").FontSize(9.50f).FontColor(SecondaryTextColor);
                    }
                    if (!string.IsNullOrWhiteSpace(_request.PayToAccountHolder))
                    {
                        leftCol.Item().PaddingTop(2f).Text($"Account holder's name : {_request.PayToAccountHolder.Trim()}").FontSize(9.50f).LineHeight(1.16f).FontColor(SecondaryTextColor);
                    }
                }
            });

            row.ConstantItem(ClosingGapWidth);

            row.ConstantItem(ClosingRightWidth).ShowEntire().Column(rightCol =>
            {
                rightCol.Item().PaddingLeft(CellInsetX).PaddingRight(CellInsetX).Row(r =>
                {
                    r.RelativeItem().Text("Sub Total").FontSize(10.65f).LineHeight(1.0f).FontColor(DarkTextColor);
                    r.AutoItem().AlignRight().Text(FormatMoney(subTotal)).FontSize(10.65f).LineHeight(1.0f).FontColor(DarkTextColor);
                });

                if (effectiveDiscount > 0m)
                {
                    rightCol.Item().PaddingTop(6f).PaddingLeft(CellInsetX).PaddingRight(CellInsetX).Row(r =>
                    {
                        r.RelativeItem().Text("Discount").FontSize(10.65f).LineHeight(1.0f).FontColor(DarkTextColor);
                        r.AutoItem().AlignRight().Text(FormatMoney(effectiveDiscount)).FontSize(10.65f).LineHeight(1.0f).FontColor(DarkTextColor);
                    });
                }

                if (effectiveVat > 0m)
                {
                    rightCol.Item().PaddingTop(6f).PaddingLeft(CellInsetX).PaddingRight(CellInsetX).Row(r =>
                    {
                        r.RelativeItem().Text("VAT").FontSize(10.65f).LineHeight(1.0f).FontColor(DarkTextColor);
                        r.AutoItem().AlignRight().Text(FormatMoney(effectiveVat)).FontSize(10.65f).LineHeight(1.0f).FontColor(DarkTextColor);
                    });
                }

                rightCol.Item()
                    .PaddingTop(5.8f)
                    .Background(PrimaryColor)
                    .MinHeight(21.96f)
                    .PaddingLeft(CellInsetX)
                    .PaddingRight(CellInsetX)
                    .AlignMiddle()
                    .Row(r =>
                    {
                        r.RelativeItem().Text("Net Quotation").Bold().FontSize(10.65f).LineHeight(1.0f).FontColor(Colors.White);
                        r.AutoItem().AlignRight().Text(FormatMoney(netTotal)).Bold().FontSize(10.65f).LineHeight(1.0f).FontColor(Colors.White);
                    });

                if (_request.YouSaved.HasValue && _request.YouSaved.Value > 0m)
                {
                    rightCol.Item().PaddingTop(6f).PaddingLeft(CellInsetX).PaddingRight(CellInsetX).Row(r =>
                    {
                        r.RelativeItem().Text("You Saved").FontSize(10.65f).LineHeight(1.0f).FontColor(DarkTextColor);
                        r.AutoItem().AlignRight().Text(FormatMoney(_request.YouSaved.Value)).FontSize(10.65f).LineHeight(1.0f).FontColor(DarkTextColor);
                    });
                }

                rightCol.Item()
                    .PaddingTop(20.0f)
                    .Text($"For : {CompanyName}")
                    .FontSize(10.30f)
                    .LineHeight(1.0f)
                    .FontColor(HeadingTextColor);

                if (_request.RequiresAuthorizedSignatory)
                {
                    rightCol.Item()
                        .PaddingTop(35.0f)
                        .Text("Authorized Signatory")
                        .Bold()
                        .FontSize(10.30f)
                        .LineHeight(1.0f)
                        .FontColor(HeadingTextColor);
                }
                else
                {
                    rightCol.Item()
                        .PaddingTop(34.5f)
                        .Text("This is computer generated document\nno signature required")
                        .Italic()
                        .FontSize(9.25f)
                        .LineHeight(1.38f)
                        .FontColor(MutedTextColor);
                }
            });
        });
    }

    private void ComposeFooter(IContainer container)
    {
        container.PaddingTop(6f).Row(row =>
        {
            row.RelativeItem()
                .AlignBottom()
                .Text($"Quotation Document  •  Generated on: {DateTime.Now:dd-MM-yyyy HH:mm}")
                .FontSize(7.50f)
                .LineHeight(1.0f)
                .FontColor(MutedTextColor);

            row.AutoItem()
                .AlignBottom()
                .AlignRight()
                .Text(x =>
                {
                    x.DefaultTextStyle(s => s.FontSize(7.50f).LineHeight(1.0f).FontColor(MutedTextColor));
                    x.Span("Page ");
                    x.CurrentPageNumber();
                    x.Span(" of ");
                    x.TotalPages();
                });
        });
    }

    public static List<string> ParseDescriptionLines(string? description)
    {
        if (string.IsNullOrWhiteSpace(description))
            return new List<string>();

        return description
            .Replace("\r\n", "\n", StringComparison.Ordinal)
            .Replace('\r', '\n')
            .Split('\n', StringSplitOptions.RemoveEmptyEntries)
            .Select(line => Regex.Replace(line.Trim(), @"[ \t]{2,}", " "))
            .Where(line => !string.IsNullOrWhiteSpace(line))
            .ToList();
    }

    private static List<string> ParseTermsLines(string? termsAndConditions, string? remarksNote)
    {
        var lines = new List<string>();
        if (!string.IsNullOrWhiteSpace(termsAndConditions))
        {
            lines.AddRange(ParseDescriptionLines(termsAndConditions));
        }

        if (!string.IsNullOrWhiteSpace(remarksNote) &&
            !string.Equals(termsAndConditions?.Trim(), remarksNote.Trim(), StringComparison.Ordinal))
        {
            lines.AddRange(ParseDescriptionLines(remarksNote));
        }

        return lines;
    }

    private static bool IsSectionHeading(string line)
    {
        if (string.IsNullOrWhiteSpace(line)) return false;

        return Regex.IsMatch(
            line,
            @"^(Day\s+\d+\b|Inclusions?\b|Exclusions?\b|Package\s+Includes?\b|Package\s+Excludes?\b|Hotel\s+Details?\b|Itinerary\b|Notes?\b)",
            RegexOptions.IgnoreCase);
    }

    private static string FormatMoney(decimal amount) =>
        string.Format(CultureInfo.InvariantCulture, "{0:0.000} BHD", amount);

    private static string FormatDiscountCell(NormalizedLineItem item)
    {
        decimal amt = item.DiscountAmount ?? 0m;
        if (!string.IsNullOrWhiteSpace(item.DiscountLabel))
        {
            return $"{FormatMoney(amt)}\n({item.DiscountLabel.Trim()})";
        }
        return FormatMoney(amt);
    }

    private byte[]? ResolveLogoBytes() =>
        PdfAssetHelper.ResolveLogoBytes(_webRootPath);
}
