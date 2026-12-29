using G54.BLL.Common;
using G54.BLL.Common.Constants;
using G54.BLL.Common.Exceptions;
using G54.BLL.Common.Extensions;
using G54.BLL.Dtos.TargetAllocation;
using G54.DAL.Entities;
using Microsoft.EntityFrameworkCore;

namespace G54.BLL.Services;

/// <summary>
/// Changes of a sent year (docs/api/TARGET_ALLOCATION_CONTRACT.md, "Employee plan: adjust targets"). The manager decides
/// the months ahead and the branch manager is told; what would make the running period easier, or gives more secondary
/// target, becomes a request the branch manager answers. The department's own numbers never change here.
/// </summary>
public sealed partial class EmployeePeriodService
{
    private const string ChangeAudit = "EmployeePlanPeriod";

    /// <summary>One KPI in one period: the numbers of everyone who holds it, changed or not.</summary>
    private sealed record KpiChange(string Kind, TargetAssignment DeptYear, PeriodScope Scope, List<ChangeLine> Lines)
    {
        public KpiDefinition Kpi => DeptYear.KpiDefinition;

        public IEnumerable<ChangeLine> Changed => Lines.Where(l => l.From != l.To);
    }

    private sealed record ChangeLine(Guid Employee, decimal From, decimal To);

    public async Task<EmployeeAdjustmentDto> GetAdjustmentAsync(Guid departmentId, int year, Guid userId, CancellationToken cancellationToken)
    {
        var m = await LoadAsync(departmentId, year, userId, false, cancellationToken, anyStatus: true);
        EnsureSent(m);
        return await BuildAdjustmentAsync(m, cancellationToken);
    }

    public async Task<EmployeeChangesResultDto> ChangeAsync(SaveEmployeeChangesRequest request, Guid userId, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        var (scope, reasonType, reason) = CheckRequest(request);
        var m = await LoadAsync(request.DepartmentId, request.Year, userId, true, cancellationToken, anyStatus: true);
        EnsureSent(m);
        var period = m.PeriodOf(scope);
        if (!m.IsOpen(period))
        {
            throw new ConflictException($"{m.Range(scope).Name} đã kết thúc hoặc đã khoá, không điều chỉnh được.", ErrorCodes.PeriodLocked);
        }

        if (request.Kind == TargetChangeKinds.Ratio && scope.Index != m.Quarters.FindIndex(m.IsOpen))
        {
            throw new ValidationException("KPI tỷ lệ chỉ đổi từ quý đang chạy.");
        }

        var secondary = await LoadSecondaryTargetsAsync(m, true, cancellationToken);
        var changes = request.Cells.GroupBy(c => c.KpiId)
            .Select(g => PlanChange(m, secondary, request.Kind, scope, g.Key, [.. g]))
            .Where(c => c.Changed.Any())
            .ToList();
        if (changes.Count == 0)
        {
            throw new ValidationException("Chưa có số nào thay đổi.");
        }

        var waiting = await WaitingKpisAsync(m, period, cancellationToken);
        var blocked = changes.Where(c => waiting.Contains(c.Kpi.Id)).ToList();
        if (blocked.Count > 0)
        {
            throw new ConflictException($"{Names(blocked)}: đang có yêu cầu chờ duyệt cho {PeriodText(m, scope)}.", ErrorCodes.TargetInvalidState);
        }

        var asked = changes.Where(c => NeedsApproval(m, c)).ToList();
        return await SaveChangesAsync(m, secondary, scope, changes.Except(asked).ToList(), asked, reasonType, reason, userId, cancellationToken);
    }

