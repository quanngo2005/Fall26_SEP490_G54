using System.Text.Json;
using G54.BLL.Common.Exceptions;
using G54.BLL.Dtos.TargetAllocation;
using G54.DAL.Entities;
using Microsoft.EntityFrameworkCore;

namespace G54.BLL.Services;

/// <summary>Saved versions of a department's employee plan. Access follows the department like the plan itself.</summary>
public sealed partial class EmployeePlanService
{
    private const int MaxDraftNameLength = 120;
    private const int MaxDraftPayloadBytes = 2 * 1024 * 1024;

    public async Task<IReadOnlyList<EmployeePlanDraftItemDto>> ListDraftsAsync(Guid departmentId, int year, Guid userId, CancellationToken cancellationToken)
    {
        await LoadDepartmentAsync(departmentId, userId, cancellationToken);
        var drafts = await db.EmployeePlanDrafts.AsNoTracking()
            .Where(d => !d.IsDeleted && d.DepartmentId == departmentId && d.Year == year)
            .OrderByDescending(d => d.UpdatedAt ?? d.CreatedAt)
            .ToListAsync(cancellationToken);
        var names = await EditorNamesAsync(drafts.Select(d => d.UpdatedBy ?? d.CreatedBy), cancellationToken);
        return drafts.Select(d => new EmployeePlanDraftItemDto(
            d.Id, d.Name, d.UpdatedAt ?? d.CreatedAt, NameOf(names, d.UpdatedBy ?? d.CreatedBy))).ToList();
    }

    public async Task<EmployeePlanDraftDto> GetDraftAsync(Guid draftId, Guid userId, CancellationToken cancellationToken)
    {
        var draft = await LoadDraftAsync(draftId, cancellationToken);
        await LoadDepartmentAsync(draft.DepartmentId, userId, cancellationToken);
        return await ToDtoAsync(draft, cancellationToken);
    }

    public async Task<EmployeePlanDraftDto> CreateDraftAsync(CreateEmployeePlanDraftRequest request, Guid userId, CancellationToken cancellationToken)
    {
        await LoadDepartmentAsync(request.DepartmentId, userId, cancellationToken);
        if (request.Year < 2000)
        {
            throw new ValidationException("Năm không hợp lệ.");
        }

        var draft = new EmployeePlanDraft
        {
            DepartmentId = request.DepartmentId,
            Year = request.Year,
            Name = NormalizeDraftName(request.Name) ?? $"Bản nháp {DateTimeOffset.UtcNow:yyyy-MM-dd HH:mm}",
            Payload = NormalizePayload(request.Payload),
            CreatedBy = userId,
            UpdatedBy = userId,
            UpdatedAt = DateTimeOffset.UtcNow,
        };
        db.EmployeePlanDrafts.Add(draft);
        await db.SaveChangesAsync(cancellationToken);
        return await ToDtoAsync(draft, cancellationToken);
    }

    public async Task<EmployeePlanDraftDto> UpdateDraftAsync(Guid draftId, UpdateEmployeePlanDraftRequest request, Guid userId, CancellationToken cancellationToken)
    {
        var draft = await LoadDraftAsync(draftId, cancellationToken);
        await LoadDepartmentAsync(draft.DepartmentId, userId, cancellationToken);
        if (request.Name is not null)
        {
            draft.Name = NormalizeDraftName(request.Name) ?? throw new ValidationException("Tên phiên bản không được để trống.");
        }

        if (request.Payload is not null)
        {
            draft.Payload = NormalizePayload(request.Payload);
        }

        draft.UpdatedBy = userId;
        draft.UpdatedAt = DateTimeOffset.UtcNow;
        await db.SaveChangesAsync(cancellationToken);
        return await ToDtoAsync(draft, cancellationToken);
    }

    public async Task DeleteDraftAsync(Guid draftId, Guid userId, CancellationToken cancellationToken)
    {
        var draft = await LoadDraftAsync(draftId, cancellationToken);
        await LoadDepartmentAsync(draft.DepartmentId, userId, cancellationToken);
        draft.IsDeleted = true;
        draft.UpdatedBy = userId;
        draft.UpdatedAt = DateTimeOffset.UtcNow;
        await db.SaveChangesAsync(cancellationToken);
    }

