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
/// DM side of a BM version waiting for the managers (docs/api/TARGET_ALLOCATION_CONTRACT.md, "Employee plan: re-split
/// a BM version"): each changed department re-splits its changed quarters to the employees who hold them and confirms;
/// when the last one confirms, the branch, department and employee numbers are written in one transaction (the
/// department rows must keep adding up to the branch). The employees of a SUM KPI add up to the department's number;
/// for an average or ratio each follows the department's level and nobody gets it easier than the department.
/// </summary>
public sealed partial class TargetPlanVersionService
{
    /// <summary>
    /// The changed quarters of one KPI of a department (with its year before and after), the employees holding it (at any
    /// depth below the department-year) and the team rows between them, deepest first.
    /// </summary>
    private sealed record RevisionKpi(
        KpiDefinition Kpi,
        (decimal Old, decimal New) Year,
        List<(PeriodInfo Period, decimal Old, decimal New)> Quarters,
        List<RevisionEmployee> Employees,
        List<RevisionEmployee> Teams,
        Dictionary<Guid, PeriodInfo> Periods)
    {
        /// <summary>The department gets the KPI with this version: nobody holds it yet.</summary>
        public bool IsNew { get; init; }

        /// <summary>The employees add up to the department.</summary>
        public bool Additive => Kpi.AggregationType.IsSplit();

        private bool IsBalance => Kpi.AggregationType == KpiAggregationType.Balance;

        /// <summary>The year of an owner once its quarters changed: their total, or the last quarter of a balance.</summary>
        public decimal YearOf(RevisionEmployee owner) => IsBalance
            ? owner.Quarters.FirstOrDefault(q => Periods[q.Key].Index == 4).Value?.TargetValue ?? owner.Year.TargetValue
            : owner.Quarters.Values.Sum(q => q.TargetValue);

        /// <summary>The number an owner has in the quarter: a level counts for the whole year unless the quarter has its own.</summary>
        public decimal CurrentOf(RevisionEmployee owner, Guid quarterPeriodId) =>
            owner.Quarters.GetValueOrDefault(quarterPeriodId)?.TargetValue ?? (Additive ? 0m : owner.Year.TargetValue);

        /// <summary>What an owner keeps in the quarter whatever the new number: its months that ended or are locked.</summary>
        public decimal ClosedOf(RevisionEmployee owner, Guid quarterPeriodId) => IsBalance ? 0m
            : owner.MonthsOf(quarterPeriodId).Where(m => !Periods[m.EvaluationPeriodId].Open).Sum(m => m.TargetValue);
    }

    /// <summary>An employee's (or team's) year row, quarter rows and month rows, both by the period id of the quarter.</summary>
    private sealed record RevisionEmployee(TargetAssignment Year, Dictionary<Guid, TargetAssignment> Quarters, ILookup<Guid, TargetAssignment> Months)
    {
        public List<TargetAssignment> MonthsOf(Guid quarterPeriodId) => Months[quarterPeriodId].ToList();
    }

