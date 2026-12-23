using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using TexasPortal.Contracts.Sales.Visas;

namespace TexasPortal.Application.Sales.Visas;

public static class BahrainTimeHelper
{
    private static readonly TimeZoneInfo BahrainTz = ResolveBahrainTimeZone();

    private static TimeZoneInfo ResolveBahrainTimeZone()
    {
        try
        {
            return TimeZoneInfo.FindSystemTimeZoneById("Asia/Bahrain");
        }
        catch
        {
            try
            {
                return TimeZoneInfo.FindSystemTimeZoneById("Arab Standard Time");
            }
            catch
            {
                return TimeZoneInfo.CreateCustomTimeZone("Asia/Bahrain", TimeSpan.FromHours(3), "Bahrain Standard Time", "Bahrain Standard Time");
            }
        }
    }

    public static DateTime ToBahrainTime(DateTime utcDateTime)
    {
        var utc = DateTime.SpecifyKind(utcDateTime, DateTimeKind.Utc);
        return TimeZoneInfo.ConvertTimeFromUtc(utc, BahrainTz);
    }

    public static DateTime TodayDateBahrain(DateTime? nowUtc = null)
    {
        var effectiveUtc = nowUtc ?? DateTime.UtcNow;
        return ToBahrainTime(effectiveUtc).Date;
    }

    public static int PendingCalendarDaysBahrain(DateTime createdAtUtc, DateTime? nowUtc = null)
    {
        var createdDate = ToBahrainTime(createdAtUtc).Date;
        var todayDate = TodayDateBahrain(nowUtc);
        return Math.Max(0, (todayDate - createdDate).Days);
    }
}

public static partial class VisaAssistantRedactorAndValidator
{
    [GeneratedRegex(@"[a-zA-Z0-9._%+\-]+@[a-zA-Z0-9.\-]+\.[a-zA-Z]{2,}", RegexOptions.Compiled)]
    private static partial Regex EmailRegex();

    [GeneratedRegex(@"(?i)(passport(?:\s*(?:no|number|num|#))?\s*[:=\-]?\s*)([A-Z0-9]{5,15})", RegexOptions.Compiled)]
    private static partial Regex LabeledPassportRegex();

    [GeneratedRegex(@"\b[A-Z]{1,2}\d{6,9}\b", RegexOptions.Compiled)]
    private static partial Regex StandalonePassportRegex();

    [GeneratedRegex(@"(?i)\b(bearer\s+|api[_-]?key\s*[:=]\s*|password\s*[:=]\s*|x-sales-key\s*[:=]?\s*)([^\s,;""']+)", RegexOptions.Compiled)]
    private static partial Regex SecretRegex();

    public static string RedactSensitiveText(string? input)
    {
        if (string.IsNullOrWhiteSpace(input)) return string.Empty;

        var s = input.Trim();
        s = SecretRegex().Replace(s, "$1[REDACTED]");
        s = EmailRegex().Replace(s, "[REDACTED_EMAIL]");
        s = LabeledPassportRegex().Replace(s, "$1[REDACTED_PASSPORT]");
        s = StandalonePassportRegex().Replace(s, "[REDACTED_PASSPORT]");
        return s;
    }

    public static string MaskPassport(string? passportNo)
    {
        if (string.IsNullOrWhiteSpace(passportNo)) return "Not on file";
        var trimmed = passportNo.Trim();
        if (trimmed.Length <= 4) return new string('*', trimmed.Length);
        return $"{new string('*', trimmed.Length - 4)}{trimmed[^4..]}";
    }

    public static string ToFreshnessLabel(string? freshnessCategory) => freshnessCategory switch
    {
        "Verified" => "Verified",
        "Stale" => "Outdated (>24h old)",
        "AwaitingOperatorConfirmation" => "Awaiting Operator Confirmation",
        "TemporarilyUnavailable" => "Temporarily Unavailable",
        _ => "Unknown"
    };

