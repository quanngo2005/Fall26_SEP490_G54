using G54.BLL.Services;

namespace G54.UnitTests;

public class PointMathTests
{
    [Fact]
    public void CountKpiEarnsPointsPerTransaction()
    {
        // 1 card = 30 points
        Assert.Equal(30m, 1m * PointMath.Effective(30m, 1m, 1m));
    }

    [Fact]
    public void AmountKpiEarnsPointsPerUnitSize()
    {
        // every 1,000,000 VND = 1 point
        Assert.Equal(5m, 5_000_000m * PointMath.Effective(1m, 1_000_000m, 1m));
    }

    [Fact]
    public void ConfiguredUnitSizeIsNotHardCoded()
    {
        // every 500,000,000 VND = 10 points
        Assert.Equal(20m, 1_000_000_000m * PointMath.Effective(10m, 500_000_000m, 1m));
    }

    [Fact]
    public void KpiDefinitionOverloadUsesItsPointsPerUnitAndUnitSize()
    {
        var kpi = new G54.DAL.Entities.KpiDefinition { PointsPerUnit = 2m, UnitSize = 1_000_000m };

        Assert.Equal(3m, 1_500_000m * PointMath.Effective(kpi));
        Assert.Equal(6m, 1_500_000m * PointMath.Effective(kpi, 2m));
    }

    [Fact]
    public void MultiplierScalesThePoints()
    {
        Assert.Equal(45m, 1m * PointMath.Effective(30m, 1m, 1.5m));
    }
}
