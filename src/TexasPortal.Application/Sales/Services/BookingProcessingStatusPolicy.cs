using System;

namespace TexasPortal.Application.Sales.Services;

public static class BookingProcessingStatusPolicy
{
    public static string? ResolveUpdatedProcessingStatus(
        string? currentStatus,
        bool shouldUpdateProcessingStatus,
        string directStatus,
        bool targetClosed,
        string? targetProcessingStatus)
    {
        if (shouldUpdateProcessingStatus)
        {
            return directStatus;
        }

        if (targetClosed && !string.IsNullOrWhiteSpace(targetProcessingStatus) && !IsTerminalProcessingStatus(currentStatus))
        {
            return targetProcessingStatus.Trim().ToLowerInvariant();
        }

        return null;
    }

    public static bool IsDealCancelledStatus(string? existingStatus)
    {
        var norm = (existingStatus ?? string.Empty).Trim().ToLowerInvariant().Replace("_", " ");
        return norm == "deal cancelled";
    }

    public static bool IsTerminalProcessingStatus(string? existingStatus)
    {
        var norm = (existingStatus ?? string.Empty).Trim().ToLowerInvariant().Replace("_", " ");
        return norm is "approved" or "completed" or "success" or "rejected" or "deal cancelled" or "reject pending";
    }
}
