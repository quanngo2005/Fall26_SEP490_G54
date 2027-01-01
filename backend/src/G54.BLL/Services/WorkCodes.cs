using G54.BLL.Dtos.Work;
using G54.DAL;
using G54.DAL.Entities;
using Microsoft.EntityFrameworkCore;

namespace G54.BLL.Services;

/// <summary>The transaction codes of one work with what the Core file said about them.</summary>
internal static class WorkCodes
{
    private const string ProductMismatch = "PRODUCT_MISMATCH";

    public static async Task<List<WorkDetailTransactionDto>> LoadAsync(
        AppDbContext db, Guid workId, CancellationToken cancellationToken)
    {
        var rows = await db.WorkTransactions.AsNoTracking()
            .Where(t => t.WorkId == workId)
            .OrderBy(t => t.CreatedAt).ThenBy(t => t.TransactionCode)
            .Select(t => new
            {
                t.Id,
                t.TransactionCode,
                t.Status,
                t.Reason,
                Core = db.ImportedTransactions
                    .Where(i => i.Id == t.ImportedTransactionId)
                    .Select(i => new { i.TransactionDate, i.Amount })
                    .FirstOrDefault(),
                CoreWorkTypeName = t.Reason == ProductMismatch
                    ? db.ImportedTransactions
                        .Where(i => i.TransactionCode == t.TransactionCode)
                        .SelectMany(i => db.WorkTypes.Where(w => w.ProductCode == i.ProductCode))
                        .Select(w => w.Name)
                        .FirstOrDefault()
                    : null,
            })
            .ToListAsync(cancellationToken);
        return rows
            .Select(t => new WorkDetailTransactionDto(
                t.Id,
                t.TransactionCode,
                t.Status,
                t.Reason,
                t.Status == WorkTransactionStatus.Matched ? t.Core?.TransactionDate : null,
                t.Status == WorkTransactionStatus.Matched ? t.Core?.Amount : null,
                t.CoreWorkTypeName))
            .ToList();
    }
}
