using G54.BLL.Common;
using G54.BLL.Common.Constants;
using G54.BLL.Common.Exceptions;
using G54.BLL.Common.Extensions;
using G54.BLL.Dtos.Dashboard;
using G54.BLL.Dtos.Verification;
using G54.DAL.Entities;
using Microsoft.EntityFrameworkCore;

namespace G54.BLL.Services;

public sealed partial class MyDashboardService
{
    public async Task<MySalesDashboardDto> GetSalesAsync(
        Guid accountId, Guid? periodId, CancellationToken cancellationToken = default)
    {
        var now = time.GetUtcNow();
        var caller = await ResolveSalesCallerAsync(accountId, now, cancellationToken);
        var today = time.GetBusinessToday();
        var period = await ResolveSalesPeriodAsync(periodId, today, cancellationToken);
        var settings = parameters.Value;
        var previous = await db.EvaluationPeriods.AsNoTracking()
            .Where(p => p.PeriodType == PeriodType.Month && p.EndDate < period.StartDate)
            .OrderByDescending(p => p.EndDate).ThenByDescending(p => p.StartDate).ThenBy(p => p.Id)
            .Take(settings.PerfTrendPeriodCount - 1).ToListAsync(cancellationToken);
        previous.Reverse();
        previous.Add(period);

        var calendarDays = new Dictionary<Guid, IReadOnlyList<DateOnly>>();
        var targets = await LoadSalesTargetsAsync(caller.EmployeeId, previous, calendarDays, cancellationToken);
        var actuals = await LoadSalesActualsAsync(caller.EmployeeId, previous, targets, cancellationToken);
        var (profiles, profileWeights) = await LoadSalesProfileAsync(
            caller.JobPositionId, previous, targets[period.Id], cancellationToken);
        var profile = profiles[period.Id];
        var outstanding = await SalesResultReader.LoadAsync(db, [caller.EmployeeId], period.StartDate, period.EndDate, null, cancellationToken);
        var outstandingByKpi = outstanding.SelectMany(r => r.Kpis.Select(k => (k.Id, r.Result)))
            .ToLookup(r => r.Id, r => r.Result);
        var marks = await KpiSourceMarks.LoadAsync(db.ImportBatches,
            await DepartmentHierarchy.LoadAsync(db.Departments, cancellationToken), [caller.DepartmentId], cancellationToken);
        var ratings = await db.ServiceRatings.AsNoTracking()
            .Where(r => r.EmployeeId == caller.EmployeeId && r.RatingDate >= period.StartDate && r.RatingDate <= period.EndDate)
            .GroupBy(r => new { r.RatingDate, r.Score })
            .Select(g => new { g.Key.RatingDate, g.Key.Score, Count = g.Count() })
            .ToListAsync(cancellationToken);
        var days = await GetSalesWorkingDaysAsync(period, calendarDays, cancellationToken);
        // Same rule as PeriodLockGuard: a month is final once any LOCKED or CLOSED period (month, quarter, year) holds it.
        var firstMonth = previous[0].StartDate;
        var lockedPeriods = await db.EvaluationPeriods.AsNoTracking()
            .Where(p => (p.Status == PeriodStatus.Locked || p.Status == PeriodStatus.Closed)
                && p.StartDate <= period.EndDate && p.EndDate >= firstMonth)
            .Select(p => new { p.StartDate, p.EndDate }).ToListAsync(cancellationToken);
        bool IsClosed(EvaluationPeriod month) =>
            lockedPeriods.Any(l => l.StartDate <= month.StartDate && l.EndDate >= month.EndDate);
        var isFinal = IsClosed(period);
        if (period.StartDate < today)
        {
            // A confirmed source without rows is a real 0; without the confirmation it stays "no data".
            var requiredThrough = KpiSourceMarks.RequiredThrough(days, period.EndDate, today);
            targets[period.Id] = targets[period.Id].Select(t => t with
            {
                EmptyMeansZero = t.Kpi.AggregationType == KpiAggregationType.Sum
                    && marks.Check(t.Kpi, requiredThrough, isFinal).IsProven,
            }).ToArray();
        }

        // DAY/WEEK anchor on the latest working day up to today, so a weekend does not show an empty day.
        var anchor = days.Where(d => d <= today).DefaultIfEmpty(period.StartDate).Max();
        var monday = anchor.AddDays(-((int)anchor.DayOfWeek + 6) % 7);
        var dateScopes = new[]
        {
            new SalesDateScope("MONTH", period.StartDate, period.EndDate),
            new SalesDateScope("WEEK", monday < period.StartDate ? period.StartDate : monday,
                monday.AddDays(6) > period.EndDate ? period.EndDate : monday.AddDays(6)),
            new SalesDateScope("DAY", anchor, anchor),
        };
        var balanceToday = time.GetBusinessToday();
        var closingDates = dateScopes.Select(s => KpiBalanceSnapshotReader.ClosingDate(s.End, balanceToday)).Distinct().ToArray();
        var balanceIds = targets[period.Id].Where(t => t.Kpi.AggregationType == KpiAggregationType.Balance)
            .Select(t => t.Kpi.Id).ToArray();
        var balances = await KpiBalanceSnapshotReader.LatestRevisions(db.KpiBalanceSnapshots.AsNoTracking()
                .Where(s => s.EmployeeId == caller.EmployeeId && balanceIds.Contains(s.KpiDefinitionId) && closingDates.Contains(s.BusinessDate)))
            .ToDictionaryAsync(s => (s.KpiDefinitionId, s.BusinessDate), s => s.BalanceValue, cancellationToken);
        var openingPlans = previous.Count > 1 && previous[^2].EndDate.AddDays(1) == period.StartDate
            ? targets[previous[^2].Id].Where(t => t.Versions.Count > 0)
                .GroupBy(t => t.Kpi.Id).ToDictionary(g => g.Key, g => g.First().Value)
            : [];
        var gapRatios = new Dictionary<Guid, decimal?>();
        var scopes = dateScopes.Select(scope =>
        {
            var distribution = new int[5];
            foreach (var rating in ratings.Where(r => r.RatingDate >= scope.Start && r.RatingDate <= scope.End))
            {
                distribution[rating.Score - 1] += rating.Count;
            }

            return BuildSalesScope(scope, period, today, days, targets[period.Id], actuals, profile, outstandingByKpi,
                settings, distribution, marks, isFinal,
                balances, KpiBalanceSnapshotReader.ClosingDate(scope.End, balanceToday), openingPlans, gapRatios);
        }).ToArray();
        var priorities = RankSalesPriority(scopes[0].Kpis, gapRatios, profileWeights, period.FocusKpiIds);
        var priorityByKpi = priorities.ToDictionary(p => p.KpiId);
        scopes[0] = scopes[0] with
        {
            Kpis = scopes[0].Kpis.Select(k => priorityByKpi.TryGetValue(k.KpiId, out var priority)
                ? k with { PriorityScore = RoundSales(priority.Score), PriorityMissing = priority.Missing }
                : k).ToArray(),
        };

        var trend = previous.Select(p => new SalesTrendDto(p.Id, p.Code, p.StartDate,
            RoundSales(KpiBusinessRate.Rate(BuildSalesRateParts(p, targets[p.Id], actuals, profiles[p.Id]))),
            p.Id == period.Id, IsClosed(p))).ToArray();
        var (works, overdue, dueToday) = await LoadSalesWorksAsync(caller.EmployeeId, today, cancellationToken);
        var actions = outstanding.Where(r => r.Result.State != "IN_REVIEW")
            .Select(r => new SalesActionDto(r.Result.State, r.Result.SubmissionId, r.Result.WorkId, r.Result.WorkCode,
                r.Kpis[0].Name, r.Result.CustomerCif, r.Result.Reason, null)).ToList();
        var ackYear = await db.EmployeeTargetAcks.AsNoTracking()
            .Where(a => a.EmployeeId == caller.EmployeeId && a.Year >= period.StartDate.Year
                && a.Status != EmployeeTargetAckStatus.Confirmed)
            .OrderBy(a => a.Year).Select(a => (int?)a.Year).FirstOrDefaultAsync(cancellationToken);
        if (ackYear is int year)
        {
            actions.Add(new SalesActionDto("TARGET_CONFIRMATION", null, null, null, null, null,
                $"Xác nhận chỉ tiêu năm {year}", null, year));
        }

        var openAppeals = await db.Appeals.AsNoTracking().CountAsync(a => a.EmployeeId == caller.EmployeeId
            && (a.Status == AppealStatus.Open || a.Status == AppealStatus.UnderReview), cancellationToken);
        var waiting = new SalesWaitingDto(outstanding.Count(r => r.Result.State == "IN_REVIEW"), openAppeals);
        var month = scopes[0];
        var overview = new SalesOverviewDto(trend[^1].BusinessRate,
            month.Kpis.Any(k => k.IsPartial && k.AggregationType == "SUM" && k.Direction == "HIGHER_BETTER"),
            month.ExpectedRate, month.Kpis.Count,
            month.Kpis.Count(k => k.Status is KpiRiskStatus.AtRisk or KpiRiskStatus.NotMet),
            month.Kpis.Count(k => k.Status == KpiRiskStatus.Slow),
            overdue, dueToday, actions.Count, waiting.InReviewCount + waiting.OpenAppealCount,
            BuildSalesRateParts(period, targets[period.Id], actuals, profile)
                .Select(p => new SalesRatePartDto(p.Kpi.Id, p.Kpi.Name, RoundSales(p.Share), RoundSales(p.Rate), p.Excluded))
                .ToArray(),
            month.Kpis.Count(k => KpiRiskStatus.IsConcluded(k.Status)),
            month.Kpis.Count(k => k.Status == KpiRiskStatus.NoData), month.Kpis.Count(k => k.Status == KpiRiskStatus.NoTarget),
            priorities.Select(p => p.KpiId).ToArray())
        {
            ClosedBusinessRate = RoundSales(KpiBusinessRate.Rate(
                BuildSalesRateParts(period, targets[period.Id], actuals, profile, today.AddDays(-1)))),
            UnclassifiedKpiCount = month.Kpis.Count(k => k.Status == KpiRiskStatus.Unclassified),
            IsPeriodEnded = today > period.EndDate,
            SlaSummary = (await EvaluationService.LoadReportedSlaAsync(
                db, [caller.EmployeeId], period, today, cancellationToken))[caller.EmployeeId],
        };

        return new MySalesDashboardDto(await LoadSalesEmployeeAsync(caller, cancellationToken),
            new SalesPeriodDto(period.Id, period.Code, period.Name, period.StartDate, period.EndDate, isFinal), today,
            marks.CoreBanking, marks.ServiceRating, overview, scopes, works, actions, waiting, trend);
    }

