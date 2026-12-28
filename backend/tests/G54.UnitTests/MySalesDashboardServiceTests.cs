using G54.BLL.Common.Exceptions;
using G54.BLL.Dtos.Dashboard;
using G54.BLL.Services;
using G54.DAL.Entities;

namespace G54.UnitTests;

public sealed class MySalesDashboardServiceTests
{
    private static readonly string[] ScopeNames = ["MONTH", "WEEK", "DAY"];
    private static readonly int[] ScopeDayCounts = [23, 5, 1];
    private static readonly int[] ScopeElapsedCounts = [11, 2, 0];
    private static readonly int[] ScopeRemainingCounts = [12, 3, 1];
    private static readonly decimal[] ScopeTargets = [230m, 50m, 10m];
    private static readonly string[] ActionTypes = ["NOT_MATCHED", "REWORK", "REWORK", "TARGET_CONFIRMATION"];
    private static readonly string[] ActionReasons = ["Wrong amount", "More evidence", "Rejected", "Xác nhận chỉ tiêu năm 2027"];
    private static readonly string[] ResultCodes = ["MISMATCH", "REWORK", "REJECTED", "REVIEW", "RECONCILING"];

    // Refactor 3.3: a period starts at 00:00 Vietnam time and ends before 00:00 of the day after it.
    [Theory]
    [InlineData("2026-12-01T00:00:00+07:00", true)]
    [InlineData("2026-12-01T06:59:00+07:00", true)]
    [InlineData("2026-12-01T07:00:00+07:00", true)]
    [InlineData("2027-01-01T00:00:00+07:00", false)]
    [InlineData("2027-01-01T06:59:00+07:00", false)]
    [InlineData("2027-01-01T07:00:00+07:00", false)]
    public async Task OutstandingResults_UseVietnameseDays(string sentAt, bool inPeriod)
    {
        using var data = new SalesDashboardTestData();
        var work = data.Work("WK-EDGE", null, WorkStatus.Submitted, data.WorkType(data.Kpi("KPI-EDGE")));
        data.Submit(work, DateTimeOffset.Parse(sentAt, System.Globalization.CultureInfo.InvariantCulture));
        await data.Db.SaveChangesAsync();

        var results = await SalesResultReader.LoadAsync(
            data.Db, [data.Employee.Id], data.Month.StartDate, data.Month.EndDate, null, CancellationToken.None);

        Assert.Equal(inPeriod ? 1 : 0, results.Length);
    }

    [Fact]
    public async Task ScopesCalculateWorkingDaysTargetsActualGapAndPace()
    {
        using var data = new SalesDashboardTestData();
        var kpi = data.Kpi("A");
        kpi.MaxAchievementPercent = 80m;
        var target = data.Target(kpi, data.Month, 230m);
        data.Actual(target, new DateOnly(2026, 12, 1), 30m);
        data.Actual(target, data.Today.AddDays(-1), 25m);
        data.Actual(target, data.Today, 12.125m);
        data.Actual(data.Target(kpi, data.Month, 100m, data.OtherEmployee, TargetAssignmentStatus.Draft), data.Today, 400m);
        await data.SaveAsync();

        var dashboard = await data.Service.GetSalesAsync(data.Account.Id, null);
        Assert.Equal(ScopeNames, dashboard.Scopes.Select(s => s.Scope));
        Assert.Equal(ScopeDayCounts, dashboard.Scopes.Select(s => s.TotalWorkingDays));
        Assert.Equal(ScopeElapsedCounts, dashboard.Scopes.Select(s => s.ElapsedWorkingDays));
        Assert.Equal(ScopeRemainingCounts, dashboard.Scopes.Select(s => s.RemainingWorkingDays));
        Assert.Equal<decimal?>([47.83m, 40m, 0m], dashboard.Scopes.Select(s => s.ExpectedRate));
        var metrics = dashboard.Scopes.Select(s => Assert.Single(s.Kpis)).ToArray();
        Assert.Equal(ScopeTargets, metrics.Select(k => k.Target));
        Assert.Equal<decimal?>([67.13m, 37.13m, 12.13m], metrics.Select(k => k.Actual));
        Assert.Equal<decimal?>([29.18m, 74.25m, 121.25m], metrics.Select(k => k.AchievementRate));
        Assert.Equal<decimal?>([162.88m, 12.88m, 0m], metrics.Select(k => k.Gap));
        // Closed total 55 over 12 days left, today included; the day is already over its share.
        Assert.Equal<decimal?>([14.58m, 8.33m, null], metrics.Select(k => k.RequiredDailyPace));
        Assert.All(metrics, k => Assert.Null(k.SampleCount));
        Assert.Equal("AT_RISK", metrics[0].Status);
        Assert.Equal("ON_TRACK", metrics[1].Status);
        Assert.Equal(("UNCLASSIFIED", "NO_CLOSED_DAY"), (metrics[2].Status, metrics[2].StatusReason));
        Assert.Equal(1, dashboard.Overview.AtRiskKpiCount);
        Assert.Equal("Branch", dashboard.Employee.BranchName);
        Assert.Equal("Sales office", dashboard.Employee.DepartmentName);
    }

    [Fact]
    public async Task ProrationUsesQuarterWorkingDaysAndOnlyCallersMatchingKpi()
    {
        using var data = new SalesDashboardTestData();
        var kpi = data.Kpi("A");
        var quarter = data.Period(new(2026, 12, 1), new(2026, 12, 30), PeriodType.Quarter);
        var month = data.Period(new(2026, 12, 14), new(2026, 12, 18));
        month.ParentPeriodId = quarter.Id;
        data.Target(kpi, quarter, 220m);
        var prior = data.Target(kpi, month, 10, status: TargetAssignmentStatus.Draft);
        data.Actual(prior, data.Today, 24m);
        data.Actual(data.Target(kpi, quarter, 900m, data.OtherEmployee), data.Today, 90m);
        data.Actual(prior, data.Today.AddDays(-3), 90m);
        await data.SaveAsync();

        var result = await data.Service.GetSalesAsync(data.Account.Id, month.Id);
        Assert.All(result.Scopes.Take(2), scope => Assert.Equal(50m, Assert.Single(scope.Kpis).Target));
        var day = Assert.Single(result.Scopes[2].Kpis);
        Assert.Equal(10m, day.Target);
        Assert.Equal(24m, day.Actual);
        Assert.Equal(48m, result.Overview.BusinessRate);
    }

