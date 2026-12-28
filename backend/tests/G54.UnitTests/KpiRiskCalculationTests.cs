using G54.BLL.Common;
using G54.BLL.Services;
using G54.DAL.Entities;

namespace G54.UnitTests;

/// <summary>Phase 6 vectors worked out by hand from the acceptance matrix; the names give the test case.</summary>
public sealed class KpiRiskCalculationTests
{
    private static readonly SystemParametersOptions Settings = new();

    // 20 working days: 4 January to 29 January 2027, Monday to Friday.
    private static readonly DateOnly[] Days = [.. Enumerable.Range(0, 26).Select(new DateOnly(2027, 1, 4).AddDays)
        .Where(d => d.DayOfWeek is not (DayOfWeek.Saturday or DayOfWeek.Sunday))];

    private static KpiDefinition Kpi(string code, string unit = "VND", KpiAggregationType type = KpiAggregationType.Sum,
        KpiDirection direction = KpiDirection.HigherBetter) =>
        new() { Code = code, Unit = unit, AggregationType = type, Direction = direction };

    private static KpiPeriodClock Running(int closed, int total = 20) => new(KpiPeriodPhase.Running, total, closed);

    private static KpiRiskResult Volume(double target, double actual, double? expected, int closed = 10, string unit = "VND") =>
        KpiRiskClassifier.Classify(Kpi("KPI_TERM_DEP", unit),
            new KpiRiskInput((decimal)target, (decimal)actual, (decimal?)expected, Running(closed)), Settings);

    private static KpiRiskResult Quality(string code, KpiDirection direction, double target, double actual) =>
        KpiRiskClassifier.Classify(Kpi(code, "%", KpiAggregationType.Avg, direction),
            new KpiRiskInput((decimal)target, (decimal)actual, null, Running(10)), Settings);

    [Fact]
    public void ClockCountsOnlyFinishedWorkingDays()
    {
        KpiPeriodClock At(DateOnly today) => KpiPeriodClock.At(Days, Days[0], Days[^1], today);

        Assert.Equal(new KpiPeriodClock(KpiPeriodPhase.NotStarted, 20, 0), At(Days[0].AddDays(-1)));
        Assert.Equal(new KpiPeriodClock(KpiPeriodPhase.Running, 20, 0), At(Days[0]));
        var middle = At(Days[10]);
        Assert.Equal((10, 10, 0.5m), (middle.ClosedDays, middle.RemainingDays, middle.ClosedShare!.Value));
        Assert.Equal(10, At(Days[9].AddDays(1)).ClosedDays);
        Assert.Equal(new KpiPeriodClock(KpiPeriodPhase.Ended, 20, 20), At(Days[^1].AddDays(1)));
        Assert.Null(KpiPeriodClock.At([], Days[0], Days[^1], Days[3]).ClosedShare);
    }

    [Theory]
    [InlineData(10, 10, 5)] // TC-D01
    [InlineData(10, 8, 4)] // TC-X01
    [InlineData(3, 5, 0.75)] // TC-X06
    [InlineData(10, 0, 0)]
    public void MonthExpectedFollowsClosedDays(double target, int closed, double expected) =>
        Assert.Equal((decimal)expected, KpiExpectedProgress.ForMonth([new(Days[0], (decimal)target)], Days, Days[closed]));

