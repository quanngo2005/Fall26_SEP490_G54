using G54.BLL.Common;
using G54.BLL.Common.Constants;
using G54.BLL.Common.Exceptions;
using G54.BLL.Common.Validation;
using G54.BLL.Dtos.TargetAllocation;
using G54.DAL.Entities;
using Microsoft.EntityFrameworkCore;

namespace G54.BLL.Services;

/// <summary>
/// DM side of a BM version waiting for the managers (docs/api/TARGET_ALLOCATION_CONTRACT.md, "Employee plan: re-split
/// a BM version"): each department whose employees hold targets re-splits its changed quarters of SUM KPIs and
/// confirms; when the last one confirms, the branch, department and employee numbers are written in one transaction
/// (the department rows must keep adding up to the branch). Average / ratio KPIs keep the employees' levels.
/// </summary>
public sealed partial class TargetPlanVersionService
{
    /// <summary>
    /// The changed quarters of one SUM KPI of a department, the employees holding it (at any depth below the
    /// department-year) and the team rows between them, deepest first.
    /// </summary>
    private sealed record RevisionKpi(
        KpiDefinition Kpi,
        List<(PeriodInfo Period, decimal Old, decimal New)> Quarters,
        List<RevisionEmployee> Employees,
        List<RevisionEmployee> Teams,
        Dictionary<Guid, PeriodInfo> Periods)
    {
        /// <summary>What an owner keeps in the quarter whatever the new number: its months that ended or are locked.</summary>
        public decimal ClosedOf(RevisionEmployee owner, Guid quarterPeriodId) =>
            owner.MonthsOf(quarterPeriodId).Where(m => !Periods[m.EvaluationPeriodId].Open).Sum(m => m.TargetValue);
    }

    /// <summary>An employee's (or team's) year row, quarter rows (by period id) and the month rows under them.</summary>
    private sealed record RevisionEmployee(TargetAssignment Year, Dictionary<Guid, TargetAssignment> Quarters, List<TargetAssignment> Months)
    {
        /// <summary>The month rows under the quarter of <paramref name="quarterPeriodId"/>.</summary>
        public List<TargetAssignment> MonthsOf(Guid quarterPeriodId) =>
            Quarters.GetValueOrDefault(quarterPeriodId) is { } quarter ? Months.Where(m => m.ParentAssignmentId == quarter.Id).ToList() : [];
    }

    public async Task<EmployeeRevisionDto?> GetRevisionAsync(Guid departmentId, int year, Guid userId, CancellationToken cancellationToken)
    {
        var department = await LoadManagedDepartmentAsync(departmentId, userId, cancellationToken);
        var version = await db.TargetPlanVersions.AsNoTracking()
            .Include(v => v.Lines).Include(v => v.Departments).Include(v => v.EmployeeLines)
            .FirstOrDefaultAsync(v => !v.IsDeleted && v.BranchId == department.ParentDepartmentId && v.Year == year
                && v.Status == TargetPlanVersionStatuses.PendingDm && v.Departments.Any(d => d.DepartmentId == departmentId), cancellationToken);
        if (version is null)
        {
            return null;
        }

        var plan = await LoadPlanAsync(version.BranchId, version.Year, false, cancellationToken);
        var kpis = await LoadRevisionAsync(version, plan, departmentId, false, cancellationToken);
        var achieved = await AchievedAsync(kpis, cancellationToken);
        var confirmation = version.Departments.Single(d => d.DepartmentId == departmentId);
        var lines = version.EmployeeLines.Where(l => l.DepartmentId == departmentId).ToList();

        var kpiDtos = kpis.Select(k => new EmployeeRevisionKpiDto(
            k.Kpi.Id, k.Kpi.Code, k.Kpi.Name, k.Kpi.Unit,
            k.Quarters.Select(q => new EmployeeRevisionQuarterDto(q.Period.Period.Id, q.Period.Period.Code, q.Period.Index, q.Old, q.New)).ToList(),
            EmployeeDtos(k, achieved, lines))).ToList();
        return new EmployeeRevisionDto(
            version.Id, version.Number, version.Name, version.Reason, confirmation.Status, confirmation.ConfirmedAt,
            version.Departments.Count, version.Departments.Count(d => d.Status == TargetPlanVersionDepartmentStatuses.Confirmed),
            await DepartmentChangesAsync(version, plan, department, cancellationToken), kpiDtos);
    }