    [Theory]
    [InlineData(KpiAggregationType.Sum, false, 60)]
    [InlineData(KpiAggregationType.Avg, true, 20)]
    [InlineData(KpiAggregationType.Avg, false, 30)]
    [InlineData(KpiAggregationType.Ratio, true, 20)]
    public async Task AggregationUsesValidRowsOfAnyOfTheCallersTargets(KpiAggregationType aggregation, bool denominators, int expected)
    {
        using var data = new SalesDashboardTestData();
        var kpi = data.Kpi("A", aggregation);
        var target = data.Target(kpi, data.Month, 100m);
        var quarter = data.Target(kpi, data.Period(new(2026, 10, 1), new(2026, 12, 31), PeriodType.Quarter), 300m);
        data.Actual(target, data.Today, 20m, denominators ? 1m : null);
        data.Actual(quarter, data.Today, 40m, denominators ? 2m : null);
        data.Actual(quarter, data.Month.StartDate.AddDays(-1), 999m);
        data.Actual(target, data.Today, 1000m, status: ActualProgressStatus.Invalid);
        await data.SaveAsync();

        var result = await data.Service.GetSalesAsync(data.Account.Id, null);
        var metric = Assert.Single(result.Scopes[0].Kpis);
        Assert.Equal((decimal)expected, metric.Actual);
        Assert.Equal(aggregation == KpiAggregationType.Sum ? (decimal?)null : denominators ? 3m : 2m, metric.SampleCount);
        if (aggregation != KpiAggregationType.Sum)
        {
            // Quality KPIs get the distance to the threshold but never a daily pace.
            Assert.Equal(Math.Max(0m, 100m - expected), metric.Gap);
            Assert.Null(metric.RequiredDailyPace);
            Assert.Null(result.Overview.BusinessRate);
            Assert.Equal(100m, Assert.Single(result.Scopes[2].Kpis).Target);
        }
    }

    [Fact]
    public async Task BalanceIgnoresActualProgressOnAllTargetVersions()
    {
        // KPI-CALC CP-D05: a BALANCE row requires a confirmed snapshot at the closing date.
        using var data = new SalesDashboardTestData();
        var kpi = data.Kpi("A", KpiAggregationType.Balance);
        var target = data.Target(kpi, data.Month, 100m);
        var quarter = data.Target(kpi, data.Period(new(2026, 10, 1), new(2026, 12, 31), PeriodType.Quarter), 300m);
        data.Actual(target, data.Today.AddDays(-1), 20m);
        data.Actual(quarter, data.Today.AddDays(-1), 40m);
        await data.SaveAsync();

        var result = await data.Service.GetSalesAsync(data.Account.Id, null);
        var metric = Assert.Single(result.Scopes[0].Kpis);
        Assert.Null(metric.Actual);
        Assert.Equal("NO_DATA", metric.Status);
        Assert.Null(metric.SampleCount);
        Assert.Null(metric.Gap);
        Assert.Null(metric.RequiredDailyPace);
        Assert.Null(result.Overview.BusinessRate);
        Assert.Equal(100m, Assert.Single(result.Scopes[2].Kpis).Target);
    }

    [Fact]
    public async Task AverageCountsEachRowWithoutADenominatorAsOneObservation()
    {
        using var data = new SalesDashboardTestData();
        var kpi = data.Kpi("A", KpiAggregationType.Avg);
        var target = data.Target(kpi, data.Month, 5m);
        data.Actual(target, data.Today.AddDays(-1), 4m);
        data.Actual(target, data.Today, 10m, denominator: 2m);
        await data.SaveAsync();

        var result = await data.Service.GetSalesAsync(data.Account.Id, null);
        var metric = Assert.Single(result.Scopes[0].Kpis);
        Assert.Equal(4.67m, metric.Actual);
        Assert.Equal(3m, metric.SampleCount);
    }

    [Theory]
    [InlineData(KpiAggregationType.Sum, 0, null, "NO_TARGET")]
    [InlineData(KpiAggregationType.Sum, 10000, null, "NO_DATA")]
    [InlineData(KpiAggregationType.Sum, 10000, 10000, "MET")]
    [InlineData(KpiAggregationType.Sum, 10000, 7125, "ON_TRACK")]
    [InlineData(KpiAggregationType.Sum, 10000, 7124, "SLOW")]
    [InlineData(KpiAggregationType.Sum, 10000, 6375, "SLOW")]
    [InlineData(KpiAggregationType.Sum, 10000, 6374, "AT_RISK")]
    [InlineData(KpiAggregationType.Avg, 500, 500, "ON_TRACK")]
    [InlineData(KpiAggregationType.Avg, 500, 470, "SLOW")]
    [InlineData(KpiAggregationType.Avg, 500, 469, "AT_RISK")]
    public async Task StatusUsesUnroundedValuesInContractOrder(KpiAggregationType aggregation, int targetCents, int? actualCents, string status)
    {
        using var data = new SalesDashboardTestData(confirmSources: actualCents.HasValue);
        var period = data.Period(new(2026, 12, 11), new(2026, 12, 16));
        var target = data.Target(
            data.Kpi(aggregation == KpiAggregationType.Avg ? "KPI_CSAT" : "A", aggregation), period, targetCents / 100m);
        if (actualCents is int value)
        {
            data.Actual(target, data.Today.AddDays(-1), value / 100m);
        }

        await data.SaveAsync();
        var dashboard = await data.Service.GetSalesAsync(data.Account.Id, period.Id);
        Assert.Equal(75m, dashboard.Overview.ExpectedRate);
        Assert.Equal(status, Assert.Single(dashboard.Scopes[0].Kpis).Status);
        Assert.Equal(status == "SLOW" ? 1 : 0, dashboard.Overview.SlowKpiCount);
    }

    [Theory]
    [InlineData("%", 25300)]
    [InlineData("ratio", 253)]
    public async Task RatioActualScalesOnlyPercentageUnits(string unit, int expectedActualCents)
    {
        using var data = new SalesDashboardTestData();
        var kpi = data.Kpi("RATIO", KpiAggregationType.Ratio);
        kpi.Unit = unit;
        data.Actual(data.Target(kpi, data.Month, 100m), data.Today, 253m, 100m);
        await data.SaveAsync();

        var dashboard = await data.Service.GetSalesAsync(data.Account.Id, null);
        var metric = Assert.Single(dashboard.Scopes[0].Kpis);
        Assert.Equal(expectedActualCents / 100m, metric.Actual);
        Assert.Null(metric.AchievementRate);
    }