    [Fact]
    public void X07_NewVersionContinuesFromThePreviousExpectedValue()
    {
        KpiTargetVersion[] raised = [new(Days[0], 10m), new(Days[10], 14m)];
        Assert.Equal(5m, KpiExpectedProgress.ForMonth(raised, Days, Days[10]));
        Assert.Equal(9.5m, KpiExpectedProgress.ForMonth(raised, Days, Days[15]));
        Assert.Equal(4.5m, KpiExpectedProgress.ForMonth(raised, Days, Days[9]));

        // INT-02
        KpiTargetVersion[] twice = [.. raised, new(Days[15], 16m)];
        Assert.Equal(9.5m, KpiExpectedProgress.ForMonth(twice, Days, Days[15]));
        Assert.Equal(12.1m, KpiExpectedProgress.ForMonth(twice, Days, Days[17]));
        Assert.Equal(16m, KpiExpectedProgress.ForMonth(twice, Days, Days[^1].AddDays(1)));

        Assert.Equal(4m, KpiExpectedProgress.ForMonth([new(Days[0], 10m), new(Days[10], 4m)], Days, Days[10]));
        // Replaced on the day it took effect: never used.
        Assert.Equal(5m, KpiExpectedProgress.ForMonth([new(Days[0], 10m), new(Days[5], 1m), new(Days[5], 10m)], Days, Days[10]));
        // No working day left for the new version, no version, no calendar.
        Assert.Null(KpiExpectedProgress.ForMonth([new(Days[0], 10m), new(Days[^1].AddDays(1), 14m)], Days, Days[^1].AddDays(2)));
        Assert.Null(KpiExpectedProgress.ForMonth([], Days, Days[1]));
        Assert.Null(KpiExpectedProgress.ForMonth([new(Days[0], 10m)], [], Days[1]));
    }

    [Fact]
    public void X02_SeasonalPlanAddsPastMonthsAndNeedsEveryOne()
    {
        var march = KpiExpectedProgress.ForMonth([new(Days[0], 46m)], Days, Days[10]);
        Assert.Equal(77m, KpiExpectedProgress.ForMonths([30m, 24m, march]));
        Assert.Null(KpiExpectedProgress.ForMonths([30m, null, march]));
        Assert.Null(KpiExpectedProgress.ForMonths([]));
        var risk = Volume(504, 75, 77);
        Assert.Equal((KpiRiskStatus.OnTrack, 97.40m), (risk.Status, Math.Round(risk.Adherence!.Value, 2)));
    }

    [Fact]
    public void X03_BalanceFollowsThePlannedPath()
    {
        Assert.Equal(847.5m, KpiExpectedProgress.ForBalance(846m, 849m, 0.5m));
        Assert.Null(KpiExpectedProgress.ForBalance(null, 849m, 0.5m));
        Assert.Null(KpiExpectedProgress.ForBalance(846m, 849m, null));
    }

    [Theory]
    [InlineData(10, 4.8, 5, KpiRiskStatus.OnTrack, 96)] // TC-D01
    [InlineData(10, 4, 5, KpiRiskStatus.AtRisk, 80)] // TC-D03
    [InlineData(10, 4.6, 5, KpiRiskStatus.Slow, 92)] // TC-D04
    [InlineData(10, 3.5, 4, KpiRiskStatus.Slow, 87.5)] // TC-X01
    [InlineData(100, 47.5, 50, KpiRiskStatus.OnTrack, 95)] // TC-Y02
    [InlineData(100, 47.49995, 50, KpiRiskStatus.Slow, 94.9999)]
    [InlineData(100, 42.5, 50, KpiRiskStatus.Slow, 85)]
    [InlineData(100, 42.49995, 50, KpiRiskStatus.AtRisk, 84.9999)]
    [InlineData(10, -3, 5, KpiRiskStatus.AtRisk, -60)] // TC-YE05
    [InlineData(10, 10, 5, KpiRiskStatus.Met, 200)]
    public void VolumeUsesTheUnroundedAdherence(double target, double actual, double expected, string status, double adherence)
    {
        var risk = Volume(target, actual, expected);
        Assert.Equal((status, (decimal)adherence), (risk.Status, risk.Adherence!.Value));
    }

    [Fact]
    public void VolumeWithoutABasisIsNeverDivided()
    {
        Assert.Equal((KpiRiskStatus.Unclassified, KpiRiskReason.NoClosedDay), StatusOf(Volume(10, 0, 0, closed: 0)));
        Assert.Equal((KpiRiskStatus.Unclassified, KpiRiskReason.NothingDueYet), StatusOf(Volume(10, 1, 0)));
        Assert.Equal((KpiRiskStatus.Unclassified, KpiRiskReason.NoPlan), StatusOf(Volume(10, 1, null)));
        // Reaching the target needs no calendar and no plan.
        Assert.Equal((KpiRiskStatus.Met, null), StatusOf(Volume(10, 10, null)));
        // TC-D06
        var noCalendar = KpiRiskClassifier.Classify(Kpi("KPI_TERM_DEP"), new KpiRiskInput(10m, 4m, null, Running(0, 0)), Settings);
        Assert.Equal((KpiRiskStatus.Unclassified, KpiRiskReason.NoCalendar), StatusOf(noCalendar));
    }

