using System.Globalization;
using System.Text.Json;
using G54.BLL.Common.Constants;
using G54.BLL.Common.Exceptions;
using G54.BLL.Common.Extensions;
using G54.BLL.Common.Validation;
using G54.BLL.Dtos.TargetAllocation;
using G54.DAL;
using G54.DAL.Entities;
using G54.DAL.Uow;
using Microsoft.EntityFrameworkCore;

namespace G54.BLL.Services;

public sealed class TargetPlanDraftService(IUnitOfWork uow, AppDbContext db, IPermissionService permissions) : ITargetPlanDraftService
{
    private const int MaxNameLength = 120;
    private const int MaxPayloadBytes = 2 * 1024 * 1024;
    private const int MaxVersionsPerYear = 50;
    private const int MinYear = 2000;

    public async Task<IReadOnlyList<TargetPlanDraftItemDto>> ListAsync(Guid branchId, int year, Guid userId, CancellationToken cancellationToken)
    {
        await EnsureBranchAccessAsync(branchId, userId, cancellationToken);
        var drafts = await db.TargetPlanDrafts.AsNoTracking()
            .Where(d => !d.IsDeleted && d.BranchId == branchId && d.Year == year)
            .OrderByDescending(d => d.UpdatedAt ?? d.CreatedAt)
            .ToListAsync(cancellationToken);
        var names = await EditorNamesAsync(drafts.Select(d => d.UpdatedBy ?? d.CreatedBy), cancellationToken);
        return drafts.Select(d => new TargetPlanDraftItemDto(
            d.Id, d.Name, d.UpdatedAt ?? d.CreatedAt, NameOf(names, d.UpdatedBy ?? d.CreatedBy))).ToList();
    }

    public async Task<bool> HasStartedAsync(Guid branchId, int year, CancellationToken cancellationToken) =>
        await db.TargetPlanDrafts.AsNoTracking()
            .AnyAsync(d => !d.IsDeleted && d.BranchId == branchId && d.Year == year, cancellationToken);

    public async Task<IReadOnlyList<TargetPlanDraftYearSummary>> SummarizeByYearAsync(Guid branchId, CancellationToken cancellationToken) =>
        await db.TargetPlanDrafts.AsNoTracking()
            .Where(d => !d.IsDeleted && d.BranchId == branchId)
            .GroupBy(d => d.Year)
            .Select(g => new TargetPlanDraftYearSummary(g.Key, g.Count(), g.Max(d => d.UpdatedAt ?? d.CreatedAt)))
            .ToListAsync(cancellationToken);

    public async Task<TargetPlanDraftDto> GetAsync(Guid draftId, Guid userId, CancellationToken cancellationToken)
    {
        var draft = await LoadAsync(draftId, cancellationToken);
        await EnsureBranchAccessAsync(draft.BranchId, userId, cancellationToken);
        return await ToDtoAsync(draft, cancellationToken);
    }

    public async Task<TargetPlanDraftDto> CreateAsync(CreateTargetPlanDraftRequest request, Guid userId, CancellationToken cancellationToken)
    {
        await EnsureBranchAccessAsync(request.BranchId, userId, cancellationToken);
        await EnsureDraftYearAsync(request.BranchId, request.Year, cancellationToken);
        var count = await db.TargetPlanDrafts
            .CountAsync(d => !d.IsDeleted && d.BranchId == request.BranchId && d.Year == request.Year, cancellationToken);
        if (count >= MaxVersionsPerYear)
        {
            throw new ConflictException(
                $"Năm {request.Year} đã có {MaxVersionsPerYear} phiên bản, xoá bớt trước khi lưu thêm.", ErrorCodes.TargetInvalidState);
        }

        var payload = NormalizePayload(request.Payload);
        var draft = new TargetPlanDraft
        {
            BranchId = request.BranchId,
            Year = request.Year,
            Name = NormalizeName(request.Name) ?? DefaultName(),
            Payload = payload,
            CreatedBy = userId,
            UpdatedBy = userId,
            UpdatedAt = DateTimeOffset.UtcNow,
        };
        db.TargetPlanDrafts.Add(draft);
        await db.SaveChangesAsync(cancellationToken);
        return await ToDtoAsync(draft, cancellationToken);
    }

