namespace G54.DAL.Entities;

/// <summary>
/// The department an employee belongs to over <c>[EffectiveFrom, EffectiveTo)</c> (KPI-CALC CP-D04 / AD-03). Rows of one
/// employee never overlap (GiST exclusion constraint); <c>EffectiveTo == null</c> is the still-open interval. A transfer
/// takes effect on the first day of the month after it was made, so a row may start in the future.
/// </summary>
public class EmployeeDepartmentHistory
{
    public Guid Id { get; set; }

    public Guid EmployeeId { get; set; }

    public Guid DepartmentId { get; set; }

    public DateOnly EffectiveFrom { get; set; }

    /// <summary>Exclusive end; null while the assignment is open.</summary>
    public DateOnly? EffectiveTo { get; set; }

    public DateTimeOffset CreatedAt { get; set; }

    public virtual Employee Employee { get; set; } = null!;

    public virtual Department Department { get; set; } = null!;
}