    [Theory] // TC-Y03
    [InlineData(1, 9, 0.45, KpiRiskStatus.OnTrack)]
    [InlineData(1, 10, 0.5, KpiRiskStatus.Slow)]
    [InlineData(1, 16, 0.8, KpiRiskStatus.AtRisk)]
    [InlineData(3, 7, 1.05, KpiRiskStatus.AtRisk)]
    [InlineData(3, 5, 0.75, KpiRiskStatus.OnTrack)]
    public void SmallCountsHaveTheirOwnMarks(double target, int closed, double expected, string status)
    {
        Assert.Equal(status, Volume(target, 0, expected, closed, "Hợp đồng").Status);
        // Money never gets the exception.
        Assert.Equal(KpiRiskStatus.AtRisk, Volume(target, 0, expected, closed).Status);
    }

    [Theory]
    [InlineData(849, 846, 847.5, 847.35, KpiRiskStatus.Slow, 90)] // TC-Y04
    [InlineData(849, 846, 847.5, 846, KpiRiskStatus.AtRisk, 0)] // INT-03, month
    [InlineData(858.9, 840, 847.5, 846, KpiRiskStatus.AtRisk, 80)] // INT-03, quarter
    [InlineData(850, 840, 841, 840, KpiRiskStatus.AtRisk, 60)] // D is a quarter of the growth early in the period
    public void BalanceComparesTheGrowth(double target, double opening, double expected, double actual, string status, double adherence)
    {
        var risk = Balance(target, opening, expected, actual);
        Assert.Equal((status, (decimal)adherence), (risk.Status, risk.Adherence!.Value));
        Assert.Equal(1m - (decimal)adherence / 100m, risk.GapRatio);
    }

    [Fact] // INT-04
    public void BalanceWithoutGrowthPlanIsNotRed()
    {
        Assert.Equal((KpiRiskStatus.Unclassified, KpiRiskReason.NoGrowthPlan), StatusOf(Balance(840, 840, 840, 830)));
        Assert.Equal((KpiRiskStatus.Unclassified, KpiRiskReason.NoOpeningPlan), StatusOf(Balance(840, null, null, 830)));
        Assert.Equal((KpiRiskStatus.Unclassified, KpiRiskReason.NoPlan), StatusOf(Balance(850, 840, null, 830)));
        Assert.Equal(KpiRiskStatus.Met, Balance(840, 840, 840, 840).Status);
    }

    [Theory] // TC-YE02, TC-YE03, INT-05: target, outer edge, first value past it.
    [InlineData("KPI_CARD_ACTIVE", KpiDirection.HigherBetter, 85, 75, 74.99)]
    [InlineData("KPI_CARD_ACTIVE", KpiDirection.HigherBetter, 90, 80, 79)]
    [InlineData("KPI_LEAD_CONV", KpiDirection.HigherBetter, 25, 20, 19.99)]
    [InlineData("KPI_CROSS_SELL", KpiDirection.HigherBetter, 2.8, 2.5, 2.49)]
    [InlineData("KPI_CSAT", KpiDirection.HigherBetter, 4.6, 4.3, 4.29)]
    [InlineData("KPI_DOC_COMPLIANCE", KpiDirection.HigherBetter, 98, 95, 94.99)]
    [InlineData("KPI_1STAR_RATE", KpiDirection.LowerBetter, 2, 3, 3.01)]
    [InlineData("KPI_CHURN", KpiDirection.LowerBetter, 3.5, 5, 5.01)]
    public void QualityUsesItsOwnMargin(string code, KpiDirection direction, double target, double edge, double past)
    {
        Assert.Equal(KpiRiskStatus.OnTrack, Quality(code, direction, target, target).Status);
        Assert.Equal(KpiRiskStatus.Slow, Quality(code, direction, target, edge).Status);
        Assert.Equal(KpiRiskStatus.AtRisk, Quality(code, direction, target, past).Status);
    }

