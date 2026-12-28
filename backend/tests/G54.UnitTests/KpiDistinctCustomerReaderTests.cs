using G54.BLL.Common;
using G54.DAL.Entities;
using Xunit;

namespace G54.UnitTests;

// EX06B: the counting rules without a database; loading the CIFs is covered by KpiCalcPhase4Ex06PostgresTests.
public sealed class KpiDistinctCustomerReaderTests
{
    private static readonly Guid An = Guid.NewGuid();
    private static readonly Guid Binh = Guid.NewGuid();

    [Fact]
    public void ACustomerHeldByTwoEmployeesCountsOnceAndIsReported()
    {
        var (rows, cifs) = Data((An, 2m, true, [("C1", 1m), ("C2", 1m)]), (Binh, 1m, true, [("C1", 1m)]));

        var result = KpiDistinctCustomerReader.Count(rows, cifs, periodClosed: false);

        Assert.Equal(2m, result.Actual.Actual);
        Assert.Equal(["C1"], result.SharedCifs);
        Assert.False(result.Legacy);
    }

    [Fact]
    public void AReversedOpeningDropsOutAndLeavesARealZero()
    {
        var (rows, cifs) = Data((An, 1m, true, [("C1", 1m)]), (An, -1m, true, [("C1", -1m)]));

        Assert.Equal(0m, KpiDistinctCustomerReader.Count(rows, cifs, periodClosed: false).Actual.Actual);
    }

    [Fact]
    public void AnUntracedAmountIsMissingWhileOpenAndKeptAsRecordedOnceClosed()
    {
        var (rows, cifs) = Data((An, 1m, true, [("C1", 1m)]), (Binh, 3m, false, []));

        var open = KpiDistinctCustomerReader.Count(rows, cifs, periodClosed: false);
        var closed = KpiDistinctCustomerReader.Count(rows, cifs, periodClosed: true);

        Assert.Equal(KpiActualResult.MissingData, open.Actual);
        Assert.Equal(4m, closed.Actual.Actual);
        Assert.True(closed.Legacy);
        Assert.Equal(KpiActualResult.NoData, KpiDistinctCustomerReader.Count([], cifs, periodClosed: true).Actual);
    }

    [Fact]
    public void AYearIsNotTheSumOfItsMonths()
    {
        var (rows, cifs) = Data((An, 1m, true, [("C1", 1m)]), (An, 1m, true, [("C1", 1m)]));

        var counts = KpiDistinctCustomerReader.CountGroups(
            [(rows[0], "T1"), (rows[1], "T2"), (rows[0], "2027"), (rows[1], "2027")], cifs, _ => false);

        Assert.Equal((1m, 1m, 1m), (counts["T1"], counts["T2"], counts["2027"]));
    }

    [Theory]
    [InlineData(PeriodStatus.Closed, 31, true)]
    [InlineData(PeriodStatus.Closed, 30, false)]
    [InlineData(PeriodStatus.Open, 31, false)]
    public void OnlyAClosedPeriodThatHoldsTheWholeRangeCounts(PeriodStatus status, int lastDay, bool expected)
    {
        var period = new EvaluationPeriod { Status = status, StartDate = new DateOnly(2027, 1, 1), EndDate = new DateOnly(2027, 1, lastDay) };

        Assert.Equal(expected, KpiDistinctCustomerReader.IsClosed([period], new DateOnly(2027, 1, 1), new DateOnly(2027, 1, 31)));
    }

    private static (List<DistinctProgressRow> Rows, Dictionary<Guid, ProgressCifs> Cifs) Data(
        params (Guid Employee, decimal Value, bool Complete, (string Cif, decimal Raw)[] Items)[] source)
    {
        var data = source.Select(s => (Row: new DistinctProgressRow(Guid.NewGuid(), s.Employee, s.Value), Source: s)).ToList();
        return (data.Select(d => d.Row).ToList(), data.ToDictionary(
            d => d.Row.ProgressId,
            d => new ProgressCifs(d.Source.Complete, d.Source.Items.Select(i => (i.Cif, d.Source.Employee, i.Raw)).ToList())));
    }
}