    [Theory]
    [InlineData(KpiDirection.LowerBetter, -1, null, "NO_TARGET", "LOWER_BETTER", null)]
    [InlineData(KpiDirection.LowerBetter, 0, null, "NO_DATA", "LOWER_BETTER", null)]
    [InlineData(KpiDirection.LowerBetter, 0, 0, "ON_TRACK", "LOWER_BETTER", 0)]
    [InlineData(KpiDirection.LowerBetter, 0, 253, "AT_RISK", "LOWER_BETTER", 253)]
    [InlineData(KpiDirection.LowerBetter, 200, 199, "ON_TRACK", "LOWER_BETTER", 0)]
    [InlineData(KpiDirection.LowerBetter, 200, 200, "ON_TRACK", "LOWER_BETTER", 0)]
    [InlineData(KpiDirection.LowerBetter, 200, 253, "SLOW", "LOWER_BETTER", 53)]
    [InlineData(KpiDirection.LowerBetter, 200, 301, "AT_RISK", "LOWER_BETTER", 101)]
    [InlineData(KpiDirection.OnTarget, 0, 0, "NO_TARGET", "ON_TARGET", null)]
    [InlineData(KpiDirection.OnTarget, 500, null, "NO_DATA", "ON_TARGET", null)]
    [InlineData(KpiDirection.OnTarget, 500, 500, "UNCLASSIFIED", "ON_TARGET", 0)]
    [InlineData(KpiDirection.OnTarget, 500, 480, "UNCLASSIFIED", "ON_TARGET", 20)]
    [InlineData(KpiDirection.OnTarget, 500, 521, "UNCLASSIFIED", "ON_TARGET", 21)]
    public async Task DirectionControlsAchievementStatusAndPacing(
        KpiDirection direction, int targetCents, int? actualCents, string status, string directionName, int? gapCents)
    {
        using var data = new SalesDashboardTestData(confirmSources: actualCents.HasValue);
        var kpi = data.Kpi(direction == KpiDirection.LowerBetter ? "KPI_1STAR_RATE" : "ON_TARGET",
            direction == KpiDirection.LowerBetter ? KpiAggregationType.Ratio : KpiAggregationType.Sum);
        kpi.Direction = direction;
        kpi.Unit = "%";
        kpi.MaxAchievementPercent = 80m;
        var target = data.Target(kpi, data.Month, targetCents / 100m);
        if (actualCents is int value)
        {
            data.Actual(target, data.Today.AddDays(-1), value / 100m, 100m);
        }

        await data.SaveAsync();
        var dashboard = await data.Service.GetSalesAsync(data.Account.Id, null);
        var metric = Assert.Single(dashboard.Scopes[0].Kpis);
        Assert.Equal(directionName, metric.Direction);
        Assert.Null(metric.AchievementRate);
        Assert.Equal(status, metric.Status);
        // Lower-is-better: the excess over the limit; on-target: the absolute difference; 0 once met.
        Assert.Equal(gapCents / 100m, metric.Gap);
        Assert.Null(metric.RequiredDailyPace);
        Assert.Null(dashboard.Overview.BusinessRate);
    }

    [Fact]
    public async Task BusinessRateAndPaceOnlyUseHigherBetterSumKpis()
    {
        using var data = new SalesDashboardTestData();
        var lower = data.Kpi("LOWER");
        lower.Direction = KpiDirection.LowerBetter;
        var onTarget = data.Kpi("ON_TARGET");
        onTarget.Direction = KpiDirection.OnTarget;
        var average = data.Kpi("AVERAGE", KpiAggregationType.Avg);
        var higher = data.Kpi("HIGHER");
        var previous = data.Period(new(2026, 11, 1), new(2026, 11, 30));
        data.Actual(data.Target(lower, previous, 100m), previous.StartDate, 50m);
        data.Actual(data.Target(lower, data.Month, 100m), data.Today, 50m);
        data.Actual(data.Target(onTarget, data.Month, 100m), data.Today, 50m);
        data.Actual(data.Target(average, data.Month, 100m), data.Today, 50m);
        data.Actual(data.Target(higher, data.Month, 100m), data.Today, 65m);
        await data.SaveAsync();

        var dashboard = await data.Service.GetSalesAsync(data.Account.Id, null);
        Assert.Equal(65m, dashboard.Overview.BusinessRate);
        Assert.Equal<decimal?>([null, 65m], dashboard.Trend.Select(month => month.BusinessRate));
        foreach (var metric in dashboard.Scopes[0].Kpis)
        {
            Assert.Equal(metric.KpiId == lower.Id ? 0m : metric.KpiId == higher.Id ? 35m : 50m, metric.Gap);
            Assert.Equal(metric.KpiId == higher.Id ? 8.33m : null, metric.RequiredDailyPace);
        }

        // "Cách tính": every KPI is listed; only the volume KPI counts, with the whole weight.
        var parts = dashboard.Overview.BusinessRateParts;
        Assert.Equal(4, parts.Count);
        var counted = Assert.Single(parts, p => p.ExcludedReason is null);
        Assert.Equal((higher.Id, 100m, 65m), (counted.KpiId, counted.WeightShare!.Value, counted.AchievementRate!.Value));
        Assert.All(parts.Where(p => p.KpiId != higher.Id), p =>
        {
            Assert.Equal("NOT_VOLUME", p.ExcludedReason);
            Assert.Null(p.WeightShare);
            Assert.Null(p.AchievementRate);
        });
    }

    [Fact]
    public async Task BusinessRatePartsNormaliseWeightsAndExplainMissingTargetsAndData()
    {
        using var data = new SalesDashboardTestData(confirmSources: false);
        var deposit = data.Kpi("DEPOSIT");
        var cards = data.Kpi("CARDS");
        var loans = data.Kpi("LOANS");
        var fees = data.Kpi("FEES");
        data.Actual(data.Target(deposit, data.Month, 100m), data.Today, 70m);
        data.Actual(data.Target(cards, data.Month, 10m), data.Today, 4m);
        data.Target(loans, data.Month, 50m);
        data.Actual(data.Target(fees, data.Month, 0m), data.Today, 9m);
        await data.SaveAsync();

        var dashboard = await data.Service.GetSalesAsync(data.Account.Id, null);
        var parts = dashboard.Overview.BusinessRateParts.ToDictionary(p => p.KpiId);
        // Two counted KPIs without profile weights share 50/50: (70 + 40) / 2 = 55.
        Assert.Equal(55m, dashboard.Overview.BusinessRate);
        Assert.Equal((50m, 70m), (parts[deposit.Id].WeightShare!.Value, parts[deposit.Id].AchievementRate!.Value));
        Assert.Equal((50m, 40m), (parts[cards.Id].WeightShare!.Value, parts[cards.Id].AchievementRate!.Value));
        Assert.Equal("NO_DATA", parts[loans.Id].ExcludedReason);
        Assert.Equal("NO_TARGET", parts[fees.Id].ExcludedReason);
        Assert.Equal(100m, parts.Values.Sum(p => p.WeightShare ?? 0m));
    }

    [Fact]
    public async Task MonthsAreClosedOnlyUnderALockedOrClosedPeriod()
    {
        using var data = new SalesDashboardTestData();
        var october = data.Period(new(2026, 10, 1), new(2026, 10, 31));
        var november = data.Period(new(2026, 11, 1), new(2026, 11, 30));
        // A closed period holding October makes it final; November stays open; IN_REVIEW is not final either.
        data.Period(new(2026, 7, 1), new(2026, 10, 31), PeriodType.Quarter).Status = PeriodStatus.Closed;
        november.Status = PeriodStatus.InReview;
        await data.SaveAsync();

        var dashboard = await data.Service.GetSalesAsync(data.Account.Id, null);
        var closed = dashboard.Trend.ToDictionary(t => t.PeriodId, t => t.IsClosed);
        Assert.True(closed[october.Id]);
        Assert.False(closed[november.Id]);
        Assert.False(closed[data.Month.Id]);
        Assert.False(dashboard.Period.IsClosed);
    }

