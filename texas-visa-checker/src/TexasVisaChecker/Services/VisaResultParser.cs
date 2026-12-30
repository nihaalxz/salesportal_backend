using System;
using System.Collections.Generic;
using System.Net;
using System.Text.RegularExpressions;
using TexasVisaChecker.Contracts;

namespace TexasVisaChecker.Services;

public sealed record ParsedVisaPortalResult(
    string LookupOutcome,
    string? ExtractedStatus,
    string? RawStatusText,
    string? ExtractedApplicationNo,
    string? ErrorCode,
    string UserFriendlyMessage,
    bool VerificationRequired
);

public static partial class VisaResultParser
{
    [GeneratedRegex(@"<script[\s\S]*?</script>|<style[\s\S]*?</style>", RegexOptions.IgnoreCase | RegexOptions.Compiled)]
    private static partial Regex ScriptAndStyleRegex();

    [GeneratedRegex(@"<[^>]+>", RegexOptions.Compiled)]
    private static partial Regex HtmlTagRegex();

    [GeneratedRegex(@"\s+", RegexOptions.Compiled)]
    private static partial Regex WhitespaceRegex();

    [GeneratedRegex(@"\b[A-Z]{1,2}\d{6,9}\b", RegexOptions.Compiled)]
    private static partial Regex PassportLikeRegex();

    [GeneratedRegex(@"(?i)(?:application\s*(?:ref(?:erence)?\s*(?:no|number)?|no|number|#)|app\.?\s*no\.?|reference\s*(?:no|number))\s*[:#\-]?\s*(\d{5,12})", RegexOptions.Compiled)]
    private static partial Regex ApplicationNoRegex();

    [GeneratedRegex(@"(?i)(?:(?:visa|application|current|permit|e-?visa)\s*status|status|outcome)\s*[:\-]\s*([A-Za-z\u0600-\u06FF][A-Za-z0-9\u0600-\u06FF \-/]{1,80})", RegexOptions.Compiled)]
    private static partial Regex ExplicitStatusRegex();

    [GeneratedRegex(@"(?is)<tr[^>]*>\s*<t[hd][^>]*>(.*?)</t[hd]>\s*<t[hd][^>]*>(.*?)</t[hd]>", RegexOptions.Compiled)]
    private static partial Regex TableRowPairRegex();

    [GeneratedRegex(@"(?is)<label[^>]*>(.*?)</label>\s*(?:</div\s*>\s*<div[^>]*>|<(?:span|div|p|strong|b)[^>]*>)(.*?)</(?:span|div|p|strong|b)>", RegexOptions.Compiled)]
    private static partial Regex LabelValuePairRegex();

