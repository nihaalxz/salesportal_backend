using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.EntityFrameworkCore;
using TexasPortal.Application.Persistence;
using TexasPortal.Application.Sales.Queries;
using TexasPortal.Contracts.Common;
using TexasPortal.Contracts.Sales.Visas;
using TexasPortal.Domain.Entities;

namespace TexasPortal.Application.Sales.Visas;

/// <summary>
/// Strictly read-only Sales Visa Self-Service service.
/// Uses AsNoTracking() queries exclusively, enforces Salesman ownership before calling Operations,
/// degrades gracefully if Operations is unreachable, and performs zero database writes.
/// </summary>
public sealed class VisaSelfServiceService : IVisaSelfServiceService
{
    private readonly ISalesVisaReadOnlyDbContext _db;
    private readonly IOperationalVisaStatusClient _opsClient;
    private readonly IAgentsApiClient _agentsApiClient;

    public VisaSelfServiceService(
        ISalesVisaReadOnlyDbContext db,
        IOperationalVisaStatusClient opsClient,
        IAgentsApiClient agentsApiClient)
    {
        _db = db;
        _opsClient = opsClient;
        _agentsApiClient = agentsApiClient;
    }

    public async Task<VisaConsolidatedStatusSummaryResponse?> GetStatusSummaryAsync(
        long salesmanUserId,
        long applicationId,
        CancellationToken ct = default)
    {
        var app = await _db.SalesVisaApplications
            .AsNoTracking()
            .Include(x => x.Head)
            .Include(x => x.Applicants)
                .ThenInclude(a => a.GovtFees)
            .FirstOrDefaultAsync(x => x.Id == applicationId, ct);

        if (app == null)
        {
            return null;
        }

        if (app.UserId != salesmanUserId)
        {
            throw new UnauthorizedAccessException($"Salesman {salesmanUserId} does not own visa application #{applicationId}.");
        }

        var opsLookup = await _opsClient.GetVisaStatusProjectionAsync(applicationId, ct);
        var countryName = await ResolveCountryNameAsync(app.CountryId, ct);

        return BuildConsolidatedSummary(app, countryName, opsLookup);
    }

    public async Task<PagedResponse<VisaTimelineEntryDto>?> GetStatusHistoryAsync(
        long salesmanUserId,
        long applicationId,
        int page,
        int pageSize,
        CancellationToken ct = default)
    {
        var summary = await GetStatusSummaryAsync(salesmanUserId, applicationId, ct);
        if (summary == null)
        {
            return null;
        }

        var total = summary.Timeline.Count;
        var paged = summary.Timeline
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .ToList();

        return PagedResponse<VisaTimelineEntryDto>.Create(paged, total, page, pageSize);
    }

    public async Task<VisaCustomerReplyResponse?> GetCustomerReplyAsync(
        long salesmanUserId,
        long applicationId,
        string? templateKey,
        CancellationToken ct = default)
    {
        var summary = await GetStatusSummaryAsync(salesmanUserId, applicationId, ct);
        if (summary == null)
        {
            return null;
        }

        return VisaCustomerReplyGenerator.Generate(summary, templateKey);
    }

