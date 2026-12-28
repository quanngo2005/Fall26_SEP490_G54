using G54.BLL.Common;
using G54.BLL.Common.Constants;
using G54.BLL.Common.Exceptions;
using G54.BLL.Common.Extensions;
using G54.BLL.Dtos.UnitDashboard;
using G54.DAL;
using G54.DAL.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace G54.BLL.Services;

public sealed partial class UnitDashboardService(
    AppDbContext db,
    IPermissionService permissions,
    IWorkingDayCalendar workingCalendar,
    IOptions<SystemParametersOptions> parameters,
    IOptions<UnitProfileReferenceOptions> profileReferences,
    TimeProvider time) : IUnitDashboardService
{
    public async Task<UnitDashboardDto> GetAsync(
        Guid accountId, Guid? unitId, string? period, CancellationToken cancellationToken = default)
    {
        var (hierarchy, unit) = await ResolveUnitAsync(accountId, unitId, cancellationToken);
        var today = time.GetBusinessToday();
        var periods = await LoadPeriodsAsync(today, cancellationToken);
        var view = ResolveView(period, periods, unit, today);
        var data = await LoadAsync(hierarchy, unit, view, today, cancellationToken);
        var clock = data.Evaluator.Clock;

        var results = data.Kpis.Select(kpi => (Kpi: kpi, Progress: data.Evaluate(kpi, data.Unit))).ToArray();
        var priorities = Rank(results, KpiPriorityRanker.Normalize(data.UnitWeights), view.Focus);
        var priorityByKpi = priorities.ToDictionary(p => p.KpiId);
        var children = data.Children
            .Select(child => ToChild(data, child, view.Focus))
            .OrderByDescending(c => c.AtRiskKpiCount).ThenByDescending(c => c.SlowKpiCount)
            .ThenBy(c => c.Code, StringComparer.Ordinal).ToArray();
        var pending = await SalesResultReader.LoadAsync(
            db, data.PeopleIds, view.Start, view.End, null, cancellationToken);
        var pendingByKpi = pending.Where(r => r.Result.State == "IN_REVIEW").SelectMany(r => r.Kpis).GroupBy(k => k.Id)
            .ToDictionary(g => g.Key, g => g.Count());
        var kpis = results.Select(r => ToKpi(data, view.Focus, r.Kpi, r.Progress, priorityByKpi.GetValueOrDefault(r.Kpi.Id),
            pendingByKpi.GetValueOrDefault(r.Kpi.Id))).ToArray();
        int Count(params string[] statuses) => kpis.Count(k => statuses.Contains(k.Status));

        return new UnitDashboardDto(
            new UnitDashboardUnitDto(unit.Id, unit.Code, unit.Name, unit.Level.ToEnumString(),
                hierarchy.Nodes[hierarchy.BranchRoot(unit.Id)] is { Level: DepartmentLevelType.Branch } branch ? branch.Name : null,
                data.SalesStaffCount),
            ToPeriod(view, today),
            ListViews(periods, today).Select(v => ToPeriod(v, today)).ToArray(),
            today, data.Evaluator.ClosedThrough, clock.TotalDays, clock.ClosedDays, clock.RemainingDays, Round(clock.ClosedShare * 100m),
            data.Sources(),
            new UnitDashboardOverviewDto(kpis.Length, kpis.Count(k => KpiRiskStatus.IsConcluded(k.Status)),
                Count(KpiRiskStatus.Met), Count(KpiRiskStatus.OnTrack), Count(KpiRiskStatus.Slow),
                Count(KpiRiskStatus.AtRisk, KpiRiskStatus.NotMet), Count(KpiRiskStatus.NoData), Count(KpiRiskStatus.NoTarget),
                Count(KpiRiskStatus.Unclassified), Count(KpiRiskStatus.NotStarted),
                children.Length, children.Count(c => c.AtRiskKpiCount > 0), pending.Length),
            kpis, priorities.Select(p => p.KpiId).ToArray(),
            data.Reference is { } reference
                ? new UnitDashboardWeightReferenceDto(reference.ProfileCode, reference.ProfileVersion, reference.Basis) : null,
            children, await LoadImportedFileAsync(data.PeopleIds, cancellationToken));
    }

    // ----- Access and period ----------------------------------------------------------------

    /// <summary>The caller's own subtree for a Dept scope, the branch for a Branch scope; an unknown unit is 404, another one 403.</summary>
    private async Task<(DepartmentHierarchy Hierarchy, DepartmentNode Unit)> ResolveUnitAsync(Guid accountId, Guid? unitId, CancellationToken ct)
    {
        var departmentId = await db.Accounts.AsNoTracking()
            .Where(a => a.Id == accountId && !a.IsLocked && a.Employee.Status == EmployeeStatus.Active)
            .Select(a => (Guid?)a.Employee.DepartmentId)
            .SingleOrDefaultAsync(ct) ?? throw new ForbiddenException();
        var level = AccessScope.LevelFor(await permissions.GetEffectivePermissionsAsync(accountId, ct), "evaluation", "read");
        if (level < AccessScope.DeptLevel)
        {
            throw new ForbiddenException();
        }

        var hierarchy = await DepartmentHierarchy.LoadAsync(db.Departments, ct);
        var id = unitId ?? (level >= AccessScope.BranchLevel ? hierarchy.BranchRoot(departmentId) : departmentId);
        if (!hierarchy.Nodes.TryGetValue(id, out var unit))
        {
            throw new NotFoundException("Đơn vị", id);
        }

        return AccessScope.DepartmentsInScope(level, departmentId, hierarchy)?.Contains(id) == false
            ? throw new ForbiddenException("Bạn không có quyền xem đơn vị này.")
            : (hierarchy, unit);
    }

    private Task<List<EvaluationPeriod>> LoadPeriodsAsync(DateOnly today, CancellationToken ct) =>
        db.EvaluationPeriods.AsNoTracking()
            .Where(p => (p.PeriodType == PeriodType.Month || p.PeriodType == PeriodType.Quarter || p.PeriodType == PeriodType.Year)
                && p.StartDate >= new DateOnly(today.Year - 1, 1, 1) && p.EndDate <= new DateOnly(today.Year + 1, 12, 31))
            .OrderBy(p => p.StartDate).ThenBy(p => p.Code).ToListAsync(ct);

    /// <summary>The recorded months, quarters and years, plus a half year wherever both of its quarters exist.</summary>
    private static List<PeriodView> ListViews(List<EvaluationPeriod> periods, DateOnly today)
    {
        bool IsFinal(EvaluationPeriod period) => periods.Any(p => p.Status is PeriodStatus.Locked or PeriodStatus.Closed
            && p.StartDate <= period.StartDate && p.EndDate >= period.EndDate);
        var views = periods.Select(p => new PeriodView(p.Id, p.Code, p.Name, p.PeriodType.ToEnumString(), [p], IsFinal(p))).ToList();
        foreach (var year in periods.Where(p => p.PeriodType == PeriodType.Quarter).GroupBy(p => p.StartDate.Year))
        {
            foreach (var half in year.GroupBy(q => q.StartDate.Month <= 6 ? 1 : 2).Where(h => h.Count() == 2))
            {
                var quarters = half.OrderBy(q => q.StartDate).ToArray();
                views.Add(new PeriodView(null, $"{year.Key}-H{half.Key}", $"{(half.Key == 1 ? "Nửa đầu" : "Nửa cuối")} năm {year.Key}",
                    PeriodType.HalfYear.ToEnumString(), quarters, quarters.All(IsFinal)));
            }
        }

        return views.OrderByDescending(v => v.Start.Year == today.Year).ThenByDescending(v => v.Start.Year)
            .ThenBy(v => v.Type switch { "MONTH" => 0, "QUARTER" => 1, "HALF_YEAR" => 2, _ => 3 }).ThenBy(v => v.Start).ToList();
    }

    private static PeriodView ResolveView(string? code, List<EvaluationPeriod> periods, DepartmentNode unit, DateOnly today)
    {
        var views = ListViews(periods, today);
        if (!string.IsNullOrWhiteSpace(code))
        {
            return views.FirstOrDefault(v => string.Equals(v.Code, code.Trim(), StringComparison.OrdinalIgnoreCase))
                ?? throw new NotFoundException($"Không tìm thấy kỳ '{code.Trim()}'.");
        }

        var type = (unit.Level == DepartmentLevelType.Branch ? PeriodType.Quarter : PeriodType.Month).ToEnumString();
        return views.Where(v => v.Type == type && v.Start <= today).MaxBy(v => v.Start)
            ?? throw new NotFoundException("Không tìm thấy kỳ đánh giá.");
    }

    private static UnitDashboardPeriodDto ToPeriod(PeriodView view, DateOnly today) =>
        new(view.PeriodId, view.Code, view.Name, view.Type, view.Start, view.End, view.IsFinal, today > view.End);

    // ----- Mapping --------------------------------------------------------------------------

    /// <summary>Same order as the sales dashboard: <see cref="KpiPriorityRanker"/>.</summary>
    private static IReadOnlyList<KpiPriority> Rank(
        IEnumerable<(KpiDefinition Kpi, KpiProgress Progress)> kpis, IReadOnlyDictionary<Guid, decimal> weights, IReadOnlySet<Guid>? focus) =>
        KpiPriorityRanker.Rank(kpis.Select(k => new KpiPriorityCandidate(k.Kpi.Id, k.Kpi.Code, k.Progress.Risk.Status,
            k.Progress.Risk.GapRatio, weights.TryGetValue(k.Kpi.Id, out var weight) ? weight : null, focus?.Contains(k.Kpi.Id))));

    private static UnitDashboardKpiDto ToKpi(
        UnitData data, IReadOnlySet<Guid>? focus, KpiDefinition kpi, KpiProgress p, KpiPriority? priority, int pendingCount)
    {
        var isAdditive = kpi.AggregationType is KpiAggregationType.Sum or KpiAggregationType.Balance;
        decimal? allocated = isAdditive && p.Target.HasValue
            ? data.Children.Sum(child => data.TargetOf(kpi, child.Id) ?? 0m) : null;
        return new UnitDashboardKpiDto(
            kpi.Id, kpi.Code, kpi.Name, kpi.Unit, kpi.AggregationType.ToEnumString(), kpi.Direction.ToEnumString(),
            KpiSourceMarks.KindOf(kpi) switch
            {
                KpiSourceKind.ServiceRating => "SERVICE_RATING",
                KpiSourceKind.Internal => "INTERNAL",
                KpiSourceKind.Balance => "BALANCE",
                KpiSourceKind.Unproven => "UNPROVEN",
                _ => "CORE_BANKING",
            },
            Round(p.Target), Round(p.Actual), Round(AchievementOf(kpi, p)), Round(KpiBusinessRate.Gap(kpi.Direction, p.Target, p.Actual)),
            Round(p.ClosedActual), RoundPlan(p.Expected), Round(p.Risk.Adherence),
            p.Source.Reason == KpiRiskReason.SourceUnknown ? null : RoundPlan(p.ClosedActual - p.Expected),
            p.Risk.Status, p.Risk.Reason, p.Source.CompleteThrough, Round(p.Observations), p.IsLowSample,
            Round(p.Pace.Required), Round(p.Pace.Current), Round(p.Pace.IncreasePercent),
            new UnitDashboardForecastDto(Round(p.Forecast.Value), Round(p.Forecast.Rate), Round(p.Forecast.Shortfall), p.Forecast.IsHigh, p.Forecast.Reason),
            data.UnitWeights.TryGetValue(kpi.Id, out var weight) ? Round(weight) : null, focus?.Contains(kpi.Id),
            Round(priority?.Score), priority?.Missing ?? [], pendingCount,
            Round(allocated), Round(p.Target - allocated), isAdditive ? Round(data.UnassignedActual(kpi)) : null, data.UnattributedCount(kpi));
    }

    private static UnitDashboardChildDto ToChild(UnitData data, UnitOwner child, IReadOnlySet<Guid>? focus)
    {
        var results = data.Kpis.Select(kpi => (Kpi: kpi, Progress: data.Evaluate(kpi, child))).ToArray();
        var priorities = Rank(results, KpiPriorityRanker.Normalize(data.WeightsOf(child)), focus);
        return new UnitDashboardChildDto(
            child.Id, child.IsPerson ? "EMPLOYEE" : "UNIT", child.Code, child.Name, child.UnitName,
            results.Count(r => KpiRiskStatus.IsConcluded(r.Progress.Risk.Status)),
            results.Count(r => r.Progress.Risk.Status is KpiRiskStatus.AtRisk or KpiRiskStatus.NotMet),
            results.Count(r => r.Progress.Risk.Status == KpiRiskStatus.Slow),
            priorities.Count > 0 ? priorities[0].KpiId : null,
            results.Select(r => new UnitDashboardCellDto(r.Kpi.Id, Round(r.Progress.Target), Round(r.Progress.Actual),
                Round(AchievementOf(r.Kpi, r.Progress)), Round(KpiBusinessRate.Gap(r.Kpi.Direction, r.Progress.Target, r.Progress.Actual)),
                Round(r.Progress.ClosedActual), RoundPlan(r.Progress.Expected), Round(r.Progress.Risk.Adherence), RoundPlan(r.Progress.Risk.GapRatio),
                r.Progress.Risk.Status, r.Progress.Risk.Reason)).ToArray());
    }

    private static decimal? AchievementOf(KpiDefinition kpi, KpiProgress p) =>
        KpiBusinessRate.IsVolume(kpi) ? KpiBusinessRate.Achievement(kpi, p.Actual, p.Target) : null;

    private static decimal? Round(decimal? value) =>
        value.HasValue ? Math.Round(value.Value, 2, MidpointRounding.AwayFromZero) : null;

    /// <summary>Four decimals: rounding the plan of a small count to two would shift the shown percentage.</summary>
    private static decimal? RoundPlan(decimal? value) =>
        value.HasValue ? Math.Round(value.Value, 4, MidpointRounding.AwayFromZero) : null;

    /// <param name="Parts">The recorded periods behind the view: itself, or the two quarters of a half year.</param>
    private sealed record PeriodView(
        Guid? PeriodId, string Code, string Name, string Type, IReadOnlyList<EvaluationPeriod> Parts, bool IsFinal)
    {
        public DateOnly Start => Parts[0].StartDate;

        public DateOnly End => Parts[^1].EndDate;

        /// <summary>The focus KPIs; null when a part does not name them or the two quarters disagree.</summary>
        public IReadOnlySet<Guid>? Focus { get; } = SharedFocus(Parts);

        private static HashSet<Guid>? SharedFocus(IReadOnlyList<EvaluationPeriod> parts)
        {
            if (parts.Any(p => p.FocusKpiIds is null))
            {
                return null;
            }

            var sets = parts.Select(p => EvaluationPeriodService.ParseFocusKpiIds(p.FocusKpiIds).ToHashSet()).ToArray();
            return sets.All(s => s.SetEquals(sets[0])) ? sets[0] : null;
        }
    }
}
