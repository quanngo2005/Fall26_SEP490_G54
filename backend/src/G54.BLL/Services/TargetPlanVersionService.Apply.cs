using G54.BLL.Common;
using G54.BLL.Common.Constants;
using G54.BLL.Common.Exceptions;
using G54.BLL.Dtos.TargetAllocation;
using G54.DAL.Entities;
using Microsoft.EntityFrameworkCore;

namespace G54.BLL.Services;

/// <summary>Impact preview and applying a version.</summary>
public sealed partial class TargetPlanVersionService
{
    // ---------------------------------------------------------------- impact

    public async Task<TargetPlanVersionImpactDto> GetImpactAsync(Guid versionId, Guid userId, CancellationToken cancellationToken)
    {
        var version = await LoadVersionAsync(versionId, userId, false, cancellationToken);
        var plan = await LoadPlanAsync(version.BranchId, version.Year, false, cancellationToken);
        var periods = (await LoadPeriodsAsync(plan.YearPeriod, cancellationToken)).ToDictionary(p => p.Period.Id);
        var kpis = await uow.KpiDefinitions.Query(false).AsNoTracking()
            .Where(k => version.Lines.Select(l => l.KpiDefinitionId).Contains(k.Id))
            .ToDictionaryAsync(k => k.Id, cancellationToken);
        var names = plan.Departments.ToDictionary(d => d.Id, d => d.Name);
        var changed = ChangedLines(version, plan).Where(c => c.Row is not null).ToList();

        var departments = changed
            .Select(c => new TargetPlanVersionChangeDto(
                c.Line.KpiDefinitionId, kpis[c.Line.KpiDefinitionId].Code, kpis[c.Line.KpiDefinitionId].Unit, c.Line.DepartmentId,
                c.Line.DepartmentId is { } d ? names.GetValueOrDefault(d, d.ToString()) : "Chi nhánh",
                periods[c.Line.EvaluationPeriodId].Period.Code, c.Row!.TargetValue, c.Line.TargetValue))
            .ToList();

        var employees = new List<TargetPlanVersionEmployeeImpactDto>();
        foreach (var (line, row) in changed.Where(c => c.Line.DepartmentId is not null
            && kpis[c.Line.KpiDefinitionId].AggregationType == KpiAggregationType.Sum))
        {
            employees.AddRange(await EmployeeImpactAsync(plan, line, row!, kpis[line.KpiDefinitionId], periods[line.EvaluationPeriodId], cancellationToken));
        }

        return new TargetPlanVersionImpactDto(departments, employees);
    }

