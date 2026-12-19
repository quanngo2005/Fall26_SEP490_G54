using G54.BLL.Dtos.TargetAllocation;

namespace G54.BLL.Services;

/// <summary>
/// The department manager's employee plan (docs/api/TARGET_ALLOCATION_CONTRACT.md, "Employee plan"): year numbers and
/// quarters per employee saved as flexible drafts, and saved versions. Publishing stays on <see cref="ITargetSetupService"/>.
/// </summary>
public interface IEmployeePlanService
{
    Task<IReadOnlyList<EmployeePlanSummaryDto>> ListAsync(Guid departmentId, Guid userId, CancellationToken cancellationToken);

    Task<EmployeePlanDto> GetAsync(Guid departmentId, int year, Guid userId, CancellationToken cancellationToken);

    Task<EmployeePlanDto> SaveCellsAsync(SaveEmployeePlanCellsRequest request, Guid userId, CancellationToken cancellationToken);

    Task<EmployeePlanDto> SaveQuartersAsync(SaveEmployeePlanQuartersRequest request, Guid userId, CancellationToken cancellationToken);

    /// <summary><c>PUT /target-assignments/employee-plan/secondary</c>: secondary (stretch) targets of SUM KPIs.</summary>
    Task<EmployeePlanDto> SaveSecondaryAsync(SaveEmployeePlanSecondaryRequest request, Guid userId, CancellationToken cancellationToken);

    Task DeleteAsync(Guid departmentId, int year, Guid userId, CancellationToken cancellationToken);

    Task<IReadOnlyList<EmployeePlanDraftItemDto>> ListDraftsAsync(Guid departmentId, int year, Guid userId, CancellationToken cancellationToken);

    Task<EmployeePlanDraftDto> GetDraftAsync(Guid draftId, Guid userId, CancellationToken cancellationToken);

    Task<EmployeePlanDraftDto> CreateDraftAsync(CreateEmployeePlanDraftRequest request, Guid userId, CancellationToken cancellationToken);

    Task<EmployeePlanDraftDto> UpdateDraftAsync(Guid draftId, UpdateEmployeePlanDraftRequest request, Guid userId, CancellationToken cancellationToken);

    Task DeleteDraftAsync(Guid draftId, Guid userId, CancellationToken cancellationToken);
}