    public async Task<EmployeeRevisionDto> ConfirmRevisionAsync(ConfirmEmployeeRevisionRequest request, Guid userId, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (request.Rows is null || request.Rows.Any(r => r?.Values is null))
        {
            throw new ValidationException("Cần số mới cho mỗi nhân viên ở mỗi quý bị đổi.");
        }

        var department = await LoadManagedDepartmentAsync(request.DepartmentId, userId, cancellationToken);
        var outcome = await uow.ExecuteInTransactionAsync(async ct =>
        {
            // one confirmation of a version at a time, so the last one sees every other department confirmed
            if (db.Database.IsRelational())
            {
                await db.Database.ExecuteSqlInterpolatedAsync($"SELECT 1 FROM target_plan_version WHERE id = {request.VersionId} FOR UPDATE", ct);
            }

            var version = await db.TargetPlanVersions
                .Include(v => v.Lines).Include(v => v.Departments).Include(v => v.EmployeeLines)
                .FirstOrDefaultAsync(v => v.Id == request.VersionId && !v.IsDeleted && v.BranchId == department.ParentDepartmentId, ct)
                ?? throw new NotFoundException("Không tìm thấy phiên bản.");
            var confirmation = version.Departments.FirstOrDefault(d => d.DepartmentId == department.Id)
                ?? throw new NotFoundException("Phiên bản này không đổi chỉ tiêu của phòng.");
            if (version.Status != TargetPlanVersionStatuses.PendingDm)
            {
                throw new ConflictException("Phiên bản không còn chờ DM xác nhận.", ErrorCodes.TargetInvalidState);
            }

            var plan = await LoadPlanAsync(version.BranchId, version.Year, true, ct);
            await EnsureChangesOpenAsync(version, plan, ct);
            var kpis = await LoadRevisionAsync(version, plan, department.Id, true, ct);
            var newLines = ValidateRows(kpis, request.Rows, department.Id, version.Id);

            db.TargetPlanVersionEmployeeLines.RemoveRange(version.EmployeeLines.Where(l => l.DepartmentId == department.Id));
            db.TargetPlanVersionEmployeeLines.AddRange(newLines);
            confirmation.Status = TargetPlanVersionDepartmentStatuses.Confirmed;
            confirmation.ConfirmedAt = DateTimeOffset.UtcNow;
            confirmation.ConfirmedBy = userId;
            await db.SaveChangesAsync(ct);

            return version.Departments.All(d => d.Status == TargetPlanVersionDepartmentStatuses.Confirmed)
                ? await ApplyConfirmedAsync(version, plan, userId, ct)
                : null;
        }, cancellationToken);

        if (outcome is not null)
        {
            await NotifyAppliedAsync(outcome, userId, cancellationToken);
        }

        return await GetConfirmedAsync(request.VersionId, department.Id, userId, cancellationToken);
    }

    /// <summary>The revision after confirming: the waiting one, or (once applied) the same data marked APPLIED.</summary>
    private async Task<EmployeeRevisionDto> GetConfirmedAsync(Guid versionId, Guid departmentId, Guid userId, CancellationToken ct)
    {
        var version = await db.TargetPlanVersions.AsNoTracking().Include(v => v.Departments).FirstAsync(v => v.Id == versionId, ct);
        if (version.Status == TargetPlanVersionStatuses.PendingDm)
        {
            return (await GetRevisionAsync(departmentId, version.Year, userId, ct))!;
        }

        return new EmployeeRevisionDto(
            version.Id, version.Number, version.Name, version.Reason, version.Status, version.AppliedAt,
            version.Departments.Count, version.Departments.Count, [], []);
    }

    /// <summary>
    /// A version waits for the managers, so a changed period may end or be locked meanwhile; its numbers are never
    /// written then (409 PeriodLocked) and the branch needs a new version.
    /// </summary>
    private async Task EnsureChangesOpenAsync(TargetPlanVersion version, PlanRows plan, CancellationToken ct)
    {
        var periods = (await LoadPeriodsAsync(plan.YearPeriod, ct)).ToDictionary(p => p.Period.Id);
        var changed = ChangedLines(version, plan)
            .Where(c => c.Row is not null && periods.ContainsKey(c.Line.EvaluationPeriodId))
            .Select(c => periods[c.Line.EvaluationPeriodId])
            .Distinct()
            .ToList();
        var closed = changed.Where(p => !p.Open)
            .OrderBy(p => p.Period.StartDate).ThenByDescending(p => p.Period.EndDate)
            .Select(p => p.Period.Code)
            .Distinct()
            .ToList();
        if (closed.Count > 0)
        {
            throw new ConflictException(
                $"Kỳ {string.Join(", ", closed)} đã kết thúc hoặc bị khóa trong lúc chờ DM, phiên bản không thể áp dụng.",
                ErrorCodes.PeriodLocked);
        }

        var lockPeriods = await LoadVersionLocksAsync(plan.YearPeriod, ct);
        foreach (var change in changed)
        {
            foreach (var period in lockPeriods.Where(p => p.StartDate <= change.Period.StartDate && p.EndDate >= change.Period.EndDate))
            {
                PeriodLockGuard.EnsureWritable(period);
                PeriodLockGuard.EnsureMonthOpen(period, change.Period.EndDate);
            }
        }
    }

