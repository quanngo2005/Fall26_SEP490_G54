using System.Text.Json;
using G54.BLL.Common;
using G54.BLL.Common.Constants;
using G54.BLL.Common.Exceptions;
using G54.BLL.Common.Extensions;
using G54.BLL.Common.Validation;
using G54.BLL.Dtos.TargetAllocation;
using G54.DAL;
using G54.DAL.Entities;
using G54.DAL.Uow;
using Microsoft.EntityFrameworkCore;

namespace G54.BLL.Services;

/// <summary>
/// Employee plan of a department (docs/api/TARGET_ALLOCATION_CONTRACT.md, "Employee plan"). Works on the tier-3 rows
/// under the department-year rows: employee-year (ORG, employee) and employee-quarter (PERIOD). Drafts are flexible:
/// totals may differ from the department number; <c>POST /{deptYearId}/publish-employees</c> enforces the sums.
/// </summary>
public sealed partial class EmployeePlanService(
    IUnitOfWork uow, AppDbContext db, IPermissionService permissions, ITargetChangeLogService changeLog, TimeProvider? time = null) : IEmployeePlanService
{
    private readonly TimeProvider clock = time ?? TimeProvider.System;

    private static readonly YearPlanValueDto NoValue = new(null, null);

    private const int HistoryDepth = 2;

    private static bool IsAdditive(KpiDefinition kpi) => kpi.AggregationType == KpiAggregationType.Sum;

    private static KpiAggregationType AggregationOf(EmployeePlanKpiDto kpi) =>
        EnumApiFormat.ParseRequiredEnum<KpiAggregationType>(kpi.AggregationType, nameof(kpi.AggregationType));

    private static List<int> HistoryYears(int year) => Enumerable.Range(year - HistoryDepth, HistoryDepth).ToList();

    // ---------------------------------------------------------------- read

    public async Task<IReadOnlyList<EmployeePlanSummaryDto>> ListAsync(Guid departmentId, Guid userId, CancellationToken cancellationToken)
    {
        await LoadDepartmentAsync(departmentId, userId, cancellationToken);
        var rowYears = await uow.TargetAssignments.Query(false)
            .AsNoTracking()
            .Where(t => t.DepartmentId == departmentId
                && t.SplitDimension == TargetSplitDimension.Org
                && t.EmployeeId == null
                && t.ParentAssignmentId != null
                && t.ValueSource != TargetValueSources.Empty
                && t.Status != TargetAssignmentStatus.Superseded
                && t.EvaluationPeriod.PeriodType == PeriodType.Year)
            .Select(t => t.EvaluationPeriod.StartDate.Year)
            .Distinct()
            .ToListAsync(cancellationToken);
        var versions = await db.EmployeePlanDrafts.AsNoTracking()
            .Where(d => !d.IsDeleted && d.DepartmentId == departmentId)
            .GroupBy(d => d.Year)
            .Select(g => new { Year = g.Key, Count = g.Count(), UpdatedAt = g.Max(d => d.UpdatedAt ?? d.CreatedAt) })
            .ToDictionaryAsync(g => g.Year, cancellationToken);
        var revisions = await db.TargetPlanVersionDepartments.AsNoTracking()
            .Where(d => d.DepartmentId == departmentId && d.Version.Status == TargetPlanVersionStatuses.PendingDm && !d.Version.IsDeleted)
            .Select(d => new { d.Version.Year, Dto = new EmployeePlanRevisionSummaryDto(d.VersionId, d.Version.Number, d.Version.Name, d.Version.ReasonType, d.Version.Reason, d.Status) })
            .ToDictionaryAsync(d => d.Year, d => d.Dto, cancellationToken);

        var result = new List<EmployeePlanSummaryDto>();
        foreach (var year in rowYears.Union(versions.Keys).OrderByDescending(y => y))
        {
            var plan = await BuildAsync(departmentId, year, cancellationToken);
            var version = versions.GetValueOrDefault(year);
            var updated = plan.UpdatedAt;
            if (version is not null && (updated is null || version.UpdatedAt > updated))
            {
                updated = version.UpdatedAt;
            }

            var dto = plan.Dto;
            var status = dto.Status == "NONE" && version is not null ? "DRAFT" : dto.Status;
            result.Add(new EmployeePlanSummaryDto(
                year, dto.DepartmentStatus, status, dto.AnchorDeptYearId, dto.Kpis.Count,
                dto.Kpis.Count(YearDone), dto.Kpis.Count(QuarterDone), version?.Count ?? 0,
                dto.Kpis.Any(DepartmentChanged), updated)
            {
                Revision = revisions.GetValueOrDefault(year),
            });
        }

        return result;
    }

    public async Task<EmployeePlanDto> GetAsync(Guid departmentId, int year, Guid userId, CancellationToken cancellationToken)
    {
        await LoadDepartmentAsync(departmentId, userId, cancellationToken);
        var plan = await BuildAsync(departmentId, year, cancellationToken);
        if (plan.Dto.Status == "NONE" && await HasDraftsAsync(departmentId, year, cancellationToken))
        {
            return plan.Dto with { Status = "DRAFT" };
        }

        return plan.Dto;
    }

    /// <summary>
    /// Employees with a number are the ones assigned the KPI (empty, or 0 on a SUM KPI, means not assigned). The year is
    /// done when someone is assigned and, for a split KPI, the assigned numbers add up to the department year; for another
    /// KPI, nobody has it easier than the department before the branch manager approved that.
    /// </summary>
    internal static bool YearDone(EmployeePlanKpiDto kpi)
    {
        var assigned = Assigned(kpi).ToList();
        if (!AggregationOf(kpi).IsSplit())
        {
            return assigned.Count > 0
                && (kpi.Status == "ACTIVE" || !assigned.Any(e => TargetValueRules.IsEasier(
                    EnumApiFormat.ParseRequiredEnum<KpiDirection>(kpi.Direction, nameof(kpi.Direction)), e.Year.Value!.Value, kpi.Department.Year)));
        }

        return assigned.Sum(e => e.Year.Value ?? 0m) == kpi.Department.Year
            && (assigned.Count > 0 || kpi.Department.Year == 0);
    }

    /// <summary>
    /// The year is done and every assigned employee's 4 quarters match their year (the rule publishing checks). Once sent,
    /// someone who received the KPI during the year has no number for the quarters before.
    /// </summary>
    internal static bool QuarterDone(EmployeePlanKpiDto kpi)
    {
        var assigned = Assigned(kpi).ToList();
        if (!YearDone(kpi) || (kpi.Status != "ACTIVE" && assigned.Any(e => e.Quarters.Any(q => q.Value is null))))
        {
            return false;
        }

        var aggregation = AggregationOf(kpi);
        if (!aggregation.IsSplit())
        {
            // a level that was sent may differ by quarter: changed from a later one
            return kpi.Status == "ACTIVE" || assigned.All(e => e.Quarters.All(q => q.Value == e.Year.Value));
        }

        return assigned.All(e => aggregation.Total(e.Quarters.Select(q => q.Value ?? 0m)) == e.Year.Value);
    }

    // 0 means "not assigned" only on a split KPI where more is better; on a lower-is-better KPI 0 is a real target
    private static IEnumerable<EmployeePlanCellDto> Assigned(EmployeePlanKpiDto kpi) =>
        kpi.Employees.Where(e => e.Year.Value is not null
            && (e.Year.Value != 0
                || !AggregationOf(kpi).IsSplit()
                || kpi.Direction != KpiDirection.HigherBetter.ToEnumString()));

    /// <summary>The BM changed the department number after publishing and the employee total of a split KPI no longer equals it.</summary>
    internal static bool DepartmentChanged(EmployeePlanKpiDto kpi) =>
        kpi.Department.PreviousValue is not null
        && AggregationOf(kpi).IsSplit()
        && kpi.Employees.Any(e => e.Year.Value is not null)
        && kpi.Employees.Sum(e => e.Year.Value ?? 0m) != kpi.Department.Year;

    private sealed record BuiltPlan(EmployeePlanDto Dto, DateTimeOffset? UpdatedAt);

    private async Task<BuiltPlan> BuildAsync(Guid departmentId, int year, CancellationToken ct)
    {
        var department = await uow.Departments.Query(false).AsNoTracking().FirstAsync(d => d.Id == departmentId, ct);
        var yearPeriod = await uow.EvaluationPeriods.GetYearAsync(year, ct);
        if (yearPeriod is null)
        {
            return new BuiltPlan(new EmployeePlanDto(department.Id, department.Code, department.Name, year, "NONE", "NONE", null, HistoryYears(year), [], []), null);
        }

        var data = await LoadPlanDataAsync(departmentId, yearPeriod, false, ct);
        var acks = await uow.EmployeeTargetAcks.Query(false)
            .AsNoTracking()
            .Where(a => a.Year == year && data.AllEmployeeIds.Contains(a.EmployeeId))
            .ToDictionaryAsync(a => a.EmployeeId, a => a.Status, ct);
        var previousIds = data.DeptYears.Where(r => r.PreviousVersionId is not null).Select(r => r.PreviousVersionId!.Value).ToList();
        var previousValues = await uow.TargetAssignments.Query(false)
            .AsNoTracking()
            .Where(t => previousIds.Contains(t.Id))
            .ToDictionaryAsync(t => t.Id, t => t.TargetValue, ct);
        var historyYears = HistoryYears(year);
        var history = await LoadHistoryAsync(departmentId, historyYears, data, ct);
        var secondary = await LoadSecondaryAsync(data.DeptYears.Select(d => d.Id).ToList(), false, ct);

        var kpis = new List<EmployeePlanKpiDto>();
        foreach (var deptYear in data.DeptYears)
        {
            var kpi = deptYear.KpiDefinition;
            var additive = kpi.AggregationType.IsSplit();
            var deptQuarters = data.QuarterPeriods
                .Select(q => additive ? data.QuarterOf(deptYear.Id, q.Id)?.TargetValue ?? 0m : deptYear.TargetValue)
                .ToList();
            var empYears = data.EmployeeYearsOf(deptYear.Id);
            var cells = data.Holders(deptYear).Select(employee =>
            {
                var empYear = empYears.FirstOrDefault(r => r.EmployeeId == employee.Id);
                var quarters = data.QuarterPeriods.Select(q =>
                    empYear is null ? NoValue : Value(data.QuarterOf(empYear.Id, q.Id))).ToList();
                return new EmployeePlanCellDto(employee.Id, Value(empYear), quarters, history.For(kpi, employee.Id, historyYears))
                {
                    Secondary = SecondaryOf(secondary, deptYear.Id, employee.Id, data.QuarterPeriods),
                    Responsible = data.Eligible[kpi.Id].Any(e => e.Id == employee.Id),
                };
            }).ToList();
            var status = empYears.Any(r => r.Status == TargetAssignmentStatus.Active) ? "ACTIVE" : empYears.Count > 0 ? "DRAFT" : "NONE";
            decimal? previousValue = deptYear.PreviousVersionId is { } prev && previousValues.TryGetValue(prev, out var pv) ? pv : null;
            kpis.Add(new EmployeePlanKpiDto(
                kpi.Id, kpi.Code, kpi.Name, kpi.Unit, kpi.AggregationType.ToEnumString(), kpi.Direction.ToEnumString(),
                kpi.KpiGroup.Code, kpi.KpiGroup.Name, deptYear.Id, deptYear.Status.ToEnumString(), status,
                new EmployeePlanDepartmentDto(deptYear.TargetValue, deptQuarters, previousValue, previousValue is null ? null : deptYear.CreatedAt),
                history.For(kpi, null, historyYears), cells));
        }

        var departmentStatus = data.DeptYears.Count == 0 ? "NONE"
            : data.DeptYears.All(r => r.Status == TargetAssignmentStatus.Closed) ? "CLOSED"
            : data.DeptYears.All(r => r.Status is TargetAssignmentStatus.Active or TargetAssignmentStatus.Closed) ? "ACTIVE"
            : "DRAFT";
        var anyRows = data.EmployeeYears.Count > 0;
        var sent = data.EmployeeYears.Any(r => r.Status == TargetAssignmentStatus.Active) || (anyRows && acks.Count > 0);
        var planStatus = sent ? "SENT" : anyRows ? "DRAFT" : "NONE";
        var anchor = data.DeptYears.FirstOrDefault(r => r.Status == TargetAssignmentStatus.Active)?.Id ?? data.DeptYears.FirstOrDefault()?.Id;
        var employees = data.Employees
            .Select(e => new EmployeePlanEmployeeDto(e.Id, e.EmployeeCode, e.FullName, e.JobPosition?.Title, acks.GetValueOrDefault(e.Id)))
            .ToList();
        DateTimeOffset? updatedAt = anyRows ? data.EmployeeYears.Concat(data.EmployeeQuarters).Max(r => r.UpdatedAt) : null;
        return new BuiltPlan(
            new EmployeePlanDto(department.Id, department.Code, department.Name, year, departmentStatus, planStatus, anchor, historyYears, employees, kpis),
            updatedAt);
    }

    private static YearPlanValueDto Value(TargetAssignment? row) => row is null ? NoValue : new YearPlanValueDto(row.TargetValue, row.ValueSource);

    // ---------------------------------------------------------------- year numbers

    public async Task<EmployeePlanDto> SaveCellsAsync(SaveEmployeePlanCellsRequest request, Guid userId, CancellationToken cancellationToken)
    {
        await LoadDepartmentAsync(request.DepartmentId, userId, cancellationToken);
        var yearPeriod = await LoadOpenYearAsync(request.Year, cancellationToken);
        var data = await LoadPlanDataAsync(request.DepartmentId, yearPeriod, true, cancellationToken);

        foreach (var cell in request.Cells)
        {
            var deptYear = EditableDeptYear(data, cell.KpiId, request.Year);
            TargetValueRules.EnsureValid(deptYear.KpiDefinition, cell.Value);

            NormalizeSource(cell.Source);
            EnsureEligible(data, deptYear, cell.EmployeeId);
        }

        await uow.ExecuteInTransactionAsync(async ct =>
        {
            var now = DateTimeOffset.UtcNow;
            var removed = new List<TargetAssignment>();
            foreach (var cell in request.Cells)
            {
                var deptYear = data.DeptYearOf(cell.KpiId)!;
                var kpi = deptYear.KpiDefinition;
                var empYear = data.EmployeeYearsOf(deptYear.Id).FirstOrDefault(r => r.EmployeeId == cell.EmployeeId);
                var oldValue = empYear?.TargetValue;
                if (cell.Value is null)
                {
                    if (empYear is not null)
                    {
                        removed.AddRange(data.QuartersOf(empYear.Id));
                        removed.Add(empYear);
                        data.Forget(empYear);
                    }

                    continue;
                }

                if (empYear is null)
                {
                    empYear = NewRow(deptYear.Id, cell.EmployeeId, kpi.Id, yearPeriod, TargetSplitDimension.Org, now);
                    await uow.TargetAssignments.AddAsync(empYear, ct);
                    data.Remember(empYear);
                }

                empYear.TargetValue = cell.Value.Value;
                empYear.ValueSource = NormalizeSource(cell.Source);
                empYear.UpdatedAt = now;
                if (kpi.AggregationType == KpiAggregationType.Balance)
                {
                    // the last quarter of a balance is the year: it follows, unless another number was typed there
                    var last = data.QuarterPeriods[^1];
                    var quarters = data.QuarterPeriods.Select(q => data.QuarterOf(empYear.Id, q.Id)?.TargetValue).ToList();
                    if (last.Status == PeriodStatus.Open && (quarters[^1] is null || quarters[^1] == oldValue))
                    {
                        quarters[^1] = empYear.TargetValue;
                        await UpsertQuartersAsync(data, empYear, quarters, [], now, ct);
                    }
                }
                else if (!IsAdditive(kpi))
                {
                    // an average / ratio KPI keeps the year value in every quarter (BR-24)
                    await UpsertQuartersAsync(data, empYear, data.QuarterPeriods.Select(_ => (decimal?)empYear.TargetValue).ToList(), [], now, ct);
                }

                if (oldValue != empYear.TargetValue)
                {
                    await changeLog.LogAsync(
                        userId, TargetChangeLogAction.Manual, tier: 3, kpiId: kpi.Id, unit: kpi.Unit, period: "YEAR",
                        oldValue: oldValue, newValue: empYear.TargetValue, basis: empYear.ValueSource,
                        employeeId: cell.EmployeeId, departmentId: request.DepartmentId, year: request.Year, cancellationToken: ct);
                }
            }

            // children first: the parent FK is RESTRICT
            uow.TargetAssignments.RemoveRange(removed.Where(r => r.SplitDimension == TargetSplitDimension.Period).ToList());
            await uow.SaveChangesAsync(ct);
            uow.TargetAssignments.RemoveRange(removed.Where(r => r.SplitDimension != TargetSplitDimension.Period).ToList());
            await uow.SaveChangesAsync(ct);
        }, cancellationToken);

        return await GetAsync(request.DepartmentId, request.Year, userId, cancellationToken);
    }

    // ---------------------------------------------------------------- quarters

    public async Task<EmployeePlanDto> SaveQuartersAsync(SaveEmployeePlanQuartersRequest request, Guid userId, CancellationToken cancellationToken)
    {
        await LoadDepartmentAsync(request.DepartmentId, userId, cancellationToken);
        var yearPeriod = await LoadOpenYearAsync(request.Year, cancellationToken);
        var data = await LoadPlanDataAsync(request.DepartmentId, yearPeriod, true, cancellationToken);
        if (data.QuarterPeriods.Count != 4)
        {
            throw new ConflictException($"Năm {request.Year} chưa có đủ 4 kỳ quý.", ErrorCodes.TargetPeriodNotOpen);
        }

        foreach (var input in request.Rows)
        {
            var deptYear = EditableDeptYear(data, input.KpiId, request.Year);
            if (!deptYear.KpiDefinition.AggregationType.IsSplit())
            {
                throw new ValidationException($"KPI {deptYear.KpiDefinition.Code} không cộng dồn: mỗi quý bằng số năm, không chia.");
            }

            if (input.Quarters.Count != 4 || input.Quarters.Any(v => v is < 0))
            {
                throw new ValidationException("Cần đúng 4 quý, mỗi quý >= 0.");
            }

            foreach (var source in input.Sources ?? [])
            {
                if (source is not null)
                {
                    NormalizeSource(source);
                }
            }

            EnsureEligible(data, deptYear, input.EmployeeId);
            if (data.EmployeeYearsOf(deptYear.Id).All(r => r.EmployeeId != input.EmployeeId))
            {
                throw new ConflictException("Nhân viên chưa có số năm cho KPI này.", ErrorCodes.TargetQuartersNotReady);
            }

            var locked = data.QuarterPeriods.Where((q, i) => q.Status != PeriodStatus.Open && input.Quarters[i] is not null).ToList();
            if (locked.Count > 0)
            {
                throw new ConflictException($"Kỳ {locked[0].Code} đã khóa.", ErrorCodes.PeriodLocked);
            }
        }

        await uow.ExecuteInTransactionAsync(async ct =>
        {
            var now = DateTimeOffset.UtcNow;
            var removed = new List<TargetAssignment>();
            foreach (var input in request.Rows)
            {
                var deptYear = data.DeptYearOf(input.KpiId)!;
                var empYear = data.EmployeeYearsOf(deptYear.Id).First(r => r.EmployeeId == input.EmployeeId);
                removed.AddRange(await UpsertQuartersAsync(data, empYear, input.Quarters, input.Sources ?? [], now, ct));
            }

            uow.TargetAssignments.RemoveRange(removed);
            await uow.SaveChangesAsync(ct);
        }, cancellationToken);

        return await GetAsync(request.DepartmentId, request.Year, userId, cancellationToken);
    }

    /// <summary>Sets the 4 quarter rows under an employee-year row; a null value removes the row (returned for deletion).</summary>
    private async Task<List<TargetAssignment>> UpsertQuartersAsync(
        PlanData data, TargetAssignment empYear, IReadOnlyList<decimal?> values, IReadOnlyList<string?> sources,
        DateTimeOffset now, CancellationToken ct)
    {
        var removed = new List<TargetAssignment>();
        for (var i = 0; i < data.QuarterPeriods.Count; i++)
        {
            var period = data.QuarterPeriods[i];
            var existing = data.QuarterOf(empYear.Id, period.Id);
            if (values[i] is not { } value)
            {
                if (existing is not null)
                {
                    removed.Add(existing);
                    data.Forget(existing);
                }

                continue;
            }

            if (existing is null)
            {
                existing = NewRow(empYear.Id, empYear.EmployeeId!.Value, empYear.KpiDefinitionId, period, TargetSplitDimension.Period, now);
                await uow.TargetAssignments.AddAsync(existing, ct);
                data.Remember(existing);
            }

            existing.TargetValue = value;
            existing.ValueSource = i < sources.Count && sources[i] is { } s ? NormalizeSource(s) : existing.ValueSource;
            existing.UpdatedAt = now;
        }

        return removed;
    }

    // ---------------------------------------------------------------- delete the employee split of a year

    public async Task DeleteAsync(Guid departmentId, int year, Guid userId, CancellationToken cancellationToken)
    {
        await LoadDepartmentAsync(departmentId, userId, cancellationToken);
        var yearPeriod = await uow.EvaluationPeriods.GetYearAsync(year, cancellationToken);
        if (yearPeriod is not null)
        {
            var data = await LoadPlanDataAsync(departmentId, yearPeriod, true, cancellationToken);
            if (data.EmployeeYears.Any(r => r.Status != TargetAssignmentStatus.Draft))
            {
                throw new ConflictException($"Chỉ tiêu nhân viên năm {year} đã gửi, không thể xoá bản nháp.", ErrorCodes.TargetInvalidState);
            }

            var secondary = await LoadSecondaryAsync(data.DeptYears.Select(d => d.Id).ToList(), true, cancellationToken);
            var quarters = data.EmployeeQuarters.Concat(secondary.Quarters).ToList();
            var years = data.EmployeeYears.Concat(secondary.Years).ToList();
            await uow.ExecuteInTransactionAsync(async ct =>
            {
                uow.TargetAssignments.RemoveRange(quarters);
                await uow.SaveChangesAsync(ct);
                uow.TargetAssignments.RemoveRange(years);
                await uow.AuditLogs.AddAsync(new AuditLog
                {
                    Id = Guid.NewGuid(),
                    EntityName = "EmployeePlan",
                    EntityId = $"{departmentId}:{year}",
                    Action = "Delete",
                    NewValues = JsonSerializer.Serialize(new { rowCount = quarters.Count + years.Count }),
                    ActorId = userId,
                    OccurredAt = DateTimeOffset.UtcNow,
                }, ct);
                await uow.SaveChangesAsync(ct);
            }, cancellationToken);
        }

        await DeleteAllDraftsAsync(departmentId, year, userId, cancellationToken);
    }

    // ---------------------------------------------------------------- validation helpers

    private static TargetAssignment EditableDeptYear(PlanData data, Guid kpiId, int year)
    {
        var deptYear = data.DeptYearOf(kpiId)
            ?? throw new NotFoundException($"KPI {kpiId} chưa có chỉ tiêu phòng năm {year}.");
        if (deptYear.Status != TargetAssignmentStatus.Active)
        {
            throw new ConflictException(
                "Chỉ tiêu phòng ban (cấp 2) chưa được phát hành nên chưa thể giao chỉ tiêu nhân viên.", ErrorCodes.TargetTierNotPublished);
        }

        if (data.EmployeeYearsOf(deptYear.Id).Any(r => r.Status == TargetAssignmentStatus.Active))
        {
            throw new ConflictException(
                $"KPI {deptYear.KpiDefinition.Code} đã gửi nhân viên: sửa qua điều chỉnh kèm lý do.", ErrorCodes.TargetInvalidState);
        }

        return deptYear;
    }

    private static void EnsureEligible(PlanData data, TargetAssignment deptYear, Guid employeeId)
    {
        if (data.Eligible[deptYear.KpiDefinitionId].All(e => e.Id != employeeId))
        {
            throw new BusinessRuleException(
                ErrorCodes.TargetEmployeeNotEligible, $"Nhân viên {employeeId} không phụ trách KPI {deptYear.KpiDefinition.Code}.", 422);
        }
    }

    private static string NormalizeSource(string? source)
    {
        if (source is null)
        {
            return TargetValueSources.User;
        }

        var value = source.Trim().ToUpperInvariant();
        return value is TargetValueSources.User or TargetValueSources.Suggested
            ? value
            : throw new ValidationException($"Nguồn số không hợp lệ: {source}.");
    }

    private static TargetAssignment NewRow(
        Guid parentId, Guid employeeId, Guid kpiId, EvaluationPeriod period, TargetSplitDimension dimension, DateTimeOffset now) =>
        new()
        {
            Id = Guid.NewGuid(),
            ParentAssignmentId = parentId,
            EmployeeId = employeeId,
            KpiDefinitionId = kpiId,
            EvaluationPeriodId = period.Id,
            SplitDimension = dimension,
            Status = TargetAssignmentStatus.Draft,
            Version = 1,
            CreatedAt = now,
            UpdatedAt = now,
            AssignedAt = now,
            EffectiveFrom = period.StartDate,
        };

    private async Task<Department> LoadDepartmentAsync(Guid departmentId, Guid userId, CancellationToken ct)
    {
        var department = await uow.Departments.Query(false)
            .AsNoTracking()
            .FirstOrDefaultAsync(d => d.Id == departmentId && d.LevelType == DepartmentLevelType.Department, ct)
            ?? throw new NotFoundException("Không tìm thấy phòng.");
        await DepartmentAccessGuard.EnsureDepartmentAccessAsync(uow, permissions, userId, departmentId, ct);
        return department;
    }

    private async Task<EvaluationPeriod> LoadOpenYearAsync(int year, CancellationToken ct)
    {
        var period = await uow.EvaluationPeriods.GetYearAsync(year, ct)
            ?? throw new ConflictException($"Chưa có kỳ năm {year}.", ErrorCodes.TargetPeriodNotOpen);
        return period.Status == PeriodStatus.Open
            ? period
            : throw new ConflictException($"Kỳ năm {year} không còn mở.", ErrorCodes.TargetPeriodNotOpen);
    }
}
