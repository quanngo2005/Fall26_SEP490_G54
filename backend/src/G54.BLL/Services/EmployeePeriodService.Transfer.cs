using System.Text.Json;
using System.Text.Json.Serialization;
using G54.BLL.Common;
using G54.BLL.Common.Constants;
using G54.BLL.Common.Exceptions;
using G54.BLL.Common.Extensions;
using G54.BLL.Common.Validation;
using G54.BLL.Dtos.TargetAllocation;
using G54.DAL.Entities;
using Microsoft.EntityFrameworkCore;

namespace G54.BLL.Services;

/// <summary>
/// Transfer of one employee's targets to colleagues (docs/api/TARGET_ALLOCATION_CONTRACT.md, "Employee plan: transfer
/// targets"), month by month from <c>fromMonth</c>: ended or locked months stay. Someone who leaves keeps what was
/// achieved in the running month and hands over all the rest; someone who stays keeps the running month whole and hands
/// over what the manager types for later months. The receivers' parts of each month must add up to what moves, so the
/// department totals never change. Secondary targets (by quarter) move along or are dropped.
/// </summary>
public sealed partial class EmployeePeriodService
{
    private const string SecondaryMove = "MOVE";
    private const string SecondaryDrop = "DROP";
    private const string TransferAudit = "EmployeePlanTransfer";
    private const int HistoryLimit = 100;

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
        Guid departmentId, int year, Guid? fromEmployeeId, int? fromMonth, string? reasonType, Guid userId, CancellationToken cancellationToken)
    {
        CheckReasonType(reasonType);
        var m = await LoadAsync(departmentId, year, userId, false, cancellationToken, anyStatus: true);
        var holders = m.Employees.Where(e => HoldsTargets(m, e.Id)).ToList();
        var leaver = fromEmployeeId is null ? null : holders.FirstOrDefault(e => e.Id == fromEmployeeId)
            ?? throw new NotFoundException("Nhân viên không giữ chỉ tiêu nào của phòng trong năm này.");

        // another employee may not allow the reason picked before: theirs is used then
        var reasons = leaver is null ? [EmployeeTransferReasons.Reassign] : ReasonsOf(m, leaver);
        var reason = reasonType is not null && reasons.Contains(reasonType) ? reasonType : reasons[0];
        var openMonths = TransferMonths(m, leaver?.Id, 1, reason);
        var from = openMonths.Where(j => j + 1 >= (fromMonth ?? 1)).Select(j => j + 1).DefaultIfEmpty(12).First();
        var months = TransferMonths(m, leaver?.Id, from, reason);
        var quarters = TransferQuarters(m, from);
        var kpis = new List<EmployeeTransferKpiDto>();
        if (leaver is not null)
        {
            var secondary = await LoadSecondaryTargetsAsync(m, false, cancellationToken);
            var balances = await MonthBalancesAsync(m, cancellationToken);
            foreach (var deptYear in m.DeptYears.Where(d => m.HeldUnder(d, leaver.Id) is not null))
            {
                kpis.Add(TransferKpi(m, deptYear, leaver.Id, months, quarters, secondary, balances, reason));
            }
        }

        var people = holders.Select(e => e.Id).Concat(kpis.SelectMany(k => k.Receivers).Select(r => r.EmployeeId)).ToHashSet();
        return new EmployeeTransferDto(
            departmentId, year, from,
            m.Employees.Where(e => people.Contains(e.Id)).Select(e => new EmployeeTransferPersonDto(
                e.Id, e.EmployeeCode, e.FullName, m.WorksOn(e, m.Now), HoldsTargets(m, e.Id), JoinedMonth(m, e), ReasonsOf(m, e))
            {
                MovesTo = m.StayOf(e.Id).Next,
                MovesOn = m.StayOf(e.Id).LeavesOn,
            }).ToList(),
            fromEmployeeId, reason,
            openMonths.Select(j => MonthDto(m, j)).ToList(),
            months.Select(j => MonthDto(m, j)).ToList(),
            quarters.Select(q => new EmployeeTransferQuarterDto(q + 1, $"Q{q + 1}")).ToList(),
            kpis);
    }

    private static EmployeeTransferKpiDto TransferKpi(
        PeriodModel m, TargetAssignment deptYear, Guid leaver, List<int> months, List<int> quarters, SecondaryTargets secondary,
        List<Dictionary<(Guid EmployeeId, Guid KpiId), decimal>> balances, string reason)
    {
        var plan = PlanTransfer(m, deptYear, leaver, months, reason, null);
        var kpi = plan.Kpi;
        var receivers = ReceiversOf(m, deptYear, leaver);
        var own = quarters.Select(q => secondary.QuarterValue(deptYear.Id, leaver, m.Quarters[q].Id)).ToList();
        var hasSecondary = own.Any(v => v != 0);
        var people = m.EmployeesOf(kpi.Id)
            .Where(e => m.HeldUnder(deptYear, e) is not null || receivers.Contains(e))
            .Select(e => NumbersOf(m, secondary, balances, deptYear, e)).ToList();
        return new EmployeeTransferKpiDto(
            kpi.Id, kpi.Code, kpi.Name, kpi.Unit, kpi.KpiGroup.Name, kpi.AggregationType.ToEnumString(), kpi.Direction.ToEnumString(),
            plan.Current, plan.Achieved, plan.Keeps, plan.Transfer,
            receivers.Select(r => new EmployeeTransferReceiverDto(
                r, months.Select(j => m.Target(kpi, r, PeriodScope.Month(j), out _) ?? 0m).ToList())).ToList(),
            hasSecondary ? own : null,
            hasSecondary ? SecondaryMoves(m, deptYear, leaver, quarters, secondary) : null,
            receivers.Select(r => new EmployeeTransferReceiverDto(
                r, quarters.Select(q => secondary.QuarterValue(deptYear.Id, r, m.Quarters[q].Id)).ToList())).ToList(),
            people);
    }

    public async Task<EmployeeTransferDto> SaveTransferAsync(SaveEmployeeTransferRequest request, Guid userId, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        var reason = request.Reason?.Trim();
        if (string.IsNullOrEmpty(reason) || reason.Length > MaxReasonLength)
        {
            throw new ValidationException($"Lý do chuyển là bắt buộc, tối đa {MaxReasonLength} ký tự.");
        }

        CheckReasonType(request.ReasonType ?? throw new ValidationException("Cần chọn lý do chuyển."));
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

        var from = request.FromEmployeeId;
        var leaver = m.Employees.FirstOrDefault(e => e.Id == from && HoldsTargets(m, e.Id))
            ?? throw new NotFoundException("Nhân viên không giữ chỉ tiêu nào của phòng trong năm này.");
        if (!ReasonsOf(m, leaver).Contains(request.ReasonType))
        {
            throw new ConflictException(
                request.ReasonType == EmployeeTransferReasons.Reassign
                    ? "Nhân viên đã nghỉ, đang chờ nghỉ việc hoặc đã chuyển phòng: chọn lý do Nghỉ việc hoặc Chuyển phòng."
                    : "Hồ sơ nhân sự chưa ghi nhân viên này nghỉ việc hoặc chuyển phòng.",
                ErrorCodes.TargetInvalidState);
        }

        var months = TransferMonths(m, from, request.FromMonth, request.ReasonType);
        if (months.Count == 0 || months[0] != request.FromMonth - 1)
        {
            throw new ConflictException(
                request.ReasonType == EmployeeTransferReasons.Reassign
                    ? "Phân công lại công việc chỉ chuyển từ tháng chưa bắt đầu."
                    : "Tháng bắt đầu chuyển đã kết thúc, đã khoá hoặc trước ngày chuyển phòng.",
                ErrorCodes.PeriodLocked);
        }

        var quarters = TransferQuarters(m, request.FromMonth);
        var secondary = await LoadSecondaryTargetsAsync(m, true, cancellationToken);
        var work = new List<(TransferPlan Plan, EmployeeTransferKpiInput Input, decimal[] Secondary)>();
        foreach (var input in request.Kpis)
        {
            work.Add(CheckKpi(m, request, input, months, quarters, secondary));
        }

        CheckNothingLeft(m, request, months, quarters, secondary);

        var now = clock.GetUtcNow();
        var changed = await uow.ExecuteInTransactionAsync(async ct =>
        {
            var changes = new List<NumberChange>();
            foreach (var (plan, input, secondaryMoves) in work)
            {
                var edit = new Edit(m, plan.DeptYear, reason, now);
                foreach (var receiver in input.Receivers.Where(r => r.Values.Any(v => v != 0) && m.HeldUnder(plan.DeptYear, r.EmployeeId) is null))
                {
                    await CreateReceiverAsync(edit, plan.Kpi, receiver.EmployeeId, months[0] / 3, ct);
                }

                for (var k = 0; k < months.Count; k++)
                {
                    var scope = PeriodScope.Month(months[k]);
                    if (plan.Transfer[k] != 0)
                    {
                        // the leaver first, so a shared team gives before it takes
                        await ApplyAsync(edit, plan.Kpi, from, months[k], -plan.Transfer[k], ct);
                        changes.Add(new NumberChange(plan.Kpi, from, scope.Code, plan.Current[k], plan.Keeps[k]));
                    }

                    foreach (var receiver in input.Receivers.Where(r => r.Values[k] != 0))
                    {
                        var old = m.Target(plan.Kpi, receiver.EmployeeId, scope, out _) ?? 0m;
                        await ApplyAsync(edit, plan.Kpi, receiver.EmployeeId, months[k], receiver.Values[k], ct);
                        changes.Add(new NumberChange(plan.Kpi, receiver.EmployeeId, scope.Code, old, old + receiver.Values[k]));
                    }
                }

                if (request.SecondaryMode is not null)
                {
                    await MoveSecondaryAsync(
                        m, secondary, plan, from, secondaryMoves, request.SecondaryMode == SecondaryMove ? input.Secondary ?? [] : [], quarters, changes, now, ct);
                }
            }

            await uow.SaveChangesAsync(ct);
            return await RecordTransferAsync(m, request, reason, changes, userId, now, ct);
        }, cancellationToken);

        // told once the transfer is committed
        await notifier.TryPublishAsync(
            changed.Select(e => new NotificationDraft(
                e, NotificationType.TargetRevised, "Chỉ tiêu đã được điều chỉnh",
                $"Chỉ tiêu năm {m.Year} của bạn đã thay đổi do chuyển chỉ tiêu ({reason}). Vui lòng xác nhận lại.",
                NotificationSeverity.Important, NotificationRelatedType.Target, null)).ToList(),
            cancellationToken);
        // the managers of the branch are told; they do not approve a transfer inside the department
        await TellBranchAsync(
            m, NotificationType.TargetRevised, NotificationSeverity.Normal, $"{m.Department.Name} đã chuyển chỉ tiêu",
            $"{leaver.FullName} chuyển {request.Kpis.Count} KPI cho {changed.Count - 1} nhân viên từ tháng {request.FromMonth}/{m.Year} ({reason}). Chỉ tiêu phòng giữ nguyên.",
            cancellationToken);

        return await GetTransferAsync(request.DepartmentId, request.Year, from, request.FromMonth, request.ReasonType, userId, cancellationToken);
    }

    // ---------------------------------------------------------------- planning

    private static void CheckReasonType(string? reasonType)
    {
        if (reasonType is not null && !EmployeeTransferReasons.All.Contains(reasonType))
        {
            throw new ValidationException("reasonType là LEAVING, DEPARTMENT_CHANGE hoặc REASSIGN.");
        }
    }

    /// <summary>
    /// The reasons HR's record allows, the usual one first. Leaving hands over the running month at what was achieved
    /// (100%), so the manager cannot pick it for someone who stays; someone moving to another department hands over from
    /// the day HR scheduled.
    /// </summary>
    private static List<string> ReasonsOf(PeriodModel m, Employee employee) => employee.Status switch
    {
        EmployeeStatus.Terminated or EmployeeStatus.Inactive => [EmployeeTransferReasons.Leaving],
        EmployeeStatus.PendingResignation => [EmployeeTransferReasons.Leaving, EmployeeTransferReasons.Reassign],
        _ when !m.WorksOn(employee, m.Now) => [EmployeeTransferReasons.DepartmentChange],
        _ when m.StayOf(employee.Id).LeavesOn <= m.YearPeriod.EndDate => [EmployeeTransferReasons.DepartmentChange, EmployeeTransferReasons.Reassign],
        _ => [EmployeeTransferReasons.Reassign],
    };

    private static bool HoldsTargets(PeriodModel m, Guid employee) => m.DeptYears.Any(d => m.HeldUnder(d, employee) is not null);

    /// <summary>1-12 when hired, or come from another department, within the plan year; null when already there before it (or not recorded).</summary>
    private static int? JoinedMonth(PeriodModel m, Employee employee) =>
        (m.StayOf(employee.Id).JoinedOn ?? employee.HireDate) is { } joined && joined >= m.YearPeriod.StartDate && joined <= m.YearPeriod.EndDate
            ? joined.Month : null;

    /// <summary>
    /// The open months from <paramref name="fromMonth"/> (1-12) to the end of the year, as 0-based indexes. Someone who
    /// stays keeps the running month whole: only months that have not started move. Someone who changes departments works
    /// in this one until that day: only the months from it on move.
    /// </summary>
    private static List<int> TransferMonths(PeriodModel m, Guid? leaver, int fromMonth, string reason) =>
        Enumerable.Range(Math.Clamp(fromMonth, 1, 12) - 1, 13 - Math.Clamp(fromMonth, 1, 12))
            .Where(j => m.IsOpen(m.Months[j]) && reason switch
            {
                EmployeeTransferReasons.Reassign => m.Months[j].StartDate > m.Today,
                EmployeeTransferReasons.DepartmentChange => m.Months[j].StartDate >= m.StayOf(leaver!.Value).LeavesOn,
                _ => true,
            })
            .ToList();

    /// <summary>The open quarters from the one holding <paramref name="fromMonth"/>, as 0-based indexes.</summary>
    private static List<int> TransferQuarters(PeriodModel m, int fromMonth) =>
        Enumerable.Range((Math.Clamp(fromMonth, 1, 12) - 1) / 3, 4 - ((Math.Clamp(fromMonth, 1, 12) - 1) / 3)).Where(q => m.IsOpen(m.Quarters[q])).ToList();

    private static EmployeeTransferMonthDto MonthDto(PeriodModel m, int j) =>
        new(j + 1, $"M{j + 1}", StateOf(m.Months[j].StartDate, m.Months[j].EndDate, m.Today));

    /// <summary>
    /// Leaving: the running month keeps what was achieved (never more than the target), later months move whole; a balance
    /// moves whole at once, it is the one at the end of the month. Staying: what the manager typed moves
    /// (<paramref name="typed"/>, nothing before that).
    /// </summary>
    private static TransferPlan PlanTransfer(
        PeriodModel m, TargetAssignment deptYear, Guid employee, List<int> months, string reason, IReadOnlyList<decimal>? typed)
    {
        var kpi = deptYear.KpiDefinition;
        var current = months.Select(j => m.Target(kpi, employee, PeriodScope.Month(j), out _) ?? 0m).ToArray();
        var achieved = months.Select(j => m.Actual(kpi, employee, m.Months[j].StartDate, m.Months[j].EndDate) ?? 0m).ToArray();
        var keeps = months.Select((j, k) => !kpi.AggregationType.IsSplit()
            ? current[k]
            : reason == EmployeeTransferReasons.Reassign
                ? current[k] - (typed?[k] ?? 0m)
                : kpi.AggregationType == KpiAggregationType.Sum && m.Months[j].StartDate <= m.Today ? Math.Min(current[k], achieved[k]) : 0m).ToArray();
        return new TransferPlan(kpi, deptYear, months, current, achieved, keeps, current.Select((c, k) => c - keeps[k]).ToArray());
    }

    /// <summary>One KPI of the request against the numbers in effect: what moves, and its secondary part per quarter.</summary>
    private static (TransferPlan Plan, EmployeeTransferKpiInput Input, decimal[] Secondary) CheckKpi(
        PeriodModel m, SaveEmployeeTransferRequest request, EmployeeTransferKpiInput input, List<int> months, List<int> quarters, SecondaryTargets secondary)
    {
        var from = request.FromEmployeeId;
        var deptYear = m.DeptYears.FirstOrDefault(d => d.KpiDefinitionId == input.KpiId)
            ?? throw new NotFoundException($"KPI {input.KpiId} không có chỉ tiêu phòng năm {request.Year}.");
        var kpi = deptYear.KpiDefinition;
        if (!kpi.AggregationType.IsSplit())
        {
            throw new ValidationException($"KPI {kpi.Code} là KPI tỷ lệ: không chuyển được.");
        }

        if (m.HeldUnder(deptYear, from) is not { Status: TargetAssignmentStatus.Active })
        {
            throw new ConflictException($"Nhân viên chưa được gửi chỉ tiêu KPI {kpi.Code}.", ErrorCodes.TargetInvalidState);
        }

        var stays = request.ReasonType == EmployeeTransferReasons.Reassign;
        if (stays && (input.Moves is null || input.Moves.Count != months.Count || input.Moves.Any(v => v < 0)))
        {
            throw new ValidationException($"KPI {kpi.Code}: cần phần chuyển >= 0 cho mỗi tháng.");
        }

        var plan = PlanTransfer(m, deptYear, from, months, request.ReasonType!, stays ? input.Moves : null);
        if (stays ? plan.Keeps.Any(v => v < 0) : input.Moves is { } seen && !seen.SequenceEqual(plan.Transfer))
        {
            // achieved or targets changed since the preview: the split no longer fits what moves
            throw new ConflictException(
                $"KPI {kpi.Code}: số đã đạt hoặc chỉ tiêu vừa thay đổi, phần chuyển đã được tính lại. Hãy xem lại phần chia.",
                ErrorCodes.TargetInvalidState);
        }

        var receivers = ReceiversOf(m, deptYear, from).ToHashSet();
        CheckSplit(kpi.Code, input.Receivers, receivers, plan.Transfer, months.Select(j => m.Months[j].Code).ToList(), "");
        foreach (var receiver in input.Receivers)
        {
            var joined = JoinedMonth(m, m.Employees.First(e => e.Id == receiver.EmployeeId));
            if (months.Where((j, k) => j + 1 < joined && receiver.Values[k] != 0).Any())
            {
                throw new ValidationException($"KPI {kpi.Code}: nhân viên mới chỉ nhận chỉ tiêu từ tháng vào phòng (tháng {joined}).");
            }
        }

        var secondaryMoves = SecondaryMoves(m, deptYear, from, quarters, secondary);
        if (request.SecondaryMode is null && secondaryMoves.Any(v => v != 0))
        {
            throw new ValidationException($"KPI {kpi.Code}: người chuyển đi còn chỉ tiêu phụ, cần chuyển cho người nhận hoặc bỏ.");
        }

        if (request.SecondaryMode == SecondaryMove && secondaryMoves.Any(v => v != 0))
        {
            CheckSplit(kpi.Code, input.Secondary ?? [], receivers, secondaryMoves, quarters.Select(q => m.Quarters[q].Code).ToList(), " (chỉ tiêu phụ)");
        }

        return (plan, input, secondaryMoves);
    }

    /// <summary>Someone who leaves hands over every KPI that is shared out, as long as a colleague can take it.</summary>
    private static void CheckNothingLeft(
        PeriodModel m, SaveEmployeeTransferRequest request, List<int> months, List<int> quarters, SecondaryTargets secondary)
    {
        if (request.ReasonType == EmployeeTransferReasons.Reassign)
        {
            return;
        }

        var given = request.Kpis.Select(k => k.KpiId).ToHashSet();
        var left = m.DeptYears
            .Where(d => d.KpiDefinition.AggregationType.IsSplit()
                && !given.Contains(d.KpiDefinitionId)
                && m.HeldUnder(d, request.FromEmployeeId) is { Status: TargetAssignmentStatus.Active }
                && ReceiversOf(m, d, request.FromEmployeeId).Count > 0
                && (PlanTransfer(m, d, request.FromEmployeeId, months, request.ReasonType!, null).Transfer.Any(v => v != 0)
                    || SecondaryMoves(m, d, request.FromEmployeeId, quarters, secondary).Any(v => v != 0)))
            .Select(d => d.KpiDefinition.Code)
            .ToList();
        if (left.Count > 0)
        {
            throw new ValidationException($"Nhân viên rời phòng phải chuyển hết chỉ tiêu: còn {string.Join(", ", left)}.");
        }
    }

    /// <summary>
    /// What leaves the employee's secondary targets per quarter: all of it, except what a quarter that has started
    /// already brought over the primary target.
    /// </summary>
    private static decimal[] SecondaryMoves(PeriodModel m, TargetAssignment deptYear, Guid employee, List<int> quarters, SecondaryTargets secondary) =>
        quarters.Select(q =>
        {
            var target = secondary.QuarterValue(deptYear.Id, employee, m.Quarters[q].Id);
            var primary = m.Target(deptYear.KpiDefinition, employee, PeriodScope.Quarter(q), out _) ?? 0m;
            var over = (m.Actual(deptYear.KpiDefinition, employee, m.Quarters[q].StartDate, m.Quarters[q].EndDate) ?? 0m) - primary;
            return target - Math.Clamp(over, 0m, target);
        }).ToArray();

    /// <summary>
    /// ACTIVE colleagues responsible for the KPI, the leaver and anyone else moving away this year excluded: with a sent
    /// year under this department, or without any number of the KPI here yet (someone new, from the month they joined).
    /// </summary>
    private static List<Guid> ReceiversOf(PeriodModel m, TargetAssignment deptYear, Guid leaver) =>
        m.EmployeesOf(deptYear.KpiDefinitionId)
            .Where(id => id != leaver
                && m.Employees.Any(e => e.Id == id && m.WorksOn(e, m.YearPeriod.EndDate) && !(e.HireDate > m.YearPeriod.EndDate))
                && (m.EmpYear(deptYear.KpiDefinitionId, id) is null
                    || m.HeldUnder(deptYear, id) is { Status: TargetAssignmentStatus.Active }))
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

    /// <summary>What moves leaves the leaver's secondary quarters (removed when nothing is left); the split is added to the receivers'.</summary>
    private async Task MoveSecondaryAsync(
        PeriodModel m, SecondaryTargets secondary, TransferPlan plan, Guid from, decimal[] moves, IReadOnlyList<EmployeeTransferValuesInput> split, List<int> quarters,
        List<NumberChange> changes, DateTimeOffset now, CancellationToken ct)
    {
        if (secondary.YearOf(plan.DeptYear.Id, from) is not { } leaverYear)
        {
            return;
        }

        foreach (var (q, k) in quarters.Select((q, k) => (q, k)))
        {
            var period = m.Quarters[q];
            var row = secondary.Quarters.FirstOrDefault(r => r.ParentAssignmentId == leaverYear.Id && r.EvaluationPeriodId == period.Id);
            if (row is null || moves[k] == 0)
            {
                continue;
            }

            changes.Add(new NumberChange(plan.Kpi, from, $"Q{q + 1}*", row.TargetValue, row.TargetValue - moves[k]));
            leaverYear.TargetValue -= YearPart(plan.Kpi, q, moves[k]);
            row.TargetValue -= moves[k];
            row.UpdatedAt = now;
            foreach (var receiver in split.Where(r => r.Values[k] != 0))
            {
                await AddSecondaryAsync(m, secondary, plan.DeptYear, receiver.EmployeeId, q, receiver.Values[k], changes, now, ct);
            }
        }

        leaverYear.UpdatedAt = now;
        var own = secondary.Quarters.Where(r => r.ParentAssignmentId == leaverYear.Id).ToList();
        if (own.All(r => r.TargetValue == 0))
        {
            uow.TargetAssignments.RemoveRange(own);
            uow.TargetAssignments.Remove(leaverYear);
        }
    }

    /// <summary>What a change of a quarter (0-3) does to the year: all of it, but only the last quarter of a balance.</summary>
    private static decimal YearPart(KpiDefinition kpi, int quarter, decimal amount) =>
        kpi.AggregationType == KpiAggregationType.Balance && quarter < 3 ? 0m : amount;

    /// <summary>Adds to an employee's secondary quarter (0-3) and year.</summary>
    private async Task AddSecondaryAsync(
        PeriodModel m, SecondaryTargets secondary, TargetAssignment deptYear, Guid employee, int quarter, decimal amount,
        List<NumberChange> changes, DateTimeOffset now, CancellationToken ct)
    {
        var year = secondary.YearOf(deptYear.Id, employee) ?? await NewSecondaryYearAsync(m, secondary, deptYear, employee, now, ct);
        var row = secondary.Quarters.First(r => r.ParentAssignmentId == year.Id && r.EvaluationPeriodId == m.Quarters[quarter].Id);
        changes.Add(new NumberChange(deptYear.KpiDefinition, employee, $"Q{quarter + 1}*", row.TargetValue, row.TargetValue + amount));
        row.TargetValue += amount;
        row.UpdatedAt = now;
        year.TargetValue += YearPart(deptYear.KpiDefinition, quarter, amount);
        year.UpdatedAt = now;
    }

    /// <summary>An ACTIVE secondary year of 0 with its 4 quarters, for a receiver who had none.</summary>
    private async Task<TargetAssignment> NewSecondaryYearAsync(
        PeriodModel m, SecondaryTargets secondary, TargetAssignment deptYear, Guid employee, DateTimeOffset now, CancellationToken ct)
    {
        TargetAssignment Row(Guid? parent, EvaluationPeriod period, TargetSplitDimension split) => new()
        {
            Id = Guid.NewGuid(),
            ParentAssignmentId = parent,
            EmployeeId = employee,
            KpiDefinitionId = deptYear.KpiDefinitionId,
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
        var year = Row(deptYear.Id, m.YearPeriod, TargetSplitDimension.Org);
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
        PeriodModel m, SaveEmployeeTransferRequest request, string reason, List<NumberChange> changes,
        Guid userId, DateTimeOffset now, CancellationToken ct)
    {
        var employees = await LogAsync(m, changes, "TRANSFER", request.FromEmployeeId, userId, now, ct);
        await uow.AuditLogs.AddAsync(new AuditLog
        {
            Id = Guid.NewGuid(),
            EntityName = TransferAudit,
            EntityId = $"{m.Department.Id}:{m.Year}:{request.FromEmployeeId}",
            Action = "Transfer",
            NewValues = AuditJson(new TransferRecord(
                request.ReasonType, reason, changes.Select(c => new TransferCell(c.Kpi.Code, c.Employee, c.Period, c.Old, c.New)).ToList())),
            ActorId = userId,
            OccurredAt = now,
        }, ct);
        await uow.SaveChangesAsync(ct);
        return employees;
    }

    // ---------------------------------------------------------------- history

    /// <summary>What the audit row of a transfer holds (<c>reasonType</c> is missing in rows before 25/12/2026).</summary>
    private sealed record TransferRecord(
        [property: JsonPropertyName("reasonType")] string? ReasonType,
        [property: JsonPropertyName("reason")] string Reason,
        [property: JsonPropertyName("cells")] IReadOnlyList<TransferCell> Cells);

    private sealed record TransferCell(
        [property: JsonPropertyName("kpi")] string Kpi,
        [property: JsonPropertyName("employee")] Guid Employee,
        [property: JsonPropertyName("period")] string Period,
        [property: JsonPropertyName("from")] decimal From,
        [property: JsonPropertyName("to")] decimal To);

    public async Task<IReadOnlyList<EmployeeTransferHistoryDto>> GetTransferHistoryAsync(Guid departmentId, int year, Guid userId, CancellationToken cancellationToken)
    {
        await DepartmentAccessGuard.EnsureDepartmentAccessAsync(uow, permissions, userId, departmentId, cancellationToken);
        var prefix = $"{departmentId}:{year}:";
        var rows = await uow.AuditLogs.Query(false).AsNoTracking()
            .Where(a => a.EntityName == TransferAudit && a.EntityId.StartsWith(prefix) && a.NewValues != null)
            .OrderByDescending(a => a.OccurredAt)
            .Take(HistoryLimit)
            .ToListAsync(cancellationToken);
        var records = rows.Select(a => (Row: a, Data: JsonSerializer.Deserialize<TransferRecord>(a.NewValues!)!)).ToList();
        var codes = records.SelectMany(r => r.Data.Cells).Select(c => c.Kpi).Distinct().ToList();
        var ids = records.SelectMany(r => r.Data.Cells).Select(c => c.Employee).Distinct().ToList();
        var kpis = await uow.KpiDefinitions.Query(false).AsNoTracking()
            .Where(k => codes.Contains(k.Code)).ToDictionaryAsync(k => k.Code, k => (k.Name, k.Unit), cancellationToken);
        var names = await uow.Employees.Query(false).AsNoTracking()
            .Where(e => ids.Contains(e.Id)).ToDictionaryAsync(e => e.Id, e => (e.EmployeeCode, e.FullName), cancellationToken);
        var actors = rows.Select(a => a.ActorId).Distinct().ToList();
        var by = await uow.Repository<Account>().Query(false).AsNoTracking()
            .Where(a => actors.Contains(a.Id)).Select(a => new { a.Id, a.Employee.FullName }).ToDictionaryAsync(a => a.Id, a => a.FullName, cancellationToken);
        return records.Select(r => new EmployeeTransferHistoryDto(
            r.Row.OccurredAt,
            r.Row.ActorId is { } actor ? by.GetValueOrDefault(actor) : null,
            Guid.Parse(r.Row.EntityId[prefix.Length..]),
            r.Data.ReasonType,
            r.Data.Reason,
            r.Data.Cells.Where(c => names.ContainsKey(c.Employee)).Select(c => new EmployeeTransferHistoryCellDto(
                c.Kpi, kpis.GetValueOrDefault(c.Kpi).Name ?? c.Kpi, kpis.GetValueOrDefault(c.Kpi).Unit ?? string.Empty,
                c.Employee, names[c.Employee].EmployeeCode, names[c.Employee].FullName, c.Period, c.From, c.To)).ToList())).ToList();
    }

    // ---------------------------------------------------------------- a receiver without the KPI

    /// <summary>
    /// Rows of 0 for someone who receives a KPI for the first time: the year (under their team when it has one), the
    /// quarters from the first month that moves and their months. Quarters before that stay without a target, and so do the
    /// months of an average or ratio that are over or were worked elsewhere.
    /// </summary>
    private async Task CreateReceiverAsync(Edit e, KpiDefinition kpi, Guid employeeId, int fromQuarter, CancellationToken ct)
    {
        var m = e.Model;
        var version = 1 + (await uow.TargetAssignments.Query(false)
            .Where(t => t.EmployeeId == employeeId && t.KpiDefinitionId == kpi.Id)
            .MaxAsync(t => (int?)t.Version, ct) ?? 0);

        async Task<TargetAssignment> AddAsync(TargetAssignment parent, EvaluationPeriod period, TargetSplitDimension split)
        {
            var row = new TargetAssignment
            {
                Id = Guid.NewGuid(),
                ParentAssignmentId = parent.Id,
                EmployeeId = employeeId,
                KpiDefinitionId = kpi.Id,
                EvaluationPeriodId = period.Id,
                SplitDimension = split,
                TargetValue = 0m,
                Status = TargetAssignmentStatus.Active,
                Version = version,
                CreatedAt = e.Now,
                UpdatedAt = e.Now,
                AssignedAt = e.Now,
                ApprovedAt = e.Now,
                EffectiveFrom = period.StartDate,
                ChangeReason = e.Reason,
            };
            await uow.TargetAssignments.AddAsync(row, ct);
            m.Remember(row);
            return row;
        }

        var employee = m.Employees.First(x => x.Id == employeeId);
        var joined = JoinedMonth(m, employee) ?? 1;
        var team = m.TeamYear(e.DeptYear, employee.DepartmentId);
        var year = await AddAsync(team ?? e.DeptYear, m.YearPeriod, TargetSplitDimension.Org);
        foreach (var q in Enumerable.Range(fromQuarter, 4 - fromQuarter))
        {
            var quarter = await AddAsync(year, m.Quarters[q], TargetSplitDimension.Period);
            foreach (var month in m.Months.Skip(q * 3).Take(3)
                .Where(p => kpi.AggregationType.IsSplit() || (m.IsOpen(p) && p.StartDate.Month >= joined)))
            {
                await AddAsync(quarter, month, TargetSplitDimension.Period);
            }
        }
    }
}
