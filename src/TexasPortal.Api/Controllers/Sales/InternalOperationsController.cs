using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using QuestPDF.Fluent;
using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using TexasPortal.Application.Persistence;
using TexasPortal.Application.Sales;
using TexasPortal.Application.Sales.Ocr;
using TexasPortal.Application.Sales.Queries;
using TexasPortal.Application.Sales.Receipts;
using TexasPortal.Contracts.Common;
using TexasPortal.Contracts.Sales.Bookings;
using TexasPortal.Contracts.Sales.Dashboard;
using TexasPortal.Contracts.Sales.Heads;
using TexasPortal.Contracts.Sales.Leads;
using TexasPortal.Contracts.Sales.Notifications;
using TexasPortal.Contracts.Sales.Ocr;
using TexasPortal.Contracts.Sales.Receipts;
using TexasPortal.Domain.Entities;
using TexasPortal.Infrastructure.Services.Ocr;

namespace TexasPortal.Api.Controllers.Sales;

[ApiController]
[Route("api/internal/operations")]
[Microsoft.AspNetCore.Authorization.Authorize(Policy = "OperationsServiceAccess")]
[Produces("application/json")]
public sealed class InternalOperationsController : ControllerBase
{
    private readonly IOperationsReadService _readService;
    private readonly IOperationsWriteService _writeService;
    private readonly ISalesPortalDbContext _db;

    public InternalOperationsController(IOperationsReadService readService, IOperationsWriteService writeService, ISalesPortalDbContext db)
    {
        _readService = readService;
        _writeService = writeService;
        _db = db;
    }



    [HttpGet("suppliers")]
    public async Task<IActionResult> GetSuppliers(CancellationToken ct)
    {
        var agentsApiClient = HttpContext.RequestServices.GetService<TexasPortal.Application.Sales.Queries.IAgentsApiClient>();
        if (agentsApiClient != null)
        {
            var suppliers = await agentsApiClient.GetSuppliersAsync(ct);
            return Ok(suppliers);
        }
        return Ok(new List<object>());
    }

    [HttpGet("banks/operations")]
    public async Task<IActionResult> GetOperationsBanks(CancellationToken ct)
    {
        var agentsApiClient = HttpContext.RequestServices.GetService<TexasPortal.Application.Sales.Queries.IAgentsApiClient>();
        if (agentsApiClient != null)
        {
            var banks = await agentsApiClient.GetOperationsBanksAsync(ct);
            return Ok(banks);
        }
        return Ok(new List<object>());
    }

    // â”€â”€â”€ Sales Visa Applications â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€
    [HttpGet("visas")]
    [ProducesResponseType(typeof(PagedResponse<VisaApplicationSummaryResponse>), 200)]
    [ProducesResponseType(401)]
    public async Task<IActionResult> GetVisas(
        [FromQuery] int page = 1, [FromQuery] int pageSize = 10,
        [FromQuery] string? status = null, [FromQuery] string? search = null,
        [FromQuery] DateTime? startDate = null, [FromQuery] DateTime? endDate = null,
        [FromQuery] bool? handledByOperationsOnly = null,
        CancellationToken ct = default)
    {
        if (page < 1 || pageSize is < 1 or > 1000) return BadRequest("Invalid paging parameters.");

        var result = await _readService.GetVisaApplicationsAsync(page, pageSize, status, search, startDate, endDate, handledByOperationsOnly: handledByOperationsOnly, ct: ct);
        return Ok(result);
    }

    [HttpGet("visas/bahrain-print-pending")]
    [ProducesResponseType(typeof(PagedResponse<BahrainPrintPendingApplicantDto>), 200)]
    [ProducesResponseType(401)]
    public async Task<IActionResult> GetBahrainPrintPendingVisas(
        [FromQuery] int page = 1,
        [FromQuery] int pageSize = 100,
        [FromQuery] string? search = null,
        CancellationToken ct = default)
    {
        if (page < 1 || pageSize is < 1 or > 500) return BadRequest("Invalid paging parameters.");

        var result = await _readService.GetBahrainPrintPendingVisasAsync(page, pageSize, search, ct);
        return Ok(result);
    }

    [HttpGet("visas/{id:long}")]
    [ProducesResponseType(typeof(VisaApplicationDetailResponse), 200)]
    [ProducesResponseType(401), ProducesResponseType(404)]
    public async Task<IActionResult> GetVisaDetails([FromRoute] long id, CancellationToken ct)
    {
        var result = await _readService.GetVisaApplicationByIdAsync(id, ct);
        return result is null ? NotFound() : Ok(result);
    }

    // â”€â”€â”€ VFS Appointments â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€
    [HttpGet("vfs-appointments")]
    [HttpGet("vfs")]
    [ProducesResponseType(typeof(PagedResponse<VfsAppointmentSummaryResponse>), 200)]
    [ProducesResponseType(401)]
    public async Task<IActionResult> GetVfsAppointments(
        [FromQuery] int page = 1, [FromQuery] int pageSize = 10,
        [FromQuery] string? status = null, [FromQuery] string? search = null,
        [FromQuery] DateTime? startDate = null, [FromQuery] DateTime? endDate = null,
        CancellationToken ct = default)
    {
        if (page < 1 || pageSize is < 1 or > 1000) return BadRequest("Invalid paging parameters.");

        var result = await _readService.GetVfsAppointmentsAsync(page, pageSize, status, search, startDate, endDate, ct: ct);
        return Ok(result);
    }

    [HttpGet("vfs-appointments/{id:long}")]
    [HttpGet("vfs/{id:long}")]
    [HttpGet("vfs-appointment/{id:long}")]
    [ProducesResponseType(typeof(VfsAppointmentDetailResponse), 200)]
    [ProducesResponseType(401), ProducesResponseType(404)]
    public async Task<IActionResult> GetVfsAppointmentDetails([FromRoute] long id, CancellationToken ct)
    {
        var result = await _readService.GetVfsAppointmentByIdAsync(id, ct);
        return result is null ? NotFound() : Ok(result);
    }

    // â”€â”€â”€ Holiday Packages â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€
    [HttpGet("holiday-packages")]
    [ProducesResponseType(typeof(PagedResponse<HolidayPackageSummaryResponse>), 200)]
    [ProducesResponseType(401)]
    public async Task<IActionResult> GetHolidayPackages(
        [FromQuery] int page = 1, [FromQuery] int pageSize = 10,
        [FromQuery] string? status = null, [FromQuery] string? search = null,
        [FromQuery] DateTime? startDate = null, [FromQuery] DateTime? endDate = null,
        CancellationToken ct = default)
    {
        if (page < 1 || pageSize is < 1 or > 1000) return BadRequest("Invalid paging parameters.");

        var result = await _readService.GetHolidayPackagesAsync(page, pageSize, status, search, startDate, endDate, ct: ct);
        return Ok(result);
    }

    [HttpGet("holiday-packages/{id:long}")]
    [ProducesResponseType(typeof(HolidayPackageDetailResponse), 200)]
    [ProducesResponseType(401), ProducesResponseType(404)]
    public async Task<IActionResult> GetHolidayPackageDetails([FromRoute] long id, CancellationToken ct)
    {
        var result = await _readService.GetHolidayPackageByIdAsync(id, ct);
        return result is null ? NotFound() : Ok(result);
    }

    // ─── Open Deals ────────────────────────────────────────────────────────
    [HttpGet("open-deals")]
    [ProducesResponseType(typeof(PagedResponse<OpenDealEntryResponse>), 200)]
    [ProducesResponseType(401)]
    public async Task<IActionResult> GetOpenDeals(
        [FromQuery] int page = 1, [FromQuery] int pageSize = 20,
        [FromQuery] string? serviceType = null, [FromQuery] string? search = null,
        long? salesmanId = null, [FromQuery] string? paymentStatus = null,
        [FromQuery] DateTime? startDate = null, [FromQuery] DateTime? endDate = null,
        [FromQuery] string? dealStatus = null,
        CancellationToken ct = default)
    {
        if (page < 1 || pageSize is < 1 or > 1000) return BadRequest("Invalid paging parameters.");
        var result = await _readService.GetOpenDealsAsync(page, pageSize, serviceType, search, salesmanId, paymentStatus, startDate, endDate, dealStatus, ct);
        return Ok(result);
    }

    [HttpGet("open-deals/summary")]
    [ProducesResponseType(typeof(OpenDealsSummaryResponse), 200)]
    [ProducesResponseType(401)]
    public async Task<IActionResult> GetOpenDealsSummary(
        [FromQuery] string? serviceType = null, [FromQuery] string? search = null,
        long? salesmanId = null, [FromQuery] string? paymentStatus = null,
        [FromQuery] DateTime? startDate = null, [FromQuery] DateTime? endDate = null,
        [FromQuery] string? dealStatus = null,
        CancellationToken ct = default)
    {
        var result = await _readService.GetOpenDealsSummaryAsync(serviceType, search, salesmanId, paymentStatus, startDate, endDate, dealStatus, ct);
        return Ok(result);
    }

    // ─── Flights ────────────────────────────────────────────────────────────
    [HttpGet("flights")]
    [ProducesResponseType(typeof(PagedResponse<FlightBookingSummaryResponse>), 200)]
    [ProducesResponseType(401)]
    public async Task<IActionResult> GetFlights(
        [FromQuery] int page = 1, [FromQuery] int pageSize = 10,
        [FromQuery] string? status = null, [FromQuery] string? search = null,
        [FromQuery] DateTime? startDate = null, [FromQuery] DateTime? endDate = null,
        CancellationToken ct = default)
    {
        if (page < 1 || pageSize is < 1 or > 1000) return BadRequest("Invalid paging parameters.");
        var result = await _readService.GetFlightBookingsAsync(page, pageSize, status, search, startDate, endDate, ct: ct);
        return Ok(result);
    }

    [HttpGet("flights/{id:long}")]
    [ProducesResponseType(typeof(FlightBookingDetailResponse), 200)]
    [ProducesResponseType(401), ProducesResponseType(404)]
    public async Task<IActionResult> GetFlightDetails([FromRoute] long id, CancellationToken ct)
    {
        var result = await _readService.GetFlightBookingByIdAsync(id, ct);
        return result is null ? NotFound() : Ok(result);
    }

    // â”€â”€â”€ Hotels â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€
    [HttpGet("hotels")]
    [ProducesResponseType(typeof(PagedResponse<HotelBookingSummaryResponse>), 200)]
    [ProducesResponseType(401)]
    public async Task<IActionResult> GetHotels(
        [FromQuery] int page = 1, [FromQuery] int pageSize = 10,
        [FromQuery] string? status = null, [FromQuery] string? search = null,
        [FromQuery] DateTime? startDate = null, [FromQuery] DateTime? endDate = null,
        CancellationToken ct = default)
    {
        if (page < 1 || pageSize is < 1 or > 1000) return BadRequest("Invalid paging parameters.");
        var result = await _readService.GetHotelBookingsAsync(page, pageSize, status, search, startDate, endDate, ct: ct);
        return Ok(result);
    }

    [HttpGet("hotels/{id:long}")]
    [ProducesResponseType(typeof(HotelBookingDetailResponse), 200)]
    [ProducesResponseType(401), ProducesResponseType(404)]
    public async Task<IActionResult> GetHotelDetails([FromRoute] long id, CancellationToken ct)
    {
        var result = await _readService.GetHotelBookingByIdAsync(id, ct);
        return result is null ? NotFound() : Ok(result);
    }

    // â”€â”€â”€ Transportations â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€
    [HttpGet("transportations")]
    [HttpGet("transportation")]
    [HttpGet("transport")]
    [ProducesResponseType(typeof(PagedResponse<TransportationSummaryResponse>), 200)]
    [ProducesResponseType(401)]
    public async Task<IActionResult> GetTransportations(
        [FromQuery] int page = 1, [FromQuery] int pageSize = 10,
        [FromQuery] string? status = null, [FromQuery] string? search = null,
        [FromQuery] DateTime? startDate = null, [FromQuery] DateTime? endDate = null,
        CancellationToken ct = default)
    {
        if (page < 1 || pageSize is < 1 or > 1000) return BadRequest("Invalid paging parameters.");
        var result = await _readService.GetTransportationsAsync(page, pageSize, status, search, startDate, endDate, ct: ct);
        return Ok(result);
    }

    [HttpGet("transportations/{id:long}")]
    [HttpGet("transportation/{id:long}")]
    [HttpGet("transport/{id:long}")]
    [ProducesResponseType(typeof(TransportationDetailResponse), 200)]
    [ProducesResponseType(401), ProducesResponseType(404)]
    public async Task<IActionResult> GetTransportationDetails([FromRoute] long id, CancellationToken ct)
    {
        var result = await _readService.GetTransportationByIdAsync(id, ct);
        return result is null ? NotFound() : Ok(result);
    }

    // â”€â”€â”€ Other Services â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€
    [HttpGet("other-services")]
    [ProducesResponseType(typeof(PagedResponse<OtherServiceSummaryResponse>), 200)]
    [ProducesResponseType(401)]
    public async Task<IActionResult> GetOtherServices(
        [FromQuery] int page = 1, [FromQuery] int pageSize = 10,
        [FromQuery] string? status = null, [FromQuery] string? search = null,
        [FromQuery] DateTime? startDate = null, [FromQuery] DateTime? endDate = null,
        CancellationToken ct = default)
    {
        if (page < 1 || pageSize is < 1 or > 1000) return BadRequest("Invalid paging parameters.");
        var result = await _readService.GetOtherServicesAsync(page, pageSize, status, search, startDate, endDate, ct: ct);
        return Ok(result);
    }

    [HttpGet("other-services/{id:long}")]
    [ProducesResponseType(typeof(OtherServiceDetailResponse), 200)]
    [ProducesResponseType(401), ProducesResponseType(404)]
    public async Task<IActionResult> GetOtherServiceDetails([FromRoute] long id, CancellationToken ct)
    {
        var result = await _readService.GetOtherServiceByIdAsync(id, ct);
        return result is null ? NotFound() : Ok(result);
    }

    // â”€â”€â”€ Heads â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€
    [HttpGet("heads")]
    [HttpGet("salesmen/{salesmanId:long}/heads")]
    [ProducesResponseType(typeof(PagedResponse<HeadSummaryResponse>), 200)]
    [ProducesResponseType(401)]
    public async Task<IActionResult> GetHeads(
        [FromQuery] int page = 1, [FromQuery] int pageSize = 500,
        [FromQuery] string? search = null,
        [FromQuery] string? type = null,
        long? salesmanId = null,
        [FromQuery] string? sortBy = null,
        [FromQuery] string? sortOrder = null,
        [FromQuery] string? balanceFilter = null,
        [FromQuery] DateTime? startDate = null,
        [FromQuery] DateTime? endDate = null,
        CancellationToken ct = default)
    {
        if (!salesmanId.HasValue && long.TryParse(Request.Query["salesmanId"], out var qsId))
        {
            salesmanId = qsId;
        }

        if (page < 1 || pageSize is < 1 or > 5000) return BadRequest("Invalid paging parameters.");
        var result = await _readService.GetHeadsAsync(page, pageSize, search, type, salesmanId, sortBy, sortOrder, balanceFilter, startDate, endDate, ct);
        return Ok(result);
    }

    [HttpGet("heads/summary")]
    [ProducesResponseType(typeof(HeadSummaryStatsResponse), 200)]
    [ProducesResponseType(401)]
    public async Task<IActionResult> GetHeadsSummary(
        long? salesmanId = null,
        [FromQuery] DateTime? startDate = null,
        [FromQuery] DateTime? endDate = null,
        CancellationToken ct = default)
    {
        if (!salesmanId.HasValue && long.TryParse(Request.Query["salesmanId"], out var qsId))
        {
            salesmanId = qsId;
        }

        var result = await _readService.GetHeadsSummaryAsync(salesmanId, startDate, endDate, ct);
        return Ok(result);
    }

    [HttpGet("heads/{id:long}")]
    [ProducesResponseType(typeof(HeadDetailResponse), 200)]
    [ProducesResponseType(401), ProducesResponseType(404)]
    public async Task<IActionResult> GetHeadDetails([FromRoute] long id, [FromQuery] string? type = null, CancellationToken ct = default)
    {
        var result = await _readService.GetHeadByIdAsync(id, type, ct);
        return result is null ? NotFound() : Ok(result);
    }

    [HttpPut("heads/{id:long}")]
    [ProducesResponseType(typeof(HeadDetailResponse), 200)]
    [ProducesResponseType(400), ProducesResponseType(401), ProducesResponseType(404)]
    public async Task<IActionResult> UpdateHead(
        [FromRoute] long id,
        [FromBody] UpdateHeadRequest request,
        CancellationToken ct = default)
    {
        var handler = HttpContext.RequestServices.GetRequiredService<TexasPortal.Application.Sales.Heads.UpdateHead.UpdateHeadHandler>();
        var result = await handler.HandleAsync(
            new TexasPortal.Application.Sales.Heads.UpdateHead.UpdateHeadCommand(0, id, request, IsInternalOperations: true),
            ct);

        return result.Status switch
        {
            TexasPortal.Application.Sales.Heads.UpdateHead.UpdateHeadResultStatus.Success => Ok(result.Response),
            TexasPortal.Application.Sales.Heads.UpdateHead.UpdateHeadResultStatus.ValidationError =>
                BadRequest(new
                {
                    Message = result.Errors != null
                        ? string.Join(" ", System.Linq.Enumerable.SelectMany(result.Errors.Values, v => v))
                        : "Validation failed.",
                    Errors = result.Errors
                }),
            TexasPortal.Application.Sales.Heads.UpdateHead.UpdateHeadResultStatus.NotFound =>
                NotFound(new { Message = $"Head #{id} not found." }),
            _ => BadRequest(new { Message = "Failed to update head." })
        };
    }

    [HttpDelete("heads/{id:long}")]
    [ProducesResponseType(204)]
    [ProducesResponseType(401), ProducesResponseType(404)]
    public async Task<IActionResult> DeleteHead([FromRoute] long id, CancellationToken ct = default)
    {
        var deleted = await _writeService.DeleteHeadAsync(id, ct);
        return deleted ? NoContent() : NotFound(new { Message = $"Head #{id} not found." });
    }

    [HttpGet("heads/{id:long}/ledger")]
    [ProducesResponseType(typeof(PagedResponse<HeadLedgerEntryResponse>), 200)]
    [ProducesResponseType(401)]
    public async Task<IActionResult> GetHeadLedger(
        [FromRoute] long id,
        [FromQuery] int page = 1, [FromQuery] int pageSize = 20,
        [FromQuery] string? type = null,
        [FromQuery] System.DateTime? startDate = null,
        [FromQuery] System.DateTime? endDate = null,
        [FromQuery] string? serviceType = null,
        [FromQuery] string? search = null,
        [FromQuery] string? sort = null,
        CancellationToken ct = default)
    {
        if (page < 1 || pageSize is < 1 or > 10000) return BadRequest("Invalid paging parameters.");
        var result = await _readService.GetHeadLedgerAsync(id, page, pageSize, type, startDate, endDate, serviceType, search, sort, ct);
        return Ok(result);
    }

    // â”€â”€â”€ Leads â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€
    [HttpGet("leads")]
    [ProducesResponseType(typeof(PagedResponse<LeadSummaryResponse>), 200)]
    [ProducesResponseType(401)]
    public async Task<IActionResult> GetLeads(
        [FromQuery] int page = 1, [FromQuery] int pageSize = 10,
        [FromQuery] string? status = null, [FromQuery] string? search = null,
        CancellationToken ct = default)
    {
        if (page < 1 || pageSize is < 1 or > 1000) return BadRequest("Invalid paging parameters.");
        var result = await _readService.GetLeadsAsync(page, pageSize, status, search, ct);
        return Ok(result);
    }

    [HttpGet("leads/{id:long}")]
    [ProducesResponseType(typeof(LeadDetailResponse), 200)]
    [ProducesResponseType(401), ProducesResponseType(404)]
    public async Task<IActionResult> GetLeadDetails([FromRoute] long id, CancellationToken ct)
    {
        var result = await _readService.GetLeadByIdAsync(id, ct);
        return result is null ? NotFound() : Ok(result);
    }

    // â”€â”€â”€ Receipts â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€
    [HttpGet("receipts")]
    [ProducesResponseType(typeof(PagedResponse<ReceiptSummaryResponse>), 200)]
    [ProducesResponseType(401)]
    public async Task<IActionResult> GetReceipts(
        [FromQuery] int page = 1, [FromQuery] int pageSize = 10,
        [FromQuery] string? search = null,
        [FromQuery] DateTime? startDate = null, [FromQuery] DateTime? endDate = null,
        CancellationToken ct = default)
    {
        if (page < 1 || pageSize is < 1 or > 1000) return BadRequest("Invalid paging parameters.");
        var result = await _readService.GetReceiptsAsync(page, pageSize, search, startDate, endDate, ct);
        return Ok(result);
    }

    [HttpGet("receipts/{id:long}")]
    [ProducesResponseType(typeof(ReceiptDetailResponse), 200)]
    [ProducesResponseType(401), ProducesResponseType(404)]
    public async Task<IActionResult> GetReceiptDetails([FromRoute] long id, CancellationToken ct)
    {
        var result = await _readService.GetReceiptByIdAsync(id, ct);
        return result is null ? NotFound() : Ok(result);
    }

