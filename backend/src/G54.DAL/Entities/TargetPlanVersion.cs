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
