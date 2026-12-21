using System;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.EntityFrameworkCore;
using TexasPortal.Application.Persistence;
using TexasPortal.Application.Sales.Disputes;
using TexasPortal.Application.Sales.Disputes.ResolveDispute;
using TexasPortal.Contracts.Sales.Disputes;
using TexasPortal.Domain.Entities;
using TexasPortal.Infrastructure.Persistence;
using Xunit;

namespace TexasPortal.UnitTests.Sales;

public class DisputesServiceTests
{
    private static SalesPortalDbContext CreateInMemoryDbContext()
    {
        var options = new DbContextOptionsBuilder<SalesPortalDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .Options;
        return new SalesPortalDbContext(options);
    }

    [Fact]
    public async Task ResolveDisputeHandler_WhenApprovedWithRefund_DoesNotModifyHeadWalletOrLedger()
    {
        using var context = CreateInMemoryDbContext();
        ISalesPortalDbContext db = context;

        db.Heads.Add(new Head
        {
            Id = 5,
            FirstName = "Ali",
            LastName = "Customer",
            Email = "ali@example.com",
            MobileNo = "33001122",
            Nationality = "Bahraini",
            Address = "Manama",
            Wallet = -100m,
            Type = "customer"
        });
        db.Disputes.Add(new Dispute
        {
            Id = 12,
            DocumentNumber = "TXSDISP-000012",
            UserId = 1,
            HeadId = 5,
            DisputableId = 44,
            DisputableType = "VisaApplication",
            Subject = "Visa fee dispute",
            Description = "Overcharged",
            Status = "open",
            IsRefund = true,
            RefundAmount = 25m,
            RefundProcessed = false,
            CreatedAt = DateTime.UtcNow
        });
        await db.SaveChangesAsync(CancellationToken.None);

        var handler = new ResolveDisputeHandler(db);

        var result = await handler.HandleAsync(
            new ResolveDisputeCommand(0, 12, new ResolveDisputeRequest("accepted", "Approved for manual settlement", "Master Accountant", 25m)),
            CancellationToken.None);

        Assert.Equal(ResolveDisputeResultStatus.Success, result.Status);
        Assert.NotNull(result.Response);
        Assert.Equal("resolved", result.Response!.Status);
        Assert.Equal(25m, result.Response.ApprovedRefundAmount);
        Assert.False(result.Response.RefundProcessed);
        Assert.Equal("pending_manual", result.Response.RefundStatus);

        var head = await db.Heads.FindAsync(5L);
        Assert.Equal(-100m, head!.Wallet);
        Assert.Equal(0, await db.HeadLedgers.CountAsync());
        Assert.Equal(0, await db.CustomerAccountTransactions.CountAsync());
    }

    [Fact]
    public async Task DisputeBookingMetadataHelper_ResolvesDocNumberHeadAgentAndApplicantNames()
    {
        using var context = CreateInMemoryDbContext();
        ISalesPortalDbContext db = context;

        db.Heads.Add(new Head
        {
            Id = 20,
            FirstName = "Nadia",
            LastName = "Khan",
            Email = "nadia@example.com",
            MobileNo = "33112233",
            Nationality = "Bahraini",
            Address = "Manama",
            Type = "customer"
        });
        db.SalesVisaApplications.Add(new SalesVisaApplication
        {
            Id = 88,
            DocumentNumber = "TXSVISA-000088",
            UserId = 1,
            ClientType = "agent",
            Agent = "Gulf Travels Co",
            AgentId = 99,
            HeadId = null,
            VisaPackName = "Schengen Visa"
        });
        db.SalesVisaApplicants.AddRange(
            new SalesVisaApplicant { Id = 1, SalesVisaApplicationId = 88, FName = "Omar", LName = "Zaid" },
            new SalesVisaApplicant { Id = 2, SalesVisaApplicationId = 88, FName = "Laila", LName = "Zaid" }
        );
        db.FlightBookings.Add(new FlightBooking
        {
            Id = 91,
            DocumentNumber = "TXSFLT-000091",
            UserId = 1,
            ClientType = "customer",
            HeadId = 20,
            FromLocation = "BAH",
            ToLocation = "DXB",
            PaymentMethod = "cash"
        });
        db.FlightPassengers.Add(new FlightPassenger
        {
            Id = 1,
            FlightBookingId = 91,
            PassengerName = "Tariq Salman"
        });
        await db.SaveChangesAsync(CancellationToken.None);

        var map = await DisputeBookingMetadataHelper.ResolveAsync(
            db,
            new[] { ("VisaApplication", 88L), ("FlightBooking", 91L) },
            CancellationToken.None);

        Assert.True(map.TryGetValue(("visa", 88L), out var visaMeta));
        Assert.Equal("TXSVISA-000088", visaMeta!.DocumentNumber);
        Assert.Equal("agent", visaMeta.ClientType);
        Assert.Equal("Gulf Travels Co", visaMeta.AgentName);
        Assert.Equal("Omar Zaid, Laila Zaid", visaMeta.ApplicantName);

        Assert.True(map.TryGetValue(("flight", 91L), out var flightMeta));
        Assert.Equal("TXSFLT-000091", flightMeta!.DocumentNumber);
        Assert.Equal("customer", flightMeta.ClientType);
        Assert.Equal("Nadia Khan", flightMeta.HeadName);
        Assert.Null(flightMeta.AgentName);
        Assert.Equal("Tariq Salman", flightMeta.ApplicantName);
    }
}
