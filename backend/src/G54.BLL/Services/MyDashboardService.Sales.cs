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
        var (profiles, profileWeights) = await LoadSalesProfileAsync(caller.JobPositionId, previous, cancellationToken);
        var profile = profiles[period.Id];
        var outstanding = await LoadSalesResultsAsync(caller.EmployeeId, period, null, cancellationToken);
        var outstandingByKpi = outstanding.SelectMany(r => r.Kpis.Select(k => (k.Id, r.Result)))
            .ToLookup(r => r.Id, r => r.Result);
        var dataDate = await db.ImportedTransactions.AsNoTracking().Where(t => t.TransactionDate <= today)
            .MaxAsync(t => (DateOnly?)t.TransactionDate, cancellationToken);
        var qualityDate = await db.ServiceRatings.AsNoTracking().Where(r => r.RatingDate <= today)
            .MaxAsync(r => (DateOnly?)r.RatingDate, cancellationToken);
        var ratings = await db.ServiceRatings.AsNoTracking()
            .Where(r => r.EmployeeId == caller.EmployeeId && r.RatingDate >= period.StartDate && r.RatingDate <= period.EndDate)
            .GroupBy(r => new { r.RatingDate, r.Score })
            .Select(g => new { g.Key.RatingDate, g.Key.Score, Count = g.Count() })
            .ToListAsync(cancellationToken);
        var days = await GetSalesWorkingDaysAsync(period, calendarDays, cancellationToken);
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
        var scopes = dateScopes.Select(scope =>
        {
            var distribution = new int[5];
            foreach (var rating in ratings.Where(r => r.RatingDate >= scope.Start && r.RatingDate <= scope.End))
            {
                distribution[rating.Score - 1] += rating.Count;
            }

            var yesterday = today.AddDays(-1);
            var cutoff = scope.End < yesterday ? scope.End : yesterday;
            return BuildSalesScope(scope, today, days, targets[period.Id], actuals, profile, outstandingByKpi,
                settings, distribution, !dataDate.HasValue || dataDate < cutoff, !qualityDate.HasValue || qualityDate < cutoff,
                balances, KpiBalanceSnapshotReader.ClosingDate(scope.End, balanceToday));
        }).ToArray();

        // Same rule as PeriodLockGuard: a month is final once any LOCKED or CLOSED period (month, quarter, year) holds it.
        var firstMonth = previous[0].StartDate;
        var lockedPeriods = await db.EvaluationPeriods.AsNoTracking()
            .Where(p => (p.Status == PeriodStatus.Locked || p.Status == PeriodStatus.Closed)
                && p.StartDate <= period.EndDate && p.EndDate >= firstMonth)
            .Select(p => new { p.StartDate, p.EndDate }).ToListAsync(cancellationToken);
        bool IsClosed(EvaluationPeriod month) =>
            lockedPeriods.Any(l => l.StartDate <= month.StartDate && l.EndDate >= month.EndDate);
        var trend = previous.Select(p => new SalesTrendDto(p.Id, p.Code, p.StartDate,
            RoundSales(CalculateSalesBusinessRate(BuildSalesRateParts(p, targets[p.Id], actuals, profiles[p.Id]))),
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
            month.Kpis.Count(k => k.Status == "AT_RISK"), month.Kpis.Count(k => k.Status == "SLOW"),
            overdue, dueToday, actions.Count, waiting.InReviewCount + waiting.OpenAppealCount,
            BuildSalesRateParts(period, targets[period.Id], actuals, profile)
                .Select(p => new SalesRatePartDto(p.Kpi.Id, p.Kpi.Name, RoundSales(p.Share), RoundSales(p.Rate), p.Excluded))
                .ToArray(),
            month.Kpis.Count(k => k.Status is "AT_RISK" or "SLOW" or "ON_TRACK" or "MET"),
            month.Kpis.Count(k => k.Status == "NO_DATA"), month.Kpis.Count(k => k.Status == "NO_TARGET"),
            RankSalesPriority(month.Kpis, profileWeights));

        return new MySalesDashboardDto(await LoadSalesEmployeeAsync(caller, cancellationToken),
            new SalesPeriodDto(period.Id, period.Code, period.Name, period.StartDate, period.EndDate, IsClosed(period)), today,
            dataDate, qualityDate, overview, scopes, works, actions, waiting, trend);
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

        var results = await LoadSalesResultsAsync(caller.EmployeeId, period, kpiId, cancellationToken);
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
        var assignments = (await db.TargetAssignments.AsNoTracking()
            .Where(t => t.EmployeeId == employeeId && t.Status == TargetAssignmentStatus.Active
                && periodIds.Contains(t.EvaluationPeriodId))
            .Include(t => t.KpiDefinition).OrderBy(t => t.Id).ToListAsync(ct)).ToLookup(t => t.EvaluationPeriodId);

        var result = new Dictionary<Guid, SalesTarget[]>();
        foreach (var period in periods)
        {
            var rows = assignments[period.Id].Select(t => new SalesTarget(t.KpiDefinition, t.TargetValue)).ToArray();
            if (rows.Length == 0 && period.ParentPeriodId is Guid parentId && quarters.TryGetValue(parentId, out var quarter)
                && assignments.Contains(parentId))
            {
                var quarterDays = await GetSalesWorkingDaysAsync(quarter, calendarDays, ct);
                var monthDays = await GetSalesWorkingDaysAsync(period, calendarDays, ct);
                if (quarterDays.Count > 0)
                {
                    var ratio = (decimal)monthDays.Count / quarterDays.Count;
                    rows = assignments[parentId].Select(t => new SalesTarget(t.KpiDefinition,
                        Math.Round(t.TargetValue * ratio, 4, MidpointRounding.AwayFromZero))).ToArray();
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
        var kpiIds = targets.Values.SelectMany(t => t).Select(t => t.Kpi.Id).Distinct().ToArray();
        var start = periods[0].StartDate;
        var end = periods[^1].EndDate;
        var rows = await db.ActualProgresses.AsNoTracking()
            .Where(a => a.Status == ActualProgressStatus.Valid && a.TargetAssignment.EmployeeId == employeeId
                && a.ProgressDate >= start && a.ProgressDate <= end
                && kpiIds.Contains(a.TargetAssignment.KpiDefinitionId))
            .Select(a => new SalesActual(a.TargetAssignmentId, a.TargetAssignment.KpiDefinitionId,
                a.ProgressDate, a.Value, a.Denominator)).ToListAsync(ct);
        return rows.ToLookup(a => a.KpiId);
    }

    /// <summary>
    /// KPI leaves by period and their weights in the selected period's whole profile: root group weight times
    /// the share inside that group (<see cref="EvaluationProfileTree.LeafShares"/>).
    /// </summary>
    private async Task<(Dictionary<Guid, Dictionary<Guid, EvaluationProfileItem>> Leaves, Dictionary<Guid, decimal> ProfileWeights)>
        LoadSalesProfileAsync(Guid jobPositionId, List<EvaluationPeriod> periods, CancellationToken ct)
    {
        var start = periods[0].StartDate;
        var selected = periods[^1];
        var profiles = await db.EvaluationProfiles.AsNoTracking()
            .Include(p => p.EvaluationProfileItems).ThenInclude(i => i.KpiDefinition)
            .Where(p => p.JobPositionId == jobPositionId && (p.Status == EvaluationProfileStatus.Active
                    || (p.Status == EvaluationProfileStatus.Inactive && p.ApprovedAt != null))
                && p.EffectiveFrom <= selected.EndDate && (p.EffectiveTo == null || p.EffectiveTo >= start))
            .OrderByDescending(p => p.EffectiveFrom).ThenByDescending(p => p.Version).ThenBy(p => p.Id)
            .ToListAsync(ct);
        var itemsByPeriod = periods.ToDictionary(period => period.Id, period => profiles
            .Where(p => p.EffectiveFrom <= period.EndDate && (p.EffectiveTo == null || p.EffectiveTo >= period.StartDate))
            .OrderByDescending(p => p.EffectiveFrom <= period.StartDate)
            .FirstOrDefault()?.EvaluationProfileItems ?? []);
        var leaves = itemsByPeriod.ToDictionary(x => x.Key, x => x.Value
            .Where(i => i.KpiDefinitionId != null)
            .OrderBy(i => i.DisplayOrder).ThenBy(i => i.Id)
            .GroupBy(i => i.KpiDefinitionId!.Value).ToDictionary(g => g.Key, g => g.First()));
        var profileWeights = new Dictionary<Guid, decimal>();
        foreach (var root in EvaluationProfileTree.Build(itemsByPeriod[selected.Id]))
        {
            foreach (var (kpiId, share) in EvaluationProfileTree.LeafShares(root))
            {
                profileWeights.TryAdd(kpiId, root.Item.WeightPercent * share / 100m);
            }
        }

        return (leaves, profileWeights);
    }

    private static SalesScopeDto BuildSalesScope(
        SalesDateScope scope, DateOnly today, IReadOnlyList<DateOnly> monthDays, IReadOnlyList<SalesTarget> targets,
        ILookup<Guid, SalesActual> actuals, Dictionary<Guid, EvaluationProfileItem> profile,
        ILookup<Guid, SalesResultDto> outstanding, SystemParametersOptions settings, int[] ratingDistribution,
        bool corePartial, bool qualityPartial, Dictionary<(Guid, DateOnly), decimal> balances, DateOnly balanceDate)
    {
        var days = monthDays.Where(d => d >= scope.Start && d <= scope.End).ToArray();
        var elapsed = days.Count(d => d <= today);
        var remaining = days.Length - elapsed;
        decimal? expected = days.Length == 0 ? null : elapsed * 100m / days.Length;
        var rows = targets.OrderBy(t => profile.GetValueOrDefault(t.Kpi.Id)?.DisplayOrder ?? int.MaxValue)
            .ThenBy(t => t.Kpi.Code, StringComparer.Ordinal)
            .Select(t =>
            {
                var kpi = t.Kpi;
                var isSum = kpi.AggregationType == KpiAggregationType.Sum;
                var target = isSum && scope.Name != "MONTH"
                    ? monthDays.Count == 0 ? 0m : t.Value * days.Length / monthDays.Count
                    : t.Value;
                var isBalance = kpi.AggregationType == KpiAggregationType.Balance;
                var (actual, samples) = isBalance
                    ? (balances.TryGetValue((kpi.Id, balanceDate), out var balance) ? (decimal?)balance : null, (decimal?)null)
                    : AggregateSalesActual(t, actuals, scope.Start, scope.End);
                // Only volume KPIs have a percentage; quality, ratio and lower-is-better KPIs compare the value with the target.
                var rate = SupportsSalesPacing(kpi) ? AchievementSalesRate(kpi, actual, target) : null;
                var gap = SalesGap(kpi.Direction, target, actual);
                var pace = SupportsSalesPacing(kpi) && gap > 0m && remaining > 0 ? gap / remaining : null;
                var serviceRating = kpi.DataSource == KpiDataSource.ServiceRating;
                var pending = outstanding[kpi.Id].Where(r => r.State == "IN_REVIEW").ToArray();
                var returned = outstanding[kpi.Id].Where(r => r.State != "IN_REVIEW").ToArray();
                return new SalesKpiDto(kpi.Id, kpi.Code, kpi.Name, kpi.Unit, kpi.AggregationType.ToEnumString(),
                    serviceRating ? "SERVICE_RATING" : "CORE_BANKING",
                    RoundSales(profile.GetValueOrDefault(kpi.Id)?.WeightPercent), RoundSales(target)!.Value,
                    isBalance ? actual : RoundSales(actual), RoundSales(rate), RoundSales(gap), RoundSales(pace),
                    isBalance ? null : serviceRating ? ratingDistribution.Sum() : isSum ? null : RoundSales(samples),
                    kpi.Direction.ToEnumString(), SalesStatus(kpi, target, actual, rate, expected, settings),
                    isBalance ? !actual.HasValue : serviceRating ? qualityPartial : corePartial,
                    serviceRating ? ratingDistribution : null,
                    pending.Length, pending.Any(r => r.Value.HasValue) ? RoundSales(pending.Sum(r => r.Value)) : null,
                    returned.Length, returned.Any(r => r.Value.HasValue) ? RoundSales(returned.Sum(r => r.Value)) : null);
            }).ToArray();
        return new SalesScopeDto(scope.Name, scope.Start, scope.End, days.Length, elapsed, remaining, RoundSales(expected), rows);
    }

    private static (decimal? Actual, decimal? Samples) AggregateSalesActual(
        SalesTarget target, ILookup<Guid, SalesActual> actuals, DateOnly start, DateOnly end)
    {
        var rows = actuals[target.Kpi.Id].Where(a => a.Date >= start && a.Date <= end).ToArray();
        if (rows.Length == 0)
        {
            return (null, null);
        }

        var sum = rows.Sum(a => a.Value);
        if (target.Kpi.AggregationType == KpiAggregationType.Avg)
        {
            var observations = rows.Sum(a => a.Denominator ?? 1m);
            return (observations > 0m ? sum / observations : null, observations);
        }

        var denominator = rows.Sum(a => a.Denominator ?? 0m);
        var hasDenominator = rows.Any(a => a.Denominator.HasValue);
        decimal? actual = target.Kpi.AggregationType switch
        {
            KpiAggregationType.Ratio => PerformanceScoreFormula.ResolveActual(
                target.Kpi.AggregationType, target.Kpi.Unit, sum, denominator),
            KpiAggregationType.NoAggregation => rows.OrderByDescending(a => a.Date).ThenBy(a => a.AssignmentId)
                .ThenByDescending(a => a.Value).First().Value,
            _ => sum,
        };
        return (actual, hasDenominator ? denominator : rows.Length);
    }

    /// <summary>
    /// Every KPI of the period with its share in the business rate. Only volume KPIs with a target and data count;
    /// the others are listed with the reason they are left out. Weights come from the evaluation profile
    /// (equal weights when missing) and are normalised over the counted KPIs; no achievement cap is applied.
    /// </summary>
    private static SalesRatePart[] BuildSalesRateParts(
        EvaluationPeriod period, IReadOnlyList<SalesTarget> targets, ILookup<Guid, SalesActual> actuals,
        Dictionary<Guid, EvaluationProfileItem> profile)
    {
        var parts = targets.OrderBy(t => profile.GetValueOrDefault(t.Kpi.Id)?.DisplayOrder ?? int.MaxValue)
            .ThenBy(t => t.Kpi.Code, StringComparer.Ordinal)
            .Select(t =>
            {
                if (!SupportsSalesPacing(t.Kpi))
                {
                    return new SalesRatePart(t.Kpi, null, null, null, "NOT_VOLUME");
                }

                if (!IsSalesTargetValid(t.Kpi.Direction, t.Value))
                {
                    return new SalesRatePart(t.Kpi, null, null, null, "NO_TARGET");
                }

                var rate = AchievementSalesRate(t.Kpi, AggregateSalesActual(t, actuals, period.StartDate, period.EndDate).Actual, t.Value);
                return new SalesRatePart(t.Kpi, rate, profile.GetValueOrDefault(t.Kpi.Id)?.WeightPercent, null,
                    rate.HasValue ? null : "NO_DATA");
            }).ToArray();
        var counted = parts.Where(p => p.Excluded is null).ToArray();
        if (counted.Length == 0)
        {
            return parts;
        }

        var equalWeight = 100m / counted.Length;
        var totalWeight = counted.Sum(p => p.Weight ?? equalWeight);
        return parts.Select(p => p.Excluded is null
            ? p with { Share = totalWeight > 0m ? (p.Weight ?? equalWeight) * 100m / totalWeight : 100m / counted.Length }
            : p).ToArray();
    }

    private static decimal? CalculateSalesBusinessRate(IReadOnlyList<SalesRatePart> parts)
    {
        var counted = parts.Where(p => p.Excluded is null).ToArray();
        return counted.Length == 0 ? null : counted.Sum(p => p.Rate!.Value * p.Share!.Value) / 100m;
    }

    /// <summary>
    /// Distance to the threshold in the KPI's unit (percentage points for % KPIs), 0 once met: the shortfall for
    /// higher-is-better, the excess for lower-is-better and the absolute difference for on-target KPIs.
    /// </summary>
    private static decimal? SalesGap(KpiDirection direction, decimal target, decimal? actual) =>
        !actual.HasValue || !IsSalesTargetValid(direction, target) ? null : direction switch
        {
            KpiDirection.LowerBetter => Math.Max(0m, actual.Value - target),
            KpiDirection.OnTarget => Math.Abs(actual.Value - target),
            _ => Math.Max(0m, target - actual.Value),
        };

    private static bool SupportsSalesPacing(KpiDefinition kpi) =>
        kpi.AggregationType == KpiAggregationType.Sum && kpi.Direction == KpiDirection.HigherBetter;

    private static bool IsSalesTargetValid(KpiDirection direction, decimal target) =>
        direction == KpiDirection.LowerBetter ? target >= 0m : target > 0m;

    private static decimal? AchievementSalesRate(KpiDefinition kpi, decimal? actual, decimal target) =>
        actual.HasValue && IsSalesTargetValid(kpi.Direction, target)
            ? PerformanceScoreFormula.AchievementPercent(kpi.Direction, kpi.Unit, actual.Value, target)
            : null;

    private static decimal? RoundSales(decimal? value) =>
        value.HasValue ? Math.Round(value.Value, 2, MidpointRounding.AwayFromZero) : null;

    private static string SalesStatus(KpiDefinition kpi, decimal target, decimal? actual, decimal? rate, decimal? expected,
        SystemParametersOptions settings)
    {
        if (!IsSalesTargetValid(kpi.Direction, target))
        {
            return "NO_TARGET";
        }

        if (!actual.HasValue)
        {
            return "NO_DATA";
        }

        if (kpi.Direction == KpiDirection.LowerBetter)
        {
            return actual.Value <= target ? "MET" : "AT_RISK";
        }

        if (!SupportsSalesPacing(kpi))
        {
            var miss = kpi.Direction == KpiDirection.OnTarget ? Math.Abs(actual.Value - target) : target - actual.Value;
            return miss <= 0m ? "MET" : miss <= settings.PersonalQualityTolerance ? "SLOW" : "AT_RISK";
        }

        if (rate >= 100m)
        {
            return "MET";
        }

        if (rate >= expected * settings.PersonalOnTrackPercent / 100m)
        {
            return "ON_TRACK";
        }

        return rate >= expected * settings.PersonalSlowPercent / 100m ? "SLOW" : "AT_RISK";
    }

    /// <summary>
    /// Orders the AT_RISK and SLOW KPIs (BR-07, 18/12/2026): AT_RISK first, then larger adverse gap relative to the
    /// target (the gap is already oriented by direction), then higher weight in the whole evaluation profile, then KPI
    /// code. Ranking only: statuses and scores are unchanged. A criterion some KPIs of a tie lack (no target, KPI not
    /// in the profile) is skipped for that tie.
    /// </summary>
    internal static IReadOnlyList<Guid> RankSalesPriority(
        IEnumerable<SalesKpiDto> kpis, IReadOnlyDictionary<Guid, decimal> profileWeights)
    {
        Func<SalesKpiDto, decimal?>[] criteria =
        [
            k => k.Status == "AT_RISK" ? 1m : 0m,
            k => k.Gap is decimal gap && k.Target != 0m ? gap / Math.Abs(k.Target) : null,
            k => profileWeights.TryGetValue(k.KpiId, out var weight) ? weight : null,
        ];
        return RankSalesTie(kpis.Where(k => k.Status is "AT_RISK" or "SLOW").ToList(), criteria, 0)
            .Select(k => k.KpiId).ToArray();
    }

    private static IEnumerable<SalesKpiDto> RankSalesTie(
        List<SalesKpiDto> tie, Func<SalesKpiDto, decimal?>[] criteria, int index)
    {
        if (tie.Count <= 1 || index == criteria.Length)
        {
            return tie.OrderBy(k => k.Code, StringComparer.Ordinal);
        }

        var criterion = criteria[index];
        return tie.Any(k => criterion(k) is null)
            ? RankSalesTie(tie, criteria, index + 1)
            : tie.GroupBy(k => criterion(k)!.Value).OrderByDescending(g => g.Key)
                .SelectMany(g => RankSalesTie(g.ToList(), criteria, index + 1));
    }

    private sealed record SalesTarget(KpiDefinition Kpi, decimal Value);
    private sealed record SalesRatePart(KpiDefinition Kpi, decimal? Rate, decimal? Weight, decimal? Share, string? Excluded);
    private sealed record SalesActual(Guid AssignmentId, Guid KpiId, DateOnly Date, decimal Value, decimal? Denominator);
    private sealed record SalesDateScope(string Name, DateOnly Start, DateOnly End);


    private IQueryable<Work> OpenSalesWorks(Guid employeeId) => db.Works.AsNoTracking()
        .Where(w => w.AssigneeEmployeeId == employeeId && w.Status != WorkStatus.Done
            && w.Status != WorkStatus.Verified && w.Status != WorkStatus.Cancelled);

    private async Task<(SalesWorkDto[] Works, int Overdue, int DueToday)> LoadSalesWorksAsync(
        Guid employeeId, DateOnly today, CancellationToken ct)
    {
        var due = OpenSalesWorks(employeeId)
            .Where(w => w.Status != WorkStatus.Submitted && w.PlannedEndDate <= today)
            .Select(w => new { Work = w, Overdue = w.PlannedEndDate < today || w.Status == WorkStatus.Overdue });
        var counts = await due.GroupBy(w => w.Overdue)
            .Select(g => new { Overdue = g.Key, Count = g.Count() }).ToDictionaryAsync(g => g.Overdue, g => g.Count, ct);
        var works = await due.OrderBy(w => w.Overdue).ThenByDescending(w => w.Work.PlannedEndDate)
            .ThenBy(w => w.Work.Code).ThenBy(w => w.Work.Id).Take(20)
            .Select(w => new
            {
                w.Work.Id,
                w.Work.Code,
                w.Work.Title,
                w.Work.CustomerCif,
                w.Work.CustomerName,
                w.Work.TargetValue,
                w.Work.PlannedEndDate,
                w.Overdue,
                Kpi = db.WorkTypeKpis.Where(k => k.WorkTypeId == w.Work.WorkTypeId)
                    .OrderBy(k => k.KpiDefinition.Code).ThenBy(k => k.KpiDefinitionId)
                    .Select(k => new { k.KpiDefinitionId, k.KpiDefinition.Name }).FirstOrDefault(),
            }).ToListAsync(ct);
        return (works.Select(w => new SalesWorkDto(w.Id, w.Code, w.Title, w.CustomerCif, w.CustomerName,
            w.Kpi?.KpiDefinitionId, w.Kpi?.Name, RoundSales(w.TargetValue), w.PlannedEndDate!.Value,
            w.Overdue ? "OVERDUE" : "TODAY")).ToArray(), counts.GetValueOrDefault(true), counts.GetValueOrDefault(false));
    }

    private async Task<SalesOutstanding[]> LoadSalesResultsAsync(
        Guid employeeId, EvaluationPeriod period, Guid? kpiId, CancellationToken ct)
    {
        var from = new DateTimeOffset(period.StartDate.ToDateTime(TimeOnly.MinValue), TimeSpan.Zero);
        var until = new DateTimeOffset(period.EndDate.ToDateTime(TimeOnly.MaxValue), TimeSpan.Zero);
        var mine = db.ResultSubmissions.AsNoTracking()
            .Where(s => s.SubmitterEmployeeId == employeeId && s.Status != SubmissionStatus.Draft);
        var query = mine.Where(s => s.Work.AssigneeEmployeeId == employeeId
            && s.SubmittedAt >= from && s.SubmittedAt <= until
            && !mine.Any(newer => newer.WorkId == s.WorkId && newer.SubmissionNo > s.SubmissionNo)
            && db.WorkTypeKpis.Any(k => k.WorkTypeId == s.Work.WorkTypeId && (kpiId == null || k.KpiDefinitionId == kpiId)));
        var rows = await query.OrderByDescending(s => s.SubmittedAt).ThenBy(s => s.Id)
            .Select(s => new
            {
                s.Id,
                s.Status,
                s.WorkId,
                s.Work.WorkTypeId,
                s.Work.Code,
                s.Work.CustomerCif,
                s.Work.TargetValue,
                Total = db.WorkTransactions.Count(t => t.WorkId == s.WorkId),
                Matched = db.WorkTransactions.Count(t => t.WorkId == s.WorkId && t.Status == WorkTransactionStatus.Matched),
                NotMatched = db.WorkTransactions.Count(t => t.WorkId == s.WorkId && t.Status == WorkTransactionStatus.NotMatched),
                MismatchReason = db.WorkTransactions
                    .Where(t => t.WorkId == s.WorkId && t.Status == WorkTransactionStatus.NotMatched)
                    .OrderBy(t => t.CreatedAt).ThenBy(t => t.TransactionCode).Select(t => t.Reason).FirstOrDefault(),
                Verification = s.Verifications.OrderByDescending(v => v.RoundNo).ThenByDescending(v => v.VerifiedAt)
                    .ThenBy(v => v.Id).Select(v => new { v.Decision, v.Comment }).FirstOrDefault(),
            }).ToListAsync(ct);

        var workTypeIds = rows.Select(r => r.WorkTypeId!.Value).Distinct().ToArray();
        var mappings = (await db.WorkTypeKpis.AsNoTracking()
            .Where(k => workTypeIds.Contains(k.WorkTypeId) && (kpiId == null || k.KpiDefinitionId == kpiId))
            .OrderBy(k => k.KpiDefinition.Code).ThenBy(k => k.KpiDefinitionId)
            .Select(k => new { k.WorkTypeId, k.KpiDefinitionId, k.KpiDefinition.Name }).ToListAsync(ct))
            .ToLookup(k => k.WorkTypeId);

        var result = new List<SalesOutstanding>();
        foreach (var row in rows)
        {
            var match = MySubmissionService.MatchStatusOf(row.Total, row.Matched, row.NotMatched);
            var decision = row.Verification?.Decision;
            var (state, reason) = (decision, match, row.Status) switch
            {
                (VerificationDecision.Rejected or VerificationDecision.NeedMoreInfo, _, _) =>
                    ("REWORK", row.Verification!.Comment),
                (_, VerificationMatchStatus.NotMatched, _) => ("NOT_MATCHED", row.MismatchReason),
                (_, VerificationMatchStatus.InReview, _) => ("IN_REVIEW", null),
                (null or VerificationDecision.Pending, _, SubmissionStatus.Submitted or SubmissionStatus.UnderReview) =>
                    ("IN_REVIEW", null),
                _ => (null, null),
            };
            var kpis = mappings[row.WorkTypeId!.Value].DistinctBy(k => k.KpiDefinitionId)
                .Select(k => new SalesMappedKpi(k.KpiDefinitionId, k.Name)).ToArray();
            if (state is not null && kpis.Length > 0)
            {
                result.Add(new SalesOutstanding(new SalesResultDto(row.Id, row.WorkId, row.Code, row.CustomerCif,
                    row.TargetValue, state, reason), kpis));
            }
        }

        return result.ToArray();
    }

    private sealed record SalesOutstanding(SalesResultDto Result, SalesMappedKpi[] Kpis);
    private sealed record SalesMappedKpi(Guid Id, string Name);
}
