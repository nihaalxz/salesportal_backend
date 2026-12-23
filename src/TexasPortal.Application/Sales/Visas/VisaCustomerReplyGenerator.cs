using System;
using System.Collections.Generic;
using System.Linq;
using TexasPortal.Contracts.Sales.Visas;

namespace TexasPortal.Application.Sales.Visas;

public static class VisaCustomerReplyGenerator
{
    public static readonly IReadOnlyList<VisaReplyTemplateOptionDto> AllTemplates = new[]
    {
        new VisaReplyTemplateOptionDto("application_received", "Application received"),
        new VisaReplyTemplateOptionDto("awaiting_payment", "Awaiting payment"),
        new VisaReplyTemplateOptionDto("awaiting_documents", "Awaiting documents"),
        new VisaReplyTemplateOptionDto("submitted_to_government", "Submitted to government"),
        new VisaReplyTemplateOptionDto("under_processing", "Under processing"),
        new VisaReplyTemplateOptionDto("additional_documents_required", "Additional documents required"),
        new VisaReplyTemplateOptionDto("approved", "Approved"),
        new VisaReplyTemplateOptionDto("rejected", "Rejected"),
        new VisaReplyTemplateOptionDto("awaiting_operator_confirmation", "Awaiting operator confirmation"),
        new VisaReplyTemplateOptionDto("status_currently_unavailable", "Status currently unavailable")
    };

    public static VisaCustomerReplyResponse Generate(
        VisaConsolidatedStatusSummaryResponse summary,
        string? requestedTemplateKey = null)
    {
        var key = ResolveTemplateKey(summary, requestedTemplateKey);
        var supportedTemplates = GetSupportedTemplates(summary);
        var label = AllTemplates.FirstOrDefault(t => t.Key == key)?.Label ?? "Status currently unavailable";

        var applicantDisplay = string.IsNullOrWhiteSpace(summary.ApplicantName) ? "Valued Customer" : summary.ApplicantName.Trim();
        var destination = string.IsNullOrWhiteSpace(summary.DestinationCountry) ? "your destination" : summary.DestinationCountry.Trim();
        var visaPackage = string.IsNullOrWhiteSpace(summary.VisaType) ? "visa application" : summary.VisaType.Trim();
        var refCode = summary.ApplicationReference;

        var factsUsed = new List<string>
        {
            $"Reference: {refCode}",
            $"Applicant: {applicantDisplay}"
        };
        if (!string.IsNullOrWhiteSpace(summary.DestinationCountry))
            factsUsed.Add($"Destination: {summary.DestinationCountry}");
        if (!string.IsNullOrWhiteSpace(summary.VisaType))
            factsUsed.Add($"Visa Type: {summary.VisaType}");
        if (!string.IsNullOrWhiteSpace(summary.GovernmentApplicationNumber))
            factsUsed.Add($"Govt Application No: {summary.GovernmentApplicationNumber}");

        var govRefClause = !string.IsNullOrWhiteSpace(summary.GovernmentApplicationNumber)
            ? $" (Govt Ref: {summary.GovernmentApplicationNumber})"
            : string.Empty;

        string reply = key switch
        {
            "application_received" =>
                $"Dear {applicantDisplay},\nWe have received your {destination} {visaPackage} (Ref: {refCode}). Our team will review the application and share updates as soon as verification progresses.",

            "awaiting_payment" =>
                $"Dear {applicantDisplay},\nYour {destination} {visaPackage} (Ref: {refCode}) is currently awaiting payment confirmation ({summary.PaymentStatus}). Kindly complete the payment so we can proceed with processing.",

            "awaiting_documents" =>
                BuildDocumentsMessage(applicantDisplay, destination, visaPackage, refCode, summary.MissingDocuments, isAdditionalRequest: false),

            "submitted_to_government" =>
                $"Dear {applicantDisplay},\nYour {destination} {visaPackage} (Ref: {refCode}){govRefClause} has been submitted to the immigration authority. We will notify you once an official update is available.",

            "under_processing" =>
                $"Dear {applicantDisplay},\nYour {destination} {visaPackage} (Ref: {refCode}){govRefClause} is currently under processing. We will share the official outcome as soon as it is issued.",

            "additional_documents_required" =>
                BuildDocumentsMessage(applicantDisplay, destination, visaPackage, refCode, summary.MissingDocuments, isAdditionalRequest: true),

            "approved" =>
                !string.IsNullOrWhiteSpace(summary.AvailableApprovedVisaDocument)
                    ? $"Dear {applicantDisplay},\nGood news! Your {destination} {visaPackage} (Ref: {refCode}){govRefClause} has been approved, and the visa document is ready. Please let us know if you would like us to share a copy."
                    : (string.Equals(summary.ProcessingStatus?.Trim(), "printed", StringComparison.OrdinalIgnoreCase) ||
                       string.Equals(summary.GovernmentStatus?.Trim(), "printed", StringComparison.OrdinalIgnoreCase)
                        ? $"Dear {applicantDisplay},\nGood news! Your {destination} {visaPackage} (Ref: {refCode}){govRefClause} has been issued and is ready to print. We will share the official visa document shortly."
                        : $"Dear {applicantDisplay},\nGood news! Your {destination} {visaPackage} (Ref: {refCode}){govRefClause} has been approved. We will share the official visa document as soon as it is ready."),

            "rejected" =>
                !string.IsNullOrWhiteSpace(summary.RejectionReason)
                    ? $"Dear {applicantDisplay},\nPlease note that your {destination} {visaPackage} (Ref: {refCode}){govRefClause} was not approved. Reason noted: {summary.RejectionReason}. Please contact us if you would like to discuss the next steps."
                    : $"Dear {applicantDisplay},\nPlease note that your {destination} {visaPackage} (Ref: {refCode}){govRefClause} was not approved. Please contact us if you would like to discuss the next steps.",

            "awaiting_operator_confirmation" =>
                $"Dear {applicantDisplay},\nAn update was detected for your {destination} {visaPackage} (Ref: {refCode}){govRefClause} and is currently awaiting final operator verification. We will confirm the official status shortly.",

            _ =>
                $"Dear {applicantDisplay},\nWe are currently unable to retrieve the live status for your {destination} {visaPackage} (Ref: {refCode}) (current recorded state: {summary.ProcessingStatus}). We will update you once the latest information is verified."
        };

        return new VisaCustomerReplyResponse(
            ApplicationId: summary.ApplicationId,
            ApplicationReference: refCode,
            TemplateKey: key,
            TemplateLabel: label,
            StatusFreshness: summary.StatusFreshness,
            ReplyText: reply,
            VerifiedFactsUsed: factsUsed,
            AvailableTemplates: supportedTemplates
        );
    }

