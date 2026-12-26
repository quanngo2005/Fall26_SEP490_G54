using System.Reflection;
using ClosedXML.Excel;
using G54.Api.Authorization;
using G54.Api.Controllers;
using G54.BLL.Common;
using G54.BLL.Common.Exceptions;
using G54.BLL.Dtos.Permission;
using G54.BLL.Dtos.UnitDashboard;
using G54.BLL.Services;
using G54.DAL.Entities;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Options;

namespace G54.UnitTests;

/// <summary>Phase 6E: the dashboard of a department and of a branch.</summary>
public sealed class UnitDashboardServiceTests
{
    [Fact] // AC-DM01, AC-DM02
    public async Task TheDepartmentIsMeasuredOnItsOwnTargetAndNotOnTheAverageOfItsPeople()
    {
        using var f = new Fixture();
        var month = f.Period("2026-12", PeriodType.Month, new(2026, 12, 1), new(2026, 12, 31));
        var kpi = f.Kpi("KPI_TERM_DEP");
        var first = f.Sales("SO1", f.P);
        var second = f.Sales("SO2", f.P);
        var other = f.Sales("SO3", f.Q);
        var target = f.Target(kpi, month, 150m, f.P);
        f.Actual(f.Target(kpi, month, 50m, employee: first), new(2026, 12, 2), 40m);
        f.Actual(f.Target(kpi, month, 100m, employee: second), new(2026, 12, 2), 30m);
        f.Actual(f.Target(kpi, month, 100m, employee: other), new(2026, 12, 2), 99m);

        var row = Assert.Single((await f.Get(f.ManagerP)).Kpis);
        Assert.Equal((70m, 46.67m, 80m, 150m, 0m), (row.Actual!.Value, row.AchievementRate!.Value, row.Gap!.Value, row.AllocatedTarget!.Value, row.UnallocatedTarget!.Value));

        target.TargetValue = 160m;
        var view = await f.Get(f.ManagerP);
        row = Assert.Single(view.Kpis);
        Assert.Equal((43.75m, 90m, 10m), (row.AchievementRate!.Value, row.Gap!.Value, row.UnallocatedTarget!.Value));
        Assert.Equal([(50m, 80m), (100m, 30m)], view.Children.OrderBy(c => c.Code).Select(c => (c.Cells[0].Target!.Value, c.Cells[0].AchievementRate!.Value)));
    }

    [Fact] // TC-X08
    public async Task ResultsKeptOnTheUnitCountOnceBeforeAndAfterTheyAreGivenToAPerson()
    {
        using var f = new Fixture();
        // Monday 14 to Thursday 17: two of four days closed.
        var month = f.Period("2026-12", PeriodType.Month, new(2026, 12, 14), new(2026, 12, 17));
        var kpi = f.Kpi("KPI_TERM_DEP");
        var target = f.Target(kpi, month, 50m, f.P);
        var own = f.Target(kpi, month, 45m, employee: f.Sales("SO1", f.P));
        f.Actual(own, new(2026, 12, 14), 23m);

        var row = Assert.Single((await f.Get(f.ManagerP)).Kpis);
        Assert.Equal((25m, 23m, 92m, 5m, "SLOW"), (row.Expected!.Value, row.ClosedActual!.Value, row.AdherenceRate!.Value, row.UnallocatedTarget!.Value, row.Status));

        var loose = f.Actual(target, new(2026, 12, 15), 2m);
        row = Assert.Single((await f.Get(f.ManagerP)).Kpis);
        Assert.Equal((25m, 2m, "ON_TRACK"), (row.Actual!.Value, row.UnassignedActual!.Value, row.Status));

        loose.TargetAssignmentId = own.Id;
        row = Assert.Single((await f.Get(f.ManagerP)).Kpis);
        Assert.Equal((25m, null), (row.Actual!.Value, row.UnassignedActual));
    }

