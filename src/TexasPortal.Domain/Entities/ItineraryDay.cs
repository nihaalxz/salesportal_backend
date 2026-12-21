using System;
using System.Collections.Generic;

namespace TexasPortal.Domain.Entities;

public class ItineraryDay
{
    public long Id { get; set; }
    public long ItineraryId { get; set; }
    public int DayNumber { get; set; }
    public DateTime? Date { get; set; }
    public string Title { get; set; } = null!;
    public string? City { get; set; }
    public string? Summary { get; set; }
    public string? AccommodationName { get; set; }
    public string? RoomType { get; set; }
    public string? MealPlan { get; set; }
    public string? TransportSummary { get; set; }
    public string? ImageUrl { get; set; }
    public int SortOrder { get; set; }

    // Navigation properties
    public Itinerary Itinerary { get; set; } = null!;
    public ICollection<ItineraryActivity> Activities { get; set; } = new List<ItineraryActivity>();
}
