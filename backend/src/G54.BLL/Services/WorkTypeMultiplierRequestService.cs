using G54.BLL.Common.Exceptions;
using G54.BLL.Common.Extensions;
using G54.BLL.Dtos.WorkType;
using G54.DAL;
using G54.DAL.Entities;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace G54.BLL.Services;

public sealed class WorkTypeMultiplierRequestService(AppDbContext db, IPermissionService permissions, TimeProvider time) : IWorkTypeMultiplierRequestService
{
    public async Task<MultiplierRequestDto> CreateAsync(Guid workTypeId, Guid accountId, CreateMultiplierRequestDto dto, CancellationToken ct)
    {
        if (dto.KpiDefinitionId == Guid.Empty || dto.EffectiveFrom == default || dto.ProposedMultiplier < 0.0001m ||
            dto.ProposedMultiplier > 10m || decimal.Round(dto.ProposedMultiplier, 4) != dto.ProposedMultiplier)
            throw new ValidationException("KPI, ngày bắt đầu hoặc hệ số đề xuất không hợp lệ.");

        await using var transaction = await WorkTypeTransaction.LockAsync(db, workTypeId, ct);
        var workType = await db.WorkTypes.SingleOrDefaultAsync(w => w.Id == workTypeId, ct)
            ?? throw new NotFoundException("WorkType", workTypeId);
        if (workType.ProductCode is null) throw new ConflictException("Loại công việc chưa có mã sản phẩm.");
        var mapping = await db.WorkTypeKpis.SingleOrDefaultAsync(k => k.WorkTypeId == workTypeId &&
            k.KpiDefinitionId == dto.KpiDefinitionId && k.EffectiveFrom == dto.EffectiveFrom, ct)
            ?? throw new NotFoundException("WorkType KPI", dto.KpiDefinitionId);
        if (mapping.EffectiveTo < time.GetBusinessToday()) throw new ConflictException("Liên kết KPI đã hết hiệu lực.");
        if (await db.WorkTypeMultiplierRequests.AnyAsync(r => r.WorkTypeId == workTypeId &&
            r.KpiDefinitionId == dto.KpiDefinitionId && r.Status == "PENDING_APPROVAL", ct))
            throw new ConflictException("KPI đã có đề xuất đang chờ duyệt.");

        var request = new WorkTypeMultiplierRequest
        {
            Id = Guid.NewGuid(),
            WorkTypeId = workTypeId,
            KpiDefinitionId = dto.KpiDefinitionId,
            ProductCode = workType.ProductCode,
            EffectiveFrom = mapping.EffectiveFrom,
            EffectiveTo = mapping.EffectiveTo,
            OriginalMultiplier = mapping.Multiplier,
            ProposedMultiplier = dto.ProposedMultiplier,
            Status = "PENDING_APPROVAL",
            SubmittedBy = accountId,
            SubmittedAt = time.GetUtcNow(),
        };
        db.WorkTypeMultiplierRequests.Add(request);
        try { await db.SaveChangesAsync(ct); }
        catch (DbUpdateException ex) when (ex.InnerException is PostgresException
        { SqlState: PostgresErrorCodes.UniqueViolation, ConstraintName: "uq_work_type_multiplier_request_pending" })
        {
            throw new ConflictException("KPI đã có đề xuất đang chờ duyệt.");
        }
        var result = await GetAsync(request.Id, ct);
        if (transaction is not null) await transaction.CommitAsync(ct);
        return result;
    }

    public async Task<List<MultiplierRequestDto>> HistoryAsync(Guid workTypeId, Guid accountId, CancellationToken ct)
    {
        if (!await permissions.HasPermissionAsync(accountId, "work-type", "manage", "All", ct) &&
            !await permissions.HasPermissionAsync(accountId, "work-type", "approve", "All", ct))
            throw new ForbiddenException();
        if (!await db.WorkTypes.AnyAsync(w => w.Id == workTypeId, ct)) throw new NotFoundException("WorkType", workTypeId);
        return await Project(db.WorkTypeMultiplierRequests.AsNoTracking().Where(r => r.WorkTypeId == workTypeId)
            .OrderByDescending(r => r.SubmittedAt)).ToListAsync(ct);
    }