    public static (string SafeText, IReadOnlyList<string> Notices) ValidateModelResponse(
        string? rawModelAnswer,
        IReadOnlyList<VisaAssistantCardDto> verifiedCards,
        string deterministicFallback)
    {
        var notices = new List<string>();
        if (string.IsNullOrWhiteSpace(rawModelAnswer))
        {
            return (deterministicFallback, notices);
        }

        var sanitized = RedactSensitiveText(rawModelAnswer);

        // Guard against claiming live government portal scraping occurred
        if (sanitized.Contains("checked the government website", StringComparison.OrdinalIgnoreCase) ||
            sanitized.Contains("live government check completed", StringComparison.OrdinalIgnoreCase) ||
            sanitized.Contains("checked bahrain portal now", StringComparison.OrdinalIgnoreCase))
        {
            notices.Add("Model output claimed a live external website check; replaced with verified stored status summary.");
            return (deterministicFallback, notices);
        }

        if (verifiedCards.Count > 0)
        {
            bool anyApproved = verifiedCards.Any(c =>
                !string.Equals(c.StatusFreshness, "AwaitingOperatorConfirmation", StringComparison.OrdinalIgnoreCase) &&
                !string.Equals(c.ProcessingStatus.Replace("_", " "), "reject pending", StringComparison.OrdinalIgnoreCase) &&
                (string.Equals(c.ProcessingStatus, "approved", StringComparison.OrdinalIgnoreCase) ||
                 (string.Equals(c.StatusFreshness, "Verified", StringComparison.OrdinalIgnoreCase) &&
                  string.Equals(c.GovernmentStatus, "approved", StringComparison.OrdinalIgnoreCase))));

            bool anyRejected = verifiedCards.Any(c =>
                !string.Equals(c.StatusFreshness, "AwaitingOperatorConfirmation", StringComparison.OrdinalIgnoreCase) &&
                !string.Equals(c.ProcessingStatus.Replace("_", " "), "reject pending", StringComparison.OrdinalIgnoreCase) &&
                (string.Equals(c.ProcessingStatus, "rejected", StringComparison.OrdinalIgnoreCase) ||
                 (string.Equals(c.StatusFreshness, "Verified", StringComparison.OrdinalIgnoreCase) &&
                  string.Equals(c.GovernmentStatus, "rejected", StringComparison.OrdinalIgnoreCase))));

            bool anySubmitted = anyApproved || anyRejected || verifiedCards.Any(c =>
                !string.IsNullOrWhiteSpace(c.GovernmentApplicationNumber) ||
                c.ProcessingStatus.Replace("_", " ").Equals("operator work complete", StringComparison.OrdinalIgnoreCase) ||
                c.ProcessingStatus.Replace("_", " ").Equals("govt portal processing", StringComparison.OrdinalIgnoreCase) ||
                (string.Equals(c.StatusFreshness, "Verified", StringComparison.OrdinalIgnoreCase) &&
                 !string.Equals(c.GovernmentStatus, "Unknown", StringComparison.OrdinalIgnoreCase)));

            if (!anyApproved && (
                sanitized.Contains("has been approved", StringComparison.OrdinalIgnoreCase) ||
                sanitized.Contains("visa is approved", StringComparison.OrdinalIgnoreCase)))
            {
                notices.Add("Prevented unverified approval claim from model response.");
                return (deterministicFallback, notices);
            }

            if (!anyRejected && (
                sanitized.Contains("has been rejected", StringComparison.OrdinalIgnoreCase) ||
                sanitized.Contains("was rejected", StringComparison.OrdinalIgnoreCase)))
            {
                notices.Add("Prevented unverified rejection claim from model response.");
                return (deterministicFallback, notices);
            }

            if (!anySubmitted && (
                sanitized.Contains("has been submitted to the government", StringComparison.OrdinalIgnoreCase) ||
                sanitized.Contains("submitted to immigration", StringComparison.OrdinalIgnoreCase)))
            {
                notices.Add("Prevented unverified submission claim from model response.");
                return (deterministicFallback, notices);
            }
        }

        return (sanitized, notices);
    }
}