    /// <summary>
    /// The employees' targets of one changed department period, split anew in proportion to their current ones, with
    /// what each already achieved in the period.
    /// </summary>
    private async Task<List<TargetPlanVersionEmployeeImpactDto>> EmployeeImpactAsync(
        PlanRows plan, TargetPlanVersionLine line, TargetAssignment row, KpiDefinition kpi, PeriodInfo period, CancellationToken ct)
    {
        var deptYear = plan.Rows.FirstOrDefault(r => r.KpiDefinitionId == kpi.Id && r.DepartmentId == line.DepartmentId
            && r.SplitDimension == TargetSplitDimension.Org);
        if (deptYear is null)
        {
            return [];
        }

        // every ORG row below the department-year (teams, then employees), then their rows of the period
        var all = new List<TargetAssignment>();
        var parentIds = new List<Guid> { deptYear.Id };
        while (parentIds.Count > 0)
        {
            var level = await uow.TargetAssignments.Query(false).AsNoTracking()
                .Include(t => t.Employee)
                .Where(t => t.ParentAssignmentId != null && parentIds.Contains(t.ParentAssignmentId.Value)
                    && t.Status == TargetAssignmentStatus.Active)
                .ToListAsync(ct);
            all.AddRange(level);
            parentIds = level.Select(r => r.Id).ToList();
        }

        var employeeRows = all.Where(r => r.EmployeeId is not null && r.EvaluationPeriodId == period.Period.Id).ToList();
        if (employeeRows.Count == 0)
        {
            return [];
        }

        var current = employeeRows.Select(r => Math.Max(r.TargetValue, 0m)).ToList();
        var weights = current.Sum() > 0 ? current : employeeRows.Select(_ => 1m).ToList();
        var newValues = SuggestionMath.DistributeByShare(
            line.TargetValue, weights, line.TargetValue == Math.Floor(line.TargetValue) ? 1m : 0m,
            SuggestionRoundingMode.Nearest, SuggestionRemainderMethod.LargestRemainder);
        var employeeIds = employeeRows.Select(r => r.EmployeeId!.Value).ToList();
        var rows = await uow.ActualProgresses.Query(false).AsNoTracking()
            .Where(a => a.Status == ActualProgressStatus.Valid
                && a.TargetAssignment.KpiDefinitionId == kpi.Id
                && a.TargetAssignment.EmployeeId != null && employeeIds.Contains(a.TargetAssignment.EmployeeId.Value)
                && a.ProgressDate >= period.Period.StartDate && a.ProgressDate <= period.Period.EndDate)
            .Select(a => new DistinctProgressRow(a.Id, a.TargetAssignment.EmployeeId!.Value, a.Value))
            .ToListAsync(ct);
        // EX06B: an employee's distinct customers in the quarter; other KPIs keep the sum (this path serves SUM KPIs).
        var cifs = KpiDistinctCustomerReader.Applies(kpi)
            ? await KpiDistinctCustomerReader.LoadAsync(uow.Repository<WorkResultItem>().Query(false), rows, ct)
            : null;
        var achievedByEmployee = new Dictionary<Guid, decimal>();
        foreach (var group in rows.GroupBy(a => a.EmployeeId))
        {
            var value = cifs is null ? group.Sum(a => a.Value)
                : KpiDistinctCustomerReader.Count(group.ToList(), cifs, period.Period.Status == PeriodStatus.Closed).Actual.Actual;
            if (value is { } v)
            {
                achievedByEmployee[group.Key] = v;
            }
        }

        static decimal? Percent(decimal actual, decimal target) => target > 0 ? Math.Round(actual / target * 100, 1) : null;
        return employeeRows.Select((r, i) =>
        {
            var actual = achievedByEmployee.GetValueOrDefault(r.EmployeeId!.Value);
            return new TargetPlanVersionEmployeeImpactDto(
                r.EmployeeId!.Value, r.Employee?.EmployeeCode ?? string.Empty, r.Employee?.FullName ?? string.Empty,
                line.DepartmentId!.Value, kpi.Id, kpi.Code, period.Period.Code,
                r.TargetValue, newValues[i], actual, Percent(actual, r.TargetValue), Percent(actual, newValues[i]),
                newValues[i] < actual);
        }).ToList();
    }

    // ---------------------------------------------------------------- apply

    public async Task<TargetPlanVersionDetailDto> ApplyAsync(
        Guid versionId, ApplyTargetPlanVersionRequest request, Guid userId, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        var reason = request.Reason?.Trim();
        if (string.IsNullOrEmpty(reason) || reason.Length > MaxReasonLength)
        {
            throw new ValidationException($"Lý do là bắt buộc, tối đa {MaxReasonLength} ký tự.");
        }

        var version = await LoadVersionAsync(versionId, userId, true, cancellationToken);
        if (version.Status != TargetPlanVersionStatuses.Draft)
        {
            throw new ConflictException("Chỉ áp dụng được phiên bản nháp.", ErrorCodes.TargetInvalidState);
        }

        var plan = await LoadPlanAsync(version.BranchId, version.Year, true, cancellationToken);
        var changed = ChangedLines(version, plan).Where(c => c.Row is not null).ToList();
        if (changed.Count == 0)
        {
            throw new ValidationException("Phiên bản chưa có thay đổi nào so với kế hoạch đang áp dụng.");
        }

        await EnsureChangesOpenAsync(version, plan, cancellationToken);
        var changedDepartments = changed.Where(c => c.Line.DepartmentId is not null).Select(c => c.Line.DepartmentId!.Value).Distinct().ToList();
        var waiting = await DepartmentsToConfirmAsync(changed, plan, cancellationToken);
        var now = DateTimeOffset.UtcNow;
        version.Reason = reason;
        version.UpdatedAt = now;
        version.UpdatedBy = userId;

        if (waiting.Count > 0)
        {
            // the departments that split their targets to employees confirm first (DM side); nothing changes yet
            version.Status = TargetPlanVersionStatuses.PendingDm;
            foreach (var departmentId in waiting)
            {
                db.TargetPlanVersionDepartments.Add(new TargetPlanVersionDepartment { VersionId = version.Id, DepartmentId = departmentId });
            }

            await db.SaveChangesAsync(cancellationToken);
            await NotifyManagersAsync(waiting, version, userId, "BM đổi chỉ tiêu, cần chia lại", cancellationToken);
            return await ToDetailAsync(version, plan, cancellationToken);
        }

        await uow.ExecuteInTransactionAsync(ct => WriteVersionAsync(version, plan, changed, userId, now, ct), cancellationToken);

        await NotifyManagersAsync(changedDepartments, version, userId, "BM đã điều chỉnh chỉ tiêu phòng", cancellationToken);
        return await GetAsync(version.Id, userId, cancellationToken);
    }

