using G54.BLL.Common.Constants;
using G54.BLL.Common.Exceptions;
using G54.BLL.Dtos.TargetAllocation;
using G54.DAL.Entities;
using Microsoft.EntityFrameworkCore;

namespace G54.BLL.Services;

/// <summary>
/// Transfer of one employee's targets to colleagues (docs/api/TARGET_ALLOCATION_CONTRACT.md, "Employee plan: transfer
/// targets"), month by month from <c>fromMonth</c>: ended or locked months stay; in the running month the employee keeps
/// what was achieved and the rest moves; later months move whole. The receivers' parts of each month must add up to what
/// moves, so the department totals never change. Secondary targets (by quarter) move along or are dropped.
/// </summary>
public sealed partial class EmployeePeriodService
{
    private const string SecondaryMove = "MOVE";
    private const string SecondaryDrop = "DROP";

    /// <summary>What leaves the employee in one KPI: per open month the current number, the achieved, what stays and what moves.</summary>
    private sealed record TransferPlan(
        KpiDefinition Kpi, TargetAssignment DeptYear, List<int> Months, decimal[] Current, decimal[] Achieved, decimal[] Keeps, decimal[] Transfer);

    /// <summary>The secondary rows (year and quarters) of the department's employees.</summary>
    private sealed record SecondaryTargets(List<TargetAssignment> Years, List<TargetAssignment> Quarters)
    {
        public TargetAssignment? YearOf(Guid deptYearId, Guid employeeId) =>
            Years.FirstOrDefault(r => r.ParentAssignmentId == deptYearId && r.EmployeeId == employeeId);

        public decimal QuarterValue(Guid deptYearId, Guid employeeId, Guid quarterPeriodId) =>
            YearOf(deptYearId, employeeId) is { } year
                ? Quarters.FirstOrDefault(q => q.ParentAssignmentId == year.Id && q.EvaluationPeriodId == quarterPeriodId)?.TargetValue ?? 0m
                : 0m;
    }

    public async Task<EmployeeTransferDto> GetTransferAsync(
        Guid departmentId, int year, Guid? fromEmployeeId, int? fromMonth, Guid userId, CancellationToken cancellationToken)
    {
        var m = await LoadAsync(departmentId, year, userId, false, cancellationToken, anyStatus: true);
        var openMonths = Enumerable.Range(0, 12).Where(j => m.IsOpen(m.Months[j])).ToList();
        var from = fromMonth ?? (openMonths.Count > 0 ? openMonths[0] + 1 : 12);
        var months = TransferMonths(m, from);
        var holders = m.Employees.Where(e => m.DeptYears.Any(d => m.EmpYear(d.KpiDefinitionId, e.Id) is not null)).ToList();
        var kpis = new List<EmployeeTransferKpiDto>();
        if (fromEmployeeId is { } employee)
        {
            if (holders.All(e => e.Id != employee))
            {
                throw new NotFoundException("Nhân viên không giữ chỉ tiêu nào của phòng trong năm này.");
            }

            var secondary = await LoadSecondaryTargetsAsync(m, false, cancellationToken);
            var quarters = TransferQuarters(m, from);
            foreach (var deptYear in m.DeptYears.Where(d => m.EmpYear(d.KpiDefinitionId, employee) is not null))
            {
                var plan = PlanTransfer(m, deptYear, employee, months);
                var receivers = ReceiversOf(m, deptYear.KpiDefinitionId, employee);
                var own = quarters.Select(q => secondary.QuarterValue(deptYear.Id, employee, m.Quarters[q].Id)).ToList();
                kpis.Add(new EmployeeTransferKpiDto(
                    plan.Kpi.Id, plan.Kpi.Code, plan.Kpi.Name, plan.Kpi.Unit, plan.Kpi.AggregationType == KpiAggregationType.Sum,
                    plan.Current, plan.Achieved, plan.Keeps, plan.Transfer,
                    receivers.Select(r => new EmployeeTransferReceiverDto(
                        r, months.Select(j => m.Target(plan.Kpi, r, PeriodScope.Month(j), out _) ?? 0m).ToList())).ToList(),
                    own.Any(v => v != 0) ? own : null,
                    receivers.Select(r => new EmployeeTransferReceiverDto(
                        r, quarters.Select(q => secondary.QuarterValue(deptYear.Id, r, m.Quarters[q].Id)).ToList())).ToList()));
            }
        }

        return new EmployeeTransferDto(
            departmentId, year, from,
            holders.Select(e => new EmployeeTransferPersonDto(e.Id, e.EmployeeCode, e.FullName, e.Status == EmployeeStatus.Active)).ToList(),
            fromEmployeeId,
            openMonths.Select(j => MonthDto(m, j)).ToList(),
            months.Select(j => MonthDto(m, j)).ToList(),
            TransferQuarters(m, from).Select(q => new EmployeeTransferQuarterDto(q + 1, $"Q{q + 1}")).ToList(),
            kpis);
    }

