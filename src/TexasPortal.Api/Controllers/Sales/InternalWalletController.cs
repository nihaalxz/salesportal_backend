using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using System;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using TexasPortal.Application.Common.Interfaces;
using TexasPortal.Application.Persistence;
using TexasPortal.Contracts.Notifications;
using TexasPortal.Domain.Entities;

using Microsoft.Extensions.DependencyInjection;

namespace TexasPortal.Api.Controllers.Sales
{
    [ApiController]
    [Route("api/internal/wallet")]
    [Microsoft.AspNetCore.Authorization.Authorize(Policy = "OperationsServiceAccess")]
    [Produces("application/json")]
    public sealed class InternalWalletController : ControllerBase
    {
        private ISalesPortalDbContext _db => HttpContext.RequestServices.GetRequiredService<ISalesPortalDbContext>();
        private ILedgerNotificationService _ledgerNotificationService => HttpContext.RequestServices.GetRequiredService<ILedgerNotificationService>();
        private IWalletNotificationService _walletNotificationService => HttpContext.RequestServices.GetRequiredService<IWalletNotificationService>();
        private IOutstandingNotificationService _outstandingNotificationService => HttpContext.RequestServices.GetRequiredService<IOutstandingNotificationService>();

        public InternalWalletController()
        {
        }

        public record WalletTransferRequest(decimal Amount, string Description);
        private sealed record WalletTransferCachedResponse(bool Success, decimal WalletBalance);

        [HttpPost("heads/{id:long}/credit")]
        public Task<IActionResult> CreditHeadWallet(long id, [FromBody] WalletTransferRequest request, CancellationToken ct)
            => ExecuteWalletTransferAsync(id, request, isCredit: true, ct);

        [HttpPost("heads/{id:long}/debit")]
        public Task<IActionResult> DebitHeadWallet(long id, [FromBody] WalletTransferRequest request, CancellationToken ct)
            => ExecuteWalletTransferAsync(id, request, isCredit: false, ct);

        private async Task<IActionResult> ExecuteWalletTransferAsync(
            long id,
            WalletTransferRequest request,
            bool isCredit,
            CancellationToken ct)
        {
            if (request.Amount <= 0)
                return BadRequest("Amount must be greater than zero.");

            var scopedKey = ResolveScopedIdempotencyKey(id, isCredit);
            if (scopedKey != null)
            {
                var existingRecord = await _db.IdempotencyRecords
                    .AsNoTracking()
                    .FirstOrDefaultAsync(r => r.IdempotencyKey == scopedKey, ct);
                if (existingRecord != null)
                {
                    return BuildDuplicateResponse(existingRecord);
                }
            }

            var head = await _db.Heads.FirstOrDefaultAsync(x => x.Id == id, ct);
            if (head == null)
                return NotFound($"Customer Head with ID {id} not found.");

            head.Wallet += isCredit ? request.Amount : -request.Amount;

            var isRefundOrReturn = request.Description != null &&
                (request.Description.Contains("Refund", StringComparison.OrdinalIgnoreCase) ||
                 request.Description.Contains("Return", StringComparison.OrdinalIgnoreCase));

            var isDiscount = isCredit && request.Description != null &&
                (request.Description.Contains("Discount", StringComparison.OrdinalIgnoreCase) ||
                 request.Description.Contains("TXSDISC", StringComparison.OrdinalIgnoreCase));

            var serviceType = isRefundOrReturn
                ? "sales_return"
                : isDiscount
                    ? "discount"
                    : "journal_entry";
            var defaultDesc = isCredit ? "Journal Entry Wallet Credit" : "Journal Entry Wallet Debit";
            var serviceId = DateTime.UtcNow.Ticks;

            _db.HeadLedgers.Add(new HeadLedger
            {
                HeadId = id,
                ServiceType = serviceType,
                ServiceId = serviceId,
                Description = request.Description ?? defaultDesc,
                Debit = isCredit ? 0m : request.Amount,
                Credit = isCredit ? request.Amount : 0m,
                CreatedAt = DateTime.UtcNow
            });

            var responsePayload = JsonSerializer.Serialize(new WalletTransferCachedResponse(true, head.Wallet));
            if (scopedKey != null)
            {
                _db.IdempotencyRecords.Add(new IdempotencyRecord
                {
                    IdempotencyKey = scopedKey,
                    RequestHash = $"{(isCredit ? "credit" : "debit")}:{id}:{request.Amount:0.000}",
                    Status = "Completed",
                    ResponseCode = 200,
                    ResponsePayload = responsePayload,
                    CreatedAt = DateTime.UtcNow,
                    ExpiresAt = DateTime.UtcNow.AddDays(30)
                });
            }

            var refType = (request.Description != null && request.Description.Contains("Reversal", StringComparison.OrdinalIgnoreCase))
                ? ReferenceTypes.JournalReversal
                : ReferenceTypes.JournalEntry;

            var ownerType = string.Equals(head.Type, "agent", StringComparison.OrdinalIgnoreCase) ? "agent" : "customer";

            await _ledgerNotificationService.PublishLedgerChangedAsync(
                referenceType: refType,
                referenceId: serviceId.ToString(),
                headId: id,
                cancellationToken: ct);

            await _walletNotificationService.PublishWalletChangedAsync(
                referenceType: refType,
                referenceId: serviceId.ToString(),
                ownerId: id,
                ownerType: ownerType,
                cancellationToken: ct);

            await _outstandingNotificationService.PublishOutstandingChangedAsync(
                referenceType: refType,
                referenceId: serviceId.ToString(),
                ownerId: id,
                ownerType: ownerType,
                cancellationToken: ct);

            try
            {
                await _db.SaveChangesAsync(ct);
            }
            catch (DbUpdateException) when (scopedKey != null)
            {
                var racedRecord = await _db.IdempotencyRecords
                    .AsNoTracking()
                    .FirstOrDefaultAsync(r => r.IdempotencyKey == scopedKey, ct);
                if (racedRecord != null)
                {
                    return BuildDuplicateResponse(racedRecord);
                }

                throw;
            }

            return Ok(new { Success = true, WalletBalance = head.Wallet });
        }

        private string? ResolveScopedIdempotencyKey(long headId, bool isCredit)
        {
            if (Request?.Headers == null || !Request.Headers.TryGetValue("X-Idempotency-Key", out var headerValues))
            {
                return null;
            }

            var rawKey = headerValues.ToString().Trim();
            if (string.IsNullOrWhiteSpace(rawKey))
            {
                return null;
            }

            var prefix = $"wallet:{(isCredit ? "c" : "d")}:{headId}:";
            var maxRawLen = 128 - prefix.Length;
            var normalized = rawKey.Length > maxRawLen ? rawKey[..maxRawLen] : rawKey;
            return prefix + normalized;
        }

        private IActionResult BuildDuplicateResponse(IdempotencyRecord existingRecord)
        {
            if (string.Equals(existingRecord.Status, "Completed", StringComparison.OrdinalIgnoreCase) &&
                !string.IsNullOrWhiteSpace(existingRecord.ResponsePayload))
            {
                var cached = JsonSerializer.Deserialize<WalletTransferCachedResponse>(existingRecord.ResponsePayload);
                if (cached != null)
                {
                    return Ok(new { Success = cached.Success, WalletBalance = cached.WalletBalance, IdempotentReplay = true });
                }
            }

            return Conflict(new { Message = "A duplicate wallet transfer with this idempotency key is already recorded." });
        }
    }
}