    private Task<List<EvaluationPeriod>> LoadVersionLocksAsync(EvaluationPeriod year, CancellationToken ct) =>
        db.EvaluationPeriods.AsNoTracking()
            .Where(p => p.StartDate <= year.EndDate && p.EndDate >= year.StartDate
                && (p.Status == PeriodStatus.Locked || p.Status == PeriodStatus.Closed || p.HardLockedThrough != null))
            .ToListAsync(ct);

    // ---------------------------------------------------------------- apply once everyone confirmed

    /// <summary>Who to tell once the confirming transaction committed.</summary>
    private sealed record ApplyOutcome(TargetPlanVersion Version, bool Applied, List<Guid> Departments, HashSet<Guid> Employees);

    /// <summary>
    /// Inside the confirming transaction, once every department confirmed: writes the version. A department whose
    /// employees changed since it confirmed (someone gained or lost the KPI) goes back to waiting instead.
    /// </summary>
    private async Task<ApplyOutcome> ApplyConfirmedAsync(TargetPlanVersion version, PlanRows plan, Guid userId, CancellationToken ct)
    {
        var lines = await db.TargetPlanVersionEmployeeLines.Where(l => l.VersionId == version.Id).ToListAsync(ct);
        var byDepartment = new Dictionary<Guid, List<RevisionKpi>>();
        var stale = new List<TargetPlanVersionDepartment>();
        foreach (var confirmation in version.Departments)
        {
            var kpis = await LoadRevisionAsync(version, plan, confirmation.DepartmentId, true, ct);
            var expected = kpis.SelectMany(k => k.Employees.SelectMany(e => k.Quarters.Select(q => (k.Kpi.Id, e.Year.EmployeeId!.Value, q.Period.Period.Id))));
            var stored = lines.Where(l => l.DepartmentId == confirmation.DepartmentId).Select(l => (l.KpiDefinitionId, l.EmployeeId, l.EvaluationPeriodId));
            if (!expected.ToHashSet().SetEquals(stored))
            {
                stale.Add(confirmation);
            }

            byDepartment[confirmation.DepartmentId] = kpis;
        }

        if (stale.Count > 0)
        {
            foreach (var confirmation in stale)
            {
                confirmation.Status = TargetPlanVersionDepartmentStatuses.Waiting;
                confirmation.ConfirmedAt = null;
                confirmation.ConfirmedBy = null;
            }

            db.TargetPlanVersionEmployeeLines.RemoveRange(lines.Where(l => stale.Any(s => s.DepartmentId == l.DepartmentId)));
            await db.SaveChangesAsync(ct);
            return new ApplyOutcome(version, false, stale.Select(s => s.DepartmentId).ToList(), []);
        }

        var changed = ChangedLines(version, plan).Where(c => c.Row is not null).ToList();
        var now = DateTimeOffset.UtcNow;
        var employees = new HashSet<Guid>();
        foreach (var (departmentId, kpis) in byDepartment)
        {
            var departmentLines = lines.Where(l => l.DepartmentId == departmentId).ToList();
            employees.UnionWith(await WriteEmployeesAsync(version, departmentId, kpis, departmentLines, userId, now, ct));
        }

        await WriteVersionAsync(version, plan, changed, userId, now, ct);
        await ReconfirmAsync(employees, version.Year, now, ct);
        await uow.SaveChangesAsync(ct);
        return new ApplyOutcome(version, true, byDepartment.Keys.ToList(), employees);
    }

    private async Task NotifyAppliedAsync(ApplyOutcome outcome, Guid userId, CancellationToken ct)
    {
        var version = outcome.Version;
        if (!outcome.Applied)
        {
            await NotifyManagersAsync(outcome.Departments, version, userId, "Nhân viên của phòng đã thay đổi, cần chia lại", ct);
            return;
        }

        await NotifyManagersAsync(outcome.Departments, version, userId, "Phiên bản chỉ tiêu mới đã có hiệu lực", ct);
        await notifier.TryPublishAsync(
            outcome.Employees.Select(e => new NotificationDraft(
                e, NotificationType.TargetRevised, "Chỉ tiêu đã được điều chỉnh",
                $"Chỉ tiêu năm {version.Year} của bạn đã thay đổi theo phiên bản #{version.Number} ({version.Reason}). Vui lòng xác nhận lại.",
                NotificationSeverity.Important, NotificationRelatedType.Target, null)).ToList(),
            ct);
    }