    public async Task<EmployeeTransferDto> SaveTransferAsync(SaveEmployeeTransferRequest request, Guid userId, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        var reason = request.Reason?.Trim();
        if (string.IsNullOrEmpty(reason) || reason.Length > MaxReasonLength)
        {
            throw new ValidationException($"Lý do chuyển là bắt buộc, tối đa {MaxReasonLength} ký tự.");
        }

        if (request.Kpis is null || request.Kpis.Count == 0 || request.Kpis.Any(k => k?.Receivers is null || k.Receivers.Any(r => r?.Values is null)))
        {
            throw new ValidationException("Cần chọn ít nhất một KPI và người nhận.");
        }

        if (request.SecondaryMode is not (null or SecondaryMove or SecondaryDrop))
        {
            throw new ValidationException("secondaryMode là MOVE hoặc DROP.");
        }

        if (request.Kpis.GroupBy(k => k.KpiId).Any(g => g.Count() > 1))
        {
            throw new ValidationException("Mỗi KPI chỉ có một phần chia.");
        }

        var m = await LoadAsync(request.DepartmentId, request.Year, userId, true, cancellationToken, anyStatus: true);
        if (!m.Sent)
        {
            throw new ConflictException("Năm chưa gửi nhân viên: sửa ở trang giao chỉ tiêu.", ErrorCodes.TargetInvalidState);
        }

        if (request.FromMonth is < 1 or > 12 || !m.IsOpen(m.Months[request.FromMonth - 1]))
        {
            throw new ConflictException("Tháng bắt đầu chuyển đã kết thúc hoặc đã khoá.", ErrorCodes.PeriodLocked);
        }

        var from = request.FromEmployeeId;
        if (m.Employees.All(e => e.Id != from) || m.DeptYears.All(d => m.EmpYear(d.KpiDefinitionId, from) is null))
        {
            throw new NotFoundException("Nhân viên không giữ chỉ tiêu nào của phòng trong năm này.");
        }

        var months = TransferMonths(m, request.FromMonth);
        var quarters = TransferQuarters(m, request.FromMonth);
        var secondary = await LoadSecondaryTargetsAsync(m, true, cancellationToken);
        var work = new List<(TransferPlan Plan, EmployeeTransferKpiInput Input)>();
        foreach (var input in request.Kpis)
        {
            var deptYear = m.DeptYears.FirstOrDefault(d => d.KpiDefinitionId == input.KpiId)
                ?? throw new NotFoundException($"KPI {input.KpiId} không có chỉ tiêu phòng năm {request.Year}.");
            var kpi = deptYear.KpiDefinition;
            if (kpi.AggregationType != KpiAggregationType.Sum)
            {
                throw new ValidationException($"KPI {kpi.Code} không cộng dồn: không chuyển được.");
            }

            if (m.EmpYear(kpi.Id, from) is not { Status: TargetAssignmentStatus.Active })
            {
                throw new ConflictException($"Nhân viên chưa được gửi chỉ tiêu KPI {kpi.Code}.", ErrorCodes.TargetInvalidState);
            }

            var receivers = ReceiversOf(m, kpi.Id, from).ToHashSet();
            var plan = PlanTransfer(m, deptYear, from, months);
            if (input.Moves is { } seen && !seen.SequenceEqual(plan.Transfer))
            {
                // achieved or targets changed since the preview: the split no longer fits what moves
                throw new ConflictException(
                    $"KPI {kpi.Code}: số đã đạt hoặc chỉ tiêu vừa thay đổi, phần chuyển đã được tính lại. Hãy xem lại phần chia.",
                    ErrorCodes.TargetInvalidState);
            }

            CheckSplit(kpi.Code, input.Receivers, receivers, plan.Transfer, months.Select(j => m.Months[j].Code).ToList(), "");
            if (request.SecondaryMode == SecondaryMove)
            {
                var own = quarters.Select(q => secondary.QuarterValue(deptYear.Id, from, m.Quarters[q].Id)).ToArray();
                if (own.Any(v => v != 0))
                {
                    CheckSplit(kpi.Code, input.Secondary ?? [], receivers, own, quarters.Select(q => m.Quarters[q].Code).ToList(), " (chỉ tiêu phụ)");
                }
            }

            work.Add((plan, input));
        }

        var now = DateTimeOffset.UtcNow;
        var changed = await uow.ExecuteInTransactionAsync(async ct =>
        {
            var changes = new List<(KpiDefinition Kpi, Guid Employee, string Period, decimal Old, decimal New)>();
            foreach (var (plan, input) in work)
            {
                var edit = new Edit(m, plan.DeptYear, reason, now);
                for (var k = 0; k < months.Count; k++)
                {
                    var scope = PeriodScope.Month(months[k]);
                    if (plan.Transfer[k] != 0)
                    {
                        // the leaver first, so a shared team gives before it takes
                        await ApplyAsync(edit, plan.Kpi, from, scope, -plan.Transfer[k], ct);
                        changes.Add((plan.Kpi, from, scope.Code, plan.Current[k], plan.Keeps[k]));
                    }

                    foreach (var receiver in input.Receivers.Where(r => r.Values[k] != 0))
                    {
                        var old = m.Target(plan.Kpi, receiver.EmployeeId, scope, out _) ?? 0m;
                        await ApplyAsync(edit, plan.Kpi, receiver.EmployeeId, scope, receiver.Values[k], ct);
                        changes.Add((plan.Kpi, receiver.EmployeeId, scope.Code, old, old + receiver.Values[k]));
                    }
                }

                if (request.SecondaryMode is not null)
                {
                    await MoveSecondaryAsync(m, secondary, plan, from, request.SecondaryMode == SecondaryMove ? input.Secondary ?? [] : [], quarters, changes, now, ct);
                }
            }

            await uow.SaveChangesAsync(ct);
            return await RecordTransferAsync(m, from, reason, changes, userId, now, ct);
        }, cancellationToken);

        // told once the transfer is committed
        await notifier.TryPublishAsync(
            changed.Select(e => new NotificationDraft(
                e, NotificationType.TargetRevised, "Chỉ tiêu đã được điều chỉnh",
                $"Chỉ tiêu năm {m.Year} của bạn đã thay đổi do chuyển chỉ tiêu ({reason}). Vui lòng xác nhận lại.",
                NotificationSeverity.Important, NotificationRelatedType.Target, null)).ToList(),
            cancellationToken);

        return await GetTransferAsync(request.DepartmentId, request.Year, from, request.FromMonth, userId, cancellationToken);
    }

