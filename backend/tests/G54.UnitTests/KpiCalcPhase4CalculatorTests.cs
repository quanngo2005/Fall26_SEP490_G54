using G54.BLL.Common;
using G54.DAL.Entities;
using Xunit;

namespace G54.UnitTests;

// KPI-CALC Phase 4A–4C: oracle values from the Phase 4 Seed Contract, computed independently of the readers.
public sealed class KpiCalcPhase4CalculatorTests
{
    private static readonly Guid Rm1 = Guid.Parse("00000000-0000-0000-0000-000000000001");
    private static readonly Guid Rm2 = Guid.Parse("00000000-0000-0000-0000-000000000002");
    private static readonly Guid OtherBranchRm = Guid.Parse("00000000-0000-0000-0000-000000000003");
    private static readonly DateOnly Jan1 = new(2027, 1, 1);
    private static readonly DateOnly Jan31 = new(2027, 1, 31);

    private static KpiActualResult Agg(KpiAggregationType type, string unit, params (decimal V, decimal? D)[] rows) =>
        KpiActualCalculator.Aggregate(type, unit, rows.Select(r => new KpiActualRow(r.V, r.D)).ToList());

    [Fact]
    public void Training_AvgPercentPoints_Is83_3333_NotMultipliedAgain()
    {
        var r = Agg(KpiAggregationType.Avg, "%", (900m, 10m), (100m, 2m));
        Assert.Equal(1000m, r.Numerator);
        Assert.Equal(12m, r.Denominator);
        Assert.Equal(83.3333m, Math.Round(r.Actual!.Value, 4));
    }

    [Fact]
    public void Churn_Avg_Is2_5Percent() => Assert.Equal(2.5m, Agg(KpiAggregationType.Avg, "%", (2000m, 800m)).Actual);

    [Fact]
    public void CrossSell_Avg_Is2_3() => Assert.Equal(2.3m, Agg(KpiAggregationType.Avg, "SP/KH", (1840m, 800m)).Actual);

    [Theory]
    [InlineData(48, 60, 80)]
    [InlineData(90, 100, 90)]
    [InlineData(6, 20, 30)]
    public void Ratio_PercentMultipliedOnce(int n, int d, int expected) =>
        Assert.Equal(expected, Agg(KpiAggregationType.Ratio, "%", (n, d)).Actual);

    [Fact]
    public void Ratio_PartitionsAddNAndDSeparately() =>
        Assert.Equal(80m, Agg(KpiAggregationType.Ratio, "%", (30m, 40m), (18m, 20m)).Actual);

    [Fact]
    public void Csat_And_OneStar()
    {
        Assert.Equal(4.5m, Agg(KpiAggregationType.Avg, "điểm/5", (9m, 2m)).Actual);
        Assert.Equal(5m, Agg(KpiAggregationType.Avg, "%", (100m, 20m)).Actual);
    }

    [Fact]
    public void ZeroDenominatorOrNoRows_IsNoData_NotZero()
    {
        Assert.Equal(KpiActualStatus.NoData, Agg(KpiAggregationType.Ratio, "%", (0m, 0m)).Status);
        Assert.Null(Agg(KpiAggregationType.Ratio, "%", (0m, 0m)).Actual);
        Assert.Equal(KpiActualStatus.NoData, Agg(KpiAggregationType.Sum, "VND").Status);
    }

    [Fact]
    public void RatioZeroNumerator_PositiveDenominator_IsValidZero() =>
        Assert.Equal(0m, Agg(KpiAggregationType.Ratio, "%", (0m, 20m)).Actual);

    [Fact]
    public void Balance_NotSummedByAggregate() =>
        Assert.Equal(KpiActualStatus.MissingData, Agg(KpiAggregationType.Balance, "tỷ", (846m, null), (849m, null)).Status);

    [Fact]
    public void Casa_SignedSum_Minus30Plus50_Is20()
    {
        var net = KpiActualCalculator.Net([Ev("C1", -30m), Ev("C2", 50m)], isCount: false);
        Assert.Equal(20m, net.Total);
        Assert.Empty(net.Rejected);
    }

    [Fact]
    public void Count_NegativeOriginal_IsRejected()
    {
        var net = KpiActualCalculator.Net([Ev("A1", 1m), Ev("A2", -1m)], isCount: true);
        Assert.Equal(1m, net.Total);
        Assert.Equal(["A2"], net.Rejected);
    }

    [Fact]
    public void Replay_CountsOnce_DifferentPayload_IsConflict()
    {
        var net = KpiActualCalculator.Net([Ev("T1", 10m), Ev("T1", 10m), Ev("T1", 99m), Ev("T2", 5m)], isCount: false);
        Assert.Equal(15m, net.Total);
        Assert.Equal(1, net.Replays);
        Assert.Equal(["T1"], net.Conflicts);
    }

    [Fact]
    public void FullReversal_CancelsCount_ExtraAndOrphanReversalsRejected()
    {
        var net = KpiActualCalculator.Net(
            [Ev("A1", 1m), Ev("A2", 1m), Ev("A3", 1m), Ev("R1", -1m, reverses: "A1"), Ev("R2", -1m, reverses: "A3"), Ev("R4", -1m, reverses: "A3"), Ev("R3", -1m, reverses: "ZZ")],
            isCount: true);
        // A1 fully reversed drops out; A3 reversed twice (2 > 1) keeps A3 whole and rejects both; R3 has no original.
        Assert.Equal(2m, net.Total);
        Assert.Equal(["A2", "A3"], net.Accepted.Select(e => e.Key).Order());
        Assert.Equal(3, net.Rejected.Count);
    }