    /// <summary>
    /// Writes the confirmed quarters of a department's employees; each year row becomes the sum of its quarters, and
    /// the team rows between the department and the employees add up their children again.
    /// </summary>
    private async Task<HashSet<Guid>> WriteEmployeesAsync(
        TargetPlanVersion version, Guid departmentId, List<RevisionKpi> kpis, List<TargetPlanVersionEmployeeLine> lines,
        Guid userId, DateTimeOffset now, CancellationToken ct)
    {
        var changedEmployees = new HashSet<Guid>();
        foreach (var kpi in kpis)
        {
            foreach (var employee in kpi.Employees)
            {
                var employeeId = employee.Year.EmployeeId!.Value;
                foreach (var (period, _, _) in kpi.Quarters)
                {
                    var value = lines.Single(l => l.KpiDefinitionId == kpi.Kpi.Id && l.EmployeeId == employeeId && l.EvaluationPeriodId == period.Period.Id).TargetValue;
                    if (await SetQuarterAsync(version, kpi, employee, period, value, userId, departmentId, now, ct))
                    {
                        changedEmployees.Add(employeeId);
                    }
                }

                await SetYearAsync(version, kpi, employee, employee.Quarters.Values.Sum(q => q.TargetValue), userId, departmentId, now, ct);
            }

            // deepest team first, so a team above another one adds up the new numbers
            var nodes = kpi.Employees.Concat(kpi.Teams).ToList();
            foreach (var team in kpi.Teams)
            {
                var children = nodes.Where(n => n.Year.ParentAssignmentId == team.Year.Id).ToList();
                foreach (var (period, _, _) in kpi.Quarters)
                {
                    var sum = children.Sum(c => c.Quarters.GetValueOrDefault(period.Period.Id)?.TargetValue ?? 0m);
                    await SetQuarterAsync(version, kpi, team, period, sum, userId, departmentId, now, ct);
                }

                await SetYearAsync(version, kpi, team, children.Sum(c => c.Year.TargetValue), userId, departmentId, now, ct);
            }
        }

        return changedEmployees;
    }

    /// <summary>Sets one quarter of an employee or team (adding the row when it had none); true when it changed.</summary>
    private async Task<bool> SetQuarterAsync(
        TargetPlanVersion version, RevisionKpi kpi, RevisionEmployee owner, PeriodInfo period, decimal value,
        Guid userId, Guid departmentId, DateTimeOffset now, CancellationToken ct)
    {
        var row = owner.Quarters.GetValueOrDefault(period.Period.Id);
        var old = row?.TargetValue ?? 0m;
        if (old == value)
        {
            return false;
        }

        if (row is null)
        {
            row = await NewQuarterRowAsync(owner.Year, period.Period, now, ct);
            await uow.TargetAssignments.AddAsync(row, ct);
            owner.Quarters[period.Period.Id] = row;
        }

        // a quarter split into months moves the difference over its open months, in proportion to their numbers
        var months = owner.MonthsOf(period.Period.Id);
        if (months.Count > 0)
        {
            var open = months.Where(m => kpi.Periods[m.EvaluationPeriodId].Open).OrderBy(m => kpi.Periods[m.EvaluationPeriodId].Index).ToList();
            if (open.Count == 0 || open.Sum(m => m.TargetValue) + value - old < 0)
            {
                throw new ConflictException(
                    $"KPI {kpi.Kpi.Code} {period.Period.Code}: các tháng đã qua hoặc đã khoá không cho đổi số này.", ErrorCodes.PeriodLocked);
            }

            var parts = EmployeePeriodService.Split(value - old, open.Select(m => m.TargetValue).ToList());
            for (var k = 0; k < open.Count; k++)
            {
                if (parts[k] == 0m)
                {
                    continue;
                }

                var month = open[k];
                var before = month.TargetValue;
                month.TargetValue = before + parts[k];
                month.ChangeReason = version.Reason;
                month.UpdatedAt = now;
                await LogRevisionAsync(version, kpi, owner, $"M{kpi.Periods[month.EvaluationPeriodId].Index}", before, month.TargetValue, userId, departmentId, ct);
            }
        }

        row.TargetValue = value;
        row.ChangeReason = version.Reason;
        row.UpdatedAt = now;
        await LogRevisionAsync(version, kpi, owner, $"Q{period.Index}", old, value, userId, departmentId, ct);
        return true;
    }

    private async Task SetYearAsync(
        TargetPlanVersion version, RevisionKpi kpi, RevisionEmployee owner, decimal value,
        Guid userId, Guid departmentId, DateTimeOffset now, CancellationToken ct)
    {
        var old = owner.Year.TargetValue;
        if (old == value)
        {
            return;
        }

        owner.Year.TargetValue = value;
        owner.Year.ChangeReason = version.Reason;
        owner.Year.UpdatedAt = now;
        await LogRevisionAsync(version, kpi, owner, "YEAR", old, value, userId, departmentId, ct);
    }

