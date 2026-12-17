namespace G54.DAL.Entities;

/// <summary>
/// A published version of a branch's year plan (BM). Version #1 is written when the plan is first published; later
/// versions come from mid-year changes. Its <see cref="Lines"/> are the branch and department targets of every
/// period (year, quarters, months) as they stood in that version. <c>target_assignment</c> always holds the version in
/// effect, so screens read the targets there and use this table for the version list and history.
/// </summary>
public sealed class TargetPlanVersion : BaseEntity
{
    public Guid BranchId { get; set; }

    public int Year { get; set; }

    /// <summary>1, 2, 3 … per branch and year.</summary>
    public int Number { get; set; }

    public string Name { get; set; } = null!;

    public string? Reason { get; set; }

    /// <summary>One of <see cref="TargetPlanVersionStatuses"/>.</summary>
    public string Status { get; set; } = TargetPlanVersionStatuses.Draft;

    public DateTimeOffset? AppliedAt { get; set; }

    public Guid? AppliedBy { get; set; }

    public Department Branch { get; set; } = null!;

    public ICollection<TargetPlanVersionLine> Lines { get; set; } = new List<TargetPlanVersionLine>();

    /// <summary>The departments that confirm a <see cref="TargetPlanVersionStatuses.PendingDm"/> version.</summary>
    public ICollection<TargetPlanVersionDepartment> Departments { get; set; } = new List<TargetPlanVersionDepartment>();

    /// <summary>The employees' new quarter targets the managers confirmed, written when the version is applied.</summary>
    public ICollection<TargetPlanVersionEmployeeLine> EmployeeLines { get; set; } = new List<TargetPlanVersionEmployeeLine>();
}

/// <summary>
/// A department whose employees hold targets and whose numbers a version changes: its manager re-splits the changed
/// quarters and confirms; the version is applied when every one of them confirmed.
/// </summary>
public sealed class TargetPlanVersionDepartment
{
    public Guid Id { get; set; } = Guid.NewGuid();

    public Guid VersionId { get; set; }

    public Guid DepartmentId { get; set; }

    /// <summary>One of <see cref="TargetPlanVersionDepartmentStatuses"/>.</summary>
    public string Status { get; set; } = TargetPlanVersionDepartmentStatuses.Waiting;

    public DateTimeOffset? ConfirmedAt { get; set; }

    public Guid? ConfirmedBy { get; set; }

    public TargetPlanVersion Version { get; set; } = null!;
}

/// <summary>A confirmed new target of an employee for a quarter of a <see cref="TargetPlanVersion"/>.</summary>
public sealed class TargetPlanVersionEmployeeLine
{
    public Guid Id { get; set; } = Guid.NewGuid();

    public Guid VersionId { get; set; }

    public Guid DepartmentId { get; set; }

    public Guid KpiDefinitionId { get; set; }

    public Guid EmployeeId { get; set; }

    public Guid EvaluationPeriodId { get; set; }

    public decimal TargetValue { get; set; }

    public TargetPlanVersion Version { get; set; } = null!;
}

public static class TargetPlanVersionDepartmentStatuses
{
    public const string Waiting = "WAITING";
    public const string Confirmed = "CONFIRMED";
}

/// <summary>One target of a <see cref="TargetPlanVersion"/>: a KPI, a department (null for the branch) and a period.</summary>
public sealed class TargetPlanVersionLine
{
    public Guid Id { get; set; } = Guid.NewGuid();

    public Guid VersionId { get; set; }

    public Guid KpiDefinitionId { get; set; }

    public Guid? DepartmentId { get; set; }

    public Guid EvaluationPeriodId { get; set; }

    public decimal TargetValue { get; set; }

    public TargetPlanVersion Version { get; set; } = null!;
}

public static class TargetPlanVersionStatuses
{
    public const string Draft = "DRAFT";
    public const string PendingDm = "PENDING_DM";
    public const string Applied = "APPLIED";
    public const string Superseded = "SUPERSEDED";
}