    [Fact]
    public void KpisWithoutAnApprovedRuleStayUnclassified()
    {
        Assert.Equal((KpiRiskStatus.Unclassified, KpiRiskReason.NoPolicy),
            StatusOf(Quality("KPI_ACTIVE_CUST", KpiDirection.HigherBetter, 18000, 17500)));
        var retired = KpiRiskClassifier.Classify(Kpi("KPI_LOAN_DISB"), new KpiRiskInput(10m, 1m, 5m, Running(10)), Settings);
        Assert.Equal((KpiRiskStatus.Unclassified, KpiRiskReason.OutOfCatalog), StatusOf(retired));
    }

    /// <summary>P6Z-06A: withdrawing a KPI takes it out of the running period, with or without data, and keeps an ended result.</summary>
    [Theory]
    [InlineData(KpiStatus.Inactive)]
    [InlineData(KpiStatus.Archived)]
    public void AWithdrawnKpiIsOnlyJudgedInEndedPeriods(KpiStatus status)
    {
        var kpi = Kpi("KPI_NEW_CUST");
        kpi.Status = status;
        foreach (var actual in new decimal?[] { null, 1m })
        {
            Assert.Equal((KpiRiskStatus.Unclassified, KpiRiskReason.OutOfCatalog),
                StatusOf(KpiRiskClassifier.Classify(kpi, new KpiRiskInput(10m, actual, 5m, Running(10)), Settings)));
        }

        var ended = new KpiPeriodClock(KpiPeriodPhase.Ended, 20, 20);
        Assert.Equal(KpiRiskStatus.NotMet, KpiRiskClassifier.Classify(kpi, new KpiRiskInput(10m, 1m, 10m, ended), Settings).Status);
    }

    /// <summary>P6Z-06A: with a last period, the KPI keeps its results and weights up to it and has none after it.</summary>
    [Fact]
    public void AWithdrawnKpiCountsUpToItsLastPeriod()
    {
        var last = new EvaluationPeriod { Id = Guid.NewGuid(), EndDate = new(2026, 12, 31) };
        var (withdrawn, active) = (Kpi("KPI_LOAN_DISB"), Kpi("KPI_TERM_DEP"));
        (withdrawn.Id, withdrawn.Status, withdrawn.EffectiveToPeriodId, withdrawn.EffectiveToPeriod) =
            (Guid.NewGuid(), KpiStatus.Inactive, last.Id, last);
        (active.Id, active.Status) = (Guid.NewGuid(), KpiStatus.Active);

        KpiRiskResult Ended(DateOnly end) => KpiRiskClassifier.Classify(withdrawn,
            new KpiRiskInput(10m, 1m, 10m, new KpiPeriodClock(KpiPeriodPhase.Ended, 20, 20), PeriodEnd: end), Settings);
        Assert.Equal(KpiRiskStatus.NotMet, Ended(last.EndDate).Status);
        Assert.Equal(KpiRiskReason.OutOfCatalog, Ended(new(2027, 1, 31)).Reason);

        var group = new EvaluationProfileItem { Id = Guid.NewGuid(), WeightPercent = 100m };
        EvaluationProfileItem Leaf(KpiDefinition kpi, decimal weight) => new()
        {
            Id = Guid.NewGuid(),
            ParentItemId = group.Id,
            KpiDefinitionId = kpi.Id,
            KpiDefinition = kpi,
            WeightPercent = weight,
        };
        EvaluationProfileItem[] items = [group, Leaf(withdrawn, 40m), Leaf(active, 60m)];
        decimal? Score(DateOnly end) => EvaluationProfileTree.ScoreNode(
            EvaluationProfileTree.Build(items, end).Single(), leaf => leaf.Kpi == withdrawn ? 50m : 100m);
        Assert.Equal((40m, 80m), (EvaluationProfileTree.ProfileWeights(items, last.EndDate)[withdrawn.Id], Score(last.EndDate)!.Value));
        Assert.Equal([active.Id], EvaluationProfileTree.ProfileWeights(items, new(2027, 1, 31)).Keys);
        Assert.Equal(100m, Score(new(2027, 1, 31)));

        // Without a last period nothing changes: out of every score at once.
        withdrawn.EffectiveToPeriodId = null;
        Assert.Equal(100m, Score(last.EndDate));
    }

