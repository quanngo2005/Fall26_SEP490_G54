using System.Text.Json.Serialization;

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
/// `EvaluatedKpiCount` counts the month KPIs with an AT_RISK / SLOW / ON_TRACK / MET status (the risk card's
/// denominator); `PriorityKpiIds` lists the AT_RISK and SLOW KPIs in priority order.
/// </summary>
public sealed record SalesOverviewDto(
    decimal? BusinessRate, bool IsPartial, decimal? ExpectedRate, int KpiCount, int AtRiskKpiCount, int SlowKpiCount,
    int OverdueWorkCount, int DueTodayWorkCount, int ActionRequiredCount, int WaitingCount,
    IReadOnlyList<SalesRatePartDto> BusinessRateParts, int EvaluatedKpiCount, int NoDataKpiCount,
    int NoTargetKpiCount, IReadOnlyList<Guid> PriorityKpiIds);

/// <summary>One KPI line of the business-rate breakdown ("Cách tính"); `ExcludedReason` is null when it is counted.</summary>
public sealed record SalesRatePartDto(
    Guid KpiId, string Name, decimal? WeightShare, decimal? AchievementRate, string? ExcludedReason);

public sealed record SalesScopeDto(
    string Scope, DateOnly StartDate, DateOnly EndDate, int TotalWorkingDays, int ElapsedWorkingDays,
    int RemainingWorkingDays, decimal? ExpectedRate, IReadOnlyList<SalesKpiDto> Kpis);

public sealed record SalesKpiDto(
    Guid KpiId, string Code, string Name, string Unit, string AggregationType, string Source, decimal? Weight,
    decimal Target, decimal? Actual, decimal? AchievementRate, decimal? Gap, decimal? RequiredDailyPace,
    decimal? SampleCount, string Direction, string Status, bool IsPartial, IReadOnlyList<int>? RatingDistribution,
    int PendingCount, decimal? PendingValue, int ReturnedCount, decimal? ReturnedValue);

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
