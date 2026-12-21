using System;
using System.Collections.Generic;
using TexasPortal.Domain.Common;

namespace TexasPortal.Domain.Entities;

public class Itinerary : IUserOwned
{
    public long Id { get; set; }
    public string DocumentNumber { get; set; } = null!;
    public long UserId { get; set; }
    long? IUserOwned.UserId => UserId;

    public long? HeadId { get; set; }
    public long? AgentId { get; set; }
    public long? LeadId { get; set; }
    public long? QuotationId { get; set; }

    public string ClientType { get; set; } = "prospect"; // prospect | customer | agent
    public string ClientName { get; set; } = null!;
    public string? ClientContact { get; set; }
    public string? ClientEmail { get; set; }

    public string Title { get; set; } = null!;
    public string? Destinations { get; set; }
    public string? BannerImageUrl { get; set; }
    public DateTime? StartDate { get; set; }
    public DateTime? EndDate { get; set; }
    public int DurationDays { get; set; } = 1;
    public int Nights { get; set; }
    public int AdultsCount { get; set; } = 1;
    public int ChildrenCount { get; set; }

    public string? TravelType { get; set; }
    public string? HotelCategory { get; set; }
    public string Currency { get; set; } = "BHD";
    public decimal? PricePerPerson { get; set; }
    public decimal? TotalEstimatedPrice { get; set; }
    public bool ShowPricesInPdf { get; set; } = true;

    public string? InclusionsText { get; set; }
    public string? ExclusionsText { get; set; }
    public string? TermsText { get; set; }
    public string? InternalNotes { get; set; }

    public string Status { get; set; } = "Draft"; // Draft | Shared | Accepted | Archived
    public bool IsTemplate { get; set; }
    public string? TemplateName { get; set; }

    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public DateTime? UpdatedAt { get; set; }
    public DateTime? DeletedAt { get; set; }

    // Navigation properties
    public User User { get; set; } = null!;
    public Head? Head { get; set; }
    public ICollection<ItineraryDay> Days { get; set; } = new List<ItineraryDay>();
}
