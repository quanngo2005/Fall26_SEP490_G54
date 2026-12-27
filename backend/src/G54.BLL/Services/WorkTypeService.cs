using G54.BLL.Common;
using G54.BLL.Common.Constants;
using G54.BLL.Common.Exceptions;
using G54.BLL.Common.Extensions;
using G54.BLL.Common.Models;
using G54.BLL.Dtos.WorkType;
using G54.DAL;
using G54.DAL.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace G54.BLL.Services;

public sealed class WorkTypeService(AppDbContext db, ILogger<WorkTypeService> logger, TimeProvider? timeProvider = null) : IWorkTypeService
{
    private readonly TimeProvider time = timeProvider ?? TimeProvider.System;
    private static readonly Action<ILogger, string, Guid, Exception?> LogWorkTypeAudit =
        LoggerMessage.Define<string, Guid>(LogLevel.Information, new EventId(1, "WorkTypeAudit"), "WorkType audit: Action={Action}, EntityId={EntityId}");

    public async Task<List<KpiOptionDto>> GetActiveKpisAsync(CancellationToken cancellationToken = default)
    {
        return await db.KpiDefinitions
            .AsNoTracking()
            .Where(k => k.Status == KpiStatus.Active)
            .OrderBy(k => k.Code)
            .Select(k => new KpiOptionDto(k.Id, k.Code, k.Name, k.Unit))
            .ToListAsync(cancellationToken);
    }

    public async Task<WorkTypeDetailDto> CreateWorkTypeAsync(
        CreateWorkTypeDto dto,
        CancellationToken cancellationToken = default)
    {
        ValidateInput(dto.Code, dto.Name);
        ValidateKpiDateRanges(dto.Kpis);

        var code = dto.Code.Trim();
        await EnsureCodeUniqueAsync(code, null, cancellationToken);

        var productCode = NormalizeOptional(dto.ProductCode);
        await EnsureProductCodeUniqueAsync(productCode, null, cancellationToken);

        var kpiIds = dto.Kpis.Select(k => k.KpiDefinitionId).Distinct().ToList();
        if (kpiIds.Count > 0)
        {
            await EnsureKpisActiveAsync(kpiIds, cancellationToken);
        }

        var workType = new WorkType
        {
            Id = Guid.NewGuid(),
            Code = code,
            Name = dto.Name.Trim(),
            Description = NormalizeOptional(dto.Description),
            ProductCode = productCode,
            Status = RecordStatus.Active,
            UpdatedAt = DateTimeOffset.UtcNow,
        };

        foreach (var kpiItem in dto.Kpis)
        {
            workType.WorkTypeKpis.Add(new WorkTypeKpi
            {
                Id = Guid.NewGuid(),
                WorkTypeId = workType.Id,
                KpiDefinitionId = kpiItem.KpiDefinitionId,
                IsRequired = kpiItem.IsRequired,
                Multiplier = productCode is null ? kpiItem.Multiplier : 1m,
                EffectiveFrom = kpiItem.EffectiveFrom,
                EffectiveTo = kpiItem.EffectiveTo,
                UpdatedAt = DateTimeOffset.UtcNow,
            });
        }

        db.WorkTypes.Add(workType);
        try
        {
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException ex) when (IsProductCodeUniqueViolation(ex))
        {
            throw new ConflictException($"Mã sản phẩm '{productCode}' đã được gán cho loại công việc khác.");
        }

        await RecordAuditLogAsync("CREATE_WORK_TYPE", workType.Id);
        return await GetRequiredWorkTypeAsync(workType.Id, cancellationToken);
    }