    // ---------------------------------------------------------------- planning

    /// <summary>The open months from <paramref name="fromMonth"/> (1-12) to the end of the year, as 0-based indexes.</summary>
    private static List<int> TransferMonths(PeriodModel m, int fromMonth) =>
        Enumerable.Range(Math.Clamp(fromMonth, 1, 12) - 1, 13 - Math.Clamp(fromMonth, 1, 12)).Where(j => m.IsOpen(m.Months[j])).ToList();

    /// <summary>The open quarters from the one holding <paramref name="fromMonth"/>, as 0-based indexes.</summary>
    private static List<int> TransferQuarters(PeriodModel m, int fromMonth) =>
        Enumerable.Range((Math.Clamp(fromMonth, 1, 12) - 1) / 3, 4 - ((Math.Clamp(fromMonth, 1, 12) - 1) / 3)).Where(q => m.IsOpen(m.Quarters[q])).ToList();

    private static EmployeeTransferMonthDto MonthDto(PeriodModel m, int j) =>
        new(j + 1, $"M{j + 1}", StateOf(m.Months[j].StartDate, m.Months[j].EndDate, m.Today));

    /// <summary>In the running month the employee keeps what was achieved (never more than the target); later months move whole.</summary>
    private static TransferPlan PlanTransfer(PeriodModel m, TargetAssignment deptYear, Guid employee, List<int> months)
    {
        var kpi = deptYear.KpiDefinition;
        var current = months.Select(j => m.Target(kpi, employee, PeriodScope.Month(j), out _) ?? 0m).ToArray();
        var achieved = months.Select(j => m.Actual(kpi, employee, m.Months[j].StartDate, m.Months[j].EndDate) ?? 0m).ToArray();
        var keeps = months.Select((j, k) => kpi.AggregationType != KpiAggregationType.Sum
            ? current[k]
            : m.Months[j].StartDate <= m.Today ? Math.Min(current[k], achieved[k]) : 0m).ToArray();
        return new TransferPlan(kpi, deptYear, months, current, achieved, keeps, current.Select((c, k) => c - keeps[k]).ToArray());
    }

