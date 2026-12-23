using System;
using System.Collections.Generic;

namespace TexasVisaChecker.Contracts;

public static class LiveLookupOutcomes
{
    public const string Success = "Success";
    public const string MissingApplicantData = "MissingApplicantData";
    public const string InvalidApplicationReference = "InvalidApplicationReference";
    public const string NoMatchingRecord = "NoMatchingRecord";
    public const string VerificationRequired = "VerificationRequired";
    public const string AuthenticationRequired = "AuthenticationRequired";
    public const string WebsiteUnavailable = "WebsiteUnavailable";
    public const string WebsiteLayoutChanged = "WebsiteLayoutChanged";
    public const string RateLimited = "RateLimited";
    public const string Timeout = "Timeout";
    public const string UnrecognizedResponse = "UnrecognizedResponse";
    public const string IdentityMismatch = "IdentityMismatch";
}

public sealed record VisaCheckProgressEvent(
    string Step,
    string Status,
    DateTime TimestampUtc
);

public sealed record VisaCheckResponse(
    bool Success,
    string LookupOutcome,
    string? GovernmentStatus,
    string? GovernmentStatusText,
    string Source,
    DateTime CheckedAtUtc,
    long ProcessingDurationMs,
    bool VerificationRequired,
    bool IdentityMatched,
    string? ErrorCode,
    string UserFriendlyMessage,
    string? OfficialEnquiryUrl = null,
    IReadOnlyList<VisaCheckProgressEvent>? ExecutedSteps = null
);