    public Task<List<MultiplierRequestDto>> QueueAsync(string? status, CancellationToken ct)
    {
        if (status is not null && status != "PENDING_APPROVAL") throw new ValidationException("Trạng thái hàng chờ không hợp lệ.");
        return Project(db.WorkTypeMultiplierRequests.AsNoTracking().Where(r => r.Status == "PENDING_APPROVAL")
            .OrderBy(r => r.SubmittedAt)).ToListAsync(ct);
    }

    public async Task<MultiplierRequestDto> DecideAsync(Guid workTypeId, Guid requestId, Guid accountId, bool approve, string? reason, CancellationToken ct)
    {
        var trimmedReason = reason?.Trim();
        if (!approve && (string.IsNullOrEmpty(trimmedReason) || trimmedReason.Length > 500))
            throw new ValidationException("Lý do từ chối là bắt buộc và tối đa 500 ký tự.");
        await using var transaction = await WorkTypeTransaction.LockAsync(db, workTypeId, ct);
        var workType = await db.WorkTypes.SingleOrDefaultAsync(w => w.Id == workTypeId, ct)
            ?? throw new NotFoundException("WorkType", workTypeId);
        var request = await db.WorkTypeMultiplierRequests.SingleOrDefaultAsync(r => r.Id == requestId && r.WorkTypeId == workTypeId, ct)
            ?? throw new NotFoundException("Multiplier request", requestId);
        if (request.Status != "PENDING_APPROVAL") throw new ConflictException("Đề xuất không còn chờ duyệt.");
        if (approve)
        {
            var today = time.GetBusinessToday();
            var mapping = await db.WorkTypeKpis.SingleOrDefaultAsync(k => k.WorkTypeId == workTypeId &&
                k.KpiDefinitionId == request.KpiDefinitionId && k.EffectiveFrom == request.EffectiveFrom, ct);
            if (workType.ProductCode != request.ProductCode || mapping is null || mapping.EffectiveTo != request.EffectiveTo ||
                mapping.Multiplier != request.OriginalMultiplier || mapping.EffectiveTo < today)
                throw new ConflictException("Cấu hình đã thay đổi; không thể duyệt đề xuất.");
            var start = request.EffectiveFrom > today ? request.EffectiveFrom : today;
            if (start == mapping.EffectiveFrom)
            {
                mapping.Multiplier = request.ProposedMultiplier;
                mapping.UpdatedAt = time.GetUtcNow();
            }
            else
            {
                var originalEnd = mapping.EffectiveTo;
                mapping.EffectiveTo = start.AddDays(-1);
                mapping.UpdatedAt = time.GetUtcNow();
                await db.SaveChangesAsync(ct);
                db.WorkTypeKpis.Add(new WorkTypeKpi
                {
                    Id = Guid.NewGuid(),
                    WorkTypeId = mapping.WorkTypeId,
                    KpiDefinitionId = mapping.KpiDefinitionId,
                    IsRequired = mapping.IsRequired,
                    ValueSource = mapping.ValueSource,
                    Multiplier = request.ProposedMultiplier,
                    EffectiveFrom = start,
                    EffectiveTo = originalEnd,
                    UpdatedAt = time.GetUtcNow(),
                });
            }
            workType.UpdatedAt = time.GetUtcNow();
        }
        request.Status = approve ? "APPROVED" : "REJECTED";
        request.Reason = approve ? null : trimmedReason;
        request.DecidedBy = accountId;
        request.DecidedAt = time.GetUtcNow();
        await db.SaveChangesAsync(ct);
        var result = await GetAsync(request.Id, ct);
        if (transaction is not null) await transaction.CommitAsync(ct);
        return result;
    }

    private static IQueryable<MultiplierRequestDto> Project(IQueryable<WorkTypeMultiplierRequest> query) => query.Select(r => new MultiplierRequestDto(
        r.Id, r.WorkTypeId, r.WorkType.Code, r.WorkType.Name, r.KpiDefinitionId, r.KpiDefinition.Code, r.KpiDefinition.Name,
        r.ProductCode, r.EffectiveFrom, r.EffectiveTo, r.OriginalMultiplier, r.ProposedMultiplier, r.Status, r.Reason,
        r.SubmittedBy, r.SubmittedAt, r.DecidedBy, r.DecidedAt));

    private async Task<MultiplierRequestDto> GetAsync(Guid id, CancellationToken ct) =>
        await Project(db.WorkTypeMultiplierRequests.AsNoTracking().Where(r => r.Id == id)).SingleAsync(ct);
}