    // P6Z-07: the value is the share of due duties completed on time.
    [Theory]
    [InlineData(100, null, 0.0, false, KpiRiskStatus.Unclassified, KpiRiskReason.NotDue)]
    [InlineData(100, null, 0.0, true, KpiRiskStatus.Unclassified, KpiRiskReason.NotDue)]
    [InlineData(100, null, null, false, KpiRiskStatus.NoData, null)]
    [InlineData(100, 100.0, 4.0, false, KpiRiskStatus.OnTrack, null)]
    [InlineData(100, 75.0, 4.0, false, KpiRiskStatus.AtRisk, null)]
    [InlineData(100, 100.0, 4.0, true, KpiRiskStatus.Met, null)]
    [InlineData(100, 75.0, 4.0, true, KpiRiskStatus.NotMet, null)]
    [InlineData(90, 80.0, 4.0, false, KpiRiskStatus.Unclassified, KpiRiskReason.NoPolicy)]
    public void TrainingIsJudgedOnDutiesThatFellDue(double target, double? actual, double? due, bool ended, string status, string? reason)
    {
        var clock = ended ? new KpiPeriodClock(KpiPeriodPhase.Ended, 20, 20) : Running(10);
        var result = KpiRiskClassifier.Classify(Kpi("KPI_TRAINING", "%", KpiAggregationType.Ratio),
            new KpiRiskInput((decimal)target, (decimal?)actual, null, clock, Observations: (decimal?)due), Settings);

        Assert.Equal((status, reason), StatusOf(result));
    }

    [Theory] // TC-YE04
    [InlineData(0, KpiRiskStatus.OnTrack)]
    [InlineData(1, KpiRiskStatus.AtRisk)]
    public void ZeroToleranceNeedsOneConfirmedCase(int cases, string status)
    {
        var kpi = Kpi("KPI_COMPLAINT", "Vụ", direction: KpiDirection.LowerBetter);
        Assert.Equal(status, KpiRiskClassifier.Classify(kpi, new KpiRiskInput(0m, cases, null, Running(10)), Settings).Status);
    }

    [Fact]
    public void PeriodStateComesBeforeRisk()
    {
        KpiRiskResult At(KpiPeriodPhase phase, decimal target, decimal? actual) => KpiRiskClassifier.Classify(
            Kpi("KPI_TERM_DEP"), new KpiRiskInput(target, actual, target, new KpiPeriodClock(phase, 20, 20)), Settings);

        Assert.Equal(KpiRiskStatus.NoTarget, At(KpiPeriodPhase.Running, 0m, 1m).Status);
        Assert.Equal(KpiRiskStatus.NotStarted, At(KpiPeriodPhase.NotStarted, 100m, null).Status);
        Assert.Equal(KpiRiskStatus.NoData, At(KpiPeriodPhase.Ended, 100m, null).Status);
        // TC-Y08: 97% after the period is not ON_TRACK.
        Assert.Equal((KpiRiskStatus.NotMet, 0.03m), (At(KpiPeriodPhase.Ended, 100m, 97m).Status, At(KpiPeriodPhase.Ended, 100m, 97m).GapRatio!.Value));
        Assert.Equal(KpiRiskStatus.Met, At(KpiPeriodPhase.Ended, 100m, 100m).Status);
        Assert.False(KpiRiskStatus.IsConcluded(KpiRiskStatus.Unclassified));
        Assert.True(KpiRiskStatus.IsConcluded(KpiRiskStatus.NotMet));
    }

