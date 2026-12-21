using System;
using System.Collections.Generic;

namespace TexasPortal.Contracts.Sales.Itineraries;

public sealed record ItineraryActivityDto(
    long Id,
    int SortOrder,
    string? TimeSlot,
    string Category,
    string Title,
    string? Description,
    string? Location,
    string? RefDetails,
    bool IsIncluded
);

public sealed record ItineraryDayDto(
    long Id,
    int DayNumber,
    DateTime? Date,
    string Title,
    string? City,
    string? Summary,
    string? AccommodationName,
    string? RoomType,
    string? MealPlan,
    string? TransportSummary,
    string? ImageUrl,
    int SortOrder,
    List<ItineraryActivityDto> Activities
);

public sealed record ItinerarySummaryResponse(
    long Id,
    string DocumentNumber,
    long UserId,
    string SalesmanName,
    long? HeadId,
    long? AgentId,
    long? LeadId,
    long? QuotationId,
    string ClientType,
    string ClientName,
    string? ClientContact,
    string? ClientEmail,
    string Title,
    string? Destinations,
    string? BannerImageUrl,
    DateTime? StartDate,
    DateTime? EndDate,
    int DurationDays,
    int Nights,
    int AdultsCount,
    int ChildrenCount,
    string? TravelType,
    string? HotelCategory,
    string Currency,
    decimal? TotalEstimatedPrice,
    string Status,
    bool IsTemplate,
    string? TemplateName,
    int DaysCount,
    DateTime CreatedAt,
    DateTime? UpdatedAt
);

public sealed record ItineraryDetailResponse(
    long Id,
    string DocumentNumber,
    long UserId,
    string SalesmanName,
    long? HeadId,
    long? AgentId,
    long? LeadId,
    long? QuotationId,
    string ClientType,
    string ClientName,
    string? ClientContact,
    string? ClientEmail,
    string Title,
    string? Destinations,
    string? BannerImageUrl,
    DateTime? StartDate,
    DateTime? EndDate,
    int DurationDays,
    int Nights,
    int AdultsCount,
    int ChildrenCount,
    string? TravelType,
    string? HotelCategory,
    string Currency,
    decimal? PricePerPerson,
    decimal? TotalEstimatedPrice,
    bool ShowPricesInPdf,
    string? InclusionsText,
    string? ExclusionsText,
    string? TermsText,
    string? InternalNotes,
    string Status,
    bool IsTemplate,
    string? TemplateName,
    DateTime CreatedAt,
    DateTime? UpdatedAt,
    List<ItineraryDayDto> Days
);

public sealed record UpsertItineraryActivityRequest(
    int SortOrder,
    string? TimeSlot,
    string Category,
    string Title,
    string? Description,
    string? Location,
    string? RefDetails,
    bool IsIncluded = true
);

public sealed record UpsertItineraryDayRequest(
    int DayNumber,
    DateTime? Date,
    string Title,
    string? City,
    string? Summary,
    string? AccommodationName,
    string? RoomType,
    string? MealPlan,
    string? TransportSummary,
    string? ImageUrl,
    int SortOrder,
    List<UpsertItineraryActivityRequest> Activities
);

public sealed record UpsertItineraryRequest(
    string ClientType,
    long? HeadId,
    long? AgentId,
    long? LeadId,
    long? QuotationId,
    string ClientName,
    string? ClientContact,
    string? ClientEmail,
    string Title,
    string? Destinations,
    string? BannerImageUrl,
    DateTime? StartDate,
    DateTime? EndDate,
    int DurationDays,
    int Nights,
    int AdultsCount,
    int ChildrenCount,
    string? TravelType,
    string? HotelCategory,
    string? Currency,
    decimal? PricePerPerson,
    decimal? TotalEstimatedPrice,
    bool ShowPricesInPdf,
    string? InclusionsText,
    string? ExclusionsText,
    string? TermsText,
    string? InternalNotes,
    string? Status,
    bool IsTemplate,
    string? TemplateName,
    List<UpsertItineraryDayRequest> Days
);

public sealed record DuplicateItineraryRequest(
    bool AsTemplate = false,
    string? TemplateName = null,
    string? Title = null,
    string? ClientType = null,
    long? HeadId = null,
    long? AgentId = null,
    long? LeadId = null,
    string? ClientName = null,
    string? ClientContact = null,
    string? ClientEmail = null
);

public sealed record UpdateItineraryStatusRequest(string Status);