    /// <summary>Tier 3 change log of an employee (or, for a team, of the team's department).</summary>
    private Task LogRevisionAsync(
        TargetPlanVersion version, RevisionKpi kpi, RevisionEmployee owner, string period, decimal old, decimal value,
        Guid userId, Guid departmentId, CancellationToken ct) =>
        changeLog.LogAsync(
            userId, TargetChangeLogAction.Adjust, tier: 3, kpiId: kpi.Kpi.Id, unit: kpi.Kpi.Unit, period: period,
            oldValue: old, newValue: value, basis: "VERSION", employeeId: owner.Year.EmployeeId,
            departmentId: owner.Year.DepartmentId ?? departmentId, year: version.Year, cancellationToken: ct);

    /// <summary>A new ACTIVE quarter row under an employee's or team's year row, on the next free version.</summary>
    private async Task<TargetAssignment> NewQuarterRowAsync(TargetAssignment year, EvaluationPeriod period, DateTimeOffset now, CancellationToken ct)
    {
        var previous = await uow.TargetAssignments.Query(false)
            .Where(t => t.KpiDefinitionId == year.KpiDefinitionId && t.EvaluationPeriodId == period.Id
                && (year.EmployeeId != null ? t.EmployeeId == year.EmployeeId : t.EmployeeId == null && t.DepartmentId == year.DepartmentId))
            .MaxAsync(t => (int?)t.Version, ct);
        return new TargetAssignment
        {
            Id = Guid.NewGuid(),
            ParentAssignmentId = year.Id,
            EmployeeId = year.EmployeeId,
            DepartmentId = year.DepartmentId,
            KpiDefinitionId = year.KpiDefinitionId,
            EvaluationPeriodId = period.Id,
            SplitDimension = TargetSplitDimension.Period,
            Status = TargetAssignmentStatus.Active,
            Version = (previous ?? 0) + 1,
            CreatedAt = now,
            UpdatedAt = now,
            AssignedAt = now,
            ApprovedAt = now,
            EffectiveFrom = period.StartDate,
        };
    }

    /// <summary>Employees whose targets changed confirm them again (D10, the "my targets" acknowledgement).</summary>
    private async Task ReconfirmAsync(HashSet<Guid> employees, int year, DateTimeOffset now, CancellationToken ct)
    {
        var acks = await uow.EmployeeTargetAcks.Query(false)
            .Where(a => a.Year == year && employees.Contains(a.EmployeeId)
                && (a.Status == EmployeeTargetAckStatus.Confirmed || a.Status == EmployeeTargetAckStatus.Pending))
            .ToListAsync(ct);
        foreach (var ack in acks)
        {
            ack.Status = EmployeeTargetAckStatus.Reconfirm;
            ack.ConfirmedAt = null;
            ack.UpdatedAt = now;
        }
    }

    // ---------------------------------------------------------------- loading

    private async Task<Department> LoadManagedDepartmentAsync(Guid departmentId, Guid userId, CancellationToken ct)
    {
        var department = await uow.Departments.Query(false).AsNoTracking()
            .FirstOrDefaultAsync(d => d.Id == departmentId && d.LevelType == DepartmentLevelType.Department, ct)
            ?? throw new NotFoundException("Không tìm thấy phòng.");
        await DepartmentAccessGuard.EnsureDepartmentAccessAsync(uow, permissions, userId, departmentId, ct);
        return department;
    }