    /// <summary>ACTIVE colleagues responsible for the KPI whose year was sent, the leaver excluded.</summary>
    private static List<Guid> ReceiversOf(PeriodModel m, Guid kpiId, Guid leaver) =>
        m.EmployeesOf(kpiId)
            .Where(e => e != leaver && m.Employees.Any(x => x.Id == e && x.Status == EmployeeStatus.Active)
                && m.EmpYear(kpiId, e) is { Status: TargetAssignmentStatus.Active })
            .ToList();

    /// <summary>Known receivers, no duplicates, values >= 0, and each column adding up to what moves.</summary>
    private static void CheckSplit(
        string kpiCode, IReadOnlyList<EmployeeTransferValuesInput> split, HashSet<Guid> receivers, decimal[] moves, List<string> codes, string what)
    {
        if (split.GroupBy(r => r.EmployeeId).Any(g => g.Count() > 1) || split.Any(r => !receivers.Contains(r.EmployeeId)))
        {
            throw new ValidationException($"KPI {kpiCode}{what}: người nhận trùng hoặc không phụ trách KPI.");
        }

        if (split.Any(r => r.Values.Count != moves.Length || r.Values.Any(v => v < 0)))
        {
            throw new ValidationException($"KPI {kpiCode}{what}: cần một số >= 0 cho mỗi người nhận ở mỗi kỳ.");
        }

        for (var k = 0; k < moves.Length; k++)
        {
            var sum = split.Sum(r => r.Values[k]);
            if (sum != moves[k])
            {
                throw new ValidationException($"KPI {kpiCode}{what} {codes[k]}: người nhận cộng lại {sum:0.####}, phải bằng phần chuyển {moves[k]:0.####}.");
            }
        }
    }

    // ---------------------------------------------------------------- secondary

    private async Task<SecondaryTargets> LoadSecondaryTargetsAsync(PeriodModel m, bool tracked, CancellationToken ct)
    {
        var query = uow.TargetAssignments.Query(false).IgnoreQueryFilters()
            .Where(t => t.TargetKind == TargetKinds.Secondary && t.Status != TargetAssignmentStatus.Superseded);
        if (!tracked)
        {
            query = query.AsNoTracking();
        }

        var deptYearIds = m.DeptYears.Select(d => d.Id).ToList();
        var years = await query.Where(t => t.ParentAssignmentId != null && deptYearIds.Contains(t.ParentAssignmentId.Value) && t.EmployeeId != null).ToListAsync(ct);
        var yearIds = years.Select(y => y.Id).ToList();
        var quarters = await query.Where(t => t.ParentAssignmentId != null && yearIds.Contains(t.ParentAssignmentId.Value)).ToListAsync(ct);
        return new SecondaryTargets(years, quarters);
    }

    /// <summary>The leaver's secondary quarters drop to 0 (removed when nothing is left); the split is added to the receivers'.</summary>
    private async Task MoveSecondaryAsync(
        PeriodModel m, SecondaryTargets secondary, TransferPlan plan, Guid from, IReadOnlyList<EmployeeTransferValuesInput> split, List<int> quarters,
        List<(KpiDefinition Kpi, Guid Employee, string Period, decimal Old, decimal New)> changes, DateTimeOffset now, CancellationToken ct)
    {
        if (secondary.YearOf(plan.DeptYear.Id, from) is not { } leaverYear)
        {
            return;
        }

        foreach (var (q, k) in quarters.Select((q, k) => (q, k)))
        {
            var period = m.Quarters[q];
            var row = secondary.Quarters.FirstOrDefault(r => r.ParentAssignmentId == leaverYear.Id && r.EvaluationPeriodId == period.Id);
            if (row is null || row.TargetValue == 0)
            {
                continue;
            }

            changes.Add((plan.Kpi, from, $"Q{q + 1}*", row.TargetValue, 0m));
            leaverYear.TargetValue -= row.TargetValue;
            row.TargetValue = 0m;
            row.UpdatedAt = now;
            foreach (var receiver in split.Where(r => r.Values[k] != 0))
            {
                var year = secondary.YearOf(plan.DeptYear.Id, receiver.EmployeeId) ?? await NewSecondaryYearAsync(m, secondary, plan, receiver.EmployeeId, now, ct);
                var quarter = secondary.Quarters.First(r => r.ParentAssignmentId == year.Id && r.EvaluationPeriodId == period.Id);
                changes.Add((plan.Kpi, receiver.EmployeeId, $"Q{q + 1}*", quarter.TargetValue, quarter.TargetValue + receiver.Values[k]));
                quarter.TargetValue += receiver.Values[k];
                quarter.UpdatedAt = now;
                year.TargetValue += receiver.Values[k];
                year.UpdatedAt = now;
            }
        }

        leaverYear.UpdatedAt = now;
        if (leaverYear.TargetValue == 0)
        {
            uow.TargetAssignments.RemoveRange(secondary.Quarters.Where(r => r.ParentAssignmentId == leaverYear.Id));
            uow.TargetAssignments.Remove(leaverYear);
        }
    }

