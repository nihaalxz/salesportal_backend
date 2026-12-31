using Microsoft.EntityFrameworkCore;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using TexasPortal.Application.Common.Interfaces;
using TexasPortal.Application.Persistence;
using TexasPortal.Application.Sales.Queries;
using TexasPortal.Application.Sales.Receipts;
using TexasPortal.Application.Sales.Services;
using TexasPortal.Contracts.Notifications;
using TexasPortal.Domain.Entities;
using TexasPortal.Domain.Enums;

namespace TexasPortal.Application.Sales;

public record RejectVisaResult(
    bool Success,
    long VisaId,
    string Status,
    decimal PayableAmount,
    decimal GovernmentFeesPaid,
    decimal RejectionFee,
    decimal BalanceAdjustment,
    decimal PreviousBalance,
    decimal NewBalance,
    string? ErrorMessage = null
);

public record DealCancelBookingResult(
    bool Success,
    int StatusCode,
    string ServiceType,
    long EntityId,
    string? DocumentNumber,
    string ProcessingStatus,
    bool OperationClosed,
    decimal RecreditedAmount,
    string? RecipientType,
    long? RecipientId,
    string? Message = null,
    decimal ApprovedSupplierCost = 0m,
    decimal AdditionalDeduction = 0m,
    bool IsDealClosed = false
);

public record OperatorCompleteVisaWorkResult(
    bool Success,
    int StatusCode,
    long VisaId,
    string? DocumentNumber,
    string ProcessingStatus,
    decimal ApprovedInitialFee,
    string? Message = null
);

public record MarkVisaRejectPendingResult(
    bool Success,
    int StatusCode,
    long VisaId,
    string? DocumentNumber,
    string ProcessingStatus,
    string? Message = null
);

public record MarkVisaGovtPortalProcessingResult(
    bool Success,
    int StatusCode,
    long VisaId,
    string? DocumentNumber,
    string ProcessingStatus,
    string? Message = null
);

public record MarkVisaPrintedResult(
    bool Success,
    int StatusCode,
    long VisaId,
    string? DocumentNumber,
    string ProcessingStatus,
    string? Message = null
);

public record MarkVisaNeedsCorrectionResult(
    bool Success,
    int StatusCode,
    long VisaId,
    string? DocumentNumber,
    string ProcessingStatus,
    string? Message = null
);

public record UpdateVisaPayableAmountResult(
    bool Found,
    long Id,
    decimal PayableAmount,
    decimal Profit,
    decimal OldPayableAmount,
    decimal BalanceAdjustment,
    string AdjustmentDirection
);

public class ApplicationFile
{
    public Stream Stream { get; set; } = null!;
    public string FileName { get; set; } = null!;
    public string ContentType { get; set; } = null!;
}

public class GovtFeeServiceInput
{
    public decimal Amount { get; set; }
    public string TransactionNo { get; set; } = null!;
    public string? GovtFeeDescription { get; set; }
    public string? ExistingPaymentProof { get; set; }
    public ApplicationFile? PaymentProof { get; set; }
}

public interface IOperationsWriteService
{
    Task<bool> UpdateVisaIdAsync(long firstApplicantId, string visaAppId, List<GovtFeeServiceInput> govtFees, long processedBy, CancellationToken ct);
    Task<bool> EditVisaIdAsync(long firstApplicantId, string visaAppId, long processedBy, CancellationToken ct);
    Task<bool> ApproveVisaAsync(long id, ApplicationFile? visaDoc, string? note, long processedBy, CancellationToken ct);
    Task<RejectVisaResult> RejectVisaAsync(long id, ApplicationFile? rejectionDoc, string note, string? refundNote, decimal rejectionFee, decimal? payableAmount, long processedBy, CancellationToken ct);
    
    Task<bool> ProcessVfsAsync(long id, List<GovtFeeServiceInput> govtFees, long processedBy, CancellationToken ct);
    Task<bool> UpdateVfsScheduleAsync(long id, DateTime appointmentDate, string appointmentTime, string? description, long processedBy, CancellationToken ct);
    Task<bool> UpdateVfsRefAsync(long id, long processedBy, CancellationToken ct);
    Task<bool> UpdateVfsStatusAsync(long id, string status, ApplicationFile? vfsDoc, ApplicationFile? verifiedReceipt, ApplicationFile? rejectedReceipt, long processedBy, CancellationToken ct);

    Task<bool> ProcessHolidayAsync(long id, List<GovtFeeServiceInput> govtFees, long processedBy, CancellationToken ct);
    Task<bool> UpdateHolidayStatusAsync(long id, string status, long processedBy, CancellationToken ct);
    Task<bool> UpdateHolidayRefAsync(long id, long processedBy, CancellationToken ct);
    Task<bool> UploadHolidayDocsAsync(long id, List<KeyValuePair<string, ApplicationFile>> documents, CancellationToken ct);

    Task<bool> UpdateReceiptPaymentStatusAsync(long id, string status, CancellationToken ct);
    Task<bool> DeleteHeadAsync(long id, CancellationToken ct = default);
    Task<DealCancelBookingResult> DealCancelBookingAsync(string serviceType, long id, long processedBy, string? reason, CancellationToken ct = default);
    Task<DealCancelBookingResult> DealCancelBookingAsync(string serviceType, long id, long processedBy, string? reason, decimal additionalDeduction, CancellationToken ct = default);
    Task<OperatorCompleteVisaWorkResult> CompleteOperatorVisaWorkAsync(long id, long processedBy, CancellationToken ct = default);
    Task<bool> ReconcileVisaFeesOnlyAsync(string bookingIdOrRef, CancellationToken ct = default);
    Task<bool> TryAutoCompleteOperatorVisaWorkAsync(string bookingIdOrRef, CancellationToken ct = default);
    Task<MarkVisaGovtPortalProcessingResult> MarkVisaGovtPortalProcessingAsync(long id, long processedBy, CancellationToken ct = default);
    Task<MarkVisaPrintedResult> MarkVisaPrintedAsync(long id, string? note, long processedBy, CancellationToken ct = default);
    Task<MarkVisaRejectPendingResult> MarkVisaRejectPendingAsync(long id, string? note, long processedBy, CancellationToken ct = default);
    Task<MarkVisaNeedsCorrectionResult> MarkVisaNeedsCorrectionAsync(long id, string? note, long processedBy, CancellationToken ct = default);
    Task<UpdateVisaPayableAmountResult> UpdateVisaPayableAmountAsync(long id, decimal newPayable, CancellationToken ct = default);
}

public sealed class OperationsWriteService : IOperationsWriteService
{
    private readonly ISalesPortalDbContext _db;
    private readonly IOperationalQueueNotificationService _operationalQueueNotificationService;
    private readonly ISupplierCostReconciliationService _reconciliationService;
    private readonly ILedgerNotificationService _ledgerNotificationService;
    private readonly IWalletNotificationService _walletNotificationService;
    private readonly TexasPortal.Application.Sales.Profit.ISalesmanProfitService _profitService;
    private readonly IAgentsApiClient _agentsApiClient;
    private readonly TexasPortal.Application.Sales.Accounts.ICustomerAccountCommandService _customerAccountCommandService;
    private readonly IOutstandingNotificationService _outstandingNotificationService;

    public OperationsWriteService(
        ISalesPortalDbContext db,
        IOperationalQueueNotificationService operationalQueueNotificationService,
        ISupplierCostReconciliationService reconciliationService,
        ILedgerNotificationService ledgerNotificationService,
        IWalletNotificationService walletNotificationService,
        TexasPortal.Application.Sales.Profit.ISalesmanProfitService profitService,
        IAgentsApiClient agentsApiClient,
        TexasPortal.Application.Sales.Accounts.ICustomerAccountCommandService customerAccountCommandService,
        IOutstandingNotificationService outstandingNotificationService)
    {
        _db = db;
        _operationalQueueNotificationService = operationalQueueNotificationService;
        _reconciliationService = reconciliationService;
        _ledgerNotificationService = ledgerNotificationService;
        _walletNotificationService = walletNotificationService;
        _profitService = profitService;
        _agentsApiClient = agentsApiClient;
        _customerAccountCommandService = customerAccountCommandService;
        _outstandingNotificationService = outstandingNotificationService;
    }

    private async Task<string?> SaveFileAsync(ApplicationFile? file, string folder, CancellationToken ct)
    {
        if (file == null || file.Stream == null) return null;

        var webRoot = Path.Combine(Directory.GetCurrentDirectory(), "wwwroot");
        var uploadsFolder = Path.Combine(webRoot, "uploads", folder);
        if (!Directory.Exists(uploadsFolder))
        {
            Directory.CreateDirectory(uploadsFolder);
        }

        var extension = Path.GetExtension(file.FileName);
        var fileName = $"{Guid.NewGuid()}{extension}";
        var filePath = Path.Combine(uploadsFolder, fileName);

        using (var stream = new FileStream(filePath, FileMode.Create))
        {
            await file.Stream.CopyToAsync(stream, ct);
        }

        return $"/uploads/{folder}/{fileName}";
    }

    public async Task<bool> UpdateVisaIdAsync(long firstApplicantId, string visaAppId, List<GovtFeeServiceInput> govtFees, long processedBy, CancellationToken ct)
    {
        var applicant = await _db.SalesVisaApplicants.FirstOrDefaultAsync(x => x.Id == firstApplicantId, ct);
        if (applicant == null) return false;

        var booking = await _db.SalesVisaApplications.FirstOrDefaultAsync(x => x.Id == applicant.SalesVisaApplicationId, ct);
        if (booking == null) return false;

        var allApplicants = await _db.SalesVisaApplicants
            .Where(x => x.SalesVisaApplicationId == booking.Id)
            .ToListAsync(ct);

        foreach (var app in allApplicants)
        {
            app.VisaAppId = visaAppId;
            app.GovtFeeReference = visaAppId;
            app.ProcessedBy = processedBy;
            app.UpdatedAt = DateTime.UtcNow;
        }

        if (!string.Equals(booking.ProcessingStatus, "approved", StringComparison.OrdinalIgnoreCase) &&
            !string.Equals(booking.ProcessingStatus, "completed", StringComparison.OrdinalIgnoreCase))
        {
            booking.ProcessingStatus = "under review";
        }
        booking.UpdatedAt = DateTime.UtcNow;

        foreach (var fee in govtFees)
        {
            var path = await SaveFileAsync(fee.PaymentProof, "govt_fee_proofs", ct);
            _db.SalesVisaGovtFees.Add(new SalesVisaGovtFee
            {
                SalesVisaApplicantId = firstApplicantId,
                Amount = fee.Amount,
                Description = fee.GovtFeeDescription,
                PaymentReference = fee.TransactionNo,
                Status = "recorded",
                PaymentProof = path ?? fee.ExistingPaymentProof,
                CreatedAt = DateTime.UtcNow,
                UpdatedAt = DateTime.UtcNow
            });
        }

        await _operationalQueueNotificationService.PublishOperationalQueueChangedAsync(
            referenceType: ReferenceTypes.Visa,
            referenceId: booking.Id.ToString(),
            queueType: "visa",
            includeOperationsRole: true,
            cancellationToken: ct);

        await _db.SaveChangesAsync(ct);

        await TexasPortal.Application.Sales.Notifications.NotificationHelper.SendHeadEmailNotificationAsync(
            _db, booking.HeadId, booking.AgentId, "visa_application", booking.Id, "under review", booking.PayableAmount,
            $"Visa App ID/Ref assigned: {visaAppId} ({booking.VisaPackName})", ct, booking.DocumentNumber, isCreation: false);

        return true;
    }

    public async Task<bool> EditVisaIdAsync(long firstApplicantId, string visaAppId, long processedBy, CancellationToken ct)
    {
        var applicant = await _db.SalesVisaApplicants.FirstOrDefaultAsync(x => x.Id == firstApplicantId, ct);
        if (applicant == null) return false;

        var allApplicants = await _db.SalesVisaApplicants
            .Where(x => x.SalesVisaApplicationId == applicant.SalesVisaApplicationId)
            .ToListAsync(ct);

        foreach (var app in allApplicants)
        {
            app.VisaAppId = visaAppId;
            app.GovtFeeReference = visaAppId;
            app.ProcessedBy = processedBy;
            app.UpdatedAt = DateTime.UtcNow;
        }

        await _db.SaveChangesAsync(ct);
        return true;
    }

