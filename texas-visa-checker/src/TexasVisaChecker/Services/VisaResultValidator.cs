using System;
using System.Collections.Generic;
using TexasVisaChecker.Contracts;

namespace TexasVisaChecker.Services;

public static class VisaResultValidator
{
    public static VisaCheckResponse Validate(
        VisaCheckRequest request,
        ParsedVisaPortalResult parsed,
        string sourceUrl,
        long elapsedMs,
        IReadOnlyList<VisaCheckProgressEvent> steps)
    {
        var checkedAtUtc = DateTime.UtcNow;

        if (parsed.LookupOutcome != LiveLookupOutcomes.Success)
        {
            return new VisaCheckResponse(
                Success: false,
                LookupOutcome: parsed.LookupOutcome,
                GovernmentStatus: null,
                GovernmentStatusText: parsed.RawStatusText,
                Source: sourceUrl,
                CheckedAtUtc: checkedAtUtc,
                ProcessingDurationMs: elapsedMs,
                VerificationRequired: parsed.VerificationRequired,
                IdentityMatched: false,
                ErrorCode: parsed.ErrorCode,
                UserFriendlyMessage: parsed.UserFriendlyMessage,
                OfficialEnquiryUrl: sourceUrl,
                ExecutedSteps: steps
            );
        }

        // Identity verification: if response shows a different application reference, reject as IdentityMismatch
        if (!string.IsNullOrWhiteSpace(parsed.ExtractedApplicationNo) &&
            !string.Equals(parsed.ExtractedApplicationNo.Trim(), request.GovernmentApplicationNo.Trim(), StringComparison.OrdinalIgnoreCase))
        {
            return new VisaCheckResponse(
                Success: false,
                LookupOutcome: LiveLookupOutcomes.IdentityMismatch,
                GovernmentStatus: null,
                GovernmentStatusText: null,
                Source: sourceUrl,
                CheckedAtUtc: checkedAtUtc,
                ProcessingDurationMs: elapsedMs,
                VerificationRequired: false,
                IdentityMatched: false,
                ErrorCode: "IDENTITY_MISMATCH",
                UserFriendlyMessage: "Returned portal application number did not match the requested applicant reference.",
                OfficialEnquiryUrl: sourceUrl,
                ExecutedSteps: steps
            );
        }

        // Never infer approval without explicit mapped status
        if (string.IsNullOrWhiteSpace(parsed.ExtractedStatus))
        {
            return new VisaCheckResponse(
                Success: false,
                LookupOutcome: LiveLookupOutcomes.UnrecognizedResponse,
                GovernmentStatus: null,
                GovernmentStatusText: parsed.RawStatusText,
                Source: sourceUrl,
                CheckedAtUtc: checkedAtUtc,
                ProcessingDurationMs: elapsedMs,
                VerificationRequired: false,
                IdentityMatched: true,
                ErrorCode: "UNMAPPED_STATUS",
                UserFriendlyMessage: "No explicit official visa status was found in the response.",
                OfficialEnquiryUrl: sourceUrl,
                ExecutedSteps: steps
            );
        }

        return new VisaCheckResponse(
            Success: true,
            LookupOutcome: LiveLookupOutcomes.Success,
            GovernmentStatus: parsed.ExtractedStatus,
            GovernmentStatusText: parsed.RawStatusText,
            Source: sourceUrl,
            CheckedAtUtc: checkedAtUtc,
            ProcessingDurationMs: elapsedMs,
            VerificationRequired: false,
            IdentityMatched: true,
            ErrorCode: null,
            UserFriendlyMessage: parsed.UserFriendlyMessage,
            OfficialEnquiryUrl: sourceUrl,
            ExecutedSteps: steps
        );
    }
}
