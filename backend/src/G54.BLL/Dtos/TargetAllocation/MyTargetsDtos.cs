namespace G54.BLL.Dtos.TargetAllocation;

// =========================================================================
// Employee-facing "my-targets" DTOs (Target Allocation v3, docs/api/TARGET_ALLOCATION_CONTRACT.md "Employee side").
// =========================================================================

/// <summary>One KPI row of the employee's year view: year + 4 quarters, last year's target/actual, and a
/// marker when the value changed since the employee last confirmed (RECONFIRM, D10).</summary>
public sealed record MyTargetKpiRowDto(
    Guid KpiId,
    string KpiCode,
    string KpiName,
    string Unit,
    string AggregationType,
    decimal Year,
    decimal? Q1,
    decimal? Q2,
    decimal? Q3,
    decimal? Q4,
    decimal? PreviousYearTarget,
    decimal? PreviousYearActual,
    bool Changed,
    decimal? ChangedOldValue,
    decimal? ChangedNewValue,
    bool HasFeedback,
    /// <summary>D9 ceiling/floor warning band (SystemParameter `targetSuggestionCeilingPercent`, same value the
    /// suggestion engine uses) — informational only; nothing on the employee side is blocked or clamped by it.</summary>
    decimal CeilingWarningPercent = 30m)
{
    /// <summary>Last year's results by quarter, null where there were none.</summary>
    public IReadOnlyList<decimal?> PreviousYearQuarters { get; init; } = [];

    /// <summary>The manager replied to the latest feedback on this KPI.</summary>
    public bool FeedbackAnswered { get; init; }

    /// <summary>What the manager gave on top; null without a secondary target.</summary>
    public MyTargetSecondaryDto? Secondary { get; init; }
}

/// <summary>A secondary target: not part of the numbers above, results count for it once those are reached.</summary>
public sealed record MyTargetSecondaryDto(decimal Year, IReadOnlyList<decimal> Quarters);

public sealed record MyTargetsDto(
    int Year,
    Guid EmployeeId,
    string EmployeeName,
    Guid DepartmentId,
    string DepartmentName,
    string AckStatus,
    DateTimeOffset? ConfirmedAt,
    IReadOnlyList<MyTargetKpiRowDto> Kpis);

public sealed record ConfirmMyTargetsResultDto(
    int Year,
    string AckStatus,
    DateTimeOffset ConfirmedAt);

public sealed record SubmitTargetFeedbackRequest(
    Guid KpiId,
    string Reason,
    decimal? ProposedYear,
    decimal? ProposedQ1,
    decimal? ProposedQ2,
    decimal? ProposedQ3,
    decimal? ProposedQ4);

/// <summary>
/// One feedback of an employee on a KPI of the year: the numbers in effect now, the ones they propose (null where they
/// propose nothing; quarters 1-4) and what the manager replied.
/// </summary>
public sealed record TargetFeedbackDto(
    Guid Id,
    int Year,
    Guid KpiId,
    string KpiCode,
    string KpiName,
    string Unit,
    string AggregationType,
    Guid EmployeeId,
    string EmployeeCode,
    string EmployeeName,
    string? Reason,
    decimal? CurrentYear,
    IReadOnlyList<decimal?> CurrentQuarters,
    decimal? ProposedYear,
    IReadOnlyList<decimal?> ProposedQuarters,
    string? Reply,
    string? RepliedByName,
    DateTimeOffset? RepliedAt,
    DateTimeOffset CreatedAt);

public sealed record ReplyTargetFeedbackRequest(string Reply);

/// <summary>
/// `Achieved` is the latest total, null without data. `PaceStatus` (<see cref="G54.BLL.Common.KpiRiskStatus"/>),
/// `ExpectedPacePercent` and `AdherenceRate` are taken at the last closed working day, by the same rules as the dashboard.
/// </summary>
public sealed record MyTargetsProgressQuarterDto(
    decimal Target,
    decimal? Achieved,
    int InReviewCount,
    decimal? AchievedPercent,
    decimal? ExpectedPacePercent,
    string PaceStatus)
{
    public decimal? AdherenceRate { get; init; }

    /// <summary>Why the status is UNCLASSIFIED (<see cref="G54.BLL.Common.KpiRiskReason"/>).</summary>
    public string? StatusReason { get; init; }

    /// <summary>Day the imported source is confirmed complete through; null when nobody confirmed it or the KPI has no import.</summary>
    public DateOnly? SourceCompleteThrough { get; init; }

    public string? BalanceStatus { get; init; }
}

public sealed record MyTargetsProgressRowDto(
    Guid KpiId,
    string KpiCode,
    string KpiName,
    string Unit,
    MyTargetsProgressQuarterDto Progress);

public sealed record MyTargetsProgressDto(
    int Year,
    string Period,
    IReadOnlyList<MyTargetsProgressRowDto> Kpis);

// =========================================================================
// DM-facing views (W9/W11): feedback listing by department/employee, and the change-log history behind a
// RECONFIRM marker. Both reuse the structured TargetChangeLog (D10) / TargetAssignmentFeedback tables.
// =========================================================================

/// <summary>One <see cref="G54.DAL.Entities.TargetChangeLog"/> row, for the W11 drawer / E5 history.</summary>
public sealed record TargetChangeLogEntryDto(
    Guid Id,
    DateTimeOffset OccurredAt,
    string Action,
    int Tier,
    Guid KpiId,
    string KpiName,
    string Unit,
    string Period,
    decimal? OldValue,
    decimal? NewValue,
    string? Basis);

/// <summary>One reconciled (or still-pending) transaction behind the employee's own KPI result (E5). `Status` is
/// `AUTO_RECONCILED` (matched to an imported transaction), `NOT_MATCHED`, or `IN_REVIEW` (still pending).
/// `CifCode`/`ReferEmployeeCode`/`TransactionCode` are null when the contribution has no resolvable imported
/// transaction (e.g. a manually-entered actual).</summary>
public sealed record MyContributionDto(
    Guid Id,
    DateOnly TransactionDate,
    string? TransactionCode,
    string? CifCode,
    string? ReferEmployeeCode,
    decimal Amount,
    string Status);