    public async Task<PagedResult<WorkTypeDetailDto>> GetWorkTypesAsync(
        WorkTypeFilterDto filter,
        CancellationToken cancellationToken = default)
    {
        if (filter.UnassignedOnly == true && filter.JobPositionId.HasValue)
        {
            throw new ValidationException("Không thể lọc đồng thời theo vị trí công việc và chưa gán vị trí.");
        }

        var page = Math.Max(filter.Page, 1);
        var pageSize = Math.Clamp(filter.PageSize, 1, 100);
        var status = EnumApiFormat.ParseEnum<RecordStatus>(filter.Status, "status");
        var (sortBy, descending) = ParseSort(filter.SortBy, filter.SortDir);
        var query = db.WorkTypes.AsNoTracking().AsQueryable();

        if (!string.IsNullOrWhiteSpace(filter.Keyword))
        {
            // ILike is PostgreSQL's case-insensitive LIKE; the user's text is escaped so % and _ match literally.
            var pattern = LikePattern.Contains(filter.Keyword.Trim());
            query = query.Where(w =>
                EF.Functions.ILike(w.Code, pattern, LikePattern.Escape) ||
                EF.Functions.ILike(w.Name, pattern, LikePattern.Escape) ||
                (w.Description != null && EF.Functions.ILike(w.Description, pattern, LikePattern.Escape)) ||
                (w.ProductCode != null && EF.Functions.ILike(w.ProductCode, pattern, LikePattern.Escape)));
        }

        if (status.HasValue)
        {
            var recordStatus = status.Value;
            query = query.Where(w => w.Status == recordStatus);
        }

        if (filter.KpiDefinitionId.HasValue)
        {
            var kpiDefinitionId = filter.KpiDefinitionId.Value;
            query = query.Where(w => w.WorkTypeKpis.Any(k => k.KpiDefinitionId == kpiDefinitionId));
        }

        if (filter.JobPositionId.HasValue)
        {
            var jobPositionId = filter.JobPositionId.Value;
            query = query.Where(w => w.JobPositionWorkTypes.Any(jp =>
                jp.JobPositionId == jobPositionId
                && jp.JobPosition.Status == RecordStatus.Active
                && jp.JobPosition.Code != JobPositionService.DevelopmentBootstrapCode));
        }

        if (filter.UnassignedOnly == true)
        {
            query = query.Where(w => !w.JobPositionWorkTypes.Any(jp =>
                jp.JobPosition.Status == RecordStatus.Active
                && jp.JobPosition.Code != JobPositionService.DevelopmentBootstrapCode));
        }

        var totalCount = await query.CountAsync(cancellationToken);
        var orderedQuery = (sortBy, descending) switch
        {
            ("name", false) => query.OrderBy(w => w.Name).ThenBy(w => w.Code).ThenBy(w => w.Id),
            ("name", true) => query.OrderByDescending(w => w.Name).ThenBy(w => w.Code).ThenBy(w => w.Id),
            ("openworkscount", false) => query.OrderBy(w => w.Works.Count(work => WorkStatusGroups.Open.Contains(work.Status))).ThenBy(w => w.Code).ThenBy(w => w.Id),
            ("openworkscount", true) => query.OrderByDescending(w => w.Works.Count(work => WorkStatusGroups.Open.Contains(work.Status))).ThenBy(w => w.Code).ThenBy(w => w.Id),
            ("status", false) => query.OrderBy(w => w.Status).ThenBy(w => w.Code).ThenBy(w => w.Id),
            ("status", true) => query.OrderByDescending(w => w.Status).ThenBy(w => w.Code).ThenBy(w => w.Id),
            (_, true) => query.OrderByDescending(w => w.Code).ThenBy(w => w.Id),
            _ => query.OrderBy(w => w.Code).ThenBy(w => w.Id),
        };

        var workTypes = await orderedQuery
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .Select(w => new
            {
                w.Id,
                w.Code,
                w.Name,
                w.Description,
                w.ProductCode,
                w.Status,
                w.UpdatedAt,
            })
            .ToListAsync(cancellationToken);

        var items = await ProjectWorkTypeDetailsAsync(workTypes.Select(w => (w.Id, w.Code, w.Name, w.Description, w.ProductCode, w.Status, w.UpdatedAt)).ToList(), cancellationToken);
        return new PagedResult<WorkTypeDetailDto>(items, totalCount, page, pageSize);
    }

