using System;
using System.Collections.Generic;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.EntityFrameworkCore;
using TexasPortal.Application.Common.Interfaces;
using TexasPortal.Application.Persistence;
using TexasPortal.Application.Sales.Queries;
using TexasPortal.Application.Sales.Receivables;
using TexasPortal.Contracts.Sales.Bookings;
using TexasPortal.Contracts.Sales.Receivables;
using TexasPortal.Domain.Entities;
using TexasPortal.Contracts.Notifications;

namespace TexasPortal.Application.Sales.Bookings.Visas.CreateVisaBooking;

/// <summary>
/// Creates a Visa Booking application with full financial integrity:
/// idempotency, transaction safety, wallet concurrency guards, ledger, cash, and profit effects.
/// </summary>
public sealed class CreateVisaBookingHandler
{
    private readonly ISalesPortalDbContext _db;
    private readonly ITransactionalExecutor _executor;
    private readonly IAgentsApiClient _agentsApiClient;
    private readonly ISalesEntriesNotificationService _salesEntriesNotificationService;
    private readonly IOutstandingNotificationService _outstandingNotificationService;
    private readonly IOperationalQueueNotificationService _operationalQueueNotificationService;
    private readonly TexasPortal.Domain.Common.IDocumentNumberGenerator _documentNumberGenerator;
    private readonly IReceivableService _receivableService;
    private readonly TexasPortal.Application.Sales.Accounts.ICustomerAccountCommandService _customerAccountCommandService;
    private readonly TexasPortal.Application.Sales.Profit.ISalesmanProfitService _profitService;

    public CreateVisaBookingHandler(
        ISalesPortalDbContext db,
        ITransactionalExecutor executor,
        IAgentsApiClient agentsApiClient,
        ISalesEntriesNotificationService salesEntriesNotificationService,
        IOutstandingNotificationService outstandingNotificationService,
        IOperationalQueueNotificationService operationalQueueNotificationService,
        TexasPortal.Domain.Common.IDocumentNumberGenerator documentNumberGenerator,
        IReceivableService receivableService,
        TexasPortal.Application.Sales.Accounts.ICustomerAccountCommandService customerAccountCommandService,
        TexasPortal.Application.Sales.Profit.ISalesmanProfitService profitService)
    {
        _db = db;
        _executor = executor;
        _agentsApiClient = agentsApiClient;
        _salesEntriesNotificationService = salesEntriesNotificationService;
        _outstandingNotificationService = outstandingNotificationService;
        _operationalQueueNotificationService = operationalQueueNotificationService;
        _documentNumberGenerator = documentNumberGenerator;
        _receivableService = receivableService;
        _customerAccountCommandService = customerAccountCommandService;
        _profitService = profitService;
    }

    public async Task<CreateVisaBookingResult> HandleAsync(
        CreateVisaBookingCommand command,
        CancellationToken ct = default)
    {
        var request = command.Request;
        var errors = ValidateRequest(request);
        if (errors.Count > 0)
            return CreateVisaBookingResult.ValidationError(errors);

        var jsonPayload = JsonSerializer.Serialize(request);
        var requestHash = GetSha256Hash(command.IdempotencyKey + jsonPayload);

        var (idempRecord, conflictOrCached) = await AcquireIdempotencyAsync<VisaBookingResponse>(
            command.IdempotencyKey, requestHash, CreateVisaBookingResult.Success, ct);
        if (conflictOrCached != null)
            return conflictOrCached;

        try
        {
            var result = await _executor.ExecuteAsync(async transactionCt =>
            {
                var clientTypeLower = (request.ClientType ?? "").ToLowerInvariant();
                long? targetHeadId = clientTypeLower == "customer" ? request.HeadId : null;
                long? agentId = clientTypeLower == "agent" ? request.AgentId : null;

                if (clientTypeLower == "customer" && !await IsOwnedHeadAsync(targetHeadId, command.CurrentUserId, transactionCt))
                    return CreateVisaBookingResult.HeadNotFound();

                var countryName = await ResolveCountryNameAsync(request.CountryId, transactionCt);
                var supplierNames = await ResolveSupplierNamesAsync(transactionCt);

                var response = await CreateAndPersistApplicationAsync(
                    command.CurrentUserId,
                    command.IdempotencyKey,
                    request,
                    request.Applicants!,
                    targetHeadId,
                    agentId,
                    clientTypeLower,
                    countryName,
                    supplierNames,
                    visaGroupId: null,
                    groupTotalCount: null,
                    groupSequence: null,
                    sendEmailNotification: true,
                    transactionCt);

                idempRecord!.Status = "Completed";
                idempRecord.ResponseCode = 201;
                idempRecord.ResponsePayload = JsonSerializer.Serialize(response);
                _db.Entry(idempRecord).State = EntityState.Modified;
                await _db.SaveChangesAsync(transactionCt);

                return CreateVisaBookingResult.Success(response);
            }, ct);

            return result;
        }
        catch (Exception)
        {
            await MarkIdempotencyFailedAsync(idempRecord, ct);
            throw;
        }
    }