    public static ParsedVisaPortalResult ParseHtml(string? html, int httpStatusCode = 200)
    {
        if (httpStatusCode == 429)
        {
            return new ParsedVisaPortalResult(
                LiveLookupOutcomes.RateLimited, null, null, null, "HTTP_429",
                "The Bahrain eVisa portal is rate-limiting requests right now. Please try again later.", false);
        }

        if (httpStatusCode >= 500 || string.IsNullOrWhiteSpace(html))
        {
            return new ParsedVisaPortalResult(
                LiveLookupOutcomes.WebsiteUnavailable, null, null, null, $"HTTP_{httpStatusCode}",
                "The Bahrain eVisa website returned an unavailable response.", false);
        }

        var rawLower = html.ToLowerInvariant();
        var visibleText = ExtractVisibleText(html);
        var visibleLower = visibleText.ToLowerInvariant();

        // 1. WAF / Cloudflare / Captcha verification detection
        if (visibleLower.Contains("the requested url was rejected") ||
            visibleLower.Contains("verify you are human") ||
            rawLower.Contains("cf-challenge") ||
            rawLower.Contains("challenges.cloudflare.com/turnstile") ||
            rawLower.Contains("g-recaptcha") ||
            rawLower.Contains("h-captcha") ||
            visibleLower.Contains("enter captcha") ||
            visibleLower.Contains("security check"))
        {
            return new ParsedVisaPortalResult(
                LiveLookupOutcomes.VerificationRequired, null, null, null, "VERIFICATION_REQUIRED",
                "The Bahrain eVisa website requires interactive human verification or WAF clearance. Please complete the check in your browser.",
                true);
        }

        // 2. Authentication / Session expiration / Duplicate tab block
        if (visibleLower.Contains("session expired") ||
            visibleLower.Contains("session timed out") ||
            visibleLower.Contains("duplicate window") ||
            visibleLower.Contains("unauthorized access"))
        {
            return new ParsedVisaPortalResult(
                LiveLookupOutcomes.AuthenticationRequired, null, null, null, "SESSION_REQUIRED",
                "The Bahrain eVisa portal requires a fresh interactive session.", true);
        }

        // 3. Rate limiting in HTML body
        if (visibleLower.Contains("too many requests") || visibleLower.Contains("rate limit"))
        {
            return new ParsedVisaPortalResult(
                LiveLookupOutcomes.RateLimited, null, null, null, "RATE_LIMITED",
                "The Bahrain eVisa portal temporarily rate-limited enquiries.", false);
        }

        // 4. Client/Server validation / Invalid reference / No matching record
        if (visibleLower.Contains("invalid application number") ||
            visibleLower.Contains("application reference must be numeric") ||
            visibleLower.Contains("e14e2") || visibleLower.Contains("e14e1"))
        {
            return new ParsedVisaPortalResult(
                LiveLookupOutcomes.InvalidApplicationReference, null, null, null, "INVALID_APP_REF",
                "The Bahrain eVisa portal rejected the application reference format.", false);
        }

        if (visibleLower.Contains("no application found") ||
            visibleLower.Contains("no matching record") ||
            visibleLower.Contains("no records found") ||
            visibleLower.Contains("application not found") ||
            visibleLower.Contains("invalid passport or application") ||
            visibleLower.Contains("does not match any record") ||
            visibleLower.Contains("details entered do not match"))
        {
            return new ParsedVisaPortalResult(
                LiveLookupOutcomes.NoMatchingRecord, null, RedactText(visibleText, 180), null, "NO_MATCHING_RECORD",
                "The Bahrain eVisa portal reported no matching record for the supplied details.", false);
        }

        // 5. Extract Application Reference Number (supports text + nested table cells)
        string? extractedAppNo = null;
        if (TryExtractStructuredValue(html, "application no", "application number", "application reference", "reference no", "app no") is string cellAppNo)
        {
            var digits = Regex.Match(cellAppNo, @"\b(\d{5,12})\b");
            if (digits.Success) extractedAppNo = digits.Groups[1].Value;
        }
        if (string.IsNullOrWhiteSpace(extractedAppNo))
        {
            var appMatch = ApplicationNoRegex().Match(visibleText);
            if (appMatch.Success)
            {
                extractedAppNo = appMatch.Groups[1].Value;
            }
        }

        // 6. Extract explicit status (text regex, then nested table cells / Bootstrap label-value pairs)
        string? rawStatus = null;
        var explicitMatch = ExplicitStatusRegex().Match(visibleText);
        if (explicitMatch.Success)
        {
            rawStatus = explicitMatch.Groups[1].Value.Trim();
        }
        else if (TryExtractStructuredValue(html, "visa status", "application status", "current status", "permit status", "status", "outcome") is string structuredStatus)
        {
            rawStatus = structuredStatus;
        }

        // Bahrain NPRA eVisa returns this notice when an application is rejected
        if (visibleLower.Contains("your application cannot be completed at this time"))
        {
            return new ParsedVisaPortalResult(
                LiveLookupOutcomes.Success,
                "Rejected",
                "Your application cannot be completed at this time.",
                extractedAppNo,
                null,
                "Rejected: Bahrain eVisa portal reported 'Your application cannot be completed at this time.'",
                false);
        }

        // Bahrain NPRA eVisa returns this notice while an application is still under review
        if (visibleLower.Contains("this visa has not yet been approved") ||
            visibleLower.Contains("has not yet been approved"))
        {
            return new ParsedVisaPortalResult(
                LiveLookupOutcomes.Success,
                "Under Review",
                "This visa has not yet been approved.",
                extractedAppNo,
                null,
                "Under Review: Bahrain eVisa portal reported 'This visa has not yet been approved.'",
                false);
        }

        // Bahrain NPRA eVisa returns this notice after application approval when the issuance fee awaits payment
        if (visibleLower.Contains("this application requires payment") &&
            visibleLower.Contains("pay for application") &&
            !visibleLower.Contains("rejected") &&
            !visibleLower.Contains("refused") &&
            !visibleLower.Contains("not approved"))
        {
            return new ParsedVisaPortalResult(
                LiveLookupOutcomes.Success,
                "Approved",
                "This application requires payment. Please use the Pay for Application functionality to complete the payment.",
                extractedAppNo,
                null,
                "Approved (Payment Required): Bahrain eVisa portal reported 'This application requires payment. Please use the Pay for Application functionality to complete the payment.'",
                false);
        }

        // Bahrain NPRA eVisa final status notice: Visa is paid, issued, and ready to print
        if (visibleLower.Contains("please print your visa") &&
            !visibleLower.Contains("this application requires payment") &&
            !visibleLower.Contains("payment pending") &&
            !visibleLower.Contains("awaiting payment") &&
            !visibleLower.Contains("rejected") &&
            !visibleLower.Contains("refused") &&
            !visibleLower.Contains("not approved"))
        {
            return new ParsedVisaPortalResult(
                LiveLookupOutcomes.Success,
                "Printed",
                "Please print your Visa.",
                extractedAppNo,
                null,
                "Printed: Bahrain eVisa portal reported 'Please print your Visa.'",
                false);
        }

        // Bahrain NPRA eVisa returns this notice when an application needs correction
        if (visibleLower.Contains("sent back by npra for correction") ||
            visibleLower.Contains("correct the visa application") ||
            (visibleLower.Contains("npra") && visibleLower.Contains("for correction")))
        {
            return new ParsedVisaPortalResult(
                LiveLookupOutcomes.Success,
                "Needs Correction",
                "The application has been sent back by NPRA for correction. Please click here to correct the visa application.",
                extractedAppNo,
                null,
                "Needs Correction: Bahrain eVisa portal reported 'The application has been sent back by NPRA for correction. Please click here to correct the visa application.'",
                false);
        }

        // Check if portal only re-rendered empty enquiry form without result
        if (string.IsNullOrWhiteSpace(rawStatus) &&
            Regex.IsMatch(html, @"(?i)name\s*=\s*[""']inputForm[""']") &&
            Regex.IsMatch(html, @"(?i)name\s*=\s*[""']passportNumber[""']"))
        {
            return new ParsedVisaPortalResult(
                LiveLookupOutcomes.WebsiteLayoutChanged, null, null, extractedAppNo, "NO_RESULT_RENDERED",
                "Enquiry form remained on screen without rendering a recognized status result.", false);
        }

        // 7. Issued-visa card/certificate signal fallback when explicit issuance controls + Visa No/Expiry appear alongside matched app ref
        if (string.IsNullOrWhiteSpace(rawStatus) &&
            !string.IsNullOrWhiteSpace(extractedAppNo) &&
            HasExplicitIssuedCertificateMarkers(visibleLower))
        {
            rawStatus = "Printed";
        }

        if (string.IsNullOrWhiteSpace(rawStatus))
        {
            return new ParsedVisaPortalResult(
                LiveLookupOutcomes.UnrecognizedResponse,
                null,
                RedactText(visibleText, 200),
                extractedAppNo,
                "UNRECOGNIZED_STATUS",
                "Retrieved a portal response, but the visa status text could not be confidently recognized.",
                false);
        }

        var normalizedStatus = NormalizeOfficialStatus(rawStatus);
        if (normalizedStatus == null)
        {
            return new ParsedVisaPortalResult(
                LiveLookupOutcomes.UnrecognizedResponse,
                null,
                RedactText(rawStatus, 120),
                extractedAppNo,
                "UNMAPPED_STATUS_TEXT",
                $"Government portal returned unfamiliar status text: '{RedactText(rawStatus, 80)}'.",
                false);
        }

        return new ParsedVisaPortalResult(
            LiveLookupOutcomes.Success,
            normalizedStatus,
            RedactText(rawStatus, 120),
            extractedAppNo,
            null,
            $"Retrieved live Bahrain eVisa status: {normalizedStatus}.",
            false);
    }

