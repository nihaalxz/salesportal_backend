using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.EntityFrameworkCore;
using TexasPortal.Application.Persistence;
using TexasPortal.Domain.Entities;

namespace TexasPortal.Infrastructure.Persistence;

public sealed class SalesVisaReadOnlyDbContext : SalesPortalDbContext, ISalesVisaReadOnlyDbContext
{
    public SalesVisaReadOnlyDbContext(DbContextOptions<SalesVisaReadOnlyDbContext> options) : base(options)
    {
        ChangeTracker.QueryTrackingBehavior = QueryTrackingBehavior.NoTracking;
        ChangeTracker.AutoDetectChangesEnabled = false;
    }

    IQueryable<SalesVisaApplication> ISalesVisaReadOnlyDbContext.SalesVisaApplications =>
        SalesVisaApplicationsDbSet.AsNoTracking();

    public override int SaveChanges() =>
        throw new InvalidOperationException("Strict read-only DbContext cannot execute SaveChanges.");

    public override int SaveChanges(bool acceptAllChangesOnSuccess) =>
        throw new InvalidOperationException("Strict read-only DbContext cannot execute SaveChanges.");

    public override Task<int> SaveChangesAsync(CancellationToken cancellationToken = default) =>
        throw new InvalidOperationException("Strict read-only DbContext cannot execute SaveChangesAsync.");

    public override Task<int> SaveChangesAsync(bool acceptAllChangesOnSuccess, CancellationToken cancellationToken = default) =>
        throw new InvalidOperationException("Strict read-only DbContext cannot execute SaveChangesAsync.");
}
