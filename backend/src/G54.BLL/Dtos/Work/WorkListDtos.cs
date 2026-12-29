using G54.BLL.Dtos.WorkTransaction;

namespace G54.BLL.Dtos.Work;

public sealed class WorkFilterDto
{
    /// <summary>Case-insensitive contains on the work code or title.</summary>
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
    DateTimeOffset? NextStepAt = null);