    /// <summary>The SUM KPIs of the department with changed quarters, and the employees holding each (ACTIVE year rows).</summary>
    private async Task<List<RevisionKpi>> LoadRevisionAsync(
        TargetPlanVersion version, PlanRows plan, Guid departmentId, bool tracked, CancellationToken ct)
    {
        var periods = (await LoadPeriodsAsync(plan.YearPeriod, ct)).ToDictionary(p => p.Period.Id);
        var locks = await LoadVersionLocksAsync(plan.YearPeriod, ct);
        foreach (var month in periods.Values.Where(p => p.Type == "MONTH" && p.Open).ToList())
        {
            var start = month.Period.StartDate;
            var firstOfMonth = new DateOnly(start.Year, start.Month, 1);
            if (locks.Any(p => p.StartDate <= start && p.EndDate >= month.Period.EndDate && p.HardLockedThrough >= firstOfMonth))
            {
                periods[month.Period.Id] = month with { Open = false };
            }
        }

        var quarterLines = ChangedLines(version, plan)
            .Where(c => c.Row is not null && c.Line.DepartmentId == departmentId
                && periods.TryGetValue(c.Line.EvaluationPeriodId, out var p) && p.Type == "QUARTER")
            .ToList();
        var kpiIds = quarterLines.Select(c => c.Line.KpiDefinitionId).Distinct().ToList();
        var kpis = await uow.KpiDefinitions.Query(false).AsNoTracking()
            .Where(k => kpiIds.Contains(k.Id) && k.AggregationType == KpiAggregationType.Sum)
            .OrderBy(k => k.Code)
            .ToListAsync(ct);

        var query = uow.TargetAssignments.Query(false).Include(t => t.Employee).AsQueryable();
        if (!tracked)
        {
            query = query.AsNoTracking();
        }

        var result = new List<RevisionKpi>();
        foreach (var kpi in kpis)
        {
            var deptYear = plan.Find(kpi.Id, departmentId, plan.YearPeriod.Id);
            if (deptYear is null)
            {
                continue;
            }

            // employees directly under the department or under teams (rows without an employee) at any depth
            var years = new List<TargetAssignment>();
            var teams = new List<TargetAssignment>();
            var parentIds = new List<Guid> { deptYear.Id };
            while (parentIds.Count > 0)
            {
                var level = await query
                    .Where(t => t.ParentAssignmentId != null && parentIds.Contains(t.ParentAssignmentId.Value)
                        && t.SplitDimension == TargetSplitDimension.Org && t.Status == TargetAssignmentStatus.Active)
                    .ToListAsync(ct);
                years.AddRange(level.Where(t => t.EmployeeId != null));
                teams.InsertRange(0, level.Where(t => t.EmployeeId == null));
                parentIds = level.Where(t => t.EmployeeId == null).Select(t => t.Id).ToList();
            }

            if (years.Count == 0)
            {
                // nobody holds the KPI: the department number is written as it is
                continue;
            }

            years = years.OrderBy(t => t.Employee?.EmployeeCode).ToList();
            var yearIds = years.Concat(teams).Select(y => y.Id).ToList();
            var quarters = await query
                .Where(t => t.ParentAssignmentId != null && yearIds.Contains(t.ParentAssignmentId.Value)
                    && t.SplitDimension == TargetSplitDimension.Period && t.Status == TargetAssignmentStatus.Active)
                .ToListAsync(ct);
            var quarterIds = quarters.Select(q => q.Id).ToList();
            var months = await query
                .Where(t => t.ParentAssignmentId != null && quarterIds.Contains(t.ParentAssignmentId.Value)
                    && t.SplitDimension == TargetSplitDimension.Period && t.Status == TargetAssignmentStatus.Active)
                .ToListAsync(ct);
            RevisionEmployee Owner(TargetAssignment year)
            {
                var own = quarters.Where(q => q.ParentAssignmentId == year.Id).ToList();
                return new RevisionEmployee(
                    year, own.ToDictionary(q => q.EvaluationPeriodId), months.Where(m => own.Any(q => q.Id == m.ParentAssignmentId)).ToList());
            }

            result.Add(new RevisionKpi(
                kpi,
                quarterLines.Where(c => c.Line.KpiDefinitionId == kpi.Id)
                    .Select(c => (Period: periods[c.Line.EvaluationPeriodId], Old: c.Row!.TargetValue, New: c.Line.TargetValue))
                    .OrderBy(q => q.Period.Index)
                    .ToList(),
                years.Select(Owner).ToList(),
                teams.Select(Owner).ToList(),
                periods));
        }

        return result;
    }

