using G54.BLL.Common.Constants;
using G54.BLL.Dtos.WorkTransaction;
using G54.DAL.Entities;
using Microsoft.EntityFrameworkCore;

namespace G54.BLL.Services;

/// <summary>Derives <c>kpi.status</c> of a work from its transaction codes (docs/api/WORK_LIFECYCLE_CONTRACT.md §2).</summary>
internal static class WorkKpiStatus
{
    public const string NotApplicable = "NOT_APPLICABLE";
    public const string NeedsReview = "NEEDS_REVIEW";
    public const string Confirmed = "CONFIRMED";
    public const string Partial = "PARTIAL";
    public const string WaitingCore = "WAITING_CORE";

    /// <summary>One entry for each of <paramref name="workIds"/>, read with two queries.</summary>
    public static async Task<Dictionary<Guid, WorkKpiStatusDto>> LoadAsync(
        IQueryable<Work> works, IQueryable<WorkTransaction> transactions, IReadOnlyCollection<Guid> workIds, CancellationToken ct)
    {
        var fedByCore = (await works
            .Where(w => workIds.Contains(w.Id)
                && w.WorkType!.WorkTypeKpis.Any(k => k.KpiDefinition.DataSource == KpiDataSource.Transaction))
            .Select(w => w.Id)
            .ToListAsync(ct)).ToHashSet();
        var codes = (await transactions
                .Where(t => workIds.Contains(t.WorkId) && t.Reason != WorkTransactionReason.EnteredByMistake)
                .Select(t => new { t.WorkId, Code = new Code(t.Status, t.Reason, t.UpdatedAt) })
                .ToListAsync(ct))
            .ToLookup(t => t.WorkId, t => t.Code);
        return workIds.Distinct().ToDictionary(id => id, id => Of(fedByCore.Contains(id), codes[id].ToList()));
    }

    private static WorkKpiStatusDto Of(bool fedByCore, List<Code> codes)
    {
        var matched = codes.Count(c => c.Status == WorkTransactionStatus.Matched);
        WorkKpiStatusDto Result(string status, string? reason = null) => new(status, matched, codes.Count, reason);

        if (!fedByCore)
        {
            return Result(NotApplicable);
        }

        var review = codes
            .Where(c => c.Status == WorkTransactionStatus.NotMatched
                ? c.Reason != WorkTransactionService.ReasonNoImportTimeout
                : c.Status == WorkTransactionStatus.InReview && c.Reason is ErrorCodes.PeriodLocked or ErrorCodes.MonthHardLocked
                    or TransactionReviewReason.FinalEvaluation or TransactionReviewReason.WorkClosed)
            .MaxBy(c => c.UpdatedAt);
        if (review is not null)
        {
            return Result(NeedsReview, review.Reason);
        }

        if (matched > 0)
        {
            return Result(matched == codes.Count ? Confirmed : Partial);
        }

        return Result(WaitingCore, codes.Any(c => c.Status == WorkTransactionStatus.NotMatched) ? WorkTransactionService.ReasonNoImportTimeout : null);
    }

    private sealed record Code(string Status, string? Reason, DateTimeOffset UpdatedAt);
}
