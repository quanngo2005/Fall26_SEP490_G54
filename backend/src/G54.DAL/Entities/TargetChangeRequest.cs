namespace G54.DAL.Entities;

/// <summary>
/// A change of employee targets the department manager cannot decide alone: the branch manager approves or rejects it, and
/// nothing changes in <c>target_assignment</c> until then. One KPI and one period per request; <c>CreatedBy</c> and
/// <c>CreatedAt</c> are who sent it and when. A request still pending when its period ends or is locked is void.
/// </summary>
public sealed class TargetChangeRequest : BaseEntity
{
    public Guid BranchId { get; set; }

    public Guid DepartmentId { get; set; }

    public int Year { get; set; }

    /// <summary>One of <see cref="TargetChangeKinds"/>.</summary>
    public string Kind { get; set; } = null!;

    public Guid KpiDefinitionId { get; set; }

    /// <summary>The month (<see cref="TargetChangeKinds.Month"/>) or the quarter.</summary>
    public Guid EvaluationPeriodId { get; set; }

    /// <summary>One of <see cref="TargetChangeReasons"/>; <see cref="Reason"/> says it in words.</summary>
    public string ReasonType { get; set; } = null!;

    public string Reason { get; set; } = null!;

    /// <summary>One of <see cref="TargetChangeStatuses"/>.</summary>
    public string Status { get; set; } = TargetChangeStatuses.Pending;

    public Guid? DecidedBy { get; set; }

    public DateTimeOffset? DecidedAt { get; set; }

    /// <summary>What the branch manager answered; required for a rejection.</summary>
    public string? DecisionNote { get; set; }

    public Department Department { get; set; } = null!;

    public KpiDefinition KpiDefinition { get; set; } = null!;

    public EvaluationPeriod EvaluationPeriod { get; set; } = null!;

    /// <summary>Everyone who holds the KPI, changed or not, as it stood when the request was sent.</summary>
    public ICollection<TargetChangeRequestLine> Lines { get; set; } = new List<TargetChangeRequestLine>();
}

/// <summary>An employee's number in a <see cref="TargetChangeRequest"/>: the one in effect and the one asked for.</summary>
public sealed class TargetChangeRequestLine
{
    public Guid Id { get; set; } = Guid.NewGuid();

    public Guid RequestId { get; set; }

    public Guid EmployeeId { get; set; }

    public decimal OldValue { get; set; }

    public decimal NewValue { get; set; }

    public TargetChangeRequest Request { get; set; } = null!;

    public Employee Employee { get; set; } = null!;
}

public static class TargetChangeKinds
{
    /// <summary>Numbers of a SUM KPI move between employees within a month; the department keeps its total.</summary>
    public const string Month = "MONTH";

    /// <summary>The level an average or ratio KPI asks of an employee, from the running quarter on.</summary>
    public const string Ratio = "RATIO";

    /// <summary>More secondary target for a quarter.</summary>
    public const string Secondary = "SECONDARY";
}

public static class TargetChangeStatuses
{
    public const string Pending = "PENDING";
    public const string Approved = "APPROVED";
    public const string Rejected = "REJECTED";
    public const string Withdrawn = "WITHDRAWN";

    /// <summary>Never stored: a pending request whose period has ended or is locked.</summary>
    public const string Expired = "EXPIRED";
}

/// <summary>Why targets change, per kind.</summary>
public static class TargetChangeReasons
{
    public const string Reassign = "REASSIGN";
    public const string Customers = "CUSTOMERS";
    public const string Correction = "CORRECTION";
    public const string Handover = "HANDOVER";
    public const string NewCustomers = "NEW_CUSTOMERS";
    public const string NewStaff = "NEW_STAFF";
    public const string Ahead = "AHEAD";
    public const string Other = "OTHER";

    public static IReadOnlyList<string> Of(string kind) => kind switch
    {
        TargetChangeKinds.Month => [Reassign, Customers, Correction, Other],
        TargetChangeKinds.Ratio => [Handover, Reassign, Correction, Other],
        TargetChangeKinds.Secondary => [NewCustomers, NewStaff, Ahead, Other],
        _ => [],
    };
}