    public async Task<MySalesKpiDetailDto> GetSalesKpiAsync(
        Guid accountId, Guid? periodId, Guid kpiId, CancellationToken cancellationToken = default)
    {
        var now = time.GetUtcNow();
        var caller = await ResolveSalesCallerAsync(accountId, now, cancellationToken);
        var period = await ResolveSalesPeriodAsync(periodId, time.GetBusinessToday(), cancellationToken);
        var targets = await LoadSalesTargetsAsync(caller.EmployeeId, [period], [], cancellationToken);
        var kpi = targets[period.Id].FirstOrDefault(t => t.Kpi.Id == kpiId)?.Kpi
            ?? throw new NotFoundException("KPI", kpiId);
        var openWorks = await OpenSalesWorks(caller.EmployeeId)
            .CountAsync(w => db.WorkTypeKpis.Any(k => k.WorkTypeId == w.WorkTypeId && k.KpiDefinitionId == kpiId),
                cancellationToken);
        if (kpi.DataSource == KpiDataSource.ServiceRating)
        {
            var feedback = await db.ServiceRatings.AsNoTracking()
                .Where(r => r.EmployeeId == caller.EmployeeId && r.RatingDate >= period.StartDate
                    && r.RatingDate <= period.EndDate && r.CustomerComment != null && r.CustomerComment.Trim() != "")
                .OrderByDescending(r => r.RatingDate).ThenByDescending(r => r.CreatedAt).ThenBy(r => r.Id)
                .Take(20).Select(r => new SalesFeedbackDto(r.RatingDate, r.Score, r.TransactionCode, r.CustomerComment!))
                .ToListAsync(cancellationToken);
            return new MySalesKpiDetailDto(kpiId, openWorks, [], feedback);
        }

        var results = await SalesResultReader.LoadAsync(db, [caller.EmployeeId], period.StartDate, period.EndDate, kpiId, cancellationToken);
        return new MySalesKpiDetailDto(kpiId, openWorks, results.Take(50)
            .Select(r => r.Result with { Value = RoundSales(r.Result.Value) }).ToArray(), []);
    }