    [Fact]
    public async Task RiskDenominatorCountsEvaluatedKpisAndKeepsAValidZero()
    {
        using var data = new SalesDashboardTestData();
        data.Actual(data.Target(data.Kpi("DEPOSIT"), data.Month, 100m), data.Today, 70m);
        data.Actual(data.Target(data.Kpi("CARDS"), data.Month, 10m), data.Today, 0m);
        data.Target(data.Kpi("LOANS", KpiAggregationType.Avg), data.Month, 50m);
        data.Actual(data.Target(data.Kpi("FEES"), data.Month, 0m), data.Today, 9m);
        await data.SaveAsync();

        var overview = (await data.Service.GetSalesAsync(data.Account.Id, null)).Overview;
        // A recorded 0 is evaluated; only missing data and missing targets leave the denominator.
        Assert.Equal((4, 2, 1, 1), (overview.KpiCount, overview.EvaluatedKpiCount, overview.NoDataKpiCount,
            overview.NoTargetKpiCount));
    }

    [Fact]
    public async Task OnlyUnassignedOrMissingDataKpisLeaveAZeroDenominatorAndNoPriority()
    {
        using var data = new SalesDashboardTestData(confirmSources: false);
        data.Target(data.Kpi("LOANS"), data.Month, 50m);
        data.Target(data.Kpi("FEES"), data.Month, 0m);
        await data.SaveAsync();

        var overview = (await data.Service.GetSalesAsync(data.Account.Id, null)).Overview;
        Assert.Equal((0, 1, 1), (overview.EvaluatedKpiCount, overview.NoDataKpiCount, overview.NoTargetKpiCount));
        Assert.Empty(overview.PriorityKpiIds);
    }

    [Theory]
    [InlineData(EvaluationProfileStatus.Draft)]
    [InlineData(EvaluationProfileStatus.PendingApproval)]
    [InlineData(EvaluationProfileStatus.Active)]
    public async Task SalesWeightsUseApprovedProfileAtPeriodStart(EvaluationProfileStatus laterStatus)
    {
        using var data = new SalesDashboardTestData();
        var deposit = data.Kpi("DEPOSIT");
        var cards = data.Kpi("CARDS");
        data.Actual(data.Target(deposit, data.Month, 100m), data.Today, 100m);
        data.Actual(data.Target(cards, data.Month, 100m), data.Today, 0m);

        foreach (var version in new[] { 1, 2 })
        {
            var profile = new EvaluationProfile
            {
                Id = Guid.NewGuid(),
                JobPositionId = data.Employee.JobPositionId,
                Code = "SALES",
                Name = "Sales",
                Version = version,
                EffectiveFrom = version == 1 ? data.Month.StartDate : data.Today,
                Status = version == 1 ? EvaluationProfileStatus.Active : laterStatus,
                ApprovedAt = version == 1 || laterStatus == EvaluationProfileStatus.Active
                    ? new DateTimeOffset(2025, 12, 20, 2, 0, 0, TimeSpan.Zero)
                    : null,
            };
            data.Db.Add(profile);
            var depositWeight = version == 1 ? 80m : 20m;
            data.Db.AddRange(
                new EvaluationProfileItem
                {
                    Id = Guid.NewGuid(),
                    EvaluationProfileId = profile.Id,
                    KpiDefinitionId = deposit.Id,
                    WeightPercent = depositWeight,
                },
                new EvaluationProfileItem
                {
                    Id = Guid.NewGuid(),
                    EvaluationProfileId = profile.Id,
                    KpiDefinitionId = cards.Id,
                    WeightPercent = 100m - depositWeight,
                });
        }
        var nextMonth = data.Period(data.Month.StartDate.AddMonths(1), data.Month.EndDate.AddMonths(1));
        await data.SaveAsync();

        var dashboard = await data.Service.GetSalesAsync(data.Account.Id, data.Month.Id);

        Assert.Equal(80m, dashboard.Overview.BusinessRateParts.Single(p => p.KpiId == deposit.Id).WeightShare);
        Assert.Equal(80m, dashboard.Overview.BusinessRate);

        var nextDashboard = await data.Service.GetSalesAsync(data.Account.Id, nextMonth.Id);
        Assert.Equal(80m, nextDashboard.Trend.Single(p => p.PeriodId == data.Month.Id).BusinessRate);
    }

    // KPI-CALC AD-02: a superseded INACTIVE profile still weights its own period only if it was approved (ApprovedAt).
    [Theory]
    [InlineData(true, 80)]
    [InlineData(false, 0)]
    public async Task SalesWeightsUseSupersededProfileOnlyWhenItWasApproved(bool approved, int expectedDepositShare)
    {
        using var data = new SalesDashboardTestData();
        var deposit = data.Kpi("DEPOSIT");
        var cards = data.Kpi("CARDS");
        data.Actual(data.Target(deposit, data.Month, 100m), data.Today, 100m);
        data.Actual(data.Target(cards, data.Month, 100m), data.Today, 0m);
        var profile = new EvaluationProfile
        {
            Id = Guid.NewGuid(),
            JobPositionId = data.Employee.JobPositionId,
            Code = "SALES",
            Name = "Sales",
            Version = 1,
            EffectiveFrom = data.Month.StartDate,
            Status = EvaluationProfileStatus.Inactive,
            ApprovedAt = approved ? DateTimeOffset.UtcNow.AddMonths(-2) : null,
        };
        data.Db.Add(profile);
        data.Db.AddRange(
            new EvaluationProfileItem { Id = Guid.NewGuid(), EvaluationProfileId = profile.Id, KpiDefinitionId = deposit.Id, WeightPercent = 80m },
            new EvaluationProfileItem { Id = Guid.NewGuid(), EvaluationProfileId = profile.Id, KpiDefinitionId = cards.Id, WeightPercent = 20m });
        await data.SaveAsync();

        var dashboard = await data.Service.GetSalesAsync(data.Account.Id, data.Month.Id);

        var share = dashboard.Overview.BusinessRateParts.Single(p => p.KpiId == deposit.Id).WeightShare;
        Assert.Equal(approved ? expectedDepositShare : 50m, share);
    }