    /// <summary>
    /// Creates one individual SalesVisaApplication (with its own TXSVISA document number) per applicant.
    /// When Applicants.Count &gt; 1, all created bookings share a VisaGroupId and GroupTotalCount/GroupSequence
    /// inside a single atomic transaction.
    /// </summary>
    public async Task<CreateVisaBookingResult> HandleBulkAsync(
        CreateVisaBookingCommand command,
        CancellationToken ct = default)
    {
        var request = command.Request;
        var errors = ValidateRequest(request);
        if (errors.Count > 0)
            return CreateVisaBookingResult.ValidationError(errors);

        var jsonPayload = JsonSerializer.Serialize(request);
        var requestHash = GetSha256Hash("bulk:" + command.IdempotencyKey + jsonPayload);

        var (idempRecord, conflictOrCached) = await AcquireIdempotencyAsync<BulkVisaBookingResponse>(
            command.IdempotencyKey, requestHash, CreateVisaBookingResult.BulkSuccess, ct);
        if (conflictOrCached != null)
            return conflictOrCached;

        try
        {
            var result = await _executor.ExecuteAsync(async transactionCt =>
            {
                var clientTypeLower = (request.ClientType ?? "").ToLowerInvariant();
                long? targetHeadId = clientTypeLower == "customer" ? request.HeadId : null;
                long? agentId = clientTypeLower == "agent" ? request.AgentId : null;

                if (clientTypeLower == "customer" && !await IsOwnedHeadAsync(targetHeadId, command.CurrentUserId, transactionCt))
                    return CreateVisaBookingResult.HeadNotFound();

                var countryName = await ResolveCountryNameAsync(request.CountryId, transactionCt);
                var supplierNames = await ResolveSupplierNamesAsync(transactionCt);

                var applicantsList = request.Applicants!;
                var totalApplicants = applicantsList.Count;
                var isGroup = totalApplicants > 1;
                string? visaGroupId = isGroup ? Guid.NewGuid().ToString("D") : null;

                var createdBookings = new List<VisaBookingResponse>(totalApplicants);

                for (int i = 0; i < totalApplicants; i++)
                {
                    var singleList = new List<VisaApplicantRequest> { applicantsList[i] };
                    var itemIdempKey = isGroup ? $"{command.IdempotencyKey}#{i + 1}" : command.IdempotencyKey;

                    var bookingRes = await CreateAndPersistApplicationAsync(
                        command.CurrentUserId,
                        itemIdempKey,
                        request,
                        singleList,
                        targetHeadId,
                        agentId,
                        clientTypeLower,
                        countryName,
                        supplierNames,
                        visaGroupId: visaGroupId,
                        groupTotalCount: isGroup ? totalApplicants : null,
                        groupSequence: isGroup ? (i + 1) : null,
                        sendEmailNotification: !isGroup,
                        transactionCt);

                    createdBookings.Add(bookingRes);
                }

                if (isGroup && createdBookings.Count > 0)
                {
                    var totalPayableAmount = createdBookings.Sum(b => b.PayableAmount);
                    var docList = string.Join(", ", createdBookings.Select(b => b.DocumentNumber));
                    await TexasPortal.Application.Sales.Notifications.NotificationHelper.SendHeadEmailNotificationAsync(
                        _db,
                        targetHeadId,
                        agentId,
                        "visa_application",
                        createdBookings[0].Id,
                        "submitted",
                        totalPayableAmount,
                        $"{request.VisaPackName} (Group {totalApplicants} applicants: {docList})",
                        transactionCt,
                        docList,
                        isCreation: true,
                        country: countryName);
                }

                var bulkResponse = new BulkVisaBookingResponse(
                    VisaGroupId: visaGroupId,
                    TotalCreated: createdBookings.Count,
                    TotalPayableAmount: createdBookings.Sum(b => b.PayableAmount),
                    Bookings: createdBookings);

                idempRecord!.Status = "Completed";
                idempRecord.ResponseCode = 201;
                idempRecord.ResponsePayload = JsonSerializer.Serialize(bulkResponse);
                _db.Entry(idempRecord).State = EntityState.Modified;
                await _db.SaveChangesAsync(transactionCt);

                return CreateVisaBookingResult.BulkSuccess(bulkResponse);
            }, ct);

            return result;
        }
        catch (Exception)
        {
            await MarkIdempotencyFailedAsync(idempRecord, ct);
            throw;
        }
    }