    private async Task<bool> HasDraftsAsync(Guid departmentId, int year, CancellationToken ct) =>
        await db.EmployeePlanDrafts.AsNoTracking()
            .AnyAsync(d => !d.IsDeleted && d.DepartmentId == departmentId && d.Year == year, ct);

    private async Task DeleteAllDraftsAsync(Guid departmentId, int year, Guid userId, CancellationToken ct)
    {
        var drafts = await db.EmployeePlanDrafts
            .Where(d => !d.IsDeleted && d.DepartmentId == departmentId && d.Year == year)
            .ToListAsync(ct);
        var now = DateTimeOffset.UtcNow;
        foreach (var draft in drafts)
        {
            draft.IsDeleted = true;
            draft.UpdatedBy = userId;
            draft.UpdatedAt = now;
        }

        await db.SaveChangesAsync(ct);
    }

    private async Task<EmployeePlanDraft> LoadDraftAsync(Guid draftId, CancellationToken ct) =>
        await db.EmployeePlanDrafts.FirstOrDefaultAsync(d => d.Id == draftId && !d.IsDeleted, ct)
        ?? throw new NotFoundException("Không tìm thấy phiên bản.");

    private async Task<EmployeePlanDraftDto> ToDtoAsync(EmployeePlanDraft draft, CancellationToken ct)
    {
        var editor = draft.UpdatedBy ?? draft.CreatedBy;
        var names = await EditorNamesAsync([editor], ct);
        return new EmployeePlanDraftDto(
            draft.Id, draft.DepartmentId, draft.Year, draft.Name, draft.Payload, draft.UpdatedAt ?? draft.CreatedAt, NameOf(names, editor));
    }

    /// <summary>Full name of each editor (the account id is the employee id or the employee's account id).</summary>
    private async Task<Dictionary<Guid, string>> EditorNamesAsync(IEnumerable<Guid?> editors, CancellationToken ct)
    {
        var ids = editors.Where(id => id.HasValue).Select(id => id!.Value).Distinct().ToList();
        if (ids.Count == 0)
        {
            return [];
        }

        var rows = await db.Employees.AsNoTracking()
            .Where(e => ids.Contains(e.Id) || (e.Account != null && ids.Contains(e.Account.Id)))
            .Select(e => new { e.Id, AccountId = e.Account != null ? e.Account.Id : (Guid?)null, e.FullName })
            .ToListAsync(ct);
        var names = new Dictionary<Guid, string>();
        foreach (var row in rows)
        {
            names[row.Id] = row.FullName;
            if (row.AccountId is { } accountId)
            {
                names[accountId] = row.FullName;
            }
        }

        return names;
    }

    private static string? NameOf(Dictionary<Guid, string> names, Guid? id) =>
        id is { } value && names.TryGetValue(value, out var name) ? name : null;

    private static string? NormalizeDraftName(string? name)
    {
        var trimmed = name?.Trim();
        if (string.IsNullOrEmpty(trimmed))
        {
            return null;
        }

        return trimmed.Length > MaxDraftNameLength
            ? throw new ValidationException($"Tên phiên bản tối đa {MaxDraftNameLength} ký tự.")
            : trimmed;
    }

    /// <summary>Stores the draft as a JSON object; an absent payload is an empty draft.</summary>
    private static string NormalizePayload(string? payload)
    {
        if (string.IsNullOrWhiteSpace(payload))
        {
            return "{}";
        }

        if (System.Text.Encoding.UTF8.GetByteCount(payload) > MaxDraftPayloadBytes)
        {
            throw new ValidationException("Phiên bản quá lớn.");
        }

        try
        {
            using var document = JsonDocument.Parse(payload);
            if (document.RootElement.ValueKind != JsonValueKind.Object)
            {
                throw new ValidationException("Nội dung phiên bản phải là một đối tượng JSON.");
            }
        }
        catch (JsonException)
        {
            throw new ValidationException("Nội dung phiên bản không phải JSON hợp lệ.");
        }

        return payload;
    }
}
