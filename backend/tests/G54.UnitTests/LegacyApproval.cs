using G54.BLL.Services;
using G54.DAL;
using G54.DAL.Entities;
using Microsoft.EntityFrameworkCore;

namespace G54.UnitTests;

/// <summary>
/// Before Work Phase 2 a manager's approval also credited the KPI, and databases still hold those rows. Adds that ledger
/// line to an approval, so tests of rework, import and reports keep covering them.
/// </summary>
internal static class LegacyApproval
{
    public static async Task CreditAsync(
        AppDbContext db, Guid submissionId, decimal value, DateOnly date, string? transactionCode = null, decimal? denominator = null)
    {
        var result = await db.VerifiedWorkResults.SingleAsync(r => r.Verification!.ResultSubmissionId == submissionId);
        var submission = await db.ResultSubmissions
            .Include(s => s.Work).ThenInclude(w => w.WorkType).ThenInclude(t => t!.WorkTypeKpis)
            .SingleAsync(s => s.Id == submissionId);
        var mapping = VerifiedResultRecorder.SelectInEffectMapping(submission.Work.WorkType, date)!;
        var target = await VerifiedResultRecorder.FindActiveTargetAsync(
            db, mapping.KpiDefinitionId, submission.SubmitterEmployeeId, date, CancellationToken.None);
        var now = DateTimeOffset.UtcNow;
        var progress = await VerifiedResultRecorder.AddToProgressAsync(db, target!, date, value, denominator, now, CancellationToken.None);
        db.WorkResultItems.Add(new WorkResultItem
        {
            Id = Guid.NewGuid(),
            VerifiedWorkResultId = result.Id,
            ActualProgressId = progress.Id,
            EmployeeId = submission.SubmitterEmployeeId,
            RawValue = value,
            MultiplierApplied = mapping.Multiplier,
            Value = value * mapping.Multiplier,
            Denominator = denominator,
            UpdatedAt = now,
        });
        if (transactionCode is not null)
        {
            db.TransactionEvents.Add(new TransactionEvent
            {
                Id = Guid.NewGuid(),
                TransactionCode = transactionCode,
                Amount = value,
                TransactionDate = date,
                EmployeeId = submission.SubmitterEmployeeId,
                VerifiedWorkResultId = result.Id,
                FirstChannel = TransactionChannel.Manual,
                CreatedAt = now,
            });
        }

        await db.SaveChangesAsync();
    }
}