    public static IReadOnlyList<VisaReplyTemplateOptionDto> GetSupportedTemplates(
        VisaConsolidatedStatusSummaryResponse summary) =>
        AllTemplates.Where(t => IsTemplateSupported(summary, t.Key)).ToList();

    public static bool IsTemplateSupported(
        VisaConsolidatedStatusSummaryResponse summary,
        string? templateKey)
    {
        if (string.IsNullOrWhiteSpace(templateKey)) return false;

        var normKey = templateKey.Trim().ToLowerInvariant();
        var state = AnalyzeVerifiedState(summary);

        return normKey switch
        {
            "approved" => state.IsAuthoritativelyApproved,
            "rejected" => state.IsAuthoritativelyRejected,
            "submitted_to_government" => !state.IsAuthoritativelyApproved && !state.IsAuthoritativelyRejected && state.IsSubmittedToGovernment,
            "under_processing" => !state.IsAuthoritativelyApproved && !state.IsAuthoritativelyRejected && !state.MustAwaitConfirmation && state.IsUnderProcessing,
            "awaiting_payment" => !state.IsAuthoritativelyApproved && !state.IsAuthoritativelyRejected && state.IsAwaitingPayment,
            "awaiting_documents" => !state.IsAuthoritativelyApproved && !state.IsAuthoritativelyRejected && (summary.MissingDocuments.Count > 0 || state.NormalizedProcessing == "document update requested"),
            "additional_documents_required" => !state.IsAuthoritativelyApproved && !state.IsAuthoritativelyRejected && (state.NormalizedProcessing == "document update requested" || summary.MissingDocuments.Count > 0),
            "awaiting_operator_confirmation" => state.MustAwaitConfirmation,
            "application_received" => !state.MustAwaitConfirmation,
            "status_currently_unavailable" => true,
            _ => false
        };
    }

    public static string ResolveTemplateKey(VisaConsolidatedStatusSummaryResponse summary, string? requestedKey)
    {
        if (!string.IsNullOrWhiteSpace(requestedKey))
        {
            var normReq = requestedKey.Trim().ToLowerInvariant();
            if (IsTemplateSupported(summary, normReq))
            {
                return normReq;
            }
        }

        var state = AnalyzeVerifiedState(summary);

        if (state.MustAwaitConfirmation)
        {
            return "awaiting_operator_confirmation";
        }

        if (state.IsAuthoritativelyApproved)
        {
            return "approved";
        }

        if (state.IsAuthoritativelyRejected)
        {
            return "rejected";
        }

        if (summary.StatusFreshness == "TemporarilyUnavailable" && !summary.OperationsReachable)
        {
            return "status_currently_unavailable";
        }

        if (state.NormalizedProcessing == "document update requested")
        {
            return "additional_documents_required";
        }

        if (summary.MissingDocuments.Any(d => d.Contains("Passport copy", StringComparison.OrdinalIgnoreCase) || d.Contains("No applicant", StringComparison.OrdinalIgnoreCase)))
        {
            return "awaiting_documents";
        }

        if (state.IsAwaitingPayment)
        {
            return "awaiting_payment";
        }

        if (state.NormalizedProcessing == "govt portal processing" || (state.IsVerifiedGov && state.NormalizedGov == "processing"))
        {
            return "under_processing";
        }

        if (state.IsSubmittedToGovernment)
        {
            return "submitted_to_government";
        }

        if (state.NormalizedProcessing == "pending" || state.NormalizedProcessing == "completed")
        {
            return "application_received";
        }

        if (state.IsUnderProcessing)
        {
            return "under_processing";
        }

        return "application_received";
    }