    [Theory] // TC-YE06: only the case just under the mark is labelled.
    [InlineData("KPI_CSAT", 10)]
    [InlineData("KPI_1STAR_RATE", 20)]
    [InlineData("KPI_LEAD_CONV", 10)]
    [InlineData("KPI_CARD_ACTIVE", 5)]
    [InlineData("KPI_DOC_COMPLIANCE", 10)]
    [InlineData("KPI_CROSS_SELL", 10)]
    public void LowSampleIsOnlyALabel(string code, int mark)
    {
        var policy = KpiRiskPolicy.For(code, Settings);
        Assert.Equal([false, true, false, false],
            new decimal?[] { 0m, mark - 1, mark, null }.Select(policy.IsLowSample));
        Assert.False(KpiRiskPolicy.For("KPI_CHURN", Settings).IsLowSample(1m));
    }

    [Theory]
    [InlineData("KPI_TERM_DEP", "VND", 504, 75, 80.64, 468.75, 35.25, false)] // TC-F01
    [InlineData("KPI_TERM_DEP", "VND", 10, 8, 2, 40, 0, true)] // TC-F04
    [InlineData("KPI_CASA", "VND", 10, -3, 5, -6, 16, false)]
    [InlineData("KPI_CARD_CREDIT", "Thẻ", 20, 7, 8, 17.5, 2.5, false)] // TC-F06
    [InlineData("KPI_TERM_DEP", "VND", 10, 8, 4, 20, 0, false)] // INT-07: 200% is not over 200%
    [InlineData("KPI_TERM_DEP", "VND", 10, 8.01, 4, 20.025, 0, true)]
    public void ForecastKeepsTheSeasonalPlan(
        string code, string unit, double target, double actual, double expected, double value, double shortfall, bool high)
    {
        var forecast = Forecast(code, unit, target, actual, expected, 10);
        Assert.Equal(((decimal)value, (decimal)shortfall, high, null),
            (forecast.Value!.Value, forecast.Shortfall!.Value, forecast.IsHigh, forecast.Reason));
        Assert.Equal((decimal)actual / (decimal)expected * 100m, forecast.Rate);
    }

    [Theory]
    [InlineData("KPI_TERM_DEP", 100, 5, 15d, 4, KpiForecastReason.TooEarly)] // TC-F03
    [InlineData("KPI_TERM_DEP", 100, 5, 9.99, 5, KpiForecastReason.TooEarly)]
    [InlineData("KPI_TERM_DEP", 100, 5, 10d, 5, null)]
    [InlineData("KPI_LOAN_OUTSTANDING", 100, 5, 50d, 10, KpiForecastReason.NotSupported)] // TC-F02
    [InlineData("KPI_CARD_CREDIT", 100, -1, 50d, 10, KpiForecastReason.NegativeCount)]
    [InlineData("KPI_TERM_DEP", 100, null, 50d, 10, KpiForecastReason.NoData)]
    [InlineData("KPI_TERM_DEP", 100, 5, null, 10, KpiForecastReason.NoPlan)]
    [InlineData("KPI_TERM_DEP", 0, 5, 0d, 10, KpiForecastReason.NoTarget)]
    public void ForecastSaysWhyItIsMissing(string code, double target, int? actual, double? expected, int closed, string? reason)
    {
        var forecast = Forecast(code, code == "KPI_CARD_CREDIT" ? "Thẻ" : "VND", target, actual, expected, closed);
        Assert.Equal(reason, forecast.Reason);
        Assert.Equal(reason is null, forecast.Value.HasValue);
    }

    [Fact]
    public void ForecastAndPaceStopWithThePeriod()
    {
        var ended = new KpiRiskInput(10m, 4m, 10m, new KpiPeriodClock(KpiPeriodPhase.Ended, 20, 20));
        Assert.Equal(KpiForecastReason.PeriodNotRunning, KpiForecastCalculator.Forecast(Kpi("KPI_TERM_DEP"), ended, Settings).Reason);
        Assert.Equal(new KpiPace(null, null, null), KpiForecastCalculator.Pace(ended));
    }