    public async Task<EmployeeChangesResultDto> MoveWithWorkAsync(WorkTargetMove move, Guid userId, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(move);
        var m = await LoadAsync(move.DepartmentId, move.Month.Year, userId, true, cancellationToken, anyStatus: true, onlyKpis: move.KpiIds);
        EnsureSent(m);
        var scope = PeriodScope.Month(move.Month.Month - 1);
        var period = m.PeriodOf(scope);
        var secondary = await LoadSecondaryTargetsAsync(m, true, cancellationToken);
        var waiting = await WaitingKpisAsync(m, period, cancellationToken);
        var changes = m.DeptYears
            .Where(d => m.IsOpen(period) && d.KpiDefinition.AggregationType == KpiAggregationType.Sum
                && !waiting.Contains(d.KpiDefinitionId))
            .Select(d => PlanMove(m, secondary, scope, d, move))
            .OfType<KpiChange>()
            .ToList();
        if (changes.Count == 0)
        {
            return new EmployeeChangesResultDto([], []);
        }

        var asked = await IsBranchManagerAsync(m, userId, cancellationToken) ? [] : changes.Where(c => NeedsApproval(m, c)).ToList();
        return await SaveChangesAsync(
            m, secondary, scope, changes.Except(asked).ToList(), asked, TargetChangeReasons.Reassign, move.Reason, userId, cancellationToken);
    }

    /// <summary>The target that goes with a work, never more than the giver has; null when it has to stay.</summary>
    private static KpiChange? PlanMove(PeriodModel m, SecondaryTargets secondary, PeriodScope scope, TargetAssignment deptYear, WorkTargetMove move)
    {
        decimal Now(Guid employee) => CurrentOf(m, secondary, TargetChangeKinds.Month, deptYear, scope, employee);
        var (gives, takes) = (Now(move.FromEmployeeId), Now(move.ToEmployeeId));
        var amount = Math.Min(move.Amount, gives);
        if (amount <= 0)
        {
            return null;
        }

        try
        {
            return PlanChange(m, secondary, TargetChangeKinds.Month, scope, deptYear.KpiDefinitionId,
            [
                new EmployeeChangeCellInput(deptYear.KpiDefinitionId, move.FromEmployeeId, gives, gives - amount),
                new EmployeeChangeCellInput(deptYear.KpiDefinitionId, move.ToEmployeeId, takes, takes + amount),
            ]);
        }
        catch (AppException)
        {
            // the receiver does not work on the KPI, or not in this department
            return null;
        }
    }

    /// <summary>KPIs with a request the branch manager has not answered for the period.</summary>
    private async Task<List<Guid>> WaitingKpisAsync(PeriodModel m, EvaluationPeriod period, CancellationToken ct) =>
        await uow.Repository<TargetChangeRequest>().Query(false).AsNoTracking()
            .Where(r => r.DepartmentId == m.Department.Id && r.EvaluationPeriodId == period.Id && r.Status == TargetChangeStatuses.Pending)
            .Select(r => r.KpiDefinitionId)
            .ToListAsync(ct);

    private async Task<bool> IsBranchManagerAsync(PeriodModel m, Guid userId, CancellationToken ct)
    {
        if (m.Department.ParentDepartmentId is not { } branchId)
        {
            return false;
        }

        var managers = await NotificationRecipients.ManagersOfBranchAsync(uow.Employees.Query(false), branchId, ct);
        return await uow.Repository<Account>().Query(false).AnyAsync(a => a.Id == userId && managers.Contains(a.EmployeeId), ct);
    }

    /// <summary>Writes what is decided, sends what is asked to the branch manager, and tells whoever it concerns.</summary>
    private async Task<EmployeeChangesResultDto> SaveChangesAsync(
        PeriodModel m, SecondaryTargets secondary, PeriodScope scope, List<KpiChange> decided, List<KpiChange> asked,
        string reasonType, string reason, Guid userId, CancellationToken cancellationToken)
    {
        var now = clock.GetUtcNow();
        var employees = await uow.ExecuteInTransactionAsync(async ct =>
        {
            var numbers = new List<NumberChange>();
            foreach (var change in decided)
            {
                numbers.AddRange(await ApplyChangeAsync(m, secondary, change, reason, now, ct));
            }

            foreach (var change in asked)
            {
                await uow.Repository<TargetChangeRequest>().AddAsync(NewRequest(m, change, reasonType, reason, userId, now), ct);
            }

            var whose = numbers.Count == 0 ? [] : await RecordChangesAsync(m, scope, reason, numbers, userId, now, ct);
            await uow.SaveChangesAsync(ct);
            return whose;
        }, cancellationToken);

        // told once it is saved
        await TellEmployeesAsync(employees, PeriodText(m, scope), reason, cancellationToken);
        if (decided.Count > 0)
        {
            await TellBranchAsync(
                m, NotificationType.TargetRevised, NotificationSeverity.Normal, $"{m.Department.Name} đã điều chỉnh chỉ tiêu",
                $"{Names(decided)}, {PeriodText(m, scope)} ({reason}). Chỉ tiêu phòng giữ nguyên.", cancellationToken);
        }

        if (asked.Count > 0)
        {
            await TellBranchAsync(
                m, NotificationType.TargetChangeRequested, NotificationSeverity.Important, $"{m.Department.Name} gửi yêu cầu chờ duyệt",
                $"{KindText(asked[0].Kind)}: {Names(asked)}, {PeriodText(m, scope)} ({reason}).", cancellationToken);
        }

        return new EmployeeChangesResultDto(decided.Select(c => c.Kpi.Code).ToList(), asked.Select(c => c.Kpi.Code).ToList());
    }

