using G54.BLL.Dtos.TargetAllocation;
using G54.DAL.Entities;

namespace G54.BLL.Services;

/// <summary>Saved versions of a branch's year plan. Access follows the branch like the year plan itself.</summary>
public interface ITargetPlanDraftService
{
    Task<IReadOnlyList<TargetPlanDraftItemDto>> ListAsync(Guid branchId, int year, Guid userId, CancellationToken cancellationToken);

    Task<TargetPlanDraftDto> GetAsync(Guid draftId, Guid userId, CancellationToken cancellationToken);

    Task<TargetPlanDraftDto> CreateAsync(CreateTargetPlanDraftRequest request, Guid userId, CancellationToken cancellationToken);

    Task<TargetPlanDraftDto> UpdateAsync(Guid draftId, UpdateTargetPlanDraftRequest request, Guid userId, CancellationToken cancellationToken);

    Task DeleteAsync(Guid draftId, Guid userId, CancellationToken cancellationToken);

    /// <summary>Soft-deletes every saved version of the branch and year (used when the year plan itself is deleted).</summary>
    Task DeleteAllForYearAsync(Guid branchId, int year, Guid userId, CancellationToken cancellationToken);

    /// <summary>Saved versions of the branch per year (count and latest save), for the plan list.</summary>
    Task<IReadOnlyList<TargetPlanDraftYearSummary>> SummarizeByYearAsync(Guid branchId, CancellationToken cancellationToken);

    /// <summary>True when the year has any saved version, including one started with no KPI.</summary>
    Task<bool> HasStartedAsync(Guid branchId, int year, CancellationToken cancellationToken);

    /// <summary>Published versions (<c>target_plan_version</c>) of the branch, per year, newest first.</summary>
    Task<IReadOnlyDictionary<int, IReadOnlyList<TargetPlanVersionDto>>> ListPublishedAsync(Guid branchId, CancellationToken cancellationToken);

    /// <summary>
    /// Stores an APPLIED published version with its lines, numbered after the existing ones of the year (#1 at the
    /// first publish). Saved in the caller's transaction.
    /// </summary>
    Task AddPublishedAsync(Guid branchId, int year, string name, IReadOnlyList<TargetPlanVersionLine> lines, Guid userId, DateTimeOffset now, CancellationToken cancellationToken);
}
