using G54.BLL.Common;
using G54.DAL.Entities;

namespace G54.UnitTests;

/// <summary>P6Z 6C/6D: one calculation for months, quarters and half years, on the same closed day as the source.</summary>
public sealed class KpiProgressEvaluatorTests
{
    private static readonly DateOnly Start = new(2027, 1, 1);
    private static readonly DateOnly Monday = new(2027, 1, 18);
    private static readonly KpiSourceMarks Complete = new(new DateOnly(2027, 1, 17), new DateOnly(2027, 1, 17));

    private static KpiProgressEvaluator Evaluator(DateOnly end, DateOnly today, bool isFinal = false) =>
        new(Start, end, today, Weekdays(Start, end), isFinal, new SystemParametersOptions());

    private static DateOnly[] Weekdays(DateOnly from, DateOnly to) =>
        [.. Enumerable.Range(0, to.DayNumber - from.DayNumber + 1).Select(from.AddDays)
            .Where(d => d.DayOfWeek is not (DayOfWeek.Saturday or DayOfWeek.Sunday))];

    private static KpiMonthPlan Plan(int month, decimal target)
    {
        var start = new DateOnly(2027, 1, 1).AddMonths(month - 1);
        return new KpiMonthPlan(start, start.AddMonths(1).AddDays(-1), target, [new KpiTargetVersion(start, target)]);
    }

    private static KpiDefinition Kpi(KpiAggregationType type = KpiAggregationType.Sum, string code = "KPI_TERM_DEP") =>
        new() { Code = code, Unit = "VND", AggregationType = type, Direction = KpiDirection.HigherBetter };

    private static Func<DateOnly, KpiReading> Rows(KpiDefinition kpi, params (DateOnly Date, decimal Value)[] rows) => lastDay =>
        KpiProgressRow.Read(kpi, rows.Where(r => r.Date <= lastDay)
            .Select(r => new KpiProgressRow(Guid.NewGuid(), Guid.Empty, r.Date, r.Value, null)).ToList(), null, false);

    [Fact]
    public void TodayCountsInTheTotalButNotInTheComparison()
    {
        var end = new DateOnly(2027, 1, 31);
        var result = Evaluator(end, Monday).Evaluate(Kpi(), 21m, [Plan(1, 21m)], Complete,
            Rows(Kpi(), (new DateOnly(2027, 1, 5), 5m), (Monday, 4m)));

        // 21 weekdays in January 2027, 11 of them before Monday the 18th.
        Assert.Equal((9m, 5m, 11m), (result.Actual!.Value, result.ClosedActual!.Value, result.Expected!.Value));
        Assert.Equal(KpiRiskStatus.AtRisk, result.Risk.Status);
        Assert.Equal(new DateOnly(2027, 1, 15), Evaluator(end, Monday).ClosedThrough);
    }

    [Fact]
    public void AQuarterAddsFinishedMonthsInFullAndTheCurrentMonthToDate()
    {
        var today = new DateOnly(2027, 2, 15);
        var evaluator = Evaluator(new DateOnly(2027, 3, 31), today);
        var marks = new KpiSourceMarks(today.AddDays(-1), null);
        var kpi = Kpi();
        var read = Rows(kpi, (new DateOnly(2027, 1, 20), 30m));

        // February 2027 has 20 weekdays, 10 of them before the 15th.
        Assert.Equal(40m, evaluator.Evaluate(kpi, 100m, [Plan(1, 30m), Plan(2, 20m), Plan(3, 50m)], marks, read).Expected);
        var gap = evaluator.Evaluate(kpi, 100m, [Plan(2, 20m), Plan(3, 50m)], marks, read);
        Assert.Null(gap.Expected);
        Assert.Equal(KpiRiskReason.NoPlan, gap.Risk.Reason);
    }

    [Fact]
    public void AHalfYearAddsBothQuarters()
    {
        var today = new DateOnly(2027, 4, 1);
        var plans = Enumerable.Range(1, 6).Select(m => Plan(m, 10m)).ToList();
        var result = Evaluator(new DateOnly(2027, 6, 30), today)
            .Evaluate(Kpi(), 60m, plans, new KpiSourceMarks(today.AddDays(-1), null), Rows(Kpi(), (Start, 30m)));

        Assert.Equal((30m, KpiRiskStatus.OnTrack), (result.Expected!.Value, result.Risk.Status));
    }

    [Fact]
    public void ALateSourceIsComparedOnItsOwnDayAndNotConcluded()
    {
        var marks = new KpiSourceMarks(new DateOnly(2027, 1, 13), null);
        var result = Evaluator(new DateOnly(2027, 1, 31), Monday).Evaluate(Kpi(), 21m, [Plan(1, 21m)], marks,
            Rows(Kpi(), (new DateOnly(2027, 1, 13), 9m), (new DateOnly(2027, 1, 14), 5m)));

        Assert.Equal((14m, 9m, 9m), (result.Actual!.Value, result.ClosedActual!.Value, result.Expected!.Value));
        Assert.Equal((KpiRiskStatus.Unclassified, KpiRiskReason.SourceLate, 100m), (result.Risk.Status, result.Risk.Reason, result.Risk.Adherence!.Value));
        Assert.Null(result.Pace.Required);
    }

    [Fact]
    public void NoRowsAreARealZeroOnlyWhenTheSourceIsConfirmed()
    {
        var evaluator = Evaluator(new DateOnly(2027, 1, 31), Monday);

        var confirmed = evaluator.Evaluate(Kpi(), 21m, [Plan(1, 21m)], Complete, Rows(Kpi()));
        Assert.Equal((0m, KpiRiskStatus.AtRisk), (confirmed.Actual!.Value, confirmed.Risk.Status));

        var unknown = evaluator.Evaluate(Kpi(), 21m, [Plan(1, 21m)], new KpiSourceMarks(null, null), Rows(Kpi()));
        Assert.Null(unknown.Actual);
        Assert.Equal(KpiRiskStatus.NoData, unknown.Risk.Status);
    }

    [Fact]
    public void AnIncompleteUnitBalanceIsNotConcludedUnlessAlreadyMet()
    {
        var evaluator = Evaluator(new DateOnly(2027, 1, 31), Monday);
        KpiMonthPlan[] plans = [Plan(0, 100m), Plan(1, 200m)];
        KpiRiskResult Risk(decimal balance, bool isPartial) => evaluator.Evaluate(Kpi(KpiAggregationType.Balance, "KPI_CASA"), 200m, plans,
            Complete, _ => new KpiReading(balance, true, IsPartial: isPartial)).Risk;

        Assert.Equal(KpiRiskStatus.AtRisk, Risk(100m, false).Status);
        Assert.Equal((KpiRiskStatus.Unclassified, KpiRiskReason.SourcePartial), (Risk(100m, true).Status, Risk(100m, true).Reason));
        Assert.Equal(KpiRiskStatus.Met, Risk(200m, true).Status);
    }

    [Fact]
    public void WithoutATargetTheValueIsShownAndNothingIsJudged()
    {
        var result = Evaluator(new DateOnly(2027, 1, 31), Monday)
            .Evaluate(Kpi(), null, [], Complete, Rows(Kpi(), (new DateOnly(2027, 1, 5), 5m)));

        Assert.Equal((5m, KpiRiskStatus.NoTarget), (result.Actual!.Value, result.Risk.Status));
        Assert.Null(result.Expected);
    }
}
