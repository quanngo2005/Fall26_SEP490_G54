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
/// Versions of a published year plan (docs/api/TARGET_ALLOCATION_CONTRACT.md, "Year plan: new version, edit, impact,
/// apply"). A version holds the branch and department targets of every period of the year (lines); the targets in
/// effect stay in <c>target_assignment</c> and are only rewritten when a version is applied.
/// </summary>
public sealed partial class TargetPlanVersionService(
    IUnitOfWork uow,
    AppDbContext db,
    IPermissionService permissions,
    ITargetChangeLogService changeLog,
    INotifier notifier,
    IDepartmentService departmentService,
    TimeProvider? time = null) : ITargetPlanVersionService
{
    // 5D item 9: the business date follows the configured clock (Fixed in a demo), never the machine clock alone.
    private readonly TimeProvider clock = time ?? TimeProvider.System;

    private const int MaxNameLength = 120;
    private const int MaxReasonLength = 500;

    public async Task<TargetPlanVersionDetailDto> CreateAsync(CreateTargetPlanVersionRequest request, Guid userId, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        var name = request.Name?.Trim();
        if (string.IsNullOrEmpty(name) || name.Length > MaxNameLength)
        {
            throw new ValidationException($"Tên phiên bản là bắt buộc, tối đa {MaxNameLength} ký tự.");
        }

        await EnsureBranchAccessAsync(request.BranchId, userId, cancellationToken);
        var plan = await LoadPlanAsync(request.BranchId, request.Year, false, cancellationToken);
        if (plan.Roots.Count == 0 || plan.Roots.Any(r => r.Status != TargetAssignmentStatus.Active))
        {
            throw new ConflictException($"Kế hoạch năm {request.Year} chưa phát hành.", ErrorCodes.TargetInvalidState);
        }

        var versions = await db.TargetPlanVersions
            .Where(v => !v.IsDeleted && v.BranchId == request.BranchId && v.Year == request.Year)
            .ToListAsync(cancellationToken);
        if (versions.Any(v => v.Status is TargetPlanVersionStatuses.Draft or TargetPlanVersionStatuses.PendingDm))
        {
            throw new ConflictException("Năm này đang có một phiên bản chưa áp dụng xong.", ErrorCodes.TargetInvalidState);
        }

        var now = DateTimeOffset.UtcNow;
        var number = versions.Count == 0 ? 0 : versions.Max(v => v.Number);
        if (versions.All(v => v.Status != TargetPlanVersionStatuses.Applied))
        {
            // a year published before versions were kept: its targets in effect become version #1
            number++;
            db.TargetPlanVersions.Add(NewVersion(request.BranchId, request.Year, number, "Phát hành ban đầu", TargetPlanVersionStatuses.Applied, plan, userId, now));
        }

        var draft = NewVersion(request.BranchId, request.Year, number + 1, name, TargetPlanVersionStatuses.Draft, plan, userId, now);
        db.TargetPlanVersions.Add(draft);
        await db.SaveChangesAsync(cancellationToken);
        return await GetAsync(draft.Id, userId, cancellationToken);
    }

    public async Task<TargetPlanVersionDetailDto> GetAsync(Guid versionId, Guid userId, CancellationToken cancellationToken)
    {
        var version = await LoadVersionAsync(versionId, userId, false, cancellationToken);
        var plan = await LoadPlanAsync(version.BranchId, version.Year, false, cancellationToken);
        return await ToDetailAsync(version, plan, cancellationToken);
    }

    public async Task DeleteAsync(Guid versionId, Guid userId, CancellationToken cancellationToken)
    {
        var version = await LoadVersionAsync(versionId, userId, true, cancellationToken);
        if (version.Status is not (TargetPlanVersionStatuses.Draft or TargetPlanVersionStatuses.PendingDm))
        {
            throw new ConflictException("Chỉ xoá được phiên bản nháp hoặc huỷ phiên bản đang chờ DM.", ErrorCodes.TargetInvalidState);
        }

        // a version waiting for the managers is cancelled: nothing was written, their splits go with it
        var waiting = version.Departments.Select(d => d.DepartmentId).ToList();
        db.TargetPlanVersions.Remove(version);
        await db.SaveChangesAsync(cancellationToken);
        await NotifyManagersAsync(waiting, version, userId, "BM đã huỷ phiên bản, không cần chia lại", cancellationToken);
    }

    // ---------------------------------------------------------------- loading

    /// <summary>The branch targets of the year in effect: year, quarters and months of the branch and its departments.</summary>
    private sealed record PlanRows(
        EvaluationPeriod YearPeriod,
        List<TargetAssignment> Roots,
        List<TargetAssignment> Rows,
        List<Department> Departments,
        Guid BranchId)
    {
        /// <summary>null for the branch, the department otherwise.</summary>
        public Guid? OwnerOf(TargetAssignment row) => row.DepartmentId == BranchId ? null : row.DepartmentId;

        public TargetAssignment? Find(Guid kpiId, Guid? owner, Guid periodId) =>
            Rows.FirstOrDefault(r => r.KpiDefinitionId == kpiId && r.EvaluationPeriodId == periodId && OwnerOf(r) == owner);
    }

    private async Task<PlanRows> LoadPlanAsync(Guid branchId, int year, bool tracked, CancellationToken ct)
    {
        var yearPeriod = await uow.EvaluationPeriods.GetYearAsync(year, ct)
            ?? throw new NotFoundException($"Chưa có kỳ năm {year}.");
        var query = uow.TargetAssignments.Query(false);
        if (!tracked)
        {
            query = query.AsNoTracking();
        }

        var roots = await query
            .Include(t => t.KpiDefinition)
            .Where(t => t.DepartmentId == branchId && t.EvaluationPeriodId == yearPeriod.Id
                && t.ParentAssignmentId == null && t.SplitDimension == null
                && t.Status != TargetAssignmentStatus.Superseded)
            .ToListAsync(ct);
        var departments = await uow.Departments.Query(false)
            .AsNoTracking()
            .Where(d => d.ParentDepartmentId == branchId && d.LevelType == DepartmentLevelType.Department)
            .OrderBy(d => d.Code)
            .ToListAsync(ct);
        var departmentIds = departments.Select(d => d.Id).ToList();

        // branch-year -> department-years (ORG) and branch quarters (PERIOD) -> quarters / months (PERIOD) below them
        var rootIds = roots.Select(r => r.Id).ToList();
        var level1 = await query
            .Where(t => t.ParentAssignmentId != null && rootIds.Contains(t.ParentAssignmentId.Value)
                && t.Status != TargetAssignmentStatus.Superseded
                && (t.SplitDimension == TargetSplitDimension.Period
                    || (t.SplitDimension == TargetSplitDimension.Org && t.EmployeeId == null && departmentIds.Contains(t.DepartmentId!.Value))))
            .ToListAsync(ct);
        var rows = roots.Concat(level1).ToList();
        var parentIds = level1.Select(r => r.Id).ToList();
        while (parentIds.Count > 0)
        {
            var level = await query
                .Where(t => t.ParentAssignmentId != null && parentIds.Contains(t.ParentAssignmentId.Value)
                    && t.SplitDimension == TargetSplitDimension.Period && t.EmployeeId == null
                    && t.Status != TargetAssignmentStatus.Superseded)
                .ToListAsync(ct);
            rows.AddRange(level);
            parentIds = level.Select(r => r.Id).ToList();
        }

        return new PlanRows(yearPeriod, roots, rows, departments, branchId);
    }

    private async Task<TargetPlanVersion> LoadVersionAsync(Guid versionId, Guid userId, bool tracked, CancellationToken ct)
    {
        var query = db.TargetPlanVersions.Include(v => v.Lines).Include(v => v.Departments).Where(v => v.Id == versionId && !v.IsDeleted);
        var version = await (tracked ? query : query.AsNoTracking()).FirstOrDefaultAsync(ct)
            ?? throw new NotFoundException("Không tìm thấy phiên bản.");
        await EnsureBranchAccessAsync(version.BranchId, userId, ct);
        return version;
    }

    private async Task EnsureBranchAccessAsync(Guid branchId, Guid userId, CancellationToken ct)
    {
        var isBranch = await uow.Departments.Query(false)
            .AnyAsync(d => d.Id == branchId && d.LevelType == DepartmentLevelType.Branch, ct);
        if (!isBranch)
        {
            throw new NotFoundException("Không tìm thấy chi nhánh.");
        }

        await DepartmentAccessGuard.EnsureDepartmentAccessAsync(uow, permissions, userId, branchId, ct);
    }

    private static TargetPlanVersion NewVersion(
        Guid branchId, int year, int number, string name, string status, PlanRows plan, Guid userId, DateTimeOffset now)
    {
        var version = new TargetPlanVersion
        {
            BranchId = branchId,
            Year = year,
            Number = number,
            Name = name,
            Status = status,
            AppliedAt = status == TargetPlanVersionStatuses.Applied ? now : null,
            AppliedBy = status == TargetPlanVersionStatuses.Applied ? userId : null,
            CreatedAt = now,
            CreatedBy = userId,
        };
        foreach (var row in plan.Rows)
        {
            version.Lines.Add(new TargetPlanVersionLine
            {
                KpiDefinitionId = row.KpiDefinitionId,
                DepartmentId = plan.OwnerOf(row),
                EvaluationPeriodId = row.EvaluationPeriodId,
                TargetValue = row.TargetValue,
            });
        }

        return version;
    }

    // ---------------------------------------------------------------- periods

    /// <summary>A period of the year: <c>Index</c> 1 (year), 1-4 or 1-12; <c>Quarter</c> the quarter of a month.</summary>
    private sealed record PeriodInfo(EvaluationPeriod Period, string Type, int Index, int Quarter, bool Open);

    private async Task<List<PeriodInfo>> LoadPeriodsAsync(EvaluationPeriod yearPeriod, CancellationToken ct)
    {
        var today = clock.GetBusinessToday();
        bool Open(EvaluationPeriod p) => p.Status is PeriodStatus.Open or PeriodStatus.InReview && p.EndDate >= today;
        var quarters = await uow.EvaluationPeriods.GetInRangeAsync(PeriodType.Quarter, yearPeriod.StartDate, yearPeriod.EndDate, ct);
        var months = await uow.EvaluationPeriods.GetInRangeAsync(PeriodType.Month, yearPeriod.StartDate, yearPeriod.EndDate, ct);
        return
        [
            new PeriodInfo(yearPeriod, "YEAR", 1, 0, Open(yearPeriod)),
            .. quarters.Select(q => new PeriodInfo(q, "QUARTER", ((q.StartDate.Month - 1) / 3) + 1, ((q.StartDate.Month - 1) / 3) + 1, Open(q))),
            .. months.Select(m => new PeriodInfo(m, "MONTH", m.StartDate.Month, ((m.StartDate.Month - 1) / 3) + 1, Open(m))),
        ];
    }

    private YearPlanPeriodDto ToPeriodDto(PeriodInfo p)
    {
        var today = clock.GetBusinessToday();
        return new YearPlanPeriodDto(
            p.Period.Id, p.Period.Code, p.Type, p.Index, p.Period.StartDate, p.Period.EndDate, p.Period.Status.ToEnumString(),
            p.Period.EndDate < today ? "ENDED" : p.Period.StartDate > today ? "UPCOMING" : "CURRENT",
            p.Period.Status is PeriodStatus.Locked or PeriodStatus.Closed);
    }

    // ---------------------------------------------------------------- detail

    private async Task<TargetPlanVersionDetailDto> ToDetailAsync(TargetPlanVersion version, PlanRows plan, CancellationToken ct)
    {
        var periods = await LoadPeriodsAsync(plan.YearPeriod, ct);
        var kpiIds = version.Lines.Select(l => l.KpiDefinitionId).Distinct().ToList();
        var kpis = await uow.KpiDefinitions.Query(false)
            .AsNoTracking()
            .Include(k => k.KpiGroup)
            .Where(k => kpiIds.Contains(k.Id))
            .OrderBy(k => k.KpiGroup.Code).ThenBy(k => k.Code)
            .ToListAsync(ct);
        var withEmployees = await DepartmentsWithEmployeeTargetsAsync(plan, ct);

        TargetPlanVersionValueDto Value(Guid kpiId, Guid? owner, PeriodInfo? period)
        {
            if (period is null)
            {
                return new TargetPlanVersionValueDto(null, null, false);
            }

            var line = version.Lines.FirstOrDefault(l => l.KpiDefinitionId == kpiId && l.DepartmentId == owner && l.EvaluationPeriodId == period.Period.Id);
            return new TargetPlanVersionValueDto(line?.TargetValue, plan.Find(kpiId, owner, period.Period.Id)?.TargetValue, line is not null && period.Open);
        }

        TargetPlanVersionRowDto Row(Guid kpiId, Guid? owner) => new(
            owner,
            Value(kpiId, owner, periods.FirstOrDefault(p => p.Type == "YEAR")),
            Enumerable.Range(1, 4).Select(q => Value(kpiId, owner, periods.FirstOrDefault(p => p.Type == "QUARTER" && p.Index == q))).ToList(),
            Enumerable.Range(1, 12).Select(m => Value(kpiId, owner, periods.FirstOrDefault(p => p.Type == "MONTH" && p.Index == m))).ToList());

        var kpiDtos = kpis.Select(k => new TargetPlanVersionKpiDto(
            k.Id, k.Code, k.Name, k.Unit, k.AggregationType.ToEnumString(),
            Row(k.Id, null),
            version.Lines.Where(l => l.KpiDefinitionId == k.Id && l.DepartmentId is not null)
                .Select(l => l.DepartmentId!.Value).Distinct()
                .OrderBy(id => plan.Departments.FindIndex(d => d.Id == id))
                .Select(id => Row(k.Id, id)).ToList())).ToList();

        var changedDepartments = ChangedLines(version, plan).Where(c => c.Line.DepartmentId is not null).Select(c => c.Line.DepartmentId!.Value).ToHashSet();
        var toConfirm = version.Status == TargetPlanVersionStatuses.Draft
            ? await DepartmentsToConfirmAsync(ChangedLines(version, plan).Where(c => c.Row is not null).ToList(), plan, ct)
            : [];
        var departments = plan.Departments
            .Where(d => version.Lines.Any(l => l.DepartmentId == d.Id))
            .Select(d =>
            {
                var changed = changedDepartments.Contains(d.Id);
                var hasEmployees = withEmployees.Contains(d.Id);
                var confirmation = version.Departments.FirstOrDefault(x => x.DepartmentId == d.Id);
                var status = !changed ? "UNCHANGED"
                    : confirmation is not null ? confirmation.Status == TargetPlanVersionDepartmentStatuses.Waiting ? "WAITING_DM" : "CONFIRMED"
                    : toConfirm.Contains(d.Id) ? "WAITING_DM"
                    : "CONFIRMED";
                return new TargetPlanVersionDepartmentDto(d.Id, d.Name, changed, hasEmployees, status);
            })
            .ToList();

        return new TargetPlanVersionDetailDto(
            version.Id, version.Number, version.Name, version.Status, version.Reason, version.BranchId, version.Year,
            periods.Select(ToPeriodDto).ToList(), kpiDtos, departments)
        {
            BranchYearId = plan.Roots.FirstOrDefault()?.Id,
        };
    }

    /// <summary>The lines whose value differs from the target in effect (lines with no target in effect are new).</summary>
    private static List<(TargetPlanVersionLine Line, TargetAssignment? Row)> ChangedLines(TargetPlanVersion version, PlanRows plan) =>
        version.Lines
            .Select(l => (Line: l, Row: plan.Find(l.KpiDefinitionId, l.DepartmentId, l.EvaluationPeriodId)))
            .Where(x => x.Row is null || x.Row.TargetValue != x.Line.TargetValue)
            .ToList();

    /// <summary>
    /// The departments whose managers re-split the version: a changed quarter of a SUM KPI already split to employees
    /// (an ACTIVE ORG row under that KPI's department-year). Other changes are written as they are.
    /// </summary>
    private async Task<List<Guid>> DepartmentsToConfirmAsync(
        List<(TargetPlanVersionLine Line, TargetAssignment? Row)> changed, PlanRows plan, CancellationToken ct)
    {
        var quarters = (await LoadPeriodsAsync(plan.YearPeriod, ct)).Where(p => p.Type == "QUARTER").Select(p => p.Period.Id).ToHashSet();
        var lines = changed.Where(c => c.Line.DepartmentId is not null && quarters.Contains(c.Line.EvaluationPeriodId)).Select(c => c.Line).ToList();
        var kpiIds = lines.Select(l => l.KpiDefinitionId).Distinct().ToList();
        var sumKpis = await uow.KpiDefinitions.Query(false).AsNoTracking()
            .Where(k => kpiIds.Contains(k.Id) && k.AggregationType == KpiAggregationType.Sum)
            .Select(k => k.Id)
            .ToListAsync(ct);
        var deptYearIds = lines.Where(l => sumKpis.Contains(l.KpiDefinitionId))
            .Select(l => plan.Find(l.KpiDefinitionId, l.DepartmentId, plan.YearPeriod.Id)?.Id)
            .OfType<Guid>()
            .Distinct()
            .ToList();
        var split = await uow.TargetAssignments.Query(false).AsNoTracking()
            .Where(t => t.ParentAssignmentId != null && deptYearIds.Contains(t.ParentAssignmentId.Value)
                && t.SplitDimension == TargetSplitDimension.Org && t.Status == TargetAssignmentStatus.Active)
            .Select(t => t.ParentAssignmentId!.Value)
            .Distinct()
            .ToListAsync(ct);
        return plan.Rows.Where(r => split.Contains(r.Id)).Select(r => r.DepartmentId!.Value).Distinct().ToList();
    }

    /// <summary>Departments whose targets were already split to employees (an ACTIVE ORG row under a department-year).</summary>
    private async Task<HashSet<Guid>> DepartmentsWithEmployeeTargetsAsync(PlanRows plan, CancellationToken ct)
    {
        var deptYearIds = plan.Rows
            .Where(r => r.SplitDimension == TargetSplitDimension.Org)
            .Select(r => r.Id)
            .ToList();
        var parents = await uow.TargetAssignments.Query(false)
            .AsNoTracking()
            .Where(t => t.ParentAssignmentId != null && deptYearIds.Contains(t.ParentAssignmentId.Value)
                && t.SplitDimension == TargetSplitDimension.Org && t.Status == TargetAssignmentStatus.Active)
            .Select(t => t.ParentAssignmentId!.Value)
            .Distinct()
            .ToListAsync(ct);
        return plan.Rows.Where(r => parents.Contains(r.Id)).Select(r => r.DepartmentId!.Value).ToHashSet();
    }
}