    public async Task<bool> ApproveVisaAsync(long id, ApplicationFile? visaDoc, string? note, long processedBy, CancellationToken ct)
    {
        var booking = await _db.SalesVisaApplications.FirstOrDefaultAsync(x => x.Id == id, ct);
        if (booking == null) return false;

        var path = await SaveFileAsync(visaDoc, "visa_documents", ct);

        booking.ProcessingStatus = "approved";
        if (!string.IsNullOrWhiteSpace(path)) booking.VisaDocument = path;
        booking.ApprovalNote = note;
        booking.UpdatedAt = DateTime.UtcNow;

        await _operationalQueueNotificationService.PublishOperationalQueueChangedAsync(
            referenceType: ReferenceTypes.Visa,
            referenceId: booking.Id.ToString(),
            queueType: "visa",
            includeOperationsRole: true,
            cancellationToken: ct);

        await _db.SaveChangesAsync(ct);

        await TexasPortal.Application.Sales.Notifications.NotificationHelper.CreateStatusChangedNotificationAsync(
            _db, booking.UserId, "visa_application", id, "approved", booking.PayableAmount,
            $"{booking.VisaPackName}", ct, booking.DocumentNumber);

        return true;
    }

    public async Task<RejectVisaResult> RejectVisaAsync(
        long id,
        ApplicationFile? rejectionDoc,
        string note,
        string? refundNote,
        decimal rejectionFee,
        decimal? payableAmount,
        long processedBy,
        CancellationToken ct)
    {
        var booking = await _db.SalesVisaApplications
            .Include(v => v.Applicants)
            .FirstOrDefaultAsync(x => x.Id == id, ct);

        if (booking == null)
        {
            return new RejectVisaResult(false, id, "not_found", 0m, 0m, rejectionFee, 0m, 0m, 0m, "Visa application not found.");
        }

        bool isAgent = string.Equals(booking.ClientType, "agent", StringComparison.OrdinalIgnoreCase) ||
                       (!booking.HeadId.HasValue && booking.AgentId.HasValue);

        Head? head = null;
        if (booking.HeadId.HasValue)
        {
            head = await _db.Heads.FirstOrDefaultAsync(h => h.Id == booking.HeadId.Value, ct);
        }

        if (payableAmount.HasValue && payableAmount.Value >= 0m)
        {
            booking.PayableAmount = payableAmount.Value;
        }

        var applicantIds = booking.Applicants.Select(a => a.Id).ToList();
        var localFees = await _db.SalesVisaGovtFees
            .Where(g => applicantIds.Contains(g.SalesVisaApplicantId))
            .ToListAsync(ct);

        var reconciledFeesInput = localFees.Select(f => new ReconciledFeeItem(
            f.Id, f.Amount, f.Description, f.PaymentReference, f.Status
        )).ToList();

        try
        {
            await _reconciliationService.ReconcileVisaFeesAsync(booking.Id, reconciledFeesInput, ct);
            localFees = await _db.SalesVisaGovtFees
                .Where(g => applicantIds.Contains(g.SalesVisaApplicantId))
                .ToListAsync(ct);
        }
        catch
        {
            // Fall back to existing local fees if external call is unavailable
        }

        decimal actuallyPaidGovtFees = localFees
            .Where(g => string.Equals(g.Status, "verified", StringComparison.OrdinalIgnoreCase) ||
                        string.Equals(g.Status, "paid", StringComparison.OrdinalIgnoreCase) ||
                        g.AccountsPaymentId != null)
            .Sum(g => g.Amount);

        decimal balanceAdjustment = Math.Max(0m, booking.PayableAmount - actuallyPaidGovtFees - rejectionFee);

        decimal previousBalance = head?.Balance ?? 0m;
        if (isAgent && booking.AgentId.HasValue)
        {
            try
            {
                var agentInfo = await _agentsApiClient.GetAgentByIdAsync(booking.AgentId.Value, ct);
                if (agentInfo != null)
                {
                    previousBalance = agentInfo.Wallet;
                }
            }
            catch
            {
                // Fall back gracefully if accounts portal lookup unavailable
            }
        }

        if (string.Equals(booking.ProcessingStatus, "rejected", StringComparison.OrdinalIgnoreCase))
        {
            return new RejectVisaResult(
                Success: true,
                VisaId: id,
                Status: "rejected",
                PayableAmount: booking.PayableAmount,
                GovernmentFeesPaid: actuallyPaidGovtFees,
                RejectionFee: booking.RejectionFee,
                BalanceAdjustment: 0m,
                PreviousBalance: previousBalance,
                NewBalance: previousBalance
            );
        }

        if (!isAgent && booking.HeadId.HasValue && head == null)
        {
            return new RejectVisaResult(false, id, booking.ProcessingStatus, booking.PayableAmount, actuallyPaidGovtFees, rejectionFee, 0m, 0m, 0m, "Associated Customer Head account not found.");
        }

        var strategy = _db.Database.CreateExecutionStrategy();
        return await strategy.ExecuteAsync(async () =>
        {
            using var tx = await _db.Database.BeginTransactionAsync(ct);
            try
            {
                var path = await SaveFileAsync(rejectionDoc, "rejection_documents", ct);

                if (head != null && balanceAdjustment > 0m)
                {
                    await _customerAccountCommandService.ProcessRefundAsync(
                        head.Id,
                        balanceAdjustment,
                        booking.DocumentNumber,
                        processedBy,
                        $"Refund for visa application {booking.DocumentNumber}. Payable: {booking.PayableAmount:N3} BHD. Government/Supplier Fees Paid: {actuallyPaidGovtFees:N3} BHD. Rejection Fee: {rejectionFee:N3} BHD. Balance Adjustment: {balanceAdjustment:N3} BHD.",
                        ct: ct);

                    var ledger = new HeadLedger
                    {
                        HeadId = head.Id,
                        ServiceType = "visa_application_rejection",
                        ServiceId = booking.Id,
                        Debit = 0m,
                        Credit = balanceAdjustment,
                        Description = TruncateLedgerDescription($"Refund for visa application {booking.DocumentNumber}. Payable: {booking.PayableAmount:N3} BHD. Government/Supplier Fees Paid: {actuallyPaidGovtFees:N3} BHD. Rejection Fee: {rejectionFee:N3} BHD. Balance Adjustment: {balanceAdjustment:N3} BHD."),
                        CreatedAt = DateTime.UtcNow
                    };
                    _db.HeadLedgers.Add(ledger);
                }

                booking.ProcessingStatus = "rejected";
                if (!string.IsNullOrEmpty(path)) booking.RejectionDocument = path;
                if (!string.IsNullOrWhiteSpace(note)) booking.RejectionNote = note.Trim();
                if (!string.IsNullOrWhiteSpace(refundNote) || !string.IsNullOrWhiteSpace(booking.RefundNote)) booking.RefundNote = refundNote;
                booking.RejectionFee = rejectionFee;
                booking.ExpectedSupplierCost = actuallyPaidGovtFees;
                booking.Profit = rejectionFee;
                booking.UpdatedAt = DateTime.UtcNow;

                if (booking.Applicants != null && booking.Applicants.Count > 0)
                {
                    decimal appCost = actuallyPaidGovtFees / booking.Applicants.Count;
                    decimal appProfit = rejectionFee / booking.Applicants.Count;
                    foreach (var app in booking.Applicants)
                    {
                        app.ExpectedSupplierCost = appCost;
                        app.Profit = appProfit;
                    }
                }

                await _db.SaveChangesAsync(ct);
                await _profitService.RecordRejectionProfitAsync(booking.Id, rejectionFee, ct);
                await tx.CommitAsync(ct);

                decimal newBalance = previousBalance;

                if (head != null && balanceAdjustment > 0m)
                {
                    newBalance = head.Balance;

                    await _ledgerNotificationService.PublishLedgerChangedAsync(
                        referenceType: ReferenceTypes.Visa,
                        referenceId: booking.Id.ToString(),
                        headId: head.Id,
                        cancellationToken: ct);

                    await _walletNotificationService.PublishWalletChangedAsync(
                        referenceType: ReferenceTypes.Visa,
                        referenceId: booking.Id.ToString(),
                        ownerId: head.Id,
                        ownerType: head.Type,
                        cancellationToken: ct);

                    await _outstandingNotificationService.PublishOutstandingChangedAsync(
                        referenceType: ReferenceTypes.Visa,
                        referenceId: booking.Id.ToString(),
                        ownerId: head.Id,
                        ownerType: "customer",
                        cancellationToken: ct);
                }
                else if (isAgent && booking.AgentId.HasValue && balanceAdjustment > 0m)
                {
                    try
                    {
                        await _agentsApiClient.CreditAgentWalletAsync(
                            booking.AgentId.Value,
                            balanceAdjustment,
                            $"Refund for visa application {booking.DocumentNumber}. Payable: {booking.PayableAmount:N3} BHD. Government/Supplier Fees Paid: {actuallyPaidGovtFees:N3} BHD. Rejection Fee: {rejectionFee:N3} BHD. Balance Adjustment: {balanceAdjustment:N3} BHD.",
                            ct);
                        newBalance = previousBalance + balanceAdjustment;
                    }
                    catch
                    {
                        // Credit wallet call non-blocking to local booking status update
                    }

                    await _walletNotificationService.PublishWalletChangedAsync(
                        referenceType: ReferenceTypes.Visa,
                        referenceId: booking.Id.ToString(),
                        ownerId: booking.AgentId.Value,
                        ownerType: "agent",
                        cancellationToken: ct);
                }

                await _operationalQueueNotificationService.PublishOperationalQueueChangedAsync(
                    referenceType: ReferenceTypes.Visa,
                    referenceId: booking.Id.ToString(),
                    queueType: "visa",
                    includeOperationsRole: true,
                    cancellationToken: ct);

                await TexasPortal.Application.Sales.Notifications.NotificationHelper.CreateStatusChangedNotificationAsync(
                    _db, booking.UserId, "visa_application", id, "rejected", booking.PayableAmount,
                    $"{booking.VisaPackName}", ct, booking.DocumentNumber);

                return new RejectVisaResult(
                    Success: true,
                    VisaId: id,
                    Status: "rejected",
                    PayableAmount: booking.PayableAmount,
                    GovernmentFeesPaid: actuallyPaidGovtFees,
                    RejectionFee: rejectionFee,
                    BalanceAdjustment: balanceAdjustment,
                    PreviousBalance: previousBalance,
                    NewBalance: newBalance
                );
            }
            catch (Exception ex)
            {
                await tx.RollbackAsync(ct);
                return new RejectVisaResult(false, id, booking.ProcessingStatus, booking.PayableAmount, actuallyPaidGovtFees, rejectionFee, 0m, previousBalance, previousBalance, ex.Message);
            }
        });
    }

    public async Task<bool> ProcessVfsAsync(long id, List<GovtFeeServiceInput> govtFees, long processedBy, CancellationToken ct)
    {
        var booking = await _db.VfsAppointments.FirstOrDefaultAsync(x => x.Id == id, ct);
        if (booking == null) return false;

        if (!string.Equals(booking.ProcessingStatus, "approved", StringComparison.OrdinalIgnoreCase) &&
            !string.Equals(booking.ProcessingStatus, "completed", StringComparison.OrdinalIgnoreCase))
        {
            booking.ProcessingStatus = "under review";
        }
        booking.UpdatedAt = DateTime.UtcNow;

        foreach (var fee in govtFees)
        {
            var path = await SaveFileAsync(fee.PaymentProof, "govt_fee_proofs", ct);
            _db.VfsAppointmentGovtFees.Add(new VfsAppointmentGovtFee
            {
                VfsAppointmentId = id,
                Amount = fee.Amount,
                PaymentReference = fee.TransactionNo,
                Status = "recorded",
                PaymentProof = path ?? fee.ExistingPaymentProof,
                CreatedAt = DateTime.UtcNow,
                UpdatedAt = DateTime.UtcNow
            });
        }

        await _operationalQueueNotificationService.PublishOperationalQueueChangedAsync(
            referenceType: ReferenceTypes.Vfs,
            referenceId: booking.Id.ToString(),
            queueType: "vfs",
            includeOperationsRole: true,
            cancellationToken: ct);

        await _db.SaveChangesAsync(ct);
        return true;
    }

