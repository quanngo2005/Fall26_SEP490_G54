using G54.BLL.Common.Constants;
using G54.BLL.Common.Exceptions;
using G54.BLL.Common.Extensions;
using G54.BLL.Common.Validation;
using G54.BLL.Dtos.LedgerAdjustment;
using G54.DAL;
using G54.DAL.Entities;
using Microsoft.EntityFrameworkCore;

namespace G54.BLL.Services;

public sealed class LedgerAdjustmentService(AppDbContext db, TimeProvider time, IPermissionService permissions)
    : ILedgerAdjustmentService
{
    public async Task<LedgerAdjustmentDto> AdjustAsync(Guid originalResultId, LedgerAdjustmentRequestDto request,
        Guid actorUserId, CancellationToken ct)
    {
        await using var tx = db.Database.IsRelational() ? await db.Database.BeginTransactionAsync(ct) : null;
        var actor = await db.Accounts.AsNoTracking().Where(a => a.Id == actorUserId)
            .Select(a => a.Employee).SingleOrDefaultAsync(ct)
            ?? throw new UnauthorizedException("Không xác định được nhân sự yêu cầu điều chỉnh.");
        var level = AccessScope.LevelFor(await permissions.GetEffectivePermissionsAsync(actorUserId, ct), "verification", "decide");
        if (level < AccessScope.DeptLevel)
        {
            throw new ForbiddenException("Bạn không có quyền điều chỉnh kết quả.");
        }

        // KPI-CALC F5: serialize competing requests before checking the audit row.
        var source = db.Database.IsNpgsql()
            ? db.VerifiedWorkResults.FromSqlInterpolated($"SELECT * FROM verified_work_result WHERE id = {originalResultId} FOR UPDATE")
            : db.VerifiedWorkResults.Where(r => r.Id == originalResultId);
        var original = await source.SingleOrDefaultAsync(ct)
            ?? throw new NotFoundException("Không tìm thấy kết quả đã xác minh.");
        if (await db.LedgerAdjustments.AsNoTracking().AnyAsync(a => a.OriginalResultId == originalResultId, ct))
        {
            throw new BusinessRuleException(ErrorCodes.LedgerAdjustmentAlreadyApplied, statusCode: 409);
        }
        if (original.Status != VerifiedResultStatus.Valid)
        {
            throw new BusinessRuleException(ErrorCodes.LedgerAdjustmentInvalid, "Kết quả không còn hiệu lực.", 409);
        }

        var items = await db.WorkResultItems.AsNoTracking()
            .Include(i => i.ActualProgress).ThenInclude(p => p.TargetAssignment).ThenInclude(t => t.EvaluationPeriod)
            .Include(i => i.ActualProgress).ThenInclude(p => p.TargetAssignment).ThenInclude(t => t.KpiDefinition)
            .Where(i => i.VerifiedWorkResultId == originalResultId).ToListAsync(ct);
        var matches = items.Where(i => i.ActualProgress.TargetAssignment.KpiDefinitionId == request.KpiDefinitionId).ToList();
        var transfer = request.Kind == LedgerAdjustmentKind.EmployeeTransfer;
        var cancel = request.Kind == LedgerAdjustmentKind.Cancellation;
        var correction = request.Kind == LedgerAdjustmentKind.AmountCorrection;
        if (matches.Count != 1 || !(transfer || cancel || correction)
            || transfer != request.ToEmployeeId.HasValue || correction != request.NewValue.HasValue
            || string.IsNullOrWhiteSpace(request.Reason) || request.Reason.Trim().Length > 500
            || request.ConfirmedByEmployeeId == actor.Id)
        {
            throw new BusinessRuleException(ErrorCodes.LedgerAdjustmentInvalid);
        }

        var line = matches[0];
        var after = cancel ? 0m : request.NewValue ?? line.RawValue;
        const decimal ledgerLimit = 100_000_000_000_000m;
        if (after != decimal.Round(after, 4) || Math.Abs(after) >= ledgerLimit
            || Math.Abs(decimal.Round(after * line.MultiplierApplied, 4)) >= ledgerLimit
            || (correction && after < 0 && !VerifiedResultRecorder.AllowsSignedActual(line.ActualProgress.TargetAssignment.KpiDefinition)))
        {
            throw new BusinessRuleException(ErrorCodes.LedgerAdjustmentInvalid);
        }

        var affected = items.Select(i => i.EmployeeId).ToHashSet();
        if (request.ToEmployeeId is Guid recipient)
        {
            var date = line.ActualProgress.ProgressDate;
            var history = db.EmployeeDepartmentHistories.AsNoTracking().Where(h => h.EmployeeId == recipient);
            var active = await history.AnyAsync(ct)
                ? await history.AnyAsync(h => h.EffectiveFrom <= date && (h.EffectiveTo == null || date < h.EffectiveTo), ct)
                : await db.Employees.AsNoTracking().AnyAsync(e => e.Id == recipient && e.Status == EmployeeStatus.Active, ct);
            if (!active || recipient == line.EmployeeId
                || await db.Employees.AnyAsync(e => e.Id == recipient && e.HireDate > date, ct))
            {
                throw new BusinessRuleException(ErrorCodes.LedgerAdjustmentInvalid, "Nhân sự nhận kết quả không hợp lệ tại ngày ghi nhận.");
            }
            affected.Add(recipient);
        }
        if (!await CoversAsync(level, actor.DepartmentId, affected, ct))
        {
            throw new ForbiddenException("Nhân sự nằm ngoài phạm vi điều chỉnh của bạn.");
        }
        if (!await CanConfirmAsync(request.ConfirmedByEmployeeId, affected, ct))
        {
            throw new BusinessRuleException(ErrorCodes.LedgerAdjustmentInvalid, "Người xác nhận không có quyền duyệt với các nhân sự liên quan.");
        }
        foreach (var item in items)
        {
            PeriodLockGuard.EnsureWritable(item.ActualProgress.TargetAssignment.EvaluationPeriod);
        }
        foreach (var date in items.Select(i => i.ActualProgress.ProgressDate).Distinct())
        {
            await VerifiedResultRecorder.EnsureProgressDateWritableAsync(db, date, time.GetBusinessNow(), ct);
        }

        var now = time.GetUtcNow();
        var replacement = cancel ? null : new VerifiedWorkResult
        {
            Id = Guid.NewGuid(),
            VerificationId = original.VerificationId,
            WorkTransactionId = original.WorkTransactionId,
            Status = VerifiedResultStatus.Valid,
            VerifiedAt = now,
            UpdatedAt = now,
        };
        // KPI-CALC F5: both origin FKs are unique. Release them and flush the subtraction trigger before replay.
        if (replacement is not null)
        {
            original.VerificationId = null;
            original.WorkTransactionId = null;
        }
        original.Status = VerifiedResultStatus.Invalid;
        original.InvalidatedAt = original.UpdatedAt = now;
        await db.SaveChangesAsync(ct);

        if (replacement is not null)
        {
            db.VerifiedWorkResults.Add(replacement);
            foreach (var item in items)
            {
                var tracked = db.ActualProgresses.Local.FirstOrDefault(p => p.Id == item.ActualProgressId);
                if (tracked is not null)
                {
                    await db.Entry(tracked).ReloadAsync(ct);
                }
                await VerifiedResultRecorder.AddAdjustmentItemAsync(db, replacement.Id, item,
                    item == line ? after : item.RawValue, item == line ? request.ToEmployeeId : null, now, ct);
            }
        }

        var audit = new LedgerAdjustment
        {
            Id = Guid.NewGuid(),
            Kind = request.Kind,
            OriginalResultId = original.Id,
            ReplacementResultId = replacement?.Id,
            KpiDefinitionId = request.KpiDefinitionId,
            FromEmployeeId = line.EmployeeId,
            ToEmployeeId = request.ToEmployeeId,
            ValueBefore = line.RawValue,
            ValueAfter = after,
            Reason = request.Reason.Trim(),
            RequestedBy = actor.Id,
            ConfirmedBy = request.ConfirmedByEmployeeId,
            BusinessDate = time.GetBusinessToday(),
            CreatedAt = now,
        };
        db.LedgerAdjustments.Add(audit);
        await db.SaveChangesAsync(ct);
        if (tx is not null)
        {
            await tx.CommitAsync(ct);
        }
        return new LedgerAdjustmentDto(audit.Id, audit.Kind, audit.OriginalResultId, audit.ReplacementResultId,
            audit.KpiDefinitionId, audit.FromEmployeeId, audit.ToEmployeeId, audit.ValueBefore, audit.ValueAfter,
            audit.Reason, audit.RequestedBy, audit.ConfirmedBy, audit.BusinessDate, audit.CreatedAt);
    }

    private async Task<bool> CoversAsync(int level, Guid departmentId, HashSet<Guid> employeeIds, CancellationToken ct)
    {
        if (level >= AccessScope.AllLevel)
        {
            return true;
        }

        var hierarchy = await DepartmentHierarchy.LoadAsync(db.Departments.AsNoTracking(), ct);
        return AccessScope.DepartmentsInScope(level, departmentId, hierarchy) is { } covered
            && !await db.Employees.AsNoTracking().AnyAsync(e => employeeIds.Contains(e.Id) && !covered.Contains(e.DepartmentId), ct);
    }

    // The confirmer could have made the same adjustment: an active account whose verification:decide covers everyone affected.
    private async Task<bool> CanConfirmAsync(Guid employeeId, HashSet<Guid> affected, CancellationToken ct)
    {
        var confirmer = await db.Accounts.AsNoTracking()
            .Where(a => a.EmployeeId == employeeId && !a.IsLocked && a.Employee.Status == EmployeeStatus.Active)
            .Select(a => new { a.Id, a.Employee.DepartmentId })
            .SingleOrDefaultAsync(ct);
        if (confirmer is null)
        {
            return false;
        }

        var level = AccessScope.LevelFor(await permissions.GetEffectivePermissionsAsync(confirmer.Id, ct), "verification", "decide");
        return level >= AccessScope.DeptLevel && await CoversAsync(level, confirmer.DepartmentId, affected, ct);
    }
}
