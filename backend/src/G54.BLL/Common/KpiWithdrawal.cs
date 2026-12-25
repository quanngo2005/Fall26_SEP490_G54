using G54.DAL.Entities;

namespace G54.BLL.Common;

/// <summary>
/// In which periods a KPI taken out of the catalog still counts (P6Z-06A): up to its last period
/// (<see cref="KpiDefinition.EffectiveToPeriod"/>), so withdrawing a KPI never changes the scores and weights before that.
/// </summary>
public static class KpiWithdrawal
{
    /// <summary>Whether the KPI takes part in the scores and weights of a period; without a last period a withdrawn KPI never does.</summary>
    public static bool CountsIn(KpiDefinition kpi, DateOnly periodEnd) =>
        kpi.Status == KpiStatus.Active || (IsWithdrawn(kpi) && LastDay(kpi) >= periodEnd);

    /// <summary>Whether a dashboard judges the KPI; without a last period a withdrawn KPI keeps every finished period.</summary>
    public static bool IsJudgedIn(KpiDefinition kpi, DateOnly periodEnd, bool isEnded) =>
        !IsWithdrawn(kpi) || (LastDay(kpi) is DateOnly last ? periodEnd <= last : isEnded);

    private static bool IsWithdrawn(KpiDefinition kpi) => kpi.Status is KpiStatus.Inactive or KpiStatus.Archived;

    private static DateOnly? LastDay(KpiDefinition kpi) => kpi.EffectiveToPeriodId is null ? null
        : (kpi.EffectiveToPeriod ?? throw new InvalidOperationException($"The last period of KPI {kpi.Code} was not loaded.")).EndDate;
}