    [Fact]
    public void RequiredPaceDoesNotWaitForTheForecast()
    {
        // TC-F05, in millions of VND.
        Assert.Equal(new KpiPace(600m, 400m, 50m), KpiForecastCalculator.Pace(new KpiRiskInput(10_000m, 4_000m, 5_000m, Running(10))));
        // TC-F06
        Assert.Equal(1.08m, Math.Round(KpiForecastCalculator.Pace(new KpiRiskInput(20m, 7m, 8m, Running(8))).Required!.Value, 2));
        // INT-08: no increase from a zero pace.
        Assert.Equal(new KpiPace(1m, 0m, null), KpiForecastCalculator.Pace(new KpiRiskInput(10m, 0m, 1.7m, Running(2, 12))));
        // Met, no closed day, no day left.
        Assert.Null(KpiForecastCalculator.Pace(new KpiRiskInput(10m, 11m, 5m, Running(10))).Required);
        Assert.Null(KpiForecastCalculator.Pace(new KpiRiskInput(10m, 0m, 0m, Running(0))).Current);
        Assert.Null(KpiForecastCalculator.Pace(new KpiRiskInput(10m, 4m, 10m, Running(20))).Required);
    }

    [Fact]
    public void PriorityScoresRiskWeightAndFocus()
    {
        // TC-P02: a SLOW focus KPI can come before an AT_RISK one; INT-09: 91.
        var slow = Candidate("S", KpiRiskStatus.Slow, 0.1m, 1m, true);
        var red = Candidate("R", KpiRiskStatus.AtRisk, 0.9m, 0.5m, false);
        var focus = Candidate("F", KpiRiskStatus.AtRisk, 0.2m, 0.7m, true);
        var ranked = KpiPriorityRanker.Rank([red, slow, focus, Candidate("M", KpiRiskStatus.Met, 0m, 1m, true)]);
        Assert.Equal([(focus.KpiId, 91m), (slow.KpiId, 75m), (red.KpiId, 65m)], ranked.Select(r => (r.KpiId, r.Score!.Value)));
    }

    [Fact]
    public void PriorityTiesUseTheRelativeGapThenTheCode()
    {
        // TC-P05
        var money = Candidate("A", KpiRiskStatus.AtRisk, 0.3m, 1m, false);
        var cards = Candidate("C", KpiRiskStatus.AtRisk, 0.5m, 1m, false);
        var customers = Candidate("B", KpiRiskStatus.AtRisk, 0.4m, 1m, false);
        Assert.Equal([cards.KpiId, customers.KpiId, money.KpiId], Order(money, cards, customers));
        // One KPI without a comparable gap: the whole tie goes by code.
        var zero = Candidate("D", KpiRiskStatus.AtRisk, null, 1m, false);
        Assert.Equal([money.KpiId, customers.KpiId, cards.KpiId, zero.KpiId], Order(zero, money, cards, customers));
    }

    [Fact]
    public void PriorityListsUnscoredKpisAfterTheScoredOnesWithTheReason()
    {
        var scored = Candidate("Z", KpiRiskStatus.Slow, 0.1m, 0.1m, false);
        var noFocus = Candidate("A", KpiRiskStatus.Slow, 0.9m, 1m, null);
        var neither = Candidate("B", KpiRiskStatus.AtRisk, 0.2m, null, null);
        var ranked = KpiPriorityRanker.Rank([noFocus, neither, scored]);
        Assert.Equal([scored.KpiId, neither.KpiId, noFocus.KpiId], ranked.Select(r => r.KpiId));
        Assert.Equal([KpiPriorityMissing.Weight, KpiPriorityMissing.Focus], ranked[1].Missing);
        Assert.Equal([KpiPriorityMissing.Focus], ranked[2].Missing);
        Assert.All(ranked.Skip(1), r => Assert.Null(r.Score));

        // After the period: by gap, no score.
        var small = Candidate("A", KpiRiskStatus.NotMet, 0.1m, 1m, true);
        var large = Candidate("B", KpiRiskStatus.NotMet, 0.6m, 0.1m, false);
        Assert.Equal([large.KpiId, small.KpiId], Order(small, large));
        Assert.All(KpiPriorityRanker.Rank([small, large]), r => Assert.Null(r.Score));
    }