    public async Task<IReadOnlyList<VisaBatchStatusIndicatorDto>> GetBatchStatusIndicatorsAsync(
        long salesmanUserId,
        IReadOnlyCollection<long> applicationIds,
        CancellationToken ct = default)
    {
        var distinctIds = applicationIds.Where(id => id > 0).Distinct().Take(100).ToList();
        if (distinctIds.Count == 0)
        {
            return Array.Empty<VisaBatchStatusIndicatorDto>();
        }

        // Enforce Salesman ownership directly in the query before calling Operations.
        var ownedApps = await _db.SalesVisaApplications
            .AsNoTracking()
            .Where(x => x.UserId == salesmanUserId && distinctIds.Contains(x.Id))
            .Select(x => new
            {
                x.Id,
                x.ProcessingStatus,
                x.VisaDocument,
                x.DocumentRequestNote,
                Applicants = x.Applicants.Select(a => new
                {
                    a.Id,
                    a.VisaAppId,
                    a.GovtFeeReference,
                    a.PassportNo,
                    a.Nationality,
                    a.Dob,
                    a.PassportCopy
                }).ToList()
            })
            .ToListAsync(ct);

        if (ownedApps.Count == 0)
        {
            return Array.Empty<VisaBatchStatusIndicatorDto>();
        }

        var ownedIds = ownedApps.Select(x => x.Id).ToList();
        var opsBatch = await _opsClient.GetVisaStatusBatchAsync(ownedIds, ct);

        var list = new List<VisaBatchStatusIndicatorDto>(ownedApps.Count);
        foreach (var app in ownedApps)
        {
            opsBatch.Items.TryGetValue(app.Id, out var opsItem);

            var govRef = app.Applicants
                .Select(a => !string.IsNullOrWhiteSpace(a.VisaAppId) ? a.VisaAppId : a.GovtFeeReference)
                .FirstOrDefault(r => !string.IsNullOrWhiteSpace(r));

            int missingCount = 0;
            if (app.Applicants.Count == 0)
            {
                missingCount++;
            }
            else
            {
                foreach (var a in app.Applicants)
                {
                    if (string.IsNullOrWhiteSpace(a.PassportNo)) missingCount++;
                    if (string.IsNullOrWhiteSpace(a.Nationality)) missingCount++;
                    if (!a.Dob.HasValue) missingCount++;
                    if (string.IsNullOrWhiteSpace(a.PassportCopy)) missingCount++;
                }
            }

            if (!string.IsNullOrWhiteSpace(app.DocumentRequestNote))
            {
                missingCount++;
            }

            var govStatus = opsItem?.GovernmentStatus ?? "Unknown";
            var freshness = ResolveFreshness(app.ProcessingStatus, opsBatch.Reachable, opsItem?.FreshnessCategory);

            list.Add(new VisaBatchStatusIndicatorDto(
                ApplicationId: app.Id,
                GovernmentApplicationNumber: govRef,
                GovernmentStatus: govStatus,
                StatusFreshness: freshness,
                AssignedOperatorDisplayName: opsItem?.AssignedOperatorDisplayName,
                LastVerifiedGovernmentStatusUtc: opsItem?.LastVerifiedGovernmentStatusUtc,
                MissingDocumentsCount: missingCount,
                HasApprovedVisaDocument: !string.IsNullOrWhiteSpace(app.VisaDocument),
                OperationsReachable: opsBatch.Reachable
            ));
        }

        return list;
    }

    private async Task<string?> ResolveCountryNameAsync(int countryId, CancellationToken ct)
    {
        if (countryId <= 0) return null;
        try
        {
            var countries = await _agentsApiClient.GetVisaCountriesAsync(ct);
            return countries.FirstOrDefault(c => c.Id == countryId)?.Name;
        }
        catch
        {
            return null;
        }
    }

