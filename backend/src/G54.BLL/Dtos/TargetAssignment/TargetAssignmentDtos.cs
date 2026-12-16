using System.ComponentModel.DataAnnotations;

namespace G54.BLL.Dtos.TargetAssignment;

/// <summary>Query parameters for listing target assignments.</summary>
public sealed class TargetAssignmentQueryDto
{
    public Guid? KpiDefinitionId { get; set; }

    public Guid? EvaluationPeriodId { get; set; }

    public Guid? DepartmentId { get; set; }

    public string? Status { get; set; }
}

public sealed record TargetAssignmentDto(
    Guid Id,
    Guid KpiDefinitionId,
    Guid EvaluationPeriodId,
    Guid? DepartmentId,
    Guid? EmployeeId,
    Guid? ParentAssignmentId,
    string? SplitDimension,
    int Version,
    decimal TargetValue,
    string Status,
    DateTimeOffset? AssignedAt,
    DateTimeOffset? ApprovedAt,
    string? ChangeReason,
    DateTimeOffset CreatedAt,
    DateTimeOffset UpdatedAt,
    /// <summary>NOT_VIEWED | CONFIRMED | COMMENTED for employee-owned rows; null for department-owned rows.</summary>
    string? FeedbackStatus = null,
    /// <summary>When the employee confirmed or commented; null unless <see cref="FeedbackStatus"/> is CONFIRMED or COMMENTED.</summary>
    DateTimeOffset? FeedbackAt = null,
    /// <summary>First day this version applies (BR-15).</summary>
    DateOnly? EffectiveFrom = null,
    /// <summary>Last day this version applied; null while ACTIVE.</summary>
    DateOnly? EffectiveTo = null,
    /// <summary>The version this one replaced mid-period, if any.</summary>
    Guid? PreviousVersionId = null,
    /// <summary>Employee who requested the mid-period change, if any.</summary>
    Guid? ChangedByEmployeeId = null);

public sealed record TargetBreakdownItemDto(
    DateOnly Start,
    DateOnly End,
    int WorkingDays,
    decimal Value);

