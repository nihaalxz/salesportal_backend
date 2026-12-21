using System;
using System.Collections.Generic;
using System.Linq;
using QuestPDF.Fluent;
using QuestPDF.Helpers;
using QuestPDF.Infrastructure;
using TexasPortal.Contracts.Sales.Itineraries;

namespace TexasPortal.Infrastructure.Pdf;

public sealed class ItineraryPdfDocument : IDocument
{
    private readonly ItineraryDetailResponse _itinerary;
    private readonly string? _webRootPath;

    private const string PrimaryColor = "#573C97";
    private const string SoftTintBg = "#f5f3ff";
    private const string BorderColor = "#cbd5e1";
    private const string DarkText = "#0f172a";
    private const string MutedText = "#64748b";
    private const string EmeraldColor = "#047857";
    private const string RoseColor = "#be123c";

    private const string CompanyName = "TEXAS TRAVEL AND TOURISM W.L.L";
    private const string OfficeDetails = "SHOP NO. 82 , BUILDING 363, ROAD 1705, BLOCK 317, DIPLOMATIC AREA";
    private const string CrAndPhone = "CR: 148457, Tel: +973 77990010";
    private const string ContactDetails = "info@texastravelsbh.com | www.texastravelsbh.com";

    public ItineraryPdfDocument(ItineraryDetailResponse itinerary, string? webRootPath = null)
    {
        _itinerary = itinerary;
        _webRootPath = webRootPath;
    }

    public DocumentMetadata GetMetadata() => new()
    {
        Title = $"{_itinerary.DocumentNumber} - {_itinerary.Title}",
        Author = CompanyName
    };

    public void Compose(IDocumentContainer container)
    {
        container.Page(page =>
        {
            page.Size(PageSizes.A4);
            page.Margin(24);
            page.PageColor(Colors.White);
            page.DefaultTextStyle(x => x.FontSize(8.5f).FontColor(DarkText).FontFamily("Roboto"));

            page.Content().Column(col =>
            {
                col.Item().Element(ComposeHeader);
                col.Item().PaddingTop(10).Element(ComposeTripOverview);
                col.Item().PaddingTop(12).Element(ComposeDayTimeline);

                if (_itinerary.ShowPricesInPdf && (_itinerary.TotalEstimatedPrice.HasValue || _itinerary.PricePerPerson.HasValue))
                {
                    col.Item().PaddingTop(12).Element(ComposePricingBox);
                }

                if (!string.IsNullOrWhiteSpace(_itinerary.InclusionsText) || !string.IsNullOrWhiteSpace(_itinerary.ExclusionsText))
                {
                    col.Item().PaddingTop(12).Element(ComposeInclusionsExclusions);
                }

                if (!string.IsNullOrWhiteSpace(_itinerary.TermsText))
                {
                    col.Item().PaddingTop(10).Element(ComposeTerms);
                }
            });

            page.Footer().PaddingTop(8).Element(ComposeFooter);
        });
    }

    private void ComposeHeader(IContainer container)
    {
        container.Column(col =>
        {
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
                    var logoBytes = PdfAssetHelper.ResolveLogoBytes(_webRootPath);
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

            col.Item().PaddingTop(2).Background(SoftTintBg).Border(0.75f).BorderColor("#ddd6fe").Padding(12).Column(banner =>
            {
                banner.Item().Row(r =>
                {
                    r.RelativeItem().Column(left =>
                    {
                        left.Item().Text("TRAVEL ITINERARY & TRIP PROPOSAL").Bold().FontSize(8.5f).FontColor(PrimaryColor);
                        left.Item().PaddingTop(2).Text(_itinerary.Title).Bold().FontSize(14f).FontColor(DarkText);
                        if (!string.IsNullOrWhiteSpace(_itinerary.Destinations))
                        {
                            left.Item().PaddingTop(2).Text(_itinerary.Destinations).SemiBold().FontSize(9.5f).FontColor("#475569");
                        }
                    });

                    r.ConstantItem(130).AlignRight().Column(right =>
                    {
                        right.Item().AlignRight().Text(_itinerary.DocumentNumber).Bold().FontSize(10f).FontColor(PrimaryColor);
                        right.Item().PaddingTop(2).AlignRight().Text($"{_itinerary.DurationDays} Days / {_itinerary.Nights} Nights").Bold().FontSize(9f).FontColor(DarkText);
                        if (!string.IsNullOrWhiteSpace(_itinerary.TravelType))
                        {
                            right.Item().PaddingTop(1).AlignRight().Text(_itinerary.TravelType).FontSize(8f).FontColor(MutedText);
                        }
                    });
                });
            });

            var bannerBytes = PdfAssetHelper.ResolveRelativeImageBytes(_webRootPath, _itinerary.BannerImageUrl);
            if (bannerBytes != null && bannerBytes.Length > 0)
            {
                col.Item().PaddingTop(8).Border(0.75f).BorderColor("#ddd6fe").MaxHeight(145).AlignCenter().Image(bannerBytes).FitArea();
            }
        });
    }