    // R01–R03 (P4A-04): a partial reversal keeps the remaining value; reversing beyond the original is invalid, not clamped.
    [Fact]
    public void PartialReversal_R01_KeepsRemainder_ReplayCountsOnce()
    {
        var net = KpiActualCalculator.Net([Ev("T1", 100m), Ev("R1", -30m, reverses: "T1"), Ev("R1", -30m, reverses: "T1")], isCount: false);
        Assert.Equal(70m, net.Total);
        Assert.Equal(1, net.Replays);
        Assert.Empty(net.Rejected);
    }

    [Fact]
    public void PartialReversal_R02_TwoReversals_AndSameIdDifferentAmountIsConflict()
    {
        var net = KpiActualCalculator.Net(
            [Ev("T1", 100m), Ev("R1", -30m, reverses: "T1"), Ev("R2", -20m, reverses: "T1"), Ev("R2", -25m, reverses: "T1")],
            isCount: false);
        Assert.Equal(50m, net.Total);
        Assert.Equal(["R2"], net.Conflicts);
    }

    [Theory]
    [InlineData(100, 0, 0)]
    [InlineData(110, 100, 1)]
    public void Reversal_R03_FullGivesZero_BeyondOriginalRejectedNotClamped(int reversal, int expected, int rejected)
    {
        var net = KpiActualCalculator.Net([Ev("T1", 100m), Ev("R1", -reversal, reverses: "T1")], isCount: false);
        Assert.Equal(expected, net.Total);
        Assert.Equal(rejected, net.Rejected.Count);
        Assert.Equal(expected == 0 ? 0 : 1, net.Accepted.Count);
    }

    [Theory]
    [InlineData(80, 30)]
    [InlineData(30, 80)]
    public void Reversal_CumulativeBeyondOriginal_AllRejected_WhateverTheOrder(int first, int second)
    {
        var net = KpiActualCalculator.Net(
            [Ev("T1", 100m), Ev("R1", -first, reverses: "T1"), Ev("R2", -second, reverses: "T1")], isCount: false);
        Assert.Equal(100m, net.Total);
        Assert.Equal(["R1", "R2"], net.Rejected.Order());
    }

    [Fact]
    public void Scope_FilteredBeforeAggregation_AndPeriodBoundsCountedOnce()
    {
        var events = new[]
        {
            Ev("X1", 10m, date: Jan1), Ev("X2", 5m, date: Jan31), Ev("X3", 7m, date: Jan31.AddDays(1)),
            Ev("X4", 100m, rm: OtherBranchRm),
        };
        var permitted = new HashSet<Guid> { Rm1, Rm2 };
        var jan = KpiActualCalculator.Net(KpiActualCalculator.InScope(events, permitted, Jan1, Jan31), false).Total;
        var feb = KpiActualCalculator.Net(KpiActualCalculator.InScope(events, permitted, Jan31.AddDays(1), new DateOnly(2027, 2, 28)), false).Total;
        Assert.Equal(15m, jan);
        Assert.Equal(7m, feb);
    }

    [Fact]
    public void DistinctCif_IsUnionAcrossRms_NotSumOfChildren()
    {
        var events = new[] { Ev("E1", 1m, cif: "0012"), Ev("E2", 1m, rm: Rm2, cif: " 0012 "), Ev("E3", 1m, rm: Rm2, cif: "0099") };
        var perRm = events.GroupBy(e => e.EmployeeId).Sum(g => KpiActualCalculator.DistinctCustomers(g.ToList()).Actual);
        Assert.Equal(3m, perRm);
        Assert.Equal(2m, KpiActualCalculator.DistinctCustomers(events).Actual);
    }

    [Fact]
    public void DistinctCif_MissingCif_IsMissingData() =>
        Assert.Equal(KpiActualStatus.MissingData, KpiActualCalculator.DistinctCustomers([Ev("E1", 1m, cif: null)]).Status);

    [Fact]
    public void Balance_Q1_IsClosingValue858_9_NotSumOfMonths()
    {
        var mar31 = new DateOnly(2027, 3, 31);
        var snapshots = new[]
        {
            (Rm1, new DateOnly(2027, 1, 31), 1, 846m), (Rm1, new DateOnly(2027, 2, 28), 1, 849m),
            (Rm1, mar31, 1, 850m), (Rm1, mar31, 2, 858.9m),
        };
        Assert.Equal(858.9m, KpiActualCalculator.Balance(snapshots, mar31).Actual);
        Assert.Equal(KpiActualStatus.MissingData, KpiActualCalculator.Balance(snapshots, new DateOnly(2027, 6, 30)).Status);
    }

    [Fact]
    public void CardCredit_RawCountNotMultiplied() =>
        Assert.Equal(2m, KpiActualCalculator.Net([Ev("K1", 1m), Ev("K2", 1m)], isCount: true).Total);

    private static KpiSourceEvent Ev(string key, decimal value, string? reverses = null, Guid? rm = null, DateOnly? date = null, string? cif = "C") =>
        new(key, reverses, rm ?? Rm1, date ?? Jan1, value, cif);
}
