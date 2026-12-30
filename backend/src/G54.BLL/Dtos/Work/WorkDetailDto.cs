using G54.BLL.Dtos.WorkTransaction;

namespace G54.BLL.Dtos.Work;

public sealed record WorkDetailDto(
    Guid Id,
    string Code,
    string Title,
    string? Description,
    Guid? WorkTypeId,
    string? WorkTypeName,
    Guid? BusinessCampaignId,
    string? BusinessCampaignName,
    Guid AssigneeEmployeeId,
    string? AssigneeEmployeeName,
    string? AssigneeEmployeeCode,
    string Priority,
    string Status,
    DateOnly? PlannedStartDate,
    DateOnly? PlannedEndDate,
    decimal? EstimatedHours,
    DateTimeOffset UpdatedAt,
    string? CustomerName = null,
    string? CustomerCif = null,
    DateTimeOffset? AssignedAt = null,
    Guid? AssignedByEmployeeId = null,
    string? AssignedByName = null,
    string? AssignedByPositionTitle = null,
    IReadOnlyList<WorkChecklistItemDto>? ChecklistItems = null,
    int? ProgressPercent = null,
    IReadOnlyList<WorkKpiDto>? RelatedKpis = null,
    bool CanEditPlan = false,
    bool CanUpdateChecklist = false,
    WorkKpiStatusDto? Kpi = null);
