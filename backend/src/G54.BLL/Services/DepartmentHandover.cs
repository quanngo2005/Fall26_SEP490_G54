using G54.DAL;
using G54.DAL.Entities;
using Microsoft.EntityFrameworkCore;

namespace G54.BLL.Services;

/// <summary>An employee HR moves to another department from a day on.</summary>
internal sealed record DepartmentMove(Guid EmployeeId, string EmployeeCode, string FullName, Guid From, Guid To, DateOnly On);

/// <summary>
/// The targets behind a department change: HR is not held up, the manager of the old department hands over the months from
/// that day on (docs/api/TARGET_ALLOCATION_CONTRACT.md, "Employee plan: transfer targets").
/// </summary>
internal static class DepartmentHandover
{
    /// <summary>The department that gives targets: a team counts for the department above it.</summary>
    public static Guid UnitOf(DepartmentHierarchy hierarchy, Guid departmentId)
    {
        var id = departmentId;
        while (hierarchy.Nodes.TryGetValue(id, out var node) && node is { Level: DepartmentLevelType.Team, ParentId: { } parent })
        {
            id = parent;
        }

        return id;
    }

    /// <summary>
    /// How many KPIs that are shared out each employee still has a sent target of in the open months from the day on, given by the
    /// department they leave (<paramref name="units"/>, by employee); what the new one gives stays with them.
    /// </summary>
    public static async Task<Dictionary<Guid, int>> KpisLeftAsync(
        AppDbContext db, DepartmentHierarchy hierarchy, Dictionary<Guid, Guid> units, DateOnly from, CancellationToken ct)
    {
        var employeeIds = units.Keys.ToList();
        var rows = await db.TargetAssignments.IgnoreQueryFilters().AsNoTracking()
            .Where(t => t.EmployeeId != null && employeeIds.Contains(t.EmployeeId.Value)
                && t.Status == TargetAssignmentStatus.Active
                && (t.KpiDefinition.AggregationType == KpiAggregationType.Sum || t.KpiDefinition.AggregationType == KpiAggregationType.Balance)
                && (t.EvaluationPeriod.PeriodType == PeriodType.Month || t.EvaluationPeriod.PeriodType == PeriodType.Quarter)
                && t.EvaluationPeriod.EndDate >= from)
            .Select(t => new
            {
                t.Id,
                t.ParentAssignmentId,
                Employee = t.EmployeeId!.Value,
                t.KpiDefinitionId,
                t.TargetValue,
                t.EvaluationPeriod.PeriodType,
                t.EvaluationPeriod.StartDate,
                t.EvaluationPeriod.Status,
                // month, quarter, year, then the department's row; a row of its own period hangs from the department's at once
                GivenBy = t.SplitDimension == TargetSplitDimension.Org ? t.ParentAssignment!.DepartmentId
                    : t.EvaluationPeriod.PeriodType == PeriodType.Month
                    ? t.ParentAssignment!.ParentAssignment!.ParentAssignment!.DepartmentId
                    : t.ParentAssignment!.ParentAssignment!.DepartmentId,
            })
            .ToListAsync(ct);
        // a quarter split into months counts by its months
        var split = rows.Where(r => r.PeriodType == PeriodType.Month).Select(r => r.ParentAssignmentId).ToHashSet();
        return rows
            .Where(r => r.GivenBy is { } department && UnitOf(hierarchy, department) == units[r.Employee])
            .Where(r => r.TargetValue > 0 && r.Status == PeriodStatus.Open && (r.PeriodType == PeriodType.Month ? r.StartDate >= from : !split.Contains(r.Id)))
            .GroupBy(r => r.Employee)
            .ToDictionary(g => g.Key, g => g.Select(r => r.KpiDefinitionId).Distinct().Count());
    }

    /// <summary>
    /// Tells the managers of both departments. The old one learns how many KPIs are left to hand over; a move between
    /// teams of one department changes nothing for its manager.
    /// </summary>
    public static async Task TellManagersAsync(AppDbContext db, INotifier notifier, IReadOnlyList<DepartmentMove> moves, CancellationToken ct)
    {
        var hierarchy = await DepartmentHierarchy.LoadAsync(db.Departments, ct);
        var drafts = new List<NotificationDraft>();
        foreach (var move in moves)
        {
            var (from, to) = (UnitOf(hierarchy, move.From), UnitOf(hierarchy, move.To));
            if (from == to)
            {
                continue;
            }

            var left = (await KpisLeftAsync(db, hierarchy, new() { [move.EmployeeId] = from }, move.On, ct)).GetValueOrDefault(move.EmployeeId);
            var who = $"{move.FullName} ({move.EmployeeCode})";
            foreach (var manager in (await NotificationRecipients.ActiveDepartmentManagersAsync(db, from, ct)).Where(id => id != move.EmployeeId))
            {
                drafts.Add(new NotificationDraft(
                    manager, NotificationType.TargetRevised, $"{move.FullName} sắp chuyển phòng",
                    $"{who} chuyển sang {hierarchy.Nodes[to].Name} từ {move.On:dd/MM/yyyy}."
                        + (left > 0 ? $" Còn {left} KPI phải chuyển chỉ tiêu cho nhân viên khác trong phòng." : string.Empty),
                    left > 0 ? NotificationSeverity.Important : NotificationSeverity.Normal, NotificationRelatedType.Target, from));
            }

            foreach (var manager in await NotificationRecipients.ActiveDepartmentManagersAsync(db, to, ct))
            {
                drafts.Add(new NotificationDraft(
                    manager, NotificationType.TargetRevised, $"{move.FullName} sắp chuyển đến phòng",
                    $"{who} chuyển đến từ {hierarchy.Nodes[from].Name}, làm việc ở phòng từ {move.On:dd/MM/yyyy}.",
                    NotificationSeverity.Normal, NotificationRelatedType.Target, to));
            }
        }

        await notifier.TryPublishAsync(drafts, ct);
    }
}
