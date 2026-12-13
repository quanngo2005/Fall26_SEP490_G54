using G54.BLL.Dtos.TargetAllocation;

namespace G54.BLL.Services;

/// <summary>
/// Versions of a published year plan (docs/api/TARGET_ALLOCATION_CONTRACT.md, "Year plan: new version, edit, impact,
/// apply"). Access follows the branch like the year plan itself.
/// </summary>
public interface ITargetPlanVersionService
{
    Task<TargetPlanVersionDetailDto> CreateAsync(CreateTargetPlanVersionRequest request, Guid userId, CancellationToken cancellationToken);

    Task<TargetPlanVersionDetailDto> GetAsync(Guid versionId, Guid userId, CancellationToken cancellationToken);

    Task<TargetPlanVersionDetailDto> SaveCellsAsync(Guid versionId, SaveTargetPlanVersionCellsRequest request, Guid userId, CancellationToken cancellationToken);

    Task DeleteAsync(Guid versionId, Guid userId, CancellationToken cancellationToken);

    Task<TargetPlanVersionImpactDto> GetImpactAsync(Guid versionId, Guid userId, CancellationToken cancellationToken);

    Task<TargetPlanVersionDetailDto> ApplyAsync(Guid versionId, ApplyTargetPlanVersionRequest request, Guid userId, CancellationToken cancellationToken);
}