    // ---------------------------------------------------------------- rules

    private static void EnsureSent(PeriodModel m)
    {
        if (!m.Sent)
        {
            throw new ConflictException("Năm chưa gửi nhân viên: sửa ở trang giao chỉ tiêu.", ErrorCodes.TargetInvalidState);
        }
    }

    private static (PeriodScope Scope, string ReasonType, string Reason) CheckRequest(SaveEmployeeChangesRequest request)
    {
        var reasons = TargetChangeReasons.Of(request.Kind);
        if (reasons.Count == 0)
        {
            throw new ValidationException("kind là MONTH, RATIO hoặc SECONDARY.");
        }

        var scope = PeriodScope.Parse(request.Period);
        if (scope.Kind != (request.Kind == TargetChangeKinds.Month ? PeriodKind.Month : PeriodKind.Quarter))
        {
            throw new ValidationException("Kỳ là một tháng, hoặc một quý với KPI tỷ lệ và chỉ tiêu phụ.");
        }

        if (request.ReasonType is not { } type || !reasons.Contains(type))
        {
            throw new ValidationException("Cần chọn lý do điều chỉnh.");
        }

        var reason = request.Reason?.Trim();
        if (string.IsNullOrEmpty(reason) || reason.Length > MaxReasonLength)
        {
            throw new ValidationException($"Lý do điều chỉnh là bắt buộc, tối đa {MaxReasonLength} ký tự.");
        }

        if (request.Cells is not { Count: > 0 })
        {
            throw new ValidationException("Chưa có số nào thay đổi.");
        }

        if (request.Cells.GroupBy(c => (c.KpiId, c.EmployeeId)).Any(g => g.Count() > 1) || request.Cells.Any(c => c.To < 0))
        {
            throw new ValidationException("Mỗi nhân viên có một số >= 0 cho mỗi KPI.");
        }

        return (scope, type, reason);
    }

    /// <summary>The number in effect a change starts from; 0 for someone who has none.</summary>
    private static decimal CurrentOf(PeriodModel m, SecondaryTargets secondary, string kind, TargetAssignment deptYear, PeriodScope scope, Guid employee) =>
        kind == TargetChangeKinds.Secondary
            ? secondary.QuarterValue(deptYear.Id, employee, m.Quarters[scope.Index].Id)
            : m.HeldUnder(deptYear, employee) is null ? 0m : m.Target(deptYear.KpiDefinition, employee, scope, out _) ?? 0m;