    /// <summary>An ACTIVE secondary year of 0 with its 4 quarters, for a receiver who had none.</summary>
    private async Task<TargetAssignment> NewSecondaryYearAsync(
        PeriodModel m, SecondaryTargets secondary, TransferPlan plan, Guid employee, DateTimeOffset now, CancellationToken ct)
    {
        TargetAssignment Row(Guid? parent, EvaluationPeriod period, TargetSplitDimension split) => new()
        {
            Id = Guid.NewGuid(),
            ParentAssignmentId = parent,
            EmployeeId = employee,
            KpiDefinitionId = plan.Kpi.Id,
            EvaluationPeriodId = period.Id,
            SplitDimension = split,
            TargetKind = TargetKinds.Secondary,
            TargetValue = 0m,
            Status = TargetAssignmentStatus.Active,
            Version = 1,
            CreatedAt = now,
            UpdatedAt = now,
            AssignedAt = now,
            ApprovedAt = now,
            EffectiveFrom = period.StartDate,
        };
        var year = Row(plan.DeptYear.Id, m.YearPeriod, TargetSplitDimension.Org);
        await uow.TargetAssignments.AddAsync(year, ct);
        secondary.Years.Add(year);
        foreach (var quarter in m.Quarters.Select(q => Row(year.Id, q, TargetSplitDimension.Period)))
        {
            await uow.TargetAssignments.AddAsync(quarter, ct);
            secondary.Quarters.Add(quarter);
        }

        return year;
    }

    // ---------------------------------------------------------------- record

    /// <summary>Change log (period M1-M12, or Qn* for secondary), reconfirmation and audit of a transfer; the employees changed.</summary>
    private async Task<List<Guid>> RecordTransferAsync(
        PeriodModel m, Guid from, string reason, List<(KpiDefinition Kpi, Guid Employee, string Period, decimal Old, decimal New)> changes,
        Guid userId, DateTimeOffset now, CancellationToken ct)
    {
        foreach (var c in changes)
        {
            await changeLog.LogAsync(
                userId, TargetChangeLogAction.Adjust, tier: 3, kpiId: c.Kpi.Id, unit: c.Kpi.Unit, period: c.Period,
                oldValue: c.Old, newValue: c.New, basis: "TRANSFER", employeeId: c.Employee,
                departmentId: m.Department.Id, year: m.Year, cancellationToken: ct);
        }

        var employees = changes.Select(c => c.Employee).Distinct().ToList();
        var acks = await uow.EmployeeTargetAcks.Query(false)
            .Where(a => a.Year == m.Year && employees.Contains(a.EmployeeId)
                && (a.Status == EmployeeTargetAckStatus.Confirmed || a.Status == EmployeeTargetAckStatus.Pending))
            .ToListAsync(ct);
        foreach (var ack in acks)
        {
            ack.Status = EmployeeTargetAckStatus.Reconfirm;
            ack.ConfirmedAt = null;
            ack.UpdatedAt = now;
        }

        await uow.AuditLogs.AddAsync(new AuditLog
        {
            Id = Guid.NewGuid(),
            EntityName = "EmployeePlanTransfer",
            EntityId = $"{m.Department.Id}:{m.Year}:{from}",
            Action = "Transfer",
            NewValues = AuditJson(new { reason, cells = changes.Select(c => new { kpi = c.Kpi.Code, employee = c.Employee, period = c.Period, from = c.Old, to = c.New }) }),
            ActorId = userId,
            OccurredAt = now,
        }, ct);
        await uow.SaveChangesAsync(ct);
        return employees;
    }
}