    /// <summary>P6Z-02: the order is ready for a flag, shown here with made-up ones; no operating source sets it.</summary>
    [Fact]
    public void AMandatoryViolationComesFirst()
    {
        // TC-P02, TC-P04: the flag beats a higher score, and taking it back restores the order.
        var slow = Candidate("S", KpiRiskStatus.Slow, 0.1m, 1m, true);
        var red = Candidate("R", KpiRiskStatus.AtRisk, 0.9m, 0.5m, false);
        Assert.Equal([red.KpiId, slow.KpiId], Order(slow, red with { HasMandatoryViolation = true }));
        Assert.Equal([slow.KpiId, red.KpiId], Order(slow, red));

        // INT-10: a flagged KPI without a risk still comes first, without a made-up score or weight.
        var noRisk = Candidate("N", KpiRiskStatus.Unclassified, null, null, false) with { HasMandatoryViolation = true };
        var ranked = KpiPriorityRanker.Rank([slow, noRisk, Candidate("U", KpiRiskStatus.Unclassified, null, 1m, true)]);
        Assert.Equal([(noRisk.KpiId, null), (slow.KpiId, 75m)], ranked.Select(r => (r.KpiId, r.Score)));
    }

    [Fact]
    public void PriorityWeightsAreRelativeToTheWholeProfile()
    {
        var (a, b) = (Guid.NewGuid(), Guid.NewGuid());
        Assert.Equal(new Dictionary<Guid, decimal> { [a] = 1m, [b] = 0.5m },
            KpiPriorityRanker.Normalize(new Dictionary<Guid, decimal> { [a] = 14m, [b] = 7m }));
        Assert.Empty(KpiPriorityRanker.Normalize(new Dictionary<Guid, decimal> { [a] = 0m }));
        Assert.Empty(KpiPriorityRanker.Normalize(new Dictionary<Guid, decimal>()));
    }

    [Fact] // TC-P03
    public void OnlyAnExemptedKpiLeavesItsWeightToTheGroup()
    {
        var (small, other, exempt) = (Kpi("A"), Kpi("B"), Kpi("C"));
        var group = new EvaluationProfileItem { Id = Guid.NewGuid(), WeightPercent = 70m };
        EvaluationProfileItem Leaf(KpiDefinition kpi, decimal weight)
        {
            (kpi.Id, kpi.Status) = (Guid.NewGuid(), KpiStatus.Active);
            return new() { Id = Guid.NewGuid(), ParentItemId = group.Id, KpiDefinitionId = kpi.Id, KpiDefinition = kpi, WeightPercent = weight };
        }

        EvaluationProfileItem[] items = [group, Leaf(small, 6m), Leaf(other, 54m), Leaf(exempt, 40m)];
        Assert.Equal(7m, EvaluationProfileTree.ProfileWeights(items, Days[^1], new HashSet<Guid> { exempt.Id })[small.Id]);
        // A KPI that only waits for its file is not exempted.
        Assert.Equal(4.2m, EvaluationProfileTree.ProfileWeights(items, Days[^1])[small.Id]);
    }

    private static (string, string?) StatusOf(KpiRiskResult result) => (result.Status, result.Reason);

    private static KpiRiskResult Balance(double target, double? opening, double? expected, double actual) =>
        KpiRiskClassifier.Classify(Kpi("KPI_LOAN_OUTSTANDING", type: KpiAggregationType.Balance),
            new KpiRiskInput((decimal)target, (decimal)actual, (decimal?)expected, Running(10), (decimal?)opening), Settings);

    private static KpiForecast Forecast(string code, string unit, double target, double? actual, double? expected, int closed) =>
        KpiForecastCalculator.Forecast(Kpi(code, unit),
            new KpiRiskInput((decimal)target, (decimal?)actual, (decimal?)expected, Running(closed)), Settings);

    private static KpiPriorityCandidate Candidate(string code, string status, decimal? gap, decimal? weight, bool? focus) =>
        new(Guid.NewGuid(), code, status, gap, weight, focus);

    private static Guid[] Order(params KpiPriorityCandidate[] candidates) =>
        [.. KpiPriorityRanker.Rank(candidates).Select(r => r.KpiId)];
}
