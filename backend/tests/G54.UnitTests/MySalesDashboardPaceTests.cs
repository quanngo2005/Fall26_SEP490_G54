using G54.BLL.Dtos.Dashboard;
using G54.DAL.Entities;

namespace G54.UnitTests;

/// <summary>Phase 6: the dashboard compares Actual and expected value at the last closed day and keeps today's results apart.</summary>
public sealed class MySalesDashboardPaceTests
{
    // Monday 14 December to Friday 18 December, read on Wednesday 16: two days closed, three left.
    private static readonly DateOnly WeekStart = new(2026, 12, 14);
    private static readonly DateOnly WeekEnd = new(2026, 12, 18);

    [Fact] // TC-D04, TC-F05
    public async Task TodayStaysOutOfTheRiskAndShowsInTheLatestTotal()
    {
        using var data = new SalesDashboardTestData();
        var period = data.Period(WeekStart, WeekEnd);
        var target = data.Target(data.Kpi("KPI_TERM_DEP"), period, 12.5m);
        data.Actual(target, data.Today.AddDays(-1), 4.6m);
        data.Actual(target, data.Today, 0.5m);

        var kpi = await MonthKpi(data, period);
        Assert.Equal(("SLOW", 4.6m, 5m, 92m, -0.4m), (kpi.Status, kpi.ClosedActual!.Value, kpi.Expected!.Value, kpi.AdherenceRate!.Value, kpi.PaceGap!.Value));
        Assert.Equal((5.1m, 7.4m), (kpi.Actual!.Value, kpi.Gap!.Value));
        Assert.Equal((2.63m, 2.3m, 14.49m), (kpi.RequiredDailyPace!.Value, kpi.CurrentDailyPace!.Value, kpi.PaceIncreaseRate!.Value));
        Assert.Equal(new SalesForecastDto(null, null, null, false, "TOO_EARLY"), kpi.Forecast);
    }

    [Fact] // TC-D05
    public async Task ALateSourceIsComparedOnItsOwnDayAndGivesNoCurrentRisk()
    {
        using var data = new SalesDashboardTestData(confirmSources: false);
        data.Batch(ImportFileType.Transaction, WeekStart, data.Employee.DepartmentId);
        var period = data.Period(WeekStart, WeekEnd);
        var target = data.Target(data.Kpi("KPI_TERM_DEP"), period, 25m);
        data.Actual(target, WeekStart, 4.8m);
        data.Actual(target, WeekStart.AddDays(1), 1m);

        // Day 1: 4.8 of 5. Against day 2 it would read 48%.
        var kpi = await MonthKpi(data, period);
        Assert.Equal(("UNCLASSIFIED", "SOURCE_LATE", (DateOnly?)WeekStart), (kpi.Status, kpi.StatusReason, kpi.SourceCompleteThrough));
        Assert.Equal((4.8m, 5m, 96m, true), (kpi.ClosedActual!.Value, kpi.Expected!.Value, kpi.AdherenceRate!.Value, kpi.IsPartial));
        Assert.Equal((5.8m, null, "SOURCE_LATE"), (kpi.Actual!.Value, kpi.RequiredDailyPace, kpi.Forecast!.Reason));
    }

    [Fact] // TC-D05, P6-N10
    public async Task WithoutAConfirmationTheSourceIsUnknownAndNothingIsNotZero()
    {
        using var data = new SalesDashboardTestData(confirmSources: false);
        var period = data.Period(WeekStart, WeekEnd);
        var target = data.Target(data.Kpi("KPI_TERM_DEP"), period, 25m);
        Assert.Equal(("NO_DATA", null), (await MonthKpi(data, period) is var empty ? empty.Status : null, empty.Actual));

        data.Actual(target, WeekStart, 4.8m);
        var kpi = await MonthKpi(data, period);
        Assert.Equal(("UNCLASSIFIED", "SOURCE_UNKNOWN"), (kpi.Status, kpi.StatusReason));
        Assert.Equal((null, null, null), (kpi.AdherenceRate, kpi.PaceGap, kpi.SourceCompleteThrough));

        // Once the period is locked its result stands.
        period.Status = PeriodStatus.Locked;
        Assert.Equal("AT_RISK", (await MonthKpi(data, period)).Status);
    }

