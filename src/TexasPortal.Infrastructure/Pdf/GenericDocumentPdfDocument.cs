using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using QuestPDF.Fluent;
using QuestPDF.Helpers;
using QuestPDF.Infrastructure;
using TexasPortal.Application.Features.Documents.Models;

namespace TexasPortal.Infrastructure.Pdf;

public class GenericDocumentPdfDocument : IDocument
{
    private readonly DocumentDataModel _model;
    private readonly string _webRootPath;

    // Quotation-aligned palette & layout geometry (US Letter portrait: 612 x 792 pt)
    private const string DefaultPrimaryColor = "#573C97";
    private const string HeadingTextColor = "#111827";
    private const string DarkTextColor = "#0F172A";
    private const string SecondaryTextColor = "#334155";
    private const string MutedTextColor = "#64748B";
    private const string RuleColor = "#94A3B8";

    private const float MarginLeft = 34.44f;
    private const float MarginRight = 33.00f;
    private const float MarginTop = 25.63f;
    private const float MarginBottom = 18.00f;

    private const float CellInsetX = 3.50f;
    private const float ColIndexWidth = 25.86f;
    private const float ColQtyWidth = 61.40f;
    private const float ColPriceWidth = 96.00f;
    private const float ColAmountWidth = 104.00f;
    private const float ClosingLeftWidth = 313.32f;
    private const float ClosingGapWidth = 26.88f;
    private const float ClosingRightWidth = 204.36f;

    public GenericDocumentPdfDocument(DocumentDataModel model, string webRootPath)
    {
        _model = model;
        _webRootPath = webRootPath;
        PdfFontRegistrar.EnsureRegistered();
    }

    public DocumentMetadata GetMetadata() => DocumentMetadata.Default;

    public void Compose(IDocumentContainer container)
    {
        if (IsInvoiceOrReceipt())
        {
            ComposeQuotationStyleDocument(container);
            return;
        }

        container
            .Page(page =>
            {
                page.Size(PageSizes.A4);
                page.Margin(24);
                page.PageColor(Colors.White);
                page.DefaultTextStyle(x => x.FontSize(8.5f).FontColor("#334155").FontFamily("Roboto"));

                page.Content().Column(col =>
                {
                    col.Item().Element(ComposeHeader);
                    col.Item().Element(ComposeContent);
                    col.Item().PaddingTop(16).Element(ComposeFooter);
                });
            });
    }

    private bool IsInvoiceOrReceipt() =>
        string.Equals(_model.Category, "Invoice", StringComparison.OrdinalIgnoreCase) ||
        string.Equals(_model.Category, "Receipt", StringComparison.OrdinalIgnoreCase) ||
        string.Equals(_model.Title, "INVOICE", StringComparison.OrdinalIgnoreCase) ||
        string.Equals(_model.Title, "RECEIPT", StringComparison.OrdinalIgnoreCase);

    private void ComposeQuotationStyleDocument(IDocumentContainer container)
    {
        container.Page(page =>
        {
            page.Size(PageSizes.Letter);
            page.MarginLeft(MarginLeft);
            page.MarginRight(MarginRight);
            page.MarginTop(28.00f);
            page.MarginBottom(24.00f);
            page.PageColor(Colors.White);
            page.DefaultTextStyle(x => x
                .FontSize(10.65f)
                .FontColor(DarkTextColor)
                .FontFamily("Roboto"));

            page.Background()
                .PaddingLeft(20.00f)
                .PaddingRight(20.00f)
                .PaddingTop(18.00f)
                .PaddingBottom(16.00f)
                .Border(0.90f)
                .BorderColor(RuleColor);

            page.Content().Column(col =>
            {
                col.Item().Element(ComposeQuotationStyleHeader);
                col.Item().PaddingTop(10.7f).Element(ComposeQuotationStyleTitle);
                col.Item().PaddingTop(20.7f).Element(ComposeQuotationStyleCustomerAndDetails);
                col.Item().PaddingTop(5.9f).Element(ComposeQuotationStyleItemsAndTotals);
                col.Item().PaddingTop(15.5f).Element(ComposeQuotationStyleLowerSection);
            });

            page.Footer().Element(ComposeQuotationStyleFooter);
        });
    }

    private string AccentColor =>
        string.IsNullOrWhiteSpace(_model.Options.PrimaryColor) ? DefaultPrimaryColor : _model.Options.PrimaryColor;

    private bool IsReceiptDocument =>
        string.Equals(_model.Category, "Receipt", StringComparison.OrdinalIgnoreCase) ||
        string.Equals(_model.Title, "RECEIPT", StringComparison.OrdinalIgnoreCase);

