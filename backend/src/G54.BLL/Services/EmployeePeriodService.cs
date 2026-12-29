using System.Globalization;
using System.Text.Json;
using G54.BLL.Common;
using G54.BLL.Common.Constants;
using G54.BLL.Common.Exceptions;
using G54.BLL.Common.Extensions;
using G54.BLL.Common.Validation;
using G54.BLL.Dtos.TargetAllocation;
using G54.DAL.Entities;
using G54.DAL.Uow;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace G54.BLL.Services;

/// <summary>
/// The employee targets of a sent year (docs/api/TARGET_ALLOCATION_CONTRACT.md): the DM views the year, a quarter or a
/// month with targets and actuals, transfers them, changes them, and the BM answers the changes the DM cannot decide.
/// Department totals and ended periods never change.
/// </summary>
public sealed partial class EmployeePeriodService(
    IUnitOfWork uow, IPermissionService permissions, ITargetChangeLogService changeLog, INotifier notifier,
    IWorkingDayCalendar workingCalendar, IOptions<SystemParametersOptions> systemParameters, TimeProvider? time = null) : IEmployeePeriodService
{
    private readonly TimeProvider clock = time ?? TimeProvider.System;

    private const int MaxReasonLength = 500;

    public async Task<EmployeePeriodDto> GetAsync(Guid departmentId, int year, string period, Guid userId, CancellationToken cancellationToken)
    {
        var scope = PeriodScope.Parse(period);
        var model = await LoadAsync(departmentId, year, userId, false, cancellationToken);
        return Build(model, scope, await LoadProgressAsync(model, scope, cancellationToken));
    }

    // ---------------------------------------------------------------- read

    private static EmployeePeriodDto Build(PeriodModel m, PeriodScope scope, PeriodProgress progress)
    {
        var (start, end, name) = m.Range(scope);
        var state = StateOf(start, end, m.Today);
        var (editable, lockedReason) = EditableState(m, scope, state);
        var children = scope.Kind switch
        {
            PeriodKind.Year => m.Quarters.Select((q, i) => Info(PeriodScope.Quarter(i), m)).ToList(),
            PeriodKind.Quarter => Enumerable.Range(scope.Index * 3, 3).Select(j => Info(PeriodScope.Month(j), m)).ToList(),
            _ => [],
        };

        var kpis = new List<EmployeePeriodKpiDto>();
        foreach (var deptYear in m.DeptYears)
        {
            var kpi = deptYear.KpiDefinition;
            var additive = kpi.AggregationType == KpiAggregationType.Sum;
            // Balances add up over people too, although not over time.
            var addsPeople = additive || kpi.AggregationType == KpiAggregationType.Balance;
            var employeeIds = m.EmployeesOf(kpi.Id);
            var cells = employeeIds.Select(e =>
            {
                var target = m.Target(kpi, e, scope, out var derived);
                var result = progress.OfEmployee(m, kpi, e, target);
                return new EmployeePeriodCellDto(
                    e, target, Rounded(result.Actual), Rounded(result.Expected), derived, Series(m, kpi, e, scope))
                {
                    Status = result.Risk.Status,
                    StatusReason = result.Risk.Reason,
                    ClosedActual = Rounded(result.ClosedActual),
                };
            }).ToList();
            var deptSeries = Combine(cells.Select(c => c.Series).ToList(), addsPeople);
            var historical = EmployeeDepartmentTimeline.UsesHistory(kpi.AggregationType);
            if (historical)
            {
                deptSeries = Series(m, kpi, null, scope)
                    .Select((p, i) => p with { Target = deptSeries.ElementAtOrDefault(i)?.Target }).ToList();
            }

            var deptChildren = scope.Kind switch
            {
                PeriodKind.Year => Enumerable.Range(0, 4).Select(i => Point(m, kpi, employeeIds, PeriodScope.Quarter(i), addsPeople)).ToList(),
                PeriodKind.Quarter => Enumerable.Range(scope.Index * 3, 3).Select(j => Point(m, kpi, employeeIds, PeriodScope.Month(j), addsPeople)).ToList(),
                _ => [],
            };
            var planned = Aggregate(cells.Select(c => c.Target), addsPeople);
            var total = progress.OfDepartment(m, kpi, employeeIds, m.DepartmentTarget(deptYear, scope) ?? m.OwnTarget(kpi, m.Department.Id, scope), planned);
            kpis.Add(new EmployeePeriodKpiDto(
                kpi.Id, kpi.Code, kpi.Name, kpi.Unit, kpi.AggregationType.ToEnumString(), kpi.Direction.ToEnumString(),
                kpi.KpiGroup.Name,
                planned, Rounded(total.Actual), Rounded(total.Expected),
                m.DepartmentTarget(deptYear, scope),
                deptChildren, deptSeries, cells)
            {
                Status = total.Risk.Status,
                StatusReason = total.Risk.Reason,
                ClosedActual = Rounded(total.ClosedActual),
            });
        }

        var employees = m.Employees
            .Select(e => new EmployeePeriodEmployeeDto(
                e.Id, e.EmployeeCode, e.FullName, e.JobPosition?.Title,
                e.DepartmentId == m.Department.Id ? null : e.Department?.Name))
            .ToList();
        return new EmployeePeriodDto(
            m.Department.Id, m.Department.Name, m.Year, m.Today, new EmployeePeriodInfoDto(scope.Code, name, start, end, state),
            children, editable, lockedReason, employees, kpis)
        {
            ClosedDays = progress.Clock.ClosedDays,
            WorkingDays = progress.Clock.TotalDays,
            ClosedThrough = progress.ClosedThrough,
        };
    }

    private static EmployeePeriodInfoDto Info(PeriodScope scope, PeriodModel m)
    {
        var (start, end, name) = m.Range(scope);
        return new EmployeePeriodInfoDto(scope.Code, name, start, end, StateOf(start, end, m.Today));
    }

    private static EmployeePeriodPointDto Point(PeriodModel m, KpiDefinition kpi, IReadOnlyList<Guid> employees, PeriodScope scope, bool additive)
    {
        var (start, end, _) = m.Range(scope);
        return new EmployeePeriodPointDto(
            scope.Code,
            Aggregate(employees.Select(e => m.Target(kpi, e, scope, out _)), additive),
            EmployeeDepartmentTimeline.UsesHistory(kpi.AggregationType)
                ? m.Actual(kpi, null, start, end) : Aggregate(employees.Select(e => m.Actual(kpi, e, start, end)), additive));
    }

    /// <summary>Months of a year or quarter; weeks (days 1-7, 8-14, ...) of a month, the month target prorated by days.</summary>
    private static List<EmployeePeriodPointDto> Series(PeriodModel m, KpiDefinition kpi, Guid? employee, PeriodScope scope)
    {
        if (scope.Kind != PeriodKind.Month)
        {
            var months = scope.Kind == PeriodKind.Year ? Enumerable.Range(0, 12) : Enumerable.Range(scope.Index * 3, 3);
            return months.Select(j =>
            {
                var (start, end, _) = m.Range(PeriodScope.Month(j));
                var target = employee.HasValue ? m.Target(kpi, employee.Value, PeriodScope.Month(j), out _) : null;
                return new EmployeePeriodPointDto($"T{j + 1}", target, m.Actual(kpi, employee, start, end));
            }).ToList();
        }

        var (monthStart, monthEnd, _) = m.Range(scope);
        var monthTarget = employee.HasValue ? m.Target(kpi, employee.Value, scope, out _) : null;
        var days = monthEnd.DayNumber - monthStart.DayNumber + 1;
        var points = new List<EmployeePeriodPointDto>();
        for (var first = 1; first <= days; first += 7)
        {
            var last = Math.Min(days, first + 6);
            var weekStart = monthStart.AddDays(first - 1);
            var weekEnd = monthStart.AddDays(last - 1);
            decimal? target = monthTarget is null
                ? null
                : kpi.AggregationType == KpiAggregationType.Sum
                    ? Math.Round(monthTarget.Value * (last - first + 1) / days, 4)
                    : monthTarget;
            points.Add(new EmployeePeriodPointDto($"{first}-{last}", target, m.Actual(kpi, employee, weekStart, weekEnd)));
        }

        return points;
    }

    private static List<EmployeePeriodPointDto> Combine(List<IReadOnlyList<EmployeePeriodPointDto>> series, bool additive)
    {
        if (series.Count == 0)
        {
            return [];
        }

        return series[0].Select((p, i) => new EmployeePeriodPointDto(
            p.Label,
            Aggregate(series.Select(s => s[i].Target), additive),
            Aggregate(series.Select(s => s[i].Actual), additive))).ToList();
    }

    private static decimal? Aggregate(IEnumerable<decimal?> values, bool additive)
    {
        var present = values.Where(v => v is not null).Select(v => v!.Value).ToList();
        if (present.Count == 0)
        {
            return null;
        }

        return additive ? present.Sum() : Math.Round(present.Average(), 4);
    }

    private static decimal? Rounded(decimal? value) => value is decimal v ? Math.Round(v, 4, MidpointRounding.AwayFromZero) : null;

    private static string StateOf(DateOnly start, DateOnly end, DateOnly today) =>
        end < today ? "ENDED" : start > today ? "UPCOMING" : "CURRENT";

    private static (bool Editable, string? Reason) EditableState(PeriodModel m, PeriodScope scope, string state)
    {
        if (state == "ENDED")
        {
            return (false, "Kỳ đã kết thúc: chỉ xem.");
        }

        if (m.PeriodOf(scope).Status != PeriodStatus.Open)
        {
            return (false, "Kỳ đã khoá.");
        }

        return m.Sent ? (true, null) : (false, "Năm chưa gửi nhân viên: sửa ở trang giao chỉ tiêu.");
    }

    // ---------------------------------------------------------------- loading

    /// <summary>
    /// The department's year with the people who work in it during what is left of the year and those who changed
    /// departments and still hold a sent target of it.
    /// </summary>
    /// <param name="anyStatus">Also employees no longer ACTIVE (a leaver whose targets are transferred).</param>
    /// <param name="onlyKpis">Just these KPIs of the department.</param>
    private async Task<PeriodModel> LoadAsync(
        Guid departmentId, int year, Guid userId, bool tracked, CancellationToken ct, bool anyStatus = false, IReadOnlyCollection<Guid>? onlyKpis = null)
    {
        var department = await uow.Departments.Query(false)
            .AsNoTracking()
            .FirstOrDefaultAsync(d => d.Id == departmentId && d.LevelType == DepartmentLevelType.Department, ct)
            ?? throw new NotFoundException("Không tìm thấy phòng.");
        await DepartmentAccessGuard.EnsureDepartmentAccessAsync(uow, permissions, userId, departmentId, ct);
        var yearPeriod = await uow.EvaluationPeriods.GetYearAsync(year, ct)
            ?? throw new NotFoundException($"Chưa có kỳ năm {year}.");
        var quarters = (await uow.EvaluationPeriods.GetInRangeAsync(PeriodType.Quarter, yearPeriod.StartDate, yearPeriod.EndDate, ct))
            .OrderBy(p => p.StartDate).ToList();
        var months = (await uow.EvaluationPeriods.GetInRangeAsync(PeriodType.Month, yearPeriod.StartDate, yearPeriod.EndDate, ct))
            .OrderBy(p => p.StartDate).ToList();
        if (quarters.Count != 4 || months.Count != 12)
        {
            throw new ConflictException($"Năm {year} chưa có đủ kỳ quý và tháng.", ErrorCodes.TargetPeriodNotOpen);
        }

        var query = uow.TargetAssignments.Query(false);
        if (!tracked)
        {
            query = query.AsNoTracking();
        }

        var deptYears = (await query
            .Include(t => t.KpiDefinition).ThenInclude(k => k.KpiGroup)
            .Where(t => t.DepartmentId == departmentId
                && t.EvaluationPeriodId == yearPeriod.Id
                && t.SplitDimension == TargetSplitDimension.Org
                && t.EmployeeId == null
                && t.ParentAssignmentId != null
                && t.Status != TargetAssignmentStatus.Superseded
                && (onlyKpis == null || onlyKpis.Contains(t.KpiDefinitionId)))
            .ToListAsync(ct))
            .OrderBy(r => r.KpiDefinition.KpiGroup.Code).ThenBy(r => r.KpiDefinition.Code).ToList();

        var subtree = (await DepartmentHierarchy.LoadAsync(uow.Departments.Query(false), ct)).Subtree(departmentId);
        var today = clock.GetBusinessToday();
        var history = uow.Repository<EmployeeDepartmentHistory>().Query(false);
        var holders = uow.TargetAssignments.Query(false)
            .Where(t => t.EmployeeId != null && t.EvaluationPeriodId == yearPeriod.Id && t.Status == TargetAssignmentStatus.Active
                && t.ParentAssignment!.DepartmentId != null && subtree.Contains(t.ParentAssignment.DepartmentId.Value))
            .Select(t => t.EmployeeId!.Value);
        var people = uow.Employees.Query(false).Where(e => anyStatus || e.Status == EmployeeStatus.Active);
        var working = people.WorkingIn(history, subtree, yearPeriod, today).Select(e => e.Id);
        var employees = await people
            .AsNoTracking()
            .Include(e => e.JobPosition)
            .Include(e => e.Department)
            .Where(e => working.Contains(e.Id) || holders.Contains(e.Id))
            .OrderBy(e => e.EmployeeCode)
            .ToListAsync(ct);
        var employeeIds = employees.Select(e => e.Id).ToList();
        var kpiIds = deptYears.Select(r => r.KpiDefinitionId).Distinct().ToList();
        var periodIds = quarters.Concat(months).Select(p => p.Id).Append(yearPeriod.Id).ToList();
        var rows = await query
            .Where(t => kpiIds.Contains(t.KpiDefinitionId)
                && periodIds.Contains(t.EvaluationPeriodId)
                && t.Status != TargetAssignmentStatus.Superseded
                && ((t.EmployeeId != null && employeeIds.Contains(t.EmployeeId.Value))
                    || (t.EmployeeId == null && t.DepartmentId != null && subtree.Contains(t.DepartmentId.Value))))
            .ToListAsync(ct);
        rows = await WithoutOtherDepartmentsAsync(rows, subtree, ct);

        var eligible = new Dictionary<Guid, HashSet<Guid>>();
        foreach (var kpiId in kpiIds)
        {
            var list = (await TargetEmployeeEligibility.LoadAsync(uow, departmentId, kpiId, yearPeriod, today, ct)).Eligible;
            eligible[kpiId] = list.Select(e => e.Id).ToHashSet();
        }

        var actualFrom = yearPeriod.StartDate;
        var actualTo = today < yearPeriod.EndDate ? today : yearPeriod.EndDate;
        var historicalKpiIds = deptYears.Where(t => EmployeeDepartmentTimeline.UsesHistory(t.KpiDefinition.AggregationType))
            .Select(t => t.KpiDefinitionId).Distinct().ToList();
        var actuals = await EmployeeDepartmentTimeline.ReadActualsAndRatingsAsync(uow.ActualProgresses.Query(false),
            uow.Repository<ServiceRating>().Query(false), history,
            deptYears.Select(t => t.KpiDefinition).DistinctBy(k => k.Id).ToList(), historicalKpiIds,
            subtree, actualFrom, actualTo, ct, employeeIds);

        var distinctKpis = deptYears.Where(t => KpiDistinctCustomerReader.Applies(t.KpiDefinition)).Select(t => t.KpiDefinitionId).ToHashSet();
        var cifs = await KpiDistinctCustomerReader.LoadAsync(uow.Repository<WorkResultItem>().Query(false),
            actuals.Where(a => distinctKpis.Contains(a.KpiDefinitionId)).Select(a => new DistinctProgressRow(a.Id, a.EmployeeId, a.Value)).ToList(), ct);
        var stays = await DepartmentMembership.StaysAsync(history, employeeIds, subtree, ct);
        return new PeriodModel(department, year, yearPeriod, quarters, months, deptYears, employees, stays, rows, eligible, actuals, today, anyStatus, cifs);
    }

    /// <summary>Drops the targets a person has under another department, where they worked before or will work.</summary>
    private async Task<List<TargetAssignment>> WithoutOtherDepartmentsAsync(List<TargetAssignment> rows, List<Guid> subtree, CancellationToken ct)
    {
        var loaded = rows.Select(r => r.Id).ToHashSet();
        var above = rows.Where(r => r.SplitDimension == TargetSplitDimension.Org && r.EmployeeId != null && !loaded.Contains(r.ParentAssignmentId!.Value))
            .Select(r => r.ParentAssignmentId!.Value).Distinct().ToList();
        var elsewhere = (await uow.TargetAssignments.Query(false).AsNoTracking()
            .Where(t => above.Contains(t.Id) && t.DepartmentId != null && !subtree.Contains(t.DepartmentId.Value))
            .Select(t => t.Id)
            .ToListAsync(ct)).ToHashSet();
        for (var found = elsewhere.Count > 0; found;)
        {
            var below = rows.Where(r => r.ParentAssignmentId is { } parent && elsewhere.Contains(parent) && !elsewhere.Contains(r.Id)).Select(r => r.Id).ToList();
            elsewhere.UnionWith(below);
            found = below.Count > 0;
        }

        return rows.Where(r => !elsewhere.Contains(r.Id)).ToList();
    }

    /// <summary>A period of the request: YEAR, Q1..Q4 or M1..M12 (400 otherwise).</summary>
    private readonly record struct PeriodScope(PeriodKind Kind, int Index)
    {
        public string Code => Kind switch
        {
            PeriodKind.Year => "YEAR",
            PeriodKind.Quarter => $"Q{Index + 1}",
            _ => $"M{Index + 1}",
        };

        public static PeriodScope Quarter(int index) => new(PeriodKind.Quarter, index);

        public static PeriodScope Month(int index) => new(PeriodKind.Month, index);

        public static PeriodScope Parse(string? code)
        {
            var value = (code ?? string.Empty).Trim().ToUpperInvariant();
            if (value == "YEAR")
            {
                return new PeriodScope(PeriodKind.Year, 0);
            }

            if (value.Length >= 2 && int.TryParse(value[1..], NumberStyles.None, CultureInfo.InvariantCulture, out var n))
            {
                if (value[0] == 'Q' && n is >= 1 and <= 4)
                {
                    return Quarter(n - 1);
                }

                if (value[0] == 'M' && n is >= 1 and <= 12)
                {
                    return Month(n - 1);
                }
            }

            throw new ValidationException("Kỳ không hợp lệ: dùng YEAR, Q1..Q4 hoặc M1..M12.");
        }
    }

    private enum PeriodKind
    {
        Year,
        Quarter,
        Month,
    }

    private static string AuditJson(object value) => JsonSerializer.Serialize(value);
}
