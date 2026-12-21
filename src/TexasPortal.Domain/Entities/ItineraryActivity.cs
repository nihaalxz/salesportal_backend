namespace TexasPortal.Domain.Entities;

public class ItineraryActivity
{
    public long Id { get; set; }
    public long ItineraryDayId { get; set; }
    public int SortOrder { get; set; }
    public string? TimeSlot { get; set; }
    public string Category { get; set; } = "Tour"; // Flight | Hotel | Transfer | Tour | Meal | Visa | FreeTime | Note
    public string Title { get; set; } = null!;
    public string? Description { get; set; }
    public string? Location { get; set; }
    public string? RefDetails { get; set; }
    public bool IsIncluded { get; set; } = true;

    // Navigation properties
    public ItineraryDay ItineraryDay { get; set; } = null!;
}