    [Fact]
    public async Task PriorityComparesWeightsAcrossGroupsByTheirWeightInTheWholeProfile()
    {
        using var data = new SalesDashboardTestData();
        var quality = data.Kpi("Q");
        var deposit = data.Kpi("X");
        var loans = data.Kpi("Y");
        var profile = new EvaluationProfile
        {
            Id = Guid.NewGuid(),
            JobPositionId = data.Employee.JobPositionId,
            Code = "SALES",
            Name = "Sales",
            Status = EvaluationProfileStatus.Active,
            ApprovedAt = new DateTimeOffset(2025, 12, 20, 2, 0, 0, TimeSpan.Zero),
        };
        data.Db.Add(profile);
        EvaluationProfileItem Item(Guid? parent, KpiDefinition? kpi, decimal weight, int order)
        {
            var item = new EvaluationProfileItem
            {
                Id = Guid.NewGuid(),
                EvaluationProfileId = profile.Id,
                ParentItemId = parent,
                KpiDefinitionId = kpi?.Id,
                Name = kpi is null ? "Group " + order : null,
                DisplayOrder = order,
                WeightPercent = weight,
            };
            data.Db.Add(item);
            return item;
        }

        // Quality 20% holds Q alone (100% of its group); Business 80% splits X and Y 50/50, so X and Y each weigh 40.
        Item(Item(null, null, 20m, 1).Id, quality, 100m, 1);
        var business = Item(null, null, 80m, 2);
        Item(business.Id, deposit, 50m, 1);
        Item(business.Id, loans, 50m, 2);
        foreach (var kpi in new[] { quality, deposit, loans })
        {
            kpi.Status = KpiStatus.Active;
            data.Actual(data.Target(kpi, data.Month, 10m), data.Today, 0m);
        }

        await data.SaveAsync();

        var dashboard = await data.Service.GetSalesAsync(data.Account.Id, null);
        // The month has no focus list: focus is unknown, so there is no score and the order falls back to the code.
        Assert.Equal([quality.Id, deposit.Id, loans.Id], dashboard.Overview.PriorityKpiIds);
        Assert.All(dashboard.Scopes[0].Kpis, k => Assert.Equal((null, "FOCUS"), (k.PriorityScore, Assert.Single(k.PriorityMissing))));

        data.Month.FocusKpiIds = "[]";
        await data.SaveAsync();
        dashboard = await data.Service.GetSalesAsync(data.Account.Id, null);
        Assert.Equal([deposit.Id, loans.Id, quality.Id], dashboard.Overview.PriorityKpiIds);
        Assert.Equal<decimal?>([80m, 80m, 65m], dashboard.Overview.PriorityKpiIds
            .Select(id => dashboard.Scopes[0].Kpis.Single(k => k.KpiId == id).PriorityScore));

        // A KPI with target 0 leaves its share to its own group: Y now carries the whole 80, Q is a quarter of it.
        data.Db.TargetAssignments.Single(t => t.KpiDefinitionId == deposit.Id).TargetValue = 0m;
        data.Month.FocusKpiIds = $"[\"{quality.Id}\"]";
        await data.SaveAsync();
        dashboard = await data.Service.GetSalesAsync(data.Account.Id, null);
        Assert.Equal<decimal?>([80m, 77.5m], dashboard.Overview.PriorityKpiIds
            .Select(id => dashboard.Scopes[0].Kpis.Single(k => k.KpiId == id).PriorityScore));
    }

    [Fact]
    public async Task WeekendAndPastMonthUseLatestWorkingDayForDayAndWeek()
    {
        using var data = new SalesDashboardTestData(new DateTimeOffset(2026, 12, 19, 8, 0, 0, TimeSpan.Zero));
        var october = data.Period(new(2026, 10, 1), new(2026, 10, 31));
        await data.SaveAsync();

        var current = await data.Service.GetSalesAsync(data.Account.Id, null);
        Assert.Equal(new DateOnly(2026, 12, 19), current.SystemDate);
        Assert.Equal(new DateOnly(2026, 12, 18), current.Scopes[2].StartDate);
        Assert.Equal(new DateOnly(2026, 12, 14), current.Scopes[1].StartDate);
        Assert.Equal(new DateOnly(2026, 12, 20), current.Scopes[1].EndDate);
        var past = await data.Service.GetSalesAsync(data.Account.Id, october.Id);
        Assert.Equal(new DateOnly(2026, 10, 30), past.Scopes[2].StartDate);
        Assert.Equal(new DateOnly(2026, 10, 26), past.Scopes[1].StartDate);
        Assert.Equal(october.EndDate, past.Scopes[1].EndDate);
    }

    [Theory]
    [InlineData(0, 6000)]
    [InlineData(1, 6462)]
    [InlineData(2, 6909)]
    public async Task TrendUsesSixMonthsAndBusinessRatesUseProfileOrEqualWeights(int weightedKpis, int expectedRateCents)
    {
        using var data = new SalesDashboardTestData();
        var a = data.Kpi("A");
        var z = data.Kpi("Z");
        var profile = new EvaluationProfile
        {
            Id = Guid.NewGuid(),
            JobPositionId = data.Employee.JobPositionId,
            Code = "SALES",
            Name = "Sales",
            Status = EvaluationProfileStatus.Active,
            ApprovedAt = new DateTimeOffset(2025, 12, 20, 2, 0, 0, TimeSpan.Zero),
        };
        data.Db.Add(profile);
        if (weightedKpis > 0)
        {
            data.Db.Add(new EvaluationProfileItem
            {
                Id = Guid.NewGuid(),
                EvaluationProfileId = profile.Id,
                KpiDefinitionId = z.Id,
                DisplayOrder = 1,
                WeightPercent = 80m,
            });
        }

        if (weightedKpis > 1)
        {
            data.Db.Add(new EvaluationProfileItem
            {
                Id = Guid.NewGuid(),
                EvaluationProfileId = profile.Id,
                KpiDefinitionId = a.Id,
                DisplayOrder = 2,
                WeightPercent = 30m,
            });
        }

        for (var month = 6; month <= 11; month++)
        {
            var start = new DateOnly(2026, month, 1);
            var period = data.Period(start, start.AddMonths(1).AddDays(-1));
            if (month != 7)
            {
                data.Actual(data.Target(a, period, 10m), start, month);
            }
        }

        data.Actual(data.Target(a, data.Month, 100m), data.Today, 40m);
        data.Actual(data.Target(z, data.Month, 100m), data.Today, 80m);
        await data.SaveAsync();

        var dashboard = await data.Service.GetSalesAsync(data.Account.Id, data.Month.Id);
        Assert.Equal(Enumerable.Range(7, 6), dashboard.Trend.Select(t => t.StartDate.Month));
        Assert.Equal<decimal?>([null, 80m, 90m, 100m, 110m, expectedRateCents / 100m], dashboard.Trend.Select(t => t.BusinessRate));
        Assert.Equal(data.Month.Id, Assert.Single(dashboard.Trend, t => t.IsCurrent).PeriodId);
        Assert.Equal(expectedRateCents / 100m, dashboard.Overview.BusinessRate);
        Assert.Equal(weightedKpis > 0 ? (string[])["Z", "A"] : ["A", "Z"], dashboard.Scopes[0].Kpis.Select(k => k.Code));

        var november = await data.Service.GetSalesAsync(data.Account.Id, dashboard.Trend[^2].PeriodId);
        Assert.Equal(new DateOnly(2026, 11, 30), november.Scopes[2].StartDate);
        Assert.Equal(new DateOnly(2026, 11, 30), november.Scopes[1].EndDate);
        Assert.Equal(100m, november.Scopes[0].ExpectedRate);
    }

