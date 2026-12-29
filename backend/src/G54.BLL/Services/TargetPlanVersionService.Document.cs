using G54.BLL.Common.Constants;
using G54.BLL.Common.Exceptions;
using G54.BLL.Common.Validation;
using G54.BLL.Dtos.TargetAllocation;
using G54.DAL.Entities;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;

namespace G54.BLL.Services;

/// <summary>The file of the document behind a version: put on the draft by the branch, read by whoever has to confirm.</summary>
public sealed partial class TargetPlanVersionService
{
    public async Task<TargetPlanVersionDetailDto> SaveDocumentAsync(Guid versionId, IFormFile? file, Guid userId, CancellationToken cancellationToken)
    {
        if (file is null)
        {
            throw new ValidationException("Chưa chọn file văn bản.");
        }

        var version = await LoadDraftAsync(versionId, userId, cancellationToken);
        var replaced = StoredFiles(version);
        var stored = await storage.UploadEvidenceFilesAsync([file], cancellationToken);
        SetFile(version, stored[0], userId);
        try
        {
            await db.SaveChangesAsync(cancellationToken);
        }
        catch
        {
            await storage.DeleteEvidenceFilesAsync(stored, CancellationToken.None);
            throw;
        }

        await storage.DeleteEvidenceFilesAsync(replaced, cancellationToken);
        return await GetAsync(versionId, userId, cancellationToken);
    }

    public async Task<TargetPlanVersionDetailDto> DeleteDocumentAsync(Guid versionId, Guid userId, CancellationToken cancellationToken)
    {
        var version = await LoadDraftAsync(versionId, userId, cancellationToken);
        var removed = StoredFiles(version);
        SetFile(version, null, userId);
        await db.SaveChangesAsync(cancellationToken);
        await storage.DeleteEvidenceFilesAsync(removed, cancellationToken);
        return await GetAsync(versionId, userId, cancellationToken);
    }

    public async Task<EvidenceFileDto> OpenDocumentAsync(Guid versionId, Guid userId, CancellationToken cancellationToken)
    {
        var version = await db.TargetPlanVersions.AsNoTracking()
            .Include(v => v.Departments)
            .FirstOrDefaultAsync(v => v.Id == versionId && !v.IsDeleted, cancellationToken)
            ?? throw new NotFoundException("Không tìm thấy phiên bản.");
        var visible = await DepartmentAccessGuard.ResolveVisibleAsync(uow, permissions, userId, cancellationToken);
        if (visible is not null && !visible.Contains(version.BranchId) && !version.Departments.Any(d => visible.Contains(d.DepartmentId)))
        {
            throw new ForbiddenException(DepartmentAccessGuard.AccessDenied);
        }

        if (version is not { DocumentFileName: { } name, DocumentFilePath: { } path })
        {
            throw new NotFoundException("Phiên bản không có file văn bản.");
        }

        var extension = Path.GetExtension(name);
        return new EvidenceFileDto(
            await storage.OpenEvidenceReadAsync(path, cancellationToken), name,
            EvidenceFileValidator.ContentTypeFor(extension), EvidenceFileValidator.CanPreview(extension));
    }

    private async Task<TargetPlanVersion> LoadDraftAsync(Guid versionId, Guid userId, CancellationToken ct)
    {
        var version = await LoadVersionAsync(versionId, userId, true, ct);
        return version.Status == TargetPlanVersionStatuses.Draft
            ? version
            : throw new ConflictException("Chỉ sửa được phiên bản nháp.", ErrorCodes.TargetInvalidState);
    }

    private static List<StoredFileMetadata> StoredFiles(TargetPlanVersion version) =>
        version is { DocumentFileName: { } name, DocumentFilePath: { } path }
            ? [new StoredFileMetadata(name, path, null, version.DocumentFileSize ?? 0)]
            : [];

    private static void SetFile(TargetPlanVersion version, StoredFileMetadata? file, Guid userId)
    {
        version.DocumentFileName = file?.FileName;
        version.DocumentFilePath = file?.FilePath;
        version.DocumentFileSize = file?.FileSize;
        version.UpdatedAt = DateTimeOffset.UtcNow;
        version.UpdatedBy = userId;
    }
}
