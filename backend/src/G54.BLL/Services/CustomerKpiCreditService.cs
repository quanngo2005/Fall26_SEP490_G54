using G54.BLL.Common;
using G54.BLL.Common.Constants;
using G54.BLL.Common.Exceptions;
using G54.BLL.Common.Extensions;
using G54.BLL.Common.Validation;
using G54.BLL.Dtos.CustomerCifEvent;
using G54.DAL;
using G54.DAL.Entities;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace G54.BLL.Services;

public interface ICustomerKpiCreditService
{
    Task<CustomerCifEventResultDto> RecordCifOpeningAsync(RecordCifOpeningRequestDto request, Guid actorUserId, CancellationToken ct);

    Task<CustomerCifEventResultDto> ReverseCreditAsync(Guid creditId, ReverseCifCreditRequestDto request, Guid actorUserId, CancellationToken ct);
}

public sealed class CustomerKpiCreditService(AppDbContext db, TimeProvider time, IPermissionService permissions)
    : ICustomerKpiCreditService
{
    // KPI-CALC P3D-07: save identities before linking Leads. EF rolls a conflicting batch back to its savepoint.
    internal static Task<Dictionary<string, Customer>> ResolveCustomersAsync(
        AppDbContext context, Dictionary<string, string?> names, CancellationToken ct) =>
        ResolveAsync(context, names, isPhone: false, ct);

    /// <summary>The customers known only by phone.</summary>
    internal static Task<Dictionary<string, Customer>> ResolvePhonesAsync(
        AppDbContext context, Dictionary<string, string?> names, CancellationToken ct) =>
        ResolveAsync(context, names, isPhone: true, ct);

    private static async Task<Dictionary<string, Customer>> ResolveAsync(
        AppDbContext context, Dictionary<string, string?> names, bool isPhone, CancellationToken ct)
    {
        var keys = names.Keys.ToArray();
        var query = isPhone
            ? context.Customers.Where(c => c.Cif == null && keys.Contains(c.Phone!))
            : context.Customers.Where(c => c.Cif != null && keys.Contains(c.Cif));
        string KeyOf(Customer customer) => isPhone ? customer.Phone! : customer.Cif!;
        var found = await query.ToDictionaryAsync(KeyOf, ct);
        while (found.Count < names.Count)
        {
            var missing = names.Where(p => !found.ContainsKey(p.Key)).Select(p => new Customer
            {
                Id = Guid.NewGuid(),
                Cif = isPhone ? null : p.Key,
                Phone = isPhone ? p.Key : null,
                FullName = p.Value,
                CreatedAt = DateTimeOffset.UtcNow,
                EventStatus = CustomerEventStatus.Pending,
            }).ToList();
            context.Customers.AddRange(missing);
            try
            {
                await context.SaveChangesAsync(ct);
                foreach (var customer in missing)
                {
                    found.Add(KeyOf(customer), customer);
                }
            }
            catch (DbUpdateException ex) when (PostgresConflict.IsUniqueViolation(ex)
                && ex.InnerException is PostgresException { ConstraintName: "uq_customer_cif" or "uq_customer_phone_without_cif" })
            {
                foreach (var customer in missing)
                {
                    context.Entry(customer).State = EntityState.Detached;
                }

                var reloaded = await query.ToDictionaryAsync(KeyOf, ct);
                if (reloaded.Count <= found.Count)
                {
                    throw;
                }

                found = reloaded;
            }
        }

        return found;
    }

    // KPI-CALC P3D-06: serialize the evidence and credit decision even when the CIF does not exist yet.
    public async Task<CustomerCifEventResultDto> RecordCifOpeningAsync(
        RecordCifOpeningRequestDto request, Guid actorUserId, CancellationToken ct)
    {
        var cif = request.Cif?.Trim().ToUpperInvariant();
        var source = request.CreationEventSource?.Trim();
        var reference = request.CreationEventReference?.Trim();
        var date = request.CifOpenedOn;
        var employeeId = request.CreditedEmployeeId;
        if (cif is null or { Length: 0 or > 50 } || request.FullName?.Length > 200 || employeeId == Guid.Empty
            || source is null or { Length: 0 or > 50 } || reference is null or { Length: 0 or > 100 })
        {
            throw new ValidationException("Thông tin khách hàng, nhân viên hoặc chứng từ mở CIF không hợp lệ.");
        }

        if (date == default || date > time.GetBusinessToday())
        {
            throw new ValidationException("Ngày mở CIF là bắt buộc và không được sau hôm nay.");
        }

        await using var transaction = db.Database.IsRelational() ? await db.Database.BeginTransactionAsync(ct) : null;
        var department = await EnsureScopeAsync(actorUserId, employeeId, date, ct);
        await VerifiedResultRecorder.AdvisoryLockAsync(db, $"customer:{cif}", ct);
        var customers = await ResolveCustomersAsync(db, new() { [cif] = request.FullName?.Trim() }, ct);
        var customer = customers[cif];
        if (customer.EventStatus == CustomerEventStatus.Invalid
            && customer.CreationEventSource == source && customer.CreationEventReference == reference)
        {
            throw new ConflictException(ErrorCodes.GetDefaultMessage(ErrorCodes.CifEvidenceRevoked), ErrorCodes.CifEvidenceRevoked);
        }

        if (customer.EventStatus == CustomerEventStatus.Verified &&
            (customer.CreationEventSource != source || customer.CreationEventReference != reference
                || customer.CreditedEmployeeId != employeeId || customer.CifOpenedOn != date))
        {
            throw new ConflictException("CIF đã được xác minh với thông tin mở khác.");
        }

        if (customer.EventStatus != CustomerEventStatus.Verified)
        {
            if (await db.Customers.AnyAsync(c => c.Id != customer.Id && c.CreationEventSource == source
                && c.CreationEventReference == reference, ct))
            {
                throw new ConflictException("Chứng từ mở CIF đã được sử dụng.");
            }

            customer.EventStatus = CustomerEventStatus.Verified;
            customer.CifOpenedOn = date;
            customer.CreditedEmployeeId = employeeId;
            customer.CreationEventSource = source;
            customer.CreationEventReference = reference;
            customer.UpdatedAt = time.GetUtcNow();
        }

        var result = await CreditAsync(customer.Id, employeeId, date, department, ct);
        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException ex) when (PostgresConflict.IsUniqueViolation(ex)
            && ex.InnerException is PostgresException { ConstraintName: "uq_customer_creation_event" })
        {
            throw new ConflictException("Chứng từ mở CIF đã được sử dụng.");
        }

        if (transaction is not null)
        {
            await transaction.CommitAsync(ct);
        }

        return result;
    }

    // KPI-CALC CT14: revoked evidence takes back its one NEW_CUST in one transaction. The credit row keeps who, when and
    // why; the Customer keeps its evidence as INVALID, so only a different, valid event can credit it again.
    public async Task<CustomerCifEventResultDto> ReverseCreditAsync(
        Guid creditId, ReverseCifCreditRequestDto request, Guid actorUserId, CancellationToken ct)
    {
        var reason = request.Reason?.Trim();
        if (reason is null or { Length: 0 or > 500 })
        {
            throw new ValidationException("Lý do hủy ghi nhận là bắt buộc, tối đa 500 ký tự.");
        }

        await using var transaction = db.Database.IsRelational() ? await db.Database.BeginTransactionAsync(ct) : null;
        var cif = await db.CustomerKpiCredits.Where(c => c.Id == creditId)
            .Join(db.Customers, c => c.CustomerId, c => c.Id, (_, customer) => customer.Cif)
            .SingleOrDefaultAsync(ct) ?? throw new NotFoundException("Không tìm thấy ghi nhận khách hàng mới.");
        await VerifiedResultRecorder.AdvisoryLockAsync(db, $"customer:{cif}", ct);
        var credit = await db.CustomerKpiCredits.SingleAsync(c => c.Id == creditId, ct);
        if (credit.Status == CustomerKpiCreditStatus.Reversed)
        {
            throw new ConflictException(
                ErrorCodes.GetDefaultMessage(ErrorCodes.CustomerCreditAlreadyReversed), ErrorCodes.CustomerCreditAlreadyReversed);
        }

        await EnsureScopeAsync(actorUserId, credit.EmployeeId, credit.ProgressDate, ct);
        var target = await db.TargetAssignments.Include(t => t.EvaluationPeriod).SingleAsync(t => t.Id == credit.TargetAssignmentId, ct);
        PeriodLockGuard.EnsureWritable(target.EvaluationPeriod);
        await VerifiedResultRecorder.EnsureProgressDateWritableAsync(db, credit.ProgressDate, time.GetBusinessNow(), ct);

        var now = time.GetUtcNow();
        await VerifiedResultRecorder.AddToProgressAsync(db, target, credit.ProgressDate, -credit.Value, null, now, ct);
        var actor = await db.Accounts.Where(a => a.Id == actorUserId).Select(a => a.EmployeeId).SingleAsync(ct);
        credit.Status = CustomerKpiCreditStatus.Reversed;
        credit.ReversedAt = now;
        credit.ReversedBy = actor;
        credit.ReversalReason = reason;
        var customer = await db.Customers.SingleAsync(c => c.Id == credit.CustomerId, ct);
        customer.EventStatus = CustomerEventStatus.Invalid;
        customer.UpdatedAt = now;
        await db.SaveChangesAsync(ct);
        if (transaction is not null)
        {
            await transaction.CommitAsync(ct);
        }

        return new CustomerCifEventResultDto(customer.Id, customer.EventStatus, credit.Status, credit.Id, null);
    }

    private async Task<Guid?> EnsureScopeAsync(Guid actor, Guid employee, DateOnly date, CancellationToken ct)
    {
        var manager = await db.Accounts.AsNoTracking().Where(a => a.Id == actor && !a.IsLocked
                && a.Employee.Status == EmployeeStatus.Active)
            .Select(a => a.Employee).SingleOrDefaultAsync(ct)
            ?? throw new UnauthorizedException("Không xác định được nhân viên từ tài khoản hiện tại.");
        var grants = await permissions.GetEffectivePermissionsAsync(actor, ct);
        var level = AccessScope.LevelFor(grants, "verification", "decide");
        var current = await db.Employees.Where(e => e.Id == employee).Select(e => (Guid?)e.DepartmentId).SingleOrDefaultAsync(ct)
            ?? throw new NotFoundException("Không tìm thấy nhân viên mở CIF.");
        var history = await EmployeeDepartmentTimeline.LoadAsync(db.EmployeeDepartmentHistories, [employee], date, date, ct);
        var department = history.DepartmentOn(employee, date);
        if (level < AccessScope.AllLevel)
        {
            var hierarchy = await DepartmentHierarchy.LoadAsync(db.Departments.AsNoTracking(), ct);
            var covered = AccessScope.DepartmentsInScope(level, manager.DepartmentId, hierarchy);
            if (covered is null || !covered.Contains(department ?? current))
            {
                throw new ForbiddenException("Nhân viên mở CIF nằm ngoài phạm vi phòng ban được phân quyền.");
            }
        }

        return department;
    }

    // KPI-CALC P3R-05: preserve evidence but never post provisional progress.
    private async Task<CustomerCifEventResultDto> CreditAsync(Guid customerId, Guid employee, DateOnly date, Guid? department, CancellationToken ct)
    {
        CustomerCifEventResultDto Pending(string reason) => new(customerId, CustomerEventStatus.Verified, "PENDING_RECONCILIATION", null, reason);
        CustomerCifEventResultDto Recorded(Guid id) => new(customerId, CustomerEventStatus.Verified, CustomerKpiCreditStatus.Recorded, id, null);

        var existing = await db.CustomerKpiCredits.SingleOrDefaultAsync(c => c.CustomerId == customerId
            && c.Status == CustomerKpiCreditStatus.Recorded, ct);
        if (existing is not null)
        {
            return Recorded(existing.Id);
        }

        TargetAssignment? target = null;
        var ids = await db.KpiDefinitions.Where(k => k.CreditedFromCifEvent).Select(k => k.Id).ToListAsync(ct);
        foreach (var id in ids)
        {
            var candidate = await VerifiedResultRecorder.FindActiveTargetAsync(db, id, employee, date, ct);
            if (candidate is not null && target is not null)
            {
                return Pending("AMBIGUOUS_CIF_TARGET");
            }

            target ??= candidate;
        }

        if (target is null)
        {
            return Pending(ErrorCodes.KpiTargetNotAssigned);
        }

        if (department is null)
        {
            return Pending("MISSING_DEPARTMENT_HISTORY");
        }

        try
        {
            await VerifiedResultRecorder.EnsureProgressDateWritableAsync(db, date, time.GetBusinessNow(), ct);
        }
        catch (ConflictException ex) when (ex.ErrorCode is ErrorCodes.PeriodLocked or ErrorCodes.MonthHardLocked)
        {
            return Pending(ex.ErrorCode);
        }

        var now = time.GetUtcNow();
        var progress = await VerifiedResultRecorder.AddToProgressAsync(db, target, date, 1m, null, now, ct);
        var credit = new CustomerKpiCredit
        {
            Id = Guid.NewGuid(),
            CustomerId = customerId,
            EmployeeId = employee,
            ProgressDate = date,
            TargetAssignmentId = target.Id,
            ActualProgressId = progress.Id,
            Value = 1m,
            RecordedAt = now,
        };
        db.CustomerKpiCredits.Add(credit);
        return Recorded(credit.Id);
    }
}
