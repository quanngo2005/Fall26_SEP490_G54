using G54.BLL.Common.Constants;
using G54.BLL.Common.Exceptions;
using G54.DAL.Entities;
using G54.DAL.Uow;
using Microsoft.EntityFrameworkCore;

namespace G54.BLL.Services;

/// <summary>
/// The rows below the branch-year rows of a year plan, by parent: department-years (ORG), quarters and months (PERIOD).
/// Shared by the year plan and the Excel import, so clearing a number or removing a KPI does the same in both.
/// </summary>
internal sealed class PlanTree
{
    private readonly List<TargetAssignment> rows;

    private PlanTree(IEnumerable<TargetAssignment> rows) => this.rows = rows.ToList();

    /// <summary>Department-year, quarter and month rows under the given branch-year rows, indexed for the plan.</summary>
    public static async Task<PlanTree> LoadAsync(
        IUnitOfWork uow, IReadOnlyCollection<TargetAssignment> branchYearRows, bool tracked, CancellationToken ct)
    {
        var rootIds = branchYearRows.Select(r => r.Id).ToList();
        var query = uow.TargetAssignments.Query(false);
        if (!tracked)
        {
            query = query.AsNoTracking();
        }

        var children = await query
            .Where(t => t.ParentAssignmentId != null && rootIds.Contains(t.ParentAssignmentId.Value)
                && t.Status != TargetAssignmentStatus.Superseded)
            .ToListAsync(ct);
        var deptYearIds = children.Where(c => c.SplitDimension == TargetSplitDimension.Org).Select(c => c.Id).ToList();
        var grandchildren = await query
            .Where(t => t.ParentAssignmentId != null && deptYearIds.Contains(t.ParentAssignmentId.Value)
                && t.SplitDimension == TargetSplitDimension.Period
                && t.Status != TargetAssignmentStatus.Superseded)
            .ToListAsync(ct);
        var quarterIds = children.Concat(grandchildren)
            .Where(c => c.SplitDimension == TargetSplitDimension.Period)
            .Select(c => c.Id)
            .ToList();
        var months = await query
            .Where(t => t.ParentAssignmentId != null && quarterIds.Contains(t.ParentAssignmentId.Value)
                && t.SplitDimension == TargetSplitDimension.Period
                && t.Status != TargetAssignmentStatus.Superseded)
            .ToListAsync(ct);
        return new PlanTree(children.Concat(grandchildren).Concat(months));
    }

    public TargetAssignment? QuarterOf(Guid parentId, Guid periodId) =>
        rows.FirstOrDefault(r => r.ParentAssignmentId == parentId && r.EvaluationPeriodId == periodId && r.SplitDimension == TargetSplitDimension.Period);

    public List<TargetAssignment> QuartersOf(Guid parentId) =>
        rows.Where(r => r.ParentAssignmentId == parentId && r.SplitDimension == TargetSplitDimension.Period).ToList();

    /// <summary>The month rows under a quarter row.</summary>
    public List<TargetAssignment> MonthsOf(Guid quarterRowId) =>
        rows.Where(r => r.ParentAssignmentId == quarterRowId && r.SplitDimension == TargetSplitDimension.Period).ToList();

    public TargetAssignment? MonthOf(Guid quarterRowId, Guid periodId) =>
        rows.FirstOrDefault(r => r.ParentAssignmentId == quarterRowId && r.EvaluationPeriodId == periodId && r.SplitDimension == TargetSplitDimension.Period);

    /// <summary>The given rows and every row below them that the tree holds.</summary>
    public List<TargetAssignment> WithDescendants(IEnumerable<TargetAssignment> top)
    {
        var result = top.ToList();
        for (var i = 0; i < result.Count; i++)
        {
            var id = result[i].Id;
            result.AddRange(rows.Where(r => r.ParentAssignmentId == id && !result.Contains(r)));
        }

        return result;
    }

    public TargetAssignment? DeptYearOf(Guid branchYearId, Guid departmentId) =>
        rows.FirstOrDefault(r => r.ParentAssignmentId == branchYearId && r.SplitDimension == TargetSplitDimension.Org && r.DepartmentId == departmentId);

    public List<TargetAssignment> DeptYearsOf(Guid branchYearId) =>
        rows.Where(r => r.ParentAssignmentId == branchYearId && r.SplitDimension == TargetSplitDimension.Org).ToList();

    /// <summary>A branch-year row with everything below it, to take the KPI out of the plan; refused once any of it is published.</summary>
    public List<TargetAssignment> DraftSubtreeOf(TargetAssignment branchYear, string kpiCode)
    {
        var subtree = WithDescendants([branchYear]);
        return subtree.All(r => r.Status == TargetAssignmentStatus.Draft)
            ? subtree
            : throw new ConflictException($"KPI {kpiCode} đã phát hành, không bỏ được.", ErrorCodes.TargetInvalidState);
    }

    /// <summary>Sets the branch number of a KPI, or clears it (null). A KPI that does not add up keeps it in every quarter.</summary>
    public void SetBranchYear(TargetAssignment row, KpiAggregationType aggregation, decimal? value, string source)
    {
        row.TargetValue = value ?? 0m;
        row.ValueSource = value is null ? TargetValueSources.Empty : source;
        if (aggregation != KpiAggregationType.Sum)
        {
            foreach (var quarter in QuartersOf(row.Id))
            {
                quarter.TargetValue = row.TargetValue;
            }
        }
    }

    /// <summary>Clears a department's number: it keeps the KPI, and its quarters and months are returned for deletion.</summary>
    public List<TargetAssignment> ClearDepartmentYear(TargetAssignment deptYear)
    {
        var below = WithDescendants(QuartersOf(deptYear.Id));
        below.ForEach(Forget);
        deptYear.TargetValue = 0m;
        deptYear.ValueSource = TargetValueSources.Empty;
        return below;
    }

    /// <summary>Deletes rows of the plan, children first: the parent FK is RESTRICT.</summary>
    public static async Task DeleteAsync(IUnitOfWork uow, IReadOnlyCollection<TargetAssignment> rows, CancellationToken ct)
    {
        uow.TargetAssignments.RemoveRange(rows.Where(r => r.SplitDimension == TargetSplitDimension.Period).ToList());
        await uow.SaveChangesAsync(ct);
        uow.TargetAssignments.RemoveRange(rows.Where(r => r.SplitDimension != TargetSplitDimension.Period).ToList());
        await uow.SaveChangesAsync(ct);
    }

    public void Remember(TargetAssignment row) => rows.Add(row);

    public void Forget(TargetAssignment row) => rows.Remove(row);
}