    private async Task<CallerInfo> ResolveSalesCallerAsync(Guid accountId, DateTimeOffset now, CancellationToken ct)
    {
        return await db.Accounts.AsNoTracking()
            .Where(a => a.Id == accountId && (!a.IsLocked || a.LockedUntil <= now)
                && a.Employee != null && a.Employee.Status == EmployeeStatus.Active
                && a.Employee.JobPosition.Code == JobPositionCodes.Sales)
            .Select(a => new CallerInfo(a.EmployeeId, a.Employee.FullName, a.Employee.DepartmentId,
                a.Employee.JobPositionId, a.Employee.JobPosition.Code))
            .SingleOrDefaultAsync(ct)
            ?? throw new ForbiddenException("Bảng điều khiển chỉ dành cho cán bộ kinh doanh đang hoạt động.");
    }

    private async Task<EvaluationPeriod> ResolveSalesPeriodAsync(Guid? id, DateOnly today, CancellationToken ct)
    {
        var periods = db.EvaluationPeriods.AsNoTracking();
        if (id is Guid periodId)
        {
            var period = await periods.SingleOrDefaultAsync(p => p.Id == periodId, ct)
                ?? throw new NotFoundException("Kỳ đánh giá", periodId);
            if (period.PeriodType != PeriodType.Month)
            {
                throw new ValidationException("Bảng điều khiển chỉ hỗ trợ kỳ Tháng (MONTH).");
            }

            return period;
        }

        return await periods.Where(p => p.PeriodType == PeriodType.Month && p.StartDate <= today)
            .OrderByDescending(p => p.EndDate >= today).ThenByDescending(p => p.EndDate)
            .ThenByDescending(p => p.StartDate).ThenBy(p => p.Id).FirstOrDefaultAsync(ct)
            ?? throw new NotFoundException("Không tìm thấy kỳ đánh giá tháng.");
    }