    private static Dictionary<string, string[]> ValidateRequest(CreateVisaBookingRequest request)
    {
        var errors = new Dictionary<string, string[]>();

        if (request.CountryId <= 0)
            errors["countryId"] = ["Valid CountryId is required."];

        if (request.VisaPackId <= 0)
            errors["visaPackId"] = ["Valid VisaPackId is required."];

        if (string.IsNullOrWhiteSpace(request.VisaPackName))
            errors["visaPackName"] = ["VisaPackName is required."];
        else if (request.VisaPackName.Length > 255)
            errors["visaPackName"] = ["VisaPackName must not exceed 255 characters."];

        if (request.Narration is { Length: > 1000 })
            errors["narration"] = ["Narration must not exceed 1000 characters."];

        var clientTypeLower = (request.ClientType ?? "").ToLowerInvariant();
        if (clientTypeLower != "customer" && clientTypeLower != "agent")
        {
            errors["clientType"] = ["ClientType must be 'customer' or 'agent'."];
        }
        else
        {
            if (clientTypeLower == "customer" && !request.HeadId.HasValue)
                errors["headId"] = ["HeadId is required when ClientType is 'customer'."];

            if (clientTypeLower == "agent")
            {
                if (string.IsNullOrWhiteSpace(request.Agent))
                    errors["agent"] = ["Agent name is required when ClientType is 'agent'."];
                if (!request.AgentId.HasValue)
                    errors["agentId"] = ["AgentId is required when ClientType is 'agent'."];
            }
        }

        var methodLower = (request.PaymentMethod ?? "").ToLowerInvariant();
        var allowedMethods = new[] { "cash", "credit", "wallet", "online" };
        if (!Array.Exists(allowedMethods, m => m == methodLower))
        {
            errors["paymentMethod"] = ["PaymentMethod must be 'cash', 'credit', 'wallet', or 'online'."];
        }
        else if (methodLower == "online" && !request.BankId.HasValue)
        {
            errors["bankId"] = ["BankId is required when PaymentMethod is 'online'."];
        }

        if (request.Applicants == null || request.Applicants.Count == 0)
        {
            errors["applicants"] = ["At least one applicant is required."];
        }
        else
        {
            var hasExternal = request.Applicants.Any(a => !a.IsInhouse);
            if (hasExternal && !request.SupplierId.HasValue)
            {
                errors["supplierId"] = ["SupplierId is required when there are external (non-inhouse) applicants."];
            }

            for (int i = 0; i < request.Applicants.Count; i++)
            {
                var app = request.Applicants[i];

                if (app.FName is { Length: > 255 })
                    errors[$"applicants[{i}].fName"] = ["First name must not exceed 255 characters."];

                if (app.LName is { Length: > 255 })
                    errors[$"applicants[{i}].lName"] = ["Last name must not exceed 255 characters."];

                if (app.Nationality is { Length: > 255 })
                    errors[$"applicants[{i}].nationality"] = ["Nationality must not exceed 255 characters."];

                if (app.PassportNo is { Length: > 255 })
                    errors[$"applicants[{i}].passportNo"] = ["Passport number must not exceed 255 characters."];

                if (string.IsNullOrWhiteSpace(app.PassportCopy))
                    errors[$"applicants[{i}].passportCopy"] = ["Passport copy file is required."];

                if (app.ContactNo is { Length: > 255 })
                    errors[$"applicants[{i}].contactNo"] = ["Contact number must not exceed 255 characters."];

                if (app.EmailId is { Length: > 255 })
                    errors[$"applicants[{i}].emailId"] = ["Email must not exceed 255 characters."];

                if (app.Amount <= 0)
                    errors[$"applicants[{i}].amount"] = ["Amount must be greater than zero."];

                if (!app.IsInhouse && app.ExpectedSupplierCost < 0)
                    errors[$"applicants[{i}].expectedSupplierCost"] = ["ExpectedSupplierCost must be zero or greater."];

                if (app.Prefix is { Length: > 255 })
                    errors[$"applicants[{i}].prefix"] = ["Prefix must not exceed 255 characters."];

                if (app.CareOf is { Length: > 255 })
                    errors[$"applicants[{i}].careOf"] = ["CareOf must not exceed 255 characters."];

                if (app.IqamaHotelNo is { Length: > 255 })
                    errors[$"applicants[{i}].iqamaHotelNo"] = ["IqamaHotelNo must not exceed 255 characters."];

                if (app.Narration is { Length: > 1000 })
                    errors[$"applicants[{i}].narration"] = ["Narration must not exceed 1000 characters."];
            }
        }

        return errors;
    }

