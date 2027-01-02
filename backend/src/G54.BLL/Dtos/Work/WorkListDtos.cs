using G54.BLL.Dtos.WorkTransaction;

namespace G54.BLL.Dtos.Work;

public sealed class WorkFilterDto
{
    /// <summary>Case-insensitive contains on the work code or title, the customer's name, CIF or phone, or a transaction code.</summary>
    public string? Keyword { get; set; }

    /// <summary>
    /// One or more statuses (<c>?status=New&amp;status=Overdue</c> or <c>?status=New,Overdue</c>), PascalCase or
    /// UPPER_SNAKE, case-insensitive. Empty means every status.
    /// </summary>
    public List<string>? Status { get; set; }

    public Guid? AssigneeEmployeeId { get; set; }

    /// <summary>Works whose assignee belongs to this department (and, by default, its sub-departments).</summary>
    public Guid? DepartmentId { get; set; }

    /// <summary>Include the sub-departments of <see cref="DepartmentId"/>. Defaults to <c>true</c>.</summary>
    public bool IncludeChildDepartments { get; set; } = true;

    public Guid? WorkTypeId { get; set; }

    /// <summary>
    /// When set, only Works of this campaign are returned (including lead Works). When not set, lead Works
    /// (Works referenced by a <c>campaign_customer.work_id</c>) are excluded from the default list.
    /// </summary>
    public Guid? CampaignId { get; set; }

    /// <summary>Without a <see cref="CampaignId"/>, also return the works of campaign customers.</summary>
    public bool IncludeCampaignCustomers { get; set; }

    /// <summary>Only works of campaign customers in this group, one of <c>CustomerGroups</c>.</summary>
    public string? CustomerGroup { get; set; }

    /// <summary>
    /// Business days, both included. Ended works are limited to those that ended in the range; open works always stay. A work
    /// that ended before the end day was kept counts on the day it was last updated.
    /// </summary>
    public DateOnly? CompletedFrom { get; set; }

    public DateOnly? CompletedTo { get; set; }

    /// <summary>LOW, MEDIUM, HIGH or CRITICAL (any casing).</summary>
    public string? Priority { get; set; }

    /// <summary>Leave out works past their deadline by more than the <c>dashboardOverdueMaxDays</c> system parameter.</summary>
    public bool HideLongOverdue { get; set; }

    /// <summary><c>ACTION</c>, <c>WAITING</c>, <c>CLOSED</c> or <c>SUBMITTED</c>. Also decides the order of the rows.</summary>
    public string? Tab { get; set; }

    /// <summary>Board column: <c>NEW</c>, <c>DOING</c>, <c>REVIEW</c> or <c>CLOSED</c>. Also decides the order of the rows.</summary>
    public string? Column { get; set; }

    /// <summary>Deadline of open works: <c>LATE</c>, <c>TODAY</c>, <c>WEEK</c> (next 7 days) or <c>MONTH</c>. Ended works stay.</summary>
    public string? Due { get; set; }

    /// <summary><c>CAMPAIGN</c> or <c>OTHER</c>.</summary>
    public string? Source { get; set; }

    /// <summary>Only works of customers without a CIF or whose CIF was opened this quarter.</summary>
    public bool NewCustomers { get; set; }

    /// <summary>
    /// <c>AGREED</c> leaves out works of campaign customers who have not agreed; <c>SETTLED</c> leaves out only the open ones.
    /// A work that already has a code or a result always stays.
    /// </summary>
    public string? CustomerStage { get; set; }

    /// <summary>Only works of agreed customers whose codes are sent and none is matched yet.</summary>
    public bool WaitingCore { get; set; }

    /// <summary><c>URGENCY</c>: late, waiting for review, to correct, the rest, ended. Ignored with a tab or a column.</summary>
    public string? Sort { get; set; }

    public int Page { get; set; } = 1;

    public int PageSize { get; set; } = 20;
}

/// <summary>A row of the work list. <c>Priority</c> and <c>Status</c> are PascalCase like <see cref="WorkDetailDto"/>.</summary>
public sealed record WorkListItemDto(
    Guid Id,
    string Code,
    string Title,
    Guid? WorkTypeId,
    string? WorkTypeName,
    Guid? BusinessCampaignId,
    Guid AssigneeEmployeeId,
    string AssigneeEmployeeCode,
    string AssigneeEmployeeName,
    Guid DepartmentId,
    string DepartmentCode,
    string DepartmentName,
    string Priority,
    string Status,
    DateOnly? PlannedStartDate,
    DateOnly? PlannedEndDate,
    DateTimeOffset UpdatedAt,
    WorkKpiStatusDto Kpi,
    DateOnly? EffectiveDeadline,
    string? Outcome,
    DateTimeOffset? CompletedAt,
    bool CanClose,
    bool CanReopen,
    string? CreationSource,
    DateTimeOffset? ExclusionConfirmedAt,
    string? CustomerCif = null,
    string? CustomerName = null,
    string? CustomerPhone = null,
    string? CustomerGroup = null,
    string? NextStepType = null,
    DateTimeOffset? NextStepAt = null,
    string? CampaignCode = null,
    string? CampaignName = null,
    bool IsNewCustomer = false,
    string? Group = null,
    string? Column = null,
    string? TransactionCode = null,
    WorkWrongCodeDto? WrongCode = null,
    WorkLatestSubmissionDto? LatestSubmission = null);

/// <summary>A code the assignee can correct alone, with the reason of the reconciliation.</summary>
public sealed record WorkWrongCodeDto(string TransactionCode, string Reason);

/// <param name="ReturnReason">What the reviewer asked for; null unless the result was returned.</param>
public sealed record WorkLatestSubmissionDto(
    Guid Id, int SubmissionNo, string Status, DateTimeOffset SubmittedAt, string? ReturnReason, string? ReviewedBy);