    private async Task<SalesEmployeeDto> LoadSalesEmployeeAsync(CallerInfo caller, CancellationToken ct)
    {
        var departments = await db.Departments.AsNoTracking()
            .Select(d => new { d.Id, d.Name, d.ParentDepartmentId, d.LevelType }).ToDictionaryAsync(d => d.Id, ct);
        var seen = new HashSet<Guid>();
        var departmentId = (Guid?)caller.DepartmentId;
        while (departmentId is Guid id && seen.Add(id) && departments.TryGetValue(id, out var department))
        {
            if (department.LevelType == DepartmentLevelType.Branch)
            {
                return new SalesEmployeeDto(caller.FullName, departments[caller.DepartmentId].Name, department.Name);
            }

            departmentId = department.ParentDepartmentId;
        }

        return new SalesEmployeeDto(caller.FullName, departments[caller.DepartmentId].Name, null);
    }

    private async Task<Dictionary<Guid, SalesTarget[]>> LoadSalesTargetsAsync(
        Guid employeeId, IReadOnlyList<EvaluationPeriod> periods,
        Dictionary<Guid, IReadOnlyList<DateOnly>> calendarDays, CancellationToken ct)
    {
        var monthIds = periods.Select(p => p.Id).ToArray();
        var parentIds = periods.Where(p => p.ParentPeriodId.HasValue).Select(p => p.ParentPeriodId!.Value).Distinct().ToArray();
        var quarters = await db.EvaluationPeriods.AsNoTracking()
            .Where(p => p.PeriodType == PeriodType.Quarter && parentIds.Contains(p.Id)).ToDictionaryAsync(p => p.Id, ct);
        var periodIds = monthIds.Concat(quarters.Keys).ToArray();
        var loaded = await db.TargetAssignments.AsNoTracking()
            .Where(t => t.EmployeeId == employeeId
                && (t.Status == TargetAssignmentStatus.Active || t.Status == TargetAssignmentStatus.Superseded)
                && periodIds.Contains(t.EvaluationPeriodId))
            .Include(t => t.KpiDefinition).OrderBy(t => t.Id).ToListAsync(ct);
        var superseded = loaded.Where(t => t.Status == TargetAssignmentStatus.Superseded).ToDictionary(t => t.Id);
        var assignments = loaded.Where(t => t.Status == TargetAssignmentStatus.Active).ToLookup(t => t.EvaluationPeriodId);

        var result = new Dictionary<Guid, SalesTarget[]>();
        foreach (var period in periods)
        {
            var rows = assignments[period.Id].Select(t => new SalesTarget(t.KpiDefinition, t.TargetValue, TargetVersionChain.Of(t, superseded))).ToArray();
            if (rows.Length == 0 && period.ParentPeriodId is Guid parentId && quarters.TryGetValue(parentId, out var quarter)
                && assignments.Contains(parentId))
            {
                var quarterDays = await GetSalesWorkingDaysAsync(quarter, calendarDays, ct);
                var monthDays = await GetSalesWorkingDaysAsync(period, calendarDays, ct);
                if (quarterDays.Count > 0)
                {
                    var ratio = (decimal)monthDays.Count / quarterDays.Count;
                    rows = assignments[parentId].Select(t =>
                    {
                        // Only a volume is split over the quarter; a threshold or a balance keeps its value and has no month plan.
                        if (t.KpiDefinition.AggregationType != KpiAggregationType.Sum)
                        {
                            return new SalesTarget(t.KpiDefinition, t.TargetValue, []);
                        }

                        var value = Math.Round(t.TargetValue * ratio, 4, MidpointRounding.AwayFromZero);
                        return new SalesTarget(t.KpiDefinition, value, [new KpiTargetVersion(period.StartDate, value)]);
                    }).ToArray();
                }
            }

            result.Add(period.Id, rows);
        }

        return result;
    }

    private async Task<IReadOnlyList<DateOnly>> GetSalesWorkingDaysAsync(
        EvaluationPeriod period, Dictionary<Guid, IReadOnlyList<DateOnly>> cache, CancellationToken ct)
    {
        if (!cache.TryGetValue(period.Id, out var days))
        {
            days = await workingCalendar.GetWorkingDaysAsync(null, period.StartDate, period.EndDate, ct);
            cache.Add(period.Id, days);
        }

        return days;
    }