    public async Task<bool> UpdateVfsScheduleAsync(long id, DateTime appointmentDate, string appointmentTime, string? description, long processedBy, CancellationToken ct)
    {
        var booking = await _db.VfsAppointments.FirstOrDefaultAsync(x => x.Id == id, ct);
        if (booking == null) return false;

        booking.AppointmentDate = appointmentDate;
        if (TimeSpan.TryParse(appointmentTime, out var parsedTime))
        {
            booking.AppointmentTime = parsedTime;
        }
        booking.VfsReceipt = description;
        booking.UpdatedAt = DateTime.UtcNow;

        await _db.SaveChangesAsync(ct);

        await TexasPortal.Application.Sales.Notifications.NotificationHelper.SendHeadEmailNotificationAsync(
            _db, booking.HeadId, booking.AgentId, "vfs_appointment", booking.Id, "scheduled", booking.PayableAmount,
            $"Appointment Scheduled: {appointmentDate:yyyy-MM-dd} {appointmentTime}. {description}", ct, booking.DocumentNumber, isCreation: false);

        return true;
    }

    public async Task<bool> UpdateVfsRefAsync(long id, long processedBy, CancellationToken ct)
    {
        var booking = await _db.VfsAppointments.FirstOrDefaultAsync(x => x.Id == id, ct);
        if (booking == null) return false;

        booking.UpdatedAt = DateTime.UtcNow;

        await _db.SaveChangesAsync(ct);
        return true;
    }

    public async Task<bool> UpdateVfsStatusAsync(long id, string status, ApplicationFile? vfsDoc, ApplicationFile? verifiedReceipt, ApplicationFile? rejectedReceipt, long processedBy, CancellationToken ct)
    {
        var booking = await _db.VfsAppointments.FirstOrDefaultAsync(x => x.Id == id, ct);
        if (booking == null) return false;

        var normalizedStatus = status.ToLower();
        booking.ProcessingStatus = normalizedStatus;
        if (TexasPortal.Application.Sales.Services.BookingProcessingStatusPolicy.IsDealCancelledStatus(normalizedStatus))
        {
            booking.IsDealClosed = true;
        }

        if (normalizedStatus == "completed")
        {
            var vfsDocPath = await SaveFileAsync(vfsDoc, "vfs_documents", ct);
            var receiptPath = await SaveFileAsync(verifiedReceipt, "verified_receipts", ct);
            
            booking.PassportCopy = vfsDocPath;
            booking.VfsReceipt = receiptPath;
        }
        else if (normalizedStatus == "cancelled")
        {
            var cancelReceiptPath = await SaveFileAsync(rejectedReceipt, "rejected_receipts", ct);
            booking.VfsReceipt = cancelReceiptPath;
        }

        booking.UpdatedAt = DateTime.UtcNow;
        await _operationalQueueNotificationService.PublishOperationalQueueChangedAsync(
            referenceType: ReferenceTypes.Vfs,
            referenceId: booking.Id.ToString(),
            queueType: "vfs",
            includeOperationsRole: true,
            cancellationToken: ct);

        await _db.SaveChangesAsync(ct);

        await TexasPortal.Application.Sales.Notifications.NotificationHelper.CreateStatusChangedNotificationAsync(
            _db, booking.CreatedBy, "vfs_appointment", id, normalizedStatus, booking.PayableAmount,
            $"{booking.Name} - {booking.Country}", ct, booking.DocumentNumber);

        return true;
    }

    public async Task<bool> ProcessHolidayAsync(long id, List<GovtFeeServiceInput> govtFees, long processedBy, CancellationToken ct)
    {
        var booking = await _db.HolidayPackages.FirstOrDefaultAsync(x => x.Id == id, ct);
        if (booking == null) return false;

        if (!string.Equals(booking.ProcessingStatus, "approved", StringComparison.OrdinalIgnoreCase) &&
            !string.Equals(booking.ProcessingStatus, "completed", StringComparison.OrdinalIgnoreCase))
        {
            booking.ProcessingStatus = "under review";
        }
        booking.UpdatedAt = DateTime.UtcNow;

        foreach (var fee in govtFees)
        {
            var path = await SaveFileAsync(fee.PaymentProof, "govt_fee_proofs", ct);
            _db.HolidayPackageGovtFees.Add(new HolidayPackageGovtFee
            {
                HolidayPackageId = id,
                Amount = fee.Amount,
                PaymentReference = fee.TransactionNo,
                Status = "recorded",
                PaymentProof = path ?? fee.ExistingPaymentProof,
                CreatedAt = DateTime.UtcNow,
                UpdatedAt = DateTime.UtcNow
            });
        }

        await _operationalQueueNotificationService.PublishOperationalQueueChangedAsync(
            referenceType: ReferenceTypes.Holiday,
            referenceId: booking.Id.ToString(),
            queueType: "holiday",
            includeOperationsRole: true,
            cancellationToken: ct);

        await _db.SaveChangesAsync(ct);
        return true;
    }

    public async Task<bool> UpdateHolidayStatusAsync(long id, string status, long processedBy, CancellationToken ct)
    {
        var booking = await _db.HolidayPackages.FirstOrDefaultAsync(x => x.Id == id, ct);
        if (booking == null) return false;

        var normalizedStatus = status.ToLower();
        booking.ProcessingStatus = normalizedStatus;
        if (TexasPortal.Application.Sales.Services.BookingProcessingStatusPolicy.IsDealCancelledStatus(normalizedStatus))
        {
            booking.IsDealClosed = true;
        }
        booking.UpdatedAt = DateTime.UtcNow;

        await _operationalQueueNotificationService.PublishOperationalQueueChangedAsync(
            referenceType: ReferenceTypes.Holiday,
            referenceId: booking.Id.ToString(),
            queueType: "holiday",
            includeOperationsRole: true,
            cancellationToken: ct);

        await _db.SaveChangesAsync(ct);

        await TexasPortal.Application.Sales.Notifications.NotificationHelper.CreateStatusChangedNotificationAsync(
            _db, booking.CreatedBy, "holiday_package", id, normalizedStatus, booking.PayableAmount,
            $"{booking.PassengerName} - {booking.Country}", ct, booking.DocumentNumber);

        return true;
    }

    public async Task<bool> UpdateHolidayRefAsync(long id, long processedBy, CancellationToken ct)
    {
        var booking = await _db.HolidayPackages.FirstOrDefaultAsync(x => x.Id == id, ct);
        if (booking == null) return false;

        booking.UpdatedAt = DateTime.UtcNow;

        await _db.SaveChangesAsync(ct);
        return true;
    }

    public async Task<bool> UploadHolidayDocsAsync(long id, List<KeyValuePair<string, ApplicationFile>> documents, CancellationToken ct)
    {
        var booking = await _db.HolidayPackages.FirstOrDefaultAsync(x => x.Id == id, ct);
        if (booking == null) return false;

        foreach (var doc in documents)
        {
            var path = await SaveFileAsync(doc.Value, "holiday_documents", ct);
            if (path != null)
            {
                _db.HolidayPackageDocuments.Add(new HolidayPackageDocument
                {
                    HolidayPackageId = id,
                    DocumentPath = path,
                    DocumentType = doc.Key,
                    CreatedAt = DateTime.UtcNow,
                    UpdatedAt = DateTime.UtcNow
                });
            }
        }

        await _db.SaveChangesAsync(ct);
        return true;
    }

    public async Task<bool> UpdateReceiptPaymentStatusAsync(long id, string status, CancellationToken ct)
    {
        var receipt = await _db.Receipts
            .Include(x => x.Head)
            .FirstOrDefaultAsync(x => x.Id == id, ct);
        if (receipt == null) return false;

        if (receipt.Status.Equals("success", StringComparison.OrdinalIgnoreCase))
            return true;

        var oldStatus = receipt.Status;
        receipt.Status = status;
        receipt.UpdatedAt = DateTime.UtcNow;

        if (string.Equals(status, "success", StringComparison.OrdinalIgnoreCase)
            && receipt.HeadId.HasValue
            && receipt.Head != null)
        {
            _db.HeadLedgers.Add(new HeadLedger
            {
                HeadId = receipt.HeadId.Value,
                ServiceType = receipt.Service,
                ServiceId = receipt.Id,
                Description = TruncateLedgerDescription($"Payment approved via Receipt {receipt.ReceiptId}: {receipt.Narration}"),
                Debit = 0,
                Credit = receipt.Amount,
                CreatedAt = DateTime.UtcNow
            });

            await ReceiptAllocationHelper.AllocateReceiptFundsAsync(receipt, receipt.Amount, _db);
        }

        await _db.SaveChangesAsync(ct);

        if (!string.Equals(oldStatus, status, StringComparison.OrdinalIgnoreCase) && receipt.CreatedBy.HasValue)
        {
            await TexasPortal.Application.Sales.Notifications.NotificationHelper.CreateStatusChangedNotificationAsync(
                _db, receipt.CreatedBy.Value, "receipt", id, status, receipt.Amount,
                $"{receipt.Narration}", ct, receipt.DocumentNumber ?? receipt.ReceiptId);
        }

        return true;
    }

