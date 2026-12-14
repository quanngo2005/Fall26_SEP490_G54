using G54.DAL.Entities;

namespace G54.BLL.Services;

/// <summary>Converts a KPI's real value (count, or VND) to points: points per unit size x work-type multiplier.</summary>
public static class PointMath
{
    public static decimal Effective(WorkTypeKpi mapping) =>
        Effective(mapping.KpiDefinition.PointsPerUnit, mapping.KpiDefinition.UnitSize, mapping.Multiplier);

    public static decimal Effective(KpiDefinition kpi, decimal multiplier = 1m) =>
        Effective(kpi.PointsPerUnit, kpi.UnitSize, multiplier);

    public static decimal Effective(decimal pointsPerUnit, decimal unitSize, decimal multiplier) =>
        pointsPerUnit * multiplier / unitSize;
}