    public async Task<WorkTypeSummaryDto> GetSummaryAsync(
        string? status = null,
        CancellationToken cancellationToken = default)
    {
        var parsedStatus = EnumApiFormat.ParseEnum<RecordStatus>(status, "status");
        var all = db.WorkTypes.AsNoTracking();

        var totalCount = await all.CountAsync(cancellationToken);
        var activeCount = await all.CountAsync(w => w.Status == RecordStatus.Active, cancellationToken);
        var unassignedCount = await all.CountAsync(
            w => !w.JobPositionWorkTypes.Any(jp =>
                jp.JobPosition.Status == RecordStatus.Active
                && jp.JobPosition.Code != JobPositionService.DevelopmentBootstrapCode),
            cancellationToken);

        int filteredTotalCount;
        int filteredUnassignedCount;
        if (parsedStatus.HasValue)
        {
            var recordStatus = parsedStatus.Value;
            var filtered = all.Where(w => w.Status == recordStatus);
            filteredTotalCount = await filtered.CountAsync(cancellationToken);
            filteredUnassignedCount = await filtered.CountAsync(
                w => !w.JobPositionWorkTypes.Any(jp =>
                    jp.JobPosition.Status == RecordStatus.Active
                    && jp.JobPosition.Code != JobPositionService.DevelopmentBootstrapCode),
                cancellationToken);
        }
        else
        {
            filteredTotalCount = totalCount;
            filteredUnassignedCount = unassignedCount;
        }

        return new WorkTypeSummaryDto(
            totalCount,
            activeCount,
            unassignedCount,
            filteredTotalCount,
            filteredUnassignedCount);
    }

    public async Task<WorkTypeDetailDto?> GetWorkTypeByIdAsync(
        Guid id,
        CancellationToken cancellationToken = default)
    {
        var workType = await db.WorkTypes
            .AsNoTracking()
            .Where(w => w.Id == id)
            .Select(w => new
            {
                w.Id,
                w.Code,
                w.Name,
                w.Description,
                w.ProductCode,
                w.Status,
                w.UpdatedAt,
            })
            .SingleOrDefaultAsync(cancellationToken);

        if (workType is null)
        {
            return null;
        }

        var items = await ProjectWorkTypeDetailsAsync(
            [(workType.Id, workType.Code, workType.Name, workType.Description, workType.ProductCode, workType.Status, workType.UpdatedAt)],
            cancellationToken);
        return items[0];
    }

    private async Task<List<WorkTypeDetailDto>> ProjectWorkTypeDetailsAsync(
        List<(Guid Id, string Code, string Name, string? Description, string? ProductCode, RecordStatus Status, DateTimeOffset UpdatedAt)> rows,
        CancellationToken cancellationToken)
    {
        if (rows.Count == 0)
        {
            return [];
        }

        var ids = rows.Select(r => r.Id).ToList();

        var kpis = await db.WorkTypeKpis
            .AsNoTracking()
            .Where(k => ids.Contains(k.WorkTypeId))
            .OrderBy(k => k.KpiDefinition.Code)
            .Select(k => new
            {
                k.WorkTypeId,
                Dto = new WorkTypeKpiDetailDto(
                    k.KpiDefinitionId,
                    k.KpiDefinition.Code,
                    k.KpiDefinition.Name,
                    k.IsRequired,
                    k.Multiplier,
                    k.EffectiveFrom,
                    k.EffectiveTo,
                    k.KpiDefinition.Unit,
                    k.KpiDefinition.AggregationType.ToEnumString()),
            })
            .ToListAsync(cancellationToken);

        var positions = await db.JobPositionWorkTypes
            .AsNoTracking()
            .Where(jp =>
                ids.Contains(jp.WorkTypeId)
                && jp.JobPosition.Status == RecordStatus.Active
                && jp.JobPosition.Code != JobPositionService.DevelopmentBootstrapCode)
            .OrderBy(jp => jp.JobPosition.Title)
            .ThenBy(jp => jp.JobPosition.Code)
            .Select(jp => new
            {
                jp.WorkTypeId,
                Dto = new WorkTypePositionDto(
                    jp.JobPositionId,
                    jp.JobPosition.Code,
                    jp.JobPosition.Title),
            })
            .ToListAsync(cancellationToken);

        var openCounts = await db.Works
            .AsNoTracking()
            .Where(w => w.WorkTypeId.HasValue && ids.Contains(w.WorkTypeId.Value) && WorkStatusGroups.Open.Contains(w.Status))
            .GroupBy(w => w.WorkTypeId!.Value)
            .Select(g => new { WorkTypeId = g.Key, Count = g.Count() })
            .ToDictionaryAsync(x => x.WorkTypeId, x => x.Count, cancellationToken);

        var kpisByWorkType = kpis
            .GroupBy(k => k.WorkTypeId)
            .ToDictionary(g => g.Key, g => g.Select(x => x.Dto).ToList());

        var positionsByWorkType = positions
            .GroupBy(p => p.WorkTypeId)
            .ToDictionary(g => g.Key, g => g.Select(x => x.Dto).ToList());

        return rows.Select(w => new WorkTypeDetailDto(
            w.Id,
            w.Code,
            w.Name,
            w.Description,
            w.ProductCode,
            w.Status.ToEnumString(),
            w.UpdatedAt,
            kpisByWorkType.GetValueOrDefault(w.Id) ?? [],
            openCounts.GetValueOrDefault(w.Id),
            positionsByWorkType.GetValueOrDefault(w.Id) ?? []))
            .ToList();
    }