    private async Task<ILookup<Guid, SalesActual>> LoadSalesActualsAsync(
        Guid employeeId, List<EvaluationPeriod> periods, Dictionary<Guid, SalesTarget[]> targets, CancellationToken ct)
    {
        // Like CalculateRateForPeriodAsync: every valid reading of the caller for the KPI counts, whichever target
        // (month or quarter) it was recorded against.
        var kpis = targets.Values.SelectMany(t => t).Select(t => t.Kpi).DistinctBy(k => k.Id).ToArray();
        var kpiIds = kpis.Where(k => !ServiceRatingKpi.ReadsRatings(k)).Select(k => k.Id).ToArray();
        var start = periods[0].StartDate;
        var end = periods[^1].EndDate;
        var rows = await db.ActualProgresses.AsNoTracking()
            .Where(a => a.Status == ActualProgressStatus.Valid && a.TargetAssignment.EmployeeId == employeeId
                && a.ProgressDate >= start && a.ProgressDate <= end
                && kpiIds.Contains(a.TargetAssignment.KpiDefinitionId))
            .Select(a => new SalesActual(a.TargetAssignmentId, a.TargetAssignment.KpiDefinitionId,
                a.ProgressDate, a.Value, a.Denominator)
            { Id = a.Id }).ToListAsync(ct);

        // Rating KPIs are read from the ratings, never from the ledger, as in the official score (P3D-08).
        var ratedKpis = kpis.Where(ServiceRatingKpi.ReadsRatings).ToArray();
        if (ratedKpis.Length > 0)
        {
            var ratings = await ServiceRatingKpi.ReadDaysAsync(db.ServiceRatings
                .Where(r => r.EmployeeId == employeeId && r.RatingDate >= start && r.RatingDate <= end), ct);
            rows.AddRange(ratings.SelectMany(day => ratedKpis.Select(k =>
                new SalesActual(Guid.Empty, k.Id, day.Date, day.ValueOf(k), day.Count))));
        }

        // EX06B: attach the CIFs of eBank / Auto Saving rows so every scope rebuilds its own distinct set.
        var distinctKpis = targets.Values.SelectMany(t => t).Where(t => KpiDistinctCustomerReader.Applies(t.Kpi)).Select(t => t.Kpi.Id).ToHashSet();
        var cifs = await KpiDistinctCustomerReader.LoadAsync(db.WorkResultItems,
            rows.Where(a => distinctKpis.Contains(a.KpiId)).Select(a => new DistinctProgressRow(a.Id, employeeId, a.Value)).ToList(), ct);
        return rows.Select(a => cifs.TryGetValue(a.Id, out var c) ? a with { Cifs = c } : a).ToLookup(a => a.KpiId);
    }

    /// <summary>
    /// KPI leaves by period and their weights in the selected period's whole profile: root group weight times
    /// the share inside that group (<see cref="EvaluationProfileTree.LeafShares"/>). A KPI assigned with target 0 is not
    /// applicable and leaves its share to its group (P5X-02), as in the official score.
    /// </summary>
    private async Task<(Dictionary<Guid, Dictionary<Guid, EvaluationProfileItem>> Leaves, Dictionary<Guid, decimal> ProfileWeights)>
        LoadSalesProfileAsync(Guid jobPositionId, List<EvaluationPeriod> periods, SalesTarget[] selectedTargets, CancellationToken ct)
    {
        var start = periods[0].StartDate;
        var selected = periods[^1];
        var profiles = await db.EvaluationProfiles.AsNoTracking()
            .Include(p => p.EvaluationProfileItems).ThenInclude(i => i.KpiDefinition)
            .Where(p => p.JobPositionId == jobPositionId && (p.Status == EvaluationProfileStatus.Active
                    || p.Status == EvaluationProfileStatus.Inactive) && p.ApprovedAt != null
                && p.EffectiveFrom <= selected.EndDate && (p.EffectiveTo == null || p.EffectiveTo >= start))
            .OrderByDescending(p => p.EffectiveFrom).ThenByDescending(p => p.Version).ThenBy(p => p.Id)
            .ToListAsync(ct);
        var itemsByPeriod = periods.ToDictionary(period => period.Id, period => profiles
            .FirstOrDefault(p => EvaluationProfileSelection.IsUsable(p, period))?.EvaluationProfileItems ?? []);
        var leaves = itemsByPeriod.ToDictionary(x => x.Key, x => x.Value
            .Where(i => i.KpiDefinitionId != null)
            .OrderBy(i => i.DisplayOrder).ThenBy(i => i.Id)
            .GroupBy(i => i.KpiDefinitionId!.Value).ToDictionary(g => g.Key, g => g.First()));
        var notApplicable = selectedTargets.Where(t => !KpiRiskClassifier.IsTargetValid(t.Kpi.Direction, t.Value))
            .Select(t => t.Kpi.Id).ToHashSet();
        return (leaves, EvaluationProfileTree.ProfileWeights(itemsByPeriod[selected.Id], selected.EndDate, notApplicable));
    }