    public static string? NormalizeOfficialStatus(string? rawStatus)
    {
        if (string.IsNullOrWhiteSpace(rawStatus)) return null;
        var lower = rawStatus.Trim().ToLowerInvariant();

        // Priority 1: Payment request / pending fee MUST NEVER be treated as approval
        if (lower.Contains("awaiting payment") || lower.Contains("payment pending") ||
            lower.Contains("fee pending") || lower.Contains("pay fee") ||
            lower.Contains("unpaid") || lower.Contains("payment due") ||
            lower.Contains("payment required") || lower.Contains("make payment") || lower.Contains("pay now"))
        {
            return "Awaiting Payment";
        }

        // Priority 2: Explicit rejection / refusal / non-approval
        if (lower.Contains("not approved") || lower.Contains("unsuccessful") ||
            lower.Contains("rejected") || lower.Contains("refused") || lower.Contains("declined") ||
            lower.Contains("your application cannot be completed at this time") ||
            lower.Contains("مرفوض"))
        {
            return "Rejected";
        }

        // Priority 3: Cancellation / Expiration
        if (lower.Contains("cancelled") || lower.Contains("canceled") || lower.Contains("withdrawn"))
        {
            return "Cancelled";
        }

        if (lower.Contains("expired"))
        {
            return "Expired";
        }

        // Priority 4: Additional documents
        if (lower.Contains("additional document") || lower.Contains("documents required") ||
            lower.Contains("missing document") || lower.Contains("upload document"))
        {
            return "Additional Documents Required";
        }

        // Priority 5a: Final Printed / Issued-ready-to-print status
        var hasNegativeValidity = Regex.IsMatch(lower, @"\b(?:not\s+valid|invalid|unissued|not\s+issued|not\s+(?:yet\s+(?:been\s+)?)?approved)\b");
        if (!hasNegativeValidity && (
            lower.Contains("please print your visa") ||
            Regex.IsMatch(lower, @"\bprinted\b") ||
            Regex.IsMatch(lower, @"\bready\s+(?:to|for)\s+(?:download|print)\b") ||
            Regex.IsMatch(lower, @"\bprintable\b")))
        {
            return "Printed";
        }

        // Priority 5b: Explicit Issued / Approved (word-boundary guarded so "invalid"/"not valid"/"not yet approved" never match)
        if (!hasNegativeValidity && (
            Regex.IsMatch(lower, @"\bapproved\b") ||
            Regex.IsMatch(lower, @"\b(?:visa|e-?visa|permit)\s+issued\b") ||
            Regex.IsMatch(lower, @"\bissued\b") ||
            Regex.IsMatch(lower, @"\bgranted\b") ||
            Regex.IsMatch(lower, @"^(?:valid|active)$") ||
            lower.Contains("تم إصدار") || lower.Contains("مقبول")))
        {
            return "Approved";
        }

        // Priority 5c: Sent back for correction by NPRA
        if (lower.Contains("sent back by npra for correction") ||
            lower.Contains("correct the visa application") ||
            lower.Contains("needs correction") ||
            (lower.Contains("npra") && lower.Contains("for correction")))
        {
            return "Needs Correction";
        }

        // Priority 6: Under Review / Under Processing
        if (lower.Contains("not yet been approved") || lower.Contains("not yet approved"))
        {
            return "Under Review";
        }

        if (lower.Contains("under process") || lower.Contains("in process") ||
            lower.Contains("under review") || lower.Contains("processing") ||
            lower.Contains("pending decision"))
        {
            return "Under Processing";
        }

        // Priority 7: Submitted / Pending
        if (lower.Contains("submitted") || lower.Contains("received") || lower.Contains("pending"))
        {
            return "Submitted / Pending";
        }

        return null;
    }

