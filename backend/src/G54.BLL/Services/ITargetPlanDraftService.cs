using G54.BLL.Dtos.TargetAllocation;

namespace G54.BLL.Services;

/// <summary>Saved versions of a branch's year plan. Access follows the branch like the year plan itself.</summary>
public interface ITargetPlanDraftService
{
    Task<IReadOnlyList<TargetPlanDraftItemDto>> ListAsync(Guid branchId, int year, Guid userId, CancellationToken cancellationToken);

    Task<TargetPlanDraftDto> GetAsync(Guid draftId, Guid userId, CancellationToken cancellationToken);

    Task<TargetPlanDraftDto> CreateAsync(CreateTargetPlanDraftRequest request, Guid userId, CancellationToken cancellationToken);

    Task<TargetPlanDraftDto> UpdateAsync(Guid draftId, UpdateTargetPlanDraftRequest request, Guid userId, CancellationToken cancellationToken);

    Task DeleteAsync(Guid draftId, Guid userId, CancellationToken cancellationToken);

    /// <summary>True when the year has any saved version, including one started with no KPI.</summary>
    Task<bool> HasStartedAsync(Guid branchId, int year, CancellationToken cancellationToken);
}