    [Fact]
    public async Task WorksOverdueLongerThanTheParameterAreHidden()
    {
        using var data = new SalesDashboardTestData();
        data.Work("LATE-7", data.Today.AddDays(-7));
        data.Work("LATE-8", data.Today.AddDays(-8), WorkStatus.Overdue);
        await data.SaveAsync();

        var byDefault = await data.Service.GetSalesAsync(data.Account.Id, null);
        Assert.Equal(1, byDefault.Overview.OverdueWorkCount);
        Assert.Equal("LATE-7", Assert.Single(byDefault.TodayWorks).Code);

        data.Parameters.Current.DashboardOverdueMaxDays = 8;
        var widened = await data.Service.GetSalesAsync(data.Account.Id, null);
        Assert.Equal(2, widened.Overview.OverdueWorkCount);
    }

    [Fact]
    public async Task DashboardFiltersOrdersAndLimitsWorks()
    {
        using var data = new SalesDashboardTestData();
        for (var index = 0; index < 21; index++)
        {
            data.Work($"B{index:00}", data.Today.AddDays(-1));
        }

        var kpi = data.Kpi("A");
        var workType = data.WorkType(kpi);
        data.Work("A", data.Today.AddDays(-2));
        data.Work("BY-STATUS", data.Today, WorkStatus.Overdue);
        data.Work("DUE", data.Today, workType: workType);
        data.Work("FUTURE", data.Today.AddDays(1), WorkStatus.Overdue);
        data.Work("NO-DATE", null);
        foreach (var status in new[] { WorkStatus.Done, WorkStatus.Verified, WorkStatus.Cancelled, WorkStatus.Submitted })
        {
            data.Work(status.ToString(), data.Today.AddDays(-1), status);
        }
        data.Work("OTHER", data.Today.AddDays(-2), employee: data.OtherEmployee);
        await data.SaveAsync();

        var result = await data.Service.GetSalesAsync(data.Account.Id, null);
        Assert.Equal(23, result.Overview.OverdueWorkCount);
        Assert.Equal(1, result.Overview.DueTodayWorkCount);
        // Due today first, then overdue with the most recent deadline first, so old backlog never hides today's work.
        Assert.Equal(((string[])["DUE", "BY-STATUS"]).Concat(Enumerable.Range(0, 18).Select(i => $"B{i:00}")),
            result.TodayWorks.Select(w => w.Code));
        Assert.Equal(kpi.Id, result.TodayWorks[0].KpiId);
        Assert.Null(result.TodayWorks[1].KpiId);
        Assert.Equal("TODAY", result.TodayWorks[0].Timing);
        Assert.All(result.TodayWorks.Skip(1), w => Assert.Equal("OVERDUE", w.Timing));
    }

    [Fact]
    public async Task CoverageDatesComeFromTheConfirmationAndRatingCountsRespectCallerAndScope()
    {
        using var data = new SalesDashboardTestData(confirmSources: false);
        data.Batch(ImportFileType.Transaction, data.Today.AddDays(-1), data.Employee.DepartmentId);
        data.Batch(ImportFileType.ServiceRating, data.Today.AddDays(-2), data.Employee.DepartmentId);
        var deposit = data.Kpi("DEPOSIT");
        var quality = data.Kpi("QUALITY", KpiAggregationType.Avg, KpiDataSource.ServiceRating);
        var historical = data.Period(new(2026, 11, 1), new(2026, 11, 30));
        data.Target(deposit, historical, 100m);
        data.Target(deposit, data.Month, 100m);
        data.Actual(data.Target(quality, data.Month, 5m), data.Today.AddDays(-2), 9m, 2m);
        var transaction = new ImportedTransaction
        {
            Id = Guid.NewGuid(),
            TransactionCode = "GOOD",
            ProductCode = "TERM_DEPOSIT",
            TransactionDate = data.Today.AddDays(-1),
        };
        data.Db.AddRange(transaction, new ImportedTransaction
        {
            Id = Guid.NewGuid(),
            TransactionCode = "FUTURE",
            ProductCode = "TERM_DEPOSIT",
            TransactionDate = data.Today.AddDays(1),
        });
        foreach (var (offset, score, employee) in new[]
        {
            (-3, (short)5, data.Employee.Id), (-2, (short)4, data.Employee.Id),
            (1, (short)1, data.OtherEmployee.Id), (-20, (short)2, data.Employee.Id),
        })
        {
            data.Db.Add(new ServiceRating
            {
                Id = Guid.NewGuid(),
                TransactionCode = $"RATING-{offset}",
                EmployeeId = employee,
                RatingDate = data.Today.AddDays(offset),
                Score = score,
            });
        }
        await data.SaveAsync();

        var dashboard = await data.Service.GetSalesAsync(data.Account.Id, null);
        Assert.Equal(data.Today.AddDays(-1), dashboard.DataDate);
        Assert.Equal(data.Today.AddDays(-2), dashboard.QualityDate);
        Assert.False(dashboard.Overview.IsPartial);
        var banking = Assert.Single(dashboard.Scopes[0].Kpis, k => k.KpiId == deposit.Id);
        Assert.False(banking.IsPartial);
        Assert.Null(banking.RatingDistribution);
        Assert.Equal(0m, banking.Actual);
        var monthlyRating = Assert.Single(dashboard.Scopes[0].Kpis, k => k.KpiId == quality.Id);
        Assert.True(monthlyRating.IsPartial);
        Assert.Equal(2m, monthlyRating.SampleCount);
        Assert.Equal(4.5m, monthlyRating.Actual);
        Assert.Equal<int>([0, 0, 0, 1, 1], monthlyRating.RatingDistribution!);
        var weeklyRating = Assert.Single(dashboard.Scopes[1].Kpis, k => k.KpiId == quality.Id);
        Assert.Equal<int>([0, 0, 0, 1, 0], weeklyRating.RatingDistribution!);
        Assert.Equal(1m, weeklyRating.SampleCount);
        var dailyRating = Assert.Single(dashboard.Scopes[2].Kpis, k => k.KpiId == quality.Id);
        Assert.Equal<int>([0, 0, 0, 0, 0], dailyRating.RatingDistribution!);
        Assert.Equal(0m, dailyRating.SampleCount);
        Assert.Null(dailyRating.Actual);

        // The newest row says nothing about completeness; only the confirmation does.
        transaction.TransactionDate = data.Today.AddDays(-9);
        await data.SaveAsync();
        Assert.False((await data.Service.GetSalesAsync(data.Account.Id, null)).Overview.IsPartial);
        foreach (var batch in data.Db.ImportBatches.Where(b => b.FileType == ImportFileType.Transaction))
        {
            batch.DataCompleteThrough = data.Today.AddDays(-2);
        }

        historical.Status = PeriodStatus.Locked;
        await data.SaveAsync();
        var refreshed = await data.Service.GetSalesAsync(data.Account.Id, null);
        Assert.True(refreshed.Overview.IsPartial);
        var past = await data.Service.GetSalesAsync(data.Account.Id, historical.Id);
        Assert.False(past.Overview.IsPartial);
    }

