using G54.DAL;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;

namespace G54.BLL.Services;

internal static class RowLock
{
    /// <summary>Begins a transaction holding the rows of a <c>SELECT ... FOR UPDATE</c>; null outside a relational database.</summary>
    public static async Task<IDbContextTransaction?> BeginAsync(AppDbContext db, FormattableString lockSql, CancellationToken ct)
    {
        if (!db.Database.IsRelational()) return null;
        var transaction = await db.Database.BeginTransactionAsync(ct);
        try
        {
            await db.Database.ExecuteSqlInterpolatedAsync(lockSql, ct);
            return transaction;
        }
        catch
        {
            await transaction.DisposeAsync();
            throw;
        }
    }
}