    private void ComposeTripOverview(IContainer container)
    {
        var dateLabel = _itinerary.StartDate.HasValue
            ? (_itinerary.EndDate.HasValue
                ? $"{_itinerary.StartDate.Value:dd MMM yyyy} — {_itinerary.EndDate.Value:dd MMM yyyy}"
                : _itinerary.StartDate.Value.ToString("dd MMM yyyy"))
            : "Flexible / Custom Dates";

        var travelers = _itinerary.ChildrenCount > 0
            ? $"{_itinerary.AdultsCount} Adult(s), {_itinerary.ChildrenCount} Child(ren)"
            : $"{_itinerary.AdultsCount} Adult(s)";

        container.Border(0.75f).BorderColor(BorderColor).Padding(10).Row(row =>
        {
            row.RelativeItem(1.2f).Column(left =>
            {
                left.Item().Text("PREPARED FOR").Bold().FontSize(7.5f).FontColor(PrimaryColor);
                left.Item().PaddingTop(2).Text(_itinerary.ClientName).Bold().FontSize(10f).FontColor(DarkText);
                if (!string.IsNullOrWhiteSpace(_itinerary.ClientContact))
                {
                    left.Item().PaddingTop(1).Text($"Contact: {_itinerary.ClientContact}").FontSize(8f).FontColor("#475569");
                }
                if (!string.IsNullOrWhiteSpace(_itinerary.ClientEmail))
                {
                    left.Item().PaddingTop(1).Text($"Email: {_itinerary.ClientEmail}").FontSize(8f).FontColor("#475569");
                }
            });

            row.ConstantItem(14);

            row.RelativeItem(1.1f).Column(right =>
            {
                right.Item().Text("TRIP DETAILS").Bold().FontSize(7.5f).FontColor(PrimaryColor);
                right.Item().PaddingTop(2).Text($"Travel Dates: {dateLabel}").FontSize(8.2f).FontColor(DarkText);
                right.Item().PaddingTop(1).Text($"Travelers: {travelers}").FontSize(8.2f).FontColor(DarkText);
                if (!string.IsNullOrWhiteSpace(_itinerary.HotelCategory))
                {
                    right.Item().PaddingTop(1).Text($"Hotel Tier: {_itinerary.HotelCategory}").FontSize(8.2f).FontColor(DarkText);
                }
                right.Item().PaddingTop(1).Text($"Prepared By: {_itinerary.SalesmanName}").FontSize(8f).FontColor(MutedText);
            });
        });
    }