    public async Task<EmployeeRevisionDto?> GetRevisionAsync(Guid departmentId, int year, Guid userId, CancellationToken cancellationToken)
    {
        var department = await LoadManagedDepartmentAsync(departmentId, userId, cancellationToken);
        var version = await db.TargetPlanVersions.AsNoTracking()
            .AsSplitQuery().Include(v => v.Lines).Include(v => v.Departments).Include(v => v.EmployeeLines)
            .FirstOrDefaultAsync(v => !v.IsDeleted && v.BranchId == department.ParentDepartmentId && v.Year == year
                && v.Status == TargetPlanVersionStatuses.PendingDm && v.Departments.Any(d => d.DepartmentId == departmentId), cancellationToken);
        if (version is null)
        {
            return null;
        }

        var plan = await LoadPlanAsync(version, false, cancellationToken);
        var kpis = await LoadRevisionAsync(version, plan, departmentId, false, cancellationToken);
        var achieved = await AchievedAsync(kpis, cancellationToken);
        var confirmation = version.Departments.Single(d => d.DepartmentId == departmentId);
        var lines = version.EmployeeLines.Where(l => l.DepartmentId == departmentId).ToList();

        var kpiDtos = kpis.Where(k => k.Quarters.Count > 0).Select(k => new EmployeeRevisionKpiDto(
            k.Kpi.Id, k.Kpi.Code, k.Kpi.Name, k.Kpi.Unit, k.Kpi.AggregationType.ToEnumString(), k.Kpi.Direction.ToEnumString(),
            k.Year.Old, k.Year.New,
            k.Quarters.Select(q => new EmployeeRevisionQuarterDto(q.Period.Period.Id, q.Period.Period.Code, q.Period.Index, q.Old, q.New)).ToList(),
            EmployeeDtos(k, achieved, lines))
        { IsNew = k.IsNew, GroupName = k.Kpi.KpiGroup.Name }).ToList();
        return new EmployeeRevisionDto(
            version.Id, version.Number, version.Name, version.Reason, confirmation.Status, confirmation.ConfirmedAt,
            version.Departments.Count, version.Departments.Count(d => d.Status == TargetPlanVersionDepartmentStatuses.Confirmed),
            await DepartmentChangesAsync(version, plan, department, cancellationToken), kpiDtos)
        {
            ReasonType = version.ReasonType,
            Document = TargetPlanVersionDocumentDto.Of(version),
        };
    }

    public async Task<EmployeeRevisionDto> ConfirmRevisionAsync(ConfirmEmployeeRevisionRequest request, Guid userId, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (request.Rows is null || request.Rows.Any(r => r?.Values is null))
        {
            throw new ValidationException("Cần số mới cho mỗi nhân viên ở mỗi quý bị đổi.");
        }

        var department = await LoadManagedDepartmentAsync(request.DepartmentId, userId, cancellationToken);
        var (progress, outcome) = await uow.ExecuteInTransactionAsync(async ct =>
        {
            // one confirmation of a version at a time, so the last one sees every other department confirmed
            if (db.Database.IsRelational())
            {
                await db.Database.ExecuteSqlInterpolatedAsync($"SELECT 1 FROM target_plan_version WHERE id = {request.VersionId} FOR UPDATE", ct);
            }

            var version = await db.TargetPlanVersions
                .AsSplitQuery().Include(v => v.Lines).Include(v => v.Departments).Include(v => v.EmployeeLines)
                .FirstOrDefaultAsync(v => v.Id == request.VersionId && !v.IsDeleted && v.BranchId == department.ParentDepartmentId, ct)
                ?? throw new NotFoundException("Không tìm thấy phiên bản.");
            var confirmation = version.Departments.FirstOrDefault(d => d.DepartmentId == department.Id)
                ?? throw new NotFoundException("Phiên bản này không đổi chỉ tiêu của phòng.");
            if (version.Status != TargetPlanVersionStatuses.PendingDm)
            {
                throw new ConflictException("Phiên bản không còn chờ DM xác nhận.", ErrorCodes.TargetInvalidState);
            }

            var plan = await LoadPlanAsync(version, true, ct);
            await EnsureChangesOpenAsync(version, plan, ct);
            var kpis = await LoadRevisionAsync(version, plan, department.Id, true, ct);
            var newLines = ValidateRows(kpis, request.Rows, department.Id, version.Id);

            db.TargetPlanVersionEmployeeLines.RemoveRange(version.EmployeeLines.Where(l => l.DepartmentId == department.Id));
            db.TargetPlanVersionEmployeeLines.AddRange(newLines);
            confirmation.Status = TargetPlanVersionDepartmentStatuses.Confirmed;
            confirmation.ConfirmedAt = DateTimeOffset.UtcNow;
            confirmation.ConfirmedBy = userId;
            await db.SaveChangesAsync(ct);

            var confirmed = new Confirmation(
                version, version.Departments.Count(d => d.Status == TargetPlanVersionDepartmentStatuses.Confirmed), version.Departments.Count);
            return (confirmed, confirmed.Done == confirmed.Total ? await ApplyConfirmedAsync(version, plan, userId, ct) : null);
        }, cancellationToken);

        await NotifyBranchAsync(progress, outcome, department.Name, cancellationToken);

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
            version.Departments.Count, version.Departments.Count, [], [])
        {
            ReasonType = version.ReasonType,
            Document = TargetPlanVersionDocumentDto.Of(version),
        };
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