    private static bool HasExplicitIssuedCertificateMarkers(string visibleLower)
    {
        if (visibleLower.Contains("payment pending") || visibleLower.Contains("awaiting payment") ||
            visibleLower.Contains("pay fee") || visibleLower.Contains("rejected") ||
            visibleLower.Contains("refused") || visibleLower.Contains("expired") ||
            visibleLower.Contains("cancelled") || visibleLower.Contains("no matching"))
        {
            return false;
        }

        bool hasVisaNumberOrValidity = visibleLower.Contains("visa number") || visibleLower.Contains("visa no") || visibleLower.Contains("visa validity");
        bool hasPrintOrDownload = visibleLower.Contains("please print your visa") ||
                                  visibleLower.Contains("print visa") || visibleLower.Contains("print evisa") ||
                                  visibleLower.Contains("download visa") || visibleLower.Contains("evisa certificate");
        return hasVisaNumberOrValidity && hasPrintOrDownload;
    }

    private static string? TryExtractStructuredValue(string html, params string[] acceptedLabels)
    {
        foreach (Match m in TableRowPairRegex().Matches(html))
        {
            var label = CleanInnerCell(m.Groups[1].Value).TrimEnd(':').Trim().ToLowerInvariant();
            if (Array.Exists(acceptedLabels, l => label == l || label.StartsWith(l + " ", StringComparison.Ordinal)))
            {
                var value = CleanInnerCell(m.Groups[2].Value);
                if (!string.IsNullOrWhiteSpace(value)) return value;
            }
        }

        foreach (Match m in LabelValuePairRegex().Matches(html))
        {
            var label = CleanInnerCell(m.Groups[1].Value).TrimEnd(':').Trim().ToLowerInvariant();
            if (Array.Exists(acceptedLabels, l => label == l || label.StartsWith(l + " ", StringComparison.Ordinal)))
            {
                var value = CleanInnerCell(m.Groups[2].Value);
                if (!string.IsNullOrWhiteSpace(value)) return value;
            }
        }

        return null;
    }

    private static string CleanInnerCell(string fragment)
    {
        var noTags = HtmlTagRegex().Replace(fragment, " ");
        var decoded = WebUtility.HtmlDecode(noTags);
        return WhitespaceRegex().Replace(decoded, " ").Trim();
    }

    private static string ExtractVisibleText(string html)
    {
        var noScripts = ScriptAndStyleRegex().Replace(html, " ");
        var noTags = HtmlTagRegex().Replace(noScripts, " ");
        var decoded = WebUtility.HtmlDecode(noTags);
        return WhitespaceRegex().Replace(decoded, " ").Trim();
    }

    public static string RedactText(string? text, int maxLen = 200)
    {
        if (string.IsNullOrWhiteSpace(text)) return string.Empty;
        var cleaned = PassportLikeRegex().Replace(text.Trim(), "[REDACTED_PASSPORT]");
        return cleaned.Length <= maxLen ? cleaned : cleaned[..maxLen];
    }
}
