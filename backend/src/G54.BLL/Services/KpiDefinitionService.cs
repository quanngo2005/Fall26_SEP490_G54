using System.Linq.Expressions;
using G54.BLL.Common;
using G54.BLL.Common.Constants;
using G54.BLL.Common.Exceptions;
using G54.BLL.Common.Extensions;
using G54.BLL.Common.Models;
using G54.BLL.Dtos.KpiDefinition;
using G54.DAL;
using G54.DAL.Entities;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;

namespace G54.BLL.Services;

public sealed partial class KpiDefinitionService(
    AppDbContext db,
    TimeProvider? timeProvider = null,
    INotifier? notifier = null) : IKpiDefinitionService
{
    private readonly TimeProvider time = timeProvider ?? TimeProvider.System;

    /// <summary>
    /// Transitions open to the status endpoint. A pending KPI leaves that state only through approve or reject, so it
    /// is never activated by a plain status change.
    /// </summary>
    private static readonly Dictionary<KpiStatus, KpiStatus[]> AllowedTransitions = new()
    {
        [KpiStatus.Draft] = [KpiStatus.PendingApproval, KpiStatus.Archived],
        [KpiStatus.PendingApproval] = [KpiStatus.Archived],
        [KpiStatus.Rejected] = [KpiStatus.PendingApproval, KpiStatus.Archived],
        [KpiStatus.Active] = [KpiStatus.Inactive, KpiStatus.Archived],
        [KpiStatus.Inactive] = [KpiStatus.Active, KpiStatus.Archived],
        [KpiStatus.Archived] = [],
    };

    private static readonly Expression<Func<KpiDefinition, KpiDefinitionDto>> ToDto = kpi => new KpiDefinitionDto(
        kpi.Id,
        kpi.KpiGroupId,
        kpi.KpiGroup.Name,
        kpi.Code,
        kpi.Name,
        kpi.Description,
        kpi.Formula,
        kpi.Unit,
        kpi.AggregationType.ToEnumString(),
        kpi.Direction.ToEnumString(),
        kpi.MaxAchievementPercent,
        kpi.Status.ToEnumString(),
        kpi.UpdatedAt,
        kpi.Status == KpiStatus.Rejected ? kpi.RejectReason : null,
        kpi.RequestNote,
        kpi.RequestedBy,
        kpi.CreditRole.ToEnumString(),
        kpi.DataSource.ToEnumString(),
        kpi.ProductName,
        kpi.BaselineValue,
        kpi.JobPositions.OrderBy(position => position.Code)
            .Select(position => new KpiJobPositionDto(position.Id, position.Code, position.Title))
            .ToList(),
        kpi.EffectiveFromPeriod == null
            ? null
            : new KpiPeriodRefDto(kpi.EffectiveFromPeriod.Id, kpi.EffectiveFromPeriod.Code, kpi.EffectiveFromPeriod.Name, kpi.EffectiveFromPeriod.StartDate, kpi.EffectiveFromPeriod.EndDate),
        kpi.EffectiveToPeriod == null
            ? null
            : new KpiPeriodRefDto(kpi.EffectiveToPeriod.Id, kpi.EffectiveToPeriod.Code, kpi.EffectiveToPeriod.Name, kpi.EffectiveToPeriod.StartDate, kpi.EffectiveToPeriod.EndDate),
        kpi.SubmittedAt,
        kpi.AllowIncentive,
        kpi.StandardPoints,
        kpi.PointsPerUnit,
        kpi.ConversionBasis,
        kpi.UnitSize,
        null,
        false,
        null);

    public async Task<PagedResult<KpiDefinitionDto>> GetKpisAsync(
        KpiFilterDto filter,
        CancellationToken cancellationToken = default)
    {
        var page = Math.Max(filter.Page, 1);
        var pageSize = Math.Clamp(filter.PageSize, 1, 100);
        var status = EnumApiFormat.ParseEnum<KpiStatus>(filter.Status, "status");
        var aggregationType = EnumApiFormat.ParseEnum<KpiAggregationType>(filter.AggregationType, "aggregationType");
        var creditRole = EnumApiFormat.ParseEnum<KpiCreditRole>(filter.CreditRole, "creditRole");
        var dataSource = EnumApiFormat.ParseEnum<KpiDataSource>(filter.DataSource, "dataSource");
        var query = db.KpiDefinitions.AsNoTracking().AsQueryable();

        if (!string.IsNullOrWhiteSpace(filter.Keyword))
        {
            // ILike is PostgreSQL's case-insensitive LIKE; the user's text is escaped so % and _ match literally.
            var pattern = LikePattern.Contains(filter.Keyword.Trim());
            query = query.Where(kpi =>
                EF.Functions.ILike(kpi.Code, pattern, LikePattern.Escape) ||
                EF.Functions.ILike(kpi.Name, pattern, LikePattern.Escape) ||
                (kpi.Description != null && EF.Functions.ILike(kpi.Description, pattern, LikePattern.Escape)));
        }

        if (status.HasValue)
        {
            query = query.Where(kpi => kpi.Status == status.Value);
        }

        if (filter.KpiGroupId.HasValue)
        {
            query = query.Where(kpi => kpi.KpiGroupId == filter.KpiGroupId.Value);
        }

        if (aggregationType.HasValue)
        {
            query = query.Where(kpi => kpi.AggregationType == aggregationType.Value);
        }

        if (creditRole.HasValue)
        {
            query = query.Where(kpi => kpi.CreditRole == creditRole.Value);
        }

        if (dataSource.HasValue)
        {
            query = query.Where(kpi => kpi.DataSource == dataSource.Value);
        }

        if (filter.JobPositionId.HasValue)
        {
            query = query.Where(kpi => kpi.JobPositions.Any(position => position.Id == filter.JobPositionId.Value));
        }

        if (filter.EffectiveAtPeriodId.HasValue)
        {
            query = await FilterInForceAsync(query, filter.EffectiveAtPeriodId.Value, cancellationToken);
        }

        var totalCount = await query.CountAsync(cancellationToken);
        var items = await query
            .OrderBy(kpi => kpi.ProductName == null)
            .ThenBy(kpi => kpi.ProductName)
            .ThenBy(kpi => kpi.Code)
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .Select(ToDto)
            .ToListAsync(cancellationToken);

        var enriched = await EnrichDeactivationStateAsync(items, cancellationToken);
        return new PagedResult<KpiDefinitionDto>(enriched, totalCount, page, pageSize);
    }

    public async Task<KpiDefinitionDto?> GetKpiByIdAsync(Guid id, CancellationToken cancellationToken = default)
    {
        var dto = await db.KpiDefinitions
            .AsNoTracking()
            .Where(kpi => kpi.Id == id)
            .Select(ToDto)
            .SingleOrDefaultAsync(cancellationToken);
        if (dto is null)
        {
            return null;
        }

        var enriched = await EnrichDeactivationStateAsync([dto], cancellationToken);
        return enriched[0];
    }

    public Task<List<KpiGroupOptionDto>> GetGroupOptionsAsync(CancellationToken cancellationToken = default)
    {
        return db.KpiGroups
            .AsNoTracking()
            .Where(group => group.Status == KpiStatus.Active)
            .OrderBy(group => group.Code)
            .Select(group => new KpiGroupOptionDto(group.Id, group.Code, group.Name))
            .ToListAsync(cancellationToken);
    }

    public Task<KpiDefinitionDto> CreateKpiAsync(
        KpiDefinitionSaveDto dto,
        CancellationToken cancellationToken = default) =>
        CreateDraftAsync(dto, null, null, cancellationToken);

    public async Task<KpiDefinitionDto> CreateDirectAsync(
        Guid accountId,
        KpiDefinitionSaveDto dto,
        CancellationToken cancellationToken = default)
    {
        await ResolveEmployeeIdAsync(accountId, cancellationToken);
        return await CreateCoreAsync(dto, null, null, KpiStatus.Active, cancellationToken);
    }

    public async Task<KpiDefinitionDto> RequestKpiAsync(
        Guid accountId,
        KpiRequestDto dto,
        CancellationToken cancellationToken = default)
    {
        var requesterId = await ResolveEmployeeIdAsync(accountId, cancellationToken);

        var maxNote = MaxLength(nameof(KpiDefinition.RequestNote));
        var note = dto.RequestNote?.Trim() ?? string.Empty;
        if (dto.Kpi is null || note.Length == 0 || note.Length > maxNote)
        {
            throw new ValidationException($"Thông tin KPI và lý do yêu cầu là bắt buộc; lý do tối đa {maxNote} ký tự.");
        }

        return await CreateDraftAsync(dto.Kpi, requesterId, note, cancellationToken);
    }

    public Task<KpiDefinitionDto> UpdateKpiAsync(
        Guid id,
        KpiDefinitionSaveDto dto,
        CancellationToken cancellationToken = default) =>
        UpdateCoreAsync(id, dto, approverAccountId: null, cancellationToken);

    public Task<KpiDefinitionDto> UpdateDirectAsync(
        Guid accountId,
        Guid id,
        KpiDefinitionSaveDto dto,
        CancellationToken cancellationToken = default) =>
        UpdateCoreAsync(id, dto, approverAccountId: accountId, cancellationToken);

    private async Task<KpiDefinitionDto> UpdateCoreAsync(
        Guid id,
        KpiDefinitionSaveDto dto,
        Guid? approverAccountId,
        CancellationToken cancellationToken)
    {
        Guid? approverId = approverAccountId.HasValue
            ? await ResolveEmployeeIdAsync(approverAccountId.Value, cancellationToken)
            : null;
        var autoApprove = approverId.HasValue;
        var (aggregationType, direction) = Validate(dto);
        var kpi = await db.KpiDefinitions.Include(item => item.JobPositions).SingleOrDefaultAsync(item => item.Id == id, cancellationToken)
            ?? throw new NotFoundException("KPI Definition", id);

        if (autoApprove)
        {
            if (kpi.Status == KpiStatus.Archived)
            {
                throw new ConflictException("KPI đã lưu trữ nên không thể chỉnh sửa.");
            }
        }
        else if (kpi.Status == KpiStatus.PendingApproval)
        {
            // The approver must see what was submitted.
            throw new ConflictException("KPI đang chờ duyệt (Pending approval) nên không thể chỉnh sửa.");
        }

        var code = dto.Code.Trim();
        await EnsureCodeUniqueAsync(code, id, cancellationToken);
        await EnsureGroupExistsAsync(dto.KpiGroupId, cancellationToken);
        var catalog = await ValidateCatalogAsync(dto, kpi, cancellationToken);

        var removedPositionIds = kpi.JobPositions.Select(position => position.Id)
            .Except(catalog.JobPositions.Select(position => position.Id))
            .ToList();
        if (removedPositionIds.Count > 0)
        {
            var profileCodes = await db.EvaluationProfiles.AsNoTracking()
                .Where(profile => removedPositionIds.Contains(profile.JobPositionId)
                    && (profile.Status == EvaluationProfileStatus.Draft
                        || profile.Status == EvaluationProfileStatus.Active
                        || profile.Status == EvaluationProfileStatus.PendingApproval)
                    && profile.EvaluationProfileItems.Any(item => item.KpiDefinitionId == id))
                .Select(profile => profile.Code)
                .Distinct()
                .OrderBy(profileCode => profileCode)
                .ToListAsync(cancellationToken);
            if (profileCodes.Count > 0)
            {
                throw new ConflictException(
                    $"Không thể gỡ vị trí khỏi KPI '{kpi.Code}' vì KPI đang được dùng trong hồ sơ đánh giá {string.Join(", ", profileCodes)}.",
                    ErrorCodes.KpiPositionInUse);
            }
        }

        var conversionBasis = ParseConversionBasis(dto.ConversionBasis) ?? kpi.ConversionBasis;
        var unitSize = dto.UnitSize ?? kpi.UnitSize;
        var pointsPerUnit = dto.PointsPerUnit ?? kpi.PointsPerUnit;
        var conversionChanged = conversionBasis != kpi.ConversionBasis
            || unitSize != kpi.UnitSize
            || pointsPerUnit != kpi.PointsPerUnit;
        if (conversionChanged && await db.WorkResultItems.AsNoTracking()
                .AnyAsync(item => item.ActualProgress.TargetAssignment.KpiDefinitionId == id, cancellationToken))
        {
            throw new ConflictException("KPI đã có kết quả ghi nhận nên không thể đổi cách quy đổi điểm.");
        }

        kpi.KpiGroupId = dto.KpiGroupId;
        kpi.Code = code;
        kpi.Name = dto.Name.Trim();
        kpi.Description = NormalizeOptional(dto.Description);
        kpi.Formula = NormalizeOptional(dto.Formula);
        kpi.Unit = dto.Unit.Trim();
        kpi.AggregationType = aggregationType;
        kpi.Direction = direction;
        kpi.MaxAchievementPercent = dto.MaxAchievementPercent;
        kpi.AllowIncentive = dto.AllowIncentive;
        kpi.StandardPoints = dto.StandardPoints;
        kpi.PointsPerUnit = pointsPerUnit;
        kpi.ConversionBasis = conversionBasis;
        kpi.UnitSize = unitSize;
        ApplyCatalog(kpi, dto, catalog);
        var notifyApproved = false;
        if (autoApprove && kpi.Status is KpiStatus.Draft or KpiStatus.PendingApproval or KpiStatus.Rejected)
        {
            notifyApproved = kpi.SubmittedBy.HasValue || kpi.RequestedBy.HasValue;
            kpi.Status = KpiStatus.Active;
            kpi.RejectReason = null;
        }
        kpi.UpdatedAt = time.GetUtcNow();

        await SaveAsync(code, cancellationToken);
        if (notifyApproved && approverId.HasValue)
        {
            await TellMakerAsync(kpi, approverId.Value, approved: true, cancellationToken);
        }
        return await GetRequiredKpiAsync(id, cancellationToken);
    }

    public async Task ChangeStatusAsync(
        Guid accountId,
        Guid id,
        KpiStatusDto dto,
        CancellationToken cancellationToken = default)
    {
        var target = EnumApiFormat.ParseRequiredEnum<KpiStatus>(dto.Status, "status");

        var kpi = await db.KpiDefinitions.SingleOrDefaultAsync(item => item.Id == id, cancellationToken)
            ?? throw new NotFoundException("KPI Definition", id);

        if (kpi.Status == target)
        {
            return;
        }

        if (!AllowedTransitions[kpi.Status].Contains(target))
        {
            throw new ConflictException(
                $"Không thể chuyển KPI từ {kpi.Status.ToEnumString()} sang {target.ToEnumString()}.");
        }

        if (target == KpiStatus.PendingApproval)
        {
            kpi.SubmittedBy = await ResolveEmployeeIdAsync(accountId, cancellationToken);
            kpi.SubmittedAt = time.GetUtcNow();
            kpi.RejectReason = null;
        }

        kpi.Status = target;
        kpi.UpdatedAt = time.GetUtcNow();
        await db.SaveChangesAsync(cancellationToken);
    }

    public async Task<BatchSubmitResultDto> SubmitBatchAsync(
        Guid accountId,
        SubmitBatchRequestDto dto,
        CancellationToken cancellationToken = default)
    {
        var ids = BatchSubmitHelper.NormalizeAndValidateIds(dto);
        var makerEmployeeId = await ResolveEmployeeIdAsync(accountId, cancellationToken);
        var kpis = await db.KpiDefinitions
            .Where(item => ids.Contains(item.Id))
            .ToDictionaryAsync(item => item.Id, cancellationToken);

        var valid = new List<KpiDefinition>();
        var failed = new List<BatchSubmitFailureDto>();

        foreach (var id in ids)
        {
            if (!kpis.TryGetValue(id, out var kpi))
            {
                failed.Add(new BatchSubmitFailureDto(id, null, "Không tìm thấy KPI."));
                continue;
            }

            if (kpi.Status is not (KpiStatus.Draft or KpiStatus.Rejected))
            {
                failed.Add(new BatchSubmitFailureDto(
                    id,
                    kpi.Code,
                    $"Không thể gửi duyệt KPI từ trạng thái {kpi.Status.ToEnumString()}."));
                continue;
            }

            valid.Add(kpi);
        }

        if (valid.Count > 0)
        {
            var now = time.GetUtcNow();
            await using var transaction = await BatchSubmitHelper.BeginTransactionAsync(db, cancellationToken);
            foreach (var kpi in valid)
            {
                kpi.SubmittedBy = makerEmployeeId;
                kpi.SubmittedAt = now;
                kpi.RejectReason = null;
                kpi.Status = KpiStatus.PendingApproval;
                kpi.UpdatedAt = now;
            }

            await db.SaveChangesAsync(cancellationToken);
            if (transaction is not null)
            {
                await transaction.CommitAsync(cancellationToken);
            }

            await BatchSubmitHelper.NotifyBranchManagersAsync(
                db,
                notifier,
                makerEmployeeId,
                recipients => AutomaticNotifications.KpisBatchSubmitted(valid, makerEmployeeId, recipients),
                cancellationToken);
        }

        var succeededIds = valid.Select(kpi => kpi.Id).ToList();
        return new BatchSubmitResultDto(succeededIds.Count, failed.Count, succeededIds, failed);
    }

    public async Task<BatchSubmitResultDto> ApproveBatchAsync(
        Guid accountId,
        SubmitBatchRequestDto dto,
        CancellationToken cancellationToken = default)
    {
        var ids = BatchSubmitHelper.NormalizeAndValidateIds(dto?.Ids, "duyệt");
        var approverId = await ResolveEmployeeIdAsync(accountId, cancellationToken);
        var kpis = await db.KpiDefinitions
            .Where(item => ids.Contains(item.Id))
            .ToDictionaryAsync(item => item.Id, cancellationToken);

        var valid = new List<KpiDefinition>();
        var failed = new List<BatchSubmitFailureDto>();

        foreach (var id in ids)
        {
            if (!kpis.TryGetValue(id, out var kpi))
            {
                failed.Add(new BatchSubmitFailureDto(id, null, "Không tìm thấy KPI."));
                continue;
            }

            if (kpi.Status is not (KpiStatus.Draft or KpiStatus.Rejected or KpiStatus.PendingApproval))
            {
                failed.Add(new BatchSubmitFailureDto(
                    id,
                    kpi.Code,
                    $"Không thể duyệt KPI từ trạng thái {kpi.Status.ToEnumString()}."));
                continue;
            }

            if (kpi.Status == KpiStatus.PendingApproval && kpi.SubmittedBy == approverId)
            {
                failed.Add(new BatchSubmitFailureDto(
                    id,
                    kpi.Code,
                    "Bạn đã gửi KPI này nên không thể tự duyệt."));
                continue;
            }

            valid.Add(kpi);
        }

        if (valid.Count > 0)
        {
            var now = time.GetUtcNow();
            await using var transaction = await BatchSubmitHelper.BeginTransactionAsync(db, cancellationToken);
            foreach (var kpi in valid)
            {
                kpi.Status = KpiStatus.Active;
                kpi.RejectReason = null;
                kpi.UpdatedAt = now;
            }

            await db.SaveChangesAsync(cancellationToken);
            if (transaction is not null)
            {
                await transaction.CommitAsync(cancellationToken);
            }

            foreach (var kpi in valid)
            {
                await TellMakerAsync(kpi, approverId, approved: true, cancellationToken);
            }
        }

        var succeededIds = valid.Select(kpi => kpi.Id).ToList();
        return new BatchSubmitResultDto(succeededIds.Count, failed.Count, succeededIds, failed);
    }

    public async Task<BatchSubmitResultDto> RejectBatchAsync(
        Guid accountId,
        RejectKpiBatchRequestDto dto,
        CancellationToken cancellationToken = default)
    {
        var ids = BatchSubmitHelper.NormalizeAndValidateIds(dto?.Ids, "từ chối");
        var maxReason = MaxLength(nameof(KpiDefinition.RejectReason));
        var reason = dto?.Reason?.Trim() ?? string.Empty;
        if (reason.Length == 0 || reason.Length > maxReason)
        {
            throw new ValidationException($"Lý do từ chối là bắt buộc và tối đa {maxReason} ký tự.");
        }

        var approverId = await ResolveEmployeeIdAsync(accountId, cancellationToken);
        var kpis = await db.KpiDefinitions
            .Where(item => ids.Contains(item.Id))
            .ToDictionaryAsync(item => item.Id, cancellationToken);

        var valid = new List<KpiDefinition>();
        var failed = new List<BatchSubmitFailureDto>();

        foreach (var id in ids)
        {
            if (!kpis.TryGetValue(id, out var kpi))
            {
                failed.Add(new BatchSubmitFailureDto(id, null, "Không tìm thấy KPI."));
                continue;
            }

            if (kpi.Status != KpiStatus.PendingApproval)
            {
                failed.Add(new BatchSubmitFailureDto(
                    id,
                    kpi.Code,
                    $"Chỉ KPI đang chờ duyệt mới có thể từ chối (hiện tại {kpi.Status.ToEnumString()})."));
                continue;
            }

            if (kpi.SubmittedBy == approverId)
            {
                failed.Add(new BatchSubmitFailureDto(
                    id,
                    kpi.Code,
                    "Bạn đã gửi KPI này nên không thể tự từ chối."));
                continue;
            }

            valid.Add(kpi);
        }

        if (valid.Count > 0)
        {
            var now = time.GetUtcNow();
            await using var transaction = await BatchSubmitHelper.BeginTransactionAsync(db, cancellationToken);
            foreach (var kpi in valid)
            {
                kpi.Status = KpiStatus.Rejected;
                kpi.RejectReason = reason;
                kpi.UpdatedAt = now;
            }

            await db.SaveChangesAsync(cancellationToken);
            if (transaction is not null)
            {
                await transaction.CommitAsync(cancellationToken);
            }

            foreach (var kpi in valid)
            {
                await TellMakerAsync(kpi, approverId, approved: false, cancellationToken);
            }
        }

        var succeededIds = valid.Select(kpi => kpi.Id).ToList();
        return new BatchSubmitResultDto(succeededIds.Count, failed.Count, succeededIds, failed);
    }

    public async Task<BatchSubmitResultDto> ReactivateBatchAsync(
        Guid accountId,
        ReactivateKpiBatchRequestDto dto,
        CancellationToken cancellationToken = default)
    {
        var ids = BatchSubmitHelper.NormalizeAndValidateIds(dto?.Ids, "kích hoạt lại");
        _ = await ResolveEmployeeIdAsync(accountId, cancellationToken);
        var currentQuarter = await ResolveCurrentQuarterAsync(cancellationToken)
            ?? throw new ConflictException("Không xác định được quý hiện tại để kích hoạt lại KPI.");

        if (dto?.EffectiveToPeriodId is { } toPeriodId)
        {
            var toPeriod = await db.EvaluationPeriods.AsNoTracking()
                .SingleOrDefaultAsync(period => period.Id == toPeriodId, cancellationToken)
                ?? throw new ValidationException("Kỳ kết thúc áp dụng không tồn tại.");

            if (toPeriod.PeriodType != PeriodType.Quarter)
            {
                throw new ValidationException("Kỳ kết thúc áp dụng phải là kỳ quý.");
            }

            if (toPeriod.Status is PeriodStatus.Locked or PeriodStatus.Closed)
            {
                throw new ValidationException("Không chọn kỳ đã khóa (MSG27).");
            }

            if (toPeriod.StartDate < currentQuarter.StartDate)
            {
                throw new ValidationException("Đến kỳ phải lớn hơn hoặc bằng quý hiện tại (MSG27).");
            }
        }

        var kpis = await db.KpiDefinitions
            .Where(item => ids.Contains(item.Id))
            .ToDictionaryAsync(item => item.Id, cancellationToken);

        var valid = new List<KpiDefinition>();
        var failed = new List<BatchSubmitFailureDto>();

        foreach (var id in ids)
        {
            if (!kpis.TryGetValue(id, out var kpi))
            {
                failed.Add(new BatchSubmitFailureDto(id, null, "Không tìm thấy KPI."));
                continue;
            }

            if (kpi.Status != KpiStatus.Inactive)
            {
                failed.Add(new BatchSubmitFailureDto(
                    id,
                    kpi.Code,
                    $"Chỉ KPI đang ngừng hoạt động mới có thể kích hoạt lại (hiện tại {kpi.Status.ToEnumString()})."));
                continue;
            }

            valid.Add(kpi);
        }

        if (valid.Count > 0)
        {
            var now = time.GetUtcNow();
            await using var transaction = await BatchSubmitHelper.BeginTransactionAsync(db, cancellationToken);
            foreach (var kpi in valid)
            {
                kpi.Status = KpiStatus.Active;
                kpi.EffectiveFromPeriodId = currentQuarter.Id;
                kpi.EffectiveToPeriodId = dto?.EffectiveToPeriodId;
                kpi.UpdatedAt = now;
            }

            await db.SaveChangesAsync(cancellationToken);
            if (transaction is not null)
            {
                await transaction.CommitAsync(cancellationToken);
            }
        }

        var succeededIds = valid.Select(kpi => kpi.Id).ToList();
        return new BatchSubmitResultDto(succeededIds.Count, failed.Count, succeededIds, failed);
    }

    public async Task<BatchSubmitResultDto> DeactivateBatchAsync(
        Guid accountId,
        DeactivateKpiBatchRequestDto dto,
        CancellationToken cancellationToken = default)
    {
        var ids = BatchSubmitHelper.NormalizeAndValidateIds(dto?.Ids, "ngừng hiệu lực");
        var maxReason = MaxLength(nameof(KpiDefinition.RejectReason));
        var reason = dto?.Reason?.Trim() ?? string.Empty;
        if (reason.Length == 0 || reason.Length > maxReason)
        {
            throw new ValidationException($"Lý do ngừng hoạt động là bắt buộc và tối đa {maxReason} ký tự.");
        }

        var makerEmployeeId = await ResolveEmployeeIdAsync(accountId, cancellationToken);
        var currentQuarter = await ResolveCurrentQuarterAsync(cancellationToken)
            ?? throw new ConflictException("Không xác định được quý hiện tại để ngừng hiệu lực KPI.");

        var kpis = await db.KpiDefinitions
            .Include(item => item.EffectiveToPeriod)
            .Where(item => ids.Contains(item.Id))
            .ToDictionaryAsync(item => item.Id, cancellationToken);
        var futureTargets = await LoadFutureActiveTargetPeriodCodesAsync(ids, currentQuarter, cancellationToken);

        var valid = new List<KpiDefinition>();
        var failed = new List<BatchSubmitFailureDto>();

        foreach (var id in ids)
        {
            if (!kpis.TryGetValue(id, out var kpi))
            {
                failed.Add(new BatchSubmitFailureDto(id, null, "Không tìm thấy KPI."));
                continue;
            }

            if (kpi.Status != KpiStatus.Active)
            {
                failed.Add(new BatchSubmitFailureDto(
                    id,
                    kpi.Code,
                    $"Chỉ KPI đang hoạt động mới có thể ngừng từ kỳ tới (hiện tại {kpi.Status.ToEnumString()})."));
                continue;
            }

            if (kpi.EffectiveToPeriod is not null && kpi.EffectiveToPeriod.EndDate <= currentQuarter.EndDate)
            {
                failed.Add(new BatchSubmitFailureDto(
                    id,
                    kpi.Code,
                    $"KPI đã được đặt kết thúc tại kỳ {kpi.EffectiveToPeriod.Code}."));
                continue;
            }

            if (futureTargets.TryGetValue(id, out var periodCodes) && periodCodes.Count > 0)
            {
                failed.Add(new BatchSubmitFailureDto(
                    id,
                    kpi.Code,
                    $"KPI còn chỉ tiêu đang hiệu lực ở các kỳ tiếp theo trong năm: {string.Join(", ", periodCodes)}."));
                continue;
            }

            valid.Add(kpi);
        }

        if (valid.Count > 0)
        {
            var now = time.GetUtcNow();
            await using var transaction = await BatchSubmitHelper.BeginTransactionAsync(db, cancellationToken);
            foreach (var kpi in valid)
            {
                kpi.EffectiveToPeriodId = currentQuarter.Id;
                kpi.UpdatedAt = now;
            }

            await db.SaveChangesAsync(cancellationToken);
            if (transaction is not null)
            {
                await transaction.CommitAsync(cancellationToken);
            }

            await BatchSubmitHelper.NotifyBranchManagersAsync(
                db,
                notifier,
                makerEmployeeId,
                recipients => AutomaticNotifications.KpisBatchDeactivated(
                    valid,
                    currentQuarter,
                    reason,
                    makerEmployeeId,
                    recipients),
                cancellationToken);
        }

        var succeededIds = valid.Select(kpi => kpi.Id).ToList();
        return new BatchSubmitResultDto(succeededIds.Count, failed.Count, succeededIds, failed);
    }

    public async Task ApproveKpiAsync(Guid accountId, Guid id, CancellationToken cancellationToken = default)
    {
        var approverId = await ResolveEmployeeIdAsync(accountId, cancellationToken);
        var kpi = await GetPendingKpiAsync(id, cancellationToken);
        EnsureApproverIsNotMaker(kpi, approverId);

        kpi.Status = KpiStatus.Active;
        kpi.RejectReason = null;
        kpi.UpdatedAt = time.GetUtcNow();
        await db.SaveChangesAsync(cancellationToken);
        await TellMakerAsync(kpi, approverId, approved: true, cancellationToken);
    }

    public async Task RejectKpiAsync(
        Guid accountId,
        Guid id,
        RejectKpiDto dto,
        CancellationToken cancellationToken = default)
    {
        var maxReason = MaxLength(nameof(KpiDefinition.RejectReason));
        var reason = dto.Reason?.Trim();
        if (string.IsNullOrEmpty(reason) || reason.Length > maxReason)
        {
            throw new ValidationException($"Lý do từ chối là bắt buộc và tối đa {maxReason} ký tự.");
        }

        var approverId = await ResolveEmployeeIdAsync(accountId, cancellationToken);
        var kpi = await GetPendingKpiAsync(id, cancellationToken);
        EnsureApproverIsNotMaker(kpi, approverId);

        kpi.Status = KpiStatus.Rejected;
        kpi.RejectReason = reason;
        kpi.UpdatedAt = time.GetUtcNow();
        await db.SaveChangesAsync(cancellationToken);
        await TellMakerAsync(kpi, approverId, approved: false, cancellationToken);
    }

    private Task<KpiDefinitionDto> CreateDraftAsync(
        KpiDefinitionSaveDto dto,
        Guid? requestedBy,
        string? requestNote,
        CancellationToken cancellationToken) =>
        CreateCoreAsync(dto, requestedBy, requestNote, KpiStatus.Draft, cancellationToken);

    private async Task<KpiDefinitionDto> CreateCoreAsync(
        KpiDefinitionSaveDto dto,
        Guid? requestedBy,
        string? requestNote,
        KpiStatus initialStatus,
        CancellationToken cancellationToken)
    {
        var (aggregationType, direction) = Validate(dto, requireCode: false);
        var code = string.IsNullOrWhiteSpace(dto.Code)
            ? (await SuggestCodeAsync(dto.Name, cancellationToken)).Code
            : dto.Code.Trim();
        await EnsureCodeUniqueAsync(code, null, cancellationToken);
        await EnsureGroupExistsAsync(dto.KpiGroupId, cancellationToken);
        var catalog = await ValidateCatalogAsync(dto, null, cancellationToken);

        var kpi = new KpiDefinition
        {
            Id = Guid.NewGuid(),
            KpiGroupId = dto.KpiGroupId,
            Code = code,
            Name = dto.Name.Trim(),
            Description = NormalizeOptional(dto.Description),
            Formula = NormalizeOptional(dto.Formula),
            Unit = dto.Unit.Trim(),
            AggregationType = aggregationType,
            Direction = direction,
            MaxAchievementPercent = dto.MaxAchievementPercent,
            AllowIncentive = dto.AllowIncentive,
            StandardPoints = dto.StandardPoints,
            PointsPerUnit = dto.PointsPerUnit ?? 1m,
            ConversionBasis = ParseConversionBasis(dto.ConversionBasis) ?? KpiValueSource.Count,
            UnitSize = dto.UnitSize ?? 1m,
            Status = initialStatus,
            RequestedBy = requestedBy,
            RequestNote = requestNote,
            UpdatedAt = time.GetUtcNow(),
        };
        ApplyCatalog(kpi, dto, catalog);

        db.KpiDefinitions.Add(kpi);
        await SaveAsync(code, cancellationToken);
        return await GetRequiredKpiAsync(kpi.Id, cancellationToken);
    }

    private async Task<KpiDefinition> GetPendingKpiAsync(Guid id, CancellationToken cancellationToken)
    {
        var kpi = await db.KpiDefinitions.SingleOrDefaultAsync(item => item.Id == id, cancellationToken)
            ?? throw new NotFoundException("KPI Definition", id);

        if (kpi.Status != KpiStatus.PendingApproval)
        {
            throw new ConflictException(
                $"Chỉ KPI đang chờ duyệt mới có thể duyệt hoặc từ chối (hiện tại {kpi.Status.ToEnumString()}).");
        }

        return kpi;
    }

    /// <summary>
    /// The approver must not be the one who sent the KPI for approval (the maker). The Branch Manager who requested the
    /// KPI only asked for it, so may approve it once the System Admin has completed and submitted it.
    /// </summary>
    private static void EnsureApproverIsNotMaker(KpiDefinition kpi, Guid approverId)
    {
        if (kpi.SubmittedBy == approverId)
        {
            throw new BusinessRuleException(
                ErrorCodes.MakerCannotBeChecker,
                statusCode: StatusCodes.Status422UnprocessableEntity);
        }
    }

    private int MaxLength(string property) =>
        db.Model.FindEntityType(typeof(KpiDefinition))?.FindProperty(property)?.GetMaxLength()
            ?? throw new InvalidOperationException($"{nameof(KpiDefinition)}.{property} has no maximum length.");

    private async Task<Guid> ResolveEmployeeIdAsync(Guid accountId, CancellationToken cancellationToken)
    {
        var employeeId = await db.Accounts.AsNoTracking()
            .Where(a => a.Id == accountId && !a.IsLocked && a.Employee.Status == EmployeeStatus.Active)
            .Select(a => (Guid?)a.EmployeeId)
            .SingleOrDefaultAsync(cancellationToken);

        return employeeId ?? throw new ForbiddenException();
    }

    private async Task EnsureCodeUniqueAsync(string code, Guid? excludeId, CancellationToken cancellationToken)
    {
        var exists = await db.KpiDefinitions.AnyAsync(
            kpi => kpi.Code == code && (!excludeId.HasValue || kpi.Id != excludeId.Value),
            cancellationToken);
        if (exists)
        {
            throw new ConflictException($"Mã KPI '{code}' đã tồn tại.");
        }
    }

    private async Task SaveAsync(string code, CancellationToken cancellationToken)
    {
        try
        {
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException ex) when (PostgresConflict.IsUniqueViolation(ex))
        {
            throw new ConflictException($"Mã KPI '{code}' đã tồn tại.");
        }
    }

    private async Task EnsureGroupExistsAsync(Guid groupId, CancellationToken cancellationToken)
    {
        if (!await db.KpiGroups.AnyAsync(group => group.Id == groupId, cancellationToken))
        {
            throw new NotFoundException("KPI Group", groupId);
        }
    }

    private async Task<KpiDefinitionDto> GetRequiredKpiAsync(Guid id, CancellationToken cancellationToken)
    {
        return await GetKpiByIdAsync(id, cancellationToken)
            ?? throw new NotFoundException("KPI Definition", id);
    }

    private static (KpiAggregationType AggregationType, KpiDirection Direction) Validate(KpiDefinitionSaveDto dto, bool requireCode = true)
    {
        if (dto.KpiGroupId == Guid.Empty || (requireCode && string.IsNullOrWhiteSpace(dto.Code)) || (dto.Code ?? string.Empty).Trim().Length > 50 ||
            string.IsNullOrWhiteSpace(dto.Name) || dto.Name.Trim().Length > 255 ||
            string.IsNullOrWhiteSpace(dto.Unit) || dto.Unit.Trim().Length > 50)
        {
            throw new ValidationException("Nhóm KPI, mã, tên và đơn vị là bắt buộc; mã tối đa 50, tên 255 và đơn vị 50 ký tự.");
        }

        var aggregationType = EnumApiFormat.ParseRequiredEnum<KpiAggregationType>(dto.AggregationType, "aggregationType");
        var direction = EnumApiFormat.ParseRequiredEnum<KpiDirection>(dto.Direction, "direction");

        if (dto.MaxAchievementPercent is not null and (< 105m or > 110m))
        {
            throw new ValidationException("Mức trần phải từ 105% đến 110% chỉ tiêu (vượt từ 5% đến 10%).");
        }

        return (aggregationType, direction);
    }

    /// <summary>The API value (COUNT / AMOUNT) as stored, or null when omitted.</summary>
    private static string? ParseConversionBasis(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return null;
        }

        var basis = value.Trim().ToUpperInvariant();
        return basis is KpiValueSource.Count or KpiValueSource.Amount
            ? basis
            : throw new ValidationException("Cách quy đổi điểm (conversionBasis) phải là COUNT hoặc AMOUNT.");
    }

    private static string? NormalizeOptional(string? value) =>
        string.IsNullOrWhiteSpace(value) ? null : value.Trim();
}