    private static (string SortBy, bool Descending) ParseSort(string? sortBy, string? sortDir)
    {
        var key = string.IsNullOrWhiteSpace(sortBy) ? "code" : sortBy.Trim().ToLowerInvariant();
        if (key is not ("code" or "name" or "openworkscount" or "status"))
        {
            throw new ValidationException("Cột sắp xếp không hợp lệ.");
        }

        var descending = string.IsNullOrWhiteSpace(sortDir)
            ? false
            : sortDir.Trim().ToLowerInvariant() switch
            {
                "asc" => false,
                "desc" => true,
                _ => throw new ValidationException("Chiều sắp xếp phải là asc hoặc desc."),
            };

        return (key, descending);
    }

    public async Task<WorkTypeDetailDto> UpdateWorkTypeAsync(
        Guid id,
        UpdateWorkTypeDto dto,
        CancellationToken cancellationToken = default)
    {
        ValidateInput(dto.Code, dto.Name);
        ValidateKpiDateRanges(dto.Kpis);

        await using var transaction = await WorkTypeTransaction.LockAsync(db, id, cancellationToken);
        var workType = await db.WorkTypes
            .Include(w => w.WorkTypeKpis)
            .SingleOrDefaultAsync(w => w.Id == id, cancellationToken)
            ?? throw new NotFoundException("WorkType", id);
        if (dto.ExpectedUpdatedAt.HasValue && dto.ExpectedUpdatedAt.Value != workType.UpdatedAt)
        {
            throw new ConflictException("Loại công việc đã thay đổi. Vui lòng tải lại trước khi lưu.", ErrorCodes.WorkTypeStale);
        }

        var code = dto.Code.Trim();
        await EnsureCodeUniqueAsync(code, id, cancellationToken);

        var productCode = NormalizeOptional(dto.ProductCode);
        await EnsureProductCodeUniqueAsync(productCode, id, cancellationToken);

        var kpiIds = dto.Kpis.Where(k => !workType.WorkTypeKpis.Any(existing => existing.KpiDefinitionId == k.KpiDefinitionId))
            .Select(k => k.KpiDefinitionId).Distinct().ToList();
        if (kpiIds.Count > 0)
        {
            await EnsureKpisActiveAsync(kpiIds, cancellationToken);
        }

        var oldProductCode = workType.ProductCode;
        var today = time.GetBusinessToday();
        var newMappings = ReconcileMappings(workType, dto.Kpis, oldProductCode, productCode, today, time.GetUtcNow());
        if (oldProductCode != productCode)
        {
            var pending = await db.WorkTypeMultiplierRequests.Where(r => r.WorkTypeId == id && r.Status == "PENDING_APPROVAL")
                .ToListAsync(cancellationToken);
            foreach (var request in pending)
            {
                request.Status = "CANCELLED";
                request.Reason = productCode is null ? "Mã sản phẩm đã được gỡ" : "Mã sản phẩm đã đổi";
                request.DecidedAt = time.GetUtcNow();
            }
        }

        workType.Code = code;
        workType.Name = dto.Name.Trim();
        workType.Description = NormalizeOptional(dto.Description);
        workType.ProductCode = productCode;
        workType.UpdatedAt = time.GetUtcNow();

        try
        {
            await db.SaveChangesAsync(cancellationToken);
            db.WorkTypeKpis.AddRange(newMappings);
            await db.SaveChangesAsync(cancellationToken);
            if (transaction is not null) await transaction.CommitAsync(cancellationToken);
        }
        catch (DbUpdateException ex) when (IsProductCodeUniqueViolation(ex))
        {
            throw new ConflictException($"Mã sản phẩm '{productCode}' đã được gán cho loại công việc khác.");
        }

        if (transaction is not null) await transaction.DisposeAsync();
        await RecordAuditLogAsync("UPDATE_WORK_TYPE", id);

        return await GetRequiredWorkTypeAsync(id, cancellationToken);
    }

