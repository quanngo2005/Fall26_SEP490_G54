using G54.DAL.Entities;

namespace G54.BLL.Common;

/// <summary>
/// Who changed departments during the year has a target of the same KPI and period under each of them: the old one for the
/// months worked there, the new one for the later months. A KPI that is shared out is both together; of an average or a
/// ratio the level given last counts, the one of the new department.
/// </summary>
internal static class EmployeeTargetRows
{
    /// <summary>One row per owner, KPI and period with the whole target. The rows must be untracked, ACTIVE and with their KPI.</summary>
    public static List<TargetAssignment> Together(IEnumerable<TargetAssignment> rows) => rows
        .GroupBy(t => (t.EmployeeId, t.DepartmentId, t.KpiDefinitionId, t.EvaluationPeriodId))
        .Select(g =>
        {
            var parts = g.ToList();
            if (parts.Count == 1)
            {
                return parts[0];
            }

            var type = parts[0].KpiDefinition.AggregationType;
            var main = type.IsSplit() ? parts.MaxBy(t => t.TargetValue)! : parts.MaxBy(t => t.CreatedAt)!;
            main.TargetValue = TargetOf(type, parts, t => t.TargetValue, t => t.CreatedAt);
            return main;
        })
        .ToList();

    /// <summary>The target the parts of one person, KPI and period make.</summary>
    public static decimal TargetOf<T>(
        KpiAggregationType type, IEnumerable<T> parts, Func<T, decimal> value, Func<T, DateTimeOffset> givenAt) =>
        type.IsSplit() ? parts.Sum(value) : value(parts.MaxBy(givenAt)!);
}