    public async Task<bool> DeleteHeadAsync(long id, CancellationToken ct = default)
    {
        var head = await _db.Heads.FirstOrDefaultAsync(h => h.Id == id, ct);
        if (head == null) return false;

        const string sql = @"
BEGIN TRANSACTION;
BEGIN TRY
    DECLARE @HeadId BIGINT = {0};

    DECLARE @VisaIds TABLE (id BIGINT);
    INSERT INTO @VisaIds SELECT id FROM sales_visa_applications WHERE head_id = @HeadId;

    DECLARE @FlightIds TABLE (id BIGINT);
    INSERT INTO @FlightIds SELECT id FROM flight_bookings WHERE head_id = @HeadId;

    DECLARE @HotelIds TABLE (id BIGINT);
    INSERT INTO @HotelIds SELECT id FROM hotel_bookings WHERE head_id = @HeadId;

    DECLARE @HolidayIds TABLE (id BIGINT);
    INSERT INTO @HolidayIds SELECT id FROM holiday_packages WHERE head_id = @HeadId;

    DECLARE @VfsIds TABLE (id BIGINT);
    INSERT INTO @VfsIds SELECT id FROM vfs_appointments WHERE head_id = @HeadId;

    DECLARE @TransportIds TABLE (id BIGINT);
    INSERT INTO @TransportIds SELECT id FROM transportations WHERE head_id = @HeadId;

    DECLARE @OtherIds TABLE (id BIGINT);
    INSERT INTO @OtherIds SELECT id FROM other_services WHERE head_id = @HeadId;

    DECLARE @ReceiptIds TABLE (id BIGINT);
    INSERT INTO @ReceiptIds SELECT id FROM receipts WHERE head_id = @HeadId OR agent_id = @HeadId;

    DECLARE @ReceivableIds TABLE (id BIGINT);
    INSERT INTO @ReceivableIds SELECT Id FROM CreditReceivables WHERE HeadId = @HeadId OR CustomerId = @HeadId OR AgentId = @HeadId;

    DECLARE @QuotationIds TABLE (id BIGINT);
    INSERT INTO @QuotationIds SELECT Id FROM quotations WHERE HeadId = @HeadId;

    -- 1. Delete CreditReceivables children & receipts links
    DELETE FROM BadDebtWriteOffs WHERE ReceivableId IN (SELECT id FROM @ReceivableIds);
    DELETE FROM CreditNotes WHERE ReceivableId IN (SELECT id FROM @ReceivableIds);
    DELETE FROM ReceivableTransactions WHERE ReceivableId IN (SELECT id FROM @ReceivableIds);
    DELETE FROM ReceiptAllocations WHERE ReceivableId IN (SELECT id FROM @ReceivableIds) OR ReceiptId IN (SELECT id FROM @ReceiptIds);
    DELETE FROM ReceivablePayments WHERE ReceivableId IN (SELECT id FROM @ReceivableIds) OR ReceiptId IN (SELECT id FROM @ReceiptIds);
    DELETE FROM CreditReceivables WHERE Id IN (SELECT id FROM @ReceivableIds);

    -- 2. Delete Receipts
    DELETE FROM receipts WHERE id IN (SELECT id FROM @ReceiptIds);

    -- 3. Delete Bookings Children & Profit Records
    -- Visas
    DELETE FROM sales_visa_applicants WHERE sales_visa_application_id IN (SELECT id FROM @VisaIds);
    DELETE FROM sales_visa_govt_fees WHERE sales_visa_application_id IN (SELECT id FROM @VisaIds);
    DELETE FROM salesman_profit_adjustments WHERE ProfitRecordId IN (SELECT Id FROM salesman_profit_records WHERE booking_type = 'Visa' AND booking_id IN (SELECT id FROM @VisaIds));
    DELETE FROM salesman_profit_records WHERE booking_type = 'Visa' AND booking_id IN (SELECT id FROM @VisaIds);
    DELETE FROM sales_visa_applications WHERE id IN (SELECT id FROM @VisaIds);

    -- Flights
    DELETE FROM flight_passengers WHERE flight_booking_id IN (SELECT id FROM @FlightIds);
    DELETE FROM salesman_profit_adjustments WHERE ProfitRecordId IN (SELECT Id FROM salesman_profit_records WHERE booking_type = 'Flight' AND booking_id IN (SELECT id FROM @FlightIds));
    DELETE FROM salesman_profit_records WHERE booking_type = 'Flight' AND booking_id IN (SELECT id FROM @FlightIds);
    DELETE FROM flight_bookings WHERE id IN (SELECT id FROM @FlightIds);

    -- Hotels
    DELETE FROM hotel_guests WHERE hotel_booking_id IN (SELECT id FROM @HotelIds);
    DELETE FROM salesman_profit_adjustments WHERE ProfitRecordId IN (SELECT Id FROM salesman_profit_records WHERE booking_type = 'Hotel' AND booking_id IN (SELECT id FROM @HotelIds));
    DELETE FROM salesman_profit_records WHERE booking_type = 'Hotel' AND booking_id IN (SELECT id FROM @HotelIds));
    DELETE FROM hotel_bookings WHERE id IN (SELECT id FROM @HotelIds);

    -- Holidays
    DELETE FROM holiday_passengers WHERE holiday_package_id IN (SELECT id FROM @HolidayIds);
    DELETE FROM holiday_package_documents WHERE holiday_package_id IN (SELECT id FROM @HolidayIds);
    DELETE FROM holiday_package_govt_fees WHERE holiday_package_id IN (SELECT id FROM @HolidayIds);
    DELETE FROM salesman_profit_adjustments WHERE ProfitRecordId IN (SELECT Id FROM salesman_profit_records WHERE booking_type = 'Holiday' AND booking_id IN (SELECT id FROM @HolidayIds));
    DELETE FROM salesman_profit_records WHERE booking_type = 'Holiday' AND booking_id IN (SELECT id FROM @HolidayIds));
    DELETE FROM holiday_packages WHERE id IN (SELECT id FROM @HolidayIds);

    -- VFS
    DELETE FROM vfs_applicants WHERE vfs_appointment_id IN (SELECT id FROM @VfsIds);
    DELETE FROM vfs_appointment_govt_fees WHERE vfs_appointment_id IN (SELECT id FROM @VfsIds);
    DELETE FROM salesman_profit_adjustments WHERE ProfitRecordId IN (SELECT Id FROM salesman_profit_records WHERE booking_type = 'VFS' AND booking_id IN (SELECT id FROM @VfsIds));
    DELETE FROM salesman_profit_records WHERE booking_type = 'VFS' AND booking_id IN (SELECT id FROM @VfsIds);
    DELETE FROM vfs_appointments WHERE id IN (SELECT id FROM @VfsIds);

    -- Transport
    DELETE FROM transport_passengers WHERE transportation_id IN (SELECT id FROM @TransportIds);
    DELETE FROM salesman_profit_adjustments WHERE ProfitRecordId IN (SELECT Id FROM salesman_profit_records WHERE booking_type = 'Transport' AND booking_id IN (SELECT id FROM @TransportIds));
    DELETE FROM salesman_profit_records WHERE booking_type = 'Transport' AND booking_id IN (SELECT id FROM @TransportIds));
    DELETE FROM transportations WHERE id IN (SELECT id FROM @TransportIds);

    -- Other Services
    DELETE FROM other_service_applicants WHERE other_service_id IN (SELECT id FROM @OtherIds);
    DELETE FROM salesman_profit_adjustments WHERE ProfitRecordId IN (SELECT Id FROM salesman_profit_records WHERE booking_type = 'Other' AND booking_id IN (SELECT id FROM @OtherIds));
    DELETE FROM salesman_profit_records WHERE booking_type = 'Other' AND booking_id IN (SELECT id FROM @OtherIds));
    DELETE FROM other_services WHERE id IN (SELECT id FROM @OtherIds);

    -- 4. Quotations & Disputes
    DELETE FROM quotation_items WHERE QuotationId IN (SELECT id FROM @QuotationIds);
    DELETE FROM quotations WHERE Id IN (SELECT id FROM @QuotationIds);
    DELETE FROM disputes WHERE head_id = @HeadId;

    -- 5. Ledgers & Accounts Transactions
    DELETE FROM head_ledgers WHERE head_id = @HeadId;
    DELETE FROM CustomerAccountTransactions WHERE HeadId = @HeadId;
    DELETE FROM BalanceTransactions WHERE HeadId = @HeadId;
    DELETE FROM CreditPolicies WHERE HeadId = @HeadId;

    -- 6. Delete the Head
    DELETE FROM heads WHERE id = @HeadId;

    -- 7. Refresh users.profit_generated for affected salesmen
    UPDATE u
    SET u.profit_generated = ISNULL(totals.SumProfit, 0)
    FROM users u
    LEFT JOIN (
        SELECT salesman_id, SUM(profit_amount) AS SumProfit
        FROM salesman_profit_records
        GROUP BY salesman_id
    ) totals ON u.id = totals.salesman_id;

    COMMIT TRANSACTION;
END TRY
BEGIN CATCH
    IF @@TRANCOUNT > 0 ROLLBACK TRANSACTION;
    THROW;