    [Fact] // TC-D05: confirmed complete without rows is a real 0
    public async Task AConfirmedSourceWithoutRowsIsZero()
    {
        using var data = new SalesDashboardTestData();
        var period = data.Period(WeekStart, WeekEnd);
        data.Target(data.Kpi("KPI_TERM_DEP"), period, 25m);
        var kpi = await MonthKpi(data, period);
        Assert.Equal(("AT_RISK", 0m, 0m), (kpi.Status, kpi.Actual!.Value, kpi.ClosedActual!.Value));
    }

    [Fact]
    public async Task ForecastAppearsOnTheMonthOnlyOnceFiveDaysAreClosed()
    {
        using var data = new SalesDashboardTestData();
        data.Actual(data.Target(data.Kpi("KPI_TERM_DEP"), data.Month, 230m), data.Today.AddDays(-1), 99m);
        await data.SaveAsync();

        var scopes = (await data.Service.GetSalesAsync(data.Account.Id, null)).Scopes;
        // E = 230 x 11/23 = 110; 230 x 99/110 = 207.
        Assert.Equal(new SalesForecastDto(207m, 90m, 23m, false, null), Assert.Single(scopes[0].Kpis).Forecast);
        Assert.All(scopes.Skip(1), s => Assert.Null(Assert.Single(s.Kpis).Forecast));
        Assert.Equal<DateOnly?>([data.Today.AddDays(-1), data.Today.AddDays(-1), null], scopes.Select(s => s.ClosedThrough));
    }

    [Fact] // TC-X07
    public async Task ANewTargetVersionContinuesFromTheOldExpectedValue()
    {
        using var data = new SalesDashboardTestData();
        var period = data.Period(WeekStart, WeekEnd);
        var kpi = data.Kpi("KPI_TERM_DEP");
        var old = data.Target(kpi, period, 10m, status: TargetAssignmentStatus.Superseded);
        old.EffectiveFrom = WeekStart;
        var current = data.Target(kpi, period, 14m);
        current.EffectiveFrom = WeekStart.AddDays(1);
        current.PreviousVersionId = old.Id;
        data.Actual(old, WeekStart, 2m);

        // Day 1 on the old plan: 2. Day 2 on the new one: 2 + 12/4 = 5, not 14 x 2/5.
        Assert.Equal(5m, (await MonthKpi(data, period)).Expected);

        // A superseded row that the current one does not come from changes nothing.
        current.PreviousVersionId = null;
        Assert.Equal(5.6m, (await MonthKpi(data, period)).Expected);
    }

    [Fact] // TC-X03, TC-Y04
    public async Task ABalanceFollowsThePlanFromThePreviousMonth()
    {
        using var data = new SalesDashboardTestData();
        var kpi = data.Kpi("KPI_LOAN_OUTSTANDING", KpiAggregationType.Balance);
        var period = data.Period(WeekStart, WeekEnd);
        data.Target(kpi, period, 851m);
        data.Db.Add(new KpiBalanceSnapshot
        {
            Id = Guid.NewGuid(),
            EmployeeId = data.Employee.Id,
            KpiDefinitionId = kpi.Id,
            BusinessDate = data.Today.AddDays(-1),
            BalanceValue = 847.8m,
            Revision = 1,
            SourceReference = "test",
        });
        var withoutPlan = await MonthKpi(data, period);
        Assert.Equal(("UNCLASSIFIED", "NO_OPENING_PLAN"), (withoutPlan.Status, withoutPlan.StatusReason));

        data.Target(kpi, data.Period(new(2026, 12, 7), new(2026, 12, 13)), 846m);
        await data.SaveAsync();
        var scopes = (await data.Service.GetSalesAsync(data.Account.Id, period.Id)).Scopes;
        // Path 846 -> 851 after 2 of 5 days: 848; allowed 2, behind 0.2.
        Assert.All(scopes, s =>
        {
            var row = Assert.Single(s.Kpis);
            Assert.Equal(("SLOW", 848m, 90m), (row.Status, row.Expected!.Value, row.AdherenceRate!.Value));
        });
    }