    private static SalesScopeDto BuildSalesScope(
        SalesDateScope scope, EvaluationPeriod period, DateOnly today, IReadOnlyList<DateOnly> monthDays, IReadOnlyList<SalesTarget> targets,
        ILookup<Guid, SalesActual> actuals, Dictionary<Guid, EvaluationProfileItem> profile,
        ILookup<Guid, SalesResultDto> outstanding, SystemParametersOptions settings, int[] ratingDistribution,
        KpiSourceMarks marks, bool isFinal, Dictionary<(Guid, DateOnly), decimal> balances, DateOnly balanceDate,
        Dictionary<Guid, decimal> openingPlans, Dictionary<Guid, decimal?> gapRatios)
    {
        var isMonth = scope.Name == "MONTH";
        var periodClosed = period.Status == PeriodStatus.Closed;
        var fullClock = KpiPeriodClock.At(monthDays, scope.Start, scope.End, today);
        var requiredThrough = KpiSourceMarks.RequiredThrough(monthDays, scope.End, today);
        // A balance is judged on the month in every scope: the week and the day have no closing plan of their own.
        var balanceClock = KpiPeriodClock.At(monthDays, period.StartDate, period.EndDate,
            today > period.EndDate || scope.End >= today ? today : scope.End.AddDays(1));
        DateOnly ClosedEnd(DateOnly cutoffDay) => scope.End < cutoffDay ? scope.End : cutoffDay.AddDays(-1);
        var rows = targets.OrderBy(t => profile.GetValueOrDefault(t.Kpi.Id)?.DisplayOrder ?? int.MaxValue)
            .ThenBy(t => t.Kpi.Code, StringComparer.Ordinal)
            .Select(t =>
            {
                var kpi = t.Kpi;
                // A late source is judged on the last day it is complete, so actual and E stay on the same date.
                var source = marks.Check(kpi, requiredThrough, isFinal);
                var cutoffDay = source.CutoffDay(scope.Start, today);
                var clock = cutoffDay == today ? fullClock : KpiPeriodClock.At(monthDays, scope.Start, scope.End, cutoffDay);
                var closedEnd = ClosedEnd(cutoffDay);
                var isSum = kpi.AggregationType == KpiAggregationType.Sum;
                var target = isSum && !isMonth
                    ? monthDays.Count == 0 ? 0m : t.Value * clock.TotalDays / monthDays.Count
                    : t.Value;
                var isBalance = kpi.AggregationType == KpiAggregationType.Balance;
                var (actual, samples) = isBalance
                    ? (balances.TryGetValue((kpi.Id, balanceDate), out var balance) ? (decimal?)balance : null, (decimal?)null)
                    : AggregateSalesActual(t, actuals, scope.Start, scope.End, periodClosed);
                var (closedActual, closedSamples) = isBalance ? (actual, null)
                    : AggregateSalesActual(t, actuals, scope.Start, closedEnd, periodClosed);
                if (isSum && closedActual is null && actual.HasValue
                    && !actuals[kpi.Id].Any(a => a.Date >= scope.Start && a.Date <= closedEnd))
                {
                    closedActual = 0m;
                }

                var opening = isBalance && openingPlans.TryGetValue(kpi.Id, out var plan) ? plan : (decimal?)null;
                var input = new KpiRiskInput(target, closedActual,
                    SalesExpected(t, target, isMonth, clock, balanceClock, opening, monthDays, cutoffDay),
                    isBalance ? balanceClock : clock, opening, closedSamples, scope.End);
                var risk = KpiRiskClassifier.Classify(kpi, input, settings);
                if (risk.Status == KpiRiskStatus.NoData && actual.HasValue)
                {
                    // The only readings are from today, which is not closed yet.
                    risk = new KpiRiskResult(KpiRiskStatus.Unclassified, Reason: KpiRiskReason.NoClosedDay);
                }

                risk = source.Apply(kpi, risk);
                if (isMonth)
                {
                    gapRatios[kpi.Id] = risk.GapRatio;
                }

                // Only volume KPIs have a percentage; quality, ratio and lower-is-better KPIs compare the value with the target.
                var rate = KpiBusinessRate.IsVolume(kpi) ? KpiBusinessRate.Achievement(kpi, actual, target) : null;
                var gap = KpiBusinessRate.Gap(kpi.Direction, target, actual);
                // Nothing is required any more once the latest total reaches the target.
                var pace = KpiBusinessRate.IsVolume(kpi) && gap > 0m && source.Reason is null ? KpiForecastCalculator.Pace(input) : new KpiPace(null, null, null);
                var forecast = !isMonth ? null
                    : source.Reason is string reason && KpiRiskPolicy.For(kpi.Code, settings).SupportsForecast
                        ? new KpiForecast(null, null, null, false, reason)
                        : KpiForecastCalculator.Forecast(kpi, input, settings);
                var serviceRating = kpi.DataSource == KpiDataSource.ServiceRating;
                var pending = outstanding[kpi.Id].Where(r => r.State == "IN_REVIEW").ToArray();
                var returned = outstanding[kpi.Id].Where(r => r.State != "IN_REVIEW").ToArray();
                return new SalesKpiDto(kpi.Id, kpi.Code, kpi.Name, kpi.Unit, kpi.AggregationType.ToEnumString(),
                    serviceRating ? "SERVICE_RATING" : "CORE_BANKING",
                    RoundSales(profile.GetValueOrDefault(kpi.Id)?.WeightPercent), RoundSales(target)!.Value,
                    isBalance ? actual : RoundSales(actual), RoundSales(rate), RoundSales(gap), RoundSales(pace.Required),
                    isBalance ? null : serviceRating ? ratingDistribution.Sum() : isSum ? null : RoundSales(samples),
                    kpi.Direction.ToEnumString(), risk.Status,
                    isBalance ? !actual.HasValue : source.Reason is not null,
                    serviceRating ? ratingDistribution : null,
                    pending.Length, pending.Any(r => r.Value.HasValue) ? RoundSales(pending.Sum(r => r.Value)) : null,
                    returned.Length, returned.Any(r => r.Value.HasValue) ? RoundSales(returned.Sum(r => r.Value)) : null)
                {
                    ClosedActual = RoundSales(closedActual),
                    Expected = RoundExpected(input.Expected),
                    AdherenceRate = RoundSales(risk.Adherence),
                    PaceGap = source.Reason == KpiRiskReason.SourceUnknown ? null : RoundExpected(closedActual - input.Expected),
                    SourceCompleteThrough = source.CompleteThrough,
                    StatusReason = risk.Reason,
                    IsLowSample = KpiRiskPolicy.For(kpi.Code, settings).IsLowSample(closedSamples),
                    CurrentDailyPace = RoundSales(pace.Current),
                    PaceIncreaseRate = RoundSales(pace.IncreasePercent),
                    Forecast = forecast is null ? null : new SalesForecastDto(RoundSales(forecast.Value), RoundSales(forecast.Rate),
                        RoundSales(forecast.Shortfall), forecast.IsHigh, forecast.Reason),
                };
            }).ToArray();
        return new SalesScopeDto(scope.Name, scope.Start, scope.End, fullClock.TotalDays, fullClock.ClosedDays, fullClock.RemainingDays,
            RoundSales(fullClock.ClosedShare * 100m), rows)
        {
            ClosedThrough = monthDays.Where(d => d >= scope.Start && d <= ClosedEnd(today)).Select(d => (DateOnly?)d).LastOrDefault(),
        };
    }