    private void ComposeDayTimeline(IContainer container)
    {
        container.Column(col =>
        {
            col.Item().PaddingBottom(6).Text("DAY-BY-DAY ITINERARY").Bold().FontSize(10f).FontColor(PrimaryColor);

            foreach (var day in _itinerary.Days.OrderBy(d => d.DayNumber).ThenBy(d => d.SortOrder))
            {
                col.Item().PaddingBottom(8).Border(0.75f).BorderColor(BorderColor).Column(dayCard =>
                {
                    // Day Header Bar
                    dayCard.Item().Background("#f8fafc").BorderBottom(0.5f).BorderColor(BorderColor).PaddingVertical(6).PaddingHorizontal(10).Row(headerRow =>
                    {
                        headerRow.ConstantItem(56).Background(PrimaryColor).PaddingVertical(3).PaddingHorizontal(6).AlignCenter()
                            .Text($"DAY {day.DayNumber}").Bold().FontSize(8f).FontColor(Colors.White);

                        headerRow.ConstantItem(8);

                        headerRow.RelativeItem().AlignMiddle().Column(titleCol =>
                        {
                            titleCol.Item().Text(day.Title).Bold().FontSize(9.5f).FontColor(DarkText);
                            var metaParts = new List<string>();
                            if (day.Date.HasValue) metaParts.Add(day.Date.Value.ToString("ddd, dd MMM yyyy"));
                            if (!string.IsNullOrWhiteSpace(day.City)) metaParts.Add(day.City);
                            if (metaParts.Count > 0)
                            {
                                titleCol.Item().Text(string.Join(" • ", metaParts)).FontSize(7.5f).FontColor(MutedText);
                            }
                        });
                    });

                    // Optional Stay / Meal / Transport bar
                    if (!string.IsNullOrWhiteSpace(day.AccommodationName) || !string.IsNullOrWhiteSpace(day.MealPlan) || !string.IsNullOrWhiteSpace(day.TransportSummary))
                    {
                        dayCard.Item().Background(SoftTintBg).BorderBottom(0.5f).BorderColor("#e2e8f0").PaddingVertical(4).PaddingHorizontal(10).Row(metaRow =>
                        {
                            var stayParts = new List<string>();
                            if (!string.IsNullOrWhiteSpace(day.AccommodationName))
                            {
                                var roomPart = !string.IsNullOrWhiteSpace(day.RoomType) ? $" ({day.RoomType})" : "";
                                stayParts.Add($"Stay: {day.AccommodationName}{roomPart}");
                            }
                            if (!string.IsNullOrWhiteSpace(day.MealPlan)) stayParts.Add($"Meals: {day.MealPlan}");
                            if (!string.IsNullOrWhiteSpace(day.TransportSummary)) stayParts.Add($"Transfer: {day.TransportSummary}");

                            metaRow.RelativeItem().Text(string.Join("   |   ", stayParts)).SemiBold().FontSize(7.8f).FontColor("#4c1d95");
                        });
                    }

                    // Body: Day Image (if any), Summary & Scheduled Activities
                    dayCard.Item().Padding(9).Column(bodyCol =>
                    {
                        var dayImgBytes = PdfAssetHelper.ResolveRelativeImageBytes(_webRootPath, day.ImageUrl);
                        if (dayImgBytes != null && dayImgBytes.Length > 0)
                        {
                            bodyCol.Item().PaddingBottom(6).MaxHeight(110).Border(0.5f).BorderColor(BorderColor).AlignLeft().Image(dayImgBytes).FitArea();
                        }

                        if (!string.IsNullOrWhiteSpace(day.Summary))
                        {
                            bodyCol.Item().PaddingBottom(day.Activities.Count > 0 ? 6 : 0).Text(day.Summary).FontSize(8.2f).LineHeight(1.3f).FontColor("#334155");
                        }

                        var activities = day.Activities.OrderBy(a => a.SortOrder).ToList();
                        for (var i = 0; i < activities.Count; i++)
                        {
                            var act = activities[i];
                            var padBottom = i < activities.Count - 1 ? 5f : 0f;

                            bodyCol.Item().PaddingBottom(padBottom).Row(actRow =>
                            {
                                var timeOrCat = !string.IsNullOrWhiteSpace(act.TimeSlot)
                                    ? act.TimeSlot!
                                    : act.Category.ToUpperInvariant();

                                actRow.ConstantItem(72).Text(timeOrCat).SemiBold().FontSize(7.5f).FontColor(PrimaryColor);
                                actRow.ConstantItem(56).Text(act.Category.ToUpperInvariant()).Bold().FontSize(7f).FontColor(MutedText);
                                actRow.RelativeItem().Column(actCol =>
                                {
                                    actCol.Item().Text(t =>
                                    {
                                        t.Span(act.Title).SemiBold().FontSize(8.5f).FontColor(DarkText);
                                        if (!string.IsNullOrWhiteSpace(act.Location))
                                        {
                                            t.Span($"  ({act.Location})").FontSize(7.8f).FontColor(MutedText);
                                        }
                                        if (!act.IsIncluded)
                                        {
                                            t.Span("  [Optional]").FontSize(7.5f).FontColor(RoseColor);
                                        }
                                    });

                                    if (!string.IsNullOrWhiteSpace(act.RefDetails))
                                    {
                                        actCol.Item().PaddingTop(1).Text($"Ref: {act.RefDetails}").FontSize(7.5f).FontColor("#475569");
                                    }

                                    if (!string.IsNullOrWhiteSpace(act.Description))
                                    {
                                        actCol.Item().PaddingTop(1).Text(act.Description).FontSize(7.8f).LineHeight(1.25f).FontColor("#475569");
                                    }
                                });
                            });
                        }

                        if (string.IsNullOrWhiteSpace(day.Summary) && activities.Count == 0)
                        {
                            bodyCol.Item().Text("Leisure day / Custom arrangement.").Italic().FontSize(8f).FontColor(MutedText);
                        }
                    });
                });
            }
        });
    }

