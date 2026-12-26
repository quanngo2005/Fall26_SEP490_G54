using G54.DAL.Entities;

namespace G54.BLL.Common;

/// <summary>
/// Who changed departments during the year has a target of the same KPI and period under each of them: the old one for the
/// months worked there, the new one for the later months. Their target is both together. Only KPIs that add up are handed
/// over, so nothing else ever has two rows.
/// </summary>
internal static class EmployeeTargetRows
{
    /// <summary>One row per owner, KPI and period with the whole target. The rows must be untracked and ACTIVE.</summary>
    public static List<TargetAssignment> Together(IEnumerable<TargetAssignment> rows) => rows
        .GroupBy(t => (t.EmployeeId, t.DepartmentId, t.KpiDefinitionId, t.EvaluationPeriodId))
        .Select(g =>
        {
            var parts = g.ToList();
            var main = parts.MaxBy(t => t.TargetValue)!;
            main.TargetValue = parts.Sum(t => t.TargetValue);
            return main;
        })
        .ToList();
}