    private async Task<(IdempotencyRecord? Record, CreateVisaBookingResult? ShortCircuit)> AcquireIdempotencyAsync<TResponse>(
        string idempotencyKey,
        string requestHash,
        Func<TResponse, CreateVisaBookingResult> wrapSuccess,
        CancellationToken ct) where TResponse : class
    {
        IdempotencyRecord? idempRecord = null;
        try
        {
            idempRecord = await _db.IdempotencyRecords
                .FirstOrDefaultAsync(r => r.IdempotencyKey == idempotencyKey, ct);

            if (idempRecord != null)
            {
                if (idempRecord.Status == "InProgress")
                    return (null, CreateVisaBookingResult.IdempotencyConflict("A duplicate request is already in progress."));

                if (idempRecord.Status == "Completed")
                {
                    if (idempRecord.RequestHash != requestHash)
                        return (null, CreateVisaBookingResult.IdempotencyConflict(
                            "Idempotency key reuse with different request body is not allowed."));

                    if (idempRecord.ResponsePayload != null)
                    {
                        var cached = JsonSerializer.Deserialize<TResponse>(idempRecord.ResponsePayload);
                        if (cached != null) return (null, wrapSuccess(cached));
                    }
                }

                if (idempRecord.Status == "Failed")
                {
                    idempRecord.Status = "InProgress";
                    idempRecord.RequestHash = requestHash;
                    _db.Entry(idempRecord).State = EntityState.Modified;
                    await _db.SaveChangesAsync(ct);
                }
            }
            else
            {
                idempRecord = new IdempotencyRecord
                {
                    IdempotencyKey = idempotencyKey,
                    RequestHash = requestHash,
                    Status = "InProgress",
                    CreatedAt = DateTime.UtcNow,
                    ExpiresAt = DateTime.UtcNow.AddHours(24)
                };
                _db.IdempotencyRecords.Add(idempRecord);
                await _db.SaveChangesAsync(ct);
            }
        }
        catch (DbUpdateException)
        {
            return (null, CreateVisaBookingResult.IdempotencyConflict("A duplicate request is already in progress."));
        }

        return (idempRecord, null);
    }

    private async Task MarkIdempotencyFailedAsync(IdempotencyRecord? idempRecord, CancellationToken ct)
    {
        if (idempRecord == null) return;
        try
        {
            idempRecord.Status = "Failed";
            _db.Entry(idempRecord).State = EntityState.Modified;
            await _db.SaveChangesAsync(ct);
        }
        catch
        {
            // Suppress secondary exception
        }
    }

    private async Task<bool> IsOwnedHeadAsync(long? targetHeadId, long currentUserId, CancellationToken ct)
    {
        if (targetHeadId == null) return false;
        var head = await _db.Heads
            .AsNoTracking()
            .FirstOrDefaultAsync(h => h.Id == targetHeadId && h.DeletedAt == null, ct);
        return head != null && head.CreatedBy == currentUserId;
    }

    private async Task<string?> ResolveCountryNameAsync(int countryId, CancellationToken ct)
    {
        try
        {
            var visaCountries = await _agentsApiClient.GetVisaCountriesAsync(ct);
            return visaCountries?.FirstOrDefault(c => c.Id == countryId)?.Name;
        }
        catch
        {
            return null;
        }
    }

    private async Task<Dictionary<long, string>> ResolveSupplierNamesAsync(CancellationToken ct)
    {
        var map = new Dictionary<long, string>();
        try
        {
            var suppliers = await _agentsApiClient.GetSuppliersAsync(ct);
            if (suppliers != null)
            {
                foreach (var s in suppliers) map[s.Id] = s.Name;
            }
        }
        catch { }
        return map;
    }