    private static VisaConsolidatedStatusSummaryResponse BuildConsolidatedSummary(
        SalesVisaApplication app,
        string? countryName,
        OperationsProjectionLookupResult opsLookup)
    {
        var proj = opsLookup.Projection;
        var appMissingDocs = new List<string>();
        var applicantDtos = new List<VisaApplicantStatusSummaryDto>();

        var orderedApplicants = (app.Applicants ?? Array.Empty<SalesVisaApplicant>())
            .OrderBy(a => a.Id)
            .ToList();

        if (orderedApplicants.Count == 0)
        {
            appMissingDocs.Add("No applicant records attached");
        }
        else
        {
            foreach (var applicant in orderedApplicants)
            {
                var fullName = BuildApplicantFullName(applicant);
                var appMissing = new List<string>();

                if (string.IsNullOrWhiteSpace(applicant.PassportNo)) appMissing.Add("Passport number");
                if (string.IsNullOrWhiteSpace(applicant.Nationality)) appMissing.Add("Nationality");
                if (!applicant.Dob.HasValue) appMissing.Add("Date of birth");
                if (string.IsNullOrWhiteSpace(applicant.PassportCopy)) appMissing.Add("Passport copy");

                foreach (var m in appMissing)
                {
                    appMissingDocs.Add($"{fullName}: {m}");
                }

                var opApp = proj?.Applicants.FirstOrDefault(a => a.ApplicantId == applicant.Id);
                var appGovStatus = opApp?.GovernmentStatus ?? proj?.GovernmentStatus ?? "Unknown";
                var appGovSource = opApp?.GovernmentStatusSource ?? proj?.GovernmentStatusSource;
                var appFreshness = ResolveFreshness(app.ProcessingStatus, opsLookup.Reachable, opApp?.FreshnessCategory ?? proj?.FreshnessCategory);
                var appLastVerified = opApp?.LastVerifiedAtUtc ?? proj?.LastVerifiedGovernmentStatusUtc;

                applicantDtos.Add(new VisaApplicantStatusSummaryDto(
                    ApplicantId: applicant.Id,
                    FullName: fullName,
                    Nationality: applicant.Nationality,
                    GovtApplicationNo: !string.IsNullOrWhiteSpace(applicant.VisaAppId) ? applicant.VisaAppId : applicant.GovtFeeReference,
                    GovernmentStatus: appGovStatus,
                    GovernmentStatusSource: appGovSource,
                    StatusFreshness: appFreshness,
                    LastVerifiedGovernmentStatusUtc: appLastVerified,
                    RequiresManualReview: opApp?.RequiresManualReview ?? (proj?.RequiresManualReview ?? false),
                    MissingDocuments: appMissing
                ));
            }
        }

        var govRef = orderedApplicants
            .Select(a => !string.IsNullOrWhiteSpace(a.VisaAppId) ? a.VisaAppId : a.GovtFeeReference)
            .FirstOrDefault(r => !string.IsNullOrWhiteSpace(r));

        var primaryApplicantName = orderedApplicants.Count > 0
            ? string.Join(", ", orderedApplicants.Select(BuildApplicantFullName))
            : (app.Head != null ? $"{app.Head.FirstName} {app.Head.LastName}".Trim() : (app.Agent ?? "Unknown Applicant"));

        var procNormalized = (app.ProcessingStatus ?? string.Empty).Trim().ToLowerInvariant().Replace("_", " ");

        string? pendingFollowUp = null;
        if (procNormalized == "document update requested")
        {
            pendingFollowUp = !string.IsNullOrWhiteSpace(app.DocumentRequestNote)
                ? $"Document update requested: {app.DocumentRequestNote.Trim()}"
                : "Document update requested by Operations";
            appMissingDocs.Add(pendingFollowUp);
        }

        string? rejectionReason = null;
        if (procNormalized == "rejected" && !string.IsNullOrWhiteSpace(app.RejectionNote))
        {
            rejectionReason = app.RejectionNote.Trim();
        }

        var govStatus = proj?.GovernmentStatus ?? "Unknown";
        var freshness = ResolveFreshness(app.ProcessingStatus, opsLookup.Reachable, proj?.FreshnessCategory);

        string? freshnessNotice = freshness switch
        {
            "TemporarilyUnavailable" => "Operations status service is temporarily unreachable. Showing Sales-owned application details.",
            "AwaitingOperatorConfirmation" => "An update was detected and is awaiting operator confirmation before being treated as verified.",
            "Stale" => "Verified government status is older than 24 hours. Refresh or confirm before quoting final outcome.",
            "Unknown" when proj?.LastGovernmentPortalCheckUtc != null =>
                "A government portal check timestamp is recorded, but no verified government outcome is available yet.",
            "Unknown" => "Government portal status has not been verified yet.",
            _ => null
        };

        var timeline = BuildTimeline(app, govRef, proj);

        return new VisaConsolidatedStatusSummaryResponse(
            ApplicationId: app.Id,
            ApplicationReference: app.DocumentNumber,
            ApplicantName: primaryApplicantName,
            VisaType: app.VisaPackName,
            DestinationCountry: countryName,
            PaymentStatus: app.PaymentStatus ?? "pending",
            ProcessingStatus: app.ProcessingStatus ?? "pending",
            GovernmentApplicationNumber: govRef,
            GovernmentStatus: govStatus,
            GovernmentStatusSource: proj?.GovernmentStatusSource,
            SubmissionDateUtc: ToUtc(app.CreatedAt),
            AssignedOperatorDisplayName: proj?.AssignedOperatorDisplayName,
            LastGovernmentPortalCheckUtc: proj?.LastGovernmentPortalCheckUtc,
            LastVerifiedGovernmentStatusUtc: proj?.LastVerifiedGovernmentStatusUtc,
            NextScheduledCheckUtc: proj?.NextScheduledCheckUtc,
            MissingDocuments: appMissingDocs,
            PendingFollowUpRequest: pendingFollowUp,
            AvailableApprovedVisaDocument: app.VisaDocument,
            RejectionReason: rejectionReason,
            StatusFreshness: freshness,
            OperationsReachable: opsLookup.Reachable,
            FreshnessNotice: freshnessNotice,
            Applicants: applicantDtos,
            Timeline: timeline
        );
    }

