using G54.BLL.Common.Constants;
using G54.BLL.Common.Extensions;
using G54.BLL.Dtos.Evaluation;
using G54.DAL;
using G54.DAL.Entities;
using Microsoft.EntityFrameworkCore;

namespace G54.BLL.Services;

/// <summary>The single on-time formula (docs/api/WORK_LIFECYCLE_CONTRACT.md §8), shared by evaluation, department, Sales and Excel.</summary>
internal static class WorkPunctuality
{
    private enum Standing
    {
        NotCounted,
        Legacy,
        Pending,
        OnTime,
        Late,
    }

    private sealed record ReturnRow(string? Reason, DateOnly? Deadline);

    private sealed record SubmissionRow(SubmissionStatus Status, DateTimeOffset SubmittedAt);

    private sealed record WorkRow(
        Guid EmployeeId,
        WorkStatus Status,
        DateOnly? PlannedEndDate,
        DateTimeOffset? CompletedAt,
        bool ExclusionConfirmed,
        ReturnRow? LastReturn,
        SubmissionRow? LastSubmission,
        DateTimeOffset? LastCodeAt)
    {
        /// <summary>The extra deadline when the customer asked for more, otherwise the original one.</summary>
        public DateOnly? Deadline =>
            LastReturn?.Reason == ResubmitReason.CustomerRequest && LastReturn.Deadline is { } extra ? extra : PlannedEndDate;
    }

    /// <summary>Counts the works of each employee whose evaluation deadline is in the period, from current data.</summary>
    public static async Task<Dictionary<Guid, EvaluationSlaSummaryDto>> LoadAsync(
        AppDbContext db,
        IReadOnlyCollection<Guid> employeeIds,
        EvaluationPeriod period,
        DateOnly today,
        CancellationToken cancellationToken)
    {
        var inProgress = await db.Works.AsNoTracking()
            .Where(w => employeeIds.Contains(w.AssigneeEmployeeId) && WorkStatusGroups.InExecution.Contains(w.Status))
            .GroupBy(w => w.AssigneeEmployeeId)
            .Select(g => new { EmployeeId = g.Key, Count = g.Count() })
            .ToDictionaryAsync(g => g.EmployeeId, g => g.Count, cancellationToken);

        var works = (await db.Works.AsNoTracking()
            .Where(w => employeeIds.Contains(w.AssigneeEmployeeId)
                && w.CreationSource != WorkCreationSource.Self
                && ((w.PlannedEndDate >= period.StartDate && w.PlannedEndDate <= period.EndDate)
                    || w.ResultSubmissions.Any(s => s.Verifications.Any(v =>
                        v.ResubmitDeadline >= period.StartDate && v.ResubmitDeadline <= period.EndDate))))
            .Select(w => new WorkRow(
                w.AssigneeEmployeeId,
                w.Status,
                w.PlannedEndDate,
                w.CompletedAt,
                w.ExclusionConfirmedAt != null,
                w.ResultSubmissions.SelectMany(s => s.Verifications)
                    .Where(v => v.Decision == VerificationDecision.NeedMoreInfo)
                    .OrderByDescending(v => v.VerifiedAt)
                    .Select(v => new ReturnRow(v.ReasonCategory, v.ResubmitDeadline))
                    .FirstOrDefault(),
                w.ResultSubmissions.Where(s => s.Status != SubmissionStatus.Withdrawn)
                    .OrderByDescending(s => s.SubmissionNo)
                    .Select(s => new SubmissionRow(s.Status, s.SubmittedAt))
                    .FirstOrDefault(),
                db.WorkTransactions.Where(t => t.WorkId == w.Id && t.Reason != WorkTransactionReason.EnteredByMistake)
                    .Max(t => (DateTimeOffset?)t.CreatedAt)))
            .ToListAsync(cancellationToken))
            .Where(w => w.Deadline >= period.StartDate && w.Deadline <= period.EndDate)
            .ToLookup(w => w.EmployeeId);

        return employeeIds.Distinct().ToDictionary(id => id, id =>
        {
            var rated = works[id].Select(w => (Work: w, Standing: Judge(w, today))).ToList();
            int Count(Standing standing) => rated.Count(r => r.Standing == standing);
            return new EvaluationSlaSummaryDto(
                Count(Standing.OnTime),
                Count(Standing.Late),
                inProgress.GetValueOrDefault(id),
                Rate(Count(Standing.OnTime), Count(Standing.Late)),
                rated.Count(r => r.Standing is Standing.OnTime or Standing.Late && WorkStatusGroups.Completed.Contains(r.Work.Status)),
                Count(Standing.Pending),
                Count(Standing.Legacy));
        });
    }

    /// <summary>One summary for a unit; the rate comes from the summed counts, not from an average of rates.</summary>
    public static EvaluationSlaSummaryDto Sum(IReadOnlyCollection<EvaluationSlaSummaryDto> parts)
    {
        var onTime = parts.Sum(p => p.OnTimeCompletedCount);
        var late = parts.Sum(p => p.OverdueCount);
        return new EvaluationSlaSummaryDto(
            onTime,
            late,
            parts.Sum(p => p.InProgressCount),
            Rate(onTime, late),
            parts.Sum(p => p.CompletedWithDeadlineCount),
            parts.Sum(p => p.PendingCount),
            parts.Sum(p => p.LegacyExcludedCount));
    }

    private static decimal? Rate(int onTime, int late) =>
        onTime + late == 0 ? null : Math.Round((decimal)onTime / (onTime + late) * 100m, 2, MidpointRounding.AwayFromZero);

    /// <summary>The groups of §8 in order; the first match wins. The deadline day itself still belongs to the employee.</summary>
    private static Standing Judge(WorkRow work, DateOnly today)
    {
        if (work.Deadline is not { } deadline || deadline >= today || (work.Status == WorkStatus.Cancelled && work.ExclusionConfirmed))
        {
            return Standing.NotCounted;
        }

        if (work.Status is WorkStatus.Done or WorkStatus.Verified or WorkStatus.Cancelled)
        {
            return work.CompletedAt is { } completedAt ? OnTimeIf(completedAt) : Standing.Legacy;
        }

        return IsWaiting(work, deadline) ? Standing.Pending : Standing.Late;

        Standing OnTimeIf(DateTimeOffset at) => BusinessDate(at) <= deadline ? Standing.OnTime : Standing.Late;
    }

    /// <summary>The employee has handed the result over and the decision is someone else's.</summary>
    private static bool IsWaiting(WorkRow work, DateOnly deadline) => work.LastSubmission switch
    {
        null => work.Status == WorkStatus.Submitted && work.LastCodeAt is { } codeAt && BusinessDate(codeAt) <= deadline,
        { Status: SubmissionStatus.Submitted } submission => work.LastReturn is null || BusinessDate(submission.SubmittedAt) <= deadline,
        { Status: SubmissionStatus.UnderReview } => work.LastReturn is null,
        _ => false,
    };

    private static DateOnly BusinessDate(DateTimeOffset at) =>
        DateOnly.FromDateTime(at.ToOffset(TimeProviderExtensions.BusinessUtcOffset).DateTime);
}
