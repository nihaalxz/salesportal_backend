using System;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using TexasPortal.Domain.Common;
using TexasPortal.Infrastructure.Persistence;

namespace TexasPortal.Infrastructure.Services;

public class DocumentNumberGenerator : IDocumentNumberGenerator
{
    private const long SafeSequenceStartValue = 1_000_000;
    private static readonly Regex ValidSequenceNameRegex = new(@"^[A-Za-z_][A-Za-z0-9_]{0,127}$", RegexOptions.Compiled);

    private readonly SalesPortalDbContext _dbContext;

    public DocumentNumberGenerator(SalesPortalDbContext dbContext)
    {
        _dbContext = dbContext;
    }

    public async Task<string> GenerateDocumentNumberAsync(string prefix, string sequenceName, CancellationToken ct = default)
    {
        if (!ValidSequenceNameRegex.IsMatch(sequenceName))
        {
            throw new ArgumentException($"Invalid SQL sequence name '{sequenceName}'.", nameof(sequenceName));
        }

        try
        {
            var sql = $@"
                IF NOT EXISTS (SELECT * FROM sys.sequences WHERE name = '{sequenceName}')
                BEGIN
                    EXEC('CREATE SEQUENCE dbo.{sequenceName} START WITH {SafeSequenceStartValue} INCREMENT BY 1');
                END;
                SELECT NEXT VALUE FOR dbo.{sequenceName};";

            var conn = _dbContext.Database.GetDbConnection();
            if (conn.State != System.Data.ConnectionState.Open)
            {
                await conn.OpenAsync(ct);
            }

            using var cmd = conn.CreateCommand();
            cmd.Transaction = _dbContext.Database.CurrentTransaction?.GetDbTransaction();
            cmd.CommandText = sql;
            var result = await cmd.ExecuteScalarAsync(ct);
            long seq = result != null && result != DBNull.Value ? Convert.ToInt64(result) : SafeSequenceStartValue;

            return $"{prefix}{seq:D6}";
        }
        catch
        {
            // Collision-proof fallback for non-SQL providers (e.g. EF InMemory in unit tests);
            // avoid 6-digit Ticks modulo which collides with sequential numbers.
            var uniqueSuffix = Guid.NewGuid().ToString("N")[..10].ToUpperInvariant();
            return $"{prefix}-{uniqueSuffix}";
        }
    }
}
