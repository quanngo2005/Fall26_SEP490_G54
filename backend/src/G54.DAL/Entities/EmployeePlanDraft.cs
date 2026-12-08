namespace G54.DAL.Entities;

/// <summary>
/// A saved version of a department's employee plan (SCR-STRAT-05 DM screen). <see cref="Payload"/> is the split as
/// the department manager left it: employee year numbers, quarters and their sources per KPI.
/// </summary>
public sealed class EmployeePlanDraft : BaseEntity
{
    public Guid DepartmentId { get; set; }

    public int Year { get; set; }

    public string Name { get; set; } = null!;

    /// <summary>JSON object of the employee plan draft.</summary>
    public string Payload { get; set; } = "{}";

    public Department Department { get; set; } = null!;
}