    [HttpPost("receipts")]
    [ProducesResponseType(typeof(ReceiptDetailResponse), 200)]
    [ProducesResponseType(400)]
    [ProducesResponseType(401)]
    public async Task<IActionResult> CreateReceipt([FromBody] CreateInternalReceiptRequest request, CancellationToken ct)
    {
        if (request == null) return BadRequest("Request body cannot be null.");

        // Idempotency: Return existing receipt if ExternalReference already processed
        if (!string.IsNullOrWhiteSpace(request.ExternalReference))
        {
            var existingReceipt = await _db.Receipts
                .AsNoTracking()
                .FirstOrDefaultAsync(r => r.ExternalReference == request.ExternalReference && r.DeletedAt == null, ct);

            if (existingReceipt != null)
            {
                var existingDetails = await _readService.GetReceiptByIdAsync(existingReceipt.Id, ct);
                if (existingDetails != null) return Ok(existingDetails);
            }
        }

        if (request.Amount <= 0)
        {
            return BadRequest("Receipt amount must be greater than zero.");
        }

        var head = await _db.Heads.FirstOrDefaultAsync(h => h.Id == request.HeadId && h.DeletedAt == null, ct);
        if (head == null)
        {
            return BadRequest($"Head with ID {request.HeadId} was not found.");
        }

        var isAgent = string.Equals(head.Type, "agent", StringComparison.OrdinalIgnoreCase);

        var docGen = HttpContext.RequestServices.GetRequiredService<TexasPortal.Domain.Common.IDocumentNumberGenerator>();
        var docNo = await docGen.GenerateDocumentNumberAsync("TXSRCPT", "Seq_ReceiptDocumentNo", ct);
        var rand = new Random();
        var receiptId = "TX" + rand.Next(100000, 1000000);

        var safeNarration = string.IsNullOrWhiteSpace(request.Notes) ? "Payment Collection" : request.Notes.Trim();
        var safePaymentMode = (request.PaymentMode ?? "cash").Trim().ToLowerInvariant();

        var env = HttpContext.RequestServices.GetService<Microsoft.AspNetCore.Hosting.IWebHostEnvironment>();
        var savedProof = await Base64FileHelper.SavePaymentProofAsync(request.PaymentProof, env?.WebRootPath ?? "", ct);

        var receipt = new Receipt
        {
            DocumentNumber = docNo,
            CreatedBy = request.SalesmanId > 0 ? request.SalesmanId : head.CreatedBy,
            ReceiptId = receiptId,
            HeadId = !isAgent ? request.HeadId : null,
            AgentId = isAgent ? request.HeadId : null,
            Narration = safeNarration,
            Service = "deposit",
            ReceiptType = TexasPortal.Domain.Enums.ReceiptType.WalletDeposit,
            Amount = request.Amount,
            PaymentMode = safePaymentMode,
            BankId = request.DestinationBankId,
            BankName = request.DestinationName,
            Status = "pending",
            PaymentProof = savedProof,
            ExternalReference = request.ExternalReference,
            Source = "accounts_portal",
            CreatedAt = request.ReceiptDate ?? DateTime.UtcNow,
            UpdatedAt = DateTime.UtcNow
        };

        _db.Receipts.Add(receipt);
        await _db.SaveChangesAsync(ct);

        // Authoritatively approve the receipt through the approval orchestrator (performs FIFO allocations & wallet credit)
        var orchestrator = HttpContext.RequestServices.GetRequiredService<TexasPortal.Application.Sales.Receipts.Approval.ReceiptApprovalOrchestrator>();
        var approverUserId = request.SalesmanId > 0 ? request.SalesmanId : (head.CreatedBy ?? 1);

        var approvalResult = await orchestrator.HandleAsync(
            new TexasPortal.Application.Sales.Receipts.Approval.ReceiptApprovalCommand(receipt.Id, approverUserId), ct);

        if (!approvalResult.IsSuccess && approvalResult.StatusCode != 200)
        {
            return StatusCode(approvalResult.StatusCode, new { Message = approvalResult.Message });
        }

        var details = await _readService.GetReceiptByIdAsync(receipt.Id, ct);
        return Ok(details);
    }

    // â”€â”€â”€ Dashboard Summary â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€
    [HttpGet("dashboard/summary")]
    [ProducesResponseType(typeof(DashboardSummaryResponse), 200)]
    [ProducesResponseType(401)]
    public async Task<IActionResult> GetDashboardSummary(CancellationToken ct)
    {
        var result = await _readService.GetDashboardSummaryAsync(ct);
        return Ok(result);
    }

    [HttpGet("dashboard/operational-counts")]
    [ProducesResponseType(typeof(TexasPortal.Contracts.Sales.Dashboard.OperationalStatusCountsResponse), 200)]
    [ProducesResponseType(401)]
    public async Task<IActionResult> GetOperationalStatusCounts([FromQuery] bool? handledByOperationsOnly = null, CancellationToken ct = default)
    {
        var result = await _readService.GetOperationalStatusCountsAsync(handledByOperationsOnly, ct);
        return Ok(result);
    }
    // â”€â”€â”€ Salesmen â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€
    [HttpGet("salesmen")]
    [ProducesResponseType(typeof(System.Collections.Generic.IEnumerable<TexasPortal.Contracts.Sales.Salesmen.SalesmanResponse>), 200)]
    [ProducesResponseType(401)]
    public async Task<IActionResult> GetSalesmen(CancellationToken ct)
    {
        var result = await _readService.GetSalesmenAsync(ct);
        return Ok(result);
    }

    [HttpGet("booking-financials/summary")]
    [ProducesResponseType(typeof(TexasPortal.Contracts.Sales.Performance.OperationalBookingFinancialsSummaryResponse), 200)]
    [ProducesResponseType(401)]
    public async Task<IActionResult> GetBookingFinancialsSummary(
        [FromQuery] DateTime? startDate = null,
        [FromQuery] DateTime? endDate = null,
        [FromQuery] string? dealStatus = null,
        long? salesmanId = null,
        CancellationToken ct = default)
    {
        var result = await _readService.GetBookingFinancialsSummaryAsync(startDate, endDate, dealStatus, salesmanId, ct);
        return Ok(result);
    }

    [HttpGet("salesmen/report")]
    [ProducesResponseType(typeof(System.Collections.Generic.IEnumerable<TexasPortal.Contracts.Sales.Salesmen.SalesmanReportResponse>), 200)]
    [ProducesResponseType(401)]
    public async Task<IActionResult> GetSalesmenReport(
        [FromQuery] DateTime? startDate = null,
        [FromQuery] DateTime? endDate = null,
        CancellationToken ct = default)
    {
        var result = await _readService.GetSalesmenReportAsync(startDate, endDate, ct);
        return Ok(result);
    }

    [HttpGet("salesmen/{salesmanId:long}/service-entries")]
    [ProducesResponseType(typeof(System.Collections.Generic.IEnumerable<TexasPortal.Contracts.Sales.Salesmen.SalesmanServiceEntryResponse>), 200)]
    [ProducesResponseType(401)]
    public async Task<IActionResult> GetSalesmanServiceEntries(
        [FromRoute] long salesmanId,
        [FromQuery] string? salesmanName = null,
        [FromQuery] DateTime? startDate = null,
        [FromQuery] DateTime? endDate = null,
        CancellationToken ct = default)
    {
        if (salesmanId <= 0 && !string.IsNullOrWhiteSpace(salesmanName))
        {
            var u = await _db.Users.FirstOrDefaultAsync(x => x.Name.ToLower() == salesmanName.ToLower(), ct);
            if (u != null) salesmanId = u.Id;
        }
        var result = await _readService.GetSalesmanServiceEntriesAsync(salesmanId, startDate, endDate, ct);
        return Ok(result);
    }

    [HttpGet("salesmen/{salesmanId:long}/profit-records")]
    public async Task<IActionResult> GetSalesmanProfitRecords(
        [FromRoute] long salesmanId,
        [FromQuery] DateTime? startDate = null,
        [FromQuery] DateTime? endDate = null,
        CancellationToken ct = default)
    {
        var profitService = HttpContext.RequestServices.GetRequiredService<TexasPortal.Application.Sales.Profit.ISalesmanProfitService>();
        var records = await profitService.GetSalesmanProfitItemDtosAsync(salesmanId, startDate, endDate, ct);
        return Ok(records);
    }

    public record UpdateStatusRequest(string Status, decimal? Cost, string? PaymentReference = null, string? BankName = null, long? BankId = null);

    public record SyncActualCostRequest(
        string? Service_Type,
        string? ServiceType,
        string? Service_Id,
        string? ServiceId,
        decimal Actual_Cost,
        decimal ActualCost,
        decimal Sales_Returns,
        decimal SalesReturns
    );

    [Microsoft.AspNetCore.Authorization.AllowAnonymous]
    [HttpPost("/flight-bookings/{id:long}/payment-status")]
    public async Task<IActionResult> UpdateFlightPaymentStatus(long id, [FromBody] UpdateStatusRequest request, CancellationToken ct)
    {
        var booking = await _db.FlightBookings.FirstOrDefaultAsync(x => x.Id == id, ct);
        if (booking == null) return NotFound();
        
        var oldStatus = booking.PaymentStatus;
        if (!string.IsNullOrWhiteSpace(request.Status)) booking.PaymentStatus = request.Status;
        if (request.Cost.HasValue && request.Cost.Value > 0)
        {
            booking.ExpectedSupplierCost = request.Cost.Value;
            booking.Profit = booking.PayableAmount - booking.ExpectedSupplierCost;
            if (booking.SupplierId.HasValue && booking.SupplierId.Value > 0) booking.IsInhouse = false;
        }
        await _db.SaveChangesAsync(ct);

        if (!string.Equals(oldStatus, booking.PaymentStatus, StringComparison.OrdinalIgnoreCase))
        {
            await TexasPortal.Application.Sales.Notifications.NotificationHelper.CreateStatusChangedNotificationAsync(
                _db, booking.UserId, "flight_booking", id, booking.PaymentStatus, booking.PayableAmount,
                $"{booking.FromLocation} -> {booking.ToLocation}", ct, booking.DocumentNumber);
        }

        await FinalizeProfitHelperAsync("Flight", id.ToString(), ct);
        return Ok();
    }

    [Microsoft.AspNetCore.Authorization.AllowAnonymous]
    [HttpPost("/hotel-bookings/{id:long}/payment-status")]
    public async Task<IActionResult> UpdateHotelPaymentStatus(long id, [FromBody] UpdateStatusRequest request, CancellationToken ct)
    {
        var booking = await _db.HotelBookings.FirstOrDefaultAsync(x => x.Id == id, ct);
        if (booking == null) return NotFound();
        
        var oldStatus = booking.PaymentStatus;
        if (!string.IsNullOrWhiteSpace(request.Status)) booking.PaymentStatus = request.Status;
        if (request.Cost.HasValue && request.Cost.Value > 0)
        {
            booking.ExpectedSupplierCost = request.Cost.Value;
            booking.Profit = booking.PayableAmount - booking.ExpectedSupplierCost;
            if (booking.SupplierId.HasValue && booking.SupplierId.Value > 0) booking.IsInhouse = false;
        }
        await _db.SaveChangesAsync(ct);

        if (!string.Equals(oldStatus, booking.PaymentStatus, StringComparison.OrdinalIgnoreCase))
        {
            await TexasPortal.Application.Sales.Notifications.NotificationHelper.CreateStatusChangedNotificationAsync(
                _db, booking.UserId, "hotel_booking", id, booking.PaymentStatus, booking.PayableAmount,
                $"{booking.GuestName} - {booking.Country}", ct, booking.DocumentNumber);
        }

        await FinalizeProfitHelperAsync("Hotel", id.ToString(), ct);
        return Ok();
    }

    [Microsoft.AspNetCore.Authorization.AllowAnonymous]
    [HttpPost("/holiday-packages/{id:long}/payment-status")]
    public async Task<IActionResult> UpdateHolidayPaymentStatus(long id, [FromBody] UpdateStatusRequest request, CancellationToken ct)
    {
        var booking = await _db.HolidayPackages.FirstOrDefaultAsync(x => x.Id == id, ct);
        if (booking == null) return NotFound();
        
        var oldStatus = booking.PaymentStatus;
        if (!string.IsNullOrWhiteSpace(request.Status)) booking.PaymentStatus = request.Status;
        if (request.Cost.HasValue && request.Cost.Value > 0)
        {
            booking.ExpectedSupplierCost = request.Cost.Value;
            booking.Profit = booking.PayableAmount - booking.ExpectedSupplierCost;
            if (booking.SupplierId.HasValue && booking.SupplierId.Value > 0) booking.IsInhouse = false;
        }
        await _db.SaveChangesAsync(ct);

        if (!string.Equals(oldStatus, booking.PaymentStatus, StringComparison.OrdinalIgnoreCase))
        {
            await TexasPortal.Application.Sales.Notifications.NotificationHelper.CreateStatusChangedNotificationAsync(
                _db, booking.CreatedBy, "holiday_package", id, booking.PaymentStatus, booking.PayableAmount,
                $"{booking.PassengerName} - {booking.Country}", ct, booking.DocumentNumber);
        }

        await FinalizeProfitHelperAsync("Holiday", id.ToString(), ct);
        return Ok();
    }

    [Microsoft.AspNetCore.Authorization.AllowAnonymous]
    [HttpPost("/vfs-appointments/{id:long}/payment-status")]
    public async Task<IActionResult> UpdateVfsPaymentStatus(long id, [FromBody] UpdateStatusRequest request, CancellationToken ct)
    {
        var booking = await _db.VfsAppointments.FirstOrDefaultAsync(x => x.Id == id, ct);
        if (booking == null) return NotFound();
        
        var oldStatus = booking.PaymentStatus;
        if (!string.IsNullOrWhiteSpace(request.Status)) booking.PaymentStatus = request.Status;
        if (request.Cost.HasValue && request.Cost.Value > 0)
        {
            booking.ExpectedSupplierCost = request.Cost.Value;
            booking.Profit = booking.PayableAmount - booking.ExpectedSupplierCost;
            if (booking.SupplierId.HasValue && booking.SupplierId.Value > 0) booking.IsInhouse = false;
        }
        await _db.SaveChangesAsync(ct);

        if (!string.Equals(oldStatus, booking.PaymentStatus, StringComparison.OrdinalIgnoreCase))
        {
            await TexasPortal.Application.Sales.Notifications.NotificationHelper.CreateStatusChangedNotificationAsync(
                _db, booking.CreatedBy, "vfs_appointment", id, booking.PaymentStatus, booking.PayableAmount,
                $"{booking.Name} - {booking.Country}", ct, booking.DocumentNumber);
        }

        await FinalizeProfitHelperAsync("VFS", id.ToString(), ct);
        return Ok();
    }

    [Microsoft.AspNetCore.Authorization.AllowAnonymous]
    [HttpPost("/transportations/{id:long}/payment-status")]
    public async Task<IActionResult> UpdateTransportationPaymentStatus(long id, [FromBody] UpdateStatusRequest request, CancellationToken ct)
    {
        var booking = await _db.Transportations.FirstOrDefaultAsync(x => x.Id == id, ct);
        if (booking == null) return NotFound();
        
        var oldStatus = booking.PaymentStatus;
        if (!string.IsNullOrWhiteSpace(request.Status)) booking.PaymentStatus = request.Status;
        if (request.Cost.HasValue && request.Cost.Value > 0)
        {
            booking.ExpectedSupplierCost = request.Cost.Value;
            booking.Profit = booking.PayableAmount - booking.ExpectedSupplierCost;
            if (booking.SupplierId.HasValue && booking.SupplierId.Value > 0) booking.IsInhouse = false;
        }
        await _db.SaveChangesAsync(ct);

        if (!string.Equals(oldStatus, booking.PaymentStatus, StringComparison.OrdinalIgnoreCase))
        {
            await TexasPortal.Application.Sales.Notifications.NotificationHelper.CreateStatusChangedNotificationAsync(
                _db, booking.CreatedBy, "transportation", id, booking.PaymentStatus, booking.PayableAmount,
                $"{booking.Name} - {booking.Vehicle}", ct, booking.DocumentNumber);
        }

        await FinalizeProfitHelperAsync("Transport", id.ToString(), ct);
        return Ok();
    }

    [Microsoft.AspNetCore.Authorization.AllowAnonymous]
    [HttpPost("/other-services/{id:long}/payment-status")]
    public async Task<IActionResult> UpdateOtherServicePaymentStatus(long id, [FromBody] UpdateStatusRequest request, CancellationToken ct)
    {
        var booking = await _db.OtherServices.FirstOrDefaultAsync(x => x.Id == id, ct);
        if (booking == null) return NotFound();
        
        var oldStatus = booking.PaymentStatus;
        if (!string.IsNullOrWhiteSpace(request.Status)) booking.PaymentStatus = request.Status;
        if (request.Cost.HasValue && request.Cost.Value > 0)
        {
            booking.ExpectedSupplierCost = request.Cost.Value;
            booking.Profit = booking.PayableAmount - booking.ExpectedSupplierCost;
            if (booking.SupplierId.HasValue && booking.SupplierId.Value > 0) booking.IsInhouse = false;
        }
        await _db.SaveChangesAsync(ct);

        if (!string.Equals(oldStatus, booking.PaymentStatus, StringComparison.OrdinalIgnoreCase))
        {
            await TexasPortal.Application.Sales.Notifications.NotificationHelper.CreateStatusChangedNotificationAsync(
                _db, booking.CreatedBy, "other_service", id, booking.PaymentStatus, booking.PayableAmount,
                $"{booking.Name} - {booking.ServiceName}", ct, booking.DocumentNumber);
        }

        await FinalizeProfitHelperAsync("Other", id.ToString(), ct);
        return Ok();
    }

    [Microsoft.AspNetCore.Authorization.AllowAnonymous]
    [HttpPost("/sales-visa/applications/{id:long}/payment-status")]
    public async Task<IActionResult> UpdateVisaPaymentStatus(long id, [FromBody] UpdateStatusRequest request, CancellationToken ct)
    {
        var booking = await _db.SalesVisaApplications.FirstOrDefaultAsync(x => x.Id == id, ct);
        if (booking == null) return NotFound();
        
        var oldStatus = booking.PaymentStatus;
        if (!string.IsNullOrWhiteSpace(request.Status)) booking.PaymentStatus = request.Status;
        if (request.Cost.HasValue && request.Cost.Value > 0)
        {
            booking.ExpectedSupplierCost = request.Cost.Value;
            booking.Profit = booking.PayableAmount - booking.ExpectedSupplierCost;
            if (booking.SupplierId.HasValue && booking.SupplierId.Value > 0) booking.IsInhouse = false;
        }
        await _db.SaveChangesAsync(ct);

        if (!string.Equals(oldStatus, booking.PaymentStatus, StringComparison.OrdinalIgnoreCase))
        {
            await TexasPortal.Application.Sales.Notifications.NotificationHelper.CreateStatusChangedNotificationAsync(
                _db, booking.UserId, "visa_application", id, booking.PaymentStatus, booking.PayableAmount,
                $"{booking.VisaPackName}", ct, booking.DocumentNumber);
        }

        await FinalizeProfitHelperAsync("Visa", id.ToString(), ct);
        return Ok();
    }

    [HttpPost("receipts/{id:long}/payment-status")]
    public async Task<IActionResult> UpdateReceiptPaymentStatus(long id, [FromBody] UpdateStatusRequest request, CancellationToken ct)
    {
        var receipt = await _db.Receipts
            .Include(x => x.Head)
            .FirstOrDefaultAsync(x => x.Id == id, ct);
        if (receipt == null) return NotFound();

        var oldStatus = receipt.Status;
        var targetStatus = (request.Status ?? "").Trim().ToLowerInvariant();

        if (!string.IsNullOrWhiteSpace(request.PaymentReference))
        {
            receipt.PaymentReference = request.PaymentReference.Trim();
        }
        if (request.BankId.HasValue)
        {
            receipt.BankId = request.BankId.Value;
        }
        if (!string.IsNullOrWhiteSpace(request.BankName))
        {
            receipt.BankName = request.BankName.Trim();
        }

        if (string.Equals(oldStatus, request.Status, StringComparison.OrdinalIgnoreCase))
        {
            if (!string.IsNullOrWhiteSpace(request.PaymentReference) || !string.IsNullOrWhiteSpace(request.BankName) || request.BankId.HasValue)
            {
                await _db.SaveChangesAsync(ct);
            }
            return Ok();
        }

        // 1. Approval path: delegate directly to the single authoritative orchestrator
        if (targetStatus == "success" || targetStatus == "approved")
        {
            var orchestrator = HttpContext.RequestServices.GetRequiredService<TexasPortal.Application.Sales.Receipts.Approval.ReceiptApprovalOrchestrator>();
            var currentUser = HttpContext.RequestServices.GetRequiredService<TexasPortal.Application.Common.Interfaces.ICurrentUser>();
            var accountantUserId = currentUser.UserId ?? 1;

            var approvalResult = await orchestrator.HandleAsync(
                new TexasPortal.Application.Sales.Receipts.Approval.ReceiptApprovalCommand(id, accountantUserId), ct);

            if (!approvalResult.IsSuccess && approvalResult.StatusCode != 200)
            {
                return StatusCode(approvalResult.StatusCode, new { Message = approvalResult.Message });
            }

            if (!string.IsNullOrWhiteSpace(request.PaymentReference) || !string.IsNullOrWhiteSpace(request.BankName) || request.BankId.HasValue)
            {
                if (!string.IsNullOrWhiteSpace(request.PaymentReference))
                {
                    receipt.PaymentReference = request.PaymentReference.Trim();
                }
                if (request.BankId.HasValue)
                {
                    receipt.BankId = request.BankId.Value;
                }
                if (!string.IsNullOrWhiteSpace(request.BankName))
                {
                    receipt.BankName = request.BankName.Trim();
                }
                await _db.SaveChangesAsync(ct);
            }

            return Ok();
        }

        // 2. Reversal path: transitioning from success to non-success
        if (string.Equals(oldStatus, "success", StringComparison.OrdinalIgnoreCase)
            && targetStatus != "success" && targetStatus != "approved"
            && receipt.HeadId.HasValue
            && receipt.Head != null)
        {
            // Reverse wallet balance ONLY for wallet deposits
            if (receipt.Service.Equals("wallet_deposit", StringComparison.OrdinalIgnoreCase))
            {
                receipt.Head.Wallet -= receipt.Amount;
            }

            // Reversing ledger entry: Debit (reversal of credit)
            _db.HeadLedgers.Add(new HeadLedger
            {
                HeadId = receipt.HeadId.Value,
                ServiceType = receipt.Service,
                ServiceId = receipt.Id,
                Description = $"Payment reversed/cancelled via Receipt {receipt.ReceiptId}: {receipt.Narration}",
                Debit = receipt.Amount,
                Credit = 0,
                CreatedAt = DateTime.UtcNow
            });
        }

        receipt.Status = request.Status;
        receipt.UpdatedAt = DateTime.UtcNow;

        await _db.SaveChangesAsync(ct);

        if (!string.Equals(oldStatus, request.Status, StringComparison.OrdinalIgnoreCase) && receipt.CreatedBy.HasValue)
        {
            await TexasPortal.Application.Sales.Notifications.NotificationHelper.CreateStatusChangedNotificationAsync(
                _db, receipt.CreatedBy.Value, "receipt", id, request.Status, receipt.Amount,
                $"{receipt.Narration}", ct, receipt.DocumentNumber ?? receipt.ReceiptId);
        }

        return Ok();
    }