    public async Task<TargetPlanDraftDto> UpdateAsync(Guid draftId, UpdateTargetPlanDraftRequest request, Guid userId, CancellationToken cancellationToken)
    {
        var draft = await LoadAsync(draftId, cancellationToken);
        await EnsureBranchAccessAsync(draft.BranchId, userId, cancellationToken);
        if (request.Name is not null)
        {
            draft.Name = NormalizeName(request.Name) ?? throw new ValidationException("Tên bản nháp không được để trống.");
        }

        if (request.Payload is not null)
        {
            await EnsureDraftYearAsync(draft.BranchId, draft.Year, cancellationToken);
            draft.Payload = NormalizePayload(request.Payload);
        }

        draft.UpdatedBy = userId;
        draft.UpdatedAt = DateTimeOffset.UtcNow;
        await db.SaveChangesAsync(cancellationToken);
        return await ToDtoAsync(draft, cancellationToken);
    }

    public async Task DeleteAsync(Guid draftId, Guid userId, CancellationToken cancellationToken)
    {
        var draft = await LoadAsync(draftId, cancellationToken);
        await EnsureBranchAccessAsync(draft.BranchId, userId, cancellationToken);
        draft.IsDeleted = true;
        draft.UpdatedBy = userId;
        draft.UpdatedAt = DateTimeOffset.UtcNow;
        await db.SaveChangesAsync(cancellationToken);
    }

    public async Task DeleteAllForYearAsync(Guid branchId, int year, Guid userId, CancellationToken cancellationToken)
    {
        await EnsureBranchAccessAsync(branchId, userId, cancellationToken);
        var drafts = await db.TargetPlanDrafts
            .Where(d => !d.IsDeleted && d.BranchId == branchId && d.Year == year)
            .ToListAsync(cancellationToken);
        var now = DateTimeOffset.UtcNow;
        foreach (var draft in drafts)
        {
            draft.IsDeleted = true;
            draft.UpdatedBy = userId;
            draft.UpdatedAt = now;
        }

        await db.SaveChangesAsync(cancellationToken);
    }

    private async Task<TargetPlanDraft> LoadAsync(Guid draftId, CancellationToken cancellationToken) =>
        await db.TargetPlanDrafts.FirstOrDefaultAsync(d => d.Id == draftId && !d.IsDeleted, cancellationToken)
        ?? throw new NotFoundException("Không tìm thấy bản nháp.");

    /// <summary>The branch must exist and be visible to the caller (same rule as the year plan).</summary>
    private async Task EnsureBranchAccessAsync(Guid branchId, Guid userId, CancellationToken cancellationToken)
    {
        var isBranch = await uow.Departments.Query(false)
            .AnyAsync(d => d.Id == branchId && d.LevelType == DepartmentLevelType.Branch, cancellationToken);
        if (!isBranch)
        {
            throw new NotFoundException("Không tìm thấy chi nhánh.");
        }

        await DepartmentAccessGuard.EnsureDepartmentAccessAsync(uow, permissions, userId, branchId, cancellationToken);
    }

    /// <summary>
    /// A version holds a plan still being made: the year must have an open period and its branch plan must not be
    /// published yet (a plan with a draft row, or no row at all, is still being made).
    /// </summary>
    private async Task EnsureDraftYearAsync(Guid branchId, int year, CancellationToken cancellationToken)
    {
        if (year < MinYear)
        {
            throw new ValidationException($"Năm {year} không hợp lệ.");
        }

        var period = await uow.EvaluationPeriods.GetYearAsync(year, cancellationToken);
        if (period is null || period.Status != PeriodStatus.Open)
        {
            throw new ConflictException($"Kỳ năm {year} chưa mở hoặc không còn mở.", ErrorCodes.TargetPeriodNotOpen);
        }

        var statuses = await uow.TargetAssignments.Query(false)
            .AsNoTracking()
            .Where(t => t.DepartmentId == branchId
                && t.EvaluationPeriodId == period.Id
                && t.ParentAssignmentId == null
                && t.SplitDimension == null
                && t.Status != TargetAssignmentStatus.Superseded)
            .Select(t => t.Status)
            .ToListAsync(cancellationToken);
        if (statuses.Count > 0 && statuses.All(s => s != TargetAssignmentStatus.Draft))
        {
            throw new ConflictException($"Năm {year} đã phát hành, không lưu phiên bản được.", ErrorCodes.TargetInvalidState);
        }
    }

    private async Task<TargetPlanDraftDto> ToDtoAsync(TargetPlanDraft draft, CancellationToken cancellationToken)
    {
        var editor = draft.UpdatedBy ?? draft.CreatedBy;
        var names = await EditorNamesAsync([editor], cancellationToken);
        return new TargetPlanDraftDto(
            draft.Id, draft.BranchId, draft.Year, draft.Name, draft.Payload,
            draft.UpdatedAt ?? draft.CreatedAt, NameOf(names, editor));
    }