    /// <summary>How many of the changed departments have confirmed the version.</summary>
    private sealed record Confirmation(TargetPlanVersion Version, int Done, int Total);

    /// <summary>Who to tell once the confirming transaction committed.</summary>
    private sealed record ApplyOutcome(TargetPlanVersion Version, bool Applied, List<Guid> Departments, HashSet<Guid> Employees);

    /// <summary>
    /// Inside the confirming transaction, once every department confirmed: writes the version. A department whose
    /// employees or their targets changed since it confirmed goes back to waiting instead.
    /// </summary>
    private async Task<ApplyOutcome> ApplyConfirmedAsync(TargetPlanVersion version, PlanRows plan, Guid userId, CancellationToken ct)
    {
        var lines = await db.TargetPlanVersionEmployeeLines.Where(l => l.VersionId == version.Id).ToListAsync(ct);
        var byDepartment = new Dictionary<Guid, List<RevisionKpi>>();
        var stale = new List<TargetPlanVersionDepartment>();
        foreach (var confirmation in version.Departments)
        {
            var kpis = await LoadRevisionAsync(version, plan, confirmation.DepartmentId, true, ct);
            var current = kpis
                .SelectMany(k => k.Employees.SelectMany(e => k.Quarters.Select(q => (
                    Key: (k.Kpi.Id, e.Year.EmployeeId!.Value, q.Period.Period.Id), Value: k.CurrentOf(e, q.Period.Period.Id)))))
                .ToDictionary(c => c.Key, c => c.Value);
            var stored = lines.Where(l => l.DepartmentId == confirmation.DepartmentId).ToList();
            if (stored.Count != current.Count
                || stored.Any(l => !current.TryGetValue((l.KpiDefinitionId, l.EmployeeId, l.EvaluationPeriodId), out var value)
                    || (l.CurrentValue is { } split && split != value)))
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
        var log = new List<TargetChangeLog>();
        foreach (var (departmentId, kpis) in byDepartment)
        {
            var departmentLines = lines.Where(l => l.DepartmentId == departmentId).ToList();
            employees.UnionWith(await WriteEmployeesAsync(new Writing(version, departmentId, now, log), kpis, departmentLines, ct));
        }

        await WriteVersionAsync(version, plan, changed, log, userId, now, ct);
        await ReconfirmAsync(employees, version.Year, now, ct);
        await uow.SaveChangesAsync(ct);
        return new ApplyOutcome(version, true, byDepartment.Keys.ToList(), employees);
    }

    /// <summary>Tells the branch managers that a department confirmed, and what became of the version.</summary>
    private async Task NotifyBranchAsync(Confirmation progress, ApplyOutcome? outcome, string departmentName, CancellationToken ct)
    {
        var version = progress.Version;
        var plan = $"Kế hoạch năm {version.Year}, phiên bản #{version.Number} \"{version.Name}\"";
        var body = outcome switch
        {
            null => $"{plan}: {progress.Done}/{progress.Total} phòng đã xác nhận.",
            { Applied: true } => $"{plan}: mọi phòng đã xác nhận, số mới đã có hiệu lực.",
            _ => $"{plan}: có phòng đổi nhân viên hoặc chỉ tiêu nhân viên nên phải chia lại, phiên bản chưa có hiệu lực.",
        };
        var managers = await NotificationRecipients.ManagersOfBranchAsync(db.Employees, version.BranchId, ct);
        await notifier.TryPublishAsync(
            managers.Select(id => new NotificationDraft(
                id, NotificationType.TargetRevised, $"{departmentName} đã xác nhận chỉ tiêu", body,
                NotificationSeverity.Important, NotificationRelatedType.Target, version.BranchId)).ToList(),
            ct);
    }

    private async Task NotifyAppliedAsync(ApplyOutcome outcome, Guid userId, CancellationToken ct)
    {
        var version = outcome.Version;
        if (!outcome.Applied)
        {
            await NotifyManagersAsync(outcome.Departments, version, userId, "Nhân viên hoặc chỉ tiêu của phòng đã thay đổi, cần chia lại", ct);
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

    /// <summary>A department being written: its version and the change log of its employees, saved in one go.</summary>
    private sealed record Writing(TargetPlanVersion Version, Guid DepartmentId, DateTimeOffset Now, List<TargetChangeLog> Log);

    /// <summary>
    /// Writes the confirmed quarters of a department's employees; each year row becomes the sum of its quarters, and
    /// the team rows between the department and the employees add up their children again. For an average or ratio the
    /// year follows the department's, and a team has the department's level.
    /// </summary>
    private async Task<HashSet<Guid>> WriteEmployeesAsync(
        Writing w, List<RevisionKpi> kpis, List<TargetPlanVersionEmployeeLine> lines, CancellationToken ct)
    {
        var changedEmployees = new HashSet<Guid>();
        foreach (var kpi in kpis)
        {
            foreach (var employee in kpi.Employees)
            {
                var employeeId = employee.Year.EmployeeId!.Value;
                if (kpi.IsNew)
                {
                    // who is given nothing of a new KPI does not get it, unless nothing is the target
                    if (kpi.Year.New != 0m && lines.All(l => l.KpiDefinitionId != kpi.Kpi.Id || l.EmployeeId != employeeId || l.TargetValue == 0m))
                    {
                        continue;
                    }

                    await SaveNewHolderAsync(employee.Year, w.Now, ct);
                    changedEmployees.Add(employeeId);
                }

                foreach (var (period, _, _) in kpi.Quarters)
                {
                    var value = lines.Single(l => l.KpiDefinitionId == kpi.Kpi.Id && l.EmployeeId == employeeId && l.EvaluationPeriodId == period.Period.Id).TargetValue;
                    if (await SetQuarterAsync(w, kpi, employee, period, value, ct))
                    {
                        changedEmployees.Add(employeeId);
                    }
                }

                var year = employee.Year.TargetValue;
                if (SetYear(w, kpi, employee, kpi.Additive
                    ? kpi.YearOf(employee)
                    : Follow(kpi.Kpi.Direction, year, kpi.Year.Old, kpi.Year.New)))
                {
                    changedEmployees.Add(employeeId);
                }
            }

            // deepest team first, so a team above another one adds up the new numbers
            var nodes = kpi.Employees.Concat(kpi.Teams).ToList();
            foreach (var team in kpi.Teams)
            {
                var children = nodes.Where(n => n.Year.ParentAssignmentId == team.Year.Id).ToList();
                foreach (var (period, _, level) in kpi.Quarters)
                {
                    var sum = children.Sum(c => c.Quarters.GetValueOrDefault(period.Period.Id)?.TargetValue ?? 0m);
                    await SetQuarterAsync(w, kpi, team, period, kpi.Additive ? sum : level, ct);
                }

                SetYear(w, kpi, team, kpi.Additive ? children.Sum(c => c.Year.TargetValue) : kpi.Year.New);
            }
        }

        return changedEmployees;
    }

    /// <summary>Sets one quarter of an employee or team (adding the row when it had none); true when it changed.</summary>
    private async Task<bool> SetQuarterAsync(
        Writing w, RevisionKpi kpi, RevisionEmployee owner, PeriodInfo period, decimal value, CancellationToken ct)
    {
        var row = owner.Quarters.GetValueOrDefault(period.Period.Id);
        var old = row?.TargetValue ?? 0m;
        // of a new KPI a target of 0 is written too, when it is what the department has to reach
        if (old == value && !(row is null && kpi.IsNew && kpi.Year.New == 0m))
        {
            return false;
        }

        if (row is null)
        {
            row = await NewQuarterRowAsync(owner.Year, period.Period, w.Now, ct);
            await uow.TargetAssignments.AddAsync(row, ct);
            owner.Quarters[period.Period.Id] = row;
        }

        // a quarter split into months moves the difference over its open months, in proportion to their numbers
        var months = owner.MonthsOf(period.Period.Id);
        if (!kpi.Additive)
        {
            foreach (var month in months.Where(m => kpi.Periods[m.EvaluationPeriodId].Open))
            {
                Set(w, month, value);
            }
        }
        else if (kpi.Kpi.AggregationType == KpiAggregationType.Balance)
        {
            foreach (var month in months.Where(m => kpi.Periods[m.EvaluationPeriodId].Open))
            {
                var part = (kpi.Periods[month.EvaluationPeriodId].Index - 1) % 3;
                Set(w, month, part == 2 ? value : Math.Max(month.TargetValue + KpiSplit.PartOf(value - old, part), 0m));
            }
        }
        else if (months.Count > 0)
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
                Log(w, kpi, owner, $"M{kpi.Periods[month.EvaluationPeriodId].Index}", month.TargetValue, month.TargetValue + parts[k]);
                Set(w, month, month.TargetValue + parts[k]);
            }
        }

        Set(w, row, value);
        Log(w, kpi, owner, $"Q{period.Index}", old, value);
        return true;
    }

    /// <summary>Sets the year of an employee or team; true when it changed.</summary>
    private static bool SetYear(Writing w, RevisionKpi kpi, RevisionEmployee owner, decimal value)
    {
        var old = owner.Year.TargetValue;
        if (old == value)
        {
            return false;
        }

        Set(w, owner.Year, value);
        // a first target replaces nothing on the employee's own page
        if (!kpi.IsNew)
        {
            Log(w, kpi, owner, "YEAR", old, value);
        }

        return true;
    }

    private static void Set(Writing w, TargetAssignment row, decimal value)
    {
        row.TargetValue = value;
        row.ChangeReason = w.Version.Reason;
        row.UpdatedAt = w.Now;
    }

    /// <summary>Tier 3 change log of an employee (or, for a team, of the team's department).</summary>
    private static void Log(Writing w, RevisionKpi kpi, RevisionEmployee owner, string period, decimal old, decimal value) =>
        w.Log.Add(new TargetChangeLog
        {
            Action = TargetChangeLogAction.Adjust,
            Tier = 3,
            KpiDefinitionId = kpi.Kpi.Id,
            Unit = kpi.Kpi.Unit,
            Period = period,
            OldValue = old,
            NewValue = value,
            Basis = "VERSION",
            EmployeeId = owner.Year.EmployeeId,
            DepartmentId = owner.Year.DepartmentId ?? w.DepartmentId,
            Year = w.Version.Year,
        });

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

    /// <summary>The KPIs of the department with changed quarters or years, and the employees holding each (ACTIVE year rows).</summary>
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

        Guid QuarterOf(Guid monthId) => periods.Values.First(p => p.Type == "QUARTER" && p.Index == periods[monthId].Quarter).Period.Id;

        var changedLines = ChangedLines(version, plan)
            .Where(c => c.Row is not null && c.Line.DepartmentId == departmentId
                && periods.TryGetValue(c.Line.EvaluationPeriodId, out var p) && p.Type != "MONTH")
            .ToList();
        var quarterLines = changedLines.Where(c => periods[c.Line.EvaluationPeriodId].Type == "QUARTER").ToList();
        var kpiIds = changedLines.Select(c => c.Line.KpiDefinitionId).Distinct().ToList();
        var splitIds = quarterLines.Select(c => c.Line.KpiDefinitionId).Distinct().ToList();
        // the year of a SUM KPI is the sum of its quarters, another one has a level of its own
        var kpis = await uow.KpiDefinitions.Query(false).AsNoTracking().Include(k => k.KpiGroup)
            .Where(k => kpiIds.Contains(k.Id) && (k.AggregationType != KpiAggregationType.Sum || splitIds.Contains(k.Id)))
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
                years = await NewHoldersAsync(kpi, deptYear, plan, ct);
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
            // a level may hang from the row of the same period above it, down to the employee
            var levels = new List<TargetAssignment>();
            parentIds = plan.Rows
                .Where(r => r.KpiDefinitionId == kpi.Id && r.DepartmentId == departmentId && r.EvaluationPeriodId != plan.YearPeriod.Id
                    && r.SplitDimension == TargetSplitDimension.Org)
                .Select(r => r.Id).ToList();
            while (parentIds.Count > 0)
            {
                var level = await query
                    .Where(t => t.ParentAssignmentId != null && parentIds.Contains(t.ParentAssignmentId.Value)
                        && t.SplitDimension == TargetSplitDimension.Org && t.Status == TargetAssignmentStatus.Active)
                    .ToListAsync(ct);
                levels.AddRange(level);
                parentIds = level.Where(t => t.EmployeeId == null).Select(t => t.Id).ToList();
            }

            RevisionEmployee Owner(TargetAssignment year)
            {
                var own = quarters.Where(q => q.ParentAssignmentId == year.Id).ToList();
                var ownMonths = months.Where(m => own.Any(q => q.Id == m.ParentAssignmentId)).ToList();
                foreach (var row in levels.Where(r => r.EmployeeId == year.EmployeeId && r.DepartmentId == year.DepartmentId))
                {
                    var list = periods[row.EvaluationPeriodId].Type == "QUARTER" ? own : ownMonths;
                    if (list.All(r => r.EvaluationPeriodId != row.EvaluationPeriodId))
                    {
                        list.Add(row);
                    }
                }

                return new RevisionEmployee(year, own.ToDictionary(q => q.EvaluationPeriodId), ownMonths.ToLookup(m => QuarterOf(m.EvaluationPeriodId)));
            }

            var newYear = version.Lines.FirstOrDefault(l =>
                l.KpiDefinitionId == kpi.Id && l.DepartmentId == departmentId && l.EvaluationPeriodId == plan.YearPeriod.Id);
            result.Add(new RevisionKpi(
                kpi,
                (deptYear.TargetValue, newYear?.TargetValue ?? deptYear.TargetValue),
                quarterLines.Where(c => c.Line.KpiDefinitionId == kpi.Id)
                    .Select(c => (Period: periods[c.Line.EvaluationPeriodId], Old: c.Row!.TargetValue, New: c.Line.TargetValue))
                    .OrderBy(q => q.Period.Index)
                    .ToList(),
                years.Select(Owner).ToList(),
                teams.Select(Owner).ToList(),
                periods)
            {
                IsNew = plan.IsNew(deptYear),
            });
        }

