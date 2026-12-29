using G54.BLL.Common.Validation;
using G54.BLL.Dtos.Dashboard;
using G54.BLL.Dtos.Verification;
using G54.DAL;
using G54.DAL.Entities;
using Microsoft.EntityFrameworkCore;

namespace G54.BLL.Services;

internal sealed record SalesOutstanding(SalesResultDto Result, SalesMappedKpi[] Kpis);

internal sealed record SalesMappedKpi(Guid Id, string Name);

/// <summary>Results that are not in the Actual yet, shared by the sales dashboard and the unit dashboards.</summary>
internal static class SalesResultReader
{
    /// <summary>
    /// The latest non-draft result per work of the given people, sent within the dates and still in review, not matched or
    /// returned. A result counts only for the person who holds the work, so a unit is the sum of its people.
    /// </summary>
    public static async Task<SalesOutstanding[]> LoadAsync(
        AppDbContext db, IReadOnlyCollection<Guid> employeeIds, DateOnly start, DateOnly end, Guid? kpiId, CancellationToken ct)
    {
        var (from, until) = ResultSubmissionPeriodScope.Bounds(start, end);
        var mine = db.ResultSubmissions.AsNoTracking()
            .Where(s => employeeIds.Contains(s.SubmitterEmployeeId) && s.Status != SubmissionStatus.Draft);
        var query = mine.Where(s => s.Work.AssigneeEmployeeId == s.SubmitterEmployeeId
            && s.SubmittedAt >= from && s.SubmittedAt < until
            && !mine.Any(newer => newer.WorkId == s.WorkId && newer.SubmitterEmployeeId == s.SubmitterEmployeeId
                && newer.SubmissionNo > s.SubmissionNo)
            && db.WorkTypeKpis.Any(k => k.WorkTypeId == s.Work.WorkTypeId && (kpiId == null || k.KpiDefinitionId == kpiId)));
        var rows = await query.OrderByDescending(s => s.SubmittedAt).ThenBy(s => s.Id)
            .Select(s => new
            {
                s.Id,
                s.Status,
                s.WorkId,
                s.Work.WorkTypeId,
                s.Work.Code,
                s.Work.CustomerCif,
                s.Work.TargetValue,
                Total = db.WorkTransactions.Count(t => t.WorkId == s.WorkId && t.Reason != WorkTransactionReason.EnteredByMistake),
                Matched = db.WorkTransactions.Count(t => t.WorkId == s.WorkId && t.Status == WorkTransactionStatus.Matched),
                NotMatched = db.WorkTransactions.Count(t => t.WorkId == s.WorkId && t.Status == WorkTransactionStatus.NotMatched
                && t.Reason != WorkTransactionReason.EnteredByMistake),
                MismatchReason = db.WorkTransactions
                    .Where(t => t.WorkId == s.WorkId && t.Status == WorkTransactionStatus.NotMatched
                        && t.Reason != WorkTransactionReason.EnteredByMistake)
                    .OrderBy(t => t.CreatedAt).ThenBy(t => t.TransactionCode).Select(t => t.Reason).FirstOrDefault(),
                Verification = s.Verifications.OrderByDescending(v => v.RoundNo).ThenByDescending(v => v.VerifiedAt)
                    .ThenBy(v => v.Id).Select(v => new { v.Decision, v.Comment }).FirstOrDefault(),
            }).ToListAsync(ct);

        var workTypeIds = rows.Select(r => r.WorkTypeId!.Value).Distinct().ToArray();
        var mappings = (await db.WorkTypeKpis.AsNoTracking()
            .Where(k => workTypeIds.Contains(k.WorkTypeId) && (kpiId == null || k.KpiDefinitionId == kpiId))
            .OrderBy(k => k.KpiDefinition.Code).ThenBy(k => k.KpiDefinitionId)
            .Select(k => new { k.WorkTypeId, k.KpiDefinitionId, k.KpiDefinition.Name }).ToListAsync(ct))
            .ToLookup(k => k.WorkTypeId);

        var result = new List<SalesOutstanding>();
        foreach (var row in rows)
        {
            var match = MySubmissionService.MatchStatusOf(row.Total, row.Matched, row.NotMatched);
            var decision = row.Verification?.Decision;
            var (state, reason) = (decision, match, row.Status) switch
            {
                (VerificationDecision.Rejected or VerificationDecision.NeedMoreInfo, _, _) =>
                    ("REWORK", row.Verification!.Comment),
                (_, VerificationMatchStatus.NotMatched, _) => ("NOT_MATCHED", row.MismatchReason),
                (_, VerificationMatchStatus.InReview, _) => ("IN_REVIEW", null),
                (null or VerificationDecision.Pending, _, SubmissionStatus.Submitted or SubmissionStatus.UnderReview) =>
                    ("IN_REVIEW", null),
                _ => (null, null),
            };
            var kpis = mappings[row.WorkTypeId!.Value].DistinctBy(k => k.KpiDefinitionId)
                .Select(k => new SalesMappedKpi(k.KpiDefinitionId, k.Name)).ToArray();
            if (state is not null && kpis.Length > 0)
            {
                result.Add(new SalesOutstanding(new SalesResultDto(row.Id, row.WorkId, row.Code, row.CustomerCif,
                    row.TargetValue, state, reason), kpis));
            }
        }

        return result.ToArray();
    }
}
