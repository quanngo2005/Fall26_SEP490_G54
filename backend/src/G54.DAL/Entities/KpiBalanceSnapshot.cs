namespace G54.DAL.Entities;

/// <summary>
/// A confirmed BALANCE value of one employee and KPI at a business date (KPI-CALC CP-D05). Corrections never overwrite:
/// each correction is a new <see cref="Revision"/> with a <see cref="ChangeReason"/>, and the highest revision of a
/// date is the one in effect. Independent of target assignments, so a balance can be stored before any target exists.
/// </summary>
public class KpiBalanceSnapshot
{
    public Guid Id { get; set; }

    public Guid EmployeeId { get; set; }

    public Guid KpiDefinitionId { get; set; }

    public DateOnly BusinessDate { get; set; }

    /// <summary>1 for the first value of the date, then +1 per correction.</summary>
    public int Revision { get; set; }

    public decimal BalanceValue { get; set; }

    /// <summary>Where the value comes from (core banking file, batch code, ...).</summary>
    public string SourceReference { get; set; } = null!;

    /// <summary>Required from revision 2 on: why the previous revision was replaced.</summary>
    public string? ChangeReason { get; set; }

    public DateTimeOffset CreatedAt { get; set; }

    public Guid? CreatedByEmployeeId { get; set; }

    public virtual Employee Employee { get; set; } = null!;

    public virtual KpiDefinition KpiDefinition { get; set; } = null!;

    public virtual Employee? CreatedByEmployee { get; set; }
}