        return result;
    }

    /// <summary>VALID actuals of each employee by (KPI, quarter period): added up, or averaged for an average or ratio.</summary>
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
                    .Select(g => new
                    {
                        EmployeeId = g.Key,
                        Actual = new PlanActual(g.Sum(a => a.Value), g.Count(), g.Sum(a => a.Denominator ?? 1m), g.Sum(a => a.Denominator ?? 0m)),
                    })
                    .ToListAsync(ct);
                foreach (var t in totals)
                {
                    if (t.Actual.Actual(kpi.Kpi) is { } achieved)
                    {
                        result[(kpi.Kpi.Id, t.EmployeeId, period.Period.Id)] = achieved;
                    }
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
        var kpis = await uow.KpiDefinitions.Query(false).AsNoTracking().Include(k => k.KpiGroup)
            .Where(k => kpiIds.Contains(k.Id))
            .ToDictionaryAsync(k => k.Id, ct);
        return changed
            .OrderBy(c => kpis[c.Line.KpiDefinitionId].Code).ThenBy(c => periods[c.Line.EvaluationPeriodId].Period.StartDate)
            .ThenByDescending(c => periods[c.Line.EvaluationPeriodId].Period.EndDate)
            .Select(c => new TargetPlanVersionChangeDto(
                c.Line.KpiDefinitionId, kpis[c.Line.KpiDefinitionId].Code, kpis[c.Line.KpiDefinitionId].Unit, department.Id, department.Name,
                periods[c.Line.EvaluationPeriodId].Period.Code, c.Row!.TargetValue, c.Line.TargetValue)
            {
                IsNew = plan.IsNew(c.Row),
                KpiName = kpis[c.Line.KpiDefinitionId].Name,
                GroupName = kpis[c.Line.KpiDefinitionId].KpiGroup.Name,
            })
            .ToList();
    }

    // ---------------------------------------------------------------- split

    private static List<EmployeeRevisionEmployeeDto> EmployeeDtos(
        RevisionKpi kpi, Dictionary<(Guid Kpi, Guid Employee, Guid Period), decimal> achieved, List<TargetPlanVersionEmployeeLine> lines)
    {
        var current = kpi.Employees.Select(e => kpi.Quarters.Select(q => kpi.CurrentOf(e, q.Period.Period.Id)).ToList()).ToList();
        var suggested = kpi.Quarters.Select((q, i) => kpi.Additive
            ? Suggest(
                kpi.Kpi, q.New, current.Select(c => c[i]).ToList(), kpi.Employees.Select(e => kpi.ClosedOf(e, q.Period.Period.Id)).ToList())
            : current.Select(c => Follow(kpi.Kpi.Direction, c[i], q.Old, q.New)).ToList()).ToList();
        return kpi.Employees.Select((e, row) =>
        {
            var employeeId = e.Year.EmployeeId!.Value;
            var confirmed = kpi.Quarters
                .Select(q => lines.FirstOrDefault(l => l.KpiDefinitionId == kpi.Kpi.Id && l.EmployeeId == employeeId && l.EvaluationPeriodId == q.Period.Period.Id)?.TargetValue)
                .ToList();
            return new EmployeeRevisionEmployeeDto(
                employeeId, e.Year.Employee?.EmployeeCode ?? string.Empty, e.Year.Employee?.FullName ?? string.Empty,
                e.Year.TargetValue,
                kpi.Additive ? e.Year.TargetValue : Follow(kpi.Kpi.Direction, e.Year.TargetValue, kpi.Year.Old, kpi.Year.New),
                current[row],
                kpi.Quarters.Select(q => achieved.TryGetValue((kpi.Kpi.Id, employeeId, q.Period.Period.Id), out var done)
                    ? done
                    : kpi.Kpi.AggregationType == KpiAggregationType.Sum ? 0m : (decimal?)null).ToList(),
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

    /// <summary>
    /// Where an employee's level goes when the department's does: with it, unless they already had to reach more (as long
    /// as that is still not easier than the department) or were let off with less by the branch manager.
    /// </summary>
    private static decimal Follow(KpiDirection direction, decimal current, decimal old, decimal level) =>
        current != old && (TargetValueRules.IsEasier(direction, current, old) || !TargetValueRules.IsEasier(direction, current, level))
            ? current
            : level;

    /// <summary>Every employee of every changed KPI needs a value per changed quarter, adding up to (or not easier than) the new number.</summary>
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
                var (period, old, value) = kpi.Quarters[i];
                var sum = kpiRows.Sum(r => r.Values[i]);
                if (kpi.Additive && sum != value)
                {
                    throw new ValidationException(
                        $"KPI {kpi.Kpi.Code} {period.Period.Code}: tổng nhân viên ({sum:0.####}) phải bằng số mới của phòng ({value:0.####}).");
                }

                foreach (var row in kpiRows)
                {
                    var employee = kpi.Employees.Single(e => e.Year.EmployeeId == row.EmployeeId);
                    if (!kpi.Additive)
                    {
                        EnsureLevel(kpi, employee, period, row.Values[i], old, value);
                        continue;
                    }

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
                    CurrentValue = kpi.CurrentOf(kpi.Employees.Single(e => e.Year.EmployeeId == r.EmployeeId), period.Period.Id),
                }));
            }
        }

        return lines;
    }

    /// <summary>Nobody gets an average or ratio easier than the department, except who keeps what the branch manager approved.</summary>
    private static void EnsureLevel(RevisionKpi kpi, RevisionEmployee employee, PeriodInfo period, decimal value, decimal old, decimal level)
    {
        TargetValueRules.EnsureValid(kpi.Kpi, value);
        var current = kpi.CurrentOf(employee, period.Period.Id);
        var approved = value == current && TargetValueRules.IsEasier(kpi.Kpi.Direction, current, old);
        if (!approved && TargetValueRules.IsEasier(kpi.Kpi.Direction, value, level))
        {
            throw new ValidationException(
                $"KPI {kpi.Kpi.Code} {period.Period.Code}: chỉ tiêu của {employee.Year.Employee?.FullName} ({value:0.####}) "
                + $"{(value < level ? "thấp" : "cao")} hơn chỉ tiêu phòng ({level:0.####}).");
        }
    }
}