    [Fact] // AC-DM03
    public async Task TheBusinessRateIsNormalisedOverTheKpisWithData()
    {
        using var f = new Fixture();
        var month = f.Period("2026-12", PeriodType.Month, new(2026, 12, 1), new(2026, 12, 31));
        var profile = f.Profile("EP-REF", 3);
        var person = f.Sales("SO1", f.P);
        foreach (var (code, weight, actual) in new[] { ("KPI_CASA", 30m, 100m), ("KPI_TERM_DEP", 25m, 80m), ("KPI_NEW_CUST", 15m, 60m), ("KPI_QR", 15m, 40m) })
        {
            var kpi = f.Kpi(code);
            f.Weight(profile, kpi, weight);
            f.Target(kpi, month, 100m, f.P);
            f.Actual(f.Target(kpi, month, 100m, employee: person), new(2026, 12, 2), actual);
        }

        var quality = f.Kpi("KPI_CSAT", KpiAggregationType.Avg);
        f.Weight(profile, quality, 15m);
        f.Target(quality, month, 4.6m, f.P);
        await f.Db.SaveChangesAsync();

        var trend = await f.Service(f.ManagerP).GetTrendAsync(f.ManagerP.Id, f.P.Id, null);
        Assert.Equal((76.47m, true, true), (trend.Points[^1].BusinessRate!.Value, trend.Points[^1].IsCurrent, trend.Points[^1].HasProfileWeights));
        Assert.Equal(76.47m, trend.Parts.Sum(p => p.Contribution));
        Assert.Equal("NOT_VOLUME", trend.Parts.Single(p => p.Code == "KPI_CSAT").ExcludedReason);
    }

    // 4.2: the reference profile's weight items are read once per distinct (code, version) and reused across months.
    // Guards against a caching bug conflating two different profile versions that cover different trend months.
    [Fact]
    public async Task EachTrendMonthKeepsTheBusinessRateOfItsOwnProfileVersionWhenTheReferenceProfileChangesMidTrend()
    {
        using var f = new Fixture();
        var november = f.Period("2026-11", PeriodType.Month, new(2026, 11, 1), new(2026, 11, 30));
        var december = f.Period("2026-12", PeriodType.Month, new(2026, 12, 1), new(2026, 12, 31));
        var profileNov = f.Profile("EP-NOV", 1);
        var profileDec = f.Profile("EP-DEC", 2);
        var person = f.Sales("SO1", f.P);
        var kpiA = f.Kpi("KPI_A");
        var kpiB = f.Kpi("KPI_B");
        // Same achievement every month: A at 100%, B at 50%. Only the weight (hence the blended rate) differs by profile.
        f.Weight(profileNov, kpiA, 80m);
        f.Weight(profileNov, kpiB, 20m);
        f.Weight(profileDec, kpiA, 20m);
        f.Weight(profileDec, kpiB, 80m);
        foreach (var month in new[] { november, december })
        {
            f.Target(kpiA, month, 100m, f.P);
            f.Target(kpiB, month, 100m, f.P);
            f.Actual(f.Target(kpiA, month, 100m, employee: person), month.StartDate, 100m);
            f.Actual(f.Target(kpiB, month, 100m, employee: person), month.StartDate, 50m);
        }

        var options = new UnitProfileReferenceOptions
        {
            Items =
            [
                new() { Level = "DEPARTMENT", From = november.StartDate, To = november.EndDate, ProfileCode = "EP-NOV", ProfileVersion = 1, Basis = "TEST" },
                new() { Level = "DEPARTMENT", From = december.StartDate, To = december.EndDate, ProfileCode = "EP-DEC", ProfileVersion = 2, Basis = "TEST" },
            ],
        };
        await f.Db.SaveChangesAsync();

        var trend = await f.Service(f.ManagerP, options).GetTrendAsync(f.ManagerP.Id, f.P.Id, null);

        var novPoint = trend.Points.Single(p => p.Code == "2026-11");
        var decPoint = trend.Points.Single(p => p.Code == "2026-12");
        Assert.True(novPoint.HasProfileWeights);
        Assert.True(decPoint.HasProfileWeights);
        // Nov (A=80, B=20): 100*0.8 + 50*0.2 = 90. Dec (A=20, B=80): 100*0.2 + 50*0.8 = 60.
        Assert.Equal(90m, novPoint.BusinessRate!.Value);
        Assert.Equal(60m, decPoint.BusinessRate!.Value);
    }