    public async Task ChangeStatusAsync(
        Guid id,
        WorkTypeStatusDto dto,
        CancellationToken cancellationToken = default)
    {
        var status = EnumApiFormat.ParseRequiredEnum<RecordStatus>(dto.Status, "status");

        await using var transaction = await WorkTypeTransaction.LockAsync(db, id, cancellationToken);
        var workType = await db.WorkTypes.SingleOrDefaultAsync(w => w.Id == id, cancellationToken)
            ?? throw new NotFoundException("WorkType", id);

        workType.Status = status;
        workType.UpdatedAt = DateTimeOffset.UtcNow;

        await db.SaveChangesAsync(cancellationToken);
        if (transaction is not null) await transaction.CommitAsync(cancellationToken);
        await RecordAuditLogAsync("CHANGE_WORK_TYPE_STATUS", id);
    }

    public async Task DeleteWorkTypeAsync(
        Guid id,
        CancellationToken cancellationToken = default)
    {
        await using var transaction = await WorkTypeTransaction.LockAsync(db, id, cancellationToken);
        var workType = await db.WorkTypes
            .Include(w => w.WorkTypeKpis)
            .SingleOrDefaultAsync(w => w.Id == id, cancellationToken)
            ?? throw new NotFoundException("WorkType", id);

        var hasWorks = await db.Works.AnyAsync(w => w.WorkTypeId == id, cancellationToken);
        if (hasWorks || await db.WorkTypeMultiplierRequests.AnyAsync(r => r.WorkTypeId == id, cancellationToken))
        {
            throw new ConflictException("Không thể xóa loại công việc đã phát sinh công việc thực tế. Vui lòng chuyển trạng thái sang Lưu trữ (Archived).");
        }

        db.WorkTypeKpis.RemoveRange(workType.WorkTypeKpis);
        db.WorkTypes.Remove(workType);
        await db.SaveChangesAsync(cancellationToken);
        if (transaction is not null) await transaction.CommitAsync(cancellationToken);

        await RecordAuditLogAsync("DELETE_WORK_TYPE", id);
    }

    private async Task EnsureCodeUniqueAsync(string code, Guid? excludeId, CancellationToken cancellationToken)
    {
        var exists = await db.WorkTypes.AnyAsync(
            w => w.Code == code && (!excludeId.HasValue || w.Id != excludeId.Value),
            cancellationToken);
        if (exists)
        {
            throw new ConflictException($"Mã loại công việc '{code}' đã tồn tại.");
        }
    }

    private async Task EnsureProductCodeUniqueAsync(string? productCode, Guid? excludeId, CancellationToken cancellationToken)
    {
        if (productCode is null)
        {
            return;
        }

        var exists = await db.WorkTypes.AnyAsync(
            w => w.ProductCode == productCode && (!excludeId.HasValue || w.Id != excludeId.Value),
            cancellationToken);
        if (exists)
        {
            throw new ConflictException($"Mã sản phẩm '{productCode}' đã được gán cho loại công việc khác.");
        }
    }

    /// <summary>Catches the race the pre-check in <see cref="EnsureProductCodeUniqueAsync"/> cannot close.</summary>
    private static bool IsProductCodeUniqueViolation(DbUpdateException ex) =>
        PostgresConflict.IsUniqueViolation(ex)
        && ex.InnerException is Npgsql.PostgresException { ConstraintName: "uq_work_type_product_code" };