    /// <summary>One KPI of the request against the numbers in effect.</summary>
    private static KpiChange PlanChange(
        PeriodModel m, SecondaryTargets secondary, string kind, PeriodScope scope, Guid kpiId, IReadOnlyList<EmployeeChangeCellInput> cells)
    {
        var deptYear = m.DeptYears.FirstOrDefault(d => d.KpiDefinitionId == kpiId)
            ?? throw new NotFoundException($"KPI {kpiId} không có chỉ tiêu phòng năm {m.Year}.");
        var kpi = deptYear.KpiDefinition;
        if (kpi.AggregationType.IsSplit() == (kind == TargetChangeKinds.Ratio))
        {
            throw new ValidationException(kind == TargetChangeKinds.Ratio
                ? $"KPI {kpi.Code} chia theo số: đổi theo tháng giữa các nhân viên."
                : $"KPI {kpi.Code} là KPI tỷ lệ: không chuyển giữa nhân viên và không có chỉ tiêu phụ.");
        }

        var holders = m.EmployeesOf(kpiId)
            .Where(e => m.HeldUnder(deptYear, e) is { Status: TargetAssignmentStatus.Active }
                || secondary.YearOf(deptYear.Id, e) is not null)
            .ToList();
        var takers = ReceiversOf(m, deptYear, Guid.Empty);
        foreach (var cell in cells)
        {
            if (!holders.Contains(cell.EmployeeId) && !takers.Contains(cell.EmployeeId))
            {
                throw new BusinessRuleException(ErrorCodes.TargetEmployeeNotEligible, $"Nhân viên {cell.EmployeeId} không phụ trách KPI {kpi.Code}.", 422);
            }

            TargetValueRules.EnsureValid(kpi, cell.To);
            if (CurrentOf(m, secondary, kind, deptYear, scope, cell.EmployeeId) != cell.From)
            {
                throw new ConflictException($"KPI {kpi.Code}: chỉ tiêu vừa thay đổi ở nơi khác. Tải lại trang rồi làm lại.", ErrorCodes.TargetInvalidState);
            }
        }

        var typed = cells.ToDictionary(c => c.EmployeeId, c => c.To);
        var lines = holders.Union(typed.Keys).Select(e =>
        {
            var from = CurrentOf(m, secondary, kind, deptYear, scope, e);
            return new ChangeLine(e, from, typed.GetValueOrDefault(e, from));
        }).ToList();
        CheckLines(m, kind, kpi, scope, lines);
        return new KpiChange(kind, deptYear, scope, lines);
    }

    private static void CheckLines(PeriodModel m, string kind, KpiDefinition kpi, PeriodScope scope, List<ChangeLine> lines)
    {
        if (kind == TargetChangeKinds.Secondary && lines.Any(l => l.To < l.From))
        {
            throw new ValidationException($"KPI {kpi.Code}: chỉ giao thêm chỉ tiêu phụ, không giảm.");
        }

        var last = kind == TargetChangeKinds.Month ? scope.Index + 1 : (scope.Index + 1) * 3;
        var start = m.PeriodOf(scope).StartDate > m.Now ? m.PeriodOf(scope).StartDate : m.Now;
        foreach (var line in lines.Where(l => kind != TargetChangeKinds.Ratio && l.To > l.From))
        {
            var employee = m.Employees.First(e => e.Id == line.Employee);
            if (!m.WorksOn(employee, start))
            {
                throw new ConflictException($"{employee.FullName} nghỉ việc hoặc chuyển phòng: không nhận thêm chỉ tiêu.", ErrorCodes.TargetInvalidState);
            }

            if (JoinedMonth(m, employee) is { } joined && joined > last)
            {
                throw new ValidationException($"KPI {kpi.Code}: nhân viên mới chỉ nhận chỉ tiêu từ tháng vào phòng (tháng {joined}).");
            }
        }

        var net = lines.Sum(l => l.To - l.From);
        if (kind == TargetChangeKinds.Month && net != 0)
        {
            throw new BusinessRuleException(
                ErrorCodes.TargetEmployeeAllocationSumMismatch, null, 422,
                [$"{kpi.Code}: tổng nhân viên {m.Range(scope).Name} phải giữ nguyên (đang {(net > 0 ? "vượt" : "thiếu")} {Math.Abs(net):0.####})."]);
        }
    }

    /// <summary>
    /// The branch manager decides what changes the result of a month that has begun, any secondary target given during
    /// the year, and a ratio made easier than what the department itself has to reach, or given that way to someone new.
    /// </summary>
    private static bool NeedsApproval(PeriodModel m, KpiChange change) => change.Kind switch
    {
        TargetChangeKinds.Month => m.Months[change.Scope.Index].StartDate <= m.Today,
        TargetChangeKinds.Ratio => change.Changed.Any(l =>
            TargetValueRules.IsEasier(change.Kpi.Direction, l.To, m.DepartmentTarget(change.DeptYear, change.Scope) ?? change.DeptYear.TargetValue)
            && (m.HeldUnder(change.DeptYear, l.Employee) is null || TargetValueRules.IsEasier(change.Kpi.Direction, l.To, l.From))),
        _ => true,
    };