    private void ComposeQuotationStyleHeader(IContainer container)
    {
        byte[]? logoBytes = ResolveLogoBytes();
        var companyName = string.IsNullOrWhiteSpace(_model.Options.CompanyName)
            ? "TEXAS TRAVEL AND TOURISM W.L.L"
            : _model.Options.CompanyName.Trim();

        var addressLines = BuildAddressLines();
        var phoneLine = string.IsNullOrWhiteSpace(_model.Options.Phone)
            ? "Tel: +973 77990010"
            : _model.Options.Phone.Trim();
        var contactLine = string.Join(" | ", new[] { _model.Options.Email?.Trim(), _model.Options.Website?.Trim() }
            .Where(s => !string.IsNullOrWhiteSpace(s)));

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
                            .Text(companyName)
                            .Bold()
                            .FontSize(16.00f)
                            .LineHeight(1.0f)
                            .FontColor(HeadingTextColor);

                        for (int i = 0; i < addressLines.Count; i++)
                        {
                            compCol.Item()
                                .PaddingTop(i == 0 ? 5.2f : 1.9f)
                                .Text(addressLines[i])
                                .FontSize(9.95f)
                                .LineHeight(1.1f)
                                .FontColor(SecondaryTextColor);
                        }

                        if (!string.IsNullOrWhiteSpace(phoneLine))
                        {
                            compCol.Item()
                                .PaddingTop(3.9f)
                                .Text(phoneLine)
                                .FontSize(9.95f)
                                .LineHeight(1.1f)
                                .FontColor(SecondaryTextColor);
                        }

                        if (!string.IsNullOrWhiteSpace(contactLine))
                        {
                            compCol.Item()
                                .PaddingTop(4.6f)
                                .Text(contactLine)
                                .FontSize(9.95f)
                                .LineHeight(1.1f)
                                .FontColor(SecondaryTextColor);
                        }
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
                .Background(AccentColor);
        });
    }

    private List<string> BuildAddressLines()
    {
        var office = Regex.Replace(_model.Options.OfficeDetails ?? string.Empty, @"\s+,", ",").Trim();
        var cr = _model.Options.CrNumber?.Trim() ?? string.Empty;
        var vat = _model.Options.VatNumber?.Trim() ?? string.Empty;

        var combined = string.Join(", ", new[] { cr, office, vat }.Where(s => !string.IsNullOrWhiteSpace(s)));
        if (string.IsNullOrWhiteSpace(combined))
            return new List<string>();

        int blockIdx = combined.IndexOf("BLOCK ", StringComparison.OrdinalIgnoreCase);
        if (blockIdx > 0)
        {
            var line1 = combined[..blockIdx].Trim();
            var line2 = combined[blockIdx..].Trim();
            return new List<string> { line1, line2 };
        }

        return new List<string> { combined };
    }

    private void ComposeQuotationStyleTitle(IContainer container)
    {
        string rawTitle = string.IsNullOrWhiteSpace(_model.Title)
            ? (IsReceiptDocument ? "Receipt" : "Invoice")
            : _model.Title.Trim();

        string displayTitle = rawTitle.ToUpperInvariant() switch
        {
            "INVOICE" => "Invoice",
            "RECEIPT" => "Receipt",
            "TAX INVOICE" => "Tax Invoice",
            _ => CultureInfo.InvariantCulture.TextInfo.ToTitleCase(rawTitle.ToLowerInvariant())
        };

        container.AlignCenter()
            .Text(displayTitle)
            .Bold()
            .FontSize(17.85f)
            .LineHeight(1.0f)
            .FontColor(AccentColor);
    }

    private void ComposeQuotationStyleCustomerAndDetails(IContainer container)
    {
        var customerName = string.IsNullOrWhiteSpace(_model.CustomerName)
            ? "Valued Client"
            : _model.CustomerName.Trim().ToUpperInvariant();

        var hasContact = !string.IsNullOrWhiteSpace(_model.CustomerContact);
        var segment = string.IsNullOrWhiteSpace(_model.ClientType)
            ? null
            : CultureInfo.InvariantCulture.TextInfo.ToTitleCase(_model.ClientType.Trim().ToLowerInvariant());

        var detailPairs = BuildInvoiceDetailPairs();

        container.PaddingLeft(3.51f).PaddingRight(CellInsetX).Row(row =>
        {
            row.RelativeItem(1.15f).Column(leftCol =>
            {
                leftCol.Item()
                    .Text(IsReceiptDocument ? "Received From" : "Invoice For")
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

                bool secondLineUsed = false;
                if (hasContact)
                {
                    leftCol.Item()
                        .PaddingTop(9.38f)
                        .Text($"Contact No. : {_model.CustomerContact!.Trim()}")
                        .FontSize(10.65f)
                        .LineHeight(1.15f)
                        .FontColor(HeadingTextColor);
                    secondLineUsed = true;
                }

                if (!string.IsNullOrWhiteSpace(segment))
                {
                    leftCol.Item()
                        .PaddingTop(secondLineUsed ? 6.5f : 9.38f)
                        .Text($"Client Segment : {segment}")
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
                    .Text(IsReceiptDocument ? "Receipt Details" : "Invoice Details")
                    .Bold()
                    .FontSize(10.65f)
                    .LineHeight(1.0f)
                    .FontColor(HeadingTextColor);

                for (int i = 0; i < detailPairs.Count; i++)
                {
                    var pair = detailPairs[i];
                    rightCol.Item()
                        .PaddingTop(i <= 1 ? 9.38f : 6.5f)
                        .AlignRight()
                        .Text($"{pair.Key} : {pair.Value}")
                        .FontSize(10.65f)
                        .LineHeight(1.15f)
                        .FontColor(HeadingTextColor);
                }
            });
        });
    }

    private List<KeyValuePair<string, string>> BuildInvoiceDetailPairs()
    {
        var pairs = new List<KeyValuePair<string, string>>();
        if (_model.MetaData.Count > 0)
        {
            foreach (var pair in _model.MetaData)
            {
                var key = pair.Key.Trim() switch
                {
                    "Invoice No" => "Invoice No.",
                    "Receipt No" => "Receipt No.",
                    _ => pair.Key.Trim()
                };

                var value = pair.Value.Trim();
                if (string.Equals(key, "Date", StringComparison.OrdinalIgnoreCase) &&
                    DateTime.TryParseExact(value, "dd/MM/yyyy", CultureInfo.InvariantCulture, DateTimeStyles.None, out var parsedDate))
                {
                    value = parsedDate.ToString("dd-MM-yyyy", CultureInfo.InvariantCulture);
                }

                pairs.Add(new KeyValuePair<string, string>(key, value));
            }
            return pairs;
        }

        if (!string.IsNullOrWhiteSpace(_model.DocumentNo))
        {
            pairs.Add(new KeyValuePair<string, string>(IsReceiptDocument ? "Receipt No." : "Invoice No.", _model.DocumentNo.Trim()));
        }
        pairs.Add(new KeyValuePair<string, string>("Date", _model.Date.ToString("dd-MM-yyyy", CultureInfo.InvariantCulture)));
        return pairs;
    }

    private sealed record NormalizedInvoiceRow(
        string IndexText,
        string ServiceHeading,
        string DescriptionText,
        string QuantityText,
        decimal QuantityValue,
        string UnitPriceText,
        string AmountText,
        decimal AmountValue);

    private void ComposeQuotationStyleItemsAndTotals(IContainer container)
    {
        var currency = _model.Totals?.Currency ?? "BHD";
        var normalizedRows = TryNormalizeStandardInvoiceRows(currency, out decimal totalQty, out decimal totalAmt);

        if (normalizedRows == null)
        {
            // Fallback for custom column shapes still styled with Quotation table chrome
            ComposeGenericStyledTable(container);
            return;
        }

        container.Column(col =>
        {
            col.Item().Table(table =>
            {
                table.ColumnsDefinition(columns =>
                {
                    columns.ConstantColumn(ColIndexWidth);
                    columns.RelativeColumn();
                    columns.ConstantColumn(ColQtyWidth);
                    columns.ConstantColumn(ColPriceWidth);
                    columns.ConstantColumn(ColAmountWidth);
                });

                table.Header(header =>
                {
                    header.Cell().Element(StyleHeaderCell).PaddingLeft(3.51f).Text("#").Bold().FontSize(10.65f).LineHeight(1.0f).FontColor(Colors.White);
                    header.Cell().Element(StyleHeaderCell).PaddingLeft(CellInsetX).Text("Item name").Bold().FontSize(10.65f).LineHeight(1.0f).FontColor(Colors.White);
                    header.Cell().Element(StyleHeaderCell).PaddingRight(CellInsetX).AlignRight().Text("Quantity").Bold().FontSize(10.65f).LineHeight(1.0f).FontColor(Colors.White);
                    header.Cell().Element(StyleHeaderCell).PaddingRight(CellInsetX).AlignRight().Text("Price / Unit").Bold().FontSize(10.65f).LineHeight(1.0f).FontColor(Colors.White);
                    header.Cell().Element(StyleHeaderCell).PaddingRight(CellInsetX).AlignRight().Text("Amount").Bold().FontSize(10.65f).LineHeight(1.0f).FontColor(Colors.White);
                });

                foreach (var item in normalizedRows)
                {
                    table.Cell().ColumnSpan(5u).ShowEntire().Background(Colors.White).Row(itemRow =>
                    {
                        itemRow.ConstantItem(ColIndexWidth).PaddingVertical(4.5f).PaddingLeft(3.51f).AlignMiddle()
                            .Text(item.IndexText)
                            .FontSize(10.65f)
                            .LineHeight(1.0f)
                            .FontColor(DarkTextColor);

                        itemRow.RelativeItem().PaddingVertical(4.5f).PaddingLeft(CellInsetX).PaddingRight(6f).AlignMiddle()
                            .Column(nameCol =>
                            {
                                if (!string.IsNullOrWhiteSpace(item.ServiceHeading))
                                {
                                    nameCol.Item()
                                        .Text(item.ServiceHeading)
                                        .Bold()
                                        .FontSize(10.65f)
                                        .LineHeight(1.1f)
                                        .FontColor(DarkTextColor);

                                    if (!string.IsNullOrWhiteSpace(item.DescriptionText))
                                    {
                                        nameCol.Item()
                                            .PaddingTop(3.5f)
                                            .Text(item.DescriptionText)
                                            .FontSize(8.55f)
                                            .LineHeight(1.28f)
                                            .FontColor(SecondaryTextColor);
                                    }
                                }
                                else
                                {
                                    nameCol.Item()
                                        .Text(item.DescriptionText)
                                        .Bold()
                                        .FontSize(10.65f)
                                        .LineHeight(1.15f)
                                        .FontColor(DarkTextColor);
                                }
                            });

                        itemRow.ConstantItem(ColQtyWidth).PaddingVertical(4.5f).PaddingRight(CellInsetX).AlignMiddle().AlignRight()
                            .Text(item.QuantityText)
                            .FontSize(10.65f)
                            .LineHeight(1.0f)
                            .FontColor(DarkTextColor);

                        itemRow.ConstantItem(ColPriceWidth).PaddingVertical(4.5f).PaddingRight(CellInsetX).AlignMiddle().AlignRight()
                            .Text(item.UnitPriceText)
                            .FontSize(10.65f)
                            .LineHeight(1.0f)
                            .FontColor(DarkTextColor);

                        itemRow.ConstantItem(ColAmountWidth).PaddingVertical(4.5f).PaddingRight(CellInsetX).AlignMiddle().AlignRight()
                            .Text(item.AmountText)
                            .FontSize(10.65f)
                            .LineHeight(1.0f)
                            .FontColor(DarkTextColor);
                    });
                }
            });

            col.Item().ShowEntire().Column(totalBlock =>
            {
                totalBlock.Item().Height(0.84f).Background(RuleColor);

                totalBlock.Item().MinHeight(20.04f).Table(totRow =>
                {
                    totRow.ColumnsDefinition(columns =>
                    {
                        columns.ConstantColumn(ColIndexWidth);
                        columns.RelativeColumn();
                        columns.ConstantColumn(ColQtyWidth);
                        columns.ConstantColumn(ColPriceWidth);
                        columns.ConstantColumn(ColAmountWidth);
                    });

                    totRow.Cell().PaddingVertical(4.5f).Text(string.Empty);
                    totRow.Cell().PaddingVertical(4.5f).PaddingLeft(CellInsetX).AlignMiddle()
                        .Text("Total")
                        .Bold()
                        .FontSize(10.65f)
                        .LineHeight(1.0f)
                        .FontColor(DarkTextColor);
                    totRow.Cell().PaddingVertical(4.5f).PaddingRight(CellInsetX).AlignMiddle().AlignRight()
                        .Text(totalQty.ToString("0.##", CultureInfo.InvariantCulture))
                        .Bold()
                        .FontSize(10.65f)
                        .LineHeight(1.0f)
                        .FontColor(DarkTextColor);
                    totRow.Cell().PaddingVertical(4.5f).Text(string.Empty);
                    totRow.Cell().PaddingVertical(4.5f).PaddingRight(CellInsetX).AlignMiddle().AlignRight()
                        .Text(FormatMoney(totalAmt, currency))
                        .Bold()
                        .FontSize(10.65f)
                        .LineHeight(1.0f)
                        .FontColor(DarkTextColor);
                });

                totalBlock.Item().Height(0.84f).Background(RuleColor);
            });
        });

        IContainer StyleHeaderCell(IContainer cell) =>
            cell.Background(AccentColor).MinHeight(21.05f).AlignMiddle();
    }

    private List<NormalizedInvoiceRow>? TryNormalizeStandardInvoiceRows(
        string currency,
        out decimal totalQty,
        out decimal totalAmt)
    {
        totalQty = 0m;
        totalAmt = 0m;

        if (_model.Table.Columns.Count != 7 || _model.Table.Rows.Count == 0)
            return null;

        var serviceHeading = !string.IsNullOrWhiteSpace(_model.Subtitle)
            ? _model.Subtitle.Trim().ToUpperInvariant()
            : string.Empty;

        var list = new List<NormalizedInvoiceRow>(_model.Table.Rows.Count);
        foreach (var row in _model.Table.Rows)
        {
            if (row.Count < 7)
                return null;

            decimal qty = decimal.TryParse(row[2], NumberStyles.Any, CultureInfo.InvariantCulture, out var q) ? q : 1m;
            decimal rate = decimal.TryParse(row[3], NumberStyles.Any, CultureInfo.InvariantCulture, out var r) ? r : 0m;
            decimal price = decimal.TryParse(row[4], NumberStyles.Any, CultureInfo.InvariantCulture, out var p) ? p : rate;
            decimal netPrice = decimal.TryParse(row[5], NumberStyles.Any, CultureInfo.InvariantCulture, out var np) ? np : rate;
            decimal total = decimal.TryParse(row[6], NumberStyles.Any, CultureInfo.InvariantCulture, out var t) ? t : 0m;

            if (Math.Abs(rate - price) > 0.0005m || Math.Abs(price - netPrice) > 0.0005m)
                return null;

            totalQty += qty;
            totalAmt += total;

            list.Add(new NormalizedInvoiceRow(
                IndexText: row[0],
                ServiceHeading: serviceHeading,
                DescriptionText: row[1],
                QuantityText: qty.ToString("0.##", CultureInfo.InvariantCulture),
                QuantityValue: qty,
                UnitPriceText: FormatMoney(rate, currency),
                AmountText: FormatMoney(total, currency),
                AmountValue: total));
        }

        return list;
    }

    private void ComposeGenericStyledTable(IContainer container)
    {
        if (_model.Table.Columns.Count == 0 || _model.Table.Rows.Count == 0)
            return;

        container.Table(table =>
        {
            table.ColumnsDefinition(columns =>
            {
                foreach (var colDef in _model.Table.Columns)
                {
                    columns.RelativeColumn(colDef.RelativeWidth);
                }
            });

            table.Header(header =>
            {
                foreach (var colDef in _model.Table.Columns)
                {
                    var cell = header.Cell().Background(AccentColor).MinHeight(21.05f).AlignMiddle().PaddingHorizontal(CellInsetX);
                    if (colDef.Alignment == ColumnAlignment.Center) cell = cell.AlignCenter();
                    else if (colDef.Alignment == ColumnAlignment.Right) cell = cell.AlignRight();

                    cell.Text(colDef.Header).Bold().FontSize(10.65f).LineHeight(1.0f).FontColor(Colors.White);
                }
            });

            foreach (var rowData in _model.Table.Rows)
            {
                for (int c = 0; c < _model.Table.Columns.Count; c++)
                {
                    var colDef = _model.Table.Columns[c];
                    string val = c < rowData.Count ? rowData[c] : string.Empty;

                    var cell = table.Cell().Background(Colors.White).BorderBottom(0.5f).BorderColor("#cbd5e1").PaddingVertical(4.5f).PaddingHorizontal(CellInsetX).AlignMiddle();
                    if (colDef.Alignment == ColumnAlignment.Center) cell = cell.AlignCenter();
                    else if (colDef.Alignment == ColumnAlignment.Right) cell = cell.AlignRight();

                    var textEl = cell.Text(val).FontSize(10.0f).FontColor(DarkTextColor);
                    if (colDef.IsBold) textEl.Bold();
                }
            }
        });
    }

    private void ComposeQuotationStyleLowerSection(IContainer container)
    {
        var totals = _model.Totals;
        var currency = totals?.Currency ?? "BHD";
        decimal subTotal = totals?.SubTotal ?? totals?.NetTotal ?? 0m;
        decimal netTotal = totals?.NetTotal ?? subTotal;

        var bank = _model.Options.BankDetails;
        bool hasBank = !IsReceiptDocument &&
                       (!string.IsNullOrWhiteSpace(bank.BankName) ||
                        !string.IsNullOrWhiteSpace(bank.AccountNo) ||
                        !string.IsNullOrWhiteSpace(bank.Iban) ||
                        !string.IsNullOrWhiteSpace(bank.AccountName));

        var companyName = string.IsNullOrWhiteSpace(_model.Options.CompanyName)
            ? "TEXAS TRAVEL AND TOURISM W.L.L"
            : _model.Options.CompanyName.Trim();

        var attributionParts = new List<string>();
        if (!string.IsNullOrWhiteSpace(_model.SalesmanNameOrEmail))
            attributionParts.Add($"Salesman : {_model.SalesmanNameOrEmail.Trim()}");
        if (!string.IsNullOrWhiteSpace(_model.AccountantName))
            attributionParts.Add($"Accountant : {_model.AccountantName.Trim()}");

        container.Row(row =>
        {
            row.ConstantItem(ClosingLeftWidth).Column(leftCol =>
            {
                bool firstBlock = true;

                if (!string.IsNullOrWhiteSpace(_model.AmountInWords))
                {
                    leftCol.Item()
                        .Text(IsReceiptDocument ? "Receipt Amount In Words" : "Invoice Amount In Words")
                        .Bold()
                        .FontSize(10.30f)
                        .FontColor(DarkTextColor);
                    leftCol.Item()
                        .PaddingTop(4f)
                        .Text(_model.AmountInWords.Trim())
                        .FontSize(9.60f)
                        .LineHeight(1.2f)
                        .FontColor(DarkTextColor);
                    firstBlock = false;
                }

                if (!string.IsNullOrWhiteSpace(_model.RemarksNote) || attributionParts.Count > 0)
                {
                    leftCol.Item()
                        .PaddingTop(firstBlock ? 0f : 10f)
                        .Text("Remarks & Details")
                        .Bold()
                        .FontSize(10.30f)
                        .FontColor(DarkTextColor);

                    if (!string.IsNullOrWhiteSpace(_model.RemarksNote))
                    {
                        leftCol.Item()
                            .PaddingTop(4f)
                            .Text(_model.RemarksNote.Trim())
                            .FontSize(9.40f)
                            .LineHeight(1.18f)
                            .FontColor(SecondaryTextColor);
                    }

                    if (attributionParts.Count > 0)
                    {
                        leftCol.Item()
                            .PaddingTop(3f)
                            .Text(string.Join("  •  ", attributionParts))
                            .FontSize(9.10f)
                            .LineHeight(1.18f)
                            .FontColor(MutedTextColor);
                    }

                    firstBlock = false;
                }

                if (hasBank)
                {
                    leftCol.Item()
                        .PaddingTop(firstBlock ? 0f : 11f)
                        .Text("Pay To:")
                        .Bold()
                        .FontSize(10.30f)
                        .FontColor(DarkTextColor);

                    if (!string.IsNullOrWhiteSpace(bank.BankName))
                    {
                        leftCol.Item().PaddingTop(4f).Text($"Bank Name : {bank.BankName.Trim()}").FontSize(9.50f).FontColor(SecondaryTextColor);
                    }
                    if (!string.IsNullOrWhiteSpace(bank.AccountNo))
                    {
                        leftCol.Item().PaddingTop(2.5f).Text($"Bank Account No. : {bank.AccountNo.Trim()}").FontSize(9.50f).FontColor(SecondaryTextColor);
                    }
                    if (!string.IsNullOrWhiteSpace(bank.Iban))
                    {
                        leftCol.Item().PaddingTop(2.5f).Text($"IBAN : {bank.Iban.Trim()}").FontSize(9.50f).FontColor(SecondaryTextColor);
                    }
                    if (!string.IsNullOrWhiteSpace(bank.AccountName))
                    {
                        leftCol.Item().PaddingTop(2.5f).Text($"Account holder's name : {bank.AccountName.Trim()}").FontSize(9.50f).LineHeight(1.18f).FontColor(SecondaryTextColor);
                    }
                    if (!string.IsNullOrWhiteSpace(bank.SwiftCode))
                    {
                        leftCol.Item().PaddingTop(2.5f).Text($"Swift Code : {bank.SwiftCode.Trim()}").FontSize(9.50f).FontColor(SecondaryTextColor);
                    }
                }
            });

            row.ConstantItem(ClosingGapWidth);

            row.ConstantItem(ClosingRightWidth).ShowEntire().Column(rightCol =>
            {
                if (totals != null)
                {
                    rightCol.Item().PaddingLeft(CellInsetX).PaddingRight(CellInsetX).Row(r =>
                    {
                        r.RelativeItem().Text("Sub Total").FontSize(10.65f).LineHeight(1.0f).FontColor(DarkTextColor);
                        r.AutoItem().AlignRight().Text(FormatMoney(subTotal, currency)).FontSize(10.65f).LineHeight(1.0f).FontColor(DarkTextColor);
                    });

                    if (totals.VatAmount.HasValue && totals.VatAmount.Value > 0m)
                    {
                        rightCol.Item().PaddingTop(6f).PaddingLeft(CellInsetX).PaddingRight(CellInsetX).Row(r =>
                        {
                            r.RelativeItem().Text("VAT").FontSize(10.65f).LineHeight(1.0f).FontColor(DarkTextColor);
                            r.AutoItem().AlignRight().Text(FormatMoney(totals.VatAmount.Value, currency)).FontSize(10.65f).LineHeight(1.0f).FontColor(DarkTextColor);
                        });
                    }

                    if (totals.RoundOff.HasValue && totals.RoundOff.Value != 0m)
                    {
                        rightCol.Item().PaddingTop(6f).PaddingLeft(CellInsetX).PaddingRight(CellInsetX).Row(r =>
                        {
                            r.RelativeItem().Text("Round Off").FontSize(10.65f).LineHeight(1.0f).FontColor(DarkTextColor);
                            r.AutoItem().AlignRight().Text(FormatMoney(totals.RoundOff.Value, currency)).FontSize(10.65f).LineHeight(1.0f).FontColor(DarkTextColor);
                        });
                    }

                    rightCol.Item()
                        .PaddingTop(5.8f)
                        .Background(AccentColor)
                        .MinHeight(21.96f)
                        .PaddingLeft(CellInsetX)
                        .PaddingRight(CellInsetX)
                        .AlignMiddle()
                        .Row(r =>
                        {
                            r.RelativeItem()
                                .Text(IsReceiptDocument ? "Net Receipt" : "Net Invoice")
                                .Bold()
                                .FontSize(10.65f)
                                .LineHeight(1.0f)
                                .FontColor(Colors.White);
                            r.AutoItem()
                                .AlignRight()
                                .Text(FormatMoney(netTotal, currency))
                                .Bold()
                                .FontSize(10.65f)
                                .LineHeight(1.0f)
                                .FontColor(Colors.White);
                        });
                }

                rightCol.Item()
                    .PaddingTop(20.0f)
                    .Text($"For : {companyName}")
                    .FontSize(10.30f)
                    .LineHeight(1.0f)
                    .FontColor(HeadingTextColor);

                rightCol.Item()
                    .PaddingTop(34.5f)
                    .Text("This is computer generated document\nno signature required")
                    .Italic()
                    .FontSize(9.25f)
                    .LineHeight(1.38f)
                    .FontColor(MutedTextColor);
            });
        });
    }

    private void ComposeQuotationStyleFooter(IContainer container)
    {
        var label = IsReceiptDocument ? "Receipt Document" : "Invoice Document";
        container.PaddingTop(6f).Row(row =>
        {
            row.RelativeItem()
                .AlignBottom()
                .Text($"{label}  •  Generated on: {DateTime.Now:dd-MM-yyyy HH:mm}")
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

    private static string FormatMoney(decimal amount, string currency) =>
        string.Format(CultureInfo.InvariantCulture, "{0:0.000} {1}", amount, string.IsNullOrWhiteSpace(currency) ? "BHD" : currency.Trim());

    private void ComposeHeader(IContainer container)
    {
        var accentColor = string.IsNullOrWhiteSpace(_model.Options.PrimaryColor) ? "#573C97" : _model.Options.PrimaryColor;

        container.Column(col =>
        {
            col.Item().Row(row =>
            {
                // Left: Company Details (matches reference PDF header hierarchy)
                row.RelativeItem().Column(compCol =>
                {
                    compCol.Item().Text(_model.Options.CompanyName).Bold().FontSize(13).FontColor("#111827");
                    if (!string.IsNullOrWhiteSpace(_model.Options.VatNumber))
                        compCol.Item().PaddingTop(2).Text(_model.Options.VatNumber).FontSize(8.5f).FontColor("#334155");
                    if (!string.IsNullOrWhiteSpace(_model.Options.OfficeDetails))
                        compCol.Item().PaddingTop(1).Text(_model.Options.OfficeDetails).FontSize(8f).FontColor("#334155");
                    var crAndPhone = string.Join(", ", new[] { _model.Options.CrNumber, _model.Options.Phone }.Where(s => !string.IsNullOrWhiteSpace(s)));
                    if (!string.IsNullOrWhiteSpace(crAndPhone))
                        compCol.Item().PaddingTop(1).Text(crAndPhone).FontSize(8.5f).FontColor("#334155");
                    if (!string.IsNullOrWhiteSpace(_model.Options.Email) || !string.IsNullOrWhiteSpace(_model.Options.Website))
                        compCol.Item().PaddingTop(1).Text($"{_model.Options.Email} | {_model.Options.Website}").FontSize(8.5f).FontColor("#334155");
                });

                row.ConstantItem(16);

                // Right: Texas Logo
                row.ConstantItem(150).AlignRight().AlignMiddle().Column(logoCol =>
                {
                    byte[]? logoBytes = ResolveLogoBytes();
                    if (logoBytes != null && logoBytes.Length > 0)
                    {
                        logoCol.Item().AlignRight().Width(145).Image(logoBytes);
                    }
                    else
                    {
                        logoCol.Item().AlignRight().Text(_model.Options.CompanyName).Bold().FontSize(12).FontColor(accentColor);
                    }
                });
            });

            col.Item().PaddingTop(10).PaddingBottom(8).LineHorizontal(1.5f).LineColor(accentColor);
        });
    }

    private void ComposeContent(IContainer container)
    {
        var accentColor = string.IsNullOrWhiteSpace(_model.Options.PrimaryColor) ? "#573C97" : _model.Options.PrimaryColor;

        container.Column(col =>
        {
            // Title & Document Header Bar
            if (!string.IsNullOrWhiteSpace(_model.Title) || !string.IsNullOrWhiteSpace(_model.Subtitle))
            {
                if (string.Equals(_model.Category, "Invoice", StringComparison.OrdinalIgnoreCase) || string.Equals(_model.Category, "Receipt", StringComparison.OrdinalIgnoreCase))
                {
                    col.Item().AlignCenter().Column(titleCol =>
                    {
                        if (!string.IsNullOrWhiteSpace(_model.Title))
                        {
                            titleCol.Item().AlignCenter().Text(_model.Title.ToUpper()).Bold().FontSize(15f).FontColor(accentColor);
                        }
                        if (!string.IsNullOrWhiteSpace(_model.Subtitle))
                        {
                            titleCol.Item().AlignCenter().PaddingTop(2).Text(_model.Subtitle.ToUpper()).Bold().FontSize(9f).FontColor("#64748b");
                        }
                    });
                }
                else
                {
                    col.Item().AlignCenter().Column(titleCol =>
                    {
                        titleCol.Item().AlignCenter().Text(_model.Title.ToUpper()).Bold().FontSize(14.5f).FontColor(accentColor);
                        if (!string.IsNullOrWhiteSpace(_model.Subtitle))
                        {
                            titleCol.Item().AlignCenter().PaddingTop(2).Text(_model.Subtitle).FontSize(8.5f).FontColor("#64748b");
                        }
                    });
                }
                col.Item().PaddingVertical(8);
            }

            // Metadata Row & Bill-To Info (borderless reference structure)
            if (!string.IsNullOrWhiteSpace(_model.CustomerName) || _model.MetaData.Count > 0)
            {
                col.Item().Row(row =>
                {
                    if (!string.IsNullOrWhiteSpace(_model.CustomerName))
                    {
                        row.RelativeItem().Column(leftCol =>
                        {
                            bool isReceipt = string.Equals(_model.Category, "Receipt", StringComparison.OrdinalIgnoreCase) ||
                                             string.Equals(_model.Title, "RECEIPT", StringComparison.OrdinalIgnoreCase);
                            leftCol.Item().Text(isReceipt ? "Received From:" : "Bill To / Recipient:").Bold().FontSize(8.5f).FontColor("#111827");
                            leftCol.Item().PaddingTop(3).Text(_model.CustomerName.ToUpper()).Bold().FontSize(10.5f).FontColor("#0f172a");
                            if (!string.IsNullOrWhiteSpace(_model.ClientType))
                                leftCol.Item().PaddingTop(2).Text($"Type: {_model.ClientType}").FontSize(8.5f).FontColor("#334155");
                            if (!string.IsNullOrWhiteSpace(_model.CustomerContact))
                                leftCol.Item().PaddingTop(1).Text($"Contact: {_model.CustomerContact}").FontSize(8.5f).FontColor("#334155");
                        });
                    }

                    if (_model.MetaData.Count > 0)
                    {
                        row.RelativeItem().Column(rightCol =>
                        {
                            bool isReceipt = string.Equals(_model.Category, "Receipt", StringComparison.OrdinalIgnoreCase) ||
                                             string.Equals(_model.Title, "RECEIPT", StringComparison.OrdinalIgnoreCase);
                            rightCol.Item().AlignRight().Text(isReceipt ? "Receipt Details" : "Invoice Details").Bold().FontSize(8.5f).FontColor("#111827");
                            foreach (var pair in _model.MetaData)
                            {
                                rightCol.Item().PaddingTop(2).AlignRight().Text(t =>
                                {
                                    t.Span($"{pair.Key} : ").FontSize(8.5f).FontColor("#475569");
                                    t.Span(pair.Value).Bold().FontSize(8.5f).FontColor("#0f172a");
                                });
                            }
                        });
                    }
                });

                col.Item().PaddingVertical(8);
            }

            // Dynamic Table Component
            if (_model.Table.Columns.Count > 0 && _model.Table.Rows.Count > 0)
            {
                col.Item().Table(table =>
                {
                    table.ColumnsDefinition(columns =>
                    {
                        foreach (var colDef in _model.Table.Columns)
                        {
                            columns.RelativeColumn(colDef.RelativeWidth);
                        }
                    });

                    // Table Header
                    table.Header(header =>
                    {
                        foreach (var colDef in _model.Table.Columns)
                        {
                            var cell = header.Cell().Background(accentColor).PaddingVertical(6).PaddingHorizontal(5);
                            if (colDef.Alignment == ColumnAlignment.Center) cell = cell.AlignCenter();
                            else if (colDef.Alignment == ColumnAlignment.Right) cell = cell.AlignRight();

                            cell.Text(colDef.Header.ToUpper()).Bold().FontSize(8f).FontColor(Colors.White);
                        }
                    });

                    // Table Data Rows (clean white background, subtle bottom border)
                    foreach (var rowData in _model.Table.Rows)
                    {
                        for (int c = 0; c < _model.Table.Columns.Count; c++)
                        {
                            var colDef = _model.Table.Columns[c];
                            string val = c < rowData.Count ? rowData[c] : string.Empty;

                            var cell = table.Cell().Background(Colors.White).BorderBottom(0.5f).BorderColor("#cbd5e1").PaddingVertical(6).PaddingHorizontal(5);
                            if (colDef.Alignment == ColumnAlignment.Center) cell = cell.AlignCenter();
                            else if (colDef.Alignment == ColumnAlignment.Right) cell = cell.AlignRight();

                            var textElement = cell.Text(val).FontSize(8.5f).FontColor("#0f172a");
                            if (colDef.IsBold) textElement = textElement.Bold();
                            if (!string.IsNullOrWhiteSpace(colDef.CustomColor)) textElement = textElement.FontColor(colDef.CustomColor);
                        }
                    }

                    // Optional Table Total Row
                    if (_model.Table.TotalRow != null && _model.Table.TotalRow.Count > 0)
                    {
                        for (int c = 0; c < _model.Table.Columns.Count; c++)
                        {
                            var colDef = _model.Table.Columns[c];
                            string val = c < _model.Table.TotalRow.Count ? _model.Table.TotalRow[c] : string.Empty;

                            var cell = table.Cell().Background(Colors.White).BorderTop(0.75f).BorderBottom(0.75f).BorderColor("#64748b").PaddingVertical(6).PaddingHorizontal(5);
                            if (colDef.Alignment == ColumnAlignment.Center) cell = cell.AlignCenter();
                            else if (colDef.Alignment == ColumnAlignment.Right) cell = cell.AlignRight();

                            cell.Text(val).Bold().FontSize(8.5f).FontColor(accentColor);
                        }
                    }
                });
            }

            // Remarks / Notes Box
            if (!string.IsNullOrWhiteSpace(_model.RemarksNote))
            {
                col.Item().PaddingTop(8).BorderLeft(2.5f).BorderColor(accentColor).PaddingLeft(8).PaddingVertical(4).Text(_model.RemarksNote).FontSize(8f).FontColor("#334155");
            }

            col.Item().PaddingVertical(10);

            // Totals Component (Subtotal, VAT, Rounding, Net Total + Bank Info)
            if (_model.Totals != null)
            {
                col.Item().Row(row =>
                {
                    // Left Column (Amount in words, Note & Bank details - borderless reference layout)
                    row.RelativeItem(1.3f).Column(leftCol =>
                    {
                        if (!string.IsNullOrWhiteSpace(_model.AmountInWords))
                        {
                            leftCol.Item().Text("Amount In Words :").Bold().FontSize(8.5f).FontColor("#111827");
                            leftCol.Item().PaddingTop(2).Text(_model.AmountInWords).FontSize(8.5f).FontColor("#334155");
                        }

                        if (!string.IsNullOrWhiteSpace(_model.Options.Note))
                        {
                            leftCol.Item().PaddingTop(8).Text("Note:").Bold().FontSize(8.5f).FontColor("#111827");
                            leftCol.Item().PaddingTop(2).Text(_model.Options.Note).FontSize(8f).FontColor("#334155");
                        }

                        if (_model.Category.Equals("Invoice", StringComparison.OrdinalIgnoreCase))
                        {
                            leftCol.Item().PaddingTop(10).Column(bankBox =>
                            {
                                bankBox.Item().Row(bHeader =>
                                {
                                    bHeader.RelativeItem().Text("BANK ACCOUNT DETAILS").Bold().FontSize(8.5f).FontColor(accentColor);
                                    if (!string.IsNullOrWhiteSpace(_model.Options.BankDetails.Currency))
                                    {
                                        bHeader.AutoItem().Text($"Currency: {_model.Options.BankDetails.Currency}").Bold().FontSize(8f).FontColor("#059669");
                                    }
                                });

                                bankBox.Item().PaddingTop(3).LineHorizontal(0.5f).LineColor("#cbd5e1");

                                bankBox.Item().PaddingTop(4).Table(bTable =>
                                {
                                    bTable.ColumnsDefinition(bCols =>
                                    {
                                        bCols.ConstantColumn(85);
                                        bCols.RelativeColumn();
                                    });

                                    bTable.Cell().PaddingVertical(1.5f).Text("Account Name:").FontSize(8f).Bold().FontColor("#475569");
                                    bTable.Cell().PaddingVertical(1.5f).Text(_model.Options.BankDetails.AccountName).FontSize(8f).Bold().FontColor("#0f172a");

                                    bTable.Cell().PaddingVertical(1.5f).Text("Bank Name:").FontSize(8f).Bold().FontColor("#475569");
                                    bTable.Cell().PaddingVertical(1.5f).Text(_model.Options.BankDetails.BankName).FontSize(8f).FontColor("#334155");

                                    bTable.Cell().PaddingVertical(1.5f).Text("Account Number:").FontSize(8f).Bold().FontColor("#475569");
                                    bTable.Cell().PaddingVertical(1.5f).Text(_model.Options.BankDetails.AccountNo).FontSize(8f).FontColor("#0f172a");

                                    bTable.Cell().PaddingVertical(1.5f).Text("IBAN:").FontSize(8f).Bold().FontColor("#475569");
                                    bTable.Cell().PaddingVertical(1.5f).Text(_model.Options.BankDetails.Iban).FontSize(8f).FontColor("#0f172a");

                                    if (!string.IsNullOrWhiteSpace(_model.Options.BankDetails.SwiftCode))
                                    {
                                        bTable.Cell().PaddingVertical(1.5f).Text("Swift Code:").FontSize(8f).Bold().FontColor("#475569");
                                        bTable.Cell().PaddingVertical(1.5f).Text(_model.Options.BankDetails.SwiftCode).FontSize(8f).FontColor("#334155");
                                    }
                                });
                            });
                        }
                    });

                    row.ConstantItem(20);

                    // Right Column (Borderless sub-rows + solid brand-color Net Total highlight bar)
                    row.RelativeItem(1.0f).Column(rightCol =>
                    {
                        rightCol.Item().Table(totTable =>
                        {
                            totTable.ColumnsDefinition(cols =>
                            {
                                cols.RelativeColumn();
                                cols.RelativeColumn();
                            });

                            if (_model.Totals.SubTotal.HasValue)
                            {
                                totTable.Cell().BorderBottom(0.5f).BorderColor("#e2e8f0").PaddingVertical(5).PaddingHorizontal(6).Text("Sub Total").FontSize(8.5f).FontColor("#334155");
                                totTable.Cell().BorderBottom(0.5f).BorderColor("#e2e8f0").PaddingVertical(5).PaddingHorizontal(6).AlignRight().Text($"{_model.Totals.SubTotal.Value:0.000}").FontSize(8.5f).FontColor("#0f172a");
                            }

                            if (_model.Totals.RoundOff.HasValue && _model.Totals.RoundOff.Value != 0)
                            {
                                totTable.Cell().BorderBottom(0.5f).BorderColor("#e2e8f0").PaddingVertical(5).PaddingHorizontal(6).Text("Round").FontSize(8.5f).FontColor("#334155");
                                totTable.Cell().BorderBottom(0.5f).BorderColor("#e2e8f0").PaddingVertical(5).PaddingHorizontal(6).AlignRight().Text($"{_model.Totals.RoundOff.Value:0.000}").FontSize(8.5f).FontColor("#0f172a");
                            }

                            // Net Total Highlight Bar (matching reference PDF solid bar in Texas primary color)
                            totTable.Cell().Background(accentColor).PaddingVertical(6).PaddingHorizontal(6).Text("Net Total").Bold().FontSize(9.5f).FontColor(Colors.White);
                            totTable.Cell().Background(accentColor).PaddingVertical(6).PaddingHorizontal(6).AlignRight().Text($"{_model.Totals.NetTotal:0.000} {_model.Totals.Currency}").Bold().FontSize(9.5f).FontColor(Colors.White);
                        });
                    });
                });
            }

            // Bottom Signature Section
            col.Item().PaddingTop(24);
            col.Item().Row(row =>
            {
                row.RelativeItem().Column(sCol =>
                {
                    if (!string.IsNullOrWhiteSpace(_model.SalesmanNameOrEmail))
                        sCol.Item().Text($"Salesman / Creator: {_model.SalesmanNameOrEmail}").FontSize(8f).FontColor("#475569");

                    if (!string.IsNullOrWhiteSpace(_model.AccountantName))
                        sCol.Item().Text($"Accountant: {_model.AccountantName}").FontSize(8f).FontColor("#475569");

                    sCol.Item().PaddingTop(8).Text("Thank You For Your Business").Bold().FontSize(9.5f).FontColor(accentColor);
                });

                row.RelativeItem().Column(sigCol =>
                {
                    sigCol.Item().AlignRight().Text($"For : {_model.Options.CompanyName}").FontSize(8f).FontColor("#334155");
                    sigCol.Item().PaddingTop(8).AlignRight().Text("This is computer generated document no signature required").Italic().FontSize(7.5f).FontColor("#64748b");
                });
            });
        });
    }

    private void ComposeFooter(IContainer container)
    {
        container.Row(row =>
        {
            row.RelativeItem().Text($"Generated on: {DateTime.Now:dd/MM/yyyy HH:mm}").FontSize(7.5f).FontColor("#94a3b8");

            row.RelativeItem().AlignCenter().Text(x =>
            {
                x.CurrentPageNumber().FontSize(7.5f).FontColor("#94a3b8");
                x.Span(" of ").FontSize(7.5f).FontColor("#94a3b8");
                x.TotalPages().FontSize(7.5f).FontColor("#94a3b8");
            });

            row.RelativeItem().AlignRight().Text(_model.Options.CompanyName).FontSize(7.5f).FontColor("#94a3b8");
        });
    }

    private byte[]? ResolveLogoBytes() =>
        PdfAssetHelper.ResolveLogoBytes(_webRootPath, _model.Options.LogoPath);
}