    private async Task<VisaBookingResponse> CreateAndPersistApplicationAsync(
        long currentUserId,
        string itemIdempotencyKey,
        CreateVisaBookingRequest request,
        List<VisaApplicantRequest> applicantsSlice,
        long? targetHeadId,
        long? agentId,
        string clientTypeLower,
        string? countryName,
        IReadOnlyDictionary<long, string> supplierNames,
        string? visaGroupId,
        int? groupTotalCount,
        int? groupSequence,
        bool sendEmailNotification,
        CancellationToken transactionCt)
    {
        var methodLower = (request.PaymentMethod ?? "").ToLowerInvariant();
        var totalPayable = applicantsSlice.Sum(a => a.Amount);

        bool isInhouseBooking = applicantsSlice.Count > 0
            ? applicantsSlice.All(a => a.IsInhouse)
            : (!request.SupplierId.HasValue && request.IsInhouse);
        long? bookingSupplierId = null;
        string? bookingSupplierName = isInhouseBooking ? "Inhouse (Pending assignment)" : null;

        if (!isInhouseBooking && request.SupplierId.HasValue)
        {
            bookingSupplierId = request.SupplierId.Value;
            bookingSupplierName = supplierNames.TryGetValue(bookingSupplierId.Value, out var sName)
                ? sName
                : ("Supplier " + bookingSupplierId.Value);
        }

        decimal totalExpectedSupplierCost = 0m;
        decimal totalProfit = 0m;

        var applicantNarrations = applicantsSlice
            .Select(a => a.Narration?.Trim())
            .Where(n => !string.IsNullOrWhiteSpace(n))
            .Cast<string>()
            .ToList();
        var rawNarration = applicantNarrations.Count > 0
            ? string.Join("\n", applicantNarrations)
            : (string.IsNullOrWhiteSpace(request.Narration) ? null : request.Narration.Trim());
        var resolvedNarration = rawNarration is { Length: > 1000 } ? rawNarration[..1000] : rawNarration;

        var docNo = await _documentNumberGenerator.GenerateDocumentNumberAsync("TXSVISA", "Seq_SalesVisaDocumentNo", transactionCt);
        var booking = new SalesVisaApplication
        {
            DocumentNumber = docNo,
            UserId = currentUserId,
            HeadId = targetHeadId,
            CountryId = request.CountryId,
            VisaPackId = request.VisaPackId,
            VisaPackName = request.VisaPackName,
            ClientType = request.ClientType ?? "customer",
            Agent = request.Agent,
            AgentId = agentId,
            ProcessingStatus = "pending",
            PaymentStatus = "success",
            PayableAmount = totalPayable,
            ExpectedSupplierCost = 0m,
            Profit = 0m,
            IsInhouse = isInhouseBooking,
            SupplierId = bookingSupplierId,
            SupplierName = bookingSupplierName,
            RejectionFee = 0m,
            Narration = resolvedNarration,
            VisaGroupId = visaGroupId,
            GroupTotalCount = groupTotalCount,
            GroupSequence = groupSequence,
            CreatedAt = DateTime.UtcNow,
            UpdatedAt = DateTime.UtcNow
        };

        _db.SalesVisaApplications.Add(booking);
        await _db.SaveChangesAsync(transactionCt);

        var applicantResponses = new List<VisaApplicantResponse>(applicantsSlice.Count);

        foreach (var appReq in applicantsSlice)
        {
            if (appReq.FName == "TriggerRollbackException")
            {
                throw new InvalidOperationException("Test-only rollback trigger.");
            }

            var isInhouse = appReq.IsInhouse;
            var expectedCost = isInhouse ? 0m : appReq.ExpectedSupplierCost;
            var appProfit = isInhouse ? 0m : Math.Max(0m, appReq.Amount - expectedCost);

            if (!isInhouse && appProfit > 0m)
            {
                totalProfit += appProfit;
            }
            totalExpectedSupplierCost += expectedCost;

            var applicant = new SalesVisaApplicant
            {
                SalesVisaApplicationId = booking.Id,
                Prefix = string.IsNullOrWhiteSpace(appReq.Prefix) ? null : appReq.Prefix.Trim(),
                FName = string.IsNullOrWhiteSpace(appReq.FName) ? null : appReq.FName.Trim(),
                LName = string.IsNullOrWhiteSpace(appReq.LName) ? null : appReq.LName.Trim(),
                Dob = appReq.Dob,
                Nationality = string.IsNullOrWhiteSpace(appReq.Nationality) ? null : appReq.Nationality.Trim(),
                CareOf = string.IsNullOrWhiteSpace(appReq.CareOf) ? null : appReq.CareOf.Trim(),
                ContactNo = string.IsNullOrWhiteSpace(appReq.ContactNo) ? string.Empty : appReq.ContactNo.Trim(),
                EmailId = string.IsNullOrWhiteSpace(appReq.EmailId) ? string.Empty : appReq.EmailId.Trim(),
                PassportNo = string.IsNullOrWhiteSpace(appReq.PassportNo) ? null : appReq.PassportNo.Trim(),
                PassportCopy = appReq.PassportCopy,
                IqamaHotelNo = appReq.IqamaHotelNo,
                BankDoc = appReq.BankDoc,
                PayableAmount = appReq.Amount,
                UnpaidAmount = methodLower == "credit" ? appReq.Amount : 0m,
                SupplierCost = expectedCost,
                ExpectedSupplierCost = expectedCost,
                Profit = appProfit,
                IsInhouse = isInhouse,
                BankId = request.BankId,
                BankName = request.BankName,
                PaymentMethod = request.PaymentMethod,
                PaymentStatus = "success",
                PaymentProof = request.PaymentProof,
                PaymentReference = request.PaymentReference,
                GovtFeeStatus = "pending",
                CreatedAt = DateTime.UtcNow,
                UpdatedAt = DateTime.UtcNow
            };

            _db.SalesVisaApplicants.Add(applicant);
            await _db.SaveChangesAsync(transactionCt);

            applicantResponses.Add(new VisaApplicantResponse(
                applicant.Id,
                applicant.Prefix,
                applicant.FName,
                applicant.LName,
                applicant.Dob,
                applicant.Nationality,
                applicant.CareOf,
                applicant.ContactNo,
                applicant.EmailId,
                applicant.PassportNo,
                applicant.IqamaHotelNo,
                applicant.PayableAmount,
                applicant.ExpectedSupplierCost,
                applicant.Profit,
                applicant.IsInhouse,
                applicant.PaymentMethod,
                applicant.PaymentStatus,
                applicant.PaymentProof,
                applicant.PaymentReference,
                applicant.BankId,
                applicant.BankName,
                applicant.PassportCopy,
                applicant.BankDoc
            ));
        }

        booking.ExpectedSupplierCost = totalExpectedSupplierCost;
        booking.Profit = isInhouseBooking ? 0m : totalProfit;
        _db.Entry(booking).State = EntityState.Modified;
        await _db.SaveChangesAsync(transactionCt);

        if (methodLower is "credit" or "wallet")
        {
            var creditRequest = new TexasPortal.Contracts.Sales.Accounts.CreditBookingRequest(
                BookingId: booking.Id.ToString(),
                BookingNumber: docNo,
                BookingModule: "Visa",
                HeadId: (targetHeadId ?? agentId) ?? 0,
                HeadType: clientTypeLower == "agent" ? "Agent" : "Customer",
                SalesmanId: currentUserId,
                TotalAmount: totalPayable,
                CreditTerm: "Days30",
                AutoApplyBalance: true,
                IdempotencyKey: itemIdempotencyKey,
                Remarks: $"Credit Sale for Visa Booking #{docNo}"
            );

            var creditRes = await _customerAccountCommandService.AuthorizeAndProcessCreditBookingAsync(creditRequest, transactionCt);
            booking.PaymentStatus = creditRes.PaymentStatus;
            _db.Entry(booking).State = EntityState.Modified;
        }
        else if (clientTypeLower == "customer" && targetHeadId.HasValue)
        {
            var appNames = applicantsSlice
                .Select(a => ((a.FName ?? "") + " " + (a.LName ?? "")).Trim())
                .Where(n => !string.IsNullOrEmpty(n))
                .ToList();
            var applicantDisplay = appNames.Count switch
            {
                0 => "Applicant",
                1 => appNames[0],
                2 => $"{appNames[0]}, {appNames[1]}",
                _ => $"{appNames[0]} (+{appNames.Count - 1} more)"
            };

            var visaDesc = !string.IsNullOrWhiteSpace(countryName)
                ? $"Visa Application #{booking.Id}: {applicantDisplay} - {countryName} ({request.VisaPackName})"
                : $"Visa Application #{booking.Id}: {applicantDisplay} ({request.VisaPackName})";

            var ledger = new HeadLedger
            {
                HeadId = targetHeadId.Value,
                ServiceType = "Visa",
                ServiceId = booking.Id,
                Debit = totalPayable,
                Credit = 0m,
                Description = visaDesc,
                CreatedAt = DateTime.UtcNow
            };
            _db.HeadLedgers.Add(ledger);
            await _db.SaveChangesAsync(transactionCt);
        }

        await _profitService.CreateEstimatedProfitRecordAsync(
            salesmanId: currentUserId,
            bookingType: "Visa",
            bookingId: booking.Id,
            documentNumber: docNo,
            payableAmount: totalPayable,
            estimatedSupplierCost: totalExpectedSupplierCost,
            isInhouse: isInhouseBooking,
            bookingCreatedAt: booking.CreatedAt ?? DateTime.UtcNow,
            ct: transactionCt);

        if (methodLower == "cash")
        {
            var cashAffected = await _db.CashInHands
                .Where(c => c.UserId == currentUserId)
                .ExecuteUpdateAsync(
                    s => s
                        .SetProperty(c => c.Amount, c => c.Amount + totalPayable)
                        .SetProperty(c => c.UpdatedAt, DateTime.UtcNow),
                    transactionCt);

            if (cashAffected == 0)
            {
                _db.CashInHands.Add(new CashInHand
                {
                    UserId = currentUserId,
                    Amount = totalPayable,
                    UpdatedAt = DateTime.UtcNow
                });
                await _db.SaveChangesAsync(transactionCt);
            }
        }

        await _salesEntriesNotificationService.PublishBookingCreatedAsync(
            referenceType: ReferenceTypes.Visa,
            bookingId: booking.Id,
            headId: targetHeadId,
            agentId: agentId,
            cancellationToken: transactionCt);

        if (targetHeadId.HasValue)
        {
            await _outstandingNotificationService.PublishOutstandingChangedAsync(
                referenceType: ReferenceTypes.Visa,
                referenceId: booking.Id.ToString(),
                ownerId: targetHeadId.Value,
                ownerType: "customer",
                cancellationToken: transactionCt);
        }
        else if (agentId.HasValue)
        {
            await _outstandingNotificationService.PublishOutstandingChangedAsync(
                referenceType: ReferenceTypes.Visa,
                referenceId: booking.Id.ToString(),
                ownerId: agentId.Value,
                ownerType: "agent",
                cancellationToken: transactionCt);
        }

        await _operationalQueueNotificationService.PublishOperationalQueueChangedAsync(
            referenceType: ReferenceTypes.Visa,
            referenceId: booking.Id.ToString(),
            queueType: "visa",
            includeOperationsRole: true,
            cancellationToken: transactionCt);

        await _db.SaveChangesAsync(transactionCt);

        if (sendEmailNotification)
        {
            await TexasPortal.Application.Sales.Notifications.NotificationHelper.SendHeadEmailNotificationAsync(
                _db, targetHeadId, agentId, "visa_application", booking.Id, "submitted", totalPayable,
                $"{request.VisaPackName} ({applicantsSlice.Count} applicant(s))", transactionCt, docNo, isCreation: true, country: countryName);
        }

        return new VisaBookingResponse(
            booking.Id,
            booking.DocumentNumber,
            booking.UserId,
            booking.CountryId,
            booking.VisaPackId,
            booking.VisaPackName,
            booking.ClientType ?? "customer",
            booking.Agent,
            booking.AgentId,
            booking.HeadId,
            booking.PaymentStatus,
            booking.ProcessingStatus,
            booking.PayableAmount,
            booking.ExpectedSupplierCost,
            booking.Profit,
            booking.SupplierId,
            booking.SupplierName,
            applicantResponses,
            booking.CreatedAt ?? DateTime.UtcNow,
            booking.Narration,
            booking.VisaGroupId,
            booking.GroupTotalCount,
            booking.GroupSequence
        );
    }

    private static string GetSha256Hash(string input)
    {
        var bytes = SHA256.HashData(Encoding.UTF8.GetBytes(input));
        var builder = new StringBuilder();
        foreach (var b in bytes)
        {
            builder.Append(b.ToString("x2"));
        }
        return builder.ToString();
    }
}