    // ---------------------------------------------------------------- writing

    private async Task<List<NumberChange>> ApplyChangeAsync(
        PeriodModel m, SecondaryTargets secondary, KpiChange change, string reason, DateTimeOffset now, CancellationToken ct)
    {
        var numbers = new List<NumberChange>();
        var edit = new Edit(m, change.DeptYear, reason, now);
        // who gives first, so a shared team gives before it takes
        foreach (var line in change.Changed.OrderBy(l => l.To - l.From))
        {
            switch (change.Kind)
            {
                case TargetChangeKinds.Month:
                    if (m.HeldUnder(change.DeptYear, line.Employee) is null)
                    {
                        await CreateReceiverAsync(edit, change.Kpi, line.Employee, change.Scope.Index / 3, ct);
                    }

                    foreach (var month in From(change, m.Months))
                    {
                        var scope = PeriodScope.Month(month);
                        var old = m.Target(change.Kpi, line.Employee, scope, out _) ?? 0m;
                        await ApplyAsync(edit, change.Kpi, line.Employee, month, line.To - line.From, ct);
                        numbers.Add(new NumberChange(change.Kpi, line.Employee, scope.Code, old, old + line.To - line.From));
                    }

                    break;
                case TargetChangeKinds.Ratio:
                    numbers.Add(m.HeldUnder(change.DeptYear, line.Employee) is null
                        ? await GiveLevelAsync(edit, change, line, ct)
                        : new NumberChange(change.Kpi, line.Employee, "YEAR", line.From, line.To));
                    SetAverage(edit, change.Kpi, line.Employee, line.To);
                    break;
                default:
                    foreach (var quarter in From(change, m.Quarters))
                    {
                        await AddSecondaryAsync(m, secondary, change.DeptYear, line.Employee, quarter, line.To - line.From, numbers, now, ct);
                    }

                    break;
            }
        }

        return numbers;

        // a balance that moves stays where it went: it changes every open period to the end of the year
        IEnumerable<int> From(KpiChange c, List<EvaluationPeriod> periods) => c.Kpi.AggregationType == KpiAggregationType.Balance
            ? Enumerable.Range(c.Scope.Index, periods.Count - c.Scope.Index).Where(i => m.IsOpen(periods[i]))
            : [c.Scope.Index];
    }

    /// <summary>
    /// The rows of someone who gets the level of an average or ratio KPI for the first time here, from the month they came.
    /// The change is from the level of the department they came from, if any.
    /// </summary>
    private async Task<NumberChange> GiveLevelAsync(Edit e, KpiChange change, ChangeLine line, CancellationToken ct)
    {
        var m = e.Model;
        var before = await uow.TargetAssignments.Query(false).AsNoTracking()
            .Where(t => t.EmployeeId == line.Employee && t.KpiDefinitionId == change.Kpi.Id
                && t.EvaluationPeriodId == m.YearPeriod.Id && t.Status == TargetAssignmentStatus.Active)
            .OrderByDescending(t => t.CreatedAt)
            .Select(t => (decimal?)t.TargetValue)
            .FirstOrDefaultAsync(ct);
        var joined = JoinedMonth(m, m.Employees.First(x => x.Id == line.Employee)) ?? 1;
        await CreateReceiverAsync(e, change.Kpi, line.Employee, Math.Max(change.Scope.Index, (joined - 1) / 3), ct);
        return before is { } old && old != line.To
            ? new NumberChange(change.Kpi, line.Employee, "YEAR", old, line.To)
            : new NumberChange(change.Kpi, line.Employee, change.Scope.Code, line.From, line.To);
    }

