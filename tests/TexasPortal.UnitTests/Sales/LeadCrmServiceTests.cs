using System;
using System.Threading.Tasks;
using Microsoft.EntityFrameworkCore;
using TexasPortal.Application.Sales.Heads.CreateHead;
using TexasPortal.Application.Sales.Leads;
using TexasPortal.Application.Sales.Leads.CreateLead;
using TexasPortal.Contracts.Sales.Leads;
using TexasPortal.Domain.Entities;
using TexasPortal.Infrastructure.Persistence;
using Xunit;

namespace TexasPortal.UnitTests.Sales;

public class LeadCrmServiceTests
{
    private static SalesPortalDbContext CreateInMemoryDb()
    {
        var options = new DbContextOptionsBuilder<SalesPortalDbContext>()
            .UseInMemoryDatabase($"LeadCrmTests_{Guid.NewGuid()}")
            .Options;
        return new SalesPortalDbContext(options);
    }

    [Fact]
    public async Task CreateLead_LogsInitialActivity_AndSetsDefaultPriority()
    {
        await using var db = CreateInMemoryDb();
        var handler = new CreateLeadHandler(db);

        var res = await handler.HandleAsync(new CreateLeadCommand(
            CurrentUserId: 10,
            new CreateLeadRequest(
                Name: "Alice Prospect",
                CountryCode: "+973",
                MobileNo: "33001122",
                Services: ["Flights", "Visa Services"],
                LeadSource: "Instagram",
                Description: "Bahrain to Dubai family trip",
                ReminderDate: DateTime.UtcNow.AddDays(1),
                Email: "alice@example.com",
                Priority: "hot",
                EstimatedValue: 450.000m)));

        Assert.Equal(CreateLeadResultStatus.Success, res.Status);
        Assert.NotNull(res.Response);
        Assert.Equal("Hot", res.Response!.Priority);
        Assert.Equal("alice@example.com", res.Response.Email);
        Assert.Equal(450.000m, res.Response.EstimatedValue);
        Assert.True(res.Response.ReminderActive);
        Assert.Single(await db.LeadActivitiesDbSet.ToListAsync());
    }

    [Fact]
    public async Task FollowUpAsync_MarksFollowedUp_IncrementsCount_AndClearsOrReschedulesReminder()
    {
        await using var db = CreateInMemoryDb();
        db.LeadsDbSet.Add(new Lead
        {
            Id = 5,
            CreatedBy = 10,
            Name = "TEST lead",
            CountryCode = "+973",
            MobileNo = "741258963",
            Status = "Pending",
            ReminderDate = DateTime.UtcNow,
            ReminderActive = true
        });
        await db.SaveChangesAsync();

        var service = new LeadCrmService(db, new CreateHeadHandler(db));

        // Wrong owner cannot follow up
        var forbiddenRes = await service.FollowUpAsync(99, 5, new FollowUpLeadRequest(Note: "Attempt"));
        Assert.Equal(LeadCrmOperationStatus.NotFound, forbiddenRes.Status);

        // Owner marks followed up and clears due reminder
        var okRes = await service.FollowUpAsync(10, 5, new FollowUpLeadRequest(
            Note: "Called and shared flight options",
            Channel: "Call",
            Outcome: "Interested",
            ClearReminder: true));

        Assert.Equal(LeadCrmOperationStatus.Success, okRes.Status);
        Assert.Equal("Followed Up", okRes.Response!.Status);
        Assert.Equal(1, okRes.Response.FollowUpCount);
        Assert.NotNull(okRes.Response.LastFollowedUpAt);
        Assert.Null(okRes.Response.ReminderDate);
        Assert.False(okRes.Response.ReminderActive);
        Assert.Single(okRes.Response.Activities);
        Assert.Equal("FollowUp", okRes.Response.Activities[0].ActivityType);
    }

    [Fact]
    public async Task UpdateStageAsync_ClearsActiveReminder_WhenTerminalStageSelected()
    {
        await using var db = CreateInMemoryDb();
        db.LeadsDbSet.Add(new Lead
        {
            Id = 7,
            CreatedBy = 10,
            Name = "Bob Prospect",
            CountryCode = "+973",
            MobileNo = "39000011",
            Status = "Followed Up",
            ReminderDate = DateTime.UtcNow,
            ReminderActive = true
        });
        await db.SaveChangesAsync();

        var service = new LeadCrmService(db, new CreateHeadHandler(db));
        var res = await service.UpdateStageAsync(10, 7, new UpdateLeadStageRequest("Lost", LostReason: "Booked elsewhere"));

        Assert.Equal(LeadCrmOperationStatus.Success, res.Status);
        Assert.Equal("Lost", res.Response!.Status);
        Assert.False(res.Response.ReminderActive);
        Assert.Equal("Booked elsewhere", res.Response.LostReason);
    }