    [HttpPost("/services/sync-actual-cost")]
    public async Task<IActionResult> SyncActualCost([FromBody] SyncActualCostRequest request, CancellationToken ct)
    {
        var serviceId = !string.IsNullOrWhiteSpace(request.Service_Id) ? request.Service_Id : request.ServiceId ?? string.Empty;
        var serviceType = !string.IsNullOrWhiteSpace(request.Service_Type) ? request.Service_Type : request.ServiceType ?? string.Empty;
        var actualCost = request.Actual_Cost != 0 ? request.Actual_Cost : request.ActualCost;
        var salesReturns = request.Sales_Returns != 0 ? request.Sales_Returns : request.SalesReturns;

        if (string.IsNullOrWhiteSpace(serviceId))
        {
            return BadRequest("Invalid service_id.");
        }

        long.TryParse(serviceId, out var parsedId);
        var serviceTypeLower = serviceType.ToLowerInvariant();

        if (serviceTypeLower.Contains("visa"))
        {
            var booking = await _db.SalesVisaApplications.FirstOrDefaultAsync(
                x => (parsedId > 0 && x.Id == parsedId) || x.DocumentNumber == serviceId || (serviceId != null && serviceId.Length >= 5 && x.DocumentNumber != null && x.DocumentNumber.EndsWith(serviceId)), ct);
            if (booking != null)
            {
                booking.ExpectedSupplierCost = actualCost;
                var netSelling = salesReturns > 0 ? Math.Max(0, booking.PayableAmount - salesReturns) : booking.PayableAmount;
                booking.Profit = netSelling - actualCost;
                booking.UpdatedAt = DateTime.UtcNow;
            }
        }
        else if (serviceTypeLower.Contains("vfs"))
        {
            var booking = await _db.VfsAppointments.FirstOrDefaultAsync(
                x => (parsedId > 0 && x.Id == parsedId) || x.DocumentNumber == serviceId || (serviceId != null && serviceId.Length >= 5 && x.DocumentNumber != null && x.DocumentNumber.EndsWith(serviceId)), ct);
            if (booking != null)
            {
                booking.ExpectedSupplierCost = actualCost;
                var netSelling = salesReturns > 0 ? Math.Max(0, booking.PayableAmount - salesReturns) : booking.PayableAmount;
                booking.Profit = netSelling - actualCost;
                booking.UpdatedAt = DateTime.UtcNow;
            }
        }
        else if (serviceTypeLower.Contains("holiday"))
        {
            var booking = await _db.HolidayPackages.FirstOrDefaultAsync(
                x => (parsedId > 0 && x.Id == parsedId) || x.DocumentNumber == serviceId || (serviceId != null && serviceId.Length >= 5 && x.DocumentNumber != null && x.DocumentNumber.EndsWith(serviceId)), ct);
            if (booking != null)
            {
                booking.ExpectedSupplierCost = actualCost;
                var netSelling = salesReturns > 0 ? Math.Max(0, booking.PayableAmount - salesReturns) : booking.PayableAmount;
                booking.Profit = netSelling - actualCost;
                booking.UpdatedAt = DateTime.UtcNow;
            }
        }
        else if (serviceTypeLower.Contains("flight"))
        {
            var booking = await _db.FlightBookings.FirstOrDefaultAsync(
                x => (parsedId > 0 && x.Id == parsedId) || x.DocumentNumber == serviceId || (serviceId != null && serviceId.Length >= 5 && x.DocumentNumber != null && x.DocumentNumber.EndsWith(serviceId)), ct);
            if (booking != null)
            {
                booking.ExpectedSupplierCost = actualCost;
                var netSelling = salesReturns > 0 ? Math.Max(0, booking.PayableAmount - salesReturns) : booking.PayableAmount;
                booking.Profit = netSelling - actualCost;
                booking.UpdatedAt = DateTime.UtcNow;
            }
        }
        else if (serviceTypeLower.Contains("hotel"))
        {
            var booking = await _db.HotelBookings.FirstOrDefaultAsync(
                x => (parsedId > 0 && x.Id == parsedId) || x.DocumentNumber == serviceId || (serviceId != null && serviceId.Length >= 5 && x.DocumentNumber != null && x.DocumentNumber.EndsWith(serviceId)), ct);
            if (booking != null)
            {
                booking.ExpectedSupplierCost = actualCost;
                var netSelling = salesReturns > 0 ? Math.Max(0, booking.PayableAmount - salesReturns) : booking.PayableAmount;
                booking.Profit = netSelling - actualCost;
                booking.UpdatedAt = DateTime.UtcNow;
            }
        }
        else if (serviceTypeLower.Contains("transport"))
        {
            var booking = await _db.Transportations.FirstOrDefaultAsync(
                x => (parsedId > 0 && x.Id == parsedId) || x.DocumentNumber == serviceId || (serviceId != null && serviceId.Length >= 5 && x.DocumentNumber != null && x.DocumentNumber.EndsWith(serviceId)), ct);
            if (booking != null)
            {
                booking.ExpectedSupplierCost = actualCost;
                var netSelling = salesReturns > 0 ? Math.Max(0, booking.PayableAmount - salesReturns) : booking.PayableAmount;
                booking.Profit = netSelling - actualCost;
                booking.UpdatedAt = DateTime.UtcNow;
            }
        }
        else if (serviceTypeLower.Contains("other"))
        {
            var booking = await _db.OtherServices.FirstOrDefaultAsync(
                x => (parsedId > 0 && x.Id == parsedId) || x.DocumentNumber == serviceId || (serviceId != null && serviceId.Length >= 5 && x.DocumentNumber != null && x.DocumentNumber.EndsWith(serviceId)), ct);
            if (booking != null)
            {
                booking.ExpectedSupplierCost = actualCost;
                var netSelling = salesReturns > 0 ? Math.Max(0, booking.PayableAmount - salesReturns) : booking.PayableAmount;
                booking.Profit = netSelling - actualCost;
                booking.UpdatedAt = DateTime.UtcNow;
            }
        }

        await _db.SaveChangesAsync(ct);
        await FinalizeProfitHelperAsync(serviceType, serviceId, ct);
        return Ok();
    }

    // â”€â”€â”€ Visa Processing Actions â”€â”€â”€

