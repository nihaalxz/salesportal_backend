using System;
using System.Threading.Tasks;
using Microsoft.EntityFrameworkCore;
using TexasPortal.Application.Sales.Heads.UpdateHead;
using TexasPortal.Contracts.Sales.Heads;
using TexasPortal.Domain.Entities;
using TexasPortal.Infrastructure.Persistence;
using Xunit;

namespace TexasPortal.UnitTests.Sales;

public class UpdateHeadHandlerTests
{
    [Fact]
    public async Task HandleAsync_InternalOperations_BypassesCreatorOwnershipAndAllowsOptionalAddress()
    {
        var options = new DbContextOptionsBuilder<SalesPortalDbContext>()
            .UseInMemoryDatabase($"UpdateHeadInternalDb_{Guid.NewGuid()}")
            .Options;

        await using var db = new SalesPortalDbContext(options);
        db.HeadsDbSet.Add(new Head
        {
            Id = 4,
            CreatedBy = 42,
            Type = "customer",
            FirstName = "Old",
            LastName = "Name",
            MobileNo = "+973000001",
            Email = "old@example.com",
            Nationality = "Bahraini",
            Address = "Old Addr",
            Wallet = 0m
        });
        await db.SaveChangesAsync();

        var handler = new UpdateHeadHandler(db);

        // Salesman mismatch (CurrentUserId != 42) without internal flag -> NotFound
        var nonOwnerRes = await handler.HandleAsync(new UpdateHeadCommand(
            99,
            4,
            new UpdateHeadRequest("jorgein", null, "customer", "+973742", "nihf@gmail.com", "Bahraini", "h")));
        Assert.Equal(UpdateHeadResultStatus.NotFound, nonOwnerRes.Status);

        // Internal operations -> succeeds even with CurrentUserId=0 and empty address
        var internalRes = await handler.HandleAsync(new UpdateHeadCommand(
            0,
            4,
            new UpdateHeadRequest("jorgein", null, "customer", "+973742", "nihf@gmail.com", "", ""),
            IsInternalOperations: true));

        Assert.Equal(UpdateHeadResultStatus.Success, internalRes.Status);
        Assert.NotNull(internalRes.Response);
        Assert.Equal("jorgein", internalRes.Response!.FirstName);
        Assert.Equal("+973742", internalRes.Response.MobileNo);
        Assert.Equal("nihf@gmail.com", internalRes.Response.Email);
        Assert.Equal("Bahraini", internalRes.Response.Nationality);
        Assert.Equal("", internalRes.Response.Address);
    }
}