    private sealed record VerifiedReplyState(
        string NormalizedProcessing,
        string NormalizedPayment,
        string NormalizedGov,
        bool IsVerifiedGov,
        bool HasConflict,
        bool MustAwaitConfirmation,
        bool IsAuthoritativelyApproved,
        bool IsAuthoritativelyRejected,
        bool IsSubmittedToGovernment,
        bool IsUnderProcessing,
        bool IsAwaitingPayment
    );

    private static VerifiedReplyState AnalyzeVerifiedState(VisaConsolidatedStatusSummaryResponse summary)
    {
        var proc = (summary.ProcessingStatus ?? string.Empty).Trim().ToLowerInvariant().Replace("_", " ");
        var pay = (summary.PaymentStatus ?? string.Empty).Trim().ToLowerInvariant();
        var gov = (summary.GovernmentStatus ?? string.Empty).Trim().ToLowerInvariant();
        var isVerifiedGov = string.Equals(summary.StatusFreshness, "Verified", StringComparison.OrdinalIgnoreCase);
        var isAwaitingConfirmation = string.Equals(summary.StatusFreshness, "AwaitingOperatorConfirmation", StringComparison.OrdinalIgnoreCase);
        var hasGovRef = !string.IsNullOrWhiteSpace(summary.GovernmentApplicationNumber);

        // Require explicit authoritative approval/rejection — NEVER infer from "completed" or "reject pending" or unverified AI
        var hasSalesApproval = proc is "approved" or "printed";
        var hasSalesRejection = proc == "rejected";
        var hasVerifiedGovApproval = isVerifiedGov && gov is "approved" or "printed";
        var hasVerifiedGovRejection = isVerifiedGov && gov == "rejected";

        var hasConflict = (hasSalesApproval && hasVerifiedGovRejection) ||
                          (hasSalesRejection && hasVerifiedGovApproval) ||
                          (hasVerifiedGovApproval && proc is "reject pending" or "document update requested" or "cancelled" or "deal cancelled") ||
                          (hasVerifiedGovRejection && proc is "approved" or "printed");

        var mustAwaitConfirmation = isAwaitingConfirmation || proc == "reject pending" || hasConflict;

        var isApproved = !mustAwaitConfirmation && (hasSalesApproval || hasVerifiedGovApproval);
        var isRejected = !mustAwaitConfirmation && (hasSalesRejection || hasVerifiedGovRejection);

        var isSubmitted = hasGovRef ||
                          proc is "operator work complete" or "govt portal processing" ||
                          (isVerifiedGov && gov is "submitted" or "submitted to government" or "processing" or "under processing" or "approved" or "printed" or "rejected");

        var isProcessing = proc is "processing" or "under review" or "govt portal processing" or "in progress" or "operator work complete" ||
                           (isVerifiedGov && gov is "processing" or "under processing");

        var isAwaitingPayment = pay is "pending" or "unpaid" or "partially paid" or "partial";

        return new VerifiedReplyState(
            proc,
            pay,
            gov,
            isVerifiedGov,
            hasConflict,
            mustAwaitConfirmation,
            isApproved,
            isRejected,
            isSubmitted,
            isProcessing,
            isAwaitingPayment);
    }

    private static string BuildDocumentsMessage(
        string applicantDisplay,
        string destination,
        string visaPackage,
        string refCode,
        IReadOnlyList<string> missingDocuments,
        bool isAdditionalRequest)
    {
        var actionPhrase = isAdditionalRequest
            ? "requires additional/updated documents before processing can continue"
            : "is awaiting required documents";

        var sanitizedDocs = missingDocuments
            .Where(d => !string.IsNullOrWhiteSpace(d) && !d.Contains("Government application reference", StringComparison.OrdinalIgnoreCase))
            .Take(5)
            .ToList();

        var docLine = sanitizedDocs.Count > 0
            ? $"\nItems needed: {string.Join("; ", sanitizedDocs)}."
            : string.Empty;

        return $"Dear {applicantDisplay},\nYour {destination} {visaPackage} (Ref: {refCode}) {actionPhrase}.{docLine}\nKindly share the requested documents so we can proceed.";
    }
}
