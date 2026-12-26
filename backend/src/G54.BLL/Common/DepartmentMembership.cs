using G54.DAL.Entities;
using Microsoft.EntityFrameworkCore;

namespace G54.BLL.Common;

/// <summary>
/// One employee's stay in a department: when they came from another one (null when always there), and when they leave for
/// <paramref name="Next"/> (null when they stay).
/// </summary>
internal sealed record DepartmentStay(DateOnly? JoinedOn, DateOnly? LeavesOn, string? Next)
{
    public static readonly DepartmentStay Whole = new(null, null, null);

    public bool Covers(DateOnly day) => !(day < JoinedOn) && !(day >= LeavesOn);
}

/// <summary>Who belongs to a department (employee_department_history; without a row for the days asked, where they are now).</summary>
internal static class DepartmentMembership
{
    /// <summary>
    /// Everyone who works in one of the departments on some day of the plan year that is still ahead: from today on, or
    /// the whole of a coming year. So who moves away counts until that day, and who is scheduled to come already does.
    /// </summary>
    public static IQueryable<Employee> WorkingIn(
        this IQueryable<Employee> employees, IQueryable<EmployeeDepartmentHistory> history, List<Guid> departments, EvaluationPeriod year, DateOnly today)
    {
        var to = year.EndDate;
        var from = today > to ? to : today > year.StartDate ? today : year.StartDate;
        var stays = history.Where(h => h.EffectiveFrom <= to && (h.EffectiveTo == null || h.EffectiveTo > from));
        return employees.Where(e => stays.Any(h => h.EmployeeId == e.Id && departments.Contains(h.DepartmentId))
            || (departments.Contains(e.DepartmentId) && !stays.Any(h => h.EmployeeId == e.Id)));
    }

    /// <summary>The latest stay in one of the departments of everyone who changed departments, past or scheduled.</summary>
    public static async Task<Dictionary<Guid, DepartmentStay>> StaysAsync(
        IQueryable<EmployeeDepartmentHistory> history, List<Guid> employeeIds, List<Guid> departments, CancellationToken ct)
    {
        var rows = await history.AsNoTracking()
            .Where(h => employeeIds.Contains(h.EmployeeId))
            .OrderBy(h => h.EffectiveFrom)
            .Select(h => new { h.EmployeeId, h.DepartmentId, h.Department.Name, h.EffectiveFrom })
            .ToListAsync(ct);
        var stays = new Dictionary<Guid, DepartmentStay>();
        foreach (var group in rows.GroupBy(h => h.EmployeeId))
        {
            var moves = group.ToList();
            var last = moves.FindLastIndex(h => departments.Contains(h.DepartmentId));
            if (last < 0)
            {
                continue;
            }

            var before = moves.FindLastIndex(last, h => !departments.Contains(h.DepartmentId));
            var next = last + 1 < moves.Count ? moves[last + 1] : null;
            if (before >= 0 || next is not null)
            {
                stays[group.Key] = new DepartmentStay(before >= 0 ? moves[before + 1].EffectiveFrom : null, next?.EffectiveFrom, next?.Name);
            }
        }

        return stays;
    }
}
