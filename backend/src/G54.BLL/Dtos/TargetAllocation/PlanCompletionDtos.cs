namespace G54.BLL.Dtos.TargetAllocation;

/// <summary>
/// How far a published year plan is met (<c>GET /target-assignments/plan-completion</c>). Percentages are capped at
/// 100 per KPI, so a KPI far above its target does not hide one below. Met + Near + Low + NoData = KpiCount.
/// </summary>
public sealed record PlanCompletionDto(
    int Year,
    int KpiCount,
    int Met,
    int Near,
    int Low,
    int NoData,
    IReadOnlyList<PlanCompletionGroupDto> Groups,
    PlanCompletionTrendDto Trend);

/// <summary><c>Percent</c> is the mean of the KPIs with a result (null when none); <c>Lowest</c> is null once every one is met.</summary>
public sealed record PlanCompletionGroupDto(string Name, int KpiCount, decimal? Percent, PlanCompletionKpiDto? Lowest);

public sealed record PlanCompletionKpiDto(string Code, string Name, decimal Percent);

/// <summary>
/// Running total against the year target, in percent, averaged over the <c>KpiCount</c> KPIs that add up over the year
/// (SUM, higher is better). <c>Actual</c> has one item per month that has started; <c>Plan</c> the 4 quarter ends.
/// </summary>
public sealed record PlanCompletionTrendDto(int KpiCount, IReadOnlyList<decimal> Actual, IReadOnlyList<decimal> Plan);
