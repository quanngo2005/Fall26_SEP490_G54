using G54.DAL.Entities;

namespace G54.BLL.Common;

/// <summary>The versions of a target inside its period, for the expected value after a mid-period change (P6X-07).</summary>
public static class TargetVersionChain
{
    /// <summary>
    /// <paramref name="current"/> and the versions it replaced, oldest first. Only the PreviousVersionId links count: another
    /// superseded row of the same KPI says nothing about the plan that was in force.
    /// </summary>
    public static IReadOnlyList<KpiTargetVersion> Of(TargetAssignment current, IReadOnlyDictionary<Guid, TargetAssignment> superseded)
    {
        var versions = new List<KpiTargetVersion>();
        var seen = new HashSet<Guid>();
        for (var version = current; version is not null && seen.Add(version.Id)
            && version.EvaluationPeriodId == current.EvaluationPeriodId && version.KpiDefinitionId == current.KpiDefinitionId;
            version = version.PreviousVersionId is Guid id ? superseded.GetValueOrDefault(id) : null)
        {
            versions.Insert(0, new KpiTargetVersion(version.EffectiveFrom, version.TargetValue));
        }

        return versions;
    }
}
