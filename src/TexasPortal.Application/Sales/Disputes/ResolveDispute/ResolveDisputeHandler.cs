using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.EntityFrameworkCore;
using TexasPortal.Application.Persistence;
using TexasPortal.Contracts.Sales.Disputes;

namespace TexasPortal.Application.Sales.Disputes.ResolveDispute;

public sealed class ResolveDisputeHandler
{
    private readonly ISalesPortalDbContext _db;

    public ResolveDisputeHandler(ISalesPortalDbContext db)
    {
        _db = db;
    }

    public async Task<ResolveDisputeResult> HandleAsync(
        ResolveDisputeCommand command,
        CancellationToken ct = default)
    {
        var request = command.Request;
        var errors = new Dictionary<string, string[]>();

        // 1. Validate action
        var action = (request.Action ?? "").Trim().ToLowerInvariant();
        if (action != "accepted" && action != "rejected")
        {
            errors["action"] = ["Action must be 'accepted' or 'rejected'."];
            return ResolveDisputeResult.ValidationError(errors);
        }

        // 2. Fetch dispute
        var dispute = await _db.Disputes
            .Include(d => d.Head)
            .FirstOrDefaultAsync(d => d.Id == command.DisputeId, ct);

        if (dispute is null)
            return ResolveDisputeResult.NotFound();

        if (!string.Equals(dispute.Status, "open", StringComparison.OrdinalIgnoreCase))
            return ResolveDisputeResult.AlreadyResolved();

        var newStatus = action == "accepted" ? "resolved" : "rejected";
        dispute.Status = newStatus;
        dispute.Resolution = request.Resolution;
        dispute.ResolvedBy = request.ResolvedBy;
        dispute.ResolvedAt = DateTime.UtcNow;
        dispute.UpdatedAt = DateTime.UtcNow;

        // 3. Record approved refund amount without auto-deducting/crediting Head.
        // Financial adjustments are performed manually by accountants.
        if (action == "accepted" && dispute.IsRefund)
        {
            var approved = request.ApprovedRefundAmount ?? dispute.RefundAmount ?? 0m;
            if (approved > 0m)
            {
                dispute.ApprovedRefundAmount = approved;
                dispute.RefundProcessed = false;
                dispute.RefundStatus = "pending_manual";
                dispute.RefundDate = null;
            }
        }

        await _db.SaveChangesAsync(ct);

        var headName = dispute.Head is not null 
            ? string.Join(" ", new[] { dispute.Head.FirstName, dispute.Head.LastName }.Where(s => !string.IsNullOrWhiteSpace(s)))
            : null;

        var response = new DisputeResponse(
            dispute.Id,
            dispute.DocumentNumber,
            dispute.UserId,
            dispute.HeadId,
            headName,
            dispute.DisputableId,
            dispute.DisputableType,
            dispute.Subject,
            dispute.Description,
            dispute.Status,
            dispute.Resolution,
            dispute.ResolutionNote,
            dispute.ResolvedBy,
            dispute.ResolvedAt,
            dispute.IsRefund,
            dispute.RefundAmount,
            dispute.ApprovedRefundAmount,
            dispute.RefundProcessed,
            dispute.RefundStatus,
            dispute.RefundDate,
            dispute.CreatedAt,
            Iban: dispute.Iban,
            Name: dispute.Name);

        return ResolveDisputeResult.Success(response);
    }
}
