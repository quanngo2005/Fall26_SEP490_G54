using G54.BLL.Common.Constants;
using G54.BLL.Common.Exceptions;
using G54.DAL.Entities;

namespace G54.BLL.Services;

/// <summary>A work with what decides its tab, its group and its board column (WORK_CONTRACT §3.1a).</summary>
internal sealed class WorkListRow
{
    public required Work Work { get; init; }

    public DateOnly? Deadline { get; init; }

    /// <summary>The assignee must correct something: the result was returned, or Core answered that a code is wrong.</summary>
    public bool NeedsFix { get; init; }

    public DateTimeOffset? SubmittedAt { get; init; }
}

/// <summary>The single definition of the tabs, groups and columns, shared by the rows, the filters and the counts.</summary>
internal static class WorkListView
{
    public const string TabAction = "ACTION";
    public const string TabWaiting = "WAITING";
    public const string TabSubmitted = "SUBMITTED";
    public const string Closed = "CLOSED";

    public const string ColumnNew = "NEW";
    public const string ColumnDoing = "DOING";
    public const string ColumnReview = "REVIEW";

    public const string GroupFix = "FIX";
    public const string Late = "LATE";
    public const string Today = "TODAY";
    public const string GroupNext = "NEXT";
    public const string GroupWon = "WON";
    public const string GroupLost = "LOST";

    public const string DueWeek = "WEEK";
    public const string DueMonth = "MONTH";

    public const string SourceCampaign = "CAMPAIGN";
    public const string SourceOther = "OTHER";

    public const string StageAgreed = "AGREED";
    public const string StageSettled = "SETTLED";

    public const string SortUrgency = "URGENCY";

    /// <summary>The reasons the employee can correct alone; every other one waits for a manager or for the Core file.</summary>
    public static readonly string[] FixableReasons = ["PRODUCT_MISMATCH", "CUSTOMER_MISMATCH"];

    private static readonly WorkStatus[] NotStarted = [WorkStatus.New, WorkStatus.HandedOver];