    [Fact]
    public async Task RatingKpisReadTheRatingsThemselvesAndNotTheLedger()
    {
        using var data = new SalesDashboardTestData();
        foreach (var code in new[] { "KPI_CSAT", "KPI_1STAR_RATE" })
        {
            var kpi = data.Kpi(code, KpiAggregationType.Avg, KpiDataSource.ServiceRating);
            data.Actual(data.Target(kpi, data.Month, 4m), data.Today.AddDays(-1), 4.9m);
        }

        foreach (var score in new short[] { 1, 5 })
        {
            data.Db.Add(new ServiceRating
            {
                Id = Guid.NewGuid(),
                EmployeeId = data.Employee.Id,
                TransactionCode = $"R{score}",
                RatingDate = data.Today.AddDays(-1),
                Score = score,
            });
        }

        await data.SaveAsync();

        var rows = (await data.Service.GetSalesAsync(data.Account.Id, data.Month.Id)).Scopes[0].Kpis.ToDictionary(k => k.Code, k => k.Actual);
        Assert.Equal((3m, 50m), (rows["KPI_CSAT"], rows["KPI_1STAR_RATE"]));
    }

    [Fact]
    public async Task DashboardUsesTheCurrentThresholdsAndTrendCount()
    {
        using var data = new SalesDashboardTestData();
        var period = data.Period(new(2026, 12, 11), new(2026, 12, 16));
        data.Period(new(2026, 10, 1), new(2026, 10, 31));
        data.Period(new(2026, 11, 1), new(2026, 11, 30));
        var first = data.Kpi("A");
        var second = data.Kpi("B");
        var quality = data.Kpi("KPI_CSAT", KpiAggregationType.Avg);
        data.Actual(data.Target(first, period, 100m), data.Today.AddDays(-1), 72m);
        data.Actual(data.Target(second, period, 100m), data.Today.AddDays(-1), 70m);
        data.Actual(data.Target(quality, period, 5m), data.Today.AddDays(-1), 4.85m);
        await data.SaveAsync();

        var defaults = await data.Service.GetSalesAsync(data.Account.Id, period.Id);
        Assert.Equal<string>(["ON_TRACK", "SLOW", "SLOW"], defaults.Scopes[0].Kpis.Select(k => k.Status));
        Assert.Equal(3, defaults.Trend.Count);
        data.Parameters.Apply(new Dictionary<string, decimal>
        {
            ["personalOnTrackPercent"] = 100m,
            ["personalSlowPercent"] = 95m,
            ["riskMarginCsat"] = 0.1m,
            ["perfTrendPeriodCount"] = 2m,
        });
        var refreshed = await data.Service.GetSalesAsync(data.Account.Id, period.Id);
        Assert.Equal<string>(["SLOW", "AT_RISK", "AT_RISK"], refreshed.Scopes[0].Kpis.Select(k => k.Status));
        Assert.Equal(2, refreshed.Trend.Count);
        Assert.Equal(period.Id, refreshed.Trend[^1].PeriodId);
        Assert.Null(refreshed.Trend[0].BusinessRate);
    }

    [Fact]
    public async Task ActionsAndDrawerUseLatestSubmissionsAndReconciliationWithoutCrossEmployeeRows()
    {
        using var data = new SalesDashboardTestData();
        var kpi = data.Kpi("A");
        var workType = data.WorkType(kpi);
        data.Target(kpi, data.Month, 10m);
        var mismatch = data.Work("MISMATCH", null, WorkStatus.Submitted, workType);
        mismatch.TargetValue = 7.125m;
        data.Submit(mismatch, data.Now);
        data.Transaction(mismatch, WorkTransactionStatus.Matched, null);
        data.Transaction(mismatch, WorkTransactionStatus.NotMatched, "Wrong amount");
        var rework = data.Work("REWORK", null, WorkStatus.Rejected, workType);
        rework.TargetValue = 4m;
        data.Verify(data.Submit(rework, data.Now.AddHours(-1)), VerificationDecision.NeedMoreInfo, "More evidence");
        var rejected = data.Work("REJECTED", null, WorkStatus.Rejected, workType);
        data.Verify(data.Submit(rejected, data.Now.AddHours(-2)), VerificationDecision.Rejected, "Rejected");
        var reviewing = data.Work("REVIEW", null, WorkStatus.Submitted, workType);
        reviewing.TargetValue = 2.345m;
        data.Submit(reviewing, data.Now.AddHours(-3));
        var reconciliation = data.Work("RECONCILING", null, WorkStatus.InProgress, workType);
        data.Submit(reconciliation, data.Now.AddHours(-4), status: SubmissionStatus.Approved);
        data.Transaction(reconciliation, WorkTransactionStatus.InReview, null);
        var replaced = data.Work("REPLACED", null, WorkStatus.Verified, workType);
        data.Verify(data.Submit(replaced, data.Now.AddHours(-5)), VerificationDecision.Rejected, "Old comment");
        data.Verify(data.Submit(replaced, data.Now.AddMonths(1), 2), VerificationDecision.Approved, null);
        var draft = data.Work("DRAFT", null, WorkStatus.New, workType);
        data.Submit(draft, data.Now, status: SubmissionStatus.Draft);
        var other = data.Work("OTHER", null, WorkStatus.Submitted, workType, data.OtherEmployee);
        data.Submit(other, data.Now);
        data.Submit(data.Work("NO MAPPING", null), data.Now);
        data.Db.AddRange(
            new Appeal { Id = Guid.NewGuid(), EmployeeId = data.Employee.Id, Status = AppealStatus.Open, Reason = "Open" },
            new Appeal { Id = Guid.NewGuid(), EmployeeId = data.Employee.Id, Status = AppealStatus.UnderReview, Reason = "Review" },
            new Appeal { Id = Guid.NewGuid(), EmployeeId = data.OtherEmployee.Id, Status = AppealStatus.Open, Reason = "Other" },
            new EmployeeTargetAck { Id = Guid.NewGuid(), EmployeeId = data.Employee.Id, Year = 2026, Status = EmployeeTargetAckStatus.Confirmed },
            new EmployeeTargetAck { Id = Guid.NewGuid(), EmployeeId = data.Employee.Id, Year = 2027, Status = EmployeeTargetAckStatus.Reconfirm },
            new EmployeeTargetAck { Id = Guid.NewGuid(), EmployeeId = data.Employee.Id, Year = 2028, Status = EmployeeTargetAckStatus.Pending });
        await data.SaveAsync();

        var dashboard = await data.Service.GetSalesAsync(data.Account.Id, data.Month.Id);
        Assert.Equal(ActionTypes, dashboard.ActionItems.Select(a => a.Type));
        Assert.Equal(ActionReasons, dashboard.ActionItems.Select(a => a.Reason));
        Assert.Equal(2027, dashboard.ActionItems[^1].Year);
        Assert.Equal(4, dashboard.Overview.ActionRequiredCount);
        Assert.Equal(2, dashboard.Waiting.InReviewCount);
        Assert.Equal(2, dashboard.Waiting.OpenAppealCount);
        Assert.Equal(4, dashboard.Overview.WaitingCount);
        Assert.All(dashboard.Scopes, s =>
        {
            var metric = Assert.Single(s.Kpis);
            Assert.Equal(2, metric.PendingCount);
            Assert.Equal(2.35m, metric.PendingValue);
            Assert.Equal(3, metric.ReturnedCount);
            Assert.Equal(11.13m, metric.ReturnedValue);
        });
        var drawer = await data.Service.GetSalesKpiAsync(data.Account.Id, null, kpi.Id);
        Assert.Equal(6, drawer.OpenWorkCount);
        Assert.Equal(ResultCodes, drawer.Results.Select(r => r.WorkCode));
        Assert.Equal(7.13m, drawer.Results[0].Value);
        Assert.Empty(drawer.Feedback);
    }