    private async Task EnsureKpisActiveAsync(List<Guid> kpiIds, CancellationToken cancellationToken)
    {
        var activeCount = await db.KpiDefinitions.CountAsync(
            k => kpiIds.Contains(k.Id) && k.Status == KpiStatus.Active,
            cancellationToken);

        if (activeCount != kpiIds.Count)
        {
            throw new BusinessRuleException(
                ErrorCodes.ValidationError,
                "Một hoặc nhiều KPI được chọn không tồn tại hoặc không ở trạng thái hoạt động (Active).");
        }
    }

    private List<WorkTypeKpi> ReconcileMappings(
        WorkType workType, List<WorkTypeKpiItemDto> items, string? oldProductCode, string? productCode,
        DateOnly today, DateTimeOffset now)
    {
        var existing = workType.WorkTypeKpis.ToList();
        if (oldProductCode is not null && productCode is null) return [];
        var desired = items.ToDictionary(k => (k.KpiDefinitionId, k.EffectiveFrom));
        var additions = new List<WorkTypeKpi>();
        var original = existing.Select(k => (k.KpiDefinitionId, k.EffectiveFrom, k.EffectiveTo, k.Multiplier)).ToList();
        var productChanged = oldProductCode != productCode;

        foreach (var old in existing)
        {
            if (old.EffectiveTo < today) continue;
            if (!desired.Remove((old.KpiDefinitionId, old.EffectiveFrom), out var item))
            {
                if (old.EffectiveFrom > today) db.WorkTypeKpis.Remove(old);
                else old.EffectiveTo = old.EffectiveFrom == today ? today : today.AddDays(-1);
                continue;
            }

            if (oldProductCode is not null && !productChanged && old.Multiplier != item.Multiplier)
                throw new ConflictException("Hệ số sản phẩm phải được thay đổi qua đề xuất duyệt.");
            var multiplier = productChanged && productCode is not null ? 1m :
                oldProductCode is not null ? old.Multiplier : item.Multiplier;
            var changed = old.IsRequired != item.IsRequired || old.Multiplier != multiplier || old.EffectiveTo != item.EffectiveTo;
            if (!changed) continue;
            if (old.EffectiveFrom < today)
            {
                if (item.EffectiveTo < today) throw new ValidationException("Ngày kết thúc mới không được trước ngày thay đổi.");
                old.EffectiveTo = today.AddDays(-1);
                old.UpdatedAt = now;
                additions.Add(new WorkTypeKpi
                {
                    Id = Guid.NewGuid(),
                    WorkTypeId = workType.Id,
                    KpiDefinitionId = old.KpiDefinitionId,
                    IsRequired = item.IsRequired,
                    Multiplier = multiplier,
                    EffectiveFrom = today,
                    EffectiveTo = item.EffectiveTo,
                    UpdatedAt = now,
                });
            }
            else
            {
                old.IsRequired = item.IsRequired;
                old.Multiplier = multiplier;
                old.EffectiveTo = item.EffectiveTo;
                old.UpdatedAt = now;
            }
        }

        foreach (var item in desired.Values)
        {
            // Legacy payloads may include immutable expired mappings.
            if (item.EffectiveTo < today && existing.Any(k => k.KpiDefinitionId == item.KpiDefinitionId && k.EffectiveFrom == item.EffectiveFrom)) continue;
            if (item.EffectiveTo < today) throw new ValidationException("Không thể tạo liên kết đã hết hiệu lực.");
            if (oldProductCode is not null && !productChanged &&
                (item.Multiplier != 1m || original.Any(k => k.KpiDefinitionId == item.KpiDefinitionId &&
                    k.EffectiveFrom <= (item.EffectiveTo ?? DateOnly.MaxValue) && item.EffectiveFrom <= (k.EffectiveTo ?? DateOnly.MaxValue) &&
                    k.Multiplier != item.Multiplier)))
                throw new ConflictException("Hệ số sản phẩm phải được thay đổi qua đề xuất duyệt.");
            additions.Add(new WorkTypeKpi
            {
                Id = Guid.NewGuid(),
                WorkTypeId = workType.Id,
                KpiDefinitionId = item.KpiDefinitionId,
                IsRequired = item.IsRequired,
                Multiplier = productCode is null ? item.Multiplier : 1m,
                EffectiveFrom = item.EffectiveFrom,
                EffectiveTo = item.EffectiveTo,
                UpdatedAt = now,
            });
        }

        var result = existing.Where(k => db.Entry(k).State != EntityState.Deleted).Concat(additions);
        foreach (var group in result.GroupBy(k => k.KpiDefinitionId))
        {
            var ordered = group.OrderBy(k => k.EffectiveFrom).ToList();
            for (var i = 1; i < ordered.Count; i++)
            {
                if (!ordered[i - 1].EffectiveTo.HasValue || ordered[i - 1].EffectiveTo >= ordered[i].EffectiveFrom)
                    throw new ValidationException("Các khoảng hiệu lực của cùng KPI không được chồng lấn.");
            }
        }

        return additions;
    }

