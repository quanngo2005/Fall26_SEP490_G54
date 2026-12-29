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
    IStorageService storage,
    TimeProvider? time = null) : ITargetPlanVersionService
{
    // 5D item 9: the business date follows the configured clock (Fixed in a demo), never the machine clock alone.
    private readonly TimeProvider clock = time ?? TimeProvider.System;

    private const int MaxNameLength = 120;
    private const int MaxReasonLength = 500;
    private const int MaxDocumentNumberLength = 50;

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
        var plan = await LoadPlanAsync(version, false, cancellationToken);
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
        await storage.DeleteEvidenceFilesAsync(StoredFiles(version), cancellationToken);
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

        private readonly HashSet<Guid> added = [];

        /// <summary>The row only exists once the version is applied.</summary>
        public bool IsNew(TargetAssignment row) => added.Contains(row.Id);

        public void AddNew(TargetAssignment row)
        {
            added.Add(row.Id);
            Rows.Add(row);
        }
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

        if (roots.Count > 0)
        {
            var known = rows.Select(r => (r.KpiDefinitionId, r.DepartmentId, r.EvaluationPeriodId)).ToHashSet();
            rows.AddRange((await PlanTree.LevelRowsAsync(uow, query, roots, ct))
                .Where(r => known.Add((r.KpiDefinitionId, r.DepartmentId, r.EvaluationPeriodId))));
        }

        return new PlanRows(yearPeriod, roots, rows, departments, branchId);
    }

    private async Task<TargetPlanVersion> LoadVersionAsync(Guid versionId, Guid userId, bool tracked, CancellationToken ct)
    {
        var query = db.TargetPlanVersions.AsSplitQuery().Include(v => v.Lines).Include(v => v.Departments).Where(v => v.Id == versionId && !v.IsDeleted);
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
        var fixedKpis = kpis.Where(k => IsFixed(k, plan)).Select(k => k.Id).ToHashSet();
        var kpiById = kpis.ToDictionary(k => k.Id);

        TargetPlanVersionValueDto Value(Guid kpiId, Guid? owner, PeriodInfo? period)
        {
            if (period is null)
            {
                return new TargetPlanVersionValueDto(null, null, false);
            }

            var line = version.Lines.FirstOrDefault(l => l.KpiDefinitionId == kpiId && l.DepartmentId == owner && l.EvaluationPeriodId == period.Period.Id);
            var row = plan.Find(kpiId, owner, period.Period.Id);
            var grid = new OwnerGrid(version.Lines, kpiId, owner, periods);
            // the year of who has just been given the KPI says nothing until a quarter has a number
            var isEmpty = period.Type == "YEAR" && row is not null && plan.IsNew(row) && !grid.HasQuarters;
            return new TargetPlanVersionValueDto(
                isEmpty ? null : line?.TargetValue,
                row is null || plan.IsNew(row) ? null : row.TargetValue,
                period.Open && !fixedKpis.Contains(kpiId) && (line is not null || CanStart(version, plan, kpiById[kpiId], owner, period)));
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

        var changed = ChangedLines(version, plan).Where(c => c.Row is not null).ToList();
        var changedDepartments = ChangedDepartments(changed);
        var departments = plan.Departments
            .Where(d => version.Lines.Any(l => l.DepartmentId == d.Id))
            .Select(d =>
            {
                var isChanged = changedDepartments.Contains(d.Id);
                var confirmation = version.Departments.FirstOrDefault(x => x.DepartmentId == d.Id);
                var status = !isChanged ? "UNCHANGED"
                    : confirmation?.Status == TargetPlanVersionDepartmentStatuses.Confirmed ? "CONFIRMED"
                    : "WAITING_DM";
                return new TargetPlanVersionDepartmentDto(d.Id, d.Name, isChanged, withEmployees.Contains(d.Id), status);
            })
            .ToList();
        var kind = KindOf(changed, kpis, plan.YearPeriod.Id);

        return new TargetPlanVersionDetailDto(
            version.Id, version.Number, version.Name, version.Status, version.Reason, version.BranchId, version.Year,
            periods.Select(ToPeriodDto).ToList(), kpiDtos, departments)
        {
            BranchYearId = plan.Roots.FirstOrDefault()?.Id,
            Kind = kind,
            Reasons = kind is null ? [] : TargetPlanVersionReasons.Of(kind),
            ReasonType = version.ReasonType,
            Document = TargetPlanVersionDocumentDto.Of(version),
        };
    }

    /// <summary>The lines whose value differs from the target in effect (lines with no target in effect are new).</summary>
    private static List<(TargetPlanVersionLine Line, TargetAssignment? Row)> ChangedLines(TargetPlanVersion version, PlanRows plan) =>
        version.Lines
            .Select(l => (Line: l, Row: plan.Find(l.KpiDefinitionId, l.DepartmentId, l.EvaluationPeriodId)))
            .Where(x => x.Row is null || plan.IsNew(x.Row) || x.Row.TargetValue != x.Line.TargetValue)
            .ToList();

    /// <summary>Every department with a changed number: its manager confirms before the version takes effect.</summary>
    private static HashSet<Guid> ChangedDepartments(IEnumerable<(TargetPlanVersionLine Line, TargetAssignment? Row)> changed) =>
        changed.Select(c => c.Line.DepartmentId).OfType<Guid>().ToHashSet();

    /// <summary>
    /// What the changes are about (<see cref="TargetPlanVersionKinds"/>). The branch is given its year, so the quarters and
    /// months of a KPI that is split may move without changing it; any other KPI has one level, whatever the period.
    /// </summary>
    private static string? KindOf(
        List<(TargetPlanVersionLine Line, TargetAssignment? Row)> changed, IEnumerable<KpiDefinition> kpis, Guid yearPeriodId)
    {
        if (changed.Count == 0)
        {
            return null;
        }

        var additive = kpis.Where(k => k.AggregationType.IsSplit()).Select(k => k.Id).ToHashSet();
        var branch = changed.Where(c => c.Line.DepartmentId is null).Select(c => (c.Line.KpiDefinitionId, c.Line.EvaluationPeriodId)).ToHashSet();
        if (branch.Any(b => b.EvaluationPeriodId == yearPeriodId || !additive.Contains(b.KpiDefinitionId)))
        {
            return TargetPlanVersionKinds.Branch;
        }

        return changed.Any(c => c.Line.DepartmentId is not null && !branch.Contains((c.Line.KpiDefinitionId, c.Line.EvaluationPeriodId)))
            ? TargetPlanVersionKinds.Departments
            : TargetPlanVersionKinds.Periods;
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