    /// <summary>E of the scope at the closed cutoff: the month plan, its path for a balance, or the week/day reference share.</summary>
    private static decimal? SalesExpected(
        SalesTarget target, decimal scopeTarget, bool isMonth, KpiPeriodClock clock, KpiPeriodClock balanceClock, decimal? opening,
        IReadOnlyList<DateOnly> monthDays, DateOnly today)
    {
        if (target.Kpi.AggregationType == KpiAggregationType.Balance)
        {
            return target.Versions.Count == 0 ? null : KpiExpectedProgress.ForBalance(opening, scopeTarget, balanceClock.ClosedShare);
        }

        if (!KpiBusinessRate.IsVolume(target.Kpi) || scopeTarget <= 0m)
        {
            return null;
        }

        return clock.Phase == KpiPeriodPhase.Ended ? scopeTarget
            : isMonth ? KpiExpectedProgress.ForMonth(target.Versions, monthDays, today)
            : scopeTarget * clock.ClosedShare;
    }

    private static (decimal? Actual, decimal? Samples) AggregateSalesActual(
        SalesTarget target, ILookup<Guid, SalesActual> actuals, DateOnly start, DateOnly end, bool periodClosed)
    {
        var rows = actuals[target.Kpi.Id].Where(a => a.Date >= start && a.Date <= end).ToArray();
        if (rows.Length == 0)
        {
            return (target.EmptyMeansZero ? 0m : null, null);
        }

        if (KpiDistinctCustomerReader.Applies(target.Kpi))
        {
            var distinct = rows.Select(a => new DistinctProgressRow(a.Id, Guid.Empty, a.Value)).ToList();
            var cifs = rows.Where(a => a.Cifs is not null).ToDictionary(a => a.Id, a => a.Cifs!);
            return (KpiDistinctCustomerReader.Count(distinct, cifs, periodClosed).Actual.Actual, rows.Length);
        }

        // KPI-CALC Phase 4D: SUM, AVG and RATIO come from the shared calculator.
        var shared = KpiActualCalculator.Aggregate(target.Kpi.AggregationType, target.Kpi.Unit,
            rows.Select(a => new KpiActualRow(a.Value, a.Denominator)).ToArray());
        if (target.Kpi.AggregationType == KpiAggregationType.Avg)
        {
            return (shared.Actual, rows.Sum(a => a.Denominator ?? 1m));
        }

        var denominator = rows.Sum(a => a.Denominator ?? 0m);
        var hasDenominator = rows.Any(a => a.Denominator.HasValue);
        decimal? actual = target.Kpi.AggregationType switch
        {
            KpiAggregationType.Ratio => shared.Actual,
            KpiAggregationType.NoAggregation => rows.OrderByDescending(a => a.Date).ThenBy(a => a.AssignmentId)
                .ThenByDescending(a => a.Value).First().Value,
            _ => rows.Sum(a => a.Value),
        };
        return (actual, hasDenominator ? denominator : rows.Length);
    }