    /// <summary>Null when the filter is not used.</summary>
    /// <exception cref="ValidationException">The value is not one of <paramref name="allowed"/>.</exception>
    public static string? Parse(string? value, string name, params string[] allowed)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return null;
        }

        var parsed = value.Trim().ToUpperInvariant();
        return allowed.Contains(parsed) ? parsed : throw new ValidationException($"{name} phải là một trong: {string.Join(", ", allowed)}.");
    }

    public static IQueryable<WorkListRow> Classify(this IQueryable<Work> works, IQueryable<WorkTransaction> transactions) => works
        .WithDeadline()
        .Select(w => new WorkListRow
        {
            Work = w.Work,
            Deadline = w.Deadline,
            NeedsFix = WorkStatusGroups.Open.Contains(w.Work.Status)
                && (w.Work.Status == WorkStatus.Rejected
                    || w.Work.ResultSubmissions.Any(s => s.Status == SubmissionStatus.UnderReview
                        && !w.Work.ResultSubmissions.Any(later => later.SubmissionNo > s.SubmissionNo && later.Status != SubmissionStatus.Withdrawn))
                    || transactions.Any(t => t.WorkId == w.Work.Id && t.Status == WorkTransactionStatus.NotMatched && FixableReasons.Contains(t.Reason))),
            SubmittedAt = w.Work.ResultSubmissions.Max(s => (DateTimeOffset?)s.SubmittedAt),
        });

    public static IQueryable<WorkListRow> InTab(this IQueryable<WorkListRow> rows, string? tab) => tab switch
    {
        TabAction => rows.Where(r => WorkStatusGroups.Open.Contains(r.Work.Status) && (r.NeedsFix || r.Work.Status != WorkStatus.Submitted)),
        TabWaiting => rows.InColumn(ColumnReview),
        Closed => rows.InColumn(Closed),
        _ => rows,
    };

    public static IQueryable<WorkListRow> InColumn(this IQueryable<WorkListRow> rows, string? column) => column switch
    {
        ColumnNew => rows.Where(r => !r.NeedsFix && NotStarted.Contains(r.Work.Status)),
        ColumnDoing => rows.Where(r => r.NeedsFix || r.Work.Status == WorkStatus.InProgress || r.Work.Status == WorkStatus.Overdue),
        ColumnReview => rows.Where(r => !r.NeedsFix && r.Work.Status == WorkStatus.Submitted),
        Closed => rows.Where(r => !WorkStatusGroups.Open.Contains(r.Work.Status)),
        _ => rows,
    };

    /// <summary>Ended works have no deadline left to meet, so they always stay.</summary>
    public static IQueryable<WorkListRow> DueIn(this IQueryable<WorkListRow> rows, string? due, DateOnly today)
    {
        var (from, to) = due switch
        {
            Late => (DateOnly.MinValue, today.AddDays(-1)),
            Today => (today, today),
            DueWeek => (today, today.AddDays(7)),
            _ => (new DateOnly(today.Year, today.Month, 1), new DateOnly(today.Year, today.Month, 1).AddMonths(1).AddDays(-1)),
        };
        return due is null ? rows : rows.Where(r => !WorkStatusGroups.Open.Contains(r.Work.Status)
            || (r.Deadline >= from && r.Deadline <= to && (due != Late || r.NeedsFix || r.Work.Status != WorkStatus.Submitted)));
    }

    public static IOrderedQueryable<WorkListRow> Order(this IQueryable<WorkListRow> rows, string? tab, string? column, string? sort, DateOnly today)
    {
        if (tab == Closed || column == Closed)
        {
            return rows
                .OrderBy(r => r.Work.Outcome == WorkOutcome.Success || (r.Work.Outcome == null && r.Work.Status != WorkStatus.Cancelled) ? 0 : 1)
                .ThenByDescending(r => r.Work.CompletedAt ?? r.Work.UpdatedAt);
        }

        if (tab == TabSubmitted)
        {
            return rows.OrderByDescending(r => r.SubmittedAt);
        }

        if (tab == TabWaiting || column == ColumnReview)
        {
            return rows.OrderBy(r => r.SubmittedAt);
        }

        if (tab == TabAction)
        {
            return rows
                .OrderBy(r => r.NeedsFix ? 0 : r.Deadline < today ? 1 : r.Deadline == today ? 2 : 3)
                .ThenBy(r => r.Deadline ?? DateOnly.MaxValue);
        }

        if (column is not null)
        {
            return rows.OrderBy(r => r.Deadline ?? DateOnly.MaxValue);
        }

        return sort == SortUrgency
            ? rows
                .OrderBy(r => !WorkStatusGroups.Open.Contains(r.Work.Status) ? 4
                    : r.Work.Status == WorkStatus.Submitted ? 1
                    : r.Deadline < today ? 0
                    : r.NeedsFix ? 2 : 3)
                .ThenBy(r => r.Deadline ?? DateOnly.MaxValue)
            : rows.OrderByDescending(r => r.Work.UpdatedAt);
    }

    public static string GroupOf(WorkStatus status, string? outcome, bool needsFix, DateOnly? deadline, DateOnly today) =>
        !WorkStatusGroups.Open.Contains(status) ? IsWon(status, outcome) ? GroupWon : GroupLost
        : needsFix ? GroupFix
        : deadline < today ? Late
        : deadline == today ? Today
        : GroupNext;

    public static string ColumnOf(WorkStatus status, bool needsFix) =>
        !WorkStatusGroups.Open.Contains(status) ? Closed
        : needsFix ? ColumnDoing
        : status == WorkStatus.Submitted ? ColumnReview
        : NotStarted.Contains(status) ? ColumnNew
        : ColumnDoing;

    /// <summary>Works ended before outcomes were kept have none; only the cancelled ones were unsuccessful.</summary>
    private static bool IsWon(WorkStatus status, string? outcome) =>
        outcome == WorkOutcome.Success || (outcome is null && status != WorkStatus.Cancelled);
}