    /// <summary>Change log, reconfirmation and audit of changed numbers; the employees they belong to.</summary>
    private async Task<List<Guid>> RecordChangesAsync(
        PeriodModel m, PeriodScope scope, string reason, List<NumberChange> numbers, Guid userId, DateTimeOffset now, CancellationToken ct)
    {
        var employees = await LogAsync(m, numbers, "REALLOCATE", null, userId, now, ct);
        await uow.AuditLogs.AddAsync(new AuditLog
        {
            Id = Guid.NewGuid(),
            EntityName = ChangeAudit,
            EntityId = $"{m.Department.Id}:{m.Year}:{scope.Code}",
            Action = "Adjust",
            NewValues = AuditJson(new { reason, cells = numbers.Select(c => new { kpi = c.Kpi.Code, employee = c.Employee, period = c.Period, from = c.Old, to = c.New }) }),
            ActorId = userId,
            OccurredAt = now,
        }, ct);
        return employees;
    }

    // ---------------------------------------------------------------- telling

    private async Task TellEmployeesAsync(IReadOnlyList<Guid> employees, string period, string reason, CancellationToken ct) =>
        await notifier.TryPublishAsync(
            employees.Select(e => new NotificationDraft(
                e, NotificationType.TargetRevised, "Chỉ tiêu đã được điều chỉnh",
                $"Chỉ tiêu {period} của bạn đã được điều chỉnh ({reason}). Vui lòng xác nhận lại.",
                NotificationSeverity.Important, NotificationRelatedType.Target, null)).ToList(),
            ct);

    private async Task TellBranchAsync(
        PeriodModel m, NotificationType type, NotificationSeverity severity, string title, string body, CancellationToken ct)
    {
        if (m.Department.ParentDepartmentId is not { } branchId)
        {
            return;
        }

        var managers = await NotificationRecipients.ManagersOfBranchAsync(uow.Employees.Query(false), branchId, ct);
        await notifier.TryPublishAsync(
            managers.Select(id => new NotificationDraft(id, type, title, body, severity, NotificationRelatedType.Target, branchId)).ToList(), ct);
    }

    private static string Names(IEnumerable<KpiChange> changes) => string.Join(", ", changes.Select(c => c.Kpi.Name));

    private static string PeriodText(PeriodModel m, PeriodScope scope) => PeriodText(m.Range(scope).Name);

    /// <summary>"Tháng 11/2026" within a sentence.</summary>
    private static string PeriodText(string name) => char.ToLowerInvariant(name[0]) + name[1..];

    private static string KindText(string kind) => kind switch
    {
        TargetChangeKinds.Month => "Đổi chỉ tiêu giữa nhân viên",
        TargetChangeKinds.Ratio => "Đổi chỉ tiêu KPI tỷ lệ",
        _ => "Giao thêm chỉ tiêu phụ",
    };

    // ---------------------------------------------------------------- reading

    /// <summary>The numbers of the loaded KPIs with the periods waiting for the branch manager.</summary>
    private async Task<EmployeeAdjustmentDto> BuildAdjustmentAsync(PeriodModel m, CancellationToken ct)
    {
        var secondary = await LoadSecondaryTargetsAsync(m, false, ct);
        var pending = await uow.Repository<TargetChangeRequest>().Query(false).AsNoTracking()
            .Where(r => r.DepartmentId == m.Department.Id && r.Year == m.Year && r.Status == TargetChangeStatuses.Pending)
            .Select(r => new { r.KpiDefinitionId, r.EvaluationPeriodId })
            .ToListAsync(ct);
        var codes = m.Months.Select((p, i) => (p.Id, PeriodScope.Month(i).Code)).Concat(m.Quarters.Select((p, i) => (p.Id, PeriodScope.Quarter(i).Code)))
            .ToDictionary(x => x.Id, x => x.Code);

        var balances = await MonthBalancesAsync(m, ct);
        var kpis = m.DeptYears.Select(deptYear =>
        {
            var kpi = deptYear.KpiDefinition;
            var takers = ReceiversOf(m, deptYear, Guid.Empty).ToHashSet();
            return new EmployeeAdjustKpiDto(
                kpi.Id, kpi.Code, kpi.Name, kpi.Unit, kpi.KpiGroup.Name, kpi.AggregationType.ToEnumString(), kpi.Direction.ToEnumString(),
                deptYear.TargetValue,
                Enumerable.Range(0, 4).Select(q => m.DepartmentTarget(deptYear, PeriodScope.Quarter(q))).ToList(),
                pending.Where(p => p.KpiDefinitionId == kpi.Id).Select(p => codes[p.EvaluationPeriodId]).ToList(),
                m.EmployeesOf(kpi.Id)
                    .Where(e => m.HeldUnder(deptYear, e) is not null || secondary.YearOf(deptYear.Id, e) is not null || takers.Contains(e))
                    .Select(e => NumbersOf(m, secondary, balances, deptYear, e)).ToList());
        }).ToList();

        var people = kpis.SelectMany(k => k.People).Select(p => p.EmployeeId).ToHashSet();
        return new EmployeeAdjustmentDto(
            m.Department.Id, m.Year,
            m.Months.Select((_, i) => PeriodDto(m, PeriodScope.Month(i))).ToList(),
            m.Quarters.Select((_, i) => PeriodDto(m, PeriodScope.Quarter(i))).ToList(),
            m.Employees.Where(e => people.Contains(e.Id)).Select(e => new EmployeeAdjustPersonDto(
                e.Id, e.EmployeeCode, e.FullName, m.WorksOn(e, m.Now), JoinedMonth(m, e))).ToList(),
            kpis);
    }