    [Fact] // TC-Y08, TC-P01
    public async Task AFinishedMonthIsMetOrNotMetWithoutForecastOrPace()
    {
        using var data = new SalesDashboardTestData();
        var november = data.Period(new(2026, 11, 1), new(2026, 11, 30));
        var near = data.Kpi("KPI_TERM_DEP");
        var far = data.Kpi("KPI_NFI");
        data.Actual(data.Target(near, november, 100m), new(2026, 11, 20), 97m);
        data.Actual(data.Target(far, november, 100m), new(2026, 11, 20), 10m);
        data.Actual(data.Target(data.Kpi("KPI_CSAT", KpiAggregationType.Avg), november, 4.6m), new(2026, 11, 20), 4.6m);
        data.Target(data.Kpi("KPI_CARD_ACTIVE", KpiAggregationType.Ratio), november, 5m);
        await data.SaveAsync();

        var result = await data.Service.GetSalesAsync(data.Account.Id, november.Id);
        var rows = result.Scopes[0].Kpis.ToDictionary(k => k.Code);
        Assert.Equal(("NOT_MET", "NOT_MET", "MET", "NO_DATA"),
            (rows["KPI_TERM_DEP"].Status, rows["KPI_NFI"].Status, rows["KPI_CSAT"].Status, rows["KPI_CARD_ACTIVE"].Status));
        Assert.Equal((true, 2, 3), (result.Overview.IsPeriodEnded, result.Overview.AtRiskKpiCount, result.Overview.EvaluatedKpiCount));
        Assert.Equal([far.Id, near.Id], result.Overview.PriorityKpiIds);
        Assert.All(rows.Values, k => Assert.Null(k.PriorityScore));
        Assert.Null(rows["KPI_TERM_DEP"].RequiredDailyPace);
        Assert.Equal("PERIOD_NOT_RUNNING", rows["KPI_TERM_DEP"].Forecast!.Reason);
    }

    [Fact]
    public async Task AFutureMonthHasNoRisk()
    {
        using var data = new SalesDashboardTestData();
        var january = data.Period(new(2027, 1, 1), new(2027, 1, 31));
        data.Target(data.Kpi("KPI_TERM_DEP"), january, 100m);
        Assert.Equal("NOT_STARTED", (await MonthKpi(data, january)).Status);
    }

    [Fact] // TC-Y06
    public async Task LowSampleCountsClosedDaysAndReadingsOfTodayAloneAreNotJudged()
    {
        using var data = new SalesDashboardTestData();
        var kpi = data.Kpi("KPI_1STAR_RATE", KpiAggregationType.Avg);
        kpi.Direction = KpiDirection.LowerBetter;
        kpi.Unit = "%";
        var target = data.Target(kpi, data.Month, 2m);
        data.Actual(target, data.Today, 0m, 30m);
        var today = await MonthKpi(data, data.Month);
        Assert.Equal(("UNCLASSIFIED", "NO_CLOSED_DAY", false), (today.Status, today.StatusReason, today.IsLowSample));

        data.Actual(target, data.Today.AddDays(-1), 100m, 2m);
        var closed = await MonthKpi(data, data.Month);
        Assert.Equal(("AT_RISK", 50m, true), (closed.Status, closed.ClosedActual!.Value, closed.IsLowSample));
        Assert.Equal(1, (await data.Service.GetSalesAsync(data.Account.Id, null)).Overview.EvaluatedKpiCount);
    }

    [Fact]
    public async Task AQuarterTargetIsSplitOnlyForVolumes()
    {
        using var data = new SalesDashboardTestData();
        var quarter = data.Period(new(2026, 10, 1), new(2026, 12, 31), PeriodType.Quarter);
        data.Month.ParentPeriodId = quarter.Id;
        data.Target(data.Kpi("KPI_CSAT", KpiAggregationType.Avg), quarter, 4.6m);
        Assert.Equal(4.6m, (await MonthKpi(data, data.Month)).Target);
    }

    private static async Task<SalesKpiDto> MonthKpi(SalesDashboardTestData data, EvaluationPeriod period)
    {
        await data.SaveAsync();
        return Assert.Single((await data.Service.GetSalesAsync(data.Account.Id, period.Id)).Scopes[0].Kpis);
    }
}