    /// <summary>
    /// Writes the changed branch and department numbers of a version over the targets in effect (with change log), marks
    /// it APPLIED and the previous one SUPERSEDED. Runs inside the caller's transaction; saves.
    /// </summary>
    private async Task WriteVersionAsync(
        TargetPlanVersion version, PlanRows plan, List<(TargetPlanVersionLine Line, TargetAssignment? Row)> changed,
        Guid userId, DateTimeOffset now, CancellationToken ct)
    {
        var periodCodes = await PeriodCodesAsync(plan, ct);
        foreach (var (line, row) in changed)
        {
            var old = row!.TargetValue;
            row.TargetValue = line.TargetValue;
            row.ChangeReason = version.Reason;
            row.UpdatedAt = now;
            await changeLog.LogAsync(
                userId, TargetChangeLogAction.Adjust, tier: line.DepartmentId is null ? 1 : 2, kpiId: line.KpiDefinitionId,
                unit: row.KpiDefinition?.Unit ?? string.Empty, period: periodCodes.GetValueOrDefault(line.EvaluationPeriodId, "YEAR"),
                oldValue: old, newValue: line.TargetValue, basis: TargetValueSources.User,
                departmentId: line.DepartmentId ?? plan.BranchId, year: version.Year, cancellationToken: ct);
        }

        var previous = await db.TargetPlanVersions
            .Where(v => v.BranchId == version.BranchId && v.Year == version.Year && v.Status == TargetPlanVersionStatuses.Applied)
            .ToListAsync(ct);
        previous.ForEach(v => v.Status = TargetPlanVersionStatuses.Superseded);
        version.Status = TargetPlanVersionStatuses.Applied;
        version.AppliedAt = now;
        version.AppliedBy = userId;
        await uow.SaveChangesAsync(ct);
    }

    /// <summary>The change log names a period YEAR, Q1-Q4 or M1-M12.</summary>
    private async Task<Dictionary<Guid, string>> PeriodCodesAsync(PlanRows plan, CancellationToken ct) =>
        (await LoadPeriodsAsync(plan.YearPeriod, ct)).ToDictionary(
            p => p.Period.Id,
            p => p.Type switch { "YEAR" => "YEAR", "QUARTER" => $"Q{p.Index}", _ => $"M{p.Index}" });

    /// <summary>Best effort: a department with no resolvable manager is skipped, never blocking the version.</summary>
    private async Task NotifyManagersAsync(IEnumerable<Guid> departmentIds, TargetPlanVersion version, Guid userId, string title, CancellationToken ct)
    {
        var drafts = new List<NotificationDraft>();
        foreach (var departmentId in departmentIds)
        {
            try
            {
                var detail = await departmentService.GetDepartmentAsync(userId, departmentId, ct);
                if (detail.Manager is not null)
                {
                    drafts.Add(new NotificationDraft(
                        detail.Manager.Id,
                        NotificationType.TargetRevised,
                        title,
                        $"Kế hoạch năm {version.Year}, phiên bản #{version.Number} \"{version.Name}\": {version.Reason}",
                        NotificationSeverity.Important,
                        NotificationRelatedType.Target,
                        null));
                }
            }
            catch (Exception ex) when (ex is NotFoundException or ForbiddenException)
            {
                // best effort: the version stands whether or not the manager can be told
            }
        }

        if (drafts.Count > 0)
        {
            await notifier.TryPublishAsync(drafts, ct);
        }
    }
}