    private static EmployeeAdjustPeriodDto PeriodDto(PeriodModel m, PeriodScope scope)
    {
        var period = m.PeriodOf(scope);
        return new EmployeeAdjustPeriodDto(scope.Index + 1, scope.Code, StateOf(period.StartDate, period.EndDate, m.Today), m.IsOpen(period));
    }

    /// <summary>The balances by employee and KPI at the end of each month that has begun (yesterday's in the running one).</summary>
    private async Task<List<Dictionary<(Guid EmployeeId, Guid KpiId), decimal>>> MonthBalancesAsync(PeriodModel m, CancellationToken ct)
    {
        var result = new List<Dictionary<(Guid EmployeeId, Guid KpiId), decimal>>();
        var kpiIds = m.DeptYears.Where(d => d.KpiDefinition.AggregationType == KpiAggregationType.Balance).Select(d => d.KpiDefinitionId).ToList();
        foreach (var month in m.Months.Where(p => kpiIds.Count > 0 && p.StartDate <= m.Today))
        {
            result.Add(await KpiBalanceSnapshotReader.BalancesOnAsync(
                uow.Repository<KpiBalanceSnapshot>().Query(false), kpiIds, KpiBalanceSnapshotReader.ClosingDate(month.EndDate, m.Today), ct));
        }

        return result;
    }

    private static EmployeeAdjustNumbersDto NumbersOf(
        PeriodModel m, SecondaryTargets secondary, List<Dictionary<(Guid EmployeeId, Guid KpiId), decimal>> balances,
        TargetAssignment deptYear, Guid employee)
    {
        var kpi = deptYear.KpiDefinition;
        var held = m.HeldUnder(deptYear, employee) is not null;
        decimal? Target(PeriodScope scope) => held ? m.Target(kpi, employee, scope, out _) : null;
        // a balance is the last one read in the period, anything else is worked out over all of it
        decimal? Actual(EvaluationPeriod period) => kpi.AggregationType == KpiAggregationType.Balance
            ? balances.Where((_, j) => m.Months[j].StartDate >= period.StartDate && m.Months[j].EndDate <= period.EndDate)
                .Select(b => b.TryGetValue((employee, kpi.Id), out var value) ? value : (decimal?)null)
                .LastOrDefault(v => v is not null)
            : m.Actual(kpi, employee, period.StartDate, period.EndDate);
        return new EmployeeAdjustNumbersDto(
            employee, Target(new PeriodScope(PeriodKind.Year, 0)),
            Enumerable.Range(0, 4).Select(q => Target(PeriodScope.Quarter(q))).ToList(),
            Enumerable.Range(0, 12).Select(j => Target(PeriodScope.Month(j))).ToList(),
            m.Months.Select(Actual).ToList(),
            m.Quarters.Select(Actual).ToList(),
            Actual(m.YearPeriod),
            m.Quarters.Select(p => secondary.QuarterValue(deptYear.Id, employee, p.Id)).ToList());
    }
}