    [Fact] // AC-BM01, AC-BM02
    public async Task QuarterAndYearKeepTheirOwnTargetTotalAndExpectation()
    {
        using var f = new Fixture();
        var kpi = f.Kpi("KPI_TERM_DEP");
        var person = f.Sales("SO1", f.P);
        var year = f.Period("2026", PeriodType.Year, new(2026, 1, 1), new(2026, 12, 31));
        var quarter = f.Period("2026-Q4", PeriodType.Quarter, new(2026, 10, 1), new(2026, 12, 31));
        f.Period("2026-Q3", PeriodType.Quarter, new(2026, 7, 1), new(2026, 9, 30));
        foreach (var (month, last, days) in new[] { (10, 31, 22m), (11, 30, 21m), (12, 31, 23m) })
        {
            f.Target(kpi, f.Period($"2026-{month}", PeriodType.Month, new(2026, month, 1), new(2026, month, last)), days * 300m / 66m, f.Branch);
        }

        f.Target(kpi, year, 1000m, f.Branch);
        f.Target(kpi, quarter, 300m, f.Branch);
        var own = f.Target(kpi, year, 1000m, employee: person);
        f.Actual(own, new(2026, 9, 30), 690m);
        f.Actual(own, new(2026, 10, 1), 210m);

        var byDefault = await f.Get(f.Director);
        Assert.Equal(("2026-Q4", 66, 54, 12, 81.82m), (byDefault.Period.Code, byDefault.WorkingDays, byDefault.ClosedWorkingDays, byDefault.RemainingWorkingDays, byDefault.ExpectedRate!.Value));
        var row = Assert.Single(byDefault.Kpis);
        Assert.Equal((210m, 70m, 245.4545m, 85.56m), (row.Actual!.Value, row.AchievementRate!.Value, row.Expected!.Value, row.AdherenceRate!.Value));

        row = Assert.Single((await f.Get(f.Director, period: "2026")).Kpis);
        Assert.Equal((900m, 90m), (row.Actual!.Value, row.AchievementRate!.Value));

        // A half year needs both of its quarters; Q3 has no target here.
        var half = await f.Get(f.Director, period: "2026-h2");
        Assert.Equal((null, "HALF_YEAR", new DateOnly(2026, 7, 1)), (half.Period.PeriodId, half.Period.Type, half.Period.StartDate));
        Assert.Equal((900m, null, "NO_TARGET"), (half.Kpis[0].Actual!.Value, half.Kpis[0].Target, half.Kpis[0].Status));
    }

    [Fact] // AC-BM03, AC-BM04
    public async Task TheBranchComparesItsUnitsAndNamesTheLateOne()
    {
        using var f = new Fixture(confirmSources: false);
        f.Batch(new(2026, 12, 15), f.P);
        f.Batch(new(2026, 12, 14), f.Q);
        var quarter = f.Period("2026-Q4", PeriodType.Quarter, new(2026, 10, 1), new(2026, 12, 31));
        var kpi = f.Kpi("KPI_TERM_DEP");
        f.Target(kpi, quarter, 300m, f.Branch);
        f.Target(kpi, quarter, 100m, f.P);
        f.Target(kpi, quarter, 200m, f.Q);
        f.Actual(f.Target(kpi, quarter, 100m, employee: f.Sales("SO1", f.P)), new(2026, 10, 1), 90m);
        f.Actual(f.Target(kpi, quarter, 200m, employee: f.Sales("SO2", f.Q)), new(2026, 10, 1), 120m);

        var view = await f.Get(f.Director);
        Assert.Equal((210m, 90m, 300m), (view.Kpis[0].Actual!.Value, view.Kpis[0].Gap!.Value, view.Kpis[0].AllocatedTarget!.Value));
        Assert.Equal([("P", 90m), ("Q", 60m)], view.Children.OrderBy(c => c.Code).Select(c => (c.Code, c.Cells[0].AchievementRate!.Value)));
        var source = view.Sources.Single(s => s.Source == "CORE_BANKING");
        Assert.Equal((new DateOnly(2026, 12, 14), new DateOnly(2026, 12, 15)), (source.CompleteThrough!.Value, source.RequiredThrough));
        Assert.Equal(new UnitDashboardLateUnitDto(f.Q.Id, "Q", new(2026, 12, 14)), Assert.Single(source.LateUnits));

        f.Batch(new(2026, 12, 15), f.Q);
        source = (await f.Get(f.Director)).Sources.Single(s => s.Source == "CORE_BANKING");
        Assert.Empty(source.LateUnits);
    }

