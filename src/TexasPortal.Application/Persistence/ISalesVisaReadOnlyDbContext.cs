using System.Linq;
using TexasPortal.Domain.Entities;

namespace TexasPortal.Application.Persistence;

/// <summary>
/// Strictly read-only query surface for Sales Visa Self-Service.
/// Intentionally omits SaveChanges / write DbSets so callers cannot persist mutations.
/// </summary>
public interface ISalesVisaReadOnlyDbContext
{
    IQueryable<SalesVisaApplication> SalesVisaApplications { get; }
}