    [HttpPost("sales-visa/applicants/{firstApplicantId:long}/update-visa-id")]
    [Consumes("multipart/form-data")]
    public async Task<IActionResult> UpdateVisaId(long firstApplicantId, [FromForm] ProcessVisaRequest request, CancellationToken ct)
    {
        var applicant = await _db.SalesVisaApplicants.FirstOrDefaultAsync(x => x.Id == firstApplicantId, ct);
        if (applicant == null) return NotFound("Applicant not found.");

        var booking = await _db.SalesVisaApplications
            .Include(x => x.Head)
            .FirstOrDefaultAsync(x => x.Id == applicant.SalesVisaApplicationId, ct);
        if (booking == null) return NotFound("Application not found.");

        if (booking.OperationClosed)
        {
            return BadRequest(new { message = "Cannot update a closed visa application." });
        }

        var normProcStatus = (booking.ProcessingStatus ?? string.Empty).Trim().ToLowerInvariant().Replace("_", " ");
        if (normProcStatus is "operator work complete" or "approved" or "printed" or "rejected" or "completed" or "deal cancelled" or "needs correction")
        {
            return BadRequest(new { message = "Operator processing and initial fee entry are locked at the current status. Subsequent payments are handled in Accounts Portal." });
        }

        if (!string.IsNullOrWhiteSpace(request.VisaAppId))
        {
            var trimmedRef = request.VisaAppId.Trim();
            var exists = await _db.SalesVisaApplicants
                .AnyAsync(x => x.SalesVisaApplicationId != booking.Id && x.GovtFeeReference == trimmedRef, ct);
            if (exists)
            {
                return BadRequest(new { message = $"Government Application / Ref No '{trimmedRef}' is already used by another visa application." });
            }
        }

        var govtFees = GetEffectiveGovtFees(request.GovtFees);
        if (request.IsAdditive || govtFees.Count > 1)
        {
            return BadRequest(new { message = "Operations only records the initial government fee payment. Subsequent payments must be processed in the Accounts Portal." });
        }

        var allApplicants = await _db.SalesVisaApplicants
            .Where(x => x.SalesVisaApplicationId == booking.Id)
            .ToListAsync(ct);

        foreach (var app in allApplicants)
        {
            app.VisaAppId = request.VisaAppId;
            app.GovtFeeReference = request.VisaAppId;
            app.ProcessedBy = request.ProcessedBy;
            app.UpdatedAt = DateTime.UtcNow;
        }

        booking.ProcessingStatus = "under review";
        booking.UpdatedAt = DateTime.UtcNow;

        var agentsApiClient = HttpContext.RequestServices.GetService<TexasPortal.Application.Sales.Queries.IAgentsApiClient>();

        var existingVisaFees = await _db.SalesVisaGovtFees
            .Where(g => g.SalesVisaApplicantId == firstApplicantId)
            .OrderBy(g => g.Id)
            .ToListAsync(ct);

        if (govtFees.Count > 0 && existingVisaFees.Any(f =>
            string.Equals(f.Status, "verified", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(f.Status, "paid", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(f.Status, "approved", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(f.Status, "posted", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(f.Status, "success", StringComparison.OrdinalIgnoreCase)))
        {
            return BadRequest(new { message = "The initial government fee payment is already approved in Accounts Portal. Subsequent payments must be made in Accounts Portal." });
        }

        var updatedRowKeys = new HashSet<string>();

        string? resolvedVisaCountryName = null;
        if (govtFees.Count > 0 && agentsApiClient != null)
        {
            try
            {
                var countries = await agentsApiClient.GetVisaCountriesAsync(ct);
                resolvedVisaCountryName = countries.FirstOrDefault(c => c.Id == booking.CountryId)?.Name;
            }
            catch { }
        }

        var visaSyncHeadName = booking.Head != null
            ? $"{booking.Head.FirstName} {booking.Head.LastName}".Trim()
            : booking.Agent?.Trim();
        var visaSyncApplicantNames = string.Join(", ", allApplicants
            .Select(a => string.Join(" ", new[] { a.Prefix, a.FName, a.LName }.Where(s => !string.IsNullOrWhiteSpace(s))))
            .Where(n => !string.IsNullOrWhiteSpace(n))
            .Distinct());

        foreach (var fee in govtFees)
        {
            var path = await SaveFileAsync(fee.PaymentProof, "govt_fee_proofs", ct);
            SalesVisaGovtFee? existingRow = null;

            if (!string.IsNullOrWhiteSpace(fee.RowKey))
            {
                existingRow = existingVisaFees.FirstOrDefault(e => e.RowKey == fee.RowKey);
            }
            if (existingRow == null && !string.IsNullOrWhiteSpace(fee.TransactionNo))
            {
                existingRow = existingVisaFees.FirstOrDefault(e => !string.IsNullOrEmpty(e.PaymentReference) && string.Equals(e.PaymentReference, fee.TransactionNo, StringComparison.OrdinalIgnoreCase));
            }

            bool isDirectBankFee = fee.PayImmediatelyFromBank || (fee.SourceBankId.HasValue && fee.SourceBankId.Value > 0);
            var targetRowKey = existingRow?.RowKey ?? (string.IsNullOrWhiteSpace(fee.RowKey) ? Guid.NewGuid().ToString("D") : fee.RowKey);
            fee.RowKey = targetRowKey;

            if (isDirectBankFee)
            {
                if (agentsApiClient == null)
                    return StatusCode(503, new { message = "Accounts integration client is unavailable." });
                if (!fee.SourceBankId.HasValue || fee.SourceBankId.Value <= 0)
                    return BadRequest(new { message = "Please select a valid Bank Account for immediate payment." });
                if (fee.Amount <= 0)
                    return BadRequest(new { message = "Amount must be greater than zero when paying directly from a Bank Account." });

                var bankDisplayName = string.IsNullOrWhiteSpace(fee.SourceBankName) ? $"Bank #{fee.SourceBankId.Value}" : fee.SourceBankName.Trim();
                var syncItemsForBank = existingVisaFees
                    .Where(f => existingRow == null || f.Id != existingRow.Id)
                    .Select(f => new TexasPortal.Application.Sales.Queries.GovtFeeSyncItem(
                        f.Amount, f.SupplierId, f.SupplierName, f.PaymentReference, f.Description, f.RowKey, f.SourceBankId, f.SourceBankId.HasValue))
                    .ToList();
                syncItemsForBank.Add(new TexasPortal.Application.Sales.Queries.GovtFeeSyncItem(
                    fee.Amount,
                    null,
                    $"Direct Bank - {bankDisplayName}",
                    fee.TransactionNo,
                    BuildVisaGovtFeeSyncDescription(booking, visaSyncHeadName, visaSyncApplicantNames, resolvedVisaCountryName, fee.GovtFeeDescription),
                    targetRowKey,
                    fee.SourceBankId,
                    true));

                var strictSync = await agentsApiClient.SyncGovtSupplierPaymentsStrictAsync(
                    booking.Id.ToString(), "Visa", request.ProcessedBy, syncItemsForBank, ct);
                if (!strictSync.Success)
                {
                    return StatusCode(
                        strictSync.StatusCode > 0 ? strictSync.StatusCode : 400,
                        new { message = strictSync.ErrorMessage ?? "Failed to deduct payment from bank account." });
                }

                var matchedBankRes = strictSync.Payments.FirstOrDefault(p => p.RowKey == targetRowKey)
                    ?? strictSync.Payments.OrderByDescending(p => p.PaymentId).FirstOrDefault();
                var resolvedBankName = !string.IsNullOrWhiteSpace(matchedBankRes?.SourceBankName)
                    ? matchedBankRes!.SourceBankName!
                    : bankDisplayName;
                var isApprovedInAccounts = string.Equals(matchedBankRes?.Status, "Approved", StringComparison.OrdinalIgnoreCase);

                var resolvedBankAmount = matchedBankRes != null && matchedBankRes.Amount > 0m
                    ? matchedBankRes.Amount
                    : fee.Amount;

                if (existingRow != null)
                {
                    existingRow.Amount = resolvedBankAmount;
                    existingRow.SupplierId = null;
                    existingRow.SupplierName = $"Direct Bank - {resolvedBankName}";
                    existingRow.SourceBankId = matchedBankRes?.SourceBankId ?? fee.SourceBankId;
                    existingRow.SourceBankName = resolvedBankName;
                    if (matchedBankRes != null && matchedBankRes.PaymentId > 0)
                        existingRow.AccountsPaymentId = matchedBankRes.PaymentId;
                    if (isApprovedInAccounts) existingRow.Status = "verified";
                    if (!string.IsNullOrWhiteSpace(fee.GovtFeeDescription)) existingRow.Description = fee.GovtFeeDescription;
                    if (!string.IsNullOrWhiteSpace(fee.TransactionNo)) existingRow.PaymentReference = fee.TransactionNo;
                    if (path != null) existingRow.PaymentProof = path;
                    else if (!string.IsNullOrWhiteSpace(fee.ExistingPaymentProof)) existingRow.PaymentProof = fee.ExistingPaymentProof;
                    existingRow.UpdatedAt = DateTime.UtcNow;
                    updatedRowKeys.Add(existingRow.RowKey);
                }
                else
                {
                    var newBankFee = new SalesVisaGovtFee
                    {
                        RowKey = targetRowKey,
                        SalesVisaApplicantId = firstApplicantId,
                        AccountsPaymentId = matchedBankRes != null && matchedBankRes.PaymentId > 0 ? matchedBankRes.PaymentId : null,
                        SupplierId = null,
                        SupplierName = $"Direct Bank - {resolvedBankName}",
                        SourceBankId = matchedBankRes?.SourceBankId ?? fee.SourceBankId,
                        SourceBankName = resolvedBankName,
                        Amount = resolvedBankAmount,
                        Description = fee.GovtFeeDescription,
                        PaymentReference = fee.TransactionNo,
                        Status = isApprovedInAccounts ? "verified" : "recorded",
                        PaymentProof = path ?? fee.ExistingPaymentProof,
                        CreatedAt = DateTime.UtcNow,
                        UpdatedAt = DateTime.UtcNow
                    };
                    _db.SalesVisaGovtFees.Add(newBankFee);
                    updatedRowKeys.Add(targetRowKey);
                }

                if (matchedBankRes != null && matchedBankRes.PaymentId > 0)
                {
                    var linkExists = await _db.GovtFeePaymentLinks.AnyAsync(
                        l => l.FeeTable == "sales_visa_govt_fees" && l.RowKey == targetRowKey, ct);
                    if (!linkExists)
                    {
                        _db.GovtFeePaymentLinks.Add(new GovtFeePaymentLink
                        {
                            FeeTable = "sales_visa_govt_fees",
                            RowKey = targetRowKey,
                            AccountsPaymentId = matchedBankRes.PaymentId,
                            AmountAtLinkTime = resolvedBankAmount,
                            LinkedAt = DateTime.UtcNow,
                            CreatedAt = DateTime.UtcNow
                        });
                    }
                }

                if (isApprovedInAccounts)
                {
                    booking.ProcessingStatus = "Operator Work Complete";
                    booking.UpdatedAt = DateTime.UtcNow;
                }

                continue;
            }

            if (existingRow != null)
            {
                existingRow.Amount = fee.Amount;
                if (fee.SupplierId.HasValue && fee.SupplierId.Value > 0) existingRow.SupplierId = fee.SupplierId.Value;
                if (!string.IsNullOrWhiteSpace(fee.SupplierName)) existingRow.SupplierName = fee.SupplierName;
                if (!string.IsNullOrWhiteSpace(fee.GovtFeeDescription)) existingRow.Description = fee.GovtFeeDescription;
                if (!string.IsNullOrWhiteSpace(fee.TransactionNo)) existingRow.PaymentReference = fee.TransactionNo;
                if (path != null) existingRow.PaymentProof = path;
                else if (!string.IsNullOrWhiteSpace(fee.ExistingPaymentProof)) existingRow.PaymentProof = fee.ExistingPaymentProof;
                existingRow.UpdatedAt = DateTime.UtcNow;
                updatedRowKeys.Add(existingRow.RowKey);
                fee.RowKey = existingRow.RowKey;
            }
            else
            {
                var newRowKey = string.IsNullOrWhiteSpace(fee.RowKey) ? Guid.NewGuid().ToString("D") : fee.RowKey;
                var newFee = new SalesVisaGovtFee
                {
                    RowKey = newRowKey,
                    SalesVisaApplicantId = firstApplicantId,
                    SupplierId = fee.SupplierId,
                    SupplierName = fee.SupplierName,
                    Amount = fee.Amount,
                    Description = fee.GovtFeeDescription,
                    PaymentReference = fee.TransactionNo,
                    Status = "recorded",
                    PaymentProof = path ?? fee.ExistingPaymentProof,
                    CreatedAt = DateTime.UtcNow,
                    UpdatedAt = DateTime.UtcNow
                };
                _db.SalesVisaGovtFees.Add(newFee);
                updatedRowKeys.Add(newRowKey);
                fee.RowKey = newRowKey;
            }
        }

        // Delete unlinked recorded rows explicitly removed by user
        var unlinkedRemoved = existingVisaFees.Where(e => !updatedRowKeys.Contains(e.RowKey) && e.AccountsPaymentId == null && e.Status == "recorded").ToList();
        if (unlinkedRemoved.Any())
        {
            _db.SalesVisaGovtFees.RemoveRange(unlinkedRemoved);
        }

        await _db.SaveChangesAsync(ct);

        // Calculate authoritative total cost
        var currentFees = await _db.SalesVisaGovtFees
            .Where(g => g.SalesVisaApplicantId == firstApplicantId)
            .ToListAsync(ct);

        var totalGovtCost = currentFees.Sum(f => f.Amount);
        if (currentFees.Count > 0)
        {
            booking.ExpectedSupplierCost = totalGovtCost;
            booking.Profit = booking.PayableAmount - booking.ExpectedSupplierCost;
            foreach (var app in allApplicants)
            {
                app.ExpectedSupplierCost = totalGovtCost / Math.Max(1, allApplicants.Count);
                app.Profit = app.PayableAmount - app.ExpectedSupplierCost;
            }
        }

        if (agentsApiClient != null && !govtFees.Any(f => f.PayImmediatelyFromBank || (f.SourceBankId.HasValue && f.SourceBankId.Value > 0)))
        {
            var syncFees = currentFees.Select(f => new TexasPortal.Application.Sales.Queries.GovtFeeSyncItem(
                f.Amount,
                f.SupplierId,
                f.SupplierName,
                f.PaymentReference,
                BuildVisaGovtFeeSyncDescription(booking, visaSyncHeadName, visaSyncApplicantNames, resolvedVisaCountryName, f.Description),
                f.RowKey)).ToList();
            var syncResults = await agentsApiClient.SyncGovtSupplierPaymentsWithDetailsAsync(booking.Id.ToString(), "Visa", request.ProcessedBy, syncFees, ct);
            if (syncResults.Count > 0)
            {
                foreach (var res in syncResults)
                {
                    if (string.IsNullOrWhiteSpace(res.RowKey)) continue;
                    var matchedFee = currentFees.FirstOrDefault(f => f.RowKey == res.RowKey);
                    if (matchedFee != null && matchedFee.AccountsPaymentId == null)
                    {
                        matchedFee.AccountsPaymentId = res.PaymentId;
                    }
                }
            }
        }

        await _db.SaveChangesAsync(ct);

        var queueNotificationService = HttpContext.RequestServices.GetService<TexasPortal.Application.Common.Interfaces.IOperationalQueueNotificationService>();
        if (queueNotificationService != null)
        {
            try
            {
                await queueNotificationService.PublishOperationalQueueChangedAsync(
                    referenceType: TexasPortal.Contracts.Notifications.ReferenceTypes.Visa,
                    referenceId: booking.Id.ToString(),
                    queueType: "visa",
                    includeOperationsRole: true,
                    cancellationToken: ct);
            }
            catch { }
        }

        return Ok();
    }

    private static string BuildVisaGovtFeeSyncDescription(
        SalesVisaApplication booking,
        string? headName,
        string? applicantNames,
        string? countryName,
        string? operatorNote)
    {
        var docNo = !string.IsNullOrWhiteSpace(booking.DocumentNumber)
            ? booking.DocumentNumber.Trim()
            : $"#{booking.Id}";

        var parts = new List<string> { $"Govt fee paid for Visa {docNo}" };
        if (!string.IsNullOrWhiteSpace(headName))
            parts.Add($"Head: {headName.Trim()}");
        if (!string.IsNullOrWhiteSpace(applicantNames))
            parts.Add($"Applicant: {applicantNames.Trim()}");
        if (!string.IsNullOrWhiteSpace(countryName))
            parts.Add($"Country: {countryName.Trim()}");
        if (!string.IsNullOrWhiteSpace(booking.VisaPackName))
            parts.Add($"Package: {booking.VisaPackName.Trim()}");

        var note = operatorNote?.Trim();
        if (!string.IsNullOrWhiteSpace(note) &&
            !string.Equals(note, "INITIAL PAYMENT", StringComparison.OrdinalIgnoreCase) &&
            !string.Equals(note, "Government Payment Log", StringComparison.OrdinalIgnoreCase) &&
            !string.Equals(note, "Government Fee", StringComparison.OrdinalIgnoreCase) &&
            !note.StartsWith("Govt fee paid for Visa", StringComparison.OrdinalIgnoreCase))
        {
            parts.Add($"Note: {note}");
        }

        var combined = string.Join(" | ", parts);
        return combined.Length <= 480 ? combined : combined[..477] + "...";
    }

    [HttpPost("sales-visa/applicants/{firstApplicantId:long}/edit-visa-id")]
    public async Task<IActionResult> EditVisaId(long firstApplicantId, [FromBody] EditGovRefRequest request, CancellationToken ct)
    {
        var applicant = await _db.SalesVisaApplicants.FirstOrDefaultAsync(x => x.Id == firstApplicantId, ct);
        if (applicant == null) return NotFound();

        if (!string.IsNullOrWhiteSpace(request.VisaAppId))
        {
            var trimmedRef = request.VisaAppId.Trim();
            var exists = await _db.SalesVisaApplicants
                .AnyAsync(x => x.SalesVisaApplicationId != applicant.SalesVisaApplicationId && x.GovtFeeReference == trimmedRef, ct);
            if (exists)
            {
                return BadRequest(new { message = $"Government Application / Ref No '{trimmedRef}' is already used by another visa application." });
            }
        }

        var allApplicants = await _db.SalesVisaApplicants
            .Where(x => x.SalesVisaApplicationId == applicant.SalesVisaApplicationId)
            .ToListAsync(ct);

        foreach (var app in allApplicants)
        {
            app.VisaAppId = request.VisaAppId;
            app.GovtFeeReference = request.VisaAppId;
            app.ProcessedBy = request.ProcessedBy;
            app.UpdatedAt = DateTime.UtcNow;
        }

        await _db.SaveChangesAsync(ct);
        return Ok();
    }

    [HttpPost("sales-visa/applications/{id:long}/operator-complete")]
    public async Task<IActionResult> CompleteOperatorVisaWork(long id, [FromBody] OperatorCompleteVisaWorkInternalRequest? request, CancellationToken ct)
    {
        var result = await _writeService.CompleteOperatorVisaWorkAsync(id, request?.ProcessedBy ?? 0, ct);
        if (!result.Success)
        {
            return StatusCode(result.StatusCode, new { message = result.Message });
        }

        return Ok(new
        {
            success = true,
            visaId = result.VisaId,
            documentNumber = result.DocumentNumber,
            processingStatus = result.ProcessingStatus,
            approvedInitialFee = result.ApprovedInitialFee
        });
    }

    [HttpPost("sales-visa/applications/{id:long}/approve")]
    [Consumes("multipart/form-data")]
    public async Task<IActionResult> ApproveVisa(long id, [FromForm] ApproveVisaRequest request, CancellationToken ct)
    {
        var booking = await _db.SalesVisaApplications.FirstOrDefaultAsync(x => x.Id == id, ct);
        if (booking == null) return NotFound();

        if (booking.OperationClosed)
        {
            return BadRequest(new { message = "Cannot approve a closed visa application." });
        }

        var normStatus = (booking.ProcessingStatus ?? string.Empty).Trim().ToLowerInvariant().Replace("_", " ");
        var isAlreadyApproved = normStatus == "approved";
        if (normStatus != "operator work complete" && normStatus != "govt portal processing" && normStatus != "needs correction" && !isAlreadyApproved)
        {
            return BadRequest(new { message = $"Visa can only be approved after Operator Work Complete, while Govt Portal Processing, or Needs Correction (current: {booking.ProcessingStatus})." });
        }

        var path = await SaveFileAsync(request.VisaDocument, "visa_documents", ct);

        booking.ProcessingStatus = "approved";
        if (!string.IsNullOrWhiteSpace(path)) booking.VisaDocument = path;
        if (!string.IsNullOrWhiteSpace(request.DescNote) || !isAlreadyApproved) booking.ApprovalNote = request.DescNote;
        booking.UpdatedAt = DateTime.UtcNow;

        await _db.SaveChangesAsync(ct);

        if (!isAlreadyApproved)
        {
            await TexasPortal.Application.Sales.Notifications.NotificationHelper.CreateStatusChangedNotificationAsync(
                _db, booking.UserId, "visa_application", id, "approved", booking.PayableAmount,
                $"{booking.VisaPackName}", ct, booking.DocumentNumber);
        }

        return Ok();
    }

    [HttpPost("sales-visa/applications/{id:long}/visa-document")]
    [Consumes("multipart/form-data")]
    public async Task<IActionResult> UploadVisaDocument(
        long id,
        [FromForm] Microsoft.AspNetCore.Http.IFormFile? visaDocument,
        [FromForm] Microsoft.AspNetCore.Http.IFormFile? visa_document,
        [FromForm] Microsoft.AspNetCore.Http.IFormFile? file,
        CancellationToken ct)
    {
        var docFile = visaDocument ?? visa_document ?? file;
        if (docFile == null || docFile.Length == 0)
        {
            return BadRequest(new { message = "Please select a Visa Document file to upload." });
        }

        var booking = await _db.SalesVisaApplications.FirstOrDefaultAsync(x => x.Id == id, ct);
        if (booking == null) return NotFound(new { message = "Visa application not found." });

        if (booking.IsDealClosed)
        {
            return BadRequest(new { message = "Cannot upload visa document on a closed deal." });
        }

        var normStatus = (booking.ProcessingStatus ?? string.Empty).Trim().ToLowerInvariant().Replace("_", " ");
        if (normStatus is not ("approved" or "printed"))
        {
            return BadRequest(new { message = $"Visa document upload is only enabled when status is Approved or Printed (current: {booking.ProcessingStatus})." });
        }

        var path = await SaveFileAsync(docFile, "visa_documents", ct);
        if (string.IsNullOrWhiteSpace(path))
        {
            return BadRequest(new { message = "Failed to save uploaded visa document." });
        }

        booking.VisaDocument = path;
        booking.UpdatedAt = DateTime.UtcNow;
        await _db.SaveChangesAsync(ct);

        return Ok(new { success = true, id = booking.Id, visaDocument = booking.VisaDocument });
    }

    [HttpPost("sales-visa/applications/{id:long}/govt-portal-processing")]
    public async Task<IActionResult> MarkVisaGovtPortalProcessing(long id, [FromBody] MarkVisaGovtPortalProcessingInternalRequest? request, CancellationToken ct)
    {
        var result = await _writeService.MarkVisaGovtPortalProcessingAsync(id, request?.ProcessedBy ?? 0, ct);
        if (!result.Success)
        {
            return StatusCode(result.StatusCode > 0 ? result.StatusCode : 400, new { message = result.Message });
        }

        return Ok(result);
    }

    [HttpPost("sales-visa/applications/{id:long}/printed")]
    public async Task<IActionResult> MarkVisaPrinted(long id, [FromBody] MarkVisaPrintedInternalRequest? request, CancellationToken ct)
    {
        var note = !string.IsNullOrWhiteSpace(request?.DescNote) ? request.DescNote : request?.Desc_Note;
        var result = await _writeService.MarkVisaPrintedAsync(id, note, request?.ProcessedBy ?? 0, ct);
        if (!result.Success)
        {
            return StatusCode(result.StatusCode > 0 ? result.StatusCode : 400, new { message = result.Message });
        }

        return Ok(result);
    }

    [HttpPost("sales-visa/applications/{id:long}/reject-pending")]
    public async Task<IActionResult> MarkVisaRejectPending(long id, [FromBody] MarkVisaRejectPendingInternalRequest? request, CancellationToken ct)
    {
        var note = !string.IsNullOrWhiteSpace(request?.DescNote) ? request.DescNote : request?.Desc_Note;
        var result = await _writeService.MarkVisaRejectPendingAsync(id, note, request?.ProcessedBy ?? 0, ct);
        if (!result.Success)
        {
            return StatusCode(result.StatusCode > 0 ? result.StatusCode : 400, new { message = result.Message });
        }

        return Ok(result);
    }

    [HttpPost("sales-visa/applications/{id:long}/needs-correction")]
    public async Task<IActionResult> MarkVisaNeedsCorrection(long id, [FromBody] MarkVisaNeedsCorrectionInternalRequest? request, CancellationToken ct)
    {
        var note = !string.IsNullOrWhiteSpace(request?.DescNote) ? request.DescNote : request?.Desc_Note;
        var result = await _writeService.MarkVisaNeedsCorrectionAsync(id, note, request?.ProcessedBy ?? 0, ct);
        if (!result.Success)
        {
            return StatusCode(result.StatusCode > 0 ? result.StatusCode : 400, new { message = result.Message });
        }

        return Ok(result);
    }

    [HttpPost("sales-visa/applications/{id:long}/reject")]
    [Consumes("multipart/form-data")]
    public async Task<IActionResult> RejectVisa(long id, [FromForm] RejectVisaRequest request, CancellationToken ct)
    {
        var existing = await _db.SalesVisaApplications.AsNoTracking().FirstOrDefaultAsync(x => x.Id == id, ct);
        if (existing == null) return NotFound();

        if (existing.OperationClosed)
        {
            return BadRequest(new { message = "Cannot reject a closed visa application." });
        }

        var normStatus = (existing.ProcessingStatus ?? string.Empty).Trim().ToLowerInvariant().Replace("_", " ");
        if (normStatus != "operator work complete" && normStatus != "govt portal processing" && normStatus != "reject pending" && normStatus != "rejected" && normStatus != "needs correction")
        {
            return BadRequest(new { message = $"Visa can only be rejected after Operator Work Complete, while Govt Portal Processing, Needs Correction, or while Reject Pending (current: {existing.ProcessingStatus})." });
        }

        ApplicationFile? rejectionDoc = null;
        if (request.RejectionDocument != null)
        {
            var stream = request.RejectionDocument.OpenReadStream();
            rejectionDoc = new ApplicationFile
            {
                FileName = request.RejectionDocument.FileName,
                ContentType = request.RejectionDocument.ContentType,
                Stream = stream
            };
        }

        var result = await _writeService.RejectVisaAsync(
            id, rejectionDoc, request.DescNote, request.RefundNote, request.RejectionFee, request.PayableAmount, request.ProcessedBy, ct);

        if (!result.Success)
        {
            return StatusCode(500, result.ErrorMessage ?? "Failed to reject visa.");
        }

        return Ok(result);
    }

    [HttpPost("sales-visa/applications/{id:long}/request-document-update")]
    public async Task<IActionResult> RequestVisaDocumentUpdate(long id, [FromBody] RequestDocUpdateRequest request, CancellationToken ct)
    {
        var booking = await _db.SalesVisaApplications.FirstOrDefaultAsync(x => x.Id == id, ct);
        if (booking == null) return NotFound("Visa application not found.");

        var note = !string.IsNullOrWhiteSpace(request?.RequestNote) ? request.RequestNote : request?.Request_Note;
        if (string.IsNullOrWhiteSpace(note)) return BadRequest("Request note is required.");

        booking.ProcessingStatus = "document_update_requested";
        booking.DocumentRequestNote = note;
        booking.DocumentRequestDate = DateTime.UtcNow;
        booking.UpdatedAt = DateTime.UtcNow;

        await _db.SaveChangesAsync(ct);

        await TexasPortal.Application.Sales.Notifications.NotificationHelper.CreateStatusChangedNotificationAsync(
            _db, booking.UserId, "visa_application", id, "document_update_requested", booking.PayableAmount,
            note, ct, booking.DocumentNumber);

        return Ok(new { Message = "Document update requested successfully." });
    }

    public class UpdatePayableAmountRequestDto
    {
        public decimal? PayableAmount { get; set; }
        public decimal? Payable_Amount { get; set; }
    }

    [HttpPost("sales-visa/applications/{id:long}/payable-amount")]
    [HttpPut("sales-visa/applications/{id:long}/payable-amount")]
    public async Task<IActionResult> UpdateVisaPayableAmount([FromRoute] long id, [FromBody] UpdatePayableAmountRequestDto request, CancellationToken ct)
    {
        var amount = request.PayableAmount ?? request.Payable_Amount;
        if (!amount.HasValue || amount.Value < 0) return BadRequest("Payable amount cannot be negative.");

        var result = await _writeService.UpdateVisaPayableAmountAsync(id, amount.Value, ct);
        if (!result.Found) return NotFound("Visa application not found.");

        return Ok(new
        {
            result.Id,
            result.PayableAmount,
            result.Profit,
            result.OldPayableAmount,
            result.BalanceAdjustment,
            result.AdjustmentDirection
        });
    }

    // â”€â”€â”€ VFS Processing Actions â”€â”€â”€

    [HttpPost("vfs-appointments/{id:long}/process")]
    [Consumes("multipart/form-data")]
    public async Task<IActionResult> ProcessVfs(long id, [FromForm] ProcessVfsRequest request, CancellationToken ct)
    {
        var booking = await _db.VfsAppointments.FirstOrDefaultAsync(x => x.Id == id, ct);
        if (booking == null) return NotFound();

        if (!string.Equals(booking.ProcessingStatus, "approved", StringComparison.OrdinalIgnoreCase) &&
            !string.Equals(booking.ProcessingStatus, "completed", StringComparison.OrdinalIgnoreCase))
        {
            booking.ProcessingStatus = "under review";
        }
        booking.UpdatedAt = DateTime.UtcNow;

        var agentsApiClient = HttpContext.RequestServices.GetService<TexasPortal.Application.Sales.Queries.IAgentsApiClient>();
        var govtFees = GetEffectiveGovtFees(request.GovtFees);

        var existingVfsFees = await _db.VfsAppointmentGovtFees
            .Where(g => g.VfsAppointmentId == id)
            .ToListAsync(ct);

        var updatedVfsRowKeys = new HashSet<string>();

        foreach (var fee in govtFees)
        {
            var path = await SaveFileAsync(fee.PaymentProof, "govt_fee_proofs", ct);
            VfsAppointmentGovtFee? existingRow = null;

            if (!string.IsNullOrWhiteSpace(fee.RowKey))
            {
                existingRow = existingVfsFees.FirstOrDefault(e => e.RowKey == fee.RowKey);
            }
            if (existingRow == null && !string.IsNullOrWhiteSpace(fee.TransactionNo))
            {
                existingRow = existingVfsFees.FirstOrDefault(e => !string.IsNullOrEmpty(e.PaymentReference) && string.Equals(e.PaymentReference, fee.TransactionNo, StringComparison.OrdinalIgnoreCase));
            }

            if (existingRow != null)
            {
                existingRow.Amount = fee.Amount;
                if (fee.SupplierId.HasValue && fee.SupplierId.Value > 0) existingRow.SupplierId = fee.SupplierId.Value;
                if (!string.IsNullOrWhiteSpace(fee.SupplierName)) existingRow.SupplierName = fee.SupplierName;
                if (!string.IsNullOrWhiteSpace(fee.TransactionNo)) existingRow.PaymentReference = fee.TransactionNo;
                if (path != null) existingRow.PaymentProof = path;
                else if (!string.IsNullOrWhiteSpace(fee.ExistingPaymentProof)) existingRow.PaymentProof = fee.ExistingPaymentProof;
                existingRow.UpdatedAt = DateTime.UtcNow;
                updatedVfsRowKeys.Add(existingRow.RowKey);
                fee.RowKey = existingRow.RowKey;
            }
            else
            {
                var newRowKey = string.IsNullOrWhiteSpace(fee.RowKey) ? Guid.NewGuid().ToString("D") : fee.RowKey;
                var newFee = new VfsAppointmentGovtFee
                {
                    RowKey = newRowKey,
                    VfsAppointmentId = id,
                    SupplierId = fee.SupplierId,
                    SupplierName = fee.SupplierName,
                    Amount = fee.Amount,
                    PaymentReference = fee.TransactionNo,
                    Status = "recorded",
                    PaymentProof = path ?? fee.ExistingPaymentProof,
                    CreatedAt = DateTime.UtcNow,
                    UpdatedAt = DateTime.UtcNow
                };
                _db.VfsAppointmentGovtFees.Add(newFee);
                updatedVfsRowKeys.Add(newRowKey);
                fee.RowKey = newRowKey;
            }
        }

        var unlinkedRemovedVfs = existingVfsFees.Where(e => !updatedVfsRowKeys.Contains(e.RowKey) && e.AccountsPaymentId == null && e.Status == "recorded").ToList();
        if (unlinkedRemovedVfs.Any())
        {
            _db.VfsAppointmentGovtFees.RemoveRange(unlinkedRemovedVfs);
        }

        await _db.SaveChangesAsync(ct);

        var currentVfsFees = await _db.VfsAppointmentGovtFees
            .Where(g => g.VfsAppointmentId == id)
            .ToListAsync(ct);

        if (agentsApiClient != null)
        {
            var syncFees = currentVfsFees.Select(f => new TexasPortal.Application.Sales.Queries.GovtFeeSyncItem(f.Amount, f.SupplierId, f.SupplierName, f.PaymentReference, "VFS Appointment Fee", f.RowKey)).ToList();
            var syncResults = await agentsApiClient.SyncGovtSupplierPaymentsWithDetailsAsync(booking.Id.ToString(), "VFS", booking.CreatedBy, syncFees, ct);
            if (syncResults.Count > 0)
            {
                foreach (var res in syncResults)
                {
                    if (string.IsNullOrWhiteSpace(res.RowKey)) continue;
                    var matchedFee = currentVfsFees.FirstOrDefault(f => f.RowKey == res.RowKey);
                    if (matchedFee != null && matchedFee.AccountsPaymentId == null)
                    {
                        matchedFee.AccountsPaymentId = res.PaymentId;
                    }
                }
            }
        }

        booking.ExpectedSupplierCost = currentVfsFees.Sum(f => f.Amount);

        await _db.SaveChangesAsync(ct);
        return Ok();
    }

    [HttpPost("vfs-appointments/{id:long}/update")]
    public async Task<IActionResult> UpdateVfsSchedule(long id, [FromBody] UpdateVfsScheduleRequest request, CancellationToken ct)
    {
        var booking = await _db.VfsAppointments.FirstOrDefaultAsync(x => x.Id == id, ct);
        if (booking == null) return NotFound();

        booking.AppointmentDate = request.AppointmentDate;
        if (TimeSpan.TryParse(request.AppointmentTime, out var parsedTime))
        {
            booking.AppointmentTime = parsedTime;
        }
        booking.VfsReceipt = request.Description; // Using VfsReceipt to hold schedule note/description as per legacy schema
        booking.UpdatedAt = DateTime.UtcNow;

        await _db.SaveChangesAsync(ct);
        return Ok();
    }

    [HttpPost("vfs-appointments/{id:long}/update-vfs-ref")]
    public async Task<IActionResult> UpdateVfsRef(long id, [FromBody] UpdateVfsRefRequest request, CancellationToken ct)
    {
        var booking = await _db.VfsAppointments.FirstOrDefaultAsync(x => x.Id == id, ct);
        if (booking == null) return NotFound();

        booking.UpdatedAt = DateTime.UtcNow;

        await _db.SaveChangesAsync(ct);
        return Ok();
    }

    [HttpPost("vfs-appointments/{id:long}/status")]
    [Consumes("multipart/form-data")]
    public async Task<IActionResult> UpdateVfsStatus(long id, [FromForm] UpdateVfsStatusRequest request, CancellationToken ct)
    {
        var booking = await _db.VfsAppointments.FirstOrDefaultAsync(x => x.Id == id, ct);
        if (booking == null) return NotFound();

        var status = request.Status.ToLower();
        booking.ProcessingStatus = status;
        if (TexasPortal.Application.Sales.Services.BookingProcessingStatusPolicy.IsDealCancelledStatus(status))
        {
            booking.IsDealClosed = true;
        }

        if (status == "completed")
        {
            var vfsDocPath = await SaveFileAsync(request.VfsDoc, "vfs_documents", ct);
            var receiptPath = await SaveFileAsync(request.VerifiedReceipt, "verified_receipts", ct);
            
            booking.PassportCopy = vfsDocPath; // Map to passport_copy / vfs_receipt
            booking.VfsReceipt = receiptPath;
        }
        else if (status == "cancelled")
        {
            var cancelReceiptPath = await SaveFileAsync(request.RejectedReceipt, "rejected_receipts", ct);
            booking.VfsReceipt = cancelReceiptPath;
        }

        booking.UpdatedAt = DateTime.UtcNow;
        await _db.SaveChangesAsync(ct);

        await TexasPortal.Application.Sales.Notifications.NotificationHelper.CreateStatusChangedNotificationAsync(
            _db, booking.CreatedBy, "vfs_appointment", id, status, booking.PayableAmount,
            $"{booking.Name} - {booking.Country}", ct, booking.DocumentNumber);

        return Ok();
    }

    // â”€â”€â”€ Holiday Processing Actions â”€â”€â”€

    [HttpPost("holiday-packages/{id:long}/process")]
    [Consumes("multipart/form-data")]
    public async Task<IActionResult> ProcessHoliday(long id, [FromForm] ProcessHolidayRequest request, CancellationToken ct)
    {
        var booking = await _db.HolidayPackages.FirstOrDefaultAsync(x => x.Id == id, ct);
        if (booking == null) return NotFound();

        if (!string.Equals(booking.ProcessingStatus, "approved", StringComparison.OrdinalIgnoreCase) &&
            !string.Equals(booking.ProcessingStatus, "completed", StringComparison.OrdinalIgnoreCase))
        {
            booking.ProcessingStatus = "under review";
        }
        booking.UpdatedAt = DateTime.UtcNow;

        var agentsApiClient = HttpContext.RequestServices.GetService<TexasPortal.Application.Sales.Queries.IAgentsApiClient>();
        var govtFees = GetEffectiveGovtFees(request.GovtFees);

        // Clear existing government/supplier fees for this package so deleted rows are removed and updated rows are replaced
        var existingFees = await _db.HolidayPackageGovtFees
            .Where(g => g.HolidayPackageId == id)
            .ToListAsync(ct);

        if (existingFees.Any())
        {
            _db.HolidayPackageGovtFees.RemoveRange(existingFees);
        }

        foreach (var fee in govtFees)
        {
            var targetSupplierId = (fee.SupplierId.HasValue && fee.SupplierId.Value > 0) ? fee.SupplierId.Value : (booking.SupplierId ?? 1);
            var path = await SaveFileAsync(fee.PaymentProof, "govt_fee_proofs", ct);
            _db.HolidayPackageGovtFees.Add(new HolidayPackageGovtFee
            {
                HolidayPackageId = id,
                SupplierId = targetSupplierId,
                SupplierName = fee.SupplierName,
                Description = string.IsNullOrWhiteSpace(fee.GovtFeeDescription) ? $"Supplier Payment for Holiday {booking.DocumentNumber}" : fee.GovtFeeDescription,
                Amount = fee.Amount,
                PaymentReference = fee.TransactionNo,
                Status = "recorded",
                PaymentProof = path ?? fee.ExistingPaymentProof,
                CreatedAt = DateTime.UtcNow,
                UpdatedAt = DateTime.UtcNow
            });

        }

        if (agentsApiClient != null)
        {
            var syncFees = govtFees.Select(f => new TexasPortal.Application.Sales.Queries.GovtFeeSyncItem(f.Amount, f.SupplierId, f.SupplierName, f.TransactionNo, f.GovtFeeDescription)).ToList();
            await agentsApiClient.SyncGovtSupplierPaymentsAsync(booking.Id.ToString(), "Holiday", booking.CreatedBy, syncFees, ct);
        }

        booking.ExpectedSupplierCost = govtFees.Sum(f => f.Amount);

        await _db.SaveChangesAsync(ct);
        return Ok();
    }

    [HttpPost("holiday-packages/{id:long}/status")]
    public async Task<IActionResult> UpdateHolidayStatus(long id, [FromBody] UpdateHolidayStatusRequest request, CancellationToken ct)
    {
        var booking = await _db.HolidayPackages.FirstOrDefaultAsync(x => x.Id == id, ct);
        if (booking == null) return NotFound();

        var status = request.Status.ToLower();
        booking.ProcessingStatus = status;
        if (TexasPortal.Application.Sales.Services.BookingProcessingStatusPolicy.IsDealCancelledStatus(status))
        {
            booking.IsDealClosed = true;
        }
        booking.UpdatedAt = DateTime.UtcNow;

        await _db.SaveChangesAsync(ct);

        await TexasPortal.Application.Sales.Notifications.NotificationHelper.CreateStatusChangedNotificationAsync(
            _db, booking.CreatedBy, "holiday_package", id, status, booking.PayableAmount,
            $"{booking.PassengerName} - {booking.Country}", ct, booking.DocumentNumber);

        return Ok();
    }

    [HttpPost("holiday-packages/{id:long}/update-holiday-id")]
    public async Task<IActionResult> UpdateHolidayRef(long id, [FromBody] UpdateHolidayRefRequest request, CancellationToken ct)
    {
        var booking = await _db.HolidayPackages.FirstOrDefaultAsync(x => x.Id == id, ct);
        if (booking == null) return NotFound();

        booking.UpdatedAt = DateTime.UtcNow;

        await _db.SaveChangesAsync(ct);
        return Ok();
    }

    [HttpPost("holiday-packages/{id:long}/documents")]
    [Consumes("multipart/form-data")]
    public async Task<IActionResult> UploadHolidayDocs(long id, [FromForm] UploadHolidayDocsRequest request, CancellationToken ct)
    {
        var booking = await _db.HolidayPackages.FirstOrDefaultAsync(x => x.Id == id, ct);
        if (booking == null) return NotFound();

        var effectiveDocs = GetEffectiveHolidayDocs(request.Documents);
        if (effectiveDocs.Count == 0)
        {
            return BadRequest("At least one valid document is required.");
        }

        foreach (var doc in effectiveDocs)
        {
            var path = await SaveFileAsync(doc.File, "holiday_documents", ct);
            if (path != null)
            {
                _db.HolidayPackageDocuments.Add(new HolidayPackageDocument
                {
                    HolidayPackageId = id,
                    DocumentPath = path,
                    DocumentType = string.IsNullOrWhiteSpace(doc.ServiceName) ? "Travel Document" : doc.ServiceName,
                    CreatedAt = DateTime.UtcNow,
                    UpdatedAt = DateTime.UtcNow
                });
            }
        }

        await _db.SaveChangesAsync(ct);
        return Ok();
    }

    private List<HolidayDocUploadItem> GetEffectiveHolidayDocs(List<HolidayDocUploadItem>? boundDocs)
    {
        var list = new List<HolidayDocUploadItem>();

        if (boundDocs != null && boundDocs.Count > 0)
        {
            foreach (var doc in boundDocs)
            {
                if (doc.File != null && doc.File.Length > 0)
                {
                    list.Add(doc);
                }
            }
        }

        if (list.Count == 0 && HttpContext?.Request?.HasFormContentType == true)
        {
            var form = HttpContext.Request.Form;
            var indices = new HashSet<string>();

            foreach (var key in form.Keys)
            {
                var match = System.Text.RegularExpressions.Regex.Match(key, @"(?:documents|Documents)\[(\d+)\]", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
                if (match.Success)
                {
                    indices.Add(match.Groups[1].Value);
                }
            }

            foreach (var file in form.Files)
            {
                var match = System.Text.RegularExpressions.Regex.Match(file.Name, @"(?:documents|Documents)\[(\d+)\]", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
                if (match.Success)
                {
                    indices.Add(match.Groups[1].Value);
                }
            }

            foreach (var idx in indices)
            {
                var serviceName = GetFormValue(form, $"Documents[{idx}].ServiceName", $"documents[{idx}][serviceName]", $"documents[{idx}][service_name]", $"Documents[{idx}][serviceName]");
                var file = form.Files.FirstOrDefault(f => 
                    string.Equals(f.Name, $"Documents[{idx}].File", StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(f.Name, $"documents[{idx}][file]", StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(f.Name, $"documents[{idx}].file", StringComparison.OrdinalIgnoreCase));

                if (file != null && file.Length > 0)
                {
                    list.Add(new HolidayDocUploadItem
                    {
                        ServiceName = string.IsNullOrWhiteSpace(serviceName) ? "Travel Document" : serviceName,
                        File = file
                    });
                }
            }
        }

        return list;
    }

    // â”€â”€â”€ File Upload Helper â”€â”€â”€

    private async Task<string?> SaveFileAsync(IFormFile? file, string folder, CancellationToken ct)
    {
        if (file == null || file.Length == 0) return null;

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
            await file.CopyToAsync(stream, ct);
        }

        return $"/uploads/{folder}/{fileName}";
    }

    // â”€â”€â”€ User Sync Endpoint â”€â”€â”€

    public record UserSyncRequest(
        string Name,
        string Email,
        string? Password,
        string UserType,
        bool IsActive
    );

    [HttpPost("users/sync")]
    public async Task<IActionResult> SyncUser([FromBody] UserSyncRequest request, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(request.Email) || string.IsNullOrWhiteSpace(request.Name))
            return BadRequest(new { Message = "Email and Name are required." });

        var user = await _db.Users.FirstOrDefaultAsync(u => u.Email == request.Email, ct);
        if (user != null)
        {
            user.Name = request.Name;
            user.UserType = string.IsNullOrWhiteSpace(request.UserType) ? user.UserType : request.UserType;
            user.IsActive = request.IsActive;
            user.UpdatedAt = DateTime.UtcNow;
            if (!string.IsNullOrWhiteSpace(request.Password))
            {
                user.Password = BCrypt.Net.BCrypt.HashPassword(request.Password, workFactor: 12);
            }
            await _db.SaveChangesAsync(ct);
            return Ok(new { Message = "User updated in Sales Portal." });
        }
        else
        {
            var newUser = new User
            {
                Name = request.Name,
                Email = request.Email,
                Password = BCrypt.Net.BCrypt.HashPassword(request.Password ?? "password123", workFactor: 12),
                UserType = string.IsNullOrWhiteSpace(request.UserType) ? "Salesman" : request.UserType,
                IsActive = request.IsActive,
                CreatedAt = DateTime.UtcNow,
                UpdatedAt = DateTime.UtcNow
            };
            _db.Users.Add(newUser);
            await _db.SaveChangesAsync(ct);
            return Ok(new { Message = "User created in Sales Portal." });
        }
    }

    [HttpGet("users")]
    public async Task<IActionResult> GetUsers(CancellationToken ct)
    {
        var users = await _db.Users
            .AsNoTracking()
            .OrderByDescending(u => u.CreatedAt)
            .Select(u => new
            {
                u.Id,
                u.Name,
                u.Email,
                UserType = string.IsNullOrWhiteSpace(u.UserType) ? "Salesman" : u.UserType,
                u.IsActive,
                u.LastLoginAt,
                u.LastLoginIp,
                AvatarUrl = u.Avatar,
                u.MonthlyTarget,
                u.ProfitTarget,
                u.CreatedAt,
                u.UpdatedAt
            })
            .ToListAsync(ct);

        return Ok(users);
    }

    [HttpGet("users/{id:long}")]
    public async Task<IActionResult> GetUserById([FromRoute] long id, CancellationToken ct)
    {
        var user = await _db.Users.AsNoTracking().FirstOrDefaultAsync(u => u.Id == id, ct);
        if (user == null) return NotFound(new { Message = "User not found in Sales Portal." });
        return Ok(new
        {
            user.Id,
            user.Name,
            user.Email,
            user.MonthlyTarget,
            user.ProfitTarget,
            UserType = string.IsNullOrWhiteSpace(user.UserType) ? "Salesman" : user.UserType,
            user.IsActive,
            AvatarUrl = user.Avatar,
            user.CreatedAt,
            user.UpdatedAt
        });
    }

    [HttpPut("users/{id:long}/status")]
    public async Task<IActionResult> ToggleUserStatus([FromRoute] long id, [FromBody] Dictionary<string, bool> body, CancellationToken ct)
    {
        var user = await _db.Users.FirstOrDefaultAsync(u => u.Id == id, ct);
        if (user == null) return NotFound(new { Message = "User not found in Sales Portal." });

        if (body.TryGetValue("isActive", out var isActive))
        {
            user.IsActive = isActive;
            user.UpdatedAt = DateTime.UtcNow;
            await _db.SaveChangesAsync(ct);
        }

        return Ok(new { Message = $"Sales Portal user status updated to {(user.IsActive ? "active" : "inactive")}." });
    }

    public record UpdateUserTargetsRequest(decimal MonthlyTarget, decimal ProfitTarget);

    [HttpPut("users/{id:long}/targets")]
    public async Task<IActionResult> UpdateUserTargets([FromRoute] long id, [FromBody] UpdateUserTargetsRequest request, CancellationToken ct)
    {
        var user = await _db.Users.FirstOrDefaultAsync(u => u.Id == id, ct);
        if (user == null) return NotFound(new { Message = "User not found in Sales Portal." });

        user.MonthlyTarget = Math.Max(0m, request.MonthlyTarget);
        user.ProfitTarget = Math.Max(0m, request.ProfitTarget);
        user.UpdatedAt = DateTime.UtcNow;
        await _db.SaveChangesAsync(ct);

        return Ok(new { Message = "Sales Portal user targets updated successfully.", user.MonthlyTarget, user.ProfitTarget });
    }

    [HttpPut("users/{id:long}/password")]
    public async Task<IActionResult> ResetUserPassword([FromRoute] long id, [FromBody] Dictionary<string, string> body, CancellationToken ct)
    {
        if (!body.TryGetValue("newPassword", out var newPassword) || string.IsNullOrWhiteSpace(newPassword) || newPassword.Trim().Length < 6)
        {
            return BadRequest(new { Message = "Password must be at least 6 characters long." });
        }

        var user = await _db.Users.FirstOrDefaultAsync(u => u.Id == id, ct);
        if (user == null) return NotFound(new { Message = "User not found in Sales Portal." });

        user.Password = BCrypt.Net.BCrypt.HashPassword(newPassword.Trim(), workFactor: 12);
        user.UpdatedAt = DateTime.UtcNow;
        await _db.SaveChangesAsync(ct);

        return Ok(new { Message = "Sales Portal user password reset successfully." });
    }

    [HttpPut("users/{id:long}/email")]
    public async Task<IActionResult> UpdateUserEmail([FromRoute] long id, [FromBody] Dictionary<string, string> body, CancellationToken ct)
    {
        var user = await _db.Users.FirstOrDefaultAsync(u => u.Id == id, ct);
        if (user == null) return NotFound(new { Message = "User not found in Sales Portal." });

        if (body.TryGetValue("newEmail", out var newEmail) && !string.IsNullOrWhiteSpace(newEmail))
        {
            var cleanEmail = newEmail.Trim().ToLowerInvariant();
            var existing = await _db.Users.AsNoTracking().FirstOrDefaultAsync(u => u.Email.ToLower() == cleanEmail && u.Id != id, ct);
            if (existing != null)
            {
                return Conflict(new { Message = $"Sales Portal user with email '{newEmail}' already exists." });
            }

            user.Email = cleanEmail;
            user.UpdatedAt = DateTime.UtcNow;
            await _db.SaveChangesAsync(ct);
        }

        return Ok(new { Message = "Sales Portal user email updated successfully." });
    }

    private List<GovtFeeInput> GetEffectiveGovtFees(List<GovtFeeInput>? boundFees)
    {
        var list = new List<GovtFeeInput>();

        // 1. Standard Web API Model Binding Path: Use boundFees if populated
        if (boundFees != null && boundFees.Count > 0)
        {
            for (int i = 0; i < boundFees.Count; i++)
            {
                var fee = boundFees[i];
                if ((!fee.SupplierId.HasValue || fee.SupplierId <= 0) && HttpContext?.Request?.HasFormContentType == true)
                {
                    var form = HttpContext.Request.Form;
                    if (long.TryParse(GetFormValue(form, $"GovtFees[{i}].SupplierId", $"govt_fees[{i}][supplier_id]", $"govt_fees[{i}][supplierId]", $"GovtFees[{i}][supplier_id]"), out var suppId) && suppId > 0)
                    {
                        fee.SupplierId = suppId;
                    }
                }
                if (string.IsNullOrWhiteSpace(fee.SupplierName) && HttpContext?.Request?.HasFormContentType == true)
                {
                    var form = HttpContext.Request.Form;
                var suppName = GetFormValue(form, $"GovtFees[{i}].SupplierName", $"govt_fees[{i}][supplier_name]", $"govt_fees[{i}][supplierName]", $"GovtFees[{i}][supplier_name]");
                if (!string.IsNullOrWhiteSpace(suppName)) fee.SupplierName = suppName;
            }
            if ((!fee.SourceBankId.HasValue || fee.SourceBankId <= 0) && HttpContext?.Request?.HasFormContentType == true)
            {
                var form = HttpContext.Request.Form;
                if (long.TryParse(GetFormValue(form, $"GovtFees[{i}].SourceBankId", $"govt_fees[{i}][source_bank_id]", $"govt_fees[{i}][sourceBankId]", $"GovtFees[{i}][source_bank_id]"), out var bId) && bId > 0)
                {
                    fee.SourceBankId = bId;
                }
            }
            if (string.IsNullOrWhiteSpace(fee.SourceBankName) && HttpContext?.Request?.HasFormContentType == true)
            {
                var form = HttpContext.Request.Form;
                var bName = GetFormValue(form, $"GovtFees[{i}].SourceBankName", $"govt_fees[{i}][source_bank_name]", $"govt_fees[{i}][sourceBankName]", $"GovtFees[{i}][source_bank_name]");
                if (!string.IsNullOrWhiteSpace(bName)) fee.SourceBankName = bName;
            }
            if (string.IsNullOrWhiteSpace(fee.RowKey) && HttpContext?.Request?.HasFormContentType == true)
            {
                var form = HttpContext.Request.Form;
                var rk = GetFormValue(form, $"GovtFees[{i}].RowKey", $"govt_fees[{i}][row_key]", $"govt_fees[{i}][rowKey]", $"GovtFees[{i}][row_key]");
                if (!string.IsNullOrWhiteSpace(rk)) fee.RowKey = rk;
            }
            if (!fee.PayImmediatelyFromBank && HttpContext?.Request?.HasFormContentType == true)
            {
                var form = HttpContext.Request.Form;
                var payNowStr = GetFormValue(form, $"GovtFees[{i}].PayImmediatelyFromBank", $"govt_fees[{i}][pay_immediately_from_bank]", $"govt_fees[{i}][payImmediatelyFromBank]");
                if (string.Equals(payNowStr, "true", StringComparison.OrdinalIgnoreCase))
                    fee.PayImmediatelyFromBank = true;
            }
            if (fee.Amount >= 0 && (fee.Amount > 0 || (fee.SupplierId.HasValue && fee.SupplierId > 0) || (fee.SourceBankId.HasValue && fee.SourceBankId > 0) || !string.IsNullOrWhiteSpace(fee.GovtFeeDescription) || !string.IsNullOrWhiteSpace(fee.TransactionNo) || fee.PaymentProof != null || !string.IsNullOrWhiteSpace(fee.ExistingPaymentProof)))
                {
                    list.Add(fee);
                }
            }
        }

        // 2. Backward-Compatibility Fallback: Parse legacy PHP/Laravel keys or legacy single fields from Request.Form
        if (list.Count == 0 && HttpContext?.Request?.HasFormContentType == true)
        {
            var form = HttpContext.Request.Form;
            var indices = new HashSet<int>();

            foreach (var key in form.Keys)
            {
                var match = System.Text.RegularExpressions.Regex.Match(key, @"(?:govt_fees|GovtFees)\[(\d+)\]", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
                if (match.Success && int.TryParse(match.Groups[1].Value, out var idx))
                {
                    indices.Add(idx);
                }
            }

            foreach (var idx in indices.OrderBy(x => x))
            {
                var rowKey = GetFormValue(form, $"GovtFees[{idx}].RowKey", $"govt_fees[{idx}][row_key]", $"govt_fees[{idx}][rowKey]", $"GovtFees[{idx}][row_key]");

                long.TryParse(
                    GetFormValue(form, $"GovtFees[{idx}].SupplierId", $"govt_fees[{idx}][supplier_id]", $"govt_fees[{idx}][supplierId]", $"GovtFees[{idx}][supplier_id]"),
                    out var suppId
                );

                var suppName = GetFormValue(form, $"GovtFees[{idx}].SupplierName", $"govt_fees[{idx}][supplier_name]", $"govt_fees[{idx}][supplierName]", $"GovtFees[{idx}][supplier_name]");

                long.TryParse(
                    GetFormValue(form, $"GovtFees[{idx}].SourceBankId", $"govt_fees[{idx}][source_bank_id]", $"govt_fees[{idx}][sourceBankId]", $"GovtFees[{idx}][source_bank_id]"),
                    out var bankId
                );
                var bankName = GetFormValue(form, $"GovtFees[{idx}].SourceBankName", $"govt_fees[{idx}][source_bank_name]", $"govt_fees[{idx}][sourceBankName]", $"GovtFees[{idx}][source_bank_name]");
                var payNowVal = GetFormValue(form, $"GovtFees[{idx}].PayImmediatelyFromBank", $"govt_fees[{idx}][pay_immediately_from_bank]", $"govt_fees[{idx}][payImmediatelyFromBank]");
                bool payNow = string.Equals(payNowVal, "true", StringComparison.OrdinalIgnoreCase);

                decimal.TryParse(
                    GetFormValue(form, $"GovtFees[{idx}].Amount", $"govt_fees[{idx}][amount]", $"GovtFees[{idx}][amount]"),
                    System.Globalization.NumberStyles.Any,
                    System.Globalization.CultureInfo.InvariantCulture,
                    out var amount
                );

                var txnNo = GetFormValue(form, $"GovtFees[{idx}].TransactionNo", $"govt_fees[{idx}][transaction_no]", $"govt_fees[{idx}][transactionNo]", $"GovtFees[{idx}][transaction_no]");
                var desc = GetFormValue(form, $"GovtFees[{idx}].GovtFeeDescription", $"govt_fees[{idx}][govt_fee_description]", $"govt_fees[{idx}][govt_fee_description]");
                var existingProof = GetFormValue(form, $"GovtFees[{idx}].ExistingPaymentProof", $"govt_fees[{idx}][existing_payment_proof]");

                IFormFile? file = GetFormFile(form, $"GovtFees[{idx}].PaymentProof", $"govt_fees[{idx}][payment_proof]", $"govtFees[{idx}][paymentProof]");

                if (amount >= 0 && (amount > 0 || suppId > 0 || bankId > 0 || !string.IsNullOrWhiteSpace(desc) || !string.IsNullOrWhiteSpace(txnNo) || file != null || !string.IsNullOrWhiteSpace(existingProof)))
                {
                    list.Add(new GovtFeeInput
                    {
                        RowKey = rowKey,
                        SupplierId = suppId > 0 ? suppId : null,
                        SupplierName = suppName,
                        SourceBankId = bankId > 0 ? bankId : null,
                        SourceBankName = bankName,
                        PayImmediatelyFromBank = payNow,
                        Amount = amount,
                        TransactionNo = txnNo ?? string.Empty,
                        GovtFeeDescription = desc,
                        ExistingPaymentProof = existingProof,
                        PaymentProof = file
                    });
                }
            }

            // Legacy single field fallback
            if (list.Count == 0 && form.ContainsKey("govtFeeAmount"))
            {
                if (decimal.TryParse(form["govtFeeAmount"].ToString(), System.Globalization.NumberStyles.Any, System.Globalization.CultureInfo.InvariantCulture, out var legacyAmount) && legacyAmount > 0)
                {
                    list.Add(new GovtFeeInput
                    {
                        Amount = legacyAmount,
                        TransactionNo = form["govtFeeTransactionNo"].ToString() ?? string.Empty,
                        GovtFeeDescription = "Government Fee",
                        PaymentProof = form.Files["govtFeePaymentProof"]
                    });
                }
            }
        }

        return list;
    }

    private static string? GetFormValue(IFormCollection form, params string[] keys)
    {
        foreach (var key in keys)
        {
            if (form.ContainsKey(key) && !string.IsNullOrWhiteSpace(form[key]))
            {
                return form[key].ToString();
            }
        }
        return null;
    }

    private static IFormFile? GetFormFile(IFormCollection form, params string[] keys)
    {
        foreach (var key in keys)
        {
            var file = form.Files[key];
            if (file != null) return file;
        }
        return null;
    }

    [Microsoft.AspNetCore.Authorization.AllowAnonymous]
    [HttpPost("govt-fees/update")]
    public async Task<IActionResult> UpdateGovtFee([FromBody] SyncGovtFeeUpdateRequest request, CancellationToken ct)
    {
        var serviceType = request.ServiceType?.ToLowerInvariant() ?? "";

        await SyncSupplierCostInternalAsync(new SyncSupplierCostRequest(
            request.ServiceType,
            request.EntityId,
            request.Amount,
            request.SupplierId,
            request.SupplierName,
            request.Description,
            request.ExternalReference
        ), ct);

        if (serviceType.Contains("holiday"))
        {
            var booking = await _db.HolidayPackages.FirstOrDefaultAsync(x => x.Id == request.EntityId, ct);
            if (booking != null)
            {
                var fees = await _db.HolidayPackageGovtFees
                    .Where(g => g.HolidayPackageId == request.EntityId)
                    .OrderBy(g => g.CreatedAt)
                    .ToListAsync(ct);

                HolidayPackageGovtFee? target = null;
                if (!string.IsNullOrWhiteSpace(request.RowKey))
                {
                    target = fees.FirstOrDefault(f => f.RowKey == request.RowKey);
                }
                if (target == null)
                {
                    target = fees.FirstOrDefault(f => f.AccountsPaymentId == request.PaymentId);
                }
                if (target == null && string.IsNullOrWhiteSpace(request.RowKey))
                {
                    target = fees.FirstOrDefault(f => f.AccountsPaymentId == null && f.Status == "recorded");
                }

                if (target == null)
                {
                    return BadRequest($"No fee row found for RowKey {request.RowKey} / PaymentId {request.PaymentId}");
                }

                target.AccountsPaymentId = request.PaymentId;
                target.Amount = request.Amount;
                if (request.SupplierId.HasValue) target.SupplierId = request.SupplierId.Value;
                if (!string.IsNullOrWhiteSpace(request.SupplierName)) target.SupplierName = request.SupplierName;
                if (!string.IsNullOrWhiteSpace(request.Status)) target.Status = request.Status;
                if (!string.IsNullOrWhiteSpace(request.Description)) target.Description = request.Description;
                target.UpdatedAt = DateTime.UtcNow;

                var previousLink = await _db.GovtFeePaymentLinks
                    .FirstOrDefaultAsync(l => l.FeeTable == "holiday_package_govt_fees" && l.RowKey == target.RowKey && l.SupersededAt == null, ct);

                if (previousLink != null && previousLink.AccountsPaymentId != request.PaymentId)
                {
                    previousLink.SupersededAt = DateTime.UtcNow;
                    previousLink.SupersededReason = $"Replaced by payment {request.PaymentId}";
                }

                if (previousLink == null || previousLink.AccountsPaymentId != request.PaymentId)
                {
                    _db.GovtFeePaymentLinks.Add(new GovtFeePaymentLink
                    {
                        FeeTable = "holiday_package_govt_fees",
                        RowKey = target.RowKey,
                        AccountsPaymentId = request.PaymentId,
                        AmountAtLinkTime = request.Amount,
                        LinkedAt = DateTime.UtcNow,
                        CreatedAt = DateTime.UtcNow
                    });
                }

                await _db.SaveChangesAsync(ct);

                var totalCost = await _db.HolidayPackageGovtFees
                    .Where(g => g.HolidayPackageId == request.EntityId && g.Status != "cancelled")
                    .SumAsync(g => (decimal?)g.Amount, ct) ?? 0m;

                booking.ExpectedSupplierCost = totalCost;
                booking.Profit = booking.PayableAmount - totalCost;
                if (request.SupplierId.HasValue && request.SupplierId.Value > 0) booking.SupplierId = request.SupplierId.Value;
                if (!string.IsNullOrWhiteSpace(request.SupplierName)) booking.SupplierName = request.SupplierName;
                booking.UpdatedAt = DateTime.UtcNow;
                await _db.SaveChangesAsync(ct);
            }
        }
        else if (serviceType.Contains("visa"))
        {
            var visaApp = await _db.SalesVisaApplications
                .Include(v => v.Applicants)
                .FirstOrDefaultAsync(x => x.Id == request.EntityId, ct);

            if (visaApp != null)
            {
                var firstApplicantId = visaApp.Applicants.FirstOrDefault()?.Id ?? 0;
                var fees = await _db.SalesVisaGovtFees
                    .Where(g => g.SalesVisaApplicantId == firstApplicantId)
                    .OrderBy(g => g.CreatedAt)
                    .ToListAsync(ct);

                SalesVisaGovtFee? target = null;
                if (!string.IsNullOrWhiteSpace(request.RowKey))
                {
                    target = fees.FirstOrDefault(f => f.RowKey == request.RowKey);
                }
                if (target == null)
                {
                    target = fees.FirstOrDefault(f => f.AccountsPaymentId == request.PaymentId);
                }
                if (target == null && string.IsNullOrWhiteSpace(request.RowKey))
                {
                    target = fees.FirstOrDefault(f => f.AccountsPaymentId == null && f.Status == "recorded");
                }

                if (target == null)
                {
                    return BadRequest($"No fee row found for RowKey {request.RowKey} / PaymentId {request.PaymentId}");
                }

                target.AccountsPaymentId = request.PaymentId;
                target.Amount = request.Amount;
                if (!string.IsNullOrWhiteSpace(request.Status)) target.Status = request.Status;
                if (!string.IsNullOrWhiteSpace(request.Description)) target.Description = request.Description;
                target.UpdatedAt = DateTime.UtcNow;

                var previousLink = await _db.GovtFeePaymentLinks
                    .FirstOrDefaultAsync(l => l.FeeTable == "sales_visa_govt_fees" && l.RowKey == target.RowKey && l.SupersededAt == null, ct);

                if (previousLink != null && previousLink.AccountsPaymentId != request.PaymentId)
                {
                    previousLink.SupersededAt = DateTime.UtcNow;
                    previousLink.SupersededReason = $"Replaced by payment {request.PaymentId}";
                }

                if (previousLink == null || previousLink.AccountsPaymentId != request.PaymentId)
                {
                    _db.GovtFeePaymentLinks.Add(new GovtFeePaymentLink
                    {
                        FeeTable = "sales_visa_govt_fees",
                        RowKey = target.RowKey,
                        AccountsPaymentId = request.PaymentId,
                        AmountAtLinkTime = request.Amount,
                        LinkedAt = DateTime.UtcNow,
                        CreatedAt = DateTime.UtcNow
                    });
                }

                await _db.SaveChangesAsync(ct);

                var totalCost = await _db.SalesVisaGovtFees
                    .Where(g => g.SalesVisaApplicantId == firstApplicantId && g.Status != "cancelled")
                    .SumAsync(g => (decimal?)g.Amount, ct) ?? 0m;

                visaApp.ExpectedSupplierCost = totalCost;
                visaApp.Profit = visaApp.PayableAmount - totalCost;
                if (request.SupplierId.HasValue && request.SupplierId.Value > 0) visaApp.SupplierId = request.SupplierId.Value;
                if (!string.IsNullOrWhiteSpace(request.SupplierName)) visaApp.SupplierName = request.SupplierName;
                foreach (var app in visaApp.Applicants)
                {
                    app.ExpectedSupplierCost = totalCost / Math.Max(1, visaApp.Applicants.Count);
                    app.Profit = app.PayableAmount - app.ExpectedSupplierCost;
                }
                visaApp.UpdatedAt = DateTime.UtcNow;
                await _db.SaveChangesAsync(ct);

                await _writeService.TryAutoCompleteOperatorVisaWorkAsync(request.EntityId.ToString(), ct);
            }
        }
        else if (serviceType.Contains("vfs"))
        {
            var booking = await _db.VfsAppointments.FirstOrDefaultAsync(x => x.Id == request.EntityId, ct);
            if (booking != null)
            {
                var fees = await _db.VfsAppointmentGovtFees
                    .Where(g => g.VfsAppointmentId == request.EntityId)
                    .OrderBy(g => g.CreatedAt)
                    .ToListAsync(ct);

                VfsAppointmentGovtFee? target = null;
                if (!string.IsNullOrWhiteSpace(request.RowKey))
                {
                    target = fees.FirstOrDefault(f => f.RowKey == request.RowKey);
                }
                if (target == null)
                {
                    target = fees.FirstOrDefault(f => f.AccountsPaymentId == request.PaymentId);
                }
                if (target == null && string.IsNullOrWhiteSpace(request.RowKey))
                {
                    target = fees.FirstOrDefault(f => f.AccountsPaymentId == null && f.Status == "recorded");
                }

                if (target == null)
                {
                    return BadRequest($"No fee row found for RowKey {request.RowKey} / PaymentId {request.PaymentId}");
                }

                target.AccountsPaymentId = request.PaymentId;
                target.Amount = request.Amount;
                if (!string.IsNullOrWhiteSpace(request.Status)) target.Status = request.Status;
                target.UpdatedAt = DateTime.UtcNow;

                var previousLink = await _db.GovtFeePaymentLinks
                    .FirstOrDefaultAsync(l => l.FeeTable == "vfs_appointment_govt_fees" && l.RowKey == target.RowKey && l.SupersededAt == null, ct);

                if (previousLink != null && previousLink.AccountsPaymentId != request.PaymentId)
                {
                    previousLink.SupersededAt = DateTime.UtcNow;
                    previousLink.SupersededReason = $"Replaced by payment {request.PaymentId}";
                }

                if (previousLink == null || previousLink.AccountsPaymentId != request.PaymentId)
                {
                    _db.GovtFeePaymentLinks.Add(new GovtFeePaymentLink
                    {
                        FeeTable = "vfs_appointment_govt_fees",
                        RowKey = target.RowKey,
                        AccountsPaymentId = request.PaymentId,
                        AmountAtLinkTime = request.Amount,
                        LinkedAt = DateTime.UtcNow,
                        CreatedAt = DateTime.UtcNow
                    });
                }

                await _db.SaveChangesAsync(ct);

                var totalCost = await _db.VfsAppointmentGovtFees
                    .Where(g => g.VfsAppointmentId == request.EntityId && g.Status != "cancelled")
                    .SumAsync(g => (decimal?)g.Amount, ct) ?? 0m;

                booking.ExpectedSupplierCost = totalCost;
                booking.Profit = booking.PayableAmount - totalCost;
                if (request.SupplierId.HasValue && request.SupplierId.Value > 0) booking.SupplierId = request.SupplierId.Value;
                if (!string.IsNullOrWhiteSpace(request.SupplierName)) booking.SupplierName = request.SupplierName;
                booking.UpdatedAt = DateTime.UtcNow;
                await _db.SaveChangesAsync(ct);
            }
        }

        return Ok();
    }

    [Microsoft.AspNetCore.Authorization.AllowAnonymous]
    [HttpPost("sync-supplier-cost")]
    public async Task<IActionResult> SyncSupplierCost([FromBody] SyncSupplierCostRequest request, CancellationToken ct)
    {
        await SyncSupplierCostInternalAsync(request, ct);
        return Ok();
    }

    private async Task SyncSupplierCostInternalAsync(SyncSupplierCostRequest request, CancellationToken ct)
    {
        var serviceType = request.ServiceType?.ToLowerInvariant() ?? "";
        var idOrDoc = !string.IsNullOrWhiteSpace(request.ExternalReference) ? request.ExternalReference : (request.EntityId > 0 ? request.EntityId.ToString() : "");
        long.TryParse(idOrDoc, out var parsedId);
        var docStr = idOrDoc?.Trim();

        if (serviceType.Contains("trans"))
        {
            var booking = await _db.Transportations.FirstOrDefaultAsync(x => (parsedId > 0 && x.Id == parsedId) || x.DocumentNumber == docStr || (docStr != null && docStr.Length >= 5 && x.DocumentNumber != null && x.DocumentNumber.EndsWith(docStr)), ct);
            if (booking != null)
            {
                if (request.SupplierId.HasValue && request.SupplierId.Value > 0)
                {
                    booking.SupplierId = request.SupplierId.Value;
                    booking.IsInhouse = false;
                }
                if (!string.IsNullOrWhiteSpace(request.SupplierName))
                {
                    booking.SupplierName = request.SupplierName;
                }
                if (request.Amount >= 0)
                {
                    booking.ExpectedSupplierCost = request.Amount;
                }
                booking.Profit = booking.PayableAmount - booking.ExpectedSupplierCost;
                booking.UpdatedAt = DateTime.UtcNow;
                await _db.SaveChangesAsync(ct);
            }
        }
        else if (serviceType.Contains("flight"))
        {
            var booking = await _db.FlightBookings.Include(f => f.Passengers).FirstOrDefaultAsync(x => (parsedId > 0 && x.Id == parsedId) || x.DocumentNumber == docStr || (docStr != null && docStr.Length >= 5 && x.DocumentNumber != null && x.DocumentNumber.EndsWith(docStr)), ct);
            if (booking != null)
            {
                if (request.SupplierId.HasValue && request.SupplierId.Value > 0)
                {
                    booking.SupplierId = request.SupplierId.Value;
                    booking.IsInhouse = false;
                }
                if (!string.IsNullOrWhiteSpace(request.SupplierName))
                {
                    booking.SupplierName = request.SupplierName;
                }
                if (request.Amount >= 0)
                {
                    booking.ExpectedSupplierCost = request.Amount;
                }
                booking.Profit = booking.PayableAmount - booking.ExpectedSupplierCost;

                foreach (var p in booking.Passengers)
                {
                    if (request.SupplierId.HasValue && request.SupplierId.Value > 0)
                    {
                        p.SupplierId = request.SupplierId.Value;
                        p.IsInhouse = false;
                    }
                    if (!string.IsNullOrWhiteSpace(request.SupplierName))
                    {
                        p.SupplierName = request.SupplierName;
                    }
                    if (request.Amount >= 0 && booking.Passengers.Count > 0)
                    {
                        p.ExpectedSupplierCost = request.Amount / booking.Passengers.Count;
                        p.Profit = p.PayableAmount - p.ExpectedSupplierCost;
                    }
                }

                booking.UpdatedAt = DateTime.UtcNow;
                await _db.SaveChangesAsync(ct);
            }
        }
        else if (serviceType.Contains("hotel"))
        {
            var booking = await _db.HotelBookings.FirstOrDefaultAsync(x => (parsedId > 0 && x.Id == parsedId) || x.DocumentNumber == docStr || (docStr != null && docStr.Length >= 5 && x.DocumentNumber != null && x.DocumentNumber.EndsWith(docStr)), ct);
            if (booking != null)
            {
                if (request.SupplierId.HasValue && request.SupplierId.Value > 0)
                {
                    booking.SupplierId = request.SupplierId.Value;
                    booking.IsInhouse = false;
                }
                if (!string.IsNullOrWhiteSpace(request.SupplierName))
                {
                    booking.SupplierName = request.SupplierName;
                }
                if (request.Amount >= 0)
                {
                    booking.ExpectedSupplierCost = request.Amount;
                }
                booking.Profit = booking.PayableAmount - booking.ExpectedSupplierCost;
                booking.UpdatedAt = DateTime.UtcNow;
                await _db.SaveChangesAsync(ct);
            }
        }
        else if (serviceType.Contains("visa"))
        {
            var booking = await _db.SalesVisaApplications.Include(v => v.Applicants).FirstOrDefaultAsync(x => (parsedId > 0 && x.Id == parsedId) || x.DocumentNumber == docStr || (docStr != null && docStr.Length >= 5 && x.DocumentNumber != null && x.DocumentNumber.EndsWith(docStr)), ct);
            if (booking != null)
            {
                if (request.SupplierId.HasValue && request.SupplierId.Value > 0)
                {
                    booking.SupplierId = request.SupplierId.Value;
                    booking.IsInhouse = false;
                }
                if (!string.IsNullOrWhiteSpace(request.SupplierName))
                {
                    booking.SupplierName = request.SupplierName;
                }

                var firstApplicantId = booking.Applicants.FirstOrDefault()?.Id ?? 0;
                var govtFeesSum = await _db.SalesVisaGovtFees
                    .Where(g => g.SalesVisaApplicantId == firstApplicantId)
                    .SumAsync(g => (decimal?)g.Amount, ct) ?? 0m;

                var effectiveCost = govtFeesSum > 0 ? govtFeesSum : request.Amount;

                if (effectiveCost >= 0)
                {
                    booking.ExpectedSupplierCost = effectiveCost;
                }
                booking.Profit = booking.PayableAmount - booking.ExpectedSupplierCost;

                foreach (var app in booking.Applicants)
                {
                    if (request.SupplierId.HasValue && request.SupplierId.Value > 0)
                    {
                        app.IsInhouse = false;
                    }
                    if (effectiveCost >= 0 && booking.Applicants.Count > 0)
                    {
                        app.ExpectedSupplierCost = effectiveCost / booking.Applicants.Count;
                        app.Profit = app.PayableAmount - app.ExpectedSupplierCost;
                    }
                }

                booking.UpdatedAt = DateTime.UtcNow;
                await _db.SaveChangesAsync(ct);
            }
        }
        else if (serviceType.Contains("vfs"))
        {
            var booking = await _db.VfsAppointments.FirstOrDefaultAsync(x => (parsedId > 0 && x.Id == parsedId) || x.DocumentNumber == docStr || (docStr != null && docStr.Length >= 5 && x.DocumentNumber != null && x.DocumentNumber.EndsWith(docStr)), ct);
            if (booking != null)
            {
                if (request.SupplierId.HasValue && request.SupplierId.Value > 0)
                {
                    booking.SupplierId = request.SupplierId.Value;
                    booking.IsInhouse = false;
                }
                if (!string.IsNullOrWhiteSpace(request.SupplierName))
                {
                    booking.SupplierName = request.SupplierName;
                }
                if (request.Amount >= 0)
                {
                    booking.ExpectedSupplierCost = request.Amount;
                }
                booking.Profit = booking.PayableAmount - booking.ExpectedSupplierCost;
                booking.UpdatedAt = DateTime.UtcNow;
                await _db.SaveChangesAsync(ct);
            }
        }
        else if (serviceType.Contains("holiday"))
        {
            var booking = await _db.HolidayPackages.FirstOrDefaultAsync(x => (parsedId > 0 && x.Id == parsedId) || x.DocumentNumber == docStr || (docStr != null && docStr.Length >= 5 && x.DocumentNumber != null && x.DocumentNumber.EndsWith(docStr)), ct);
            if (booking != null)
            {
                if (request.SupplierId.HasValue && request.SupplierId.Value > 0)
                {
                    booking.SupplierId = request.SupplierId.Value;
                    booking.IsInhouse = false;
                }
                if (!string.IsNullOrWhiteSpace(request.SupplierName))
                {
                    booking.SupplierName = request.SupplierName;
                }
                if (request.Amount >= 0)
                {
                    booking.ExpectedSupplierCost = request.Amount;
                }
                booking.Profit = booking.PayableAmount - booking.ExpectedSupplierCost;
                booking.UpdatedAt = DateTime.UtcNow;
                await _db.SaveChangesAsync(ct);
            }
        }
        else if (serviceType.Contains("other"))
        {
            var booking = await _db.OtherServices.FirstOrDefaultAsync(x => (parsedId > 0 && x.Id == parsedId) || x.DocumentNumber == docStr || (docStr != null && docStr.Length >= 5 && x.DocumentNumber != null && x.DocumentNumber.EndsWith(docStr)), ct);
            if (booking != null)
            {
                if (request.SupplierId.HasValue && request.SupplierId.Value > 0)
                {
                    booking.SupplierId = request.SupplierId.Value;
                    booking.IsInhouse = false;
                }
                if (!string.IsNullOrWhiteSpace(request.SupplierName))
                {
                    booking.SupplierName = request.SupplierName;
                }
                if (request.Amount >= 0)
                {
                    booking.ExpectedSupplierCost = request.Amount;
                }
                booking.Profit = booking.PayableAmount - booking.ExpectedSupplierCost;
                booking.UpdatedAt = DateTime.UtcNow;
                await _db.SaveChangesAsync(ct);
            }
        }
        else if (serviceType.Contains("transport"))
        {
            var booking = await _db.Transportations.FirstOrDefaultAsync(x => (parsedId > 0 && x.Id == parsedId) || x.DocumentNumber == docStr || (docStr != null && docStr.Length >= 5 && x.DocumentNumber != null && x.DocumentNumber.EndsWith(docStr)), ct);
            if (booking != null)
            {
                if (request.SupplierId.HasValue && request.SupplierId.Value > 0)
                {
                    booking.SupplierId = request.SupplierId.Value;
                    booking.IsInhouse = false;
                }
                if (!string.IsNullOrWhiteSpace(request.SupplierName))
                {
                    booking.SupplierName = request.SupplierName;
                }
                if (request.Amount >= 0)
                {
                    booking.ExpectedSupplierCost = request.Amount;
                }
                booking.Profit = booking.PayableAmount - booking.ExpectedSupplierCost;
                booking.UpdatedAt = DateTime.UtcNow;
                await _db.SaveChangesAsync(ct);
            }
        }
        await FinalizeProfitHelperAsync(request.ServiceType, idOrDoc, ct);
        return;
    }

    [HttpPost("batch-document-numbers")]
    public async Task<IActionResult> GetBatchDocumentNumbers([FromBody] List<BatchDocNumberLookupItem> items, CancellationToken ct)
    {
        if (items == null || items.Count == 0)
            return Ok(new List<BatchDocNumberResponseItem>());

        var response = new List<BatchDocNumberResponseItem>();

        var grouped = items
            .Where(i => !string.IsNullOrWhiteSpace(i.ExternalReference))
            .GroupBy(i => (i.ServiceType ?? "").ToLowerInvariant().Replace("_", "").Trim());

        foreach (var g in grouped)
        {
            var ids = g.Select(x => long.TryParse(x.ExternalReference, out var id) ? id : 0)
                       .Where(id => id > 0)
                       .Distinct()
                       .ToList();

            if (ids.Count == 0) continue;

            var serviceKey = g.Key;

            if (serviceKey.Contains("visa") && !serviceKey.Contains("vfs"))
            {
                var dict = await _db.SalesVisaApplications
                    .AsNoTracking()
                    .Where(x => ids.Contains(x.Id))
                    .ToDictionaryAsync(x => x.Id, x => x.DocumentNumber, ct);

                foreach (var item in g)
                {
                    if (long.TryParse(item.ExternalReference, out var id) && dict.TryGetValue(id, out var docNo) && !string.IsNullOrWhiteSpace(docNo))
                        response.Add(new BatchDocNumberResponseItem(item.ServiceType, item.ExternalReference, docNo));
                    else
                        response.Add(new BatchDocNumberResponseItem(item.ServiceType, item.ExternalReference, item.ExternalReference));
                }
            }
            else if (serviceKey.Contains("vfs"))
            {
                var dict = await _db.VfsAppointments
                    .AsNoTracking()
                    .Where(x => ids.Contains(x.Id))
                    .ToDictionaryAsync(x => x.Id, x => x.DocumentNumber, ct);

                foreach (var item in g)
                {
                    if (long.TryParse(item.ExternalReference, out var id) && dict.TryGetValue(id, out var docNo) && !string.IsNullOrWhiteSpace(docNo))
                        response.Add(new BatchDocNumberResponseItem(item.ServiceType, item.ExternalReference, docNo));
                    else
                        response.Add(new BatchDocNumberResponseItem(item.ServiceType, item.ExternalReference, item.ExternalReference));
                }
            }
            else if (serviceKey.Contains("flight"))
            {
                var dict = await _db.FlightBookings
                    .AsNoTracking()
                    .Where(x => ids.Contains(x.Id))
                    .ToDictionaryAsync(x => x.Id, x => x.DocumentNumber, ct);

                foreach (var item in g)
                {
                    if (long.TryParse(item.ExternalReference, out var id) && dict.TryGetValue(id, out var docNo) && !string.IsNullOrWhiteSpace(docNo))
                        response.Add(new BatchDocNumberResponseItem(item.ServiceType, item.ExternalReference, docNo));
                    else
                        response.Add(new BatchDocNumberResponseItem(item.ServiceType, item.ExternalReference, item.ExternalReference));
                }
            }
            else if (serviceKey.Contains("hotel"))
            {
                var dict = await _db.HotelBookings
                    .AsNoTracking()
                    .Where(x => ids.Contains(x.Id))
                    .ToDictionaryAsync(x => x.Id, x => x.DocumentNumber, ct);

                foreach (var item in g)
                {
                    if (long.TryParse(item.ExternalReference, out var id) && dict.TryGetValue(id, out var docNo) && !string.IsNullOrWhiteSpace(docNo))
                        response.Add(new BatchDocNumberResponseItem(item.ServiceType, item.ExternalReference, docNo));
                    else
                        response.Add(new BatchDocNumberResponseItem(item.ServiceType, item.ExternalReference, item.ExternalReference));
                }
            }
            else if (serviceKey.Contains("holiday") || serviceKey.Contains("package"))
            {
                var dict = await _db.HolidayPackages
                    .AsNoTracking()
                    .Where(x => ids.Contains(x.Id))
                    .ToDictionaryAsync(x => x.Id, x => x.DocumentNumber, ct);

                foreach (var item in g)
                {
                    if (long.TryParse(item.ExternalReference, out var id) && dict.TryGetValue(id, out var docNo) && !string.IsNullOrWhiteSpace(docNo))
                        response.Add(new BatchDocNumberResponseItem(item.ServiceType, item.ExternalReference, docNo));
                    else
                        response.Add(new BatchDocNumberResponseItem(item.ServiceType, item.ExternalReference, item.ExternalReference));
                }
            }
            else if (serviceKey.Contains("transport"))
            {
                var dict = await _db.Transportations
                    .AsNoTracking()
                    .Where(x => ids.Contains(x.Id))
                    .ToDictionaryAsync(x => x.Id, x => x.DocumentNumber, ct);

                foreach (var item in g)
                {
                    if (long.TryParse(item.ExternalReference, out var id) && dict.TryGetValue(id, out var docNo) && !string.IsNullOrWhiteSpace(docNo))
                        response.Add(new BatchDocNumberResponseItem(item.ServiceType, item.ExternalReference, docNo));
                    else
                        response.Add(new BatchDocNumberResponseItem(item.ServiceType, item.ExternalReference, item.ExternalReference));
                }
            }
            else if (serviceKey.Contains("other"))
            {
                var dict = await _db.OtherServices
                    .AsNoTracking()
                    .Where(x => ids.Contains(x.Id))
                    .ToDictionaryAsync(x => x.Id, x => x.DocumentNumber, ct);

                foreach (var item in g)
                {
                    if (long.TryParse(item.ExternalReference, out var id) && dict.TryGetValue(id, out var docNo) && !string.IsNullOrWhiteSpace(docNo))
                        response.Add(new BatchDocNumberResponseItem(item.ServiceType, item.ExternalReference, docNo));
                    else
                        response.Add(new BatchDocNumberResponseItem(item.ServiceType, item.ExternalReference, item.ExternalReference));
                }
            }
        }

        return Ok(response);
    }

    [HttpGet("resolve-booking-ref")]
    public async Task<IActionResult> ResolveBookingRef(
        [FromQuery] string? serviceType,
        [FromQuery] string? externalReference,
        CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(externalReference))
            return Ok(new { BookingId = (string?)null, DocumentNumber = (string?)null });

        var trimmedRef = externalReference.Trim();
        long.TryParse(trimmedRef, out var parsedId);
        var serviceKey = (serviceType ?? string.Empty).ToLowerInvariant().Replace("_", "").Trim();

        async Task<IActionResult> RespondOrEmpty<T>(IQueryable<T> query, System.Func<T, (long Id, string? DocumentNumber)> map)
        {
            var hit = await query.FirstOrDefaultAsync(ct);
            if (hit == null)
                return Ok(new { BookingId = (string?)null, DocumentNumber = (string?)null });
            var (id, doc) = map(hit);
            return Ok(new { BookingId = id.ToString(), DocumentNumber = doc });
        }

        if (serviceKey.Contains("visa") && !serviceKey.Contains("vfs"))
        {
            return await RespondOrEmpty(
                _db.SalesVisaApplications.AsNoTracking()
                    .Where(x => (parsedId > 0 && x.Id == parsedId) || x.DocumentNumber == trimmedRef)
                    .Select(x => new { x.Id, x.DocumentNumber }),
                x => (x.Id, x.DocumentNumber));
        }
        if (serviceKey.Contains("vfs"))
        {
            return await RespondOrEmpty(
                _db.VfsAppointments.AsNoTracking()
                    .Where(x => (parsedId > 0 && x.Id == parsedId) || x.DocumentNumber == trimmedRef)
                    .Select(x => new { x.Id, x.DocumentNumber }),
                x => (x.Id, x.DocumentNumber));
        }
        if (serviceKey.Contains("flight"))
        {
            return await RespondOrEmpty(
                _db.FlightBookings.AsNoTracking()
                    .Where(x => (parsedId > 0 && x.Id == parsedId) || x.DocumentNumber == trimmedRef)
                    .Select(x => new { x.Id, x.DocumentNumber }),
                x => (x.Id, x.DocumentNumber));
        }
        if (serviceKey.Contains("hotel"))
        {
            return await RespondOrEmpty(
                _db.HotelBookings.AsNoTracking()
                    .Where(x => (parsedId > 0 && x.Id == parsedId) || x.DocumentNumber == trimmedRef)
                    .Select(x => new { x.Id, x.DocumentNumber }),
                x => (x.Id, x.DocumentNumber));
        }
        if (serviceKey.Contains("holiday") || serviceKey.Contains("package"))
        {
            return await RespondOrEmpty(
                _db.HolidayPackages.AsNoTracking()
                    .Where(x => (parsedId > 0 && x.Id == parsedId) || x.DocumentNumber == trimmedRef)
                    .Select(x => new { x.Id, x.DocumentNumber }),
                x => (x.Id, x.DocumentNumber));
        }
        if (serviceKey.Contains("transport"))
        {
            return await RespondOrEmpty(
                _db.Transportations.AsNoTracking()
                    .Where(x => (parsedId > 0 && x.Id == parsedId) || x.DocumentNumber == trimmedRef)
                    .Select(x => new { x.Id, x.DocumentNumber }),
                x => (x.Id, x.DocumentNumber));
        }
        if (serviceKey.Contains("other"))
        {
            return await RespondOrEmpty(
                _db.OtherServices.AsNoTracking()
                    .Where(x => (parsedId > 0 && x.Id == parsedId) || x.DocumentNumber == trimmedRef)
                    .Select(x => new { x.Id, x.DocumentNumber }),
                x => (x.Id, x.DocumentNumber));
        }

        return Ok(new { BookingId = (string?)null, DocumentNumber = (string?)null });
    }

    [HttpPost("batch-processing-statuses")]
    public async Task<IActionResult> GetBatchProcessingStatuses([FromBody] List<BatchProcessingStatusLookupItem>? items, CancellationToken ct)
    {
        if (items == null || items.Count == 0)
            return Ok(new List<BatchProcessingStatusResponseItem>());

        var response = new List<BatchProcessingStatusResponseItem>();

        var grouped = items
            .Where(i => i.EntityId > 0 && !string.IsNullOrWhiteSpace(i.ServiceType))
            .GroupBy(i => i.ServiceType.Trim().ToLowerInvariant() switch
            {
                "visa" or "visas" or "visa_application" => "Visa",
                "vfs" or "vfs_appointment" or "vfs_appointments" => "VFS",
                "holiday" or "holidays" or "holiday_package" or "holiday_packages" => "Holiday",
                _ => string.Empty
            })
            .Where(g => !string.IsNullOrEmpty(g.Key));

        foreach (var g in grouped)
        {
            var ids = g.Select(x => x.EntityId).Distinct().ToList();
            if (ids.Count == 0) continue;

            if (g.Key == "Visa")
            {
                var rows = await _db.SalesVisaApplications
                    .AsNoTracking()
                    .Where(x => ids.Contains(x.Id))
                    .Select(x => new
                    {
                        x.Id,
                        x.ProcessingStatus,
                        x.ApprovalNote,
                        x.VisaDocument,
                        x.OperationClosed,
                        PassportNumbers = x.Applicants
                            .Where(a => !string.IsNullOrWhiteSpace(a.PassportNo))
                            .Select(a => a.PassportNo!)
                            .ToList()
                    })
                    .ToDictionaryAsync(x => x.Id, ct);

                foreach (var item in g)
                {
                    if (!rows.TryGetValue(item.EntityId, out var row)) continue;
                    var effectiveStatus = row.ProcessingStatus;
                    if (string.Equals(effectiveStatus, "under review", StringComparison.OrdinalIgnoreCase) &&
                        (!string.IsNullOrWhiteSpace(row.ApprovalNote) || !string.IsNullOrWhiteSpace(row.VisaDocument)))
                    {
                        effectiveStatus = "approved";
                    }
                    var passportNo = row.PassportNumbers.Count > 0
                        ? string.Join(", ", row.PassportNumbers.Select(p => p.Trim()).Where(p => p.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase))
                        : null;
                    response.Add(new BatchProcessingStatusResponseItem(item.ServiceType, item.EntityId, effectiveStatus, row.OperationClosed, string.IsNullOrWhiteSpace(passportNo) ? null : passportNo));
                }
            }
            else if (g.Key == "VFS")
            {
                var rows = await _db.VfsAppointments
                    .AsNoTracking()
                    .Where(x => x.DeletedAt == null && ids.Contains(x.Id))
                    .Select(x => new { x.Id, x.ProcessingStatus, x.OperationClosed })
                    .ToDictionaryAsync(x => x.Id, ct);

                foreach (var item in g)
                {
                    if (!rows.TryGetValue(item.EntityId, out var row)) continue;
                    response.Add(new BatchProcessingStatusResponseItem(item.ServiceType, item.EntityId, row.ProcessingStatus, row.OperationClosed));
                }
            }
            else if (g.Key == "Holiday")
            {
                var rows = await _db.HolidayPackages
                    .AsNoTracking()
                    .Where(x => x.DeletedAt == null && ids.Contains(x.Id))
                    .Select(x => new { x.Id, x.ProcessingStatus, x.OperationClosed })
                    .ToDictionaryAsync(x => x.Id, ct);

                foreach (var item in g)
                {
                    if (!rows.TryGetValue(item.EntityId, out var row)) continue;
                    response.Add(new BatchProcessingStatusResponseItem(item.ServiceType, item.EntityId, row.ProcessingStatus, row.OperationClosed));
                }
            }
        }

        return Ok(response);
    }

    [HttpGet("visas/search-ids-by-passport")]
    public async Task<IActionResult> SearchVisaIdsByPassport([FromQuery] string? query, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(query))
            return Ok(new List<long>());

        var term = query.Trim().ToLowerInvariant();
        var ids = await _db.SalesVisaApplicants
            .AsNoTracking()
            .Where(a => a.PassportNo != null && a.PassportNo.ToLower().Contains(term))
            .Select(a => a.SalesVisaApplicationId)
            .Distinct()
            .Take(200)
            .ToListAsync(ct);

        return Ok(ids);
    }

    [HttpPost("bookings/{serviceType}/{id:long}/processing-status")]
    public async Task<IActionResult> UpdateBookingProcessingStatus(string serviceType, long id, [FromBody] UpdateBookingProcessingStatusInternalRequest request, CancellationToken ct)
    {
        var normType = (serviceType ?? string.Empty).ToLowerInvariant().Replace("-", "_");
        var status = request.Status?.Trim().ToLowerInvariant() ?? string.Empty;
        var targetProcessingStatus = request.TargetProcessingStatus?.Trim().ToLowerInvariant();
        
        bool targetClosed = request.IsDealClosed ?? (status == "completed" || status == "closed" || status == "deal_closed" || status == "locked"
            || TexasPortal.Application.Sales.Services.BookingProcessingStatusPolicy.IsDealCancelledStatus(status));
        if (TexasPortal.Application.Sales.Services.BookingProcessingStatusPolicy.IsDealCancelledStatus(status))
        {
            targetClosed = true;
        }
        else if (status == "under review" || status == "open" || status == "unlocked")
        {
            targetClosed = false;
        }
        else if (targetClosed && TexasPortal.Application.Sales.Services.BookingProcessingStatusPolicy.IsDealCancelledStatus(targetProcessingStatus))
        {
            targetClosed = true;
        }

        // Deal lock / unlock requests (deal_closed, unlocked, locked) MUST NOT overwrite the operational processing status
        // unless an explicit TargetProcessingStatus is provided for non-terminal deals on deal close!
        bool shouldUpdateProcessingStatus = !string.IsNullOrWhiteSpace(status)
            && status != "deal_closed"
            && status != "unlocked"
            && status != "locked";

        bool oldDealClosed = false;
        string oldStatus = string.Empty;

        switch (normType)
        {
            case "flights" or "flight" or "flight_booking":
                var flight = await _db.FlightBookings.FirstOrDefaultAsync(x => x.Id == id, ct);
                if (flight == null) return NotFound();
                oldDealClosed = flight.IsDealClosed;
                oldStatus = flight.ProcessingStatus ?? string.Empty;
                flight.IsDealClosed = targetClosed;
                if (TexasPortal.Application.Sales.Services.BookingProcessingStatusPolicy.ResolveUpdatedProcessingStatus(oldStatus, shouldUpdateProcessingStatus, status, targetClosed, targetProcessingStatus) is string nextFlightStatus)
                {
                    flight.ProcessingStatus = nextFlightStatus;
                }
                flight.UpdatedAt = DateTime.UtcNow;
                break;

            case "hotels" or "hotel" or "hotel_booking":
                var hotel = await _db.HotelBookings.FirstOrDefaultAsync(x => x.Id == id, ct);
                if (hotel == null) return NotFound();
                oldDealClosed = hotel.IsDealClosed;
                oldStatus = hotel.ProcessingStatus ?? string.Empty;
                hotel.IsDealClosed = targetClosed;
                if (TexasPortal.Application.Sales.Services.BookingProcessingStatusPolicy.ResolveUpdatedProcessingStatus(oldStatus, shouldUpdateProcessingStatus, status, targetClosed, targetProcessingStatus) is string nextHotelStatus)
                {
                    hotel.ProcessingStatus = nextHotelStatus;
                }
                hotel.UpdatedAt = DateTime.UtcNow;
                break;

            case "visa" or "visas" or "visa_application":
                var visa = await _db.SalesVisaApplications.FirstOrDefaultAsync(x => x.Id == id, ct);
                if (visa == null) return NotFound();
                oldDealClosed = visa.IsDealClosed;
                oldStatus = visa.ProcessingStatus ?? string.Empty;
                visa.IsDealClosed = targetClosed;
                if (TexasPortal.Application.Sales.Services.BookingProcessingStatusPolicy.ResolveUpdatedProcessingStatus(oldStatus, shouldUpdateProcessingStatus, status, targetClosed, targetProcessingStatus) is string nextVisaStatus)
                {
                    visa.ProcessingStatus = nextVisaStatus;
                }
                visa.UpdatedAt = DateTime.UtcNow;
                break;

            case "vfs" or "vfs_appointment" or "vfs_appointments":
                var vfs = await _db.VfsAppointments.FirstOrDefaultAsync(x => x.Id == id, ct);
                if (vfs == null) return NotFound();
                oldDealClosed = vfs.IsDealClosed;
                oldStatus = vfs.ProcessingStatus ?? string.Empty;
                vfs.IsDealClosed = targetClosed;
                if (TexasPortal.Application.Sales.Services.BookingProcessingStatusPolicy.ResolveUpdatedProcessingStatus(oldStatus, shouldUpdateProcessingStatus, status, targetClosed, targetProcessingStatus) is string nextVfsStatus)
                {
                    vfs.ProcessingStatus = nextVfsStatus;
                }
                vfs.UpdatedAt = DateTime.UtcNow;
                break;

            case "holiday" or "holiday_package" or "holiday_packages":
                var holiday = await _db.HolidayPackages.FirstOrDefaultAsync(x => x.Id == id, ct);
                if (holiday == null) return NotFound();
                oldDealClosed = holiday.IsDealClosed;
                oldStatus = holiday.ProcessingStatus ?? string.Empty;
                holiday.IsDealClosed = targetClosed;
                if (TexasPortal.Application.Sales.Services.BookingProcessingStatusPolicy.ResolveUpdatedProcessingStatus(oldStatus, shouldUpdateProcessingStatus, status, targetClosed, targetProcessingStatus) is string nextHolidayStatus)
                {
                    holiday.ProcessingStatus = nextHolidayStatus;
                }
                holiday.UpdatedAt = DateTime.UtcNow;
                break;

            case "transport" or "transportation" or "transportations":
                var transport = await _db.Transportations.FirstOrDefaultAsync(x => x.Id == id, ct);
                if (transport == null) return NotFound();
                oldDealClosed = transport.IsDealClosed;
                oldStatus = transport.ProcessingStatus ?? string.Empty;
                transport.IsDealClosed = targetClosed;
                if (TexasPortal.Application.Sales.Services.BookingProcessingStatusPolicy.ResolveUpdatedProcessingStatus(oldStatus, shouldUpdateProcessingStatus, status, targetClosed, targetProcessingStatus) is string nextTransportStatus)
                {
                    transport.ProcessingStatus = nextTransportStatus;
                }
                transport.UpdatedAt = DateTime.UtcNow;
                break;

            case "other" or "other_service" or "other_services":
                var other = await _db.OtherServices.FirstOrDefaultAsync(x => x.Id == id, ct);
                if (other == null) return NotFound();
                oldDealClosed = other.IsDealClosed;
                oldStatus = other.ProcessingStatus ?? string.Empty;
                other.IsDealClosed = targetClosed;
                if (TexasPortal.Application.Sales.Services.BookingProcessingStatusPolicy.ResolveUpdatedProcessingStatus(oldStatus, shouldUpdateProcessingStatus, status, targetClosed, targetProcessingStatus) is string nextOtherStatus)
                {
                    other.ProcessingStatus = nextOtherStatus;
                }
                other.UpdatedAt = DateTime.UtcNow;
                break;

            default:
                return BadRequest($"Unsupported service type: {serviceType}");
        }

        if (TexasPortal.Application.Sales.Services.BookingProcessingStatusPolicy.IsDealCancelledStatus(oldStatus) && !targetClosed)
        {
            return BadRequest(new { message = "Cannot unlock a deal-cancelled booking." });
        }

        await _db.SaveChangesAsync(ct);

        // Authoritative Profit Recognition on Deal Closed / Unlock
        var profitService = HttpContext.RequestServices.GetService<TexasPortal.Application.Sales.Profit.ISalesmanProfitService>();
        if (profitService != null)
        {
            if (targetClosed && !oldDealClosed)
            {
                // Transition 1: Deal Closed -> Authoritative Final Profit Recognition
                await profitService.FinalizeOrUpdateProfitAsync(serviceType, id.ToString(), ct);
            }
            else if (!targetClosed && oldDealClosed)
            {
                // Transition 2: Unlocking Deal -> Unfinalize and Reconcile
                await profitService.UnfinalizeProfitAsync(serviceType, id.ToString(), ct);
            }
        }

        return Ok(new { Success = true, IsDealClosed = targetClosed, Status = targetClosed ? "closed" : "open" });
    }

    // â”€â”€â”€ Sales Quotations â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€
    [HttpGet("quotations")]
    [ProducesResponseType(typeof(PagedResponse<TexasPortal.Contracts.Sales.Quotations.QuotationSummaryResponse>), 200)]
    [ProducesResponseType(401)]
    public async Task<IActionResult> GetQuotations(
        [FromQuery] int page = 1,
        [FromQuery] int pageSize = 10,
        [FromQuery] string? search = null,
        [FromQuery] string? clientType = null,
        long? salesmanId = null,
        [FromQuery] DateTime? startDate = null,
        [FromQuery] DateTime? endDate = null,
        [FromQuery] string? status = null,
        CancellationToken ct = default)
    {
        if (page < 1 || pageSize is < 1 or > 1000) return BadRequest("Invalid paging parameters.");

        var result = await _readService.GetQuotationsAsync(page, pageSize, search, clientType, salesmanId, startDate, endDate, status, ct);
        return Ok(result);
    }

    [HttpGet("quotations/{idOrDoc}")]
    [ProducesResponseType(typeof(TexasPortal.Contracts.Sales.Quotations.QuotationDetailResponse), 200)]
    [ProducesResponseType(401), ProducesResponseType(404)]
    public async Task<IActionResult> GetQuotationDetails(string idOrDoc, CancellationToken ct)
    {
        var result = await _readService.GetQuotationByIdAsync(idOrDoc, ct);
        return result is null ? NotFound("Quotation not found.") : Ok(result);
    }

    [HttpPost("quotations/{idOrDoc}/status")]
    [ProducesResponseType(200)]
    [ProducesResponseType(400), ProducesResponseType(404)]
    public async Task<IActionResult> UpdateQuotationStatus(string idOrDoc, [FromBody] TexasPortal.Contracts.Sales.Quotations.UpdateQuotationStatusRequest request, CancellationToken ct)
    {
        var targetStatus = (request.Status ?? "").Trim().ToLowerInvariant();
        if (targetStatus != "pending" && targetStatus != "approved" && targetStatus != "rejected" && targetStatus != "success")
        {
            return BadRequest("Status must be 'pending', 'approved', 'rejected', or 'success'.");
        }

        var q = _db.Quotations.AsQueryable();
        if (long.TryParse(idOrDoc, out var id))
        {
            q = q.Where(x => x.Id == id || x.DocumentNumber == idOrDoc);
        }
        else
        {
            q = q.Where(x => x.DocumentNumber == idOrDoc);
        }

        var quotation = await q.FirstOrDefaultAsync(ct);
        if (quotation == null) return NotFound("Quotation not found.");

        var oldStatus = quotation.Status;
        quotation.Status = targetStatus;
        quotation.UpdatedAt = DateTime.UtcNow;

        await _db.SaveChangesAsync(ct);

        if (!string.Equals(oldStatus, targetStatus, StringComparison.OrdinalIgnoreCase))
        {
            try
            {
                await TexasPortal.Application.Sales.Notifications.NotificationHelper.CreateStatusChangedNotificationAsync(
                    _db, quotation.UserId, "quotation", quotation.Id, quotation.Status, quotation.TotalAmount,
                    $"Quotation {quotation.DocumentNumber} status updated to {quotation.Status}.", ct);
            }
            catch (Exception ex)
            {
                Console.WriteLine($"[InternalOperationsController] Failed to create status notification for quotation {quotation.Id}: {ex.Message}");
            }
        }

        return Ok(new { Success = true, Status = quotation.Status, DocumentNumber = quotation.DocumentNumber });
    }

    [HttpGet("quotations/{idOrDoc}/pdf")]
    [Produces("application/pdf")]
    [ProducesResponseType(typeof(FileContentResult), 200)]
    [ProducesResponseType(401), ProducesResponseType(404)]
    public async Task<IActionResult> GetQuotationPdf(string idOrDoc, CancellationToken ct)
    {
        var detail = await _readService.GetQuotationByIdAsync(idOrDoc, ct);
        if (detail == null) return NotFound("Quotation not found.");

        var pdfRequest = new TexasPortal.Contracts.Documents.QuotationPdfRequest(
            QuotationNo: detail.DocumentNumber,
            QuotationDate: detail.CreatedAt,
            ValidUntil: null,
            ClientType: detail.ClientType,
            HeadId: detail.HeadId,
            CustomerName: detail.CustomerName,
            CustomerContact: detail.CustomerContact,
            CustomerEmail: detail.CustomerEmail,
            SalesmanName: detail.SalesmanName,
            RemarksNote: detail.Remarks,
            Items: detail.Items.Select(i => new TexasPortal.Contracts.Documents.QuotationPdfItemRequest(
                ServiceType: i.ServiceType,
                Description: i.Description,
                Quantity: i.Quantity,
                UnitPrice: i.UnitPrice,
                TotalAmount: i.TotalAmount
            )).ToList()
        );

        var document = new TexasPortal.Infrastructure.Pdf.QuotationPdfDocument(pdfRequest);
        byte[] pdfBytes = document.GeneratePdf();

        return File(pdfBytes, "application/pdf", $"{detail.DocumentNumber}.pdf");
    }

    private async Task FinalizeProfitHelperAsync(string? serviceType, string? bookingIdOrRef, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(serviceType) || string.IsNullOrWhiteSpace(bookingIdOrRef)) return;
        try
        {
            var profitService = HttpContext.RequestServices.GetService<TexasPortal.Application.Sales.Profit.ISalesmanProfitService>();
            if (profitService != null)
            {
                await profitService.FinalizeOrUpdateProfitAsync(serviceType, bookingIdOrRef, ct);
            }
        }
        catch (Exception ex)
        {
            // Non-fatal exception handling for background sync
            System.Console.WriteLine($"[InternalOperationsController] Non-fatal profit update error for {serviceType}/{bookingIdOrRef}: {ex.Message}");
        }
    }

    [HttpPost("bookings/{serviceType}/{id:long}/operation-closed")]
    public async Task<IActionResult> UpdateBookingOperationClosed(string serviceType, long id, [FromBody] UpdateBookingOperationClosedRequest request, CancellationToken ct)
    {
        var normType = (serviceType ?? string.Empty).ToLowerInvariant().Replace("-", "_");
        var targetClosed = request.OperationClosed ?? request.IsOperationClosed ?? true;

        switch (normType)
        {
            case "visa" or "visas" or "visa_application":
                var visa = await _db.SalesVisaApplications.FirstOrDefaultAsync(x => x.Id == id, ct);
                if (visa == null) return NotFound();
                visa.OperationClosed = targetClosed;
                visa.UpdatedAt = DateTime.UtcNow;
                break;

            case "flights" or "flight" or "flight_booking":
                var flight = await _db.FlightBookings.FirstOrDefaultAsync(x => x.Id == id, ct);
                if (flight == null) return NotFound();
                flight.OperationClosed = targetClosed;
                flight.UpdatedAt = DateTime.UtcNow;
                break;

            case "hotels" or "hotel" or "hotel_booking":
                var hotel = await _db.HotelBookings.FirstOrDefaultAsync(x => x.Id == id, ct);
                if (hotel == null) return NotFound();
                hotel.OperationClosed = targetClosed;
                hotel.UpdatedAt = DateTime.UtcNow;
                break;

            case "vfs" or "vfs_appointment" or "vfs_appointments":
                var vfs = await _db.VfsAppointments.FirstOrDefaultAsync(x => x.Id == id, ct);
                if (vfs == null) return NotFound();
                vfs.OperationClosed = targetClosed;
                vfs.UpdatedAt = DateTime.UtcNow;
                break;

            case "holiday" or "holiday_package" or "holiday_packages":
                var holiday = await _db.HolidayPackages.FirstOrDefaultAsync(x => x.Id == id, ct);
                if (holiday == null) return NotFound();
                holiday.OperationClosed = targetClosed;
                holiday.UpdatedAt = DateTime.UtcNow;
                break;

            case "transport" or "transportation" or "transportations":
                var trans = await _db.Transportations.FirstOrDefaultAsync(x => x.Id == id, ct);
                if (trans == null) return NotFound();
                trans.OperationClosed = targetClosed;
                trans.UpdatedAt = DateTime.UtcNow;
                break;

            case "other" or "other_service" or "other_services":
                var other = await _db.OtherServices.FirstOrDefaultAsync(x => x.Id == id, ct);
                if (other == null) return NotFound();
                other.OperationClosed = targetClosed;
                other.UpdatedAt = DateTime.UtcNow;
                break;

            default:
                return BadRequest($"Unsupported service type: {serviceType}");
        }

        await _db.SaveChangesAsync(ct);
        return Ok(new { success = true, serviceType, id, operationClosed = targetClosed });
    }

    [HttpPost("bookings/{serviceType}/{id:long}/deal-cancel")]
    public async Task<IActionResult> DealCancelBooking(string serviceType, long id, [FromBody] DealCancelBookingInternalRequest? request, CancellationToken ct)
    {
        var result = await _writeService.DealCancelBookingAsync(
            serviceType,
            id,
            request?.ProcessedByUserId ?? 0,
            request?.Reason,
            request?.AdditionalDeduction ?? 0m,
            ct);

        if (!result.Success)
        {
            return StatusCode(result.StatusCode, new { message = result.Message });
        }

        return Ok(new
        {
            success = true,
            serviceType = result.ServiceType,
            id = result.EntityId,
            documentNumber = result.DocumentNumber,
            processingStatus = result.ProcessingStatus,
            operationClosed = result.OperationClosed,
            isDealClosed = result.IsDealClosed,
            recreditedAmount = result.RecreditedAmount,
            approvedSupplierCost = result.ApprovedSupplierCost,
            additionalDeduction = result.AdditionalDeduction,
            recipientType = result.RecipientType,
            recipientId = result.RecipientId
        });
    }

    /// <summary>Updates applicant personal information (name, nationality, passport) from operational portal.</summary>
    [HttpPut("sales-visa/applicants/{applicantId:long}")]
    public async Task<IActionResult> UpdateApplicantDetails([FromRoute] long applicantId, [FromBody] TexasPortal.Contracts.Sales.Bookings.UpdateVisaApplicantDetailsRequest request, CancellationToken ct)
    {
        var applicant = await _db.SalesVisaApplicants.FirstOrDefaultAsync(x => x.Id == applicantId, ct);
        if (applicant == null) return NotFound("Applicant not found.");

        if (request.Prefix != null) applicant.Prefix = request.Prefix.Trim();
        if (request.FName != null) applicant.FName = request.FName.Trim();
        if (request.LName != null) applicant.LName = request.LName.Trim();
        if (request.Dob.HasValue) applicant.Dob = request.Dob.Value;
        if (request.Nationality != null) applicant.Nationality = request.Nationality.Trim();
        if (request.PassportNo != null) applicant.PassportNo = request.PassportNo.Trim();
        if (request.ContactNo != null) applicant.ContactNo = request.ContactNo.Trim();
        if (request.EmailId != null) applicant.EmailId = request.EmailId.Trim();
        applicant.UpdatedAt = DateTime.UtcNow;

        await _db.SaveChangesAsync(ct);
        return Ok(applicant);
    }

    /// <summary>Runs Passport OCR on the applicant's existing uploaded PassportCopy image/PDF.</summary>
    [HttpPost("sales-visa/applicants/{applicantId:long}/scan-passport")]
    [ProducesResponseType(typeof(PassportOcrResultDto), 200)]
    [ProducesResponseType(400), ProducesResponseType(404), ProducesResponseType(503)]
    public async Task<IActionResult> ScanApplicantPassport([FromRoute] long applicantId, CancellationToken ct)
    {
        var applicant = await _db.SalesVisaApplicants
            .AsNoTracking()
            .FirstOrDefaultAsync(x => x.Id == applicantId, ct);
        if (applicant == null)
        {
            return NotFound(new { message = "Applicant not found." });
        }

        if (string.IsNullOrWhiteSpace(applicant.PassportCopy))
        {
            return BadRequest(new { message = "No passport copy has been uploaded for this applicant." });
        }

        var ocrService = HttpContext.RequestServices.GetService<IPassportOcrService>();
        if (ocrService == null)
        {
            return StatusCode(503, new { message = "Passport OCR service is not configured." });
        }

        var rawPath = applicant.PassportCopy.Trim();
        if (Uri.TryCreate(rawPath, UriKind.Absolute, out var absoluteUri))
        {
            rawPath = absoluteUri.AbsolutePath;
        }

        var env = HttpContext.RequestServices.GetService<Microsoft.AspNetCore.Hosting.IWebHostEnvironment>();
        var webRoot = string.IsNullOrWhiteSpace(env?.WebRootPath)
            ? Path.Combine(Directory.GetCurrentDirectory(), "wwwroot")
            : env.WebRootPath;
        var uploadsRoot = Path.GetFullPath(Path.Combine(webRoot, "uploads"));

        var trimmed = rawPath.TrimStart('/', '\\').Replace('/', Path.DirectorySeparatorChar);
        var candidate = trimmed.StartsWith("uploads" + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase)
            ? Path.Combine(webRoot, trimmed)
            : Path.Combine(uploadsRoot, trimmed);
        var fullPath = Path.GetFullPath(candidate);

        var normalizedUploadsRoot = uploadsRoot.EndsWith(Path.DirectorySeparatorChar)
            ? uploadsRoot
            : uploadsRoot + Path.DirectorySeparatorChar;
        if (!fullPath.StartsWith(normalizedUploadsRoot, StringComparison.OrdinalIgnoreCase))
        {
            return BadRequest(new { message = "Invalid passport file path." });
        }

        if (!System.IO.File.Exists(fullPath))
        {
            return NotFound(new { message = "Uploaded passport file could not be found on the server." });
        }

        var ext = Path.GetExtension(fullPath).ToLowerInvariant();
        var contentType = ext switch
        {
            ".jpg" or ".jpeg" => "image/jpeg",
            ".png" => "image/png",
            ".webp" => "image/webp",
            ".pdf" => "application/pdf",
            _ => string.Empty
        };

        if (string.IsNullOrEmpty(contentType))
        {
            return BadRequest(new { message = "Unsupported uploaded passport file format. Expected JPG, PNG, WEBP, or PDF." });
        }

        var fileInfo = new FileInfo(fullPath);
        if (fileInfo.Length <= 0 || fileInfo.Length > 15 * 1024 * 1024)
        {
            return BadRequest(new { message = "Uploaded passport file is empty or exceeds the 15 MB scan limit." });
        }

        var bytes = await System.IO.File.ReadAllBytesAsync(fullPath, ct);

        try
        {
            var result = await ocrService.ExtractPassportAsync(bytes, Path.GetFileName(fullPath), contentType, ct);
            return Ok(result);
        }
        catch (PassportOcrTransientException ex)
        {
            return StatusCode(503, new { message = ex.Message });
        }
        catch (InvalidOperationException ex)
        {
            return BadRequest(new { message = ex.Message });
        }
        catch (ArgumentException ex)
        {
            return BadRequest(new { message = ex.Message });
        }
    }

    [HttpGet("notification-email-logs")]
    [ProducesResponseType(typeof(PagedResponse<NotificationEmailLogResponse>), 200)]
    public async Task<IActionResult> GetNotificationEmailLogs(
        [FromQuery] string? serviceType = null,
        [FromQuery] long? serviceId = null,
        [FromQuery] string? documentNumber = null,
        [FromQuery] string? status = null,
        [FromQuery] string? search = null,
        [FromQuery] int page = 1,
        [FromQuery] int pageSize = 25,
        CancellationToken ct = default)
    {
        page = Math.Max(1, page);
        pageSize = Math.Clamp(pageSize, 1, 100);

        var query = _db.NotificationEmailLogs.AsNoTracking().AsQueryable();

        if (!string.IsNullOrWhiteSpace(serviceType))
        {
            var normType = serviceType.Trim().ToLowerInvariant();
            if (normType is "visa" or "visas" or "visa_application")
            {
                query = query.Where(x => x.ServiceType == "visa_application" || x.ServiceType == "visa" || x.ServiceType == "visas");
            }
            else if (normType is "vfs" or "vfs_appointment")
            {
                query = query.Where(x => x.ServiceType == "vfs_appointment" || x.ServiceType == "vfs");
            }
            else if (normType is "flight" or "flights" or "flight_booking")
            {
                query = query.Where(x => x.ServiceType == "flight_booking" || x.ServiceType == "flight" || x.ServiceType == "flights");
            }
            else if (normType is "hotel" or "hotels" or "hotel_booking")
            {
                query = query.Where(x => x.ServiceType == "hotel_booking" || x.ServiceType == "hotel" || x.ServiceType == "hotels");
            }
            else if (normType is "holiday" or "holidays" or "holiday_package")
            {
                query = query.Where(x => x.ServiceType == "holiday_package" || x.ServiceType == "holiday" || x.ServiceType == "holidays");
            }
            else if (normType is "transport" or "transportation")
            {
                query = query.Where(x => x.ServiceType == "transportation" || x.ServiceType == "transport");
            }
            else if (normType is "other" or "other_service" or "other-services")
            {
                query = query.Where(x => x.ServiceType == "other_service" || x.ServiceType == "other-services" || x.ServiceType == "other");
            }
            else
            {
                query = query.Where(x => x.ServiceType.ToLower() == normType);
            }
        }

        if (serviceId.HasValue && serviceId.Value > 0)
        {
            query = query.Where(x => x.ServiceId == serviceId.Value);
        }

        if (!string.IsNullOrWhiteSpace(documentNumber))
        {
            var docTerm = documentNumber.Trim();
            query = query.Where(x => x.DocumentNumber != null && x.DocumentNumber.Contains(docTerm));
        }

        if (!string.IsNullOrWhiteSpace(status))
        {
            var normStatus = status.Trim().ToLowerInvariant();
            query = query.Where(x => x.Status.ToLower() == normStatus);
        }

        if (!string.IsNullOrWhiteSpace(search))
        {
            var s = search.Trim();
            query = query.Where(x =>
                (x.DocumentNumber != null && x.DocumentNumber.Contains(s)) ||
                (x.ApplicantNames != null && x.ApplicantNames.Contains(s)) ||
                (x.RecipientEmail != null && x.RecipientEmail.Contains(s)) ||
                (x.RecipientName != null && x.RecipientName.Contains(s)) ||
                x.Subject.Contains(s));
        }

        var totalCount = await query.CountAsync(ct);
        var items = await query
            .OrderByDescending(x => x.CreatedAt)
            .ThenByDescending(x => x.Id)
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .Select(x => new NotificationEmailLogResponse(
                x.Id,
                x.NotificationId,
                x.ServiceType,
                x.ServiceId,
                x.DocumentNumber,
                x.ApplicantNames,
                x.TriggerEvent,
                x.RecipientType,
                x.RecipientName,
                x.RecipientEmail,
                x.Subject,
                x.Status,
                x.ErrorMessage,
                x.SentAt,
                x.CreatedAt,
                x.UpdatedAt,
                x.BodyHtml))
            .ToListAsync(ct);

        return Ok(PagedResponse<NotificationEmailLogResponse>.Create(items, totalCount, page, pageSize));
    }

    [HttpPost("supplier-payment-cancelled/{paymentId:long}")]
    public async Task<IActionResult> MarkSupplierPaymentCancelled(
        long paymentId,
        [FromBody] SupplierPaymentCancelledSyncRequest? request,
        CancellationToken ct = default)
    {
        if (paymentId <= 0)
            return BadRequest(new { message = "Valid paymentId is required." });

        var updatedCount = 0;

        // 1. Visa Govt Fees linked to this Accounts Payment ID
        var visaFees = await _db.SalesVisaGovtFees
            .Include(g => g.SalesVisaApplicant)
                .ThenInclude(a => a.SalesVisaApplication)
                    .ThenInclude(v => v.Applicants)
            .Where(g => g.AccountsPaymentId == paymentId)
            .ToListAsync(ct);

        if (visaFees.Count > 0)
        {
            var touchedVisaIds = new HashSet<long>();
            foreach (var fee in visaFees)
            {
                fee.Status = "cancelled";
                fee.AccountsPaymentId = null;
                fee.UpdatedAt = DateTime.UtcNow;
                updatedCount++;

                if (fee.SalesVisaApplicant?.SalesVisaApplicationId is long vId)
                {
                    touchedVisaIds.Add(vId);
                }

                var links = await _db.GovtFeePaymentLinks
                    .Where(l => l.FeeTable == "sales_visa_govt_fees" && l.RowKey == fee.RowKey && l.AccountsPaymentId == paymentId && l.SupersededAt == null)
                    .ToListAsync(ct);
                foreach (var link in links)
                {
                    link.SupersededAt = DateTime.UtcNow;
                    link.SupersededReason = string.IsNullOrWhiteSpace(request?.Reason)
                        ? $"Supplier payment {paymentId} cancelled"
                        : $"Supplier payment {paymentId} cancelled: {request.Reason.Trim()}";
                }
            }

            await _db.SaveChangesAsync(ct);

            foreach (var vId in touchedVisaIds)
            {
                var app = await _db.SalesVisaApplications
                    .Include(v => v.Applicants)
                    .FirstOrDefaultAsync(v => v.Id == vId, ct);
                if (app != null)
                {
                    var applicantIds = app.Applicants.Select(a => a.Id).ToList();
                    var totalCost = applicantIds.Count > 0
                        ? await _db.SalesVisaGovtFees
                            .Where(g => applicantIds.Contains(g.SalesVisaApplicantId) && g.Status != "cancelled")
                            .SumAsync(g => (decimal?)g.Amount, ct) ?? 0m
                        : 0m;
                    app.ExpectedSupplierCost = totalCost;
                    if (!string.Equals(app.ProcessingStatus, "rejected", StringComparison.OrdinalIgnoreCase) &&
                        !string.Equals(app.ProcessingStatus, "deal cancelled", StringComparison.OrdinalIgnoreCase))
                    {
                        app.Profit = app.PayableAmount - totalCost;
                    }
                    foreach (var applicant in app.Applicants)
                    {
                        applicant.ExpectedSupplierCost = totalCost / Math.Max(1, app.Applicants.Count);
                        applicant.Profit = applicant.PayableAmount - applicant.ExpectedSupplierCost;
                    }
                    app.UpdatedAt = DateTime.UtcNow;
                }
            }
            await _db.SaveChangesAsync(ct);
        }

        // 2. VFS Govt Fees linked to this Accounts Payment ID
        var vfsFees = await _db.VfsAppointmentGovtFees
            .Where(g => g.AccountsPaymentId == paymentId)
            .ToListAsync(ct);

        if (vfsFees.Count > 0)
        {
            var touchedVfsIds = new HashSet<long>();
            foreach (var fee in vfsFees)
            {
                fee.Status = "cancelled";
                fee.AccountsPaymentId = null;
                fee.UpdatedAt = DateTime.UtcNow;
                updatedCount++;
                touchedVfsIds.Add(fee.VfsAppointmentId);

                var links = await _db.GovtFeePaymentLinks
                    .Where(l => l.FeeTable == "vfs_appointment_govt_fees" && l.RowKey == fee.RowKey && l.AccountsPaymentId == paymentId && l.SupersededAt == null)
                    .ToListAsync(ct);
                foreach (var link in links)
                {
                    link.SupersededAt = DateTime.UtcNow;
                    link.SupersededReason = $"Supplier payment {paymentId} cancelled";
                }
            }

            await _db.SaveChangesAsync(ct);

            foreach (var vfsId in touchedVfsIds)
            {
                var booking = await _db.VfsAppointments.FirstOrDefaultAsync(x => x.Id == vfsId, ct);
                if (booking != null)
                {
                    var totalCost = await _db.VfsAppointmentGovtFees
                        .Where(g => g.VfsAppointmentId == vfsId && g.Status != "cancelled")
                        .SumAsync(g => (decimal?)g.Amount, ct) ?? 0m;
                    booking.ExpectedSupplierCost = totalCost;
                    booking.Profit = booking.PayableAmount - totalCost;
                    booking.UpdatedAt = DateTime.UtcNow;
                }
            }
            await _db.SaveChangesAsync(ct);
        }

        // 3. Holiday Package Govt Fees linked to this Accounts Payment ID
        var holidayFees = await _db.HolidayPackageGovtFees
            .Where(g => g.AccountsPaymentId == paymentId)
            .ToListAsync(ct);

        if (holidayFees.Count > 0)
        {
            var touchedHolidayIds = new HashSet<long>();
            foreach (var fee in holidayFees)
            {
                fee.Status = "cancelled";
                fee.AccountsPaymentId = null;
                fee.UpdatedAt = DateTime.UtcNow;
                updatedCount++;
                touchedHolidayIds.Add(fee.HolidayPackageId);

                var links = await _db.GovtFeePaymentLinks
                    .Where(l => l.FeeTable == "holiday_package_govt_fees" && l.RowKey == fee.RowKey && l.AccountsPaymentId == paymentId && l.SupersededAt == null)
                    .ToListAsync(ct);
                foreach (var link in links)
                {
                    link.SupersededAt = DateTime.UtcNow;
                    link.SupersededReason = $"Supplier payment {paymentId} cancelled";
                }
            }

            await _db.SaveChangesAsync(ct);

            foreach (var holId in touchedHolidayIds)
            {
                var booking = await _db.HolidayPackages.FirstOrDefaultAsync(x => x.Id == holId, ct);
                if (booking != null)
                {
                    var totalCost = await _db.HolidayPackageGovtFees
                        .Where(g => g.HolidayPackageId == holId && g.Status != "cancelled")
                        .SumAsync(g => (decimal?)g.Amount, ct) ?? 0m;
                    booking.ExpectedSupplierCost = totalCost;
                    booking.Profit = booking.PayableAmount - totalCost;
                    booking.UpdatedAt = DateTime.UtcNow;
                }
            }
            await _db.SaveChangesAsync(ct);
        }

        // 4. Refresh Salesman Profit record if booking reference was supplied
        if (!string.IsNullOrWhiteSpace(request?.ServiceType) && !string.IsNullOrWhiteSpace(request?.ExternalReference))
        {
            try
            {
                var profitService = HttpContext.RequestServices.GetService<TexasPortal.Application.Sales.Profit.ISalesmanProfitService>();
                if (profitService != null)
                {
                    await profitService.FinalizeOrUpdateProfitAsync(request.ServiceType, request.ExternalReference, ct);
                }
            }
            catch
            {
                // Profit refresh endpoint also runs right after cancellation approval
            }
        }

        return Ok(new { paymentId, updatedFeeRows = updatedCount });
    }

}

public sealed record SupplierPaymentCancelledSyncRequest(
    string? ServiceType = null,
    string? ExternalReference = null,
    string? Reason = null);
