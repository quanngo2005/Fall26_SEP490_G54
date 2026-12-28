using G54.BLL.Dtos.TargetAllocation;
using Microsoft.AspNetCore.Http;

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

    /// <summary>Gives KPIs, or departments of a KPI, that the plan in effect does not have, or takes them out of the draft again.</summary>
    Task<TargetPlanVersionDetailDto> SaveKpisAsync(Guid versionId, SaveTargetPlanVersionKpisRequest request, Guid userId, CancellationToken cancellationToken);

    Task DeleteAsync(Guid versionId, Guid userId, CancellationToken cancellationToken);

    Task<TargetPlanVersionImpactDto> GetImpactAsync(Guid versionId, Guid userId, CancellationToken cancellationToken);

    Task<TargetPlanVersionDetailDto> ApplyAsync(Guid versionId, ApplyTargetPlanVersionRequest request, Guid userId, CancellationToken cancellationToken);

    /// <summary>Puts the file of the issued document on a DRAFT version, in place of the one it had.</summary>
    Task<TargetPlanVersionDetailDto> SaveDocumentAsync(Guid versionId, IFormFile? file, Guid userId, CancellationToken cancellationToken);

    Task<TargetPlanVersionDetailDto> DeleteDocumentAsync(Guid versionId, Guid userId, CancellationToken cancellationToken);

    /// <summary>The file, for the branch and for the managers of the departments the version was sent to.</summary>
    Task<EvidenceFileDto> OpenDocumentAsync(Guid versionId, Guid userId, CancellationToken cancellationToken);

    /// <summary><c>GET /target-assignments/employee-plan/revision</c>: the BM version waiting for this department (null when none).</summary>
    Task<EmployeeRevisionDto?> GetRevisionAsync(Guid departmentId, int year, Guid userId, CancellationToken cancellationToken);

    /// <summary><c>PUT /target-assignments/employee-plan/revision</c>: the DM confirms the re-split; the last one applies the version.</summary>
    Task<EmployeeRevisionDto> ConfirmRevisionAsync(ConfirmEmployeeRevisionRequest request, Guid userId, CancellationToken cancellationToken);
}
