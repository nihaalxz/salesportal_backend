using System;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.EntityFrameworkCore;
using TexasPortal.Application.Sales.Queries;
using TexasPortal.Domain.Entities;
using TexasPortal.Infrastructure.Persistence;
using Xunit;

namespace TexasPortal.UnitTests.Sales
{
    public class OperationsHeadSearchTests
    {
        private static SalesPortalDbContext CreateInMemoryDbContext()
        {
            var options = new DbContextOptionsBuilder<SalesPortalDbContext>()
                .UseInMemoryDatabase(databaseName: $"OperationsHeadSearch_{Guid.NewGuid():N}")
                .Options;
            return new SalesPortalDbContext(options);
        }

        private static OperationsReadService CreateService(SalesPortalDbContext db)
            => new(db, null!, null!, null!, null!);

        [Theory]
        [InlineData("Mohammed Ali Khan", 1L)]
        [InlineData("mohammed   ali   khan", 1L)]
        [InlineData("Mohammed Khan", 1L)]
        [InlineData("Abdul Rahman Al Doseri", 2L)]
        [InlineData("Bahraini", 2L)]
        public async Task GetHeadsAsync_SupportsSpacesAcrossFirstMiddleAndLastNames(string search, long expectedId)
        {
            await using var db = CreateInMemoryDbContext();
            db.HeadsDbSet.AddRange(
                new Head
                {
                    Id = 1L,
                    FirstName = "Mohammed Ali",
                    LastName = "Khan",
                    Email = "mak@example.com",
                    MobileNo = "33001122",
                    Nationality = "Indian",
                    Address = "Manama",
                    Type = "customer",
                    CreatedAt = DateTime.UtcNow
                },
                new Head
                {
                    Id = 2L,
                    FirstName = "Abdul",
                    LastName = "Rahman Al Doseri",
                    Email = "abd@example.com",
                    MobileNo = "33998877",
                    Nationality = "Bahraini",
                    Address = "Riffa",
                    Type = "customer",
                    CreatedAt = DateTime.UtcNow.AddMinutes(-1)
                });
            await db.SaveChangesAsync(CancellationToken.None);

            var service = CreateService(db);
            var result = await service.GetHeadsAsync(1, 50, search, type: null, salesmanId: null, CancellationToken.None);

            Assert.Single(result.Items);
            Assert.Equal(expectedId, result.Items[0].Id);
        }

        [Fact]
        public async Task GetHeadsAsync_SortsByAllSupportedColumns_AcrossPages()
        {
            await using var db = CreateInMemoryDbContext();
            var alice = new User { Id = 10L, Name = "Alice", Email = "a@tx.com", UserType = "Salesman", Password = "x", IsActive = true };
            var bob = new User { Id = 20L, Name = "Bob", Email = "b@tx.com", UserType = "Salesman", Password = "x", IsActive = true };
            db.UsersDbSet.AddRange(alice, bob);

            db.HeadsDbSet.AddRange(
                new Head { Id = 1L, FirstName = "Zara", LastName = "Smith", Email = "z@ex.com", MobileNo = "300", Address = "Riffa", Wallet = 50m, Type = "customer", CreatedBy = 20L, CreatedAt = new DateTime(2026, 1, 2, 0, 0, 0, DateTimeKind.Utc) },
                new Head { Id = 2L, FirstName = "Adam", LastName = "Ali", Email = "a@ex.com", MobileNo = "100", Address = "Manama", Wallet = -20m, Type = "customer", CreatedBy = 10L, CreatedAt = new DateTime(2026, 1, 3, 0, 0, 0, DateTimeKind.Utc) },
                new Head { Id = 3L, FirstName = "Mina", LastName = "Noor", Email = "m@ex.com", MobileNo = "200", Address = "Muharraq", Wallet = 120m, Type = "customer", CreatedBy = 10L, CreatedAt = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc) }
            );
            await db.SaveChangesAsync(CancellationToken.None);

            var service = CreateService(db);

            var byWalletAsc = await service.GetHeadsAsync(1, 10, null, "customer", null, "wallet", "asc", CancellationToken.None);
            Assert.Equal(new[] { 2L, 1L, 3L }, new[] { byWalletAsc.Items[0].Id, byWalletAsc.Items[1].Id, byWalletAsc.Items[2].Id });

            var byWalletDesc = await service.GetHeadsAsync(1, 10, null, "customer", null, "wallet", "desc", CancellationToken.None);
            Assert.Equal(new[] { 3L, 1L, 2L }, new[] { byWalletDesc.Items[0].Id, byWalletDesc.Items[1].Id, byWalletDesc.Items[2].Id });

            var byNameAsc = await service.GetHeadsAsync(1, 10, null, "customer", null, "name", "asc", CancellationToken.None);
            Assert.Equal(new[] { 2L, 3L, 1L }, new[] { byNameAsc.Items[0].Id, byNameAsc.Items[1].Id, byNameAsc.Items[2].Id });

            var bySalesmanDesc = await service.GetHeadsAsync(1, 10, null, "customer", null, "salesman", "desc", CancellationToken.None);
            Assert.Equal(1L, bySalesmanDesc.Items[0].Id);

            var byIdAsc = await service.GetHeadsAsync(1, 10, null, "customer", null, "id", "asc", CancellationToken.None);
            Assert.Equal(new[] { 1L, 2L, 3L }, new[] { byIdAsc.Items[0].Id, byIdAsc.Items[1].Id, byIdAsc.Items[2].Id });
        }
    }
}