    public async Task<IReadOnlyDictionary<int, IReadOnlyList<TargetPlanVersionDto>>> ListPublishedAsync(Guid branchId, CancellationToken cancellationToken)
    {
        var versions = await db.TargetPlanVersions.AsNoTracking()
            .Where(v => !v.IsDeleted && v.BranchId == branchId)
            .OrderByDescending(v => v.Number)
            .ToListAsync(cancellationToken);
        var names = await EditorNamesAsync(versions.Select(v => v.AppliedBy), cancellationToken);
        return versions.GroupBy(v => v.Year).ToDictionary(
            g => g.Key,
            g => (IReadOnlyList<TargetPlanVersionDto>)g.Select(v => new TargetPlanVersionDto(
                v.Id, v.Number, v.Name, v.Status, v.ReasonType, v.Reason, v.AppliedAt, NameOf(names, v.AppliedBy))).ToList());
    }

    public async Task AddPublishedAsync(
        Guid branchId, int year, string name, IReadOnlyList<TargetPlanVersionLine> lines, Guid userId, DateTimeOffset now, CancellationToken cancellationToken)
    {
        var last = await db.TargetPlanVersions
            .Where(v => v.BranchId == branchId && v.Year == year)
            .MaxAsync(v => (int?)v.Number, cancellationToken) ?? 0;
        var version = new TargetPlanVersion
        {
            BranchId = branchId,
            Year = year,
            Number = last + 1,
            Name = name,
            Status = TargetPlanVersionStatuses.Applied,
            AppliedAt = now,
            AppliedBy = userId,
            CreatedAt = now,
            CreatedBy = userId,
        };
        foreach (var line in lines)
        {
            version.Lines.Add(line);
        }

        db.TargetPlanVersions.Add(version);
        await db.SaveChangesAsync(cancellationToken);
    }

    /// <summary>Full name of each editor (the account id is the employee id or the employee's account id).</summary>
    private async Task<Dictionary<Guid, string>> EditorNamesAsync(IEnumerable<Guid?> editors, CancellationToken cancellationToken)
    {
        var ids = editors.Where(id => id.HasValue).Select(id => id!.Value).Distinct().ToList();
        if (ids.Count == 0)
        {
            return [];
        }

        var rows = await db.Employees.AsNoTracking()
            .Include(e => e.Account)
            .Where(e => ids.Contains(e.Id) || (e.Account != null && ids.Contains(e.Account.Id)))
            .Select(e => new { e.Id, AccountId = e.Account != null ? e.Account.Id : (Guid?)null, e.FullName })
            .ToListAsync(cancellationToken);
        var names = new Dictionary<Guid, string>();
        foreach (var row in rows)
        {
            if (ids.Contains(row.Id))
            {
                names[row.Id] = row.FullName;
            }

            if (row.AccountId is { } accountId && ids.Contains(accountId))
            {
                names[accountId] = row.FullName;
            }
        }

        return names;
    }

    private static string? NameOf(Dictionary<Guid, string> names, Guid? id) =>
        id is { } value && names.TryGetValue(value, out var name) ? name : null;

    private static string? NormalizeName(string? name)
    {
        var trimmed = name?.Trim();
        if (string.IsNullOrEmpty(trimmed))
        {
            return null;
        }

        return trimmed.Length > MaxNameLength ? throw new ValidationException($"Tên bản nháp tối đa {MaxNameLength} ký tự.") : trimmed;
    }

    /// <summary>Stores the plan as a JSON object; an absent payload is an empty plan.</summary>
    private static string NormalizePayload(string? payload)
    {
        if (string.IsNullOrWhiteSpace(payload))
        {
            return "{}";
        }

        if (System.Text.Encoding.UTF8.GetByteCount(payload) > MaxPayloadBytes)
        {
            throw new ValidationException("Bản nháp quá lớn.");
        }

        try
        {
            using var document = JsonDocument.Parse(payload);
            if (document.RootElement.ValueKind != JsonValueKind.Object)
            {
                throw new ValidationException("Nội dung bản nháp phải là một đối tượng JSON.");
            }
        }
        catch (JsonException)
        {
            throw new ValidationException("Nội dung bản nháp không phải JSON hợp lệ.");
        }

        return payload;
    }

    /// <summary>A saved version without a name is named after the moment, in Vietnam time as the lists show it.</summary>
    internal static string DefaultName() =>
        $"Bản nháp {DateTimeOffset.UtcNow.ToOffset(TimeProviderExtensions.BusinessUtcOffset).ToString("HH:mm dd/MM/yyyy", CultureInfo.InvariantCulture)}";
}
