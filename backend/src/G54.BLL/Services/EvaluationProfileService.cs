using System.Data;
using G54.BLL.Common.Constants;
using G54.BLL.Common.Exceptions;
using G54.BLL.Common.Extensions;
using G54.BLL.Common.Models;
using G54.BLL.Common.Validation;
using G54.BLL.Dtos.EvaluationProfile;
using G54.DAL;
using G54.DAL.Entities;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Microsoft.Extensions.Logging;

namespace G54.BLL.Services;

public sealed class EvaluationProfileService(
    AppDbContext db,
    ILogger<EvaluationProfileService> logger,
    INotifier? notifier = null,
    TimeProvider? timeProvider = null)
    : IEvaluationProfileService
{
    private const decimal RequiredTotalWeightPercent = 100m;
    private const int WeightScale = 4;
    private const int MaxTreeDepth = 3;

    private static readonly Action<ILogger, string, Guid, Exception?> LogProfileAudit =
        LoggerMessage.Define<string, Guid>(
            LogLevel.Information,
            new EventId(1, "EvaluationProfileAudit"),
            "EvaluationProfile audit: Action={Action}, EntityId={EntityId}");

    /// <summary>
    /// Transitions open to the status endpoint. A pending profile leaves that state only through approve or reject,
    /// so it is never activated by a plain status change.
    /// </summary>
    private static readonly Dictionary<EvaluationProfileStatus, EvaluationProfileStatus[]> AllowedTransitions = new()
    {
        [EvaluationProfileStatus.Draft] = [EvaluationProfileStatus.PendingApproval, EvaluationProfileStatus.Archived],
        [EvaluationProfileStatus.PendingApproval] = [EvaluationProfileStatus.Archived],
        [EvaluationProfileStatus.Rejected] = [EvaluationProfileStatus.PendingApproval, EvaluationProfileStatus.Archived],
        [EvaluationProfileStatus.Active] = [EvaluationProfileStatus.Inactive, EvaluationProfileStatus.Archived],
        [EvaluationProfileStatus.Inactive] = [EvaluationProfileStatus.Active, EvaluationProfileStatus.Archived],
        [EvaluationProfileStatus.Archived] = [],
    };

    public async Task<PagedResult<EvaluationProfileListItemDto>> GetProfilesAsync(
        EvaluationProfileFilterDto filter,
        CancellationToken cancellationToken = default)
    {
        var page = Math.Max(filter.Page, 1);
        var pageSize = Math.Clamp(filter.PageSize, 1, 100);
        var status = EnumApiFormat.ParseEnum<EvaluationProfileStatus>(filter.Status, "status");
        var query = db.EvaluationProfiles.AsNoTracking().AsQueryable();

        if (!string.IsNullOrWhiteSpace(filter.Keyword))
        {
            var keyword = filter.Keyword.Trim();
            query = query.Where(p => p.Code.Contains(keyword) || p.Name.Contains(keyword));
        }

        if (status.HasValue)
        {
            var profileStatus = status.Value;
            query = query.Where(p => p.Status == profileStatus);
        }

        if (filter.JobPositionId.HasValue)
        {
            var jobPositionId = filter.JobPositionId.Value;
            query = query.Where(p => p.JobPositionId == jobPositionId);
        }

        var totalCount = await query.CountAsync(cancellationToken);
        var items = await query
            .OrderBy(p => p.JobPosition.Code)
            .ThenBy(p => p.Code)
            .ThenByDescending(p => p.Version)
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .Select(p => new EvaluationProfileListItemDto(
                p.Id,
                p.Code,
                p.Name,
                p.JobPositionId,
                p.JobPosition.Code,
                p.JobPosition.Title,
                p.Version,
                p.EffectiveFrom,
                p.EffectiveTo,
                p.Status.ToEnumString(),
                p.EvaluationProfileItems.Count(i => i.ParentItemId == null),
                p.EvaluationProfileItems.Where(i => i.ParentItemId == null).Sum(i => i.WeightPercent),
                p.UpdatedAt))
            .ToListAsync(cancellationToken);

        return new PagedResult<EvaluationProfileListItemDto>(items, totalCount, page, pageSize);
    }

    public async Task<EvaluationProfileDto?> GetProfileByIdAsync(
        Guid id,
        CancellationToken cancellationToken = default)
    {
        var profile = await db.EvaluationProfiles
            .AsNoTracking()
            .Where(p => p.Id == id)
            .Select(p => new EvaluationProfileDto(
                p.Id,
                p.Code,
                p.Name,
                p.Description,
                p.JobPositionId,
                p.JobPosition.Code,
                p.JobPosition.Title,
                p.Version,
                p.EffectiveFrom,
                p.EffectiveTo,
                p.Status.ToEnumString(),
                p.Status == EvaluationProfileStatus.Rejected ? p.RejectReason : null,
                p.PerformanceEvaluations.Count != 0,
                p.EvaluationProfileItems.Where(i => i.ParentItemId == null).Sum(i => i.WeightPercent),
                p.UpdatedAt,
                new List<EvaluationProfileItemDto>()))
            .SingleOrDefaultAsync(cancellationToken);

        if (profile is null)
        {
            return null;
        }

        return profile with { Items = await LoadItemTreeAsync(id, cancellationToken) };
    }

    public async Task<EvaluationProfileDto> CreateProfileAsync(
        CreateEvaluationProfileDto dto,
        CancellationToken cancellationToken = default)
    {
        var code = NormalizeCode(dto.Code);
        var name = NormalizeName(dto.Name);
        var description = NormalizeDescription(dto.Description);
        ValidateEffectivePeriod(dto.EffectiveFrom, dto.EffectiveTo);
        ValidateItems(dto.Items);
        await EnsureJobPositionExistsAsync(dto.JobPositionId, cancellationToken);
        await EnsureKpiDefinitionsUsableAsync(dto.Items, dto.JobPositionId, [], cancellationToken);

        var existingVersion = await db.EvaluationProfiles
            .AsNoTracking()
            .Where(p => p.Code == code)
            .OrderByDescending(p => p.Version)
            .Select(p => new { p.JobPositionId, p.Version })
            .FirstOrDefaultAsync(cancellationToken);
        if (existingVersion is not null && existingVersion.JobPositionId != dto.JobPositionId)
        {
            throw new ConflictException(
                $"Mã hồ sơ đánh giá '{code}' đã thuộc vị trí công việc khác. Phiên bản mới phải cùng vị trí công việc.");
        }

        var items = dto.Items;
        if (items.Count == 0 && existingVersion is not null)
        {
            var source = await db.EvaluationProfiles.AsNoTracking()
                .Where(p => p.Code == code && p.Status != EvaluationProfileStatus.Archived)
                .OrderByDescending(p => p.Status == EvaluationProfileStatus.Active)
                .ThenByDescending(p => p.Version)
                .Include(p => p.EvaluationProfileItems)
                .FirstOrDefaultAsync(cancellationToken);
            if (source is not null)
            {
                items = EvaluationProfileTree.Build(source.EvaluationProfileItems).Select(CopyItem).ToList();
                ValidateItems(items);
                await EnsureKpiDefinitionsUsableAsync(
                    items, dto.JobPositionId, PlacedKpiIds(source.EvaluationProfileItems), cancellationToken);
            }
        }

        await EnsurePositionEffectiveFromUniqueAsync(dto.JobPositionId, dto.EffectiveFrom, null, cancellationToken);

        var profile = new EvaluationProfile
        {
            Id = Guid.NewGuid(),
            JobPositionId = dto.JobPositionId,
            Code = code,
            Name = name,
            Description = description,
            Version = (existingVersion?.Version ?? 0) + 1,
            EffectiveFrom = dto.EffectiveFrom,
            EffectiveTo = dto.EffectiveTo,
            Status = EvaluationProfileStatus.Draft,
            UpdatedAt = DateTimeOffset.UtcNow,
        };

        foreach (var item in FlattenItems(profile.Id, null, items))
        {
            profile.EvaluationProfileItems.Add(item);
        }

        db.EvaluationProfiles.Add(profile);
        await SaveChangesAsync(cancellationToken);

        LogProfileAudit(logger, "CREATE_EVALUATION_PROFILE", profile.Id, null);
        return await GetRequiredProfileAsync(profile.Id, cancellationToken);
    }

    private static EvaluationProfileItemInputDto CopyItem(ProfileNode node) => new()
    {
        Name = node.IsLeaf ? null : node.Item.Name,
        KpiDefinitionId = node.Item.KpiDefinitionId,
        WeightPercent = node.Item.WeightPercent,
        DisplayOrder = node.Item.DisplayOrder,
        Children = node.Children.Select(CopyItem).ToList(),
    };

    public async Task<EvaluationProfileDto> UpdateProfileAsync(
        Guid id,
        UpdateEvaluationProfileDto dto,
        CancellationToken cancellationToken = default)
    {
        var name = NormalizeName(dto.Name);
        var description = NormalizeDescription(dto.Description);
        await using var transaction = await BeginTimelineTransactionAsync(cancellationToken);
        var profile = await db.EvaluationProfiles
            .Include(p => p.EvaluationProfileItems)
            .SingleOrDefaultAsync(p => p.Id == id, cancellationToken)
            ?? throw new NotFoundException("Không tìm thấy hồ sơ đánh giá yêu cầu.");

        EnsureNotFrozen(profile);

        var positionChanged = profile.JobPositionId != dto.JobPositionId;
        var periodChanged = profile.EffectiveFrom != dto.EffectiveFrom || profile.EffectiveTo != dto.EffectiveTo;
        if (profile.ApprovedAt.HasValue)
        {
            if (positionChanged || periodChanged || ItemsDiffer(profile, dto.Items))
            {
                EnsureNotApproved(profile);
            }
        }
        else
        {
            ValidateEffectivePeriod(dto.EffectiveFrom, dto.EffectiveTo);
            ValidateItems(dto.Items);
            if (positionChanged)
            {
                await EnsureJobPositionExistsAsync(dto.JobPositionId, cancellationToken);
            }

            await EnsureKpiDefinitionsUsableAsync(
                dto.Items, dto.JobPositionId, PlacedKpiIds(profile.EvaluationProfileItems), cancellationToken);

            var itemsChanged = ItemsDiffer(profile, dto.Items);
            var isInUse = await db.PerformanceEvaluations.AnyAsync(e => e.EvaluationProfileId == id, cancellationToken);
            if (isInUse && (positionChanged || profile.EffectiveFrom != dto.EffectiveFrom || itemsChanged))
            {
                throw new ConflictException(
                    ErrorCodes.GetDefaultMessage(ErrorCodes.EvaluationProfileInUse),
                    ErrorCodes.EvaluationProfileInUse);
            }

            if (profile.Status == EvaluationProfileStatus.Active)
            {
                EnsureTotalWeightIsComplete(dto.Items);

                if (positionChanged || periodChanged)
                {
                    await EnsureNoOverlappingApprovedProfileAsync(
                        dto.JobPositionId, profile.Id, dto.EffectiveFrom, dto.EffectiveTo, cancellationToken);
                }
            }

            if (positionChanged || profile.EffectiveFrom != dto.EffectiveFrom)
            {
                await EnsurePositionEffectiveFromUniqueAsync(dto.JobPositionId, dto.EffectiveFrom, id, cancellationToken);
            }

            profile.JobPositionId = dto.JobPositionId;
            profile.EffectiveFrom = dto.EffectiveFrom;
            profile.EffectiveTo = dto.EffectiveTo;
            ReplaceItems(profile, dto.Items);
        }

        profile.Name = name;
        profile.Description = description;
        profile.UpdatedAt = DateTimeOffset.UtcNow;

        await SaveChangesAsync(cancellationToken, transaction);

        LogProfileAudit(logger, "UPDATE_EVALUATION_PROFILE", id, null);
        return await GetRequiredProfileAsync(id, cancellationToken);
    }

    public async Task ChangeStatusAsync(
        Guid id,
        EvaluationProfileStatusDto dto,
        CancellationToken cancellationToken = default)
    {
        var target = EnumApiFormat.ParseRequiredEnum<EvaluationProfileStatus>(dto.Status, "status");

        await using var transaction = await BeginTimelineTransactionAsync(cancellationToken);
        var profile = await db.EvaluationProfiles
            .Include(p => p.EvaluationProfileItems)
            .SingleOrDefaultAsync(p => p.Id == id, cancellationToken)
            ?? throw new NotFoundException("Không tìm thấy hồ sơ đánh giá yêu cầu.");

        if (profile.Status == target)
        {
            return;
        }

        if (!AllowedTransitions[profile.Status].Contains(target))
        {
            throw new ConflictException(
                $"Không thể chuyển hồ sơ đánh giá từ {profile.Status.ToEnumString()} sang {target.ToEnumString()}.");
        }

        EnsureNotApproved(profile);
        if (target == EvaluationProfileStatus.Active)
        {
            await ActivateAsync(profile, transaction, cancellationToken);
        }
        else
        {
            if (target == EvaluationProfileStatus.PendingApproval)
            {
                // The approver is handed a tree that can be activated as it stands.
                EnsureHasItems(profile);
                EnsureTreeIsComplete(profile.EvaluationProfileItems);
                profile.RejectReason = null;
            }

            profile.Status = target;
            profile.UpdatedAt = DateTimeOffset.UtcNow;
            await SaveChangesAsync(cancellationToken, transaction);
        }

        LogProfileAudit(logger, "CHANGE_EVALUATION_PROFILE_STATUS", id, null);
    }

    public async Task<BatchSubmitResultDto> SubmitBatchAsync(
        SubmitBatchRequestDto dto,
        Guid? submitterAccountId = null,
        CancellationToken cancellationToken = default)
    {
        var ids = BatchSubmitHelper.NormalizeAndValidateIds(dto);
        Guid? senderEmployeeId = null;
        if (submitterAccountId.HasValue)
        {
            senderEmployeeId = await db.Accounts.AsNoTracking()
                .Where(a => a.Id == submitterAccountId.Value && !a.IsLocked && a.Employee.Status == EmployeeStatus.Active)
                .Select(a => (Guid?)a.EmployeeId)
                .SingleOrDefaultAsync(cancellationToken)
                ?? throw new ForbiddenException();
        }

        await using var transaction = await BeginTimelineTransactionAsync(cancellationToken);
        var profiles = await db.EvaluationProfiles
            .Include(p => p.EvaluationProfileItems)
            .Where(p => ids.Contains(p.Id))
            .ToDictionaryAsync(p => p.Id, cancellationToken);

        var valid = new List<EvaluationProfile>();
        var failed = new List<BatchSubmitFailureDto>();

        foreach (var id in ids)
        {
            if (!profiles.TryGetValue(id, out var profile))
            {
                failed.Add(new BatchSubmitFailureDto(id, null, "Không tìm thấy hồ sơ đánh giá yêu cầu."));
                continue;
            }

            if (profile.Status is not (EvaluationProfileStatus.Draft or EvaluationProfileStatus.Rejected))
            {
                failed.Add(new BatchSubmitFailureDto(
                    id,
                    profile.Code,
                    $"Không thể chuyển hồ sơ đánh giá từ {profile.Status.ToEnumString()} sang PENDING_APPROVAL."));
                continue;
            }

            if (profile.ApprovedAt.HasValue)
            {
                failed.Add(new BatchSubmitFailureDto(id, profile.Code,
                    ErrorCodes.GetDefaultMessage(ErrorCodes.EvaluationProfileImmutable)));
                continue;
            }

            if (ValidateTreeIsComplete(profile.EvaluationProfileItems) is { } treeError)
            {
                failed.Add(new BatchSubmitFailureDto(id, profile.Code, treeError));
                continue;
            }

            valid.Add(profile);
        }

        if (valid.Count > 0)
        {
            var now = DateTimeOffset.UtcNow;
            foreach (var profile in valid)
            {
                profile.RejectReason = null;
                profile.Status = EvaluationProfileStatus.PendingApproval;
                profile.UpdatedAt = now;
            }

            await SaveChangesAsync(cancellationToken, transaction);

            foreach (var profile in valid)
            {
                LogProfileAudit(logger, "CHANGE_EVALUATION_PROFILE_STATUS", profile.Id, null);
            }

            await BatchSubmitHelper.NotifyBranchManagersAsync(
                db,
                notifier,
                senderEmployeeId,
                recipients => AutomaticNotifications.EvaluationProfilesBatchSubmitted(valid, senderEmployeeId, recipients),
                cancellationToken);
        }

        var succeededIds = valid.Select(p => p.Id).ToList();
        return new BatchSubmitResultDto(succeededIds.Count, failed.Count, succeededIds, failed);
    }

    public async Task ApproveProfileAsync(Guid id, CancellationToken cancellationToken = default)
    {
        EvaluationProfile profile;
        await using (var transaction = await BeginTimelineTransactionAsync(cancellationToken))
        {
            profile = await GetPendingProfileAsync(id, cancellationToken);
            await ActivateAsync(profile, transaction, cancellationToken);
        }

        LogProfileAudit(logger, "APPROVE_EVALUATION_PROFILE", id, null);
        if (notifier is not null)
        {
            var adminIds = await NotificationRecipients.ActiveAdminsAsync(db, cancellationToken);
            await notifier.TryPublishAsync(
                AutomaticNotifications.EvaluationProfileDecided(profile, null, adminIds, approved: true),
                cancellationToken);
        }
    }

    public async Task RejectProfileAsync(
        Guid id,
        RejectEvaluationProfileDto dto,
        CancellationToken cancellationToken = default)
    {
        var reason = dto.Reason?.Trim();
        if (string.IsNullOrEmpty(reason) || reason.Length > 500)
        {
            throw new ValidationException("Lý do từ chối là bắt buộc và tối đa 500 ký tự.");
        }

        await using var transaction = await BeginTimelineTransactionAsync(cancellationToken);
        var profile = await GetPendingProfileAsync(id, cancellationToken);

        profile.Status = EvaluationProfileStatus.Rejected;
        profile.RejectReason = reason;
        profile.UpdatedAt = DateTimeOffset.UtcNow;
        await SaveChangesAsync(cancellationToken, transaction);

        LogProfileAudit(logger, "REJECT_EVALUATION_PROFILE", id, null);
        if (notifier is not null)
        {
            var adminIds = await NotificationRecipients.ActiveAdminsAsync(db, cancellationToken);
            await notifier.TryPublishAsync(
                AutomaticNotifications.EvaluationProfileDecided(profile, null, adminIds, approved: false, reason),
                cancellationToken);
        }
    }

    public async Task DeleteProfileAsync(Guid id, CancellationToken cancellationToken = default)
    {
        await using var transaction = await BeginTimelineTransactionAsync(cancellationToken);
        var profile = await db.EvaluationProfiles.SingleOrDefaultAsync(p => p.Id == id, cancellationToken)
            ?? throw new NotFoundException("Không tìm thấy hồ sơ đánh giá yêu cầu.");

        if (profile.Status == EvaluationProfileStatus.Archived)
        {
            return;
        }

        EnsureNotApproved(profile);
        profile.Status = EvaluationProfileStatus.Archived;
        profile.UpdatedAt = DateTimeOffset.UtcNow;
        await SaveChangesAsync(cancellationToken, transaction);

        LogProfileAudit(logger, "ARCHIVE_EVALUATION_PROFILE", id, null);
    }

    public async Task<List<EvaluationProfileItemDto>?> GetItemsAsync(
        Guid profileId,
        CancellationToken cancellationToken = default)
    {
        if (!await db.EvaluationProfiles.AnyAsync(p => p.Id == profileId, cancellationToken))
        {
            return null;
        }

        return await LoadItemTreeAsync(profileId, cancellationToken);
    }

    public async Task<EvaluationProfileItemDto> AddItemAsync(
        Guid profileId,
        AddEvaluationProfileItemDto dto,
        CancellationToken cancellationToken = default)
    {
        ValidateNodeShape(dto.Name, dto.KpiDefinitionId, dto.WeightPercent, dto.DisplayOrder);

        await using var transaction = await BeginTimelineTransactionAsync(cancellationToken);
        var profile = await GetEditableProfileAsync(profileId, cancellationToken);
        var items = await db.EvaluationProfileItems.Where(i => i.EvaluationProfileId == profileId).ToListAsync(cancellationToken);

        var depth = 1;
        if (dto.ParentItemId.HasValue)
        {
            var parent = items.SingleOrDefault(i => i.Id == dto.ParentItemId.Value)
                ?? throw new NotFoundException("Không tìm thấy nút cha trong hồ sơ đánh giá.");
            if (parent.KpiDefinitionId.HasValue)
            {
                throw new ValidationException("Nút cha phải là một nhóm, không phải một KPI.");
            }

            depth = DepthOf(items, parent) + 1;
        }
        else if (dto.KpiDefinitionId.HasValue)
        {
            throw new ValidationException("Nút gốc phải là một nhóm KPI, không phải một KPI.");
        }

        if (depth > MaxTreeDepth)
        {
            throw new ValidationException($"Cây trọng số tối đa {MaxTreeDepth} cấp.");
        }

        if (!dto.KpiDefinitionId.HasValue)
        {
            EnsureSiblingNameIsFree(items, dto.ParentItemId, dto.Name!, null);
        }

        EnsureSiblingOrderIsFree(items, dto.ParentItemId, dto.DisplayOrder, null);

        if (dto.KpiDefinitionId.HasValue)
        {
            await EnsureKpiDefinitionsUsableAsync(
                [new EvaluationProfileItemInputDto { KpiDefinitionId = dto.KpiDefinitionId }],
                profile.JobPositionId,
                PlacedKpiIds(items),
                cancellationToken);
            if (items.Any(i => i.KpiDefinitionId == dto.KpiDefinitionId))
            {
                throw new ConflictException("KPI này đã có trong hồ sơ đánh giá.");
            }
        }

        var item = new EvaluationProfileItem
        {
            Id = Guid.NewGuid(),
            EvaluationProfileId = profileId,
            ParentItemId = dto.ParentItemId,
            KpiDefinitionId = dto.KpiDefinitionId,
            Name = dto.KpiDefinitionId.HasValue ? null : dto.Name!.Trim(),
            WeightPercent = dto.WeightPercent,
            DisplayOrder = dto.DisplayOrder,
            UpdatedAt = DateTimeOffset.UtcNow,
        };

        db.EvaluationProfileItems.Add(item);
        profile.UpdatedAt = item.UpdatedAt;
        await SaveChangesAsync(cancellationToken, transaction);

        LogProfileAudit(logger, "ADD_EVALUATION_PROFILE_ITEM", profileId, null);
        return await GetRequiredItemAsync(profileId, item.Id, cancellationToken);
    }

    public async Task<EvaluationProfileItemDto> UpdateItemAsync(
        Guid profileId,
        Guid itemId,
        UpdateEvaluationProfileItemDto dto,
        CancellationToken cancellationToken = default)
    {
        ValidateItemValues(dto.WeightPercent, dto.DisplayOrder);

        await using var transaction = await BeginTimelineTransactionAsync(cancellationToken);
        var profile = await GetEditableProfileAsync(profileId, cancellationToken);
        var item = await FindItemAsync(profileId, itemId, cancellationToken);

        if (dto.Name is not null && item.KpiDefinitionId.HasValue)
        {
            throw new ValidationException("Chỉ nhóm KPI mới có tên; KPI lấy tên từ danh mục KPI.");
        }

        if (item.KpiDefinitionId is { } kpiId)
        {
            await EnsureKpiDefinitionsUsableAsync(
                [new EvaluationProfileItemInputDto { KpiDefinitionId = kpiId }],
                profile.JobPositionId,
                [kpiId],
                cancellationToken);
        }

        // Only a changed display order is checked, so a tree that already holds a duplicate can still have its weights edited.
        var orderChanged = dto.DisplayOrder != item.DisplayOrder;
        if (dto.Name is not null || orderChanged)
        {
            var siblings = await db.EvaluationProfileItems
                .Where(i => i.EvaluationProfileId == profileId)
                .ToListAsync(cancellationToken);
            if (dto.Name is not null)
            {
                EnsureSiblingNameIsFree(siblings, item.ParentItemId, dto.Name, item.Id);
            }

            if (orderChanged)
            {
                EnsureSiblingOrderIsFree(siblings, item.ParentItemId, dto.DisplayOrder, item.Id);
            }
        }

        if (dto.Name is not null)
        {
            item.Name = NormalizeNodeName(dto.Name);
        }

        item.WeightPercent = dto.WeightPercent;
        item.DisplayOrder = dto.DisplayOrder;
        item.UpdatedAt = DateTimeOffset.UtcNow;
        profile.UpdatedAt = item.UpdatedAt;
        await SaveChangesAsync(cancellationToken, transaction);

        LogProfileAudit(logger, "UPDATE_EVALUATION_PROFILE_ITEM", profileId, null);
        return await GetRequiredItemAsync(profileId, itemId, cancellationToken);
    }

    public async Task RemoveItemAsync(Guid profileId, Guid itemId, CancellationToken cancellationToken = default)
    {
        await using var transaction = await BeginTimelineTransactionAsync(cancellationToken);
        var profile = await GetEditableProfileAsync(profileId, cancellationToken);
        var items = await db.EvaluationProfileItems.Where(i => i.EvaluationProfileId == profileId).ToListAsync(cancellationToken);
        var item = items.SingleOrDefault(i => i.Id == itemId)
            ?? throw new NotFoundException("Không tìm thấy nút trong hồ sơ đánh giá.");

        // The self reference does not cascade in the database, so the subtree is removed explicitly, leaves first.
        var childrenOf = items.Where(i => i.ParentItemId.HasValue).ToLookup(i => i.ParentItemId!.Value);
        var subtree = new List<EvaluationProfileItem>();
        CollectSubtree(item, childrenOf, subtree);
        db.EvaluationProfileItems.RemoveRange(subtree);

        profile.UpdatedAt = DateTimeOffset.UtcNow;
        await SaveChangesAsync(cancellationToken, transaction);

        LogProfileAudit(logger, "REMOVE_EVALUATION_PROFILE_ITEM", profileId, null);
    }

    /// <summary>
    /// Item-by-item changes require an editable profile with unenforced weights.
    /// </summary>
    private async Task<EvaluationProfile> GetEditableProfileAsync(Guid profileId, CancellationToken cancellationToken)
    {
        var profile = await db.EvaluationProfiles.SingleOrDefaultAsync(p => p.Id == profileId, cancellationToken)
            ?? throw new NotFoundException("Không tìm thấy hồ sơ đánh giá yêu cầu.");

        EnsureNotFrozen(profile);
        EnsureNotApproved(profile);

        if (await db.PerformanceEvaluations.AnyAsync(e => e.EvaluationProfileId == profileId, cancellationToken))
        {
            throw new ConflictException(
                ErrorCodes.GetDefaultMessage(ErrorCodes.EvaluationProfileInUse),
                ErrorCodes.EvaluationProfileInUse);
        }

        if (profile.Status == EvaluationProfileStatus.Active)
        {
            throw new ConflictException(
                "Hồ sơ đánh giá đang hoạt động (Active) phải giữ trọng số hợp lệ nên chỉ được đổi toàn bộ cây trọng số qua cập nhật hồ sơ.");
        }

        return profile;
    }

    private static void EnsureNotApproved(EvaluationProfile profile)
    {
        if (profile.ApprovedAt.HasValue)
        {
            throw new ConflictException(
                ErrorCodes.GetDefaultMessage(ErrorCodes.EvaluationProfileImmutable),
                ErrorCodes.EvaluationProfileImmutable);
        }
    }

    /// <summary>Preserves profiles that are retired or under review.</summary>
    private static void EnsureNotFrozen(EvaluationProfile profile)
    {
        if (profile.Status == EvaluationProfileStatus.Archived)
        {
            throw new ConflictException("Hồ sơ đánh giá đã lưu trữ (Archived) nên không thể chỉnh sửa.");
        }

        if (profile.Status == EvaluationProfileStatus.PendingApproval)
        {
            throw new ConflictException("Hồ sơ đánh giá đang chờ duyệt (Pending approval) nên không thể chỉnh sửa.");
        }
    }

    private async Task<EvaluationProfile> GetPendingProfileAsync(Guid id, CancellationToken cancellationToken)
    {
        var profile = await db.EvaluationProfiles
            .Include(p => p.EvaluationProfileItems)
            .SingleOrDefaultAsync(p => p.Id == id, cancellationToken)
            ?? throw new NotFoundException("Không tìm thấy hồ sơ đánh giá yêu cầu.");

        if (profile.Status != EvaluationProfileStatus.PendingApproval)
        {
            throw new ConflictException(
                $"Chỉ hồ sơ đánh giá đang chờ duyệt mới có thể duyệt hoặc từ chối (hiện tại {profile.Status.ToEnumString()}).");
        }

        EnsureNotApproved(profile);
        return profile;
    }

    private async Task<EvaluationProfileItem> FindItemAsync(
        Guid profileId,
        Guid itemId,
        CancellationToken cancellationToken)
    {
        return await db.EvaluationProfileItems.SingleOrDefaultAsync(
                i => i.EvaluationProfileId == profileId && i.Id == itemId,
                cancellationToken)
            ?? throw new NotFoundException("Không tìm thấy nút trong hồ sơ đánh giá.");
    }

    private async Task<EvaluationProfileItemDto> GetRequiredItemAsync(
        Guid profileId,
        Guid itemId,
        CancellationToken cancellationToken)
    {
        var tree = await LoadItemTreeAsync(profileId, cancellationToken);
        return FindInTree(tree, itemId)
            ?? throw new NotFoundException("Không tìm thấy nút trong hồ sơ đánh giá.");
    }

    /// <summary>The profile's items as a tree: root groups in display order, each with its children.</summary>
    private async Task<List<EvaluationProfileItemDto>> LoadItemTreeAsync(Guid profileId, CancellationToken cancellationToken)
    {
        var items = await db.EvaluationProfileItems
            .AsNoTracking()
            .Where(i => i.EvaluationProfileId == profileId)
            .Include(i => i.KpiDefinition)
            .ToListAsync(cancellationToken);

        var childrenOf = items.Where(i => i.ParentItemId.HasValue).ToLookup(i => i.ParentItemId!.Value);
        return items
            .Where(i => !i.ParentItemId.HasValue)
            .OrderBy(i => i.DisplayOrder)
            .Select(i => ToDto(i, childrenOf))
            .ToList();
    }

    private static EvaluationProfileItemDto ToDto(EvaluationProfileItem item, ILookup<Guid, EvaluationProfileItem> childrenOf) =>
        new(
            item.Id,
            item.ParentItemId,
            item.Name,
            item.KpiDefinitionId,
            item.KpiDefinition?.Code,
            item.KpiDefinition?.Name,
            item.WeightPercent,
            item.DisplayOrder,
            childrenOf[item.Id]
                .OrderBy(child => child.DisplayOrder)
                .Select(child => ToDto(child, childrenOf))
                .ToList());

    private static EvaluationProfileItemDto? FindInTree(IEnumerable<EvaluationProfileItemDto> nodes, Guid id)
    {
        foreach (var node in nodes)
        {
            if (node.Id == id)
            {
                return node;
            }

            var found = FindInTree(node.Children, id);
            if (found is not null)
            {
                return found;
            }
        }

        return null;
    }

    private static void CollectSubtree(
        EvaluationProfileItem item,
        ILookup<Guid, EvaluationProfileItem> childrenOf,
        List<EvaluationProfileItem> result)
    {
        foreach (var child in childrenOf[item.Id])
        {
            CollectSubtree(child, childrenOf, result);
        }

        result.Add(item);
    }

    /// <summary>Sibling groups are told apart by name (case-insensitive), so a name may appear once under a parent.</summary>
    private static void EnsureSiblingNameIsFree(
        List<EvaluationProfileItem> items,
        Guid? parentItemId,
        string name,
        Guid? exceptItemId)
    {
        var wanted = NormalizeNodeName(name);
        var taken = items.Any(i => i.ParentItemId == parentItemId
            && i.Id != exceptItemId
            && !i.KpiDefinitionId.HasValue
            && string.Equals(i.Name?.Trim(), wanted, StringComparison.OrdinalIgnoreCase));
        if (taken)
        {
            throw new ConflictException($"Đã có nhóm tên '{name.Trim()}' cùng cấp trong hồ sơ đánh giá.");
        }
    }

    /// <summary>Siblings are shown in display order, so a display order may be used once under a parent.</summary>
    private static void EnsureSiblingOrderIsFree(
        List<EvaluationProfileItem> items,
        Guid? parentItemId,
        int displayOrder,
        Guid? exceptItemId)
    {
        var taken = items.Any(i => i.ParentItemId == parentItemId
            && i.Id != exceptItemId
            && i.DisplayOrder == displayOrder);
        if (taken)
        {
            throw new ConflictException($"Đã có nút cùng cấp dùng thứ tự hiển thị {displayOrder} trong hồ sơ đánh giá.");
        }
    }

    private static int DepthOf(List<EvaluationProfileItem> items, EvaluationProfileItem item)
    {
        var depth = 1;
        var current = item;
        var seen = new HashSet<Guid> { item.Id };
        while (current.ParentItemId.HasValue)
        {
            current = items.Single(i => i.Id == current.ParentItemId!.Value);
            if (!seen.Add(current.Id))
            {
                break;
            }

            depth++;
        }

        return depth;
    }
    /// <summary>
    /// The unique index allows one ACTIVE profile per code, and EF may order the updates of a single save freely,
    /// so the previous ACTIVE version is retired and saved before the new one is activated, inside one transaction.
    /// </summary>
    private async Task ActivateAsync(
        EvaluationProfile profile, IDbContextTransaction? transaction, CancellationToken cancellationToken)
    {
        EnsureHasItems(profile);
        EnsureTreeIsComplete(profile.EvaluationProfileItems);

        var position = await db.JobPositions
            .AsNoTracking()
            .Where(p => p.Id == profile.JobPositionId)
            .Select(p => new { p.Status })
            .SingleOrDefaultAsync(cancellationToken)
            ?? throw new NotFoundException("Không tìm thấy vị trí công việc yêu cầu.");
        if (position.Status != RecordStatus.Active)
        {
            throw new ValidationException("Vị trí công việc của hồ sơ đánh giá không ở trạng thái hoạt động (Active).");
        }

        await EnsureApprovalRangeWritableAsync(
            profile, profile.EffectiveFrom, profile.EffectiveTo, onlyThisProfile: false, cancellationToken);

        var supersededVersions = await db.EvaluationProfiles
            .Where(p => p.Code == profile.Code && p.Id != profile.Id && p.Status == EvaluationProfileStatus.Active)
            .ToListAsync(cancellationToken);

        // Business decision 21/12/2026: approving a new version closes the range of the version it supersedes on the
        // day before the new one starts (EffectiveTo is inclusive). A previous version starting on or after that day
        // cannot be closed and stays in the overlap check below.
        var closed = supersededVersions.Where(p => p.EffectiveFrom < profile.EffectiveFrom
            && (p.EffectiveTo == null || p.EffectiveTo >= profile.EffectiveFrom)).ToList();
        await EnsureNoOverlappingApprovedProfileAsync(
            profile.JobPositionId, profile.Id, profile.EffectiveFrom, profile.EffectiveTo, cancellationToken,
            closed.Select(p => p.Id).ToList());

        foreach (var superseded in closed)
        {
            await EnsureApprovalRangeWritableAsync(
                superseded, profile.EffectiveFrom, superseded.EffectiveTo, onlyThisProfile: true, cancellationToken);
        }

        var time = timeProvider ?? TimeProvider.System;
        var now = time.GetUtcNow();
        if (supersededVersions.Count > 0)
        {
            foreach (var superseded in supersededVersions)
            {
                if (closed.Contains(superseded))
                {
                    superseded.EffectiveTo = profile.EffectiveFrom.AddDays(-1);
                }

                superseded.Status = EvaluationProfileStatus.Inactive;
                superseded.UpdatedAt = now;
            }

            await SaveChangesAsync(cancellationToken, transaction, commit: false);
        }

        if (profile.Status == EvaluationProfileStatus.PendingApproval)
        {
            // PostgreSQL timestamptz stores the instant in UTC. Approval uses the business calendar date.
            profile.ApprovedAt = time.GetBusinessNow().ToUniversalTime();
        }

        profile.Status = EvaluationProfileStatus.Active;
        profile.UpdatedAt = now;
        await SaveChangesAsync(cancellationToken, transaction);
    }

    private async Task EnsureApprovalRangeWritableAsync(
        EvaluationProfile profile,
        DateOnly from,
        DateOnly? to,
        bool onlyThisProfile,
        CancellationToken cancellationToken)
    {
        var protection = await db.EvaluationPeriods.AsNoTracking()
            .Where(p => p.EndDate >= from && (to == null || p.StartDate <= to)
                && (p.Status == PeriodStatus.Locked || p.Status == PeriodStatus.Closed || p.HardLockedThrough >= from))
            .OrderByDescending(p => p.Status == PeriodStatus.Locked || p.Status == PeriodStatus.Closed)
            .FirstOrDefaultAsync(cancellationToken);
        PeriodLockGuard.EnsureWritable(protection);
        PeriodLockGuard.EnsureMonthOpen(protection, from);

        var officialResult = await db.PerformanceEvaluations.AnyAsync(e =>
            e.EvaluationPeriod.EndDate >= from && (to == null || e.EvaluationPeriod.StartDate <= to)
            && (onlyThisProfile ? e.EvaluationProfileId == profile.Id : e.EvaluationProfile.JobPositionId == profile.JobPositionId)
            && (e.Status == PerformanceEvaluationStatus.Final || e.NumbersPublishedAt != null
                || (e.Status == PerformanceEvaluationStatus.Disputed && e.PreDisputeStatus == PerformanceEvaluationStatus.Final)),
            cancellationToken);
        if (officialResult)
        {
            throw new ConflictException(
                ErrorCodes.GetDefaultMessage(ErrorCodes.EvaluationProfileOfficialResult),
                ErrorCodes.EvaluationProfileOfficialResult);
        }
    }

    // A serializable transaction protects the range check against concurrent activations and range edits.
    private async Task<IDbContextTransaction?> BeginTimelineTransactionAsync(CancellationToken cancellationToken)
    {
        return db.Database.IsRelational()
            ? await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, cancellationToken)
            : null;
    }

    private async Task SaveChangesAsync(
        CancellationToken cancellationToken, IDbContextTransaction? transaction = null, bool commit = true)
    {
        try
        {
            await db.SaveChangesAsync(cancellationToken);
            if (commit && transaction is not null)
            {
                await transaction.CommitAsync(cancellationToken);
            }
        }
        catch (Exception ex) when (PostgresConflict.IsUniqueViolation(ex) || PostgresConflict.IsSerializationFailure(ex))
        {
            throw new ConflictException("Hồ sơ đánh giá đã bị thay đổi hoặc trùng dữ liệu. Vui lòng tải lại và thử lại.");
        }
    }

    private async Task EnsureJobPositionExistsAsync(Guid jobPositionId, CancellationToken cancellationToken)
    {
        if (jobPositionId == Guid.Empty
            || !await db.JobPositions.AnyAsync(p => p.Id == jobPositionId, cancellationToken))
        {
            throw new NotFoundException("Không tìm thấy vị trí công việc yêu cầu.");
        }
    }

    /// <summary>
    /// Every KPI must exist and apply to the profile's position. Only new KPIs must be ACTIVE.
    /// </summary>
    private async Task EnsureKpiDefinitionsUsableAsync(
        List<EvaluationProfileItemInputDto> items,
        Guid jobPositionId,
        HashSet<Guid> alreadyPlacedKpiIds,
        CancellationToken cancellationToken)
    {
        var kpiIds = Descendants(items)
            .Where(i => i.KpiDefinitionId.HasValue)
            .Select(i => i.KpiDefinitionId!.Value)
            .Distinct()
            .ToList();
        if (kpiIds.Count == 0)
        {
            return;
        }

        var found = await db.KpiDefinitions
            .AsNoTracking()
            .Where(k => kpiIds.Contains(k.Id))
            .Select(k => new { k.Id, k.Code, k.Status, AppliesToPosition = k.JobPositions.Any(p => p.Id == jobPositionId) })
            .ToListAsync(cancellationToken);
        if (found.Count != kpiIds.Count)
        {
            throw new NotFoundException("Một hoặc nhiều KPI được chọn không tồn tại.");
        }

        var unlinkedCodes = found.Where(k => !k.AppliesToPosition).Select(k => k.Code).Order(StringComparer.Ordinal).ToList();
        if (unlinkedCodes.Count > 0)
        {
            var positionCode = await db.JobPositions.AsNoTracking()
                .Where(p => p.Id == jobPositionId)
                .Select(p => p.Code)
                .SingleOrDefaultAsync(cancellationToken)
                ?? throw new NotFoundException("Không tìm thấy vị trí công việc yêu cầu.");
            throw new BusinessRuleException(
                ErrorCodes.EvaluationProfileKpiNotForPosition,
                $"KPI {string.Join(", ", unlinkedCodes)} chưa được liên kết với vị trí công việc '{positionCode}'.",
                statusCode: StatusCodes.Status422UnprocessableEntity);
        }

        if (found.Any(k => k.Status != KpiStatus.Active && !alreadyPlacedKpiIds.Contains(k.Id)))
        {
            throw new ValidationException("Một hoặc nhiều KPI được chọn không ở trạng thái hoạt động (Active).");
        }
    }

    private static HashSet<Guid> PlacedKpiIds(IEnumerable<EvaluationProfileItem> items) =>
        items.Where(i => i.KpiDefinitionId.HasValue).Select(i => i.KpiDefinitionId!.Value).ToHashSet();

    private async Task EnsurePositionEffectiveFromUniqueAsync(
        Guid jobPositionId,
        DateOnly effectiveFrom,
        Guid? excludeId,
        CancellationToken cancellationToken)
    {
        var exists = await db.EvaluationProfiles.AnyAsync(
            p => p.JobPositionId == jobPositionId
                && p.EffectiveFrom == effectiveFrom
                && (!excludeId.HasValue || p.Id != excludeId.Value),
            cancellationToken);
        if (exists)
        {
            throw new ConflictException(
                $"Vị trí công việc đã có hồ sơ đánh giá hiệu lực từ ngày {effectiveFrom:yyyy-MM-dd}.");
        }
    }

    /// <summary>Inactive approved versions retain their inclusive effective range for historical scoring.</summary>
    private async Task EnsureNoOverlappingApprovedProfileAsync(
        Guid jobPositionId,
        Guid profileId,
        DateOnly effectiveFrom,
        DateOnly? effectiveTo,
        CancellationToken cancellationToken,
        List<Guid>? closedOnApproval = null)
    {
        closedOnApproval ??= [];
        var overlap = await db.EvaluationProfiles.AsNoTracking()
            .Where(p => p.Id != profileId
                && !closedOnApproval.Contains(p.Id)
                && p.JobPositionId == jobPositionId
                && (p.Status == EvaluationProfileStatus.Active
                    || (p.Status == EvaluationProfileStatus.Inactive && p.ApprovedAt != null))
                && (effectiveTo == null || p.EffectiveFrom <= effectiveTo)
                && (p.EffectiveTo == null || p.EffectiveTo >= effectiveFrom))
            .OrderBy(p => p.EffectiveFrom)
            .ThenBy(p => p.Id)
            .Select(p => new { p.Code, p.Version })
            .FirstOrDefaultAsync(cancellationToken);
        if (overlap is not null)
        {
            throw new ConflictException(
                $"Khoảng hiệu lực chồng với hồ sơ đánh giá {overlap.Code} v{overlap.Version} của cùng vị trí công việc.");
        }
    }

    /// <summary>Compares the stored tree with the requested one, ignoring ids (the request carries none).</summary>
    private static bool ItemsDiffer(EvaluationProfile profile, List<EvaluationProfileItemInputDto> items)
    {
        var childrenOf = profile.EvaluationProfileItems
            .Where(i => i.ParentItemId.HasValue)
            .ToLookup(i => i.ParentItemId!.Value);
        var roots = profile.EvaluationProfileItems.Where(i => !i.ParentItemId.HasValue).ToList();

        return !SameLevel(roots, items, childrenOf);
    }

    private static bool SameLevel(
        List<EvaluationProfileItem> stored,
        List<EvaluationProfileItemInputDto> requested,
        ILookup<Guid, EvaluationProfileItem> childrenOf)
    {
        if (stored.Count != requested.Count)
        {
            return false;
        }

        var storedByKey = IndexByKey(stored);
        foreach (var input in requested)
        {
            if (!storedByKey.TryGetValue(NodeKey(input), out var existing)
                || existing.WeightPercent != input.WeightPercent
                || existing.DisplayOrder != input.DisplayOrder
                || (!existing.KpiDefinitionId.HasValue && existing.Name != input.Name?.Trim())
                || !SameLevel(childrenOf[existing.Id].ToList(), input.Children, childrenOf))
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>A leaf is identified by its KPI, a group by its name (case-insensitive) among its siblings.</summary>
    private static string NodeKey(EvaluationProfileItem item) =>
        item.KpiDefinitionId.HasValue ? $"kpi:{item.KpiDefinitionId}" : $"group:{item.Name?.Trim().ToUpperInvariant()}";

    private static string NodeKey(EvaluationProfileItemInputDto input) =>
        input.KpiDefinitionId.HasValue ? $"kpi:{input.KpiDefinitionId}" : $"group:{input.Name?.Trim().ToUpperInvariant()}";

    /// <summary>
    /// Indexes the stored siblings by key. Unique indexes keep sibling group names apart (case-insensitively), so a
    /// duplicate can only come from data that predates them or was written around the API; the tree cannot be matched
    /// then and the caller gets a conflict instead of an unhandled error.
    /// </summary>
    private static Dictionary<string, EvaluationProfileItem> IndexByKey(List<EvaluationProfileItem> stored)
    {
        var index = new Dictionary<string, EvaluationProfileItem>(stored.Count);
        var duplicates = new List<string>();
        foreach (var item in stored)
        {
            if (!index.TryAdd(NodeKey(item), item))
            {
                duplicates.Add(item.Name ?? NodeKey(item));
            }
        }

        if (duplicates.Count > 0)
        {
            throw new ConflictException(
                $"Hồ sơ đánh giá có các nút trùng nhau cùng cấp ({string.Join(", ", duplicates.Distinct())}). " +
                "Hãy xử lý dữ liệu trùng trước khi chỉnh sửa.");
        }

        return index;
    }

    /// <summary>
    /// Brings the stored tree to the requested one. A node is matched with its stored counterpart by its key (the KPI of
    /// a leaf, the name of a group) among the same parent: matches are updated in place and keep their id, nodes that
    /// are no longer requested are removed with everything beneath them, and new nodes are added.
    /// </summary>
    private void ReplaceItems(EvaluationProfile profile, List<EvaluationProfileItemInputDto> items)
    {
        var childrenOf = profile.EvaluationProfileItems
            .Where(i => i.ParentItemId.HasValue)
            .ToLookup(i => i.ParentItemId!.Value);
        var roots = profile.EvaluationProfileItems.Where(i => !i.ParentItemId.HasValue).ToList();

        SyncLevel(profile.Id, null, roots, items, childrenOf);
    }

    private void SyncLevel(
        Guid profileId,
        Guid? parentId,
        List<EvaluationProfileItem> stored,
        List<EvaluationProfileItemInputDto> requested,
        ILookup<Guid, EvaluationProfileItem> childrenOf)
    {
        var storedByKey = IndexByKey(stored);
        var requestedKeys = requested.Select(NodeKey).ToHashSet();

        // The self reference does not cascade in the database: a removed node goes with its subtree, children first.
        foreach (var gone in stored.Where(item => !requestedKeys.Contains(NodeKey(item))))
        {
            var removed = new List<EvaluationProfileItem>();
            CollectSubtree(gone, childrenOf, removed);
            db.EvaluationProfileItems.RemoveRange(removed);
        }

        foreach (var input in requested)
        {
            if (!storedByKey.TryGetValue(NodeKey(input), out var existing))
            {
                foreach (var added in FlattenItems(profileId, parentId, [input]))
                {
                    db.EvaluationProfileItems.Add(added);
                }

                continue;
            }

            var name = input.KpiDefinitionId.HasValue ? null : input.Name!.Trim();
            if (existing.WeightPercent != input.WeightPercent
                || existing.DisplayOrder != input.DisplayOrder
                || existing.Name != name)
            {
                existing.WeightPercent = input.WeightPercent;
                existing.DisplayOrder = input.DisplayOrder;
                existing.Name = name;
                existing.UpdatedAt = DateTimeOffset.UtcNow;
            }

            if (!existing.KpiDefinitionId.HasValue)
            {
                SyncLevel(profileId, existing.Id, childrenOf[existing.Id].ToList(), input.Children, childrenOf);
            }
        }
    }
    /// <summary>Turns the requested tree into flat entities with generated ids and parent links.</summary>
    private static IEnumerable<EvaluationProfileItem> FlattenItems(
        Guid profileId,
        Guid? parentId,
        List<EvaluationProfileItemInputDto> inputs)
    {
        foreach (var input in inputs)
        {
            var item = new EvaluationProfileItem
            {
                Id = Guid.NewGuid(),
                EvaluationProfileId = profileId,
                ParentItemId = parentId,
                KpiDefinitionId = input.KpiDefinitionId,
                Name = input.KpiDefinitionId.HasValue ? null : input.Name!.Trim(),
                WeightPercent = input.WeightPercent,
                DisplayOrder = input.DisplayOrder,
                UpdatedAt = DateTimeOffset.UtcNow,
            };

            yield return item;

            foreach (var child in FlattenItems(profileId, item.Id, input.Children))
            {
                yield return child;
            }
        }
    }

    private static IEnumerable<EvaluationProfileItemInputDto> Descendants(IEnumerable<EvaluationProfileItemInputDto> inputs) =>
        inputs.SelectMany(i => new[] { i }.Concat(Descendants(i.Children)));
    private async Task<EvaluationProfileDto> GetRequiredProfileAsync(Guid id, CancellationToken cancellationToken)
    {
        return await GetProfileByIdAsync(id, cancellationToken)
            ?? throw new NotFoundException("Không tìm thấy hồ sơ đánh giá yêu cầu.");
    }

    private static void EnsureHasItems(EvaluationProfile profile)
    {
        if (profile.EvaluationProfileItems.Count == 0)
        {
            throw new ValidationException("Hồ sơ đánh giá phải có ít nhất một nhóm KPI trước khi kích hoạt.");
        }
    }

    /// <summary>Activation rules on the stored tree: see <see cref="EnsureTreeShape"/>.</summary>
    private static void EnsureTreeIsComplete(IEnumerable<EvaluationProfileItem> items)
    {
        if (ValidateTreeIsComplete(items) is { } error)
        {
            throw new ValidationException(error);
        }
    }

    private static string? ValidateTreeIsComplete(IEnumerable<EvaluationProfileItem> items)
    {
        var all = items.ToList();
        if (all.Count == 0)
        {
            return "Hồ sơ đánh giá phải có ít nhất một nhóm KPI trước khi kích hoạt.";
        }

        var childrenOf = all.Where(i => i.ParentItemId.HasValue).ToLookup(i => i.ParentItemId!.Value);

        if (all.Any(i => !i.ParentItemId.HasValue && i.KpiDefinitionId.HasValue))
        {
            return "Nút gốc phải là một nhóm KPI, không phải một KPI.";
        }

        var rootWeight = all.Where(i => !i.ParentItemId.HasValue).Sum(i => i.WeightPercent);
        if (rootWeight != RequiredTotalWeightPercent)
        {
            return FormatSiblingsTotalError(rootWeight, "gốc");
        }

        foreach (var group in all.Where(i => !i.KpiDefinitionId.HasValue))
        {
            var children = childrenOf[group.Id].ToList();
            if (children.Count == 0)
            {
                return $"Nhóm '{group.Name}' phải có ít nhất một nhóm con hoặc KPI.";
            }

            var childWeight = children.Sum(i => i.WeightPercent);
            if (childWeight != RequiredTotalWeightPercent)
            {
                return FormatSiblingsTotalError(childWeight, $"nhóm '{group.Name}'");
            }
        }

        return null;
    }

    private static string FormatSiblingsTotalError(decimal totalWeightPercent, string where) =>
        $"Tổng trọng số các nút cùng cấp dưới {where} phải bằng đúng {RequiredTotalWeightPercent:0}% (hiện tại {totalWeightPercent:0.####}%).";

    private static void EnsureTotalWeightIsComplete(List<EvaluationProfileItemInputDto> items)
    {
        EnsureSiblingsTotal(items.Sum(i => i.WeightPercent), "gốc");
        foreach (var group in Descendants(items).Where(i => !i.KpiDefinitionId.HasValue))
        {
            EnsureSiblingsTotal(group.Children.Sum(i => i.WeightPercent), $"nhóm '{group.Name}'");
        }
    }

    private static void EnsureSiblingsTotal(decimal totalWeightPercent, string where)
    {
        if (totalWeightPercent != RequiredTotalWeightPercent)
        {
            throw new ValidationException(
                $"Tổng trọng số các nút cùng cấp dưới {where} phải bằng đúng {RequiredTotalWeightPercent:0}% (hiện tại {totalWeightPercent:0.####}%).");
        }
    }
    private static string NormalizeCode(string code)
    {
        if (string.IsNullOrWhiteSpace(code) || code.Trim().Length > 50)
        {
            throw new ValidationException("Mã hồ sơ đánh giá là bắt buộc và tối đa 50 ký tự.");
        }

        return code.Trim();
    }

    private static string NormalizeName(string name)
    {
        if (string.IsNullOrWhiteSpace(name) || name.Trim().Length > 200)
        {
            throw new ValidationException("Tên hồ sơ đánh giá là bắt buộc và tối đa 200 ký tự.");
        }

        return name.Trim();
    }

    private static string? NormalizeDescription(string? description)
    {
        if (string.IsNullOrWhiteSpace(description))
        {
            return null;
        }

        if (description.Trim().Length > 2000)
        {
            throw new ValidationException("Mô tả hồ sơ đánh giá tối đa 2000 ký tự.");
        }

        return description.Trim();
    }

    private static void ValidateEffectivePeriod(DateOnly effectiveFrom, DateOnly? effectiveTo)
    {
        if (effectiveFrom == default)
        {
            throw new ValidationException("Ngày bắt đầu hiệu lực là bắt buộc.");
        }

        if (effectiveTo.HasValue && effectiveTo.Value < effectiveFrom)
        {
            throw new ValidationException(
                $"Ngày kết thúc ({effectiveTo:yyyy-MM-dd}) không được nhỏ hơn ngày bắt đầu ({effectiveFrom:yyyy-MM-dd}).");
        }
    }

    /// <summary>
    /// Shape of a requested tree: roots and sub-nodes are groups with children or KPI leaves without any, a KPI
    /// appears once, siblings share no display order or name, and the tree has at most <see cref="MaxTreeDepth"/> levels.
    /// The sibling totals are enforced on activation only, so a draft may be saved half done.
    /// </summary>
    private static void ValidateItems(List<EvaluationProfileItemInputDto>? items)
    {
        if (items is null)
        {
            throw new ValidationException("Danh sách nhóm KPI là bắt buộc.");
        }

        EnsureTreeShape(items, 1);

        var duplicate = Descendants(items)
            .Where(i => i.KpiDefinitionId.HasValue)
            .GroupBy(i => i.KpiDefinitionId!.Value)
            .FirstOrDefault(g => g.Count() > 1);
        if (duplicate is not null)
        {
            throw new ValidationException($"Danh sách chứa KPI trùng lặp (ID: {duplicate.Key}).");
        }
    }

    private static void EnsureTreeShape(List<EvaluationProfileItemInputDto> level, int depth)
    {
        if (depth > MaxTreeDepth)
        {
            throw new ValidationException($"Cây trọng số tối đa {MaxTreeDepth} cấp.");
        }

        var duplicateName = level
            .Where(i => !i.KpiDefinitionId.HasValue)
            .GroupBy(i => i.Name?.Trim().ToUpperInvariant())
            .FirstOrDefault(g => g.Count() > 1);
        if (duplicateName is not null)
        {
            throw new ValidationException($"Các nhóm cùng cấp không được trùng tên ('{duplicateName.First().Name}').");
        }

        var duplicateOrder = level
            .GroupBy(i => i.DisplayOrder)
            .FirstOrDefault(g => g.Count() > 1);
        if (duplicateOrder is not null)
        {
            throw new ValidationException($"Các nút cùng cấp không được trùng thứ tự hiển thị ({duplicateOrder.Key}).");
        }

        foreach (var item in level)
        {
            ValidateNodeShape(item.Name, item.KpiDefinitionId, item.WeightPercent, item.DisplayOrder);

            if (item.KpiDefinitionId.HasValue)
            {
                if (depth == 1)
                {
                    throw new ValidationException("Nút gốc phải là một nhóm KPI, không phải một KPI.");
                }

                if (item.Children.Count > 0)
                {
                    throw new ValidationException("Một KPI không được có nút con.");
                }
            }
            else
            {
                EnsureTreeShape(item.Children, depth + 1);
            }
        }
    }

    /// <summary>A node is a group (a name) or a KPI leaf (a KPI), never both and never neither.</summary>
    private static void ValidateNodeShape(string? name, Guid? kpiDefinitionId, decimal weightPercent, int displayOrder)
    {
        if (kpiDefinitionId == Guid.Empty)
        {
            throw new ValidationException("KpiDefinitionId không được để trống.");
        }

        var hasName = !string.IsNullOrWhiteSpace(name);
        var isGroup = hasName && !kpiDefinitionId.HasValue;
        var isLeaf = !hasName && kpiDefinitionId.HasValue;
        if (!isGroup && !isLeaf)
        {
            throw new ValidationException("Mỗi nút phải là một nhóm (có tên) hoặc một KPI (có KpiDefinitionId), không phải cả hai.");
        }

        if (isGroup)
        {
            NormalizeNodeName(name!);
        }

        ValidateItemValues(weightPercent, displayOrder);
    }

    private static string NormalizeNodeName(string name)
    {
        if (string.IsNullOrWhiteSpace(name) || name.Trim().Length > 200)
        {
            throw new ValidationException("Tên nhóm KPI là bắt buộc và tối đa 200 ký tự.");
        }

        return name.Trim();
    }
    private static void ValidateItemValues(decimal weightPercent, int displayOrder)
    {
        if (weightPercent <= 0 || weightPercent > RequiredTotalWeightPercent)
        {
            throw new ValidationException(
                $"Trọng số của mỗi nút phải lớn hơn 0 và không vượt quá {RequiredTotalWeightPercent:0}.");
        }

        if (decimal.Round(weightPercent, WeightScale) != weightPercent)
        {
            throw new ValidationException($"Trọng số tối đa {WeightScale} chữ số thập phân.");
        }

        if (displayOrder < 1)
        {
            throw new ValidationException("Thứ tự hiển thị phải từ 1 trở lên.");
        }
    }
}
