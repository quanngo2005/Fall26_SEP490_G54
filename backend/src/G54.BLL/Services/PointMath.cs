using G54.DAL.Entities;

namespace G54.BLL.Services;

/// <summary>Converts a KPI's real value (count, or VND) to points: points per unit x work-type multiplier.</summary>
public static class PointMath
{
    public const decimal VndPerPointUnit = 1_000_000m;

    public static decimal Effective(WorkTypeKpi mapping) =>
        Effective(mapping.KpiDefinition.PointsPerUnit, mapping.Multiplier, mapping.ValueSource);

    public static decimal Effective(decimal pointsPerUnit, decimal multiplier, string valueSource) =>
        pointsPerUnit * multiplier / (valueSource == KpiValueSource.Amount ? VndPerPointUnit : 1m);
}