    /// <summary>VALID actuals of each employee by (KPI, quarter period).</summary>
    private async Task<Dictionary<(Guid Kpi, Guid Employee, Guid Period), decimal>> AchievedAsync(List<RevisionKpi> kpis, CancellationToken ct)
    {
        var result = new Dictionary<(Guid, Guid, Guid), decimal>();
        foreach (var kpi in kpis)
        {
            var employeeIds = kpi.Employees.Select(e => e.Year.EmployeeId!.Value).ToList();
            if (KpiDistinctCustomerReader.Applies(kpi.Kpi) && kpi.Quarters.Count > 0)
            {
                // EX06B: one read for all quarters, then each employee's distinct customers per quarter.
                var from = kpi.Quarters.Min(q => q.Period.Period.StartDate);
                var to = kpi.Quarters.Max(q => q.Period.Period.EndDate);
                var rows = await uow.ActualProgresses.Query(false).AsNoTracking()
                    .Where(a => a.Status == ActualProgressStatus.Valid
                        && a.TargetAssignment.KpiDefinitionId == kpi.Kpi.Id
                        && a.TargetAssignment.EmployeeId != null && employeeIds.Contains(a.TargetAssignment.EmployeeId.Value)
                        && a.ProgressDate >= from && a.ProgressDate <= to)
                    .Select(a => new { Row = new DistinctProgressRow(a.Id, a.TargetAssignment.EmployeeId!.Value, a.Value), a.ProgressDate })
                    .ToListAsync(ct);
                var cifs = await KpiDistinctCustomerReader.LoadAsync(uow.Repository<WorkResultItem>().Query(false), rows.Select(r => r.Row).ToList(), ct);
                foreach (var (period, _, _) in kpi.Quarters)
                {
                    foreach (var group in rows.Where(r => r.ProgressDate >= period.Period.StartDate && r.ProgressDate <= period.Period.EndDate)
                        .GroupBy(r => r.Row.EmployeeId))
                    {
                        if (KpiDistinctCustomerReader.Count(group.Select(r => r.Row).ToList(), cifs,
                            period.Period.Status == PeriodStatus.Closed).Actual.Actual is { } customers)
                        {
                            result[(kpi.Kpi.Id, group.Key, period.Period.Id)] = customers;
                        }
                    }
                }

                continue;
            }

            foreach (var (period, _, _) in kpi.Quarters)
            {
                var totals = await uow.ActualProgresses.Query(false).AsNoTracking()
                    .Where(a => a.Status == ActualProgressStatus.Valid
                        && a.TargetAssignment.KpiDefinitionId == kpi.Kpi.Id
                        && a.TargetAssignment.EmployeeId != null && employeeIds.Contains(a.TargetAssignment.EmployeeId.Value)
                        && a.ProgressDate >= period.Period.StartDate && a.ProgressDate <= period.Period.EndDate)
                    .GroupBy(a => a.TargetAssignment.EmployeeId!.Value)
                    .Select(g => new { EmployeeId = g.Key, Total = g.Sum(a => a.Value) })
                    .ToListAsync(ct);
                foreach (var t in totals)
                {
                    result[(kpi.Kpi.Id, t.EmployeeId, period.Period.Id)] = t.Total;
                }
            }
        }

        return result;
    }

    /// <summary>The changed numbers of the department (every KPI and period) for the header of the DM screen.</summary>
    private async Task<List<TargetPlanVersionChangeDto>> DepartmentChangesAsync(
        TargetPlanVersion version, PlanRows plan, Department department, CancellationToken ct)
    {
        var periods = (await LoadPeriodsAsync(plan.YearPeriod, ct)).ToDictionary(p => p.Period.Id);
        var changed = ChangedLines(version, plan).Where(c => c.Row is not null && c.Line.DepartmentId == department.Id).ToList();
        var kpiIds = changed.Select(c => c.Line.KpiDefinitionId).Distinct().ToList();
        var kpis = await uow.KpiDefinitions.Query(false).AsNoTracking()
            .Where(k => kpiIds.Contains(k.Id))
            .ToDictionaryAsync(k => k.Id, ct);
        return changed
            .OrderBy(c => kpis[c.Line.KpiDefinitionId].Code).ThenBy(c => periods[c.Line.EvaluationPeriodId].Period.StartDate)
            .ThenByDescending(c => periods[c.Line.EvaluationPeriodId].Period.EndDate)
            .Select(c => new TargetPlanVersionChangeDto(
                c.Line.KpiDefinitionId, kpis[c.Line.KpiDefinitionId].Code, kpis[c.Line.KpiDefinitionId].Unit, department.Id, department.Name,
                periods[c.Line.EvaluationPeriodId].Period.Code, c.Row!.TargetValue, c.Line.TargetValue))
            .ToList();
    }

    // ---------------------------------------------------------------- split

    private static List<EmployeeRevisionEmployeeDto> EmployeeDtos(
        RevisionKpi kpi, Dictionary<(Guid Kpi, Guid Employee, Guid Period), decimal> achieved, List<TargetPlanVersionEmployeeLine> lines)
    {
        var current = kpi.Employees.Select(e => kpi.Quarters.Select(q => e.Quarters.GetValueOrDefault(q.Period.Period.Id)?.TargetValue ?? 0m).ToList()).ToList();
        var suggested = kpi.Quarters.Select((q, i) => Suggest(
            kpi.Kpi, q.New, current.Select(c => c[i]).ToList(), kpi.Employees.Select(e => kpi.ClosedOf(e, q.Period.Period.Id)).ToList())).ToList();
        return kpi.Employees.Select((e, row) =>
        {
            var employeeId = e.Year.EmployeeId!.Value;
            var confirmed = kpi.Quarters
                .Select(q => lines.FirstOrDefault(l => l.KpiDefinitionId == kpi.Kpi.Id && l.EmployeeId == employeeId && l.EvaluationPeriodId == q.Period.Period.Id)?.TargetValue)
                .ToList();
            return new EmployeeRevisionEmployeeDto(
                employeeId, e.Year.Employee?.EmployeeCode ?? string.Empty, e.Year.Employee?.FullName ?? string.Empty,
                current[row],
                kpi.Quarters.Select(q => achieved.GetValueOrDefault((kpi.Kpi.Id, employeeId, q.Period.Period.Id))).ToList(),
                suggested.Select(s => s[row]).ToList(),
                confirmed.All(c => c is not null) && confirmed.Count > 0 ? confirmed.Select(c => c!.Value).ToList() : null);
        }).ToList();
    }

