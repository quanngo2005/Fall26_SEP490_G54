using G54.BLL.Common;
using G54.BLL.Common.Constants;
using G54.BLL.Common.Exceptions;
using G54.BLL.Common.Extensions;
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
        var plan = await LoadPlanAsync(version, false, cancellationToken);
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
                periods[c.Line.EvaluationPeriodId].Period.Code, c.Row!.TargetValue, c.Line.TargetValue)
            { IsNew = plan.IsNew(c.Row) })
            .ToList();

        var employees = new List<TargetPlanVersionEmployeeImpactDto>();
        foreach (var (line, row) in changed.Where(c => c.Line.DepartmentId is not null))
        {
            employees.AddRange(await EmployeeImpactAsync(plan, line, row!, kpis[line.KpiDefinitionId], periods[line.EvaluationPeriodId], cancellationToken));
        }

        return new TargetPlanVersionImpactDto(departments, employees);
    }

    /// <summary>
    /// The employees' targets of one changed department period, split anew in proportion to their current ones (or
    /// following the level of an average or ratio), with what each already achieved in the period. Who keeps the same
    /// number after rounding is left out.
    /// </summary>
    private async Task<List<TargetPlanVersionEmployeeImpactDto>> EmployeeImpactAsync(
        PlanRows plan, TargetPlanVersionLine line, TargetAssignment row, KpiDefinition kpi, PeriodInfo period, CancellationToken ct)
    {
        if (plan.Find(kpi.Id, line.DepartmentId, plan.YearPeriod.Id) is not { } deptYear)
        {
            return [];
        }

        // every ORG row below the department-year (teams, then employees), then their rows of the period; a level may hang
        // from the department's row of that period
        var all = new List<TargetAssignment>();
        var parentIds = new List<Guid> { deptYear.Id, row.Id };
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

        static decimal? Percent(decimal actual, decimal target) => target > 0 ? Math.Round(actual / target * 100, 1) : null;
        TargetPlanVersionEmployeeImpactDto Impact(TargetAssignment r, decimal value, decimal actual, bool additive) => new(
            r.EmployeeId!.Value, r.Employee?.EmployeeCode ?? string.Empty, r.Employee?.FullName ?? string.Empty,
            line.DepartmentId!.Value, kpi.Id, kpi.Code, period.Period.Code,
            r.TargetValue, value, actual, additive ? Percent(actual, r.TargetValue) : null, additive ? Percent(actual, value) : null,
            additive && value < actual);

        if (!kpi.AggregationType.IsSplit())
        {
            return employeeRows.Select(r => Impact(r, Follow(kpi.Direction, r.TargetValue, row.TargetValue, line.TargetValue), 0m, false))
                .Where(e => e.OldValue != e.NewValue).ToList();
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

        return employeeRows.Select((r, i) => Impact(r, newValues[i], achievedByEmployee.GetValueOrDefault(r.EmployeeId!.Value), kpi.AggregationType == KpiAggregationType.Sum))
            .Where(e => e.OldValue != e.NewValue).ToList();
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

        var documentNumber = string.IsNullOrWhiteSpace(request.DocumentNumber) ? null : request.DocumentNumber.Trim();
        if (documentNumber?.Length > MaxDocumentNumberLength)
        {
            throw new ValidationException($"Số văn bản tối đa {MaxDocumentNumberLength} ký tự.");
        }

        if (request.DocumentDate > clock.GetBusinessToday())
        {
            throw new ValidationException("Ngày ban hành không được sau hôm nay.");
        }

        var version = await LoadVersionAsync(versionId, userId, true, cancellationToken);
        if (version.Status != TargetPlanVersionStatuses.Draft)
        {
            throw new ConflictException("Chỉ áp dụng được phiên bản nháp.", ErrorCodes.TargetInvalidState);
        }

        var plan = await LoadPlanAsync(version, true, cancellationToken);
        var changed = ChangedLines(version, plan).Where(c => c.Row is not null).ToList();
        if (changed.Count == 0)
        {
            throw new ValidationException("Phiên bản chưa có thay đổi nào so với kế hoạch đang áp dụng.");
        }

        await EnsureNewCompleteAsync(version, plan, cancellationToken);
        await EnsureChangesOpenAsync(version, plan, cancellationToken);
        var kpiIds = changed.Select(c => c.Line.KpiDefinitionId).Distinct().ToList();
        var kpis = await uow.KpiDefinitions.Query(false).AsNoTracking().Where(k => kpiIds.Contains(k.Id)).ToListAsync(cancellationToken);
        var kind = KindOf(changed, kpis, plan.YearPeriod.Id)!;
        if (request.ReasonType is null || !TargetPlanVersionReasons.Of(kind).Contains(request.ReasonType))
        {
            throw new ValidationException(kind == TargetPlanVersionKinds.Branch
                ? "Chỉ tiêu chi nhánh thay đổi: chọn lý do Theo văn bản ban hành hoặc Sửa sai sót."
                : "Cần chọn lý do điều chỉnh.");
        }

        var waiting = ChangedDepartments(changed);
        var now = DateTimeOffset.UtcNow;
        version.ReasonType = request.ReasonType;
        version.Reason = reason;
        version.DocumentNumber = documentNumber;
        version.DocumentDate = request.DocumentDate;
        version.UpdatedAt = now;
        version.UpdatedBy = userId;

        if (waiting.Count > 0)
        {
            // every changed department confirms first (DM side); nothing changes yet
            version.Status = TargetPlanVersionStatuses.PendingDm;
            foreach (var departmentId in waiting)
            {
                db.TargetPlanVersionDepartments.Add(new TargetPlanVersionDepartment { VersionId = version.Id, DepartmentId = departmentId });
            }

            await db.SaveChangesAsync(cancellationToken);
            await NotifyManagersAsync(waiting, version, userId, "BM đổi chỉ tiêu, cần xác nhận", cancellationToken);
            return await ToDetailAsync(version, plan, cancellationToken);
        }

        // only numbers no department holds
        await uow.ExecuteInTransactionAsync(ct => WriteVersionAsync(version, plan, changed, [], userId, now, ct), cancellationToken);
        return await GetAsync(version.Id, userId, cancellationToken);
    }

    /// <summary>
    /// Writes the changed branch and department numbers of a version over the targets in effect (with change log), marks
    /// it APPLIED and the previous one SUPERSEDED. <paramref name="log"/> already holds what was changed below them. Runs
    /// inside the caller's transaction; saves everything at once.
    /// </summary>
    private async Task WriteVersionAsync(
        TargetPlanVersion version, PlanRows plan, List<(TargetPlanVersionLine Line, TargetAssignment? Row)> changed,
        List<TargetChangeLog> log, Guid userId, DateTimeOffset now, CancellationToken ct)
    {
        var periodCodes = await PeriodCodesAsync(plan, ct);
        var kpiIds = changed.Select(c => c.Line.KpiDefinitionId).ToHashSet();
        var units = await uow.KpiDefinitions.Query(false).AsNoTracking().Where(k => kpiIds.Contains(k.Id)).ToDictionaryAsync(k => k.Id, k => k.Unit, ct);
        await SaveNewRowsAsync(plan, changed.Select(c => c.Row!), now, ct);
        foreach (var (line, row) in changed)
        {
            log.Add(new TargetChangeLog
            {
                Action = TargetChangeLogAction.Adjust,
                Tier = line.DepartmentId is null ? 1 : 2,
                KpiDefinitionId = line.KpiDefinitionId,
                Unit = units.GetValueOrDefault(line.KpiDefinitionId, string.Empty),
                Period = periodCodes.GetValueOrDefault(line.EvaluationPeriodId, "YEAR"),
                OldValue = plan.IsNew(row!) ? null : row!.TargetValue,
                NewValue = line.TargetValue,
                Basis = TargetValueSources.User,
                DepartmentId = line.DepartmentId ?? plan.BranchId,
                Year = version.Year,
            });
            row!.TargetValue = line.TargetValue;
            row.ChangeReason = version.Reason;
            row.UpdatedAt = now;
        }

        var previous = await db.TargetPlanVersions
            .Where(v => v.BranchId == version.BranchId && v.Year == version.Year && v.Status == TargetPlanVersionStatuses.Applied)
            .ToListAsync(ct);
        previous.ForEach(v => v.Status = TargetPlanVersionStatuses.Superseded);
        version.Status = TargetPlanVersionStatuses.Applied;
        version.AppliedAt = now;
        version.AppliedBy = userId;
        await changeLog.LogAllAsync(userId, log, ct);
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
                        departmentId));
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