END CATCH;
";
        await _db.ExecuteSqlRawAsync(sql, [id], ct);
        return true;
    }

    public Task<DealCancelBookingResult> DealCancelBookingAsync(
        string serviceType,
        long id,
        long processedBy,
        string? reason,
        CancellationToken ct = default)
        => DealCancelBookingAsync(serviceType, id, processedBy, reason, 0m, ct);

    public async Task<DealCancelBookingResult> DealCancelBookingAsync(
        string serviceType,
        long id,
        long processedBy,
        string? reason,
        decimal additionalDeduction,
        CancellationToken ct = default)
    {
        if (additionalDeduction < 0m)
        {
            return new DealCancelBookingResult(false, 400, serviceType ?? "", id, null, "", false, 0m, null, null, "Additional deduction cannot be negative.");
        }
        var normType = (serviceType ?? string.Empty).ToLowerInvariant().Replace("-", "_");
        var cleanReason = string.IsNullOrWhiteSpace(reason) ? null : reason.Trim();

        async Task<DealCancelBookingResult> ExecuteCoreAsync(CancellationToken txCt)
        {
            string? docNumber;
            string? clientType;
            long? headId;
            long? agentId;
            decimal payableAmount;
            string? currentProcessingStatus;
            bool isOperationClosed;
            bool isDealClosed;
            long notifyUserId;
            string notifyDesc;
            string profitBookingType;
            string queueType;
            string refType;
            string ledgerServiceType;
            string notifyEntityType;

            SalesVisaApplication? visa = null;
            VfsAppointment? vfs = null;
            HolidayPackage? holiday = null;
            FlightBooking? flight = null;
            HotelBooking? hotel = null;
            Transportation? transport = null;
            OtherService? other = null;

            switch (normType)
            {
                case "visa" or "visas" or "visa_application" or "visa_applications":
                    visa = await _db.SalesVisaApplications
                        .Include(x => x.Applicants)
                        .FirstOrDefaultAsync(x => x.Id == id, txCt);
                    if (visa == null) return new DealCancelBookingResult(false, 404, "Visa", id, null, "", false, 0m, null, null, "Booking not found.");
                    docNumber = visa.DocumentNumber;
                    clientType = visa.ClientType;
                    headId = visa.HeadId;
                    agentId = visa.AgentId;
                    payableAmount = visa.PayableAmount;
                    currentProcessingStatus = visa.ProcessingStatus;
                    isOperationClosed = visa.OperationClosed;
                    isDealClosed = visa.IsDealClosed;
                    notifyUserId = visa.UserId;
                    notifyDesc = visa.VisaPackName ?? "Visa Application";
                    profitBookingType = "Visa";
                    queueType = "visa";
                    refType = ReferenceTypes.Visa;
                    ledgerServiceType = "visa_application_deal_cancellation";
                    notifyEntityType = "visa_application";
                    break;

                case "vfs" or "vfs_appointment" or "vfs_appointments":
                    vfs = await _db.VfsAppointments.FirstOrDefaultAsync(x => x.Id == id && x.DeletedAt == null, txCt);
                    if (vfs == null) return new DealCancelBookingResult(false, 404, "VFS", id, null, "", false, 0m, null, null, "Booking not found.");
                    docNumber = vfs.DocumentNumber;
                    clientType = vfs.ClientType;
                    headId = vfs.HeadId;
                    agentId = vfs.AgentId;
                    payableAmount = vfs.PayableAmount;
                    currentProcessingStatus = vfs.ProcessingStatus;
                    isOperationClosed = vfs.OperationClosed;
                    isDealClosed = vfs.IsDealClosed;
                    notifyUserId = vfs.CreatedBy;
                    notifyDesc = $"{vfs.Name} - {vfs.Country}";
                    profitBookingType = "VFS";
                    queueType = "vfs";
                    refType = ReferenceTypes.Vfs;
                    ledgerServiceType = "vfs_appointment_deal_cancellation";
                    notifyEntityType = "vfs_appointment";
                    break;

                case "holiday" or "holidays" or "holiday_package" or "holiday_packages":
                    holiday = await _db.HolidayPackages
                        .Include(x => x.Passengers)
                        .FirstOrDefaultAsync(x => x.Id == id && x.DeletedAt == null, txCt);
                    if (holiday == null) return new DealCancelBookingResult(false, 404, "Holiday", id, null, "", false, 0m, null, null, "Booking not found.");
                    docNumber = holiday.DocumentNumber;
                    clientType = holiday.ClientType;
                    headId = holiday.HeadId;
                    agentId = holiday.AgentId;
                    payableAmount = holiday.PayableAmount;
                    currentProcessingStatus = holiday.ProcessingStatus;
                    isOperationClosed = holiday.OperationClosed;
                    isDealClosed = holiday.IsDealClosed;
                    notifyUserId = holiday.CreatedBy;
                    notifyDesc = $"{holiday.PassengerName} - {holiday.Country}";
                    profitBookingType = "Holiday";
                    queueType = "holiday";
                    refType = ReferenceTypes.Holiday;
                    ledgerServiceType = "holiday_package_deal_cancellation";
                    notifyEntityType = "holiday_package";
                    break;

                case "flight" or "flights" or "flight_booking" or "flight_bookings":
                    flight = await _db.FlightBookings
                        .Include(x => x.Passengers)
                        .FirstOrDefaultAsync(x => x.Id == id, txCt);
                    if (flight == null) return new DealCancelBookingResult(false, 404, "Flight", id, null, "", false, 0m, null, null, "Booking not found.");
                    docNumber = flight.DocumentNumber;
                    clientType = flight.ClientType;
                    headId = flight.HeadId;
                    agentId = flight.AgentId;
                    payableAmount = flight.PayableAmount;
                    currentProcessingStatus = flight.ProcessingStatus;
                    isOperationClosed = flight.OperationClosed;
                    isDealClosed = flight.IsDealClosed;
                    notifyUserId = flight.UserId;
                    notifyDesc = $"{flight.FromLocation} -> {flight.ToLocation}";
                    profitBookingType = "Flight";
                    queueType = "flight";
                    refType = ReferenceTypes.Flight;
                    ledgerServiceType = "flight_booking_deal_cancellation";
                    notifyEntityType = "flight_booking";
                    break;

                case "hotel" or "hotels" or "hotel_booking" or "hotel_bookings":
                    hotel = await _db.HotelBookings.FirstOrDefaultAsync(x => x.Id == id, txCt);
                    if (hotel == null) return new DealCancelBookingResult(false, 404, "Hotel", id, null, "", false, 0m, null, null, "Booking not found.");
                    docNumber = hotel.DocumentNumber;
                    clientType = hotel.ClientType;
                    headId = hotel.HeadId;
                    agentId = hotel.AgentId;
                    payableAmount = hotel.PayableAmount;
                    currentProcessingStatus = hotel.ProcessingStatus;
                    isOperationClosed = hotel.OperationClosed;
                    isDealClosed = hotel.IsDealClosed;
                    notifyUserId = hotel.UserId;
                    notifyDesc = $"{hotel.GuestName} - {hotel.HotelName ?? hotel.Country}";
                    profitBookingType = "Hotel";
                    queueType = "hotel";
                    refType = ReferenceTypes.Hotel;
                    ledgerServiceType = "hotel_booking_deal_cancellation";
                    notifyEntityType = "hotel_booking";
                    break;

                case "transport" or "transportation" or "transportations":
                    transport = await _db.Transportations
                        .Include(x => x.Passengers)
                        .FirstOrDefaultAsync(x => x.Id == id && x.DeletedAt == null, txCt);
                    if (transport == null) return new DealCancelBookingResult(false, 404, "Transport", id, null, "", false, 0m, null, null, "Booking not found.");
                    docNumber = transport.DocumentNumber;
                    clientType = transport.ClientType;
                    headId = transport.HeadId;
                    agentId = transport.AgentId;
                    payableAmount = transport.PayableAmount;
                    currentProcessingStatus = transport.ProcessingStatus;
                    isOperationClosed = transport.OperationClosed;
                    isDealClosed = transport.IsDealClosed;
                    notifyUserId = transport.CreatedBy;
                    notifyDesc = $"{transport.Name ?? "Transportation"} ({transport.Pickup} -> {transport.Drop})";
                    profitBookingType = "Transport";
                    queueType = "transportation";
                    refType = ReferenceTypes.Transportation;
                    ledgerServiceType = "transportation_deal_cancellation";
                    notifyEntityType = "transportation";
                    break;

                case "other" or "others" or "other_service" or "other_services":
                    other = await _db.OtherServices.FirstOrDefaultAsync(x => x.Id == id && x.DeletedAt == null, txCt);
                    if (other == null) return new DealCancelBookingResult(false, 404, "Other", id, null, "", false, 0m, null, null, "Booking not found.");
                    docNumber = other.DocumentNumber;
                    clientType = other.ClientType;
                    headId = other.HeadId;
                    agentId = other.AgentId;
                    payableAmount = other.PayableAmount;
                    currentProcessingStatus = other.ProcessingStatus;
                    isOperationClosed = other.OperationClosed;
                    isDealClosed = other.IsDealClosed;
                    notifyUserId = other.CreatedBy;
                    notifyDesc = $"{other.Name ?? "Other Service"} - {other.ServiceName ?? "Service"}";
                    profitBookingType = "Other";
                    queueType = "other";
                    refType = ReferenceTypes.OtherService;
                    ledgerServiceType = "other_service_deal_cancellation";
                    notifyEntityType = "other_service";
                    break;

                default:
                    return new DealCancelBookingResult(false, 400, serviceType ?? "", id, null, "", false, 0m, null, null, $"Deal cancellation is not supported for service type: {serviceType}");
            }

            if (string.Equals(currentProcessingStatus, "deal_cancelled", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(currentProcessingStatus, "deal cancelled", StringComparison.OrdinalIgnoreCase))
            {
                return new DealCancelBookingResult(false, 409, profitBookingType, id, docNumber, currentProcessingStatus ?? "", isOperationClosed, 0m, null, null, "This booking has already been deal cancelled.");
            }

            if (isOperationClosed || isDealClosed)
            {
                return new DealCancelBookingResult(false, 400, profitBookingType, id, docNumber, currentProcessingStatus ?? "", isOperationClosed, 0m, null, null, "Cannot deal cancel a closed booking.");
            }

            var normStatus = (currentProcessingStatus ?? string.Empty).Trim().ToLowerInvariant().Replace("_", " ");
            var isCancellableStatus = normStatus is
                "pending" or
                "pending approval" or
                "processing" or
                "in progress" or
                "under review" or
                "document update requested" or
                "documents resubmitted" or
                "operator work complete" or
                "govt portal processing" or
                "confirmed" or
                "approved" ||
                (visa == null && normStatus is "" or "success" or "completed");

            if (!isCancellableStatus)
            {
                return new DealCancelBookingResult(false, 400, profitBookingType, id, docNumber, currentProcessingStatus ?? "", isOperationClosed, 0m, null, null, $"Deal cancellation is only allowed while processing status is pending, under review, document update requested, operator work complete, govt portal processing, or approved (current: {currentProcessingStatus}).");
            }

            static bool IsApprovedFee(string? status, long? accountsPaymentId) =>
                accountsPaymentId.HasValue ||
                string.Equals(status, "verified", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(status, "paid", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(status, "approved", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(status, "posted", StringComparison.OrdinalIgnoreCase);

            async Task<decimal> ComputeApprovedFeesAsync<T>(
                IQueryable<T> query,
                Func<T, ReconciledFeeItem> toItem,
                Func<List<ReconciledFeeItem>, Task<SupplierCostReconciliationResult>> reconcileAsync,
                Func<T, decimal> amountSelector,
                Func<T, string?> statusSelector,
                Func<T, long?> accountsIdSelector)
            {
                var fees = await query.ToListAsync(txCt);
                decimal reconciledApproved = 0m;
                try
                {
                    var recResult = await reconcileAsync(fees.Select(toItem).ToList());
                    reconciledApproved = recResult.ApprovedSupplierCost;
                    fees = await query.ToListAsync(txCt);
                }
                catch
                {
                    // Non-fatal: fall back to locally recorded/verified fees
                }

                var localApproved = fees
                    .Where(f => IsApprovedFee(statusSelector(f), accountsIdSelector(f)))
                    .Sum(amountSelector);
                return Math.Max(localApproved, reconciledApproved);
            }

            decimal approvedGovtFees = 0m;
            if (visa != null)
            {
                var applicantIds = visa.Applicants.Select(a => a.Id).ToList();
                if (applicantIds.Count > 0)
                {
                    approvedGovtFees = await ComputeApprovedFeesAsync(
                        _db.SalesVisaGovtFees.Where(g => applicantIds.Contains(g.SalesVisaApplicantId)),
                        f => new ReconciledFeeItem(f.Id, f.Amount, f.Description, f.PaymentReference, f.Status),
                        items => _reconciliationService.ReconcileVisaFeesAsync(visa.Id, items, txCt),
                        f => f.Amount,
                        f => f.Status,
                        f => f.AccountsPaymentId);
                }
            }
            else if (vfs != null)
            {
                approvedGovtFees = await ComputeApprovedFeesAsync(
                    _db.VfsAppointmentGovtFees.Where(g => g.VfsAppointmentId == vfs.Id),
                    f => new ReconciledFeeItem(f.Id, f.Amount, "Government Fee", f.PaymentReference, f.Status),
                    items => _reconciliationService.ReconcileVfsFeesAsync(vfs.Id, items, txCt),
                    f => f.Amount,
                    f => f.Status,
                    f => f.AccountsPaymentId);
            }
            else if (holiday != null)
            {
                approvedGovtFees = await ComputeApprovedFeesAsync(
                    _db.HolidayPackageGovtFees.Where(g => g.HolidayPackageId == holiday.Id),
                    f => new ReconciledFeeItem(f.Id, f.Amount, f.Description, f.PaymentReference, f.Status),
                    items => _reconciliationService.ReconcileHolidayFeesAsync(holiday.Id, items, txCt),
                    f => f.Amount,
                    f => f.Status,
                    f => f.AccountsPaymentId);
            }
            else
            {
                var summary = await _agentsApiClient.GetBookingSupplierPaymentsAsync(profitBookingType, id.ToString(), txCt);
                if (summary != null && (summary.ApprovedTotal > 0m || (summary.Payments != null && summary.Payments.Count > 0)))
                {
                    approvedGovtFees = summary.ApprovedTotal;
                }
                else if (!string.IsNullOrWhiteSpace(docNumber))
                {
                    var byDoc = await _agentsApiClient.GetBookingSupplierPaymentsAsync(profitBookingType, docNumber, txCt);
                    approvedGovtFees = byDoc?.ApprovedTotal ?? summary?.ApprovedTotal ?? 0m;
                }
                else
                {
                    approvedGovtFees = summary?.ApprovedTotal ?? 0m;
                }
            }

            decimal maxAllowedDeduction = Math.Max(0m, payableAmount - approvedGovtFees);
            if (additionalDeduction > maxAllowedDeduction)
            {
                return new DealCancelBookingResult(false, 400, profitBookingType, id, docNumber, currentProcessingStatus ?? "", isOperationClosed, 0m, null, null, $"Additional deduction ({additionalDeduction:N3} BHD) cannot exceed the remaining refundable amount ({maxAllowedDeduction:N3} BHD).");
            }

            decimal appliedDeduction = additionalDeduction;
            decimal netRecredit = Math.Max(0m, payableAmount - approvedGovtFees - appliedDeduction);

            bool isAgent = string.Equals(clientType, "agent", StringComparison.OrdinalIgnoreCase) ||
                           (!headId.HasValue && agentId.HasValue);

            Head? head = null;
            if (!isAgent && headId.HasValue)
            {
                head = await _db.Heads.FirstOrDefaultAsync(h => h.Id == headId.Value && h.DeletedAt == null, txCt);
                if (head == null)
                {
                    return new DealCancelBookingResult(false, 400, profitBookingType, id, docNumber, currentProcessingStatus ?? "", isOperationClosed, 0m, null, null, $"Associated customer head #{headId.Value} was not found.");
                }
            }
            else if (!isAgent || !agentId.HasValue)
            {
                return new DealCancelBookingResult(false, 400, profitBookingType, id, docNumber, currentProcessingStatus ?? "", isOperationClosed, 0m, null, null, "Deal cancellation recredit requires a linked customer head or agent.");
            }

            var effectiveDocNo = docNumber ?? $"{profitBookingType.ToUpperInvariant()}-{id}";
            var deductionParts = new List<string>();
            if (approvedGovtFees > 0m)
            {
                deductionParts.Add($"approved supplier/govt fee: {approvedGovtFees:N3} BHD");
            }
            if (appliedDeduction > 0m)
            {
                deductionParts.Add($"additional deduction: {appliedDeduction:N3} BHD");
            }
            var feeNote = deductionParts.Count > 0
                ? $" (Payable: {payableAmount:N3} BHD minus {string.Join(", ", deductionParts)})"
                : "";
            var description = string.IsNullOrWhiteSpace(cleanReason)
                ? $"Deal cancellation refund for {profitBookingType} booking {effectiveDocNo}. Recredited net amount: {netRecredit:N3} BHD{feeNote}."
                : $"Deal cancellation refund for {profitBookingType} booking {effectiveDocNo}. Recredited net amount: {netRecredit:N3} BHD{feeNote}. Reason: {cleanReason}";

            if (head != null && netRecredit > 0m)
            {
                await _customerAccountCommandService.ProcessRefundAsync(
                    head.Id,
                    netRecredit,
                    effectiveDocNo,
                    processedBy,
                    description,
                    correlationId: $"deal-cancel-{profitBookingType.ToLowerInvariant()}-{id}",
                    ct: txCt);

                var ledgerExists = await _db.HeadLedgers.AnyAsync(
                    l => l.ServiceType == ledgerServiceType && l.ServiceId == id,
                    txCt);
                if (!ledgerExists)
                {
                    _db.HeadLedgers.Add(new HeadLedger
                    {
                        HeadId = head.Id,
                        ServiceType = ledgerServiceType,
                        ServiceId = id,
                        Debit = 0m,
                        Credit = netRecredit,
                        Description = TruncateLedgerDescription(description),
                        CreatedAt = DateTime.UtcNow
                    });
                }
            }
            else if (isAgent && agentId.HasValue && netRecredit > 0m)
            {
                var openAgentReceivables = await _db.CreditReceivables
                    .Where(r => r.AgentId == agentId.Value &&
                                r.BookingNumber == effectiveDocNo &&
                                r.Status != Domain.Enums.ReceivableStatus.Closed &&
                                r.Status != Domain.Enums.ReceivableStatus.Cancelled)
                    .ToListAsync(txCt);

                decimal remainingRecredit = netRecredit;
                var baseAgentCid = $"deal-cancel-agent-{profitBookingType.ToLowerInvariant()}-{id}";
                int agentRecIdx = 0;
                foreach (var rec in openAgentReceivables)
                {
                    if (remainingRecredit <= 0m) break;
                    var deduction = Math.Min(rec.CachedOutstandingAmount, remainingRecredit);
                    rec.CachedOutstandingAmount -= deduction;
                    remainingRecredit -= deduction;

                    if (rec.CachedOutstandingAmount <= 0m)
                    {
                        rec.Status = Domain.Enums.ReceivableStatus.Closed;
                        rec.ClosedDate = DateTime.UtcNow;
                    }
                    else
                    {
                        rec.Status = Domain.Enums.ReceivableStatus.PartiallyPaid;
                    }

                    var recCid = agentRecIdx++ == 0 ? baseAgentCid : $"{baseAgentCid}-{rec.Id}";
                    _db.ReceivableTransactions.Add(new ReceivableTransaction
                    {
                        ReceivableId = rec.Id,
                        TransactionType = Domain.Enums.CreditTransactionType.CreditNote,
                        Amount = -deduction,
                        CorrelationId = recCid,
                        ReferenceId = effectiveDocNo,
                        TransactionDate = DateTime.UtcNow,
                        CreatedBy = processedBy,
                        Remarks = $"Deal cancellation applied to open receivable #{rec.Id}"
                    });
                }

                await _agentsApiClient.CreditAgentWalletAsync(agentId.Value, netRecredit, description, txCt);
            }

            if (visa != null)
            {
                visa.ProcessingStatus = "Deal Cancelled";
                visa.OperationClosed = true;
                visa.IsDealClosed = true;
                visa.ExpectedSupplierCost = approvedGovtFees;
                visa.RejectionFee = appliedDeduction;
                visa.Profit = appliedDeduction;
                if (visa.Applicants != null && visa.Applicants.Count > 0)
                {
                    decimal appCost = approvedGovtFees / visa.Applicants.Count;
                    decimal appProfit = appliedDeduction / visa.Applicants.Count;
                    foreach (var app in visa.Applicants)
                    {
                        app.ExpectedSupplierCost = appCost;
                        app.Profit = appProfit;
                    }
                }
                if (!string.IsNullOrWhiteSpace(cleanReason)) visa.RefundNote = cleanReason;
                visa.UpdatedAt = DateTime.UtcNow;
            }
            else if (vfs != null)
            {
                vfs.ProcessingStatus = "Deal Cancelled";
                vfs.OperationClosed = true;
                vfs.IsDealClosed = true;
                vfs.ExpectedSupplierCost = approvedGovtFees;
                vfs.Profit = appliedDeduction;
                vfs.UpdatedAt = DateTime.UtcNow;
            }
            else if (holiday != null)
            {
                holiday.ProcessingStatus = "Deal Cancelled";
                holiday.OperationClosed = true;
                holiday.IsDealClosed = true;
                holiday.ExpectedSupplierCost = approvedGovtFees;
                holiday.Profit = appliedDeduction;
                if (holiday.Passengers != null && holiday.Passengers.Count > 0)
                {
                    decimal paxCost = approvedGovtFees / holiday.Passengers.Count;
                    decimal paxProfit = appliedDeduction / holiday.Passengers.Count;
                    foreach (var p in holiday.Passengers)
                    {
                        p.ExpectedSupplierCost = paxCost;
                        p.Profit = paxProfit;
                    }
                }
                holiday.UpdatedAt = DateTime.UtcNow;
            }
            else if (flight != null)
            {
                flight.ProcessingStatus = "Deal Cancelled";
                flight.OperationClosed = true;
                flight.IsDealClosed = true;
                flight.ExpectedSupplierCost = approvedGovtFees;
                flight.Profit = appliedDeduction;
                if (flight.Passengers != null && flight.Passengers.Count > 0)
                {
                    decimal paxCost = approvedGovtFees / flight.Passengers.Count;
                    decimal paxProfit = appliedDeduction / flight.Passengers.Count;
                    foreach (var p in flight.Passengers)
                    {
                        p.ExpectedSupplierCost = paxCost;
                        p.Profit = paxProfit;
                    }
                }
                flight.UpdatedAt = DateTime.UtcNow;
            }
            else if (hotel != null)
            {
                hotel.ProcessingStatus = "Deal Cancelled";
                hotel.OperationClosed = true;
                hotel.IsDealClosed = true;
                hotel.ExpectedSupplierCost = approvedGovtFees;
                hotel.Profit = appliedDeduction;
                hotel.UpdatedAt = DateTime.UtcNow;
            }
            else if (transport != null)
            {
                transport.ProcessingStatus = "Deal Cancelled";
                transport.OperationClosed = true;
                transport.IsDealClosed = true;
                transport.ExpectedSupplierCost = approvedGovtFees;
                transport.Profit = appliedDeduction;
                if (transport.Passengers != null && transport.Passengers.Count > 0)
                {
                    decimal paxCost = approvedGovtFees / transport.Passengers.Count;
                    decimal paxProfit = appliedDeduction / transport.Passengers.Count;
                    foreach (var p in transport.Passengers)
                    {
                        p.ExpectedSupplierCost = paxCost;
                        p.Profit = paxProfit;
                    }
                }
                transport.UpdatedAt = DateTime.UtcNow;
            }
            else if (other != null)
            {
                other.ProcessingStatus = "Deal Cancelled";
                other.OperationClosed = true;
                other.IsDealClosed = true;
                other.ExpectedSupplierCost = approvedGovtFees;
                other.Profit = appliedDeduction;
                other.UpdatedAt = DateTime.UtcNow;
            }

            await _db.SaveChangesAsync(txCt);

            try
            {
                await _profitService.FinalizeRejectionProfitAsync(profitBookingType, id, appliedDeduction, txCt);
            }
            catch
            {
                // Non-fatal if profit service record doesn't exist
            }

            if (head != null)
            {
                await _ledgerNotificationService.PublishLedgerChangedAsync(refType, id.ToString(), head.Id, cancellationToken: txCt);
                await _walletNotificationService.PublishWalletChangedAsync(refType, id.ToString(), head.Id, head.Type, cancellationToken: txCt);
                await _outstandingNotificationService.PublishOutstandingChangedAsync(refType, id.ToString(), head.Id, "customer", cancellationToken: txCt);
            }
            else if (isAgent && agentId.HasValue)
            {
                await _walletNotificationService.PublishWalletChangedAsync(refType, id.ToString(), agentId.Value, "agent", cancellationToken: txCt);
                await _outstandingNotificationService.PublishOutstandingChangedAsync(refType, id.ToString(), agentId.Value, "agent", cancellationToken: txCt);
            }

            await _operationalQueueNotificationService.PublishOperationalQueueChangedAsync(refType, id.ToString(), queueType, includeOperationsRole: true, cancellationToken: txCt);

            await TexasPortal.Application.Sales.Notifications.NotificationHelper.CreateStatusChangedNotificationAsync(
                _db, notifyUserId, notifyEntityType, id, "Deal Cancelled", netRecredit,
                notifyDesc, txCt, docNumber);

            return new DealCancelBookingResult(
                Success: true,
                StatusCode: 200,
                ServiceType: profitBookingType,
                EntityId: id,
                DocumentNumber: docNumber,
                ProcessingStatus: "Deal Cancelled",
                OperationClosed: true,
                RecreditedAmount: netRecredit,
                RecipientType: isAgent ? "agent" : "customer",
                RecipientId: isAgent ? agentId : headId,
                ApprovedSupplierCost: approvedGovtFees,
                AdditionalDeduction: appliedDeduction,
                IsDealClosed: true
            );
        }

        if (!string.Equals(_db.Database.ProviderName, "Microsoft.EntityFrameworkCore.InMemory", StringComparison.OrdinalIgnoreCase))
        {
            var strategy = _db.Database.CreateExecutionStrategy();
            return await strategy.ExecuteAsync(async () =>
            {
                using var tx = await _db.Database.BeginTransactionAsync(ct);
                var result = await ExecuteCoreAsync(ct);
                if (result.Success)
                {
                    await tx.CommitAsync(ct);
                }
                else
                {
                    await tx.RollbackAsync(ct);
                }
                return result;
            });
        }

        return await ExecuteCoreAsync(ct);
    }

    internal static bool IsAccountsApprovedFeeStatus(string? status) =>
        string.Equals(status, "verified", StringComparison.OrdinalIgnoreCase) ||
        string.Equals(status, "paid", StringComparison.OrdinalIgnoreCase) ||
        string.Equals(status, "approved", StringComparison.OrdinalIgnoreCase) ||
        string.Equals(status, "posted", StringComparison.OrdinalIgnoreCase) ||
        string.Equals(status, "success", StringComparison.OrdinalIgnoreCase);

    private async Task<(bool HasApprovedFee, decimal ApprovedTotal)> ReconcileAndInspectVisaFeesAsync(
        SalesVisaApplication booking,
        CancellationToken ct)
    {
        var applicantIds = booking.Applicants.Select(a => a.Id).ToList();
        var localFees = applicantIds.Count > 0
            ? await _db.SalesVisaGovtFees.Where(g => applicantIds.Contains(g.SalesVisaApplicantId)).ToListAsync(ct)
            : new List<SalesVisaGovtFee>();

        decimal reconciledApproved = 0m;
        try
        {
            var recInput = localFees.Select(f => new ReconciledFeeItem(
                f.Id, f.Amount, f.Description, f.PaymentReference, f.Status
            )).ToList();
            var recResult = await _reconciliationService.ReconcileVisaFeesAsync(booking.Id, recInput, ct);
            reconciledApproved = recResult.ApprovedSupplierCost;
            if (applicantIds.Count > 0)
            {
                localFees = await _db.SalesVisaGovtFees
                    .Where(g => applicantIds.Contains(g.SalesVisaApplicantId))
                    .ToListAsync(ct);
            }
        }
        catch
        {
            // Non-fatal fallback to already-synced fee statuses
        }

        var approvedFees = localFees.Where(f => f.Amount >= 0m && IsAccountsApprovedFeeStatus(f.Status)).ToList();
        var hasApproved = approvedFees.Count > 0;
        var approvedTotal = Math.Max(approvedFees.Sum(f => f.Amount), reconciledApproved);
        return (hasApproved, approvedTotal);
    }

    public async Task<OperatorCompleteVisaWorkResult> CompleteOperatorVisaWorkAsync(long id, long processedBy, CancellationToken ct = default)
    {
        var booking = await _db.SalesVisaApplications
            .Include(v => v.Applicants)
            .FirstOrDefaultAsync(x => x.Id == id, ct);

        if (booking == null)
        {
            return new OperatorCompleteVisaWorkResult(false, 404, id, null, "", 0m, "Visa application not found.");
        }

        if (booking.OperationClosed)
        {
            return new OperatorCompleteVisaWorkResult(false, 400, id, booking.DocumentNumber, booking.ProcessingStatus ?? "", 0m, "Cannot complete operator work on an operationally closed visa.");
        }

        var currentStatus = (booking.ProcessingStatus ?? string.Empty).Trim();
        var normStatus = currentStatus.ToLowerInvariant().Replace("_", " ");
        if (normStatus == "operator work complete")
        {
            return new OperatorCompleteVisaWorkResult(false, 409, id, booking.DocumentNumber, currentStatus, 0m, "Operator work is already marked complete for this visa application.");
        }

        if (normStatus is not ("under review" or "processing"))
        {
            return new OperatorCompleteVisaWorkResult(false, 400, id, booking.DocumentNumber, currentStatus, 0m, $"Operator work can only be completed while status is under review or processing (current: {booking.ProcessingStatus}).");
        }

        var (hasApprovedInitialFee, approvedInitialFee) = await ReconcileAndInspectVisaFeesAsync(booking, ct);
        if (!hasApprovedInitialFee)
        {
            return new OperatorCompleteVisaWorkResult(
                false,
                400,
                id,
                booking.DocumentNumber,
                currentStatus,
                0m,
                "Initial government fee payment must be approved by Accounts Portal before marking Operator Work Complete.");
        }

        booking.ProcessingStatus = "Operator Work Complete";
        booking.UpdatedAt = DateTime.UtcNow;

        await _db.SaveChangesAsync(ct);

        await _operationalQueueNotificationService.PublishOperationalQueueChangedAsync(
            referenceType: ReferenceTypes.Visa,
            referenceId: booking.Id.ToString(),
            queueType: "visa",
            includeOperationsRole: true,
            cancellationToken: ct);

        return new OperatorCompleteVisaWorkResult(
            true,
            200,
            booking.Id,
            booking.DocumentNumber,
            booking.ProcessingStatus,
            approvedInitialFee,
            "Operator work completed and handed off to Receptionist for approval/rejection."
        );
    }

    private async Task<SalesVisaApplication?> FindVisaBookingByIdOrRefAsync(string bookingIdOrRef, bool asNoTracking, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(bookingIdOrRef)) return null;

        var trimmed = bookingIdOrRef.Trim();
        long.TryParse(trimmed, out var parsedId);

        IQueryable<SalesVisaApplication> query = _db.SalesVisaApplications.Include(v => v.Applicants);
        if (asNoTracking)
        {
            query = query.AsNoTracking();
        }

        return await query.FirstOrDefaultAsync(x =>
            (parsedId > 0 && x.Id == parsedId) ||
            x.DocumentNumber == trimmed ||
            (trimmed.Length >= 5 && x.DocumentNumber != null && x.DocumentNumber.EndsWith(trimmed)), ct);
    }

    public async Task<bool> ReconcileVisaFeesOnlyAsync(string bookingIdOrRef, CancellationToken ct = default)
    {
        var booking = await FindVisaBookingByIdOrRefAsync(bookingIdOrRef, asNoTracking: true, ct);
        if (booking == null) return false;

        var (hasApprovedInitialFee, _) = await ReconcileAndInspectVisaFeesAsync(booking, ct);
        return hasApprovedInitialFee;
    }

    public async Task<bool> TryAutoCompleteOperatorVisaWorkAsync(string bookingIdOrRef, CancellationToken ct = default)
    {
        var booking = await FindVisaBookingByIdOrRefAsync(bookingIdOrRef, asNoTracking: false, ct);

        if (booking == null || booking.OperationClosed) return false;

        var (hasApprovedInitialFee, _) = await ReconcileAndInspectVisaFeesAsync(booking, ct);
        if (!hasApprovedInitialFee) return false;

        var normStatus = (booking.ProcessingStatus ?? string.Empty).Trim().ToLowerInvariant().Replace("_", " ");
        if (normStatus is not ("under review" or "processing")) return false;

        booking.ProcessingStatus = "Operator Work Complete";
        booking.UpdatedAt = DateTime.UtcNow;
        await _db.SaveChangesAsync(ct);

        await _operationalQueueNotificationService.PublishOperationalQueueChangedAsync(
            referenceType: ReferenceTypes.Visa,
            referenceId: booking.Id.ToString(),
            queueType: "visa",
            includeOperationsRole: true,
            cancellationToken: ct);

        return true;
    }

    public async Task<MarkVisaGovtPortalProcessingResult> MarkVisaGovtPortalProcessingAsync(long id, long processedBy, CancellationToken ct = default)
    {
        var booking = await _db.SalesVisaApplications.FirstOrDefaultAsync(x => x.Id == id, ct);
        if (booking == null)
        {
            return new MarkVisaGovtPortalProcessingResult(false, 404, id, null, "", "Visa application not found.");
        }

        if (booking.OperationClosed)
        {
            return new MarkVisaGovtPortalProcessingResult(false, 400, id, booking.DocumentNumber, booking.ProcessingStatus ?? "", "Cannot update an operationally closed visa application.");
        }

        var currentStatus = (booking.ProcessingStatus ?? string.Empty).Trim();
        var normStatus = currentStatus.ToLowerInvariant().Replace("_", " ");

        if (normStatus == "govt portal processing")
        {
            return new MarkVisaGovtPortalProcessingResult(true, 200, booking.Id, booking.DocumentNumber, booking.ProcessingStatus ?? "Govt Portal Processing", "Visa is already in Govt Portal Processing status.");
        }

        if (normStatus != "operator work complete" && normStatus != "needs correction")
        {
            return new MarkVisaGovtPortalProcessingResult(false, 400, id, booking.DocumentNumber, currentStatus, $"Visa can only be moved to Govt Portal Processing after Operator Work Complete or Needs Correction (current: {booking.ProcessingStatus}).");
        }

        booking.ProcessingStatus = "Govt Portal Processing";
        booking.UpdatedAt = DateTime.UtcNow;

        await _db.SaveChangesAsync(ct);

        await _operationalQueueNotificationService.PublishOperationalQueueChangedAsync(
            referenceType: ReferenceTypes.Visa,
            referenceId: booking.Id.ToString(),
            queueType: "visa",
            includeOperationsRole: true,
            cancellationToken: ct);

        await TexasPortal.Application.Sales.Notifications.NotificationHelper.CreateStatusChangedNotificationAsync(
            _db, booking.UserId, "visa_application", id, "govt_portal_processing", booking.PayableAmount,
            $"{booking.VisaPackName}", ct, booking.DocumentNumber);

        return new MarkVisaGovtPortalProcessingResult(
            true,
            200,
            booking.Id,
            booking.DocumentNumber,
            booking.ProcessingStatus,
            "Visa marked as Govt Portal Processing."
        );
    }

    public async Task<MarkVisaPrintedResult> MarkVisaPrintedAsync(long id, string? note, long processedBy, CancellationToken ct = default)
    {
        var booking = await _db.SalesVisaApplications.FirstOrDefaultAsync(x => x.Id == id, ct);
        if (booking == null)
        {
            return new MarkVisaPrintedResult(false, 404, id, null, "", "Visa application not found.");
        }

        if (booking.OperationClosed)
        {
            return new MarkVisaPrintedResult(false, 400, id, booking.DocumentNumber, booking.ProcessingStatus ?? "", "Cannot update an operationally closed visa application.");
        }

        var currentStatus = (booking.ProcessingStatus ?? string.Empty).Trim();
        var normStatus = currentStatus.ToLowerInvariant().Replace("_", " ");

        if (normStatus == "printed")
        {
            return new MarkVisaPrintedResult(true, 200, booking.Id, booking.DocumentNumber, booking.ProcessingStatus ?? "Printed", "Visa is already in Printed status.");
        }

        if (normStatus is not ("approved" or "operator work complete" or "govt portal processing" or "needs correction"))
        {
            return new MarkVisaPrintedResult(false, 400, id, booking.DocumentNumber, currentStatus, $"Visa can only be marked Printed after Approved, Operator Work Complete, Govt Portal Processing, or Needs Correction (current: {booking.ProcessingStatus}).");
        }

        booking.ProcessingStatus = "Printed";
        if (!string.IsNullOrWhiteSpace(note))
        {
            booking.ApprovalNote = note.Trim();
        }
        booking.UpdatedAt = DateTime.UtcNow;

        await _db.SaveChangesAsync(ct);

        await _operationalQueueNotificationService.PublishOperationalQueueChangedAsync(
            referenceType: ReferenceTypes.Visa,
            referenceId: booking.Id.ToString(),
            queueType: "visa",
            includeOperationsRole: true,
            cancellationToken: ct);

        await TexasPortal.Application.Sales.Notifications.NotificationHelper.CreateStatusChangedNotificationAsync(
            _db, booking.UserId, "visa_application", id, "printed", booking.PayableAmount,
            $"{booking.VisaPackName}", ct, booking.DocumentNumber);

        return new MarkVisaPrintedResult(
            true,
            200,
            booking.Id,
            booking.DocumentNumber,
            booking.ProcessingStatus,
            "Visa marked as Printed."
        );
    }

    public async Task<MarkVisaRejectPendingResult> MarkVisaRejectPendingAsync(long id, string? note, long processedBy, CancellationToken ct = default)
    {
        var booking = await _db.SalesVisaApplications.FirstOrDefaultAsync(x => x.Id == id, ct);
        if (booking == null)
        {
            return new MarkVisaRejectPendingResult(false, 404, id, null, "", "Visa application not found.");
        }

        if (booking.OperationClosed)
        {
            return new MarkVisaRejectPendingResult(false, 400, id, booking.DocumentNumber, booking.ProcessingStatus ?? "", "Cannot reject an operationally closed visa application.");
        }

        var currentStatus = (booking.ProcessingStatus ?? string.Empty).Trim();
        var normStatus = currentStatus.ToLowerInvariant().Replace("_", " ");

        if (normStatus == "reject pending")
        {
            return new MarkVisaRejectPendingResult(true, 200, booking.Id, booking.DocumentNumber, booking.ProcessingStatus ?? "Reject Pending", "Visa is already in Reject Pending status awaiting Accounts Portal settlement.");
        }

        if (normStatus == "rejected")
        {
            return new MarkVisaRejectPendingResult(false, 409, id, booking.DocumentNumber, currentStatus, "Visa application has already been rejected.");
        }

        if (normStatus != "operator work complete" && normStatus != "govt portal processing" && normStatus != "needs correction")
        {
            return new MarkVisaRejectPendingResult(false, 400, id, booking.DocumentNumber, currentStatus, $"Visa can only be rejected after Operator Work Complete, while Govt Portal Processing, or Needs Correction (current: {booking.ProcessingStatus}).");
        }

        booking.ProcessingStatus = "Reject Pending";
        booking.RejectionNote = string.IsNullOrWhiteSpace(note) ? "Rejected by Receptionist" : note.Trim();
        booking.UpdatedAt = DateTime.UtcNow;

        await _db.SaveChangesAsync(ct);

        await _operationalQueueNotificationService.PublishOperationalQueueChangedAsync(
            referenceType: ReferenceTypes.Visa,
            referenceId: booking.Id.ToString(),
            queueType: "visa",
            includeOperationsRole: true,
            cancellationToken: ct);

        await TexasPortal.Application.Sales.Notifications.NotificationHelper.CreateStatusChangedNotificationAsync(
            _db, booking.UserId, "visa_application", id, "reject_pending", booking.PayableAmount,
            booking.RejectionNote, ct, booking.DocumentNumber);

        return new MarkVisaRejectPendingResult(
            true,
            200,
            booking.Id,
            booking.DocumentNumber,
            booking.ProcessingStatus,
            "Visa marked Reject Pending. Accounts Portal will finalize settlement and rejection letter."
        );
    }

    public async Task<MarkVisaNeedsCorrectionResult> MarkVisaNeedsCorrectionAsync(long id, string? note, long processedBy, CancellationToken ct = default)
    {
        var booking = await _db.SalesVisaApplications.FirstOrDefaultAsync(x => x.Id == id, ct);
        if (booking == null)
        {
            return new MarkVisaNeedsCorrectionResult(false, 404, id, null, "", "Visa application not found.");
        }

        if (booking.OperationClosed)
        {
            return new MarkVisaNeedsCorrectionResult(false, 400, id, booking.DocumentNumber, booking.ProcessingStatus ?? "", "Cannot update an operationally closed visa application.");
        }

        var currentStatus = (booking.ProcessingStatus ?? string.Empty).Trim();
        var normStatus = currentStatus.ToLowerInvariant().Replace("_", " ");

        if (normStatus == "needs correction")
        {
            return new MarkVisaNeedsCorrectionResult(true, 200, booking.Id, booking.DocumentNumber, booking.ProcessingStatus ?? "Needs Correction", "Visa is already in Needs Correction status.");
        }

        if (normStatus is "printed" or "rejected" or "deal cancelled" or "completed")
        {
            return new MarkVisaNeedsCorrectionResult(false, 409, id, booking.DocumentNumber, currentStatus, $"Cannot mark Needs Correction from terminal status '{booking.ProcessingStatus}'.");
        }

        if (normStatus is not ("operator work complete" or "govt portal processing" or "approved"))
        {
            return new MarkVisaNeedsCorrectionResult(false, 400, id, booking.DocumentNumber, currentStatus, $"Visa can only be marked Needs Correction after Operator Work Complete, Govt Portal Processing, or Approved (current: {booking.ProcessingStatus}).");
        }

        booking.ProcessingStatus = "Needs Correction";
        if (!string.IsNullOrWhiteSpace(note))
        {
            booking.DocumentRequestNote = note.Trim();
            booking.DocumentRequestDate = DateTime.UtcNow;
        }
        booking.UpdatedAt = DateTime.UtcNow;

        await _db.SaveChangesAsync(ct);

        await _operationalQueueNotificationService.PublishOperationalQueueChangedAsync(
            referenceType: ReferenceTypes.Visa,
            referenceId: booking.Id.ToString(),
            queueType: "visa",
            includeOperationsRole: true,
            cancellationToken: ct);

        await TexasPortal.Application.Sales.Notifications.NotificationHelper.CreateStatusChangedNotificationAsync(
            _db, booking.UserId, "visa_application", id, "needs_correction", booking.PayableAmount,
            $"{booking.VisaPackName}", ct, booking.DocumentNumber);

        return new MarkVisaNeedsCorrectionResult(
            true,
            200,
            booking.Id,
            booking.DocumentNumber,
            booking.ProcessingStatus,
            "Visa marked as Needs Correction."
        );
    }

    public async Task<UpdateVisaPayableAmountResult> UpdateVisaPayableAmountAsync(long id, decimal newPayable, CancellationToken ct = default)
    {
        var booking = await _db.SalesVisaApplications
            .Include(v => v.Applicants)
            .FirstOrDefaultAsync(x => x.Id == id, ct);
        if (booking == null)
        {
            return new UpdateVisaPayableAmountResult(false, id, 0m, 0m, 0m, 0m, "none");
        }

        var oldPayable = booking.PayableAmount;
        if (newPayable == oldPayable)
        {
            return new UpdateVisaPayableAmountResult(true, booking.Id, booking.PayableAmount, booking.Profit, oldPayable, 0m, "none");
        }

        var diff = oldPayable - newPayable; // > 0 when reduced (credit), < 0 when increased (debit)
        var delta = Math.Abs(diff);
        var isDecrease = diff > 0m;

        bool isAgent = string.Equals(booking.ClientType, "agent", StringComparison.OrdinalIgnoreCase) ||
                       (!booking.HeadId.HasValue && booking.AgentId.HasValue);

        Head? head = null;
        if (booking.HeadId.HasValue)
        {
            head = await _db.Heads.FirstOrDefaultAsync(h => h.Id == booking.HeadId.Value, ct);
        }

        var paymentMethod = booking.Applicants?
            .Select(a => a.PaymentMethod)
            .FirstOrDefault(m => !string.IsNullOrWhiteSpace(m)) ?? string.Empty;
        bool isCreditOrWallet = paymentMethod.Equals("credit", StringComparison.OrdinalIgnoreCase) ||
                                paymentMethod.Equals("wallet", StringComparison.OrdinalIgnoreCase);

        var bookingIdStr = booking.Id.ToString();
        bool hasActiveCreditReceivable = await _db.CreditReceivables
            .AsNoTracking()
            .AnyAsync(r =>
                r.BookingModule == BookingModule.Visa &&
                (r.BookingId == bookingIdStr || (booking.DocumentNumber != null && r.BookingNumber == booking.DocumentNumber)) &&
                r.Status != ReceivableStatus.Cancelled,
                ct);

        var isPaid = !string.IsNullOrWhiteSpace(booking.PaymentStatus) &&
                     (booking.PaymentStatus.Equals("paid", StringComparison.OrdinalIgnoreCase) ||
                      booking.PaymentStatus.Equals("success", StringComparison.OrdinalIgnoreCase) ||
                      booking.PaymentStatus.Equals("verified", StringComparison.OrdinalIgnoreCase) ||
                      booking.PaymentStatus.Equals("completed", StringComparison.OrdinalIgnoreCase) ||
                      booking.PaymentStatus.Equals("settled", StringComparison.OrdinalIgnoreCase));

        bool impactsAccountBalance = isCreditOrWallet || isPaid || hasActiveCreditReceivable;
        var docLabel = !string.IsNullOrWhiteSpace(booking.DocumentNumber) ? booking.DocumentNumber : $"#{booking.Id}";
        var adjDesc = isDecrease
            ? $"Payable amount reduced for visa application {docLabel} ({oldPayable:N3} BHD -> {newPayable:N3} BHD). Credit: +{delta:N3} BHD."
            : $"Payable amount increased for visa application {docLabel} ({oldPayable:N3} BHD -> {newPayable:N3} BHD). Debit: -{delta:N3} BHD.";

        decimal reportedAdjustment = 0m;

        if (head != null)
        {
            // Ensure a primary booking ledger row exists so historical + adjustment rows never double-count legacy bookings.
            bool hasPrimaryBookingLedger = await _db.HeadLedgers
                .AsNoTracking()
                .AnyAsync(l =>
                    l.HeadId == head.Id &&
                    l.ServiceId == booking.Id &&
                    l.ServiceType != null &&
                    (l.ServiceType.ToLower() == "visa" ||
                     l.ServiceType.ToLower() == "visas" ||
                     l.ServiceType.ToLower() == "visa_application"),
                    ct);

            if (!hasPrimaryBookingLedger)
            {
                _db.HeadLedgers.Add(new HeadLedger
                {
                    HeadId = head.Id,
                    ServiceType = "Visa",
                    ServiceId = booking.Id,
                    Debit = oldPayable,
                    Credit = 0m,
                    Description = TruncateLedgerDescription($"Visa Application #{docLabel}"),
                    CreatedAt = booking.CreatedAt ?? DateTime.UtcNow
                });
            }

            _db.HeadLedgers.Add(new HeadLedger
            {
                HeadId = head.Id,
                ServiceType = "visa_application_payable_adjustment",
                ServiceId = booking.Id,
                Debit = isDecrease ? 0m : delta,
                Credit = isDecrease ? delta : 0m,
                Description = TruncateLedgerDescription(adjDesc),
                CreatedAt = DateTime.UtcNow
            });

            if (impactsAccountBalance && _customerAccountCommandService != null)
            {
                if (isDecrease)
                {
                    await _customerAccountCommandService.ProcessRefundAsync(
                        head.Id,
                        delta,
                        booking.DocumentNumber ?? docLabel,
                        booking.UserId,
                        adjDesc,
                        ct: ct);
                    reportedAdjustment = delta;
                }
                else
                {
                    var (_, receivableCreated) = await _customerAccountCommandService.ProcessBookingChargeIncreaseAsync(
                        head.Id,
                        HeadType.Customer,
                        delta,
                        bookingIdStr,
                        booking.DocumentNumber ?? docLabel,
                        "Visa",
                        booking.UserId,
                        booking.UserId,
                        adjDesc,
                        ct: ct);

                    if (!isCreditOrWallet && isPaid && receivableCreated > 0m)
                    {
                        booking.PaymentStatus = "partially_paid";
                    }
                    reportedAdjustment = -delta;
                }
            }
        }
        else if (isAgent && booking.AgentId.HasValue && _agentsApiClient != null && impactsAccountBalance)
        {
            try
            {
                if (isDecrease)
                {
                    await _agentsApiClient.CreditAgentWalletAsync(booking.AgentId.Value, delta, adjDesc, ct);
                    reportedAdjustment = delta;
                }
                else
                {
                    await _agentsApiClient.DebitAgentWalletAsync(booking.AgentId.Value, delta, adjDesc, ct);
                    reportedAdjustment = -delta;
                }
            }
            catch (Exception ex)
            {
                Console.WriteLine($"[AGENT WALLET ERROR] Failed to adjust agent wallet on payable edit: {ex.Message}");
            }
        }

        booking.PayableAmount = newPayable;
        booking.Profit = booking.PayableAmount - booking.ExpectedSupplierCost;

        if (booking.Applicants != null && booking.Applicants.Count > 0)
        {
            var perApplicant = newPayable / booking.Applicants.Count;
            var fallbackOldPerApplicant = oldPayable / booking.Applicants.Count;
            foreach (var app in booking.Applicants)
            {
                var previousApplicantPayable = app.PayableAmount > 0m ? app.PayableAmount : fallbackOldPerApplicant;
                app.PayableAmount = perApplicant;
                app.Profit = app.PayableAmount - app.ExpectedSupplierCost;
                if (app.UnpaidAmount.HasValue)
                {
                    var alreadyPaid = Math.Max(0m, previousApplicantPayable - app.UnpaidAmount.Value);
                    app.UnpaidAmount = Math.Max(0m, perApplicant - alreadyPaid);
                }
            }
        }

        booking.UpdatedAt = DateTime.UtcNow;
        await _db.SaveChangesAsync(ct);

        if (_profitService != null)
        {
            try
            {
                await _profitService.FinalizeOrUpdateProfitAsync("Visa", bookingIdStr, ct);
            }
            catch (Exception ex)
            {
                Console.WriteLine($"[PROFIT SYNC ERROR] Failed to recalculate profit for visa {booking.Id}: {ex.Message}");
            }
        }

        if (head != null)
        {
            if (_ledgerNotificationService != null)
            {
                await _ledgerNotificationService.PublishLedgerChangedAsync(
                    referenceType: ReferenceTypes.Visa,
                    referenceId: bookingIdStr,
                    headId: head.Id,
                    cancellationToken: ct);
            }

            if (impactsAccountBalance && _walletNotificationService != null)
            {
                await _walletNotificationService.PublishWalletChangedAsync(
                    referenceType: ReferenceTypes.Visa,
                    referenceId: bookingIdStr,
                    ownerId: head.Id,
                    ownerType: head.Type,
                    cancellationToken: ct);
            }

            if (_outstandingNotificationService != null)
            {
                await _outstandingNotificationService.PublishOutstandingChangedAsync(
                    referenceType: ReferenceTypes.Visa,
                    referenceId: bookingIdStr,
                    ownerId: head.Id,
                    ownerType: "customer",
                    cancellationToken: ct);
            }
        }

        return new UpdateVisaPayableAmountResult(
            true,
            booking.Id,
            booking.PayableAmount,
            booking.Profit,
            oldPayable,
            reportedAdjustment,
            isDecrease ? "credit" : "debit"
        );
    }

    private static string? TruncateLedgerDescription(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return text;
        var trimmed = text.Trim();
        return trimmed.Length <= 255 ? trimmed : $"{trimmed[..252]}...";
    }
}
