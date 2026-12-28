using G54.DAL;
using Microsoft.EntityFrameworkCore.Storage;

namespace G54.BLL.Services;

internal static class WorkTypeTransaction
{
    public static Task<IDbContextTransaction?> LockAsync(AppDbContext db, Guid id, CancellationToken ct) =>
        RowLock.BeginAsync(db, $"SELECT 1 FROM work_type WHERE id = {id} FOR UPDATE", ct);
}