    private static string ResolveFreshness(
        string? processingStatus,
        bool opsReachable,
        string? opsFreshnessCategory)
    {
        if (!opsReachable)
        {
            var proc = (processingStatus ?? string.Empty).Trim().ToLowerInvariant();
            if (proc == "approved" || proc == "rejected")
            {
                return "Unknown";
            }
            return "TemporarilyUnavailable";
        }

        return string.IsNullOrWhiteSpace(opsFreshnessCategory) ? "Unknown" : opsFreshnessCategory;
    }

    private static List<VisaTimelineEntryDto> BuildTimeline(
        SalesVisaApplication app,
        string? govRef,
        OperationsVisaStatusProjectionDto? proj)
    {
        var entries = new List<VisaTimelineEntryDto>();

        if (app.CreatedAt.HasValue)
        {
            entries.Add(new VisaTimelineEntryDto(
                TimestampUtc: ToUtc(app.CreatedAt)!.Value,
                EventType: "ApplicationCreated",
                Status: "Application submitted in Sales",
                SourceType: "SalesPortal",
                VerificationStatus: "Verified",
                Details: $"Reference {app.DocumentNumber}"
            ));
        }

        if (!string.IsNullOrWhiteSpace(govRef))
        {
            var feeTs = app.Applicants
                .SelectMany(a => a.GovtFees ?? Array.Empty<SalesVisaGovtFee>())
                .Select(f => f.CreatedAt)
                .FirstOrDefault(d => d.HasValue) ?? app.UpdatedAt ?? app.CreatedAt;

            if (feeTs.HasValue)
            {
                entries.Add(new VisaTimelineEntryDto(
                    TimestampUtc: ToUtc(feeTs)!.Value,
                    EventType: "GovtReferenceRecorded",
                    Status: "Government reference recorded",
                    SourceType: "SalesPortal",
                    VerificationStatus: "Verified",
                    Details: $"Govt Ref: {govRef}"
                ));
            }
        }

        if (app.DocumentRequestDate.HasValue)
        {
            entries.Add(new VisaTimelineEntryDto(
                TimestampUtc: ToUtc(app.DocumentRequestDate)!.Value,
                EventType: "DocumentUpdateRequested",
                Status: "Document update requested",
                SourceType: "Operations",
                VerificationStatus: "Verified",
                Details: null
            ));
        }

        if (proj?.LastGovernmentPortalCheckUtc != null)
        {
            entries.Add(new VisaTimelineEntryDto(
                TimestampUtc: proj.LastGovernmentPortalCheckUtc.Value,
                EventType: "PortalCheckRecorded",
                Status: "Government portal check logged",
                SourceType: "OperationsViewHistory",
                VerificationStatus: "Unverified",
                Details: "Portal check timestamp recorded; check timestamp alone does not prove approval."
            ));
        }

        if (proj?.Timeline != null)
        {
            foreach (var opItem in proj.Timeline)
            {
                entries.Add(new VisaTimelineEntryDto(
                    TimestampUtc: opItem.TimestampUtc,
                    EventType: "OperationsStatusEvent",
                    Status: opItem.Status,
                    SourceType: opItem.SourceType,
                    VerificationStatus: opItem.VerificationStatus,
                    Details: null
                ));
            }
        }

        var proc = (app.ProcessingStatus ?? string.Empty).Trim().ToLowerInvariant();
        if ((proc == "approved" || proc == "printed" || proc == "rejected") && app.UpdatedAt.HasValue)
        {
            entries.Add(new VisaTimelineEntryDto(
                TimestampUtc: ToUtc(app.UpdatedAt)!.Value,
                EventType: proc == "printed" ? "VisaPrinted" : (proc == "approved" ? "VisaApproved" : "VisaRejected"),
                Status: app.ProcessingStatus ?? proc,
                SourceType: "SalesPortal",
                VerificationStatus: "Verified",
                Details: (proc == "approved" || proc == "printed") && !string.IsNullOrWhiteSpace(app.VisaDocument) ? "Approved visa document attached" : null
            ));
        }

        return entries
            .OrderByDescending(e => e.TimestampUtc)
            .ToList();
    }