    [Fact]
    public async Task DrawersLimitResultsAndQualityFeedbackAndFilterOtherEmployees()
    {
        using var data = new SalesDashboardTestData();
        var sales = data.Kpi("A");
        var quality = data.Kpi("B", KpiAggregationType.Avg, KpiDataSource.ServiceRating);
        data.Target(sales, data.Month, 100m);
        data.Target(quality, data.Month, 5m);
        var type = data.WorkType(sales);
        for (var index = 0; index < 51; index++)
        {
            data.Submit(data.Work($"W{index:00}", null, workType: type), data.Now.AddMinutes(index));
        }

        for (var index = 0; index < 21; index++)
        {
            data.Rating($"T{index:00}", data.Today, data.Now.AddMinutes(index), "Comment");
        }

        data.Rating("OUTSIDE", data.Month.StartDate.AddDays(-1), data.Now, "Foreign date");
        data.Rating("BLANK", data.Today.AddDays(1), data.Now, "  ");
        data.Rating("OTHER", data.Today.AddDays(1), data.Now, "Other employee", data.OtherEmployee);
        await data.SaveAsync();

        var coreDrawer = await data.Service.GetSalesKpiAsync(data.Account.Id, null, sales.Id);
        Assert.Equal(51, coreDrawer.OpenWorkCount);
        Assert.Equal(50, coreDrawer.Results.Count);
        Assert.Equal("W50", coreDrawer.Results[0].WorkCode);
        Assert.Equal("W01", coreDrawer.Results[^1].WorkCode);
        var qualityDrawer = await data.Service.GetSalesKpiAsync(data.Account.Id, null, quality.Id);
        Assert.Empty(qualityDrawer.Results);
        Assert.Equal(Enumerable.Range(1, 20).Reverse().Select(i => $"T{i:00}"), qualityDrawer.Feedback.Select(f => f.TransactionCode));
        Assert.All(qualityDrawer.Feedback, f => Assert.Equal(3m, f.Score));
    }

    [Fact]
    public async Task PeriodWithoutWorkingDaysAndRatioWithoutDenominatorReturnNullRates()
    {
        using var data = new SalesDashboardTestData();
        var saturday = new DateOnly(2026, 12, 5);
        var weekend = data.Period(saturday, saturday.AddDays(1));
        var ratio = data.Target(data.Kpi("A", KpiAggregationType.Ratio), weekend, 5m);
        data.Actual(ratio, saturday, 4m, 0m);
        await data.SaveAsync();

        var result = await data.Service.GetSalesAsync(data.Account.Id, weekend.Id);
        Assert.All(result.Scopes, scope => Assert.Null(scope.ExpectedRate));
        var month = Assert.Single(result.Scopes[0].Kpis);
        Assert.Null(month.Actual);
        Assert.Null(month.AchievementRate);
        Assert.Equal("NO_DATA", month.Status);
        Assert.Null(result.Overview.BusinessRate);
        Assert.Equal(0, month.PendingCount);
        Assert.Null(month.PendingValue);
        Assert.Equal(0, month.ReturnedCount);
        Assert.Null(month.ReturnedValue);
        Assert.Empty(result.ActionItems);
    }

    [Fact]
    public async Task BothEndpointsRejectIneligibleCallersAndUnknownOrNonMonthlyPeriods()
    {
        using var data = new SalesDashboardTestData();
        var quarter = data.Period(new(2026, 10, 1), new(2026, 12, 31), PeriodType.Quarter);
        var anotherKpi = data.Kpi("PRIVATE");
        data.Target(anotherKpi, data.Month, 100m, data.OtherEmployee);
        var nonSales = data.AddAccount(data.OtherEmployee);
        await data.SaveAsync();

        foreach (var accountId in new[] { Guid.NewGuid(), nonSales.Id })
        {
            await Assert.ThrowsAsync<ForbiddenException>(() => data.Service.GetSalesAsync(accountId, null));
            await Assert.ThrowsAsync<ForbiddenException>(() => data.Service.GetSalesKpiAsync(accountId, null, anotherKpi.Id));
        }

        data.Account.IsLocked = true;
        await data.SaveAsync();
        await Assert.ThrowsAsync<ForbiddenException>(() => data.Service.GetSalesAsync(data.Account.Id, null));
        data.Account.LockedUntil = data.Now.AddSeconds(-1);
        await data.SaveAsync();
        await Assert.ThrowsAsync<ValidationException>(() => data.Service.GetSalesAsync(data.Account.Id, quarter.Id));
        await Assert.ThrowsAsync<ValidationException>(() => data.Service.GetSalesKpiAsync(data.Account.Id, quarter.Id, anotherKpi.Id));
        await Assert.ThrowsAsync<NotFoundException>(() => data.Service.GetSalesAsync(data.Account.Id, Guid.NewGuid()));
        await Assert.ThrowsAsync<NotFoundException>(() => data.Service.GetSalesKpiAsync(data.Account.Id, null, anotherKpi.Id));
        data.Month.PeriodType = PeriodType.Week;
        await data.SaveAsync();
        await Assert.ThrowsAsync<NotFoundException>(() => data.Service.GetSalesAsync(data.Account.Id, null));
    }

    // EX06B: a month rebuilds its distinct customers; an untraced amount keeps its recorded sum only in a CLOSED period.
    [Theory]
    [InlineData(PeriodStatus.Open, null)]
    [InlineData(PeriodStatus.Closed, 4)]
    public async Task Ex06_DistinctCustomers_AndUntracedAmountFollowsPeriodStatus(PeriodStatus status, int? untraced)
    {
        using var data = new SalesDashboardTestData();
        var kpi = data.Kpi("KPI_EBANK_ACTIVE");
        var target = data.Target(kpi, data.Month, 10m);
        data.Month.Status = status;
        Ex06TestData.Record(data.Db, target.Id, data.Employee.Id, "CIF-A", data.Month.StartDate);
        Ex06TestData.Record(data.Db, target.Id, data.Employee.Id, "cif-a", data.Today);
        await data.SaveAsync();
        Assert.Equal(1m, Assert.Single((await data.Service.GetSalesAsync(data.Account.Id, null)).Scopes[0].Kpis).Actual);

        data.Actual(target, data.Today, 2m);
        await data.SaveAsync();
        Assert.Equal((decimal?)untraced, Assert.Single((await data.Service.GetSalesAsync(data.Account.Id, null)).Scopes[0].Kpis).Actual);
    }
}