    /// <summary>Every KPI of the period in display order with its share in the business rate (<see cref="KpiBusinessRate"/>).</summary>
    private static KpiRatePart[] BuildSalesRateParts(
        EvaluationPeriod period, IReadOnlyList<SalesTarget> targets, ILookup<Guid, SalesActual> actuals,
        Dictionary<Guid, EvaluationProfileItem> profile, DateOnly? until = null)
    {
        var end = until < period.EndDate ? until.Value : period.EndDate;
        return KpiBusinessRate.Parts(targets.OrderBy(t => profile.GetValueOrDefault(t.Kpi.Id)?.DisplayOrder ?? int.MaxValue)
            .ThenBy(t => t.Kpi.Code, StringComparer.Ordinal)
            .Select(t => new KpiRateInput(t.Kpi, t.Value,
                AggregateSalesActual(t, actuals, period.StartDate, end, period.Status == PeriodStatus.Closed).Actual,
                profile.GetValueOrDefault(t.Kpi.Id)?.WeightPercent)));
    }

    /// <summary>Four decimals: rounding the plan of a small count to two would shift the shown percentage.</summary>
    private static decimal? RoundExpected(decimal? value) =>
        value.HasValue ? Math.Round(value.Value, 4, MidpointRounding.AwayFromZero) : null;

    private static decimal? RoundSales(decimal? value) =>
        value.HasValue ? Math.Round(value.Value, 2, MidpointRounding.AwayFromZero) : null;

    /// <summary>
    /// Orders the KPIs that need attention (<see cref="KpiPriorityRanker"/>). A period without a focus list leaves the focus
    /// unknown, which is not the same as "not in focus".
    /// </summary>
    private static IReadOnlyList<KpiPriority> RankSalesPriority(
        IReadOnlyList<SalesKpiDto> kpis, Dictionary<Guid, decimal?> gapRatios,
        Dictionary<Guid, decimal> profileWeights, string? focusKpiIds)
    {
        var weights = KpiPriorityRanker.Normalize(profileWeights);
        var focus = focusKpiIds is null ? null : EvaluationPeriodService.ParseFocusKpiIds(focusKpiIds);
        return KpiPriorityRanker.Rank(kpis.Select(k => new KpiPriorityCandidate(k.KpiId, k.Code, k.Status,
            gapRatios.GetValueOrDefault(k.KpiId), weights.TryGetValue(k.KpiId, out var weight) ? weight : null, focus?.Contains(k.KpiId))));
    }

    private sealed record SalesTarget(KpiDefinition Kpi, decimal Value, IReadOnlyList<KpiTargetVersion> Versions)
    {
        /// <summary>The source is confirmed complete, so no reading means 0 instead of "no data".</summary>
        public bool EmptyMeansZero { get; init; }
    }

    private sealed record SalesActual(Guid AssignmentId, Guid KpiId, DateOnly Date, decimal Value, decimal? Denominator)
    {
        public Guid Id { get; init; }

        public ProgressCifs? Cifs { get; init; }
    }
    private sealed record SalesDateScope(string Name, DateOnly Start, DateOnly End);


    private IQueryable<Work> OpenSalesWorks(Guid employeeId) => db.Works.AsNoTracking()
        .Where(w => w.AssigneeEmployeeId == employeeId && w.Status != WorkStatus.Done
            && w.Status != WorkStatus.Verified && w.Status != WorkStatus.Cancelled);

    private async Task<(SalesWorkDto[] Works, int Overdue, int DueToday)> LoadSalesWorksAsync(
        Guid employeeId, DateOnly today, CancellationToken ct)
    {
        var oldest = today.AddDays(-parameters.Value.DashboardOverdueMaxDays);
        var due = OpenSalesWorks(employeeId)
            .Where(w => w.Status != WorkStatus.Submitted)
            .WithDeadline()
            .Where(w => w.Deadline <= today && w.Deadline >= oldest)
            .Select(w => new { w.Work, w.Deadline, Overdue = w.Deadline < today || w.Work.Status == WorkStatus.Overdue });
        var counts = await due.GroupBy(w => w.Overdue)
            .Select(g => new { Overdue = g.Key, Count = g.Count() }).ToDictionaryAsync(g => g.Overdue, g => g.Count, ct);
        var works = await due.OrderBy(w => w.Overdue).ThenByDescending(w => w.Deadline)
            .ThenBy(w => w.Work.Code).ThenBy(w => w.Work.Id).Take(20)
            .Select(w => new
            {
                w.Work.Id,
                w.Work.Code,
                w.Work.Title,
                w.Work.CustomerCif,
                w.Work.CustomerName,
                w.Work.TargetValue,
                w.Deadline,
                w.Overdue,
                Kpi = db.WorkTypeKpis.Where(k => k.WorkTypeId == w.Work.WorkTypeId)
                    .OrderBy(k => k.KpiDefinition.Code).ThenBy(k => k.KpiDefinitionId)
                    .Select(k => new { k.KpiDefinitionId, k.KpiDefinition.Name }).FirstOrDefault(),
            }).ToListAsync(ct);
        return (works.Select(w => new SalesWorkDto(w.Id, w.Code, w.Title, w.CustomerCif, w.CustomerName,
            w.Kpi?.KpiDefinitionId, w.Kpi?.Name, RoundSales(w.TargetValue), w.Deadline!.Value,
            w.Overdue ? "OVERDUE" : "TODAY")).ToArray(), counts.GetValueOrDefault(true), counts.GetValueOrDefault(false));
    }
}
