using G54.BLL.Common;
using G54.BLL.Services;
using G54.DAL.Entities;

namespace G54.UnitTests;

/// <summary>P6Z-01 (S2), P6D-05: only a confirmed batch proves a source complete, per source and per unit.</summary>
public sealed class KpiSourceMarksTests
{
    private static readonly DateOnly Friday = new(2026, 12, 11);

    [Fact]
    public async Task EachUnitTakesItsOwnMarkOrTheOneAboveAndTheSlowestDecides()
    {
        using var data = new SalesDashboardTestData(confirmSources: false);
        var department = data.Employee.DepartmentId;
        var branch = data.Db.Departments.Local.Single(d => d.Code == "BR").Id;
        var other = new Department { Id = Guid.NewGuid(), Code = "OTHER", Name = "Other", LevelType = DepartmentLevelType.Department, ParentDepartmentId = branch };
        data.Db.Add(other);
        await data.SaveAsync();
        async Task<DateOnly?> Mark(params Guid[] ids) => (await KpiSourceMarks.LoadAsync(
            data.Db.ImportBatches, await DepartmentHierarchy.LoadAsync(data.Db.Departments, default), ids, default)).CoreBanking;

        // A batch nobody confirmed, one with row errors, and another source prove nothing.
        data.Batch(ImportFileType.Transaction, null, null);
        data.Batch(ImportFileType.Transaction, Friday, department, errorRows: 1);
        data.Batch(ImportFileType.ServiceRating, Friday, department);
        await data.SaveAsync();
        Assert.Null(await Mark(department));

        data.Batch(ImportFileType.Transaction, Friday, department);
        await data.SaveAsync();
        Assert.Equal(Friday, await Mark(department));
        Assert.Null(await Mark(other.Id));
        Assert.Null(await Mark(department, other.Id));

        data.Batch(ImportFileType.Transaction, Friday.AddDays(-2), branch);
        await data.SaveAsync();
        Assert.Equal(Friday, await Mark(department));
        Assert.Equal(Friday.AddDays(-2), await Mark(other.Id));
        Assert.Equal(Friday.AddDays(-2), await Mark(department, other.Id));
        Assert.Null(await Mark());
    }

    [Fact]
    public async Task AWeekendNeedsNoNewFile()
    {
        var days = await new WeekdayWorkingDayCalendar().GetWorkingDaysAsync(null, new(2026, 12, 1), new(2026, 12, 31));
        Assert.Equal(Friday, KpiSourceMarks.RequiredThrough(days, new(2026, 12, 31), Friday.AddDays(3)));
        Assert.Equal(Friday.AddDays(3), KpiSourceMarks.RequiredThrough(days, new(2026, 12, 31), Friday.AddDays(4)));
        Assert.Equal(new DateOnly(2026, 12, 31), KpiSourceMarks.RequiredThrough(days, new(2026, 12, 31), new(2027, 1, 20)));
        Assert.Equal(Friday, KpiSourceMarks.RequiredThrough([], new(2026, 12, 31), Friday.AddDays(1)));
    }

    [Theory]
    [InlineData("KPI_TERM_DEP", "SUM", false, "CoreBanking")]
    [InlineData("KPI_CSAT", "AVG", true, "ServiceRating")]
    [InlineData("KPI_LOAN_OUTSTANDING", "BALANCE", false, "Balance")]
    [InlineData("KPI_TRAINING", "AVG", false, "Unproven")]
    [InlineData("KPI_RISK_SEVERE", "SUM", false, "Unproven")]
    public void EveryKpiHasOneSourceRule(string code, string aggregation, bool rated, string expected) =>
        Assert.Equal(expected, KpiSourceMarks.KindOf(new KpiDefinition
        {
            Code = code,
            AggregationType = Enum.Parse<KpiAggregationType>(aggregation, true),
            DataSource = rated ? KpiDataSource.ServiceRating : KpiDataSource.Transaction,
        }).ToString());

    [Theory]
    [InlineData("AT_RISK", false, "UNCLASSIFIED")]
    [InlineData("ON_TRACK", false, "UNCLASSIFIED")]
    [InlineData("MET", false, "MET")] // more rows cannot undo a reached volume
    [InlineData("MET", true, "UNCLASSIFIED")] // a signed movement can still fall
    [InlineData("NO_DATA", false, "NO_DATA")]
    public void AMissingSourceWithdrawsOnlyWhatItCouldChange(string status, bool isMovement, string expected)
    {
        var kpi = new KpiDefinition { Code = "KPI_X", AggregationType = KpiAggregationType.Sum, AllowsNegativeActual = isMovement };
        var check = new KpiSourceMarks(null, null).Check(kpi, Friday, isFinal: false);
        Assert.Equal((KpiRiskReason.SourceUnknown, false), (check.Reason, check.IsProven));
        Assert.Equal(expected, check.Apply(kpi, new KpiRiskResult(status, 90m)).Status);

        // A locked result is settled, whatever is known about the old files.
        Assert.Null(new KpiSourceMarks(null, null).Check(kpi, Friday, isFinal: true).Reason);
    }

    [Fact]
    public void AConfirmedViolationStaysAtRisk()
    {
        var kpi = new KpiDefinition { Code = "KPI_X", AggregationType = KpiAggregationType.Sum, Direction = KpiDirection.LowerBetter };
        Assert.Equal(KpiRiskStatus.AtRisk,
            new KpiSourceMarks(Friday, null).Check(kpi, Friday.AddDays(3), false).Apply(kpi, new KpiRiskResult(KpiRiskStatus.AtRisk)).Status);
    }
}