    [Fact]
    public async Task NoUnitIsLateBeforeThePeriodHasAClosedWorkingDay()
    {
        using var f = new Fixture(confirmSources: false);
        var next = f.Period("2027-Q1", PeriodType.Quarter, new(2027, 1, 1), new(2027, 3, 31));
        f.Target(f.Kpi("KPI_TERM_DEP"), next, 300m, f.Branch);

        var view = await f.Get(f.Director, period: "2027-Q1");
        Assert.Null(view.ClosedThrough);
        Assert.All(view.Sources, source => Assert.Empty(source.LateUnits));
        Assert.Equal("NOT_STARTED", view.Kpis[0].Status);
    }

    [Fact] // P6P-02 to P6P-05, P6Z-03
    public async Task PriorityUsesTheReferenceWeightAndTheFocusOfThePeriod()
    {
        using var f = new Fixture();
        var month = f.Period("2026-12", PeriodType.Month, new(2026, 12, 1), new(2026, 12, 31));
        var profile = f.Profile("EP-REF", 3);
        var person = f.Sales("SO1", f.P);
        var heavy = f.Kpi("KPI_CASA");
        var focused = f.Kpi("KPI_TERM_DEP");
        foreach (var (kpi, weight) in new[] { (heavy, 60m), (focused, 30m) })
        {
            f.Weight(profile, kpi, weight);
            f.Target(kpi, month, 100m, f.P);
            f.Actual(f.Target(kpi, month, 100m, employee: person), new(2026, 12, 2), 1m);
        }

        var view = await f.Get(f.ManagerP);
        Assert.All(view.Kpis, k => Assert.Equal((null, "FOCUS"), (k.PriorityScore, Assert.Single(k.PriorityMissing))));

        month.FocusKpiIds = $"[\"{focused.Id}\"]";
        view = await f.Get(f.ManagerP);
        Assert.Equal([focused.Id, heavy.Id], view.PriorityKpiIds);
        Assert.Equal([(80m, 66.67m), (85m, 33.33m)], new[] { heavy, focused }.Select(k => view.Kpis.Single(r => r.KpiId == k.Id)).Select(k => (k.PriorityScore!.Value, k.Weight!.Value)));
        Assert.Equal(new UnitDashboardWeightReferenceDto("EP-REF", 3, "TEST"), view.WeightReference);
        Assert.Equal((2, 2, 1, 1), (view.Overview.EvaluatedKpiCount, view.Overview.AtRiskKpiCount, view.Overview.ChildCount, view.Overview.ChildrenNeedingSupport));

        // The person has no profile of their own, so the unit's weights are not lent to them.
        Assert.Equal(heavy.Id, Assert.Single(view.Children).TopKpiId);
    }

    [Fact] // P6Z-06A
    public async Task AWithdrawnKpiLeavesTheRunningPeriodAndStaysInTheHistory()
    {
        using var f = new Fixture();
        var running = f.Period("2026-12", PeriodType.Month, new(2026, 12, 1), new(2026, 12, 31));
        var past = f.Period("2026-11", PeriodType.Month, new(2026, 11, 1), new(2026, 11, 30));
        var kpi = f.Kpi("KPI_LOAN_DISB");
        kpi.Status = KpiStatus.Inactive;
        var person = f.Sales("SO1", f.P);
        foreach (var period in new[] { running, past })
        {
            f.Target(kpi, period, 100m, f.P);
            f.Actual(f.Target(kpi, period, 100m, employee: person), period.StartDate, 40m);
        }

        Assert.Empty((await f.Get(f.ManagerP)).Kpis);
        Assert.Equal((40m, "NOT_MET"), (await f.Get(f.ManagerP, period: "2026-11")).Kpis.Select(k => (k.Actual!.Value, k.Status)).Single());
    }