    public async Task<AiTrackedVisaListResponse> GetAiTrackedVisasAsync(
        long salesmanUserId,
        string? aiStatus = null,
        string? searchTerm = null,
        int page = 1,
        int pageSize = 20,
        CancellationToken ct = default,
        long? headId = null,
        long? agentId = null)
    {
        page = Math.Max(1, page);
        pageSize = Math.Clamp(pageSize, 1, 100);

        HashSet<long> bahrainCountryIds = new();
        try
        {
            var countries = await _agentsApiClient.GetVisaCountriesAsync(ct);
            foreach (var c in countries)
            {
                if ((!string.IsNullOrWhiteSpace(c.Name) && c.Name.Contains("bahrain", StringComparison.OrdinalIgnoreCase)) ||
                    string.Equals(c.Code?.Trim(), "BH", StringComparison.OrdinalIgnoreCase))
                {
                    bahrainCountryIds.Add(c.Id);
                }
            }
        }
        catch
        {
            // Fall back to VisaPackName containing Bahrain when country master is offline
        }

        // Load only owned Bahrain visa records strictly read-only
        var query = _db.SalesVisaApplications
            .AsNoTracking()
            .Include(x => x.Head)
            .Include(x => x.Applicants)
            .Where(x => x.UserId == salesmanUserId &&
                        ((bahrainCountryIds.Count > 0 && bahrainCountryIds.Contains(x.CountryId)) ||
                         (x.VisaPackName != null && x.VisaPackName.ToLower().Contains("bahrain"))));

        if (headId.HasValue && headId.Value > 0)
        {
            query = query.Where(x => x.HeadId == headId.Value);
        }
        else if (agentId.HasValue && agentId.Value > 0)
        {
            query = query.Where(x => x.AgentId == agentId.Value);
        }

        var ownedBahrainApps = await query
            .OrderByDescending(x => x.CreatedAt ?? DateTime.MinValue)
            .ThenByDescending(x => x.Id)
            .ToListAsync(ct);

        if (ownedBahrainApps.Count == 0)
        {
            return new AiTrackedVisaListResponse(
                Array.Empty<AiTrackedVisaItemDto>(), 0, page, pageSize, 1, true,
                new AiTrackedVisaSummaryCountsDto(0, 0, 0));
        }

        var opsMap = new Dictionary<long, OperationsVisaStatusBatchDto>();
        bool opsReachable = true;
        foreach (var chunk in ownedBahrainApps.Select(x => x.Id).Chunk(100))
        {
            var batchRes = await _opsClient.GetVisaStatusBatchAsync(chunk, ct);
            if (!batchRes.Reachable)
            {
                opsReachable = false;
            }
            foreach (var kvp in batchRes.Items)
            {
                opsMap[kvp.Key] = kvp.Value;
            }
        }

        var agentMobileMap = new Dictionary<long, string>();
        if (ownedBahrainApps.Any(x => x.AgentId.HasValue && string.IsNullOrWhiteSpace(x.Head?.MobileNo)))
        {
            try
            {
                var agents = await _agentsApiClient.GetAgentsAsync(salesmanUserId, null, 2000, ct);
                foreach (var ag in agents)
                {
                    if (ag.Id > 0 && !string.IsNullOrWhiteSpace(ag.MobileNo))
                    {
                        agentMobileMap[ag.Id] = ag.MobileNo.Trim();
                    }
                }
            }
            catch
            {
                // Fail open if agent lookup is temporarily unreachable
            }
        }

        // Strictly include only Bahrain visas checked by the system that ended in Approved, Printed, or Rejected
        var matched = new List<AiTrackedVisaItemDto>();
        foreach (var app in ownedBahrainApps)
        {
            if (!opsMap.TryGetValue(app.Id, out var ops) || !ops.CheckedByAi)
            {
                continue;
            }

            var procNorm = (app.ProcessingStatus ?? string.Empty).Trim().ToLowerInvariant().Replace("_", " ");
            var govNorm = (ops.GovernmentStatus ?? string.Empty).Trim().ToLowerInvariant();
            if (procNorm != "printed" && govNorm is not ("approved" or "printed" or "rejected"))
            {
                continue;
            }

            string canonicalAiStatus;
            if (procNorm == "printed" || govNorm == "printed")
            {
                canonicalAiStatus = "Printed";
            }
            else if (govNorm == "rejected" || procNorm is "rejected" or "reject pending")
            {
                canonicalAiStatus = "Rejected";
            }
            else
            {
                canonicalAiStatus = "Approved";
            }
            var headName = app.Head != null
                ? string.Join(" ", new[] { app.Head.FirstName, app.Head.LastName }.Where(s => !string.IsNullOrWhiteSpace(s)).Select(s => s!.Trim()))
                : (app.Agent ?? string.Empty).Trim();
            if (string.IsNullOrWhiteSpace(headName))
            {
                headName = app.ClientType == "agent" ? "Agent" : "Customer";
            }

            var orderedApplicants = app.Applicants.OrderBy(a => a.Id).ToList();
            var applicantNamesList = orderedApplicants
                .Select(BuildApplicantFullName)
                .Where(n => !string.IsNullOrWhiteSpace(n))
                .ToList();
            var applicantNames = applicantNamesList.Count > 0 ? string.Join(", ", applicantNamesList) : "—";

            var applicantWithPassportsList = orderedApplicants
                .Select(a =>
                {
                    var name = BuildApplicantFullName(a);
                    var passport = string.IsNullOrWhiteSpace(a.PassportNo) ? null : a.PassportNo.Trim();
                    return passport != null ? $"{name} (Passport: {passport})" : name;
                })
                .Where(n => !string.IsNullOrWhiteSpace(n))
                .ToList();
            var applicantWithPassports = applicantWithPassportsList.Count > 0
                ? string.Join(", ", applicantWithPassportsList)
                : applicantNames;

            var approvedAtUtc = ToUtc(ops.ApprovedAtUtc)
                ?? (canonicalAiStatus == "Approved"
                    ? (ToUtc(ops.LastVerifiedGovernmentStatusUtc) ?? ToUtc(app.UpdatedAt) ?? ToUtc(app.CreatedAt))
                    : null);
            DateTime? printDeadlineUtc = canonicalAiStatus == "Approved" && approvedAtUtc.HasValue
                ? approvedAtUtc.Value.AddDays(30)
                : null;

            string? headMobileNo = !string.IsNullOrWhiteSpace(app.Head?.MobileNo)
                ? app.Head!.MobileNo.Trim()
                : (app.AgentId.HasValue && agentMobileMap.TryGetValue(app.AgentId.Value, out var agMob)
                    ? agMob
                    : null);

            matched.Add(new AiTrackedVisaItemDto(
                ApplicationId: app.Id,
                DocumentNumber: app.DocumentNumber ?? $"#{app.Id}",
                HeadName: headName,
                ClientType: app.ClientType ?? "customer",
                ApplicantNames: applicantNames,
                ApplicantCount: app.Applicants.Count,
                VisaPackageName: app.VisaPackName,
                CountryName: "Bahrain",
                ProcessingStatus: app.ProcessingStatus ?? "Unknown",
                AiGovernmentStatus: canonicalAiStatus,
                CheckedByAi: true,
                LastAiCheckedAtUtc: ToUtc(ops.LastVerifiedGovernmentStatusUtc),
                CreatedAtUtc: ToUtc(app.CreatedAt),
                ApplicantWithPassports: applicantWithPassports,
                SharedToCustomer: app.SharedToCustomer,
                SharedToCustomerAtUtc: ToUtc(app.SharedToCustomerAtUtc),
                ApprovedAtUtc: approvedAtUtc,
                PrintDeadlineUtc: printDeadlineUtc,
                HeadMobileNo: headMobileNo,
                HeadId: app.HeadId,
                AgentId: app.AgentId,
                VisaGroupId: app.VisaGroupId,
                GroupTotalCount: app.GroupTotalCount,
                GroupSequence: app.GroupSequence,
                IsGroupVisa: (app.GroupTotalCount ?? 0) > 1 || app.Applicants.Count > 1
            ));
        }

        if (!string.IsNullOrWhiteSpace(searchTerm))
        {
            var term = searchTerm.Trim().ToLowerInvariant();
            matched = matched.Where(item =>
                item.DocumentNumber.ToLowerInvariant().Contains(term) ||
                item.HeadName.ToLowerInvariant().Contains(term) ||
                item.ApplicantNames.ToLowerInvariant().Contains(term) ||
                (!string.IsNullOrWhiteSpace(item.VisaPackageName) && item.VisaPackageName.ToLowerInvariant().Contains(term)))
                .ToList();
        }

        var nowUtc = DateTime.UtcNow;
        var expiringCutoffUtc = nowUtc.AddDays(7);
        var pendingPrintCount = matched.Count(x => x.AiGovernmentStatus == "Approved");
        var printedCount = matched.Count(x => x.AiGovernmentStatus == "Printed");
        var summary = new AiTrackedVisaSummaryCountsDto(
            TotalTracked: matched.Count,
            ApprovedCount: pendingPrintCount + printedCount,
            RejectedCount: matched.Count(x => x.AiGovernmentStatus == "Rejected"),
            PrintedCount: printedCount,
            PendingPrintCount: pendingPrintCount,
            SharedCount: matched.Count(x => x.SharedToCustomer),
            ExpiringSoonCount: matched.Count(x =>
                x.AiGovernmentStatus == "Approved" &&
                x.PrintDeadlineUtc.HasValue &&
                x.PrintDeadlineUtc.Value <= expiringCutoffUtc)
        );

        var statusFilter = (aiStatus ?? string.Empty).Trim().ToLowerInvariant();
        if (!string.IsNullOrWhiteSpace(statusFilter) && statusFilter != "all")
        {
            matched = matched.Where(x => x.AiGovernmentStatus.ToLowerInvariant() == statusFilter).ToList();
        }

        var ordered = statusFilter == "approved"
            ? matched
                .OrderBy(x => x.PrintDeadlineUtc ?? DateTime.MaxValue)
                .ThenByDescending(x => x.LastAiCheckedAtUtc ?? x.CreatedAtUtc ?? DateTime.MinValue)
                .ThenByDescending(x => x.ApplicationId)
                .ToList()
            : matched
                .OrderByDescending(x => x.LastAiCheckedAtUtc ?? x.CreatedAtUtc ?? DateTime.MinValue)
                .ThenByDescending(x => x.ApplicationId)
                .ToList();

        var totalCount = ordered.Count;
        var totalPages = Math.Max(1, (int)Math.Ceiling(totalCount / (double)pageSize));
        var paged = ordered
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .ToList();

        return new AiTrackedVisaListResponse(
            paged, totalCount, page, pageSize, totalPages, opsReachable, summary);
    }

    private static DateTime? ToUtc(DateTime? dt) =>
        dt.HasValue ? DateTime.SpecifyKind(dt.Value, DateTimeKind.Utc) : null;

    private static string BuildApplicantFullName(SalesVisaApplicant a)
    {
        var full = string.Join(" ", new[] { a.Prefix, a.FName, a.LName }
            .Where(s => !string.IsNullOrWhiteSpace(s))
            .Select(s => s!.Trim()));
        return string.IsNullOrWhiteSpace(full) ? $"Applicant #{a.Id}" : full;
    }
}