    /// <summary>
    /// The new department number split in proportion to the targets in effect (evenly when all are 0). Each employee
    /// keeps at least its closed months (<paramref name="floors"/>); only the open part is shared out.
    /// </summary>
    private static List<decimal> Suggest(KpiDefinition kpi, decimal total, List<decimal> current, List<decimal> floors)
    {
        if (current.Count == 0)
        {
            return [];
        }

        var open = total - floors.Sum();
        if (open < 0)
        {
            // below what was already given in closed months: no valid split, shown as it is for the manager to fix
            floors = floors.Select(_ => 0m).ToList();
            open = total;
        }

        var shares = current.Select((c, i) => Math.Max(c - floors[i], 0m)).ToList();
        var weights = shares.Sum() > 0 ? shares : current.Select(_ => 1m).ToList();
        var unitStep = SuggestionMath.StepFor(kpi.Unit);
        var step = open >= unitStep * current.Count ? unitStep : open == Math.Floor(open) ? 1m : 0m;
        var parts = SuggestionMath.DistributeByShare(open, weights, step, SuggestionRoundingMode.Nearest, SuggestionRemainderMethod.LargestRemainder);
        return parts.Select((p, i) => p + floors[i]).ToList();
    }

    /// <summary>Every employee of every changed KPI needs a value per changed quarter, adding up to the new number.</summary>
    private static List<TargetPlanVersionEmployeeLine> ValidateRows(
        List<RevisionKpi> kpis, IReadOnlyList<EmployeeRevisionRowInput> rows, Guid departmentId, Guid versionId)
    {
        if (rows.GroupBy(r => (r.KpiId, r.EmployeeId)).Any(g => g.Count() > 1))
        {
            throw new ValidationException("Mỗi nhân viên chỉ có một dòng cho mỗi KPI.");
        }

        var known = kpis.SelectMany(k => k.Employees.Select(e => (k.Kpi.Id, e.Year.EmployeeId!.Value))).ToHashSet();
        if (rows.Any(r => !known.Contains((r.KpiId, r.EmployeeId))))
        {
            throw new ValidationException("Có dòng không thuộc KPI hoặc nhân viên cần chia lại.");
        }

        var lines = new List<TargetPlanVersionEmployeeLine>();
        foreach (var kpi in kpis)
        {
            var kpiRows = rows.Where(r => r.KpiId == kpi.Kpi.Id).ToList();
            if (kpiRows.Count != kpi.Employees.Count
                || kpiRows.Any(r => r.Values.Count != kpi.Quarters.Count || r.Values.Any(v => v < 0)))
            {
                throw new ValidationException($"KPI {kpi.Kpi.Code}: cần số >= 0 cho mỗi nhân viên ở mỗi quý bị đổi.");
            }

            for (var i = 0; i < kpi.Quarters.Count; i++)
            {
                var (period, _, value) = kpi.Quarters[i];
                var sum = kpiRows.Sum(r => r.Values[i]);
                if (sum != value)
                {
                    throw new ValidationException(
                        $"KPI {kpi.Kpi.Code} {period.Period.Code}: tổng nhân viên ({sum:0.####}) phải bằng số mới của phòng ({value:0.####}).");
                }

                foreach (var row in kpiRows)
                {
                    var employee = kpi.Employees.Single(e => e.Year.EmployeeId == row.EmployeeId);
                    var closed = kpi.ClosedOf(employee, period.Period.Id);
                    if (row.Values[i] < closed)
                    {
                        throw new ValidationException(
                            $"KPI {kpi.Kpi.Code} {period.Period.Code}: {employee.Year.Employee?.FullName} đã được giao {closed:0.####} ở các tháng đã qua hoặc đã khoá, số mới không được thấp hơn.");
                    }
                }

                lines.AddRange(kpiRows.Select(r => new TargetPlanVersionEmployeeLine
                {
                    VersionId = versionId,
                    DepartmentId = departmentId,
                    KpiDefinitionId = kpi.Kpi.Id,
                    EmployeeId = r.EmployeeId,
                    EvaluationPeriodId = period.Period.Id,
                    TargetValue = r.Values[i],
                }));
            }
        }

        return lines;
    }
}
