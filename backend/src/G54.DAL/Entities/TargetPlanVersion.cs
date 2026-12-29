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

    /// <summary>One of <see cref="TargetPlanVersionReasons"/>; null until the version is sent, and for older versions.</summary>
    public string? ReasonType { get; set; }

    /// <summary>The issued document behind the change, all optional: its number, its date and a stored file.</summary>
    public string? DocumentNumber { get; set; }

    public DateOnly? DocumentDate { get; set; }

    public string? DocumentFileName { get; set; }

    /// <summary>Name of the file in the storage folder.</summary>
    public string? DocumentFilePath { get; set; }

    public long? DocumentFileSize { get; set; }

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
/// A department whose numbers a version changes: its manager re-splits the changed quarters to the employees who hold
/// them and confirms; the version is applied when every one of them confirmed.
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

    /// <summary>The target in effect the manager split from; the department confirms again once it has moved.</summary>
    public decimal? CurrentValue { get; set; }

    public TargetPlanVersion Version { get; set; } = null!;
}

/// <summary>What a version changes, worked out from its numbers: it decides which reasons can be given.</summary>
public static class TargetPlanVersionKinds
{
    /// <summary>The number of the branch itself: the year of a KPI that adds up, any level of another one.</summary>
    public const string Branch = "BRANCH";

    /// <summary>Numbers move between departments, the branch keeps its own.</summary>
    public const string Departments = "DEPARTMENTS";

    /// <summary>Numbers move between periods, the year keeps its own.</summary>
    public const string Periods = "PERIODS";
}

public static class TargetPlanVersionReasons
{
    public const string Document = "DOCUMENT";
    public const string Staffing = "STAFFING";
    public const string Market = "MARKET";
    public const string Correction = "CORRECTION";
    public const string Other = "OTHER";

    /// <summary>The branch number only changes on an issued document or to correct a mistake.</summary>
    public static IReadOnlyList<string> Of(string kind) =>
        kind == TargetPlanVersionKinds.Branch ? [Document, Correction] : [Staffing, Market, Correction, Other];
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