    [Fact]
    public async Task ABalanceAddsUpThePeopleWhoHoldIt()
    {
        using var f = new Fixture();
        var month = f.Period("2026-12", PeriodType.Month, new(2026, 12, 1), new(2026, 12, 31));
        var kpi = f.Kpi("KPI_LOAN_OUTSTANDING", KpiAggregationType.Balance);
        var people = new[] { f.Sales("SO1", f.P), f.Sales("SO2", f.P) };
        f.Target(kpi, month, 100m, f.P);
        foreach (var person in people)
        {
            f.Target(kpi, month, 50m, employee: person);
        }

        f.Balance(kpi, people[0], new(2026, 12, 15), 30m);
        var row = (await f.Get(f.ManagerP)).Kpis.Single();
        Assert.Equal((30m, "UNCLASSIFIED"), (row.Actual!.Value, row.Status));

        f.Balance(kpi, people[1], new(2026, 12, 15), 80m);
        row = (await f.Get(f.ManagerP)).Kpis.Single();
        Assert.Equal((110m, "MET"), (row.Actual!.Value, row.Status));
    }

    [Fact] // AC-DM06
    public async Task FileRowsAreCountedApartFromTheResults()
    {
        using var f = new Fixture();
        f.Period("2026-12", PeriodType.Month, new(2026, 12, 1), new(2026, 12, 31));
        var person = f.Sales("SO1", f.P);
        f.File(person, matched: 8, notMatched: 1, open: 1);
        f.File(f.Sales("SO9", f.Q), matched: 5, notMatched: 0, open: 0);

        var file = (await f.Get(f.ManagerP)).ImportedFile!;
        Assert.Equal((10, 8, 1, 1, 88.89m), (file.Rows, file.MatchedRows, file.NotMatchedRows, file.UnreconciledRows, file.MatchRate!.Value));
    }

    [Fact] // P6-N12
    public async Task EveryoneStaysInsideTheirOwnUnit()
    {
        using var f = new Fixture();
        f.Period("2026-12", PeriodType.Month, new(2026, 12, 1), new(2026, 12, 31));
        f.Period("2026-Q4", PeriodType.Quarter, new(2026, 10, 1), new(2026, 12, 31));

        Assert.Equal("P", (await f.Get(f.ManagerP)).Unit.Code);
        Assert.Equal("P", (await f.Get(f.Director, f.P.Id)).Unit.Code);
        await Assert.ThrowsAsync<ForbiddenException>(() => f.Get(f.ManagerP, f.Q.Id));
        await Assert.ThrowsAsync<ForbiddenException>(() => f.Get(f.ManagerP, f.Branch.Id));
        await Assert.ThrowsAsync<ForbiddenException>(() => f.Get(f.Director, f.OtherBranch.Id));
        await Assert.ThrowsAsync<ForbiddenException>(() => f.Get(f.Officer));
        await Assert.ThrowsAsync<NotFoundException>(() => f.Get(f.Director, Guid.NewGuid()));
        await Assert.ThrowsAsync<NotFoundException>(() => f.Get(f.Director, period: "2026-13"));
        await Assert.ThrowsAsync<ForbiddenException>(() => f.Service(f.ManagerP).GetTrendAsync(f.ManagerP.Id, f.Q.Id, null));
        await Assert.ThrowsAsync<ForbiddenException>(() => f.Service(f.ManagerP).ExportAsync(f.ManagerP.Id, f.Q.Id, null));
    }

    [Fact]
    public async Task TheFileHoldsTheFiguresOfTheScreen()
    {
        using var f = new Fixture();
        var month = f.Period("2026-12", PeriodType.Month, new(2026, 12, 1), new(2026, 12, 31));
        var kpi = f.Kpi("KPI_TERM_DEP");
        f.Target(kpi, month, 100m, f.P);
        f.Actual(f.Target(kpi, month, 100m, employee: f.Sales("SO1", f.P)), new(2026, 12, 2), 40m);
        await f.Db.SaveChangesAsync();

        var file = await f.Service(f.ManagerP).ExportAsync(f.ManagerP.Id, f.P.Id, null);
        Assert.Equal("dashboard-p-2026-12.xlsx", file.FileName);
        using var stream = new MemoryStream(file.Content);
        using var workbook = new XLWorkbook(stream);
        Assert.Equal(["KPI", "Cap duoi", "Xu huong"], workbook.Worksheets.Select(s => s.Name));
        Assert.Equal(("KPI_TERM_DEP", 40m), (workbook.Worksheet(1).Cell(4, 2).GetString(), workbook.Worksheet(1).Cell(4, 6).GetValue<decimal>()));
        Assert.Equal("SO1", workbook.Worksheet(2).Cell(4, 1).GetString());
    }

