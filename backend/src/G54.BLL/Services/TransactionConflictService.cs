using System.Text.Json;
using G54.BLL.Common.Constants;
using G54.BLL.Common.Exceptions;
using G54.BLL.Common.Models;
using G54.BLL.Dtos.TransactionConflict;
using G54.DAL;
using G54.DAL.Entities;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;

namespace G54.BLL.Services;

public sealed class TransactionConflictService(AppDbContext db, TimeProvider time, IPermissionService permissions)
    : ITransactionConflictService
{
    private const string AuditEntity = nameof(TransactionConflict);
    private const string AuditAction = "Resolve";
    private const int MaxNoteLength = 500;
    private const int MaxPageSize = 100;

    public async Task<PagedResult<TransactionConflictDto>> ListAsync(
        Guid accountId, TransactionConflictFilterDto filter, CancellationToken ct = default)
    {
        var status = string.IsNullOrWhiteSpace(filter.Status) ? TransactionConflictStatus.Open : filter.Status.Trim().ToUpperInvariant();
        if (status is not (TransactionConflictStatus.Open or TransactionConflictStatus.Resolved))
        {
            throw new ValidationException($"status must be {TransactionConflictStatus.Open} or {TransactionConflictStatus.Resolved}.");
        }

        var page = Math.Max(filter.Page, 1);
        var pageSize = Math.Clamp(filter.PageSize, 1, MaxPageSize);
        var (_, inScope, _) = await VerificationScope.ResolveAsync(db, permissions, accountId, ct);
        var query = Conflicts().Where(c => c.Row.Status == status);
        if (inScope is not null)
        {
            query = query.Where(c => inScope.Contains(c.Incoming.DepartmentId) && inScope.Contains(c.Recorded.DepartmentId));
        }

        var total = await query.CountAsync(ct);
        var offset = (long)(page - 1) * pageSize;
        var items = offset >= total
            ? []
            : await ToDtosAsync(query.OrderBy(c => c.Row.CreatedAt).ThenBy(c => c.Row.Id).Skip((int)offset).Take(pageSize), ct);
        return new PagedResult<TransactionConflictDto>(items, total, page, pageSize);
    }

    public async Task<TransactionConflictDto> ResolveAsync(
        Guid id, Guid accountId, ResolveTransactionConflictDto request, CancellationToken ct = default)
    {
        var note = request.Note?.Trim();
        if (note is null or { Length: 0 or > MaxNoteLength })
        {
            throw new ValidationException($"note is required, at most {MaxNoteLength} characters.");
        }

        var (callerId, inScope, _) = await VerificationScope.ResolveAsync(db, permissions, accountId, ct);
        await using var transaction = await RowLock.BeginAsync(db, $"SELECT 1 FROM transaction_conflict WHERE id = {id} FOR UPDATE", ct);
        var conflict = await Conflicts().SingleOrDefaultAsync(c => c.Row.Id == id, ct)
            ?? throw new NotFoundException("Tranh chấp giao dịch", id);
        if (inScope is not null
            && (!inScope.Contains(conflict.Incoming.DepartmentId) || !inScope.Contains(conflict.Recorded.DepartmentId)))
        {
            throw VerificationScope.OutOfScope();
        }

        if (callerId == conflict.Incoming.Id || callerId == conflict.Recorded.Id)
        {
            throw new ForbiddenException("Bạn không thể tự xử lý giao dịch của chính mình.");
        }

        if (conflict.Row.Status != TransactionConflictStatus.Open)
        {
            throw new BusinessRuleException(ErrorCodes.TransactionConflictResolved, statusCode: StatusCodes.Status409Conflict);
        }

        conflict.Row.Status = TransactionConflictStatus.Resolved;
        db.AuditLogs.Add(new AuditLog
        {
            Id = Guid.NewGuid(),
            EntityName = AuditEntity,
            EntityId = id.ToString(),
            Action = AuditAction,
            NewValues = JsonSerializer.Serialize(new Resolution(note)),
            ActorId = accountId,
            OccurredAt = time.GetUtcNow(),
        });
        await db.SaveChangesAsync(ct);
        var result = (await ToDtosAsync(Conflicts().Where(c => c.Row.Id == id), ct))[0];
        if (transaction is not null)
        {
            await transaction.CommitAsync(ct);
        }

        return result;
    }

    // The incoming side is a Core row, or a submission for conflicts opened by an approval before Work Phase 2.
    private IQueryable<Conflict> Conflicts() =>
        from row in db.TransactionConflicts
        join recorded in db.TransactionEvents on row.TransactionCode equals recorded.TransactionCode
        join owner in db.Employees on recorded.EmployeeId equals owner.Id
        from incoming in db.Employees
        where db.ImportedTransactions.Any(t => t.Id == row.ImportedTransactionId && t.EmployeeId == incoming.Id)
            || db.ResultSubmissions.Any(s => s.Id == row.ResultSubmissionId && s.Work.AssigneeEmployeeId == incoming.Id)
        select new Conflict { Row = row, ResultId = recorded.VerifiedWorkResultId, Recorded = owner, Incoming = incoming };

    private async Task<List<TransactionConflictDto>> ToDtosAsync(IQueryable<Conflict> page, CancellationToken ct)
    {
        var rows = await page.AsNoTracking().ToListAsync(ct);
        var resultIds = rows.Select(r => r.ResultId).ToList();
        var lines = await db.WorkResultItems.AsNoTracking()
            .Where(i => resultIds.Contains(i.VerifiedWorkResultId))
            .Select(i => new
            {
                i.VerifiedWorkResultId,
                Kpi = new ConflictKpiDto(
                    i.ActualProgress.TargetAssignment.KpiDefinitionId, i.ActualProgress.TargetAssignment.KpiDefinition.Code, i.EmployeeId, i.RawValue),
            })
            .ToListAsync(ct);
        var adjusted = await db.LedgerAdjustments.AsNoTracking()
            .Where(a => resultIds.Contains(a.OriginalResultId)).Select(a => a.OriginalResultId).ToListAsync(ct);

        var ids = rows.Select(r => r.Row.Id.ToString()).ToList();
        var resolutions = await (
            from log in db.AuditLogs.AsNoTracking()
            where log.EntityName == AuditEntity && log.Action == AuditAction && ids.Contains(log.EntityId)
            join account in db.Accounts on log.ActorId equals account.Id
            select new { log.EntityId, log.NewValues, log.OccurredAt, account.Employee.FullName }).ToDictionaryAsync(l => l.EntityId, ct);

        return rows.ConvertAll(r =>
        {
            var resolution = resolutions.GetValueOrDefault(r.Row.Id.ToString());
            return new TransactionConflictDto(
                r.Row.Id,
                r.Row.TransactionCode,
                r.Row.Status,
                new ConflictSideDto(r.Row.IncomingAmount, r.Row.IncomingDate, ToDto(r.Incoming)),
                new ConflictSideDto(r.Row.RecordedAmount, r.Row.RecordedDate, ToDto(r.Recorded)),
                r.ResultId,
                adjusted.Contains(r.ResultId),
                [.. lines.Where(l => l.VerifiedWorkResultId == r.ResultId).Select(l => l.Kpi)],
                r.Row.CreatedAt,
                resolution?.FullName,
                resolution?.OccurredAt,
                resolution?.NewValues is { } values ? JsonSerializer.Deserialize<Resolution>(values)!.Note : null);
        });

        static ConflictEmployeeDto ToDto(Employee employee) => new(employee.Id, employee.EmployeeCode, employee.FullName);
    }

    private sealed record Resolution(string Note);

    private sealed class Conflict
    {
        public TransactionConflict Row { get; init; } = null!;
        public Guid ResultId { get; init; }
        public Employee Recorded { get; init; } = null!;
        public Employee Incoming { get; init; } = null!;
    }
}