    private void ComposePricingBox(IContainer container)
    {
        var curr = string.IsNullOrWhiteSpace(_itinerary.Currency) ? "BHD" : _itinerary.Currency;
        container.AlignRight().Width(260).Border(0.75f).BorderColor("#ddd6fe").Table(table =>
        {
            table.ColumnsDefinition(cols =>
            {
                cols.RelativeColumn();
                cols.RelativeColumn();
            });

            if (_itinerary.PricePerPerson.HasValue)
            {
                table.Cell().BorderBottom(0.5f).BorderColor("#e2e8f0").PaddingVertical(6).PaddingHorizontal(8).Text("Price Per Person").FontSize(8.5f).FontColor("#334155");
                table.Cell().BorderBottom(0.5f).BorderColor("#e2e8f0").PaddingVertical(6).PaddingHorizontal(8).AlignRight().Text($"{_itinerary.PricePerPerson.Value:0.000} {curr}").SemiBold().FontSize(8.5f).FontColor(DarkText);
            }

            if (_itinerary.TotalEstimatedPrice.HasValue)
            {
                table.Cell().Background(PrimaryColor).PaddingVertical(7).PaddingHorizontal(8).Text("Total Package Price").Bold().FontSize(9.5f).FontColor(Colors.White);
                table.Cell().Background(PrimaryColor).PaddingVertical(7).PaddingHorizontal(8).AlignRight().Text($"{_itinerary.TotalEstimatedPrice.Value:0.000} {curr}").Bold().FontSize(9.5f).FontColor(Colors.White);
            }
        });
    }

    private void ComposeInclusionsExclusions(IContainer container)
    {
        container.Row(row =>
        {
            if (!string.IsNullOrWhiteSpace(_itinerary.InclusionsText))
            {
                row.RelativeItem().Border(0.75f).BorderColor("#a7f3d0").Background("#f0fdf4").Padding(9).Column(inc =>
                {
                    inc.Item().Text("PACKAGE INCLUSIONS").Bold().FontSize(8f).FontColor(EmeraldColor);
                    foreach (var line in SplitLines(_itinerary.InclusionsText))
                    {
                        inc.Item().PaddingTop(2).Text($"✓  {line}").FontSize(8f).FontColor("#14532d");
                    }
                });
            }

            if (!string.IsNullOrWhiteSpace(_itinerary.InclusionsText) && !string.IsNullOrWhiteSpace(_itinerary.ExclusionsText))
            {
                row.ConstantItem(10);
            }

            if (!string.IsNullOrWhiteSpace(_itinerary.ExclusionsText))
            {
                row.RelativeItem().Border(0.75f).BorderColor("#fecdd3").Background("#fff1f2").Padding(9).Column(exc =>
                {
                    exc.Item().Text("PACKAGE EXCLUSIONS").Bold().FontSize(8f).FontColor(RoseColor);
                    foreach (var line in SplitLines(_itinerary.ExclusionsText))
                    {
                        exc.Item().PaddingTop(2).Text($"✕  {line}").FontSize(8f).FontColor("#881337");
                    }
                });
            }
        });
    }

    private void ComposeTerms(IContainer container)
    {
        container.Border(0.75f).BorderColor(BorderColor).Background("#f8fafc").Padding(9).Column(col =>
        {
            col.Item().Text("TERMS & IMPORTANT NOTES").Bold().FontSize(8f).FontColor(DarkText);
            foreach (var line in SplitLines(_itinerary.TermsText))
            {
                col.Item().PaddingTop(2).Text($"•  {line}").FontSize(7.8f).LineHeight(1.25f).FontColor("#475569");
            }
        });
    }

    private void ComposeFooter(IContainer container)
    {
        container.Row(row =>
        {
            row.RelativeItem().Text($"{_itinerary.DocumentNumber} • Prepared by {CompanyName}").FontSize(7.5f).FontColor("#94a3b8");
            row.RelativeItem().AlignRight().Text(x =>
            {
                x.Span("Page ").FontSize(7.5f).FontColor("#94a3b8");
                x.CurrentPageNumber().FontSize(7.5f).FontColor("#94a3b8");
                x.Span(" of ").FontSize(7.5f).FontColor("#94a3b8");
                x.TotalPages().FontSize(7.5f).FontColor("#94a3b8");
            });
        });
    }

    private static IEnumerable<string> SplitLines(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return Array.Empty<string>();
        return raw.Replace("\r\n", "\n", StringComparison.Ordinal)
            .Replace('\r', '\n')
            .Split('\n', StringSplitOptions.RemoveEmptyEntries)
            .Select(l => l.Trim().TrimStart('-', '•', '*', '✓', '✕').Trim())
            .Where(l => !string.IsNullOrWhiteSpace(l));
    }
}