    private static void ValidateKpiDateRanges(List<WorkTypeKpiItemDto> kpis)
    {
        if (kpis is null || kpis.Count == 0)
        {
            return;
        }

        var duplicateKpi = kpis.GroupBy(k => (k.KpiDefinitionId, k.EffectiveFrom)).FirstOrDefault(g => g.Count() > 1);
        if (duplicateKpi is not null)
        {
            throw new ValidationException("Danh sách chứa hai liên kết KPI cùng ngày bắt đầu.");
        }

        foreach (var kpi in kpis)
        {
            if (kpi.KpiDefinitionId == Guid.Empty)
            {
                throw new ValidationException("KpiDefinitionId không được để trống.");
            }

            if (kpi.EffectiveFrom == default)
            {
                throw new ValidationException("Ngày bắt đầu hiệu lực là bắt buộc.");
            }

            if (kpi.Multiplier < 0.0001m || kpi.Multiplier > 10m || decimal.Round(kpi.Multiplier, 4) != kpi.Multiplier)
            {
                throw new ValidationException("Hệ số phải từ 0.0001 đến 10 và tối đa bốn chữ số thập phân.");
            }

            if (kpi.EffectiveTo.HasValue && kpi.EffectiveTo.Value < kpi.EffectiveFrom)
            {
                throw new ValidationException($"Ngày kết thúc ({kpi.EffectiveTo:yyyy-MM-dd}) không được nhỏ hơn ngày bắt đầu ({kpi.EffectiveFrom:yyyy-MM-dd}).");
            }
        }

        foreach (var group in kpis.GroupBy(k => k.KpiDefinitionId))
        {
            var ordered = group.OrderBy(k => k.EffectiveFrom).ToList();
            for (var i = 1; i < ordered.Count; i++)
                if (!ordered[i - 1].EffectiveTo.HasValue || ordered[i - 1].EffectiveTo >= ordered[i].EffectiveFrom)
                    throw new ValidationException("Các khoảng hiệu lực của cùng KPI không được chồng lấn.");
        }
    }

    private Task RecordAuditLogAsync(string action, Guid entityId)
    {
        LogWorkTypeAudit(logger, action, entityId, null);
        return Task.CompletedTask;
    }

    private async Task<WorkTypeDetailDto> GetRequiredWorkTypeAsync(Guid id, CancellationToken cancellationToken)
    {
        return await GetWorkTypeByIdAsync(id, cancellationToken)
            ?? throw new NotFoundException("WorkType", id);
    }

    private static void ValidateInput(string code, string name)
    {
        if (string.IsNullOrWhiteSpace(code) || code.Trim().Length > 50)
        {
            throw new ValidationException("Mã loại công việc là bắt buộc và tối đa 50 ký tự.");
        }

        if (string.IsNullOrWhiteSpace(name) || name.Trim().Length > 200)
        {
            throw new ValidationException("Tên loại công việc là bắt buộc và tối đa 200 ký tự.");
        }
    }

    private static string? NormalizeOptional(string? value) =>
        string.IsNullOrWhiteSpace(value) ? null : value.Trim();
}