    [Fact]
    public async Task ConvertToHeadAsync_CreatesCustomerHead_AndMarksLeadConverted()
    {
        await using var db = CreateInMemoryDb();
        db.LeadsDbSet.Add(new Lead
        {
            Id = 9,
            CreatedBy = 10,
            Name = "Sara Traveler",
            CountryCode = "+973",
            MobileNo = "36665544",
            Email = "sara@example.com",
            Status = "Qualified",
            ReminderDate = DateTime.UtcNow,
            ReminderActive = true
        });
        await db.SaveChangesAsync();

        var service = new LeadCrmService(db, new CreateHeadHandler(db));
        var res = await service.ConvertToHeadAsync(10, 9, new ConvertLeadRequest());

        Assert.Equal(LeadCrmOperationStatus.Success, res.Status);
        Assert.Equal("Converted", res.Response!.Status);
        Assert.NotNull(res.Response.ConvertedHeadId);
        Assert.False(res.Response.ReminderActive);

        var createdHead = await db.HeadsDbSet.FirstOrDefaultAsync(h => h.Id == res.Response.ConvertedHeadId);
        Assert.NotNull(createdHead);
        Assert.Equal("Sara", createdHead!.FirstName);
        Assert.Equal("Traveler", createdHead.LastName);
        Assert.Equal("+97336665544", createdHead.MobileNo);
    }

    [Fact]
    public async Task CreateHead_ExpandsCodeRangeCleanly_WhenAllTx100To999AreTaken()
    {
        await using var db = CreateInMemoryDb();
        for (int code = 100; code < 1000; code++)
        {
            db.HeadsDbSet.Add(new Head
            {
                CreatedBy = 10,
                UserId = $"TX{code}",
                Type = "customer",
                FirstName = $"Existing{code}",
                MobileNo = $"+973000{code:D4}",
                Email = $"head{code}@example.com",
                Nationality = "Bahraini",
                Address = "Manama",
                Status = "active"
            });
        }
        await db.SaveChangesAsync();

        var handler = new CreateHeadHandler(db);
        var res = await handler.HandleAsync(new CreateHeadCommand(
            CurrentUserId: 10,
            new Contracts.Sales.Heads.CreateHeadRequest(
                FirstName: "Nihaal",
                LastName: "m",
                Type: "customer",
                MobileNo: "+97374125893",
                Email: "nihaal12343@gmail.com",
                Nationality: "Bahraini",
                Address: "cc")));

        Assert.Equal(CreateHeadResultStatus.Success, res.Status);
        Assert.NotNull(res.Response);
        var created = await db.HeadsDbSet.FirstAsync(h => h.Id == res.Response!.Id);
        Assert.StartsWith("TX", created.UserId);
        Assert.True(created.UserId!.Length >= 6); // TX1000+ once 3-digit codes are full
    }

    [Fact]
    public async Task LookupHeadsAsync_OrdersNewestFirst_AndMatchesByUserIdPastFirstThousand()
    {
        await using var db = CreateInMemoryDb();
        for (long i = 1; i <= 1050; i++)
        {
            db.HeadsDbSet.Add(new Head
            {
                Id = i,
                CreatedBy = 10,
                UserId = $"TX{10000 + i}",
                Type = "customer",
                FirstName = i == 1050 ? "Newest" : $"Customer{i}",
                LastName = i == 1050 ? "Traveler" : "Demo",
                MobileNo = $"+973000{i:D5}",
                Email = $"cust{i}@example.com",
                Nationality = "Bahraini",
                Address = "Manama",
                Status = "active"
            });
        }
        await db.SaveChangesAsync();

        var service = new TexasPortal.Application.Sales.Queries.SalesReadService(db, null!, null!, null!, null!);

        // Empty search returns newest heads first (Id DESC)
        var initial = await service.LookupHeadsAsync(10, null, limit: 10, type: "customer");
        Assert.Equal(10, initial.Count);
        Assert.Equal(1050L, initial[0].Id);

        // Searching by UserId code or oldest record (#1 beyond top 1000) still finds it
        var byCode = await service.LookupHeadsAsync(10, "TX10001", limit: 20, type: "customer");
        Assert.Single(byCode);
        Assert.Equal(1L, byCode[0].Id);
    }
}
