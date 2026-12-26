using G54.DAL;
using G54.DAL.Entities;
using Microsoft.EntityFrameworkCore;

namespace G54.BLL.Common;

/// <summary>Who belongs to the evaluation of a period (P5D-01), shared by every list that scores, ranks or approves.</summary>
internal static class EvaluationRoster
{
    /// <summary>
    /// Employees at work (one who handed in their notice still is), plus those who have left since but still worked on the last day of the period. An employee who left
    /// earlier is out, and so is one whose last working day was never recorded.
    /// </summary>
    public static IQueryable<Employee> InEvaluationOf(this IQueryable<Employee> employees, EvaluationPeriod period, AppDbContext db)
    {
        var end = period.EndDate;
        return employees.Where(e => (e.Status == EmployeeStatus.Active
                || e.Status == EmployeeStatus.PendingResignation
                || (e.Status == EmployeeStatus.Terminated
                    && db.EmployeeDepartmentHistories.Any(h => h.EmployeeId == e.Id && h.EffectiveFrom <= end && h.EffectiveTo > end)))
            // Review 5D group 4: one hired after the last day of the period is not in it (hire date, else the history).
            && (e.HireDate != null
                ? e.HireDate <= end
                : !db.EmployeeDepartmentHistories.Any(h => h.EmployeeId == e.Id)
                    || db.EmployeeDepartmentHistories.Any(h => h.EmployeeId == e.Id && h.EffectiveFrom <= end)));
    }

    /// <summary>
    /// Review 5D group 1: employees of the period's evaluation owned by one of <paramref name="departmentIds"/> (every
    /// department when null). The owner is the evaluation's department; an evaluation without one, or no evaluation yet,
    /// belongs to the department of the history on the last day of the period, else to the current department.
    /// </summary>
    public static IQueryable<Employee> OwnedIn(this IQueryable<Employee> employees, IReadOnlyCollection<Guid>? departmentIds,
        EvaluationPeriod period, AppDbContext db)
    {
        var inPeriod = employees.InEvaluationOf(period, db);
        return departmentIds is null
            ? inPeriod
            : inPeriod.WithOwner(period, db).Where(x => departmentIds.Contains(x.Owner)).Select(x => x.Item);
    }

    /// <summary>The owning department (see <see cref="OwnedIn"/>) of each employee of the period's evaluation.</summary>
    public static IQueryable<Guid> OwningDepartmentIds(this IQueryable<Employee> employees, EvaluationPeriod period, AppDbContext db) =>
        employees.InEvaluationOf(period, db).WithOwner(period, db).Select(x => x.Owner);

    /// <summary>The owning department (see <see cref="OwnedIn"/>) of each of <paramref name="employeeIds"/>, in one query.</summary>
    public static async Task<Dictionary<Guid, Guid>> OwnerMapAsync(AppDbContext db, IReadOnlyCollection<Guid> employeeIds,
        EvaluationPeriod period, CancellationToken ct) =>
        employeeIds.Count == 0
            ? []
            : await db.Employees.AsNoTracking()
                .Where(e => employeeIds.Contains(e.Id))
                .WithOwner(period, db)
                .ToDictionaryAsync(x => x.Item.Id, x => x.Owner, ct);

    /// <summary>The owning department (see <see cref="OwnedIn"/>) of one employee's evaluation in a period.</summary>
    public static Task<Guid> OwningDepartmentIdAsync(AppDbContext db, Guid employeeId, EvaluationPeriod period, CancellationToken ct) =>
        db.Employees.AsNoTracking().Where(e => e.Id == employeeId).WithOwner(period, db).Select(x => x.Owner).SingleAsync(ct);

    /// <summary>Evaluations of any period with their owning department, by the rule of <see cref="OwnedIn"/>.</summary>
    public static IQueryable<Owned<PerformanceEvaluation>> WithOwner(this IQueryable<PerformanceEvaluation> evaluations, AppDbContext db) =>
        evaluations.Select(pe => new Owned<PerformanceEvaluation>
        {
            Item = pe,
            Owner = pe.DepartmentId
                ?? db.EmployeeDepartmentHistories
                    .Where(h => h.EmployeeId == pe.EmployeeId && h.EffectiveFrom <= pe.EvaluationPeriod.EndDate
                        && (h.EffectiveTo == null || h.EffectiveTo > pe.EvaluationPeriod.EndDate))
                    .Select(h => (Guid?)h.DepartmentId)
                    .FirstOrDefault()
                ?? pe.Employee.DepartmentId,
        });

    private static IQueryable<Owned<Employee>> WithOwner(this IQueryable<Employee> employees, EvaluationPeriod period, AppDbContext db)
    {
        var periodId = period.Id;
        var end = period.EndDate;
        return employees.Select(e => new Owned<Employee>
        {
            Item = e,
            Owner = db.PerformanceEvaluations
                    .Where(pe => pe.EmployeeId == e.Id && pe.EvaluationPeriodId == periodId && pe.DepartmentId != null)
                    .Select(pe => pe.DepartmentId)
                    .FirstOrDefault()
                ?? db.EmployeeDepartmentHistories
                    .Where(h => h.EmployeeId == e.Id && h.EffectiveFrom <= end && (h.EffectiveTo == null || h.EffectiveTo > end))
                    .Select(h => (Guid?)h.DepartmentId)
                    .FirstOrDefault()
                ?? e.DepartmentId,
        });
    }

    internal sealed class Owned<T>
    {
        public required T Item { get; init; }
        public Guid Owner { get; init; }
    }
}