    [Fact]
    public void TheControllerIsReadOnlyAndNeedsTheDepartmentScope()
    {
        var type = typeof(UnitDashboardsController);
        Assert.Equal("unit-dashboards", type.GetCustomAttribute<RouteAttribute>()?.Template);
        Assert.NotNull(type.GetCustomAttribute<HasPermissionAttribute>());
        Assert.Equal(["me", "{unitId:guid}", "{unitId:guid}/trend", "{unitId:guid}/export"],
            type.GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly)
                .Select(m => m.GetCustomAttribute<HttpGetAttribute>()!.Template!).OrderBy(t => t.Length));
    }

    /// <summary>Branch BR with departments P and Q, and another branch; read on Wednesday 16/12/2026.</summary>
    [Fact]
    public async Task RatingKpisReadTheRatingsThemselvesAndNotTheLedger()
    {
        using var f = new Fixture();
        var month = f.Period("2026-12", PeriodType.Month, new(2026, 12, 1), new(2026, 12, 31));
        var person = f.Sales("SO1", f.P);
        foreach (var code in new[] { "KPI_CSAT", "KPI_1STAR_RATE" })
        {
            var kpi = f.Kpi(code, KpiAggregationType.Avg);
            kpi.DataSource = KpiDataSource.ServiceRating;
            f.Target(kpi, month, 4m, f.P);
            f.Actual(f.Target(kpi, month, 4m, employee: person), new(2026, 12, 2), 4.9m);
        }

        foreach (var score in new short[] { 1, 5 })
        {
            f.Db.Add(new ServiceRating { Id = Guid.NewGuid(), EmployeeId = person.Id, TransactionCode = $"R{score}", RatingDate = new(2026, 12, 10), Score = score });
        }

        var rows = (await f.Get(f.ManagerP)).Kpis.ToDictionary(k => k.Code, k => k.Actual);
        Assert.Equal((3m, 50m), (rows["KPI_CSAT"], rows["KPI_1STAR_RATE"]));
    }

    [Theory] // The target of a past month stays with the unit the person worked in then, with or without a result.
    [InlineData(true)]
    [InlineData(false)]
    public async Task ATransferLeavesTheOldTargetWithTheOldUnit(bool hasActual)
    {
        using var f = new Fixture();
        f.Period("2026-12", PeriodType.Month, new(2026, 12, 1), new(2026, 12, 31));
        var month = f.Period("2026-11", PeriodType.Month, new(2026, 11, 1), new(2026, 11, 30));
        var kpi = f.Kpi("KPI_TERM_DEP");
        var person = f.Sales("MOVED", f.P);
        f.Db.EmployeeDepartmentHistories.Local.Single(h => h.EmployeeId == person.Id).EffectiveFrom = new(2026, 12, 1);
        f.Db.Add(new EmployeeDepartmentHistory
        {
            Id = Guid.NewGuid(),
            EmployeeId = person.Id,
            DepartmentId = f.Q.Id,
            EffectiveFrom = new(2026, 1, 1),
            EffectiveTo = new(2026, 12, 1),
        });
        f.Target(kpi, month, 200m, f.P);
        f.Target(kpi, month, 100m, f.Q);
        var own = f.Target(kpi, month, 100m, employee: person);
        if (hasActual)
        {
            f.Actual(own, new(2026, 11, 10), 60m);
        }

        var before = Assert.Single((await f.Get(f.Director, f.Q.Id, "2026-11")).Kpis);
        var after = Assert.Single((await f.Get(f.ManagerP, period: "2026-11")).Kpis);

        Assert.Equal((100m, hasActual ? 60m : 0m), (before.AllocatedTarget, before.Actual ?? 0m));
        Assert.Equal((0m, 0m), (after.AllocatedTarget, after.Actual ?? 0m));
    }

    private sealed class Fixture : IDisposable
    {
        private static readonly DateTimeOffset Now = new(2026, 12, 16, 3, 0, 0, TimeSpan.Zero);
        private readonly SalesDashboardTestData data = new(Now, confirmSources: false);
        private readonly JobPosition sales = new() { Id = Guid.NewGuid(), Code = "SALES", Title = "Sales" };
        private readonly JobPosition manager = new() { Id = Guid.NewGuid(), Code = "MANAGER", Title = "Manager" };
        private readonly Dictionary<Guid, string> scopes = [];

        public Fixture(bool confirmSources = true)
        {
            Db.RemoveRange(Db.EvaluationPeriods.Local);
            Branch = Department("BR1", DepartmentLevelType.Branch, null);
            OtherBranch = Department("BR2", DepartmentLevelType.Branch, null);
            P = Department("P", DepartmentLevelType.Department, Branch.Id);
            Q = Department("Q", DepartmentLevelType.Department, Branch.Id);
            Db.AddRange(sales, manager);
            ManagerP = Account(Person("DM", P, manager), "Dept");
            Director = Account(Person("BM", Branch, manager), "Branch");
            Officer = Account(Person("RM", Q, manager), "Own");
            if (confirmSources)
            {
                Batch(new(2026, 12, 15), Branch);
            }
        }

        public G54.DAL.AppDbContext Db => data.Db;
        public Department Branch { get; }
        public Department OtherBranch { get; }
        public Department P { get; }
        public Department Q { get; }
        public Account ManagerP { get; }
        public Account Director { get; }
        public Account Officer { get; }

        public UnitDashboardService Service(Account account, UnitProfileReferenceOptions? referenceOptions = null) =>
            new(Db, new Permissions(scopes[account.Id]), new WeekdayWorkingDayCalendar(),
                new LiveSystemParametersOptions(data.Parameters), Options.Create(referenceOptions ?? new UnitProfileReferenceOptions
                {
                    Items = [new() { Level = "DEPARTMENT", From = new(2026, 1, 1), To = new(2026, 12, 31), ProfileCode = "EP-REF", ProfileVersion = 3, Basis = "TEST" }],
                }), new FixedTime());

        public async Task<UnitDashboardDto> Get(Account account, Guid? unitId = null, string? period = null)
        {
            await Db.SaveChangesAsync();
            return await Service(account).GetAsync(account.Id, unitId, period);
        }

        public Employee Sales(string code, Department department) => Person(code, department, sales);

        public EvaluationPeriod Period(string code, PeriodType type, DateOnly start, DateOnly end)
        {
            var period = data.Period(start, end, type);
            period.Code = code;
            return period;
        }

        public KpiDefinition Kpi(string code, KpiAggregationType aggregation = KpiAggregationType.Sum)
        {
            var kpi = data.Kpi(code, aggregation);
            kpi.Unit = "VND";
            kpi.Direction = KpiDirection.HigherBetter;
            kpi.Status = KpiStatus.Active;
            return kpi;
        }

        public TargetAssignment Target(KpiDefinition kpi, EvaluationPeriod period, decimal value, Department? unit = null, Employee? employee = null)
        {
            var target = data.Target(kpi, period, value, employee);
            if (unit is not null)
            {
                target.EmployeeId = null;
                target.DepartmentId = unit.Id;
            }

            return target;
        }

        public ActualProgress Actual(TargetAssignment target, DateOnly date, decimal value)
        {
            var row = new ActualProgress { Id = Guid.NewGuid(), TargetAssignmentId = target.Id, ProgressDate = date, Value = value, Status = ActualProgressStatus.Valid };
            Db.Add(row);
            return row;
        }

        public void Balance(KpiDefinition kpi, Employee employee, DateOnly date, decimal value) => Db.Add(new KpiBalanceSnapshot
        {
            Id = Guid.NewGuid(),
            KpiDefinitionId = kpi.Id,
            EmployeeId = employee.Id,
            BusinessDate = date,
            BalanceValue = value,
            SourceReference = "test",
            Revision = 1,
        });

        public void Batch(DateOnly through, Department unit) => data.Batch(ImportFileType.Transaction, through, unit.Id);

        public EvaluationProfile Profile(string code, int version)
        {
            var profile = new EvaluationProfile
            {
                Id = Guid.NewGuid(),
                Code = code,
                Name = code,
                Version = version,
                JobPositionId = manager.Id,
                Status = EvaluationProfileStatus.Active,
                ApprovedAt = Now,
                EffectiveFrom = new(2026, 1, 1),
            };
            root = new EvaluationProfileItem { Id = Guid.NewGuid(), EvaluationProfileId = profile.Id, Name = "Kinh doanh", WeightPercent = 100m };
            Db.AddRange(profile, root);
            return profile;
        }

        private EvaluationProfileItem? root;

        public void Weight(EvaluationProfile profile, KpiDefinition kpi, decimal weight) => Db.Add(new EvaluationProfileItem
        {
            Id = Guid.NewGuid(),
            EvaluationProfileId = profile.Id,
            ParentItemId = root!.Id,
            KpiDefinitionId = kpi.Id,
            WeightPercent = weight,
        });

        public void File(Employee employee, int matched, int notMatched, int open)
        {
            var batch = new ImportBatch { Id = Guid.NewGuid(), FileType = ImportFileType.Transaction, FileName = $"{employee.EmployeeCode}.xlsx", ImportedAt = Now };
            Db.Add(batch);
            var work = data.Work($"W-{employee.EmployeeCode}", null, employee: employee);
            for (var i = 0; i < matched + notMatched + open; i++)
            {
                var code = $"{employee.EmployeeCode}-{i}";
                Db.Add(new ImportedTransaction { Id = Guid.NewGuid(), ImportBatchId = batch.Id, EmployeeId = employee.Id, TransactionCode = code, ProductCode = "X" });
                if (i < matched + notMatched)
                {
                    Db.Add(new WorkTransaction
                    {
                        Id = Guid.NewGuid(),
                        WorkId = work.Id,
                        TransactionCode = code,
                        Status = i < matched ? WorkTransactionStatus.Matched : WorkTransactionStatus.NotMatched,
                    });
                }
            }
        }

        public void Dispose() => data.Dispose();

        private Department Department(string code, DepartmentLevelType level, Guid? parentId)
        {
            var department = new Department { Id = Guid.NewGuid(), Code = code, Name = code, LevelType = level, ParentDepartmentId = parentId };
            Db.Add(department);
            return department;
        }

        private Employee Person(string code, Department department, JobPosition position)
        {
            var employee = new Employee
            {
                Id = Guid.NewGuid(),
                EmployeeCode = code,
                FullName = code,
                Email = $"{code}@example.test",
                JobPositionId = position.Id,
                DepartmentId = department.Id,
                Status = EmployeeStatus.Active,
            };
            Db.AddRange(employee, new EmployeeDepartmentHistory { Id = Guid.NewGuid(), EmployeeId = employee.Id, DepartmentId = department.Id, EffectiveFrom = new(2026, 1, 1) });
            return employee;
        }

        private Account Account(Employee employee, string scope)
        {
            var account = data.AddAccount(employee);
            scopes[account.Id] = scope;
            return account;
        }
    }

    private sealed class FixedTime : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => new(2026, 12, 16, 3, 0, 0, TimeSpan.Zero);
    }

    private sealed class Permissions(string scope) : IPermissionService
    {
        public Task<UserPermissionsResponseDto?> GetUserPermissionsAsync(Guid id, CancellationToken cancellationToken) =>
            Task.FromResult<UserPermissionsResponseDto?>(null);

        public Task<IReadOnlyList<UserPermissionDto>> GetEffectivePermissionsAsync(Guid id, CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<UserPermissionDto>>([new UserPermissionDto("evaluation", "read", scope)]);

        public Task<bool> HasPermissionAsync(Guid id, string resource, string action, string requiredScope, CancellationToken cancellationToken) =>
            Task.FromResult(false);

        public Task InvalidateUserPermissionsAsync(Guid id, CancellationToken cancellationToken) => Task.CompletedTask;

        public Task InvalidateRolePermissionsAsync(Guid roleId, CancellationToken cancellationToken) => Task.CompletedTask;
    }
}
