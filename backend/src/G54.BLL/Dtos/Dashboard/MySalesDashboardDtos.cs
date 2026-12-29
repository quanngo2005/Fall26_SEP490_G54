using System.Text.Json.Serialization;
using G54.BLL.Dtos.Evaluation;

namespace G54.BLL.Dtos.Dashboard;

public sealed record MySalesDashboardDto(
    SalesEmployeeDto Employee,
    SalesPeriodDto Period,
    DateOnly SystemDate,
    DateOnly? DataDate,
    DateOnly? QualityDate,
    SalesOverviewDto Overview,
    IReadOnlyList<SalesScopeDto> Scopes,
    IReadOnlyList<SalesWorkDto> TodayWorks,
    IReadOnlyList<SalesActionDto> ActionItems,
    SalesWaitingDto Waiting,
    IReadOnlyList<SalesTrendDto> Trend);

public sealed record SalesEmployeeDto(string FullName, string DepartmentName, string? BranchName);

/// <summary>`IsClosed`: a LOCKED or CLOSED period contains the month (the `PeriodLockGuard` rule), so its data is final.</summary>
public sealed record SalesPeriodDto(Guid Id, string Code, string Name, DateOnly StartDate, DateOnly EndDate, bool IsClosed);

/// <summary>
/// `EvaluatedKpiCount` counts the month KPIs with an AT_RISK / SLOW / ON_TRACK / MET status, or MET / NOT_MET once the month
/// is over (the risk card's denominator); `AtRiskKpiCount` is its numerator, the NOT_MET KPIs once the month is over.
/// `PriorityKpiIds` lists the KPIs that need attention in priority order.
/// </summary>
public sealed record SalesOverviewDto(
    decimal? BusinessRate, bool IsPartial, decimal? ExpectedRate, int KpiCount, int AtRiskKpiCount, int SlowKpiCount,
    int OverdueWorkCount, int DueTodayWorkCount, int ActionRequiredCount, int WaitingCount,
    IReadOnlyList<SalesRatePartDto> BusinessRateParts, int EvaluatedKpiCount, int NoDataKpiCount,
    int NoTargetKpiCount, IReadOnlyList<Guid> PriorityKpiIds)
{
    /// <summary>`BusinessRate` up to the last closed day, the only figure that may be compared with `ExpectedRate`.</summary>
    public decimal? ClosedBusinessRate { get; init; }

    public int UnclassifiedKpiCount { get; init; }

    public bool IsPeriodEnded { get; init; }

    /// <summary>On-time figures of the period (WORK_LIFECYCLE_CONTRACT §8).</summary>
    public EvaluationSlaSummaryDto? SlaSummary { get; init; }
}

/// <summary>One KPI line of the business-rate breakdown ("Cách tính"); `ExcludedReason` is null when it is counted.</summary>
public sealed record SalesRatePartDto(
    Guid KpiId, string Name, decimal? WeightShare, decimal? AchievementRate, string? ExcludedReason);

/// <summary>`ElapsedWorkingDays` counts closed days only; today belongs to `RemainingWorkingDays`. `ClosedThrough` is the last closed day.</summary>
public sealed record SalesScopeDto(
    string Scope, DateOnly StartDate, DateOnly EndDate, int TotalWorkingDays, int ElapsedWorkingDays,
    int RemainingWorkingDays, decimal? ExpectedRate, IReadOnlyList<SalesKpiDto> Kpis)
{
    public DateOnly? ClosedThrough { get; init; }
}

/// <summary>
/// `Actual`, `AchievementRate` and `Gap` are the latest total, today included. Everything about pace (`Status`, `ClosedActual`,
/// `Expected`, `AdherenceRate`, `PaceGap`, `RequiredDailyPace`, `Forecast`) is taken at the last closed day.
/// </summary>
public sealed record SalesKpiDto(
    Guid KpiId, string Code, string Name, string Unit, string AggregationType, string Source, decimal? Weight,
    decimal Target, decimal? Actual, decimal? AchievementRate, decimal? Gap, decimal? RequiredDailyPace,
    decimal? SampleCount, string Direction, string Status, bool IsPartial, IReadOnlyList<int>? RatingDistribution,
    int PendingCount, decimal? PendingValue, int ReturnedCount, decimal? ReturnedValue)
{
    public decimal? ClosedActual { get; init; }

    public decimal? Expected { get; init; }

    public decimal? AdherenceRate { get; init; }

    /// <summary>`ClosedActual` minus `Expected`; negative means behind the plan.</summary>
    public decimal? PaceGap { get; init; }

    /// <summary>Why the status is UNCLASSIFIED (<see cref="G54.BLL.Common.KpiRiskReason"/>).</summary>
    public string? StatusReason { get; init; }

    /// <summary>
    /// Day the imported source is confirmed complete through; null when nobody confirmed it or the KPI has no import. With
    /// `StatusReason` SOURCE_LATE the pace fields are taken on this day.
    /// </summary>
    public DateOnly? SourceCompleteThrough { get; init; }

    public bool IsLowSample { get; init; }

    public decimal? CurrentDailyPace { get; init; }

    public decimal? PaceIncreaseRate { get; init; }

    /// <summary>MONTH scope only.</summary>
    public SalesForecastDto? Forecast { get; init; }

    /// <summary>MONTH scope, KPIs of `PriorityKpiIds` only; null when `PriorityMissing` names a missing part.</summary>
    public decimal? PriorityScore { get; init; }

    public IReadOnlyList<string> PriorityMissing { get; init; } = [];
}

/// <summary>`Reason` is set, and the values are null, when there is no forecast (<see cref="G54.BLL.Common.KpiForecastReason"/>).</summary>
public sealed record SalesForecastDto(decimal? Value, decimal? Rate, decimal? Shortfall, bool IsHigh, string? Reason);

public sealed record SalesWorkDto(
    Guid WorkId, string Code, string Title, string? CustomerCif, string? CustomerName, Guid? KpiId,
    string? KpiName, decimal? TargetValue, DateOnly PlannedEndDate, string Timing);

public sealed record SalesActionDto(
    string Type, Guid? SubmissionId, Guid? WorkId, string? WorkCode, string? KpiName, string? CustomerCif,
    string? Reason, DateOnly? DueDate,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] int? Year = null);

public sealed record SalesWaitingDto(int InReviewCount, int OpenAppealCount);

public sealed record SalesTrendDto(
    Guid PeriodId, string Code, DateOnly StartDate, decimal? BusinessRate, bool IsCurrent, bool IsClosed);

public sealed record MySalesExportDto(byte[] Content, string FileName);

public sealed record MySalesKpiDetailDto(
    Guid KpiId, int OpenWorkCount, IReadOnlyList<SalesResultDto> Results, IReadOnlyList<SalesFeedbackDto> Feedback);

public sealed record SalesResultDto(
    Guid SubmissionId, Guid WorkId, string WorkCode, string? CustomerCif, decimal? Value, string State, string? Reason);

public sealed record SalesFeedbackDto(DateOnly RatingDate, decimal Score, string TransactionCode, string Comment);
