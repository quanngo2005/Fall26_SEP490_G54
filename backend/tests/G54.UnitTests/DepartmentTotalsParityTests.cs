using G54.BLL.Common.Constants;
using G54.BLL.Dtos.Permission;
using G54.BLL.Services;
using G54.DAL;
using G54.DAL.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace G54.UnitTests;

/// <summary>
/// Characterization tests for REFACTOR_KPI_6_PHASES.md step 1.5: the two near-duplicate KPI readers,
/// <see cref="DepartmentService"/>'s private <c>LoadKpiRowsAsync</c> and <see cref="EvaluationService"/>'s
/// private <c>LoadDashboardKpiRowsAsync</c>, on the same seeded data, through their public paths
/// (<c>GetOverviewAsync</c> and <c>GetDepartmentEvaluationDashboardAsync</c>). These must keep passing unchanged
/// after step 4.1 merges the shared part. Reuses <see cref="KpiCalcHistoricalAttributionTests.Scenario"/> rather
/// than a new fixture.
/// </summary>
public sealed class DepartmentTotalsParityTests
{
    [Fact]
    public async Task SumKpiOverTwoEmployees_MatchesBetweenPaths()
    {
        using var data = NewScenario(KpiAggregationType.Sum);
        var second = AddEmployee(data, "RM2");
        var secondTarget = data.Target(data.Quarter, employee: second, value: 50m);
        data.Record(data.EmployeeTarget, new DateOnly(2026, 6, 15), 30m);
        data.Record(secondTarget, new DateOnly(2026, 6, 20), 50m);
        await data.Db.SaveChangesAsync();

        // Department-level target (seeded in Scenario's constructor) is 100; actual = 30 + 50 = 80 (by hand).
        var overview = await SingleKpiAsync(data);
        var dashboard = await SingleDashboardKpiAsync(data);

        Assert.Equal(100m, overview.TargetValue);
        Assert.Equal(80m, overview.ActualValue);
        Assert.Equal(80m, overview.AchievementPercent); // 80/100*100
        Assert.Equal(overview.TargetValue, dashboard.TargetValue);
        Assert.Equal(overview.ActualValue, dashboard.ActualValue);
        Assert.Equal(overview.AchievementPercent, dashboard.AchievementPercent);
    }

    [Fact]
    public async Task RatioKpiOverTwoRows_MatchesBetweenPaths()
    {
        using var data = NewScenario(KpiAggregationType.Ratio);
        data.Kpi.Unit = "%"; // RATIO rows are multiplied by 100 only when the unit is "%" (KpiActualCalculator.Aggregate)
        data.Record(data.EmployeeTarget, new DateOnly(2026, 6, 10), 30m, denominator: 50m);
        data.Record(data.EmployeeTarget, new DateOnly(2026, 6, 11), 20m, denominator: 50m);
        await data.Db.SaveChangesAsync();

        // sum = 50, denominator = 100, ratio = 0.5 -> *100 = 50%. Target = 100 (HigherBetter) -> achievement 50%.
        var overview = await SingleKpiAsync(data);
        var dashboard = await SingleDashboardKpiAsync(data);

        Assert.Equal(50m, overview.ActualValue);
        Assert.Equal(50m, overview.AchievementPercent);
        Assert.Equal(overview.ActualValue, dashboard.ActualValue);
        Assert.Equal(overview.AchievementPercent, dashboard.AchievementPercent);
    }

    [Fact]
    public async Task TargetWithoutAnyActual_IsNullNotZero_OnBothPaths()
    {
        using var data = NewScenario(KpiAggregationType.Sum);
        await data.Db.SaveChangesAsync(); // department target exists (seeded), no ActualProgress recorded at all

        var overview = await SingleKpiAsync(data);
        var dashboard = await SingleDashboardKpiAsync(data);

        Assert.Equal(100m, overview.TargetValue);
        Assert.Null(overview.ActualValue);
        Assert.Null(overview.AchievementPercent);
        Assert.Null(dashboard.ActualValue);
        Assert.Null(dashboard.AchievementPercent);
    }

    [Fact]
    public async Task LowerIsBetterKpi_SharesTheSameAchievementFormulaOnBothPaths()
    {
        using var data = NewScenario(KpiAggregationType.Sum);
        data.Kpi.Direction = KpiDirection.LowerBetter;
        data.Record(data.EmployeeTarget, new DateOnly(2026, 6, 10), 40m); // actual(40) <= target(100): capped at 100%
        await data.Db.SaveChangesAsync();

        var overview = await SingleKpiAsync(data);
        var dashboard = await SingleDashboardKpiAsync(data);

        Assert.Equal(100m, overview.AchievementPercent); // DepartmentService.Achievement, called by both readers
        Assert.Equal(overview.AchievementPercent, dashboard.AchievementPercent);
    }

    [Fact]
    public async Task BalanceKpi_SameClosingDateRule_MatchesBetweenPaths()
    {
        using var data = NewScenario(KpiAggregationType.Balance);
        // FixedTime below is 2026-09-30 09:00 UTC -> business today 2026-09-30 (UTC+7) -> closing date 2026-09-29
        // (period end Dec 31 is in the future, so ClosingDate = businessToday - 1, KpiBalanceSnapshotReader.ClosingDate).
        data.Db.KpiBalanceSnapshots.Add(new KpiBalanceSnapshot
        {
            Id = Guid.NewGuid(),
            EmployeeId = data.Employee.Id,
            KpiDefinitionId = data.Kpi.Id,
            BusinessDate = new DateOnly(2026, 9, 29),
            BalanceValue = 120m,
            Revision = 1,
            SourceReference = "test",
        });
        await data.Db.SaveChangesAsync();

        // Target = 100 (seeded), balance actual = 120, HigherBetter, no MaxAchievementPercent -> 120%.
        var overview = await SingleKpiAsync(data);
        var dashboard = await SingleDashboardKpiAsync(data);

        Assert.Equal(120m, overview.ActualValue);
        Assert.Equal(120m, overview.AchievementPercent);
        Assert.Equal("COMPLETE", overview.BalanceStatus);
        Assert.Equal(overview.ActualValue, dashboard.ActualValue);
        Assert.Equal(overview.AchievementPercent, dashboard.AchievementPercent);
        Assert.Equal(overview.BalanceStatus, dashboard.BalanceStatus);
    }

    [Fact]
    public async Task MonthWithoutItsOwnTarget_DepartmentServiceFallsBackToQuarter_DashboardDoesNot()
    {
        // Documents the one deliberate divergence 4.1 must NOT merge away (plan: "khác nhau về thiếu dữ liệu").
        using var data = NewScenario(KpiAggregationType.Sum);
        var month = data.Period("2026-06", G54.DAL.Entities.PeriodType.Month, new DateOnly(2026, 6, 1), new DateOnly(2026, 6, 30));
        month.ParentPeriodId = data.Quarter.Id; // data.Quarter is a Year period holding the only department target
        data.Record(data.EmployeeTarget, new DateOnly(2026, 6, 15), 30m); // falls inside June, no June-period target exists
        await data.Db.SaveChangesAsync();

        var overviewService = new DepartmentService(
            data.Db, new FakePermissionService(null, new UserPermissionDto("organization", "read", PermissionScopes.All, "ORGANIZATION_READ")),
            new FixedBusinessTime(), Options.Create(new G54.BLL.Common.SystemParametersOptions()));
        var overview = await overviewService.GetOverviewAsync(data.SourceManager.Id, data.SourceId, month.Id);

        // CURRENT behavior (DepartmentService.LoadKpiRowsAsync): prorates the year target by day-ratio (30/365) and keeps the actual.
        var overviewKpi = Assert.Single(overview.Performance.Kpis);
        Assert.Equal(Math.Round(100m * 30m / 365m, 2, MidpointRounding.AwayFromZero), overviewKpi.TargetValue);
        Assert.Equal(30m, overviewKpi.ActualValue);

        var dashboardService = data.Evaluation(PermissionScopes.Dept);
        var dashboard = await dashboardService.GetDepartmentEvaluationDashboardAsync(month.Id, null, data.SourceManager.Id);

        // CURRENT behavior (EvaluationService.Dashboard.LoadDashboardKpiRowsAsync): no quarter/year fallback -> the
        // KPI row is dropped entirely for this month (it returns [] when there is no resolved target at all).
        Assert.Empty(dashboard.Performance.KpiGroups.SelectMany(g => g.Kpis));
    }

    [Fact]
    public async Task EmployeeOnlyTarget_DashboardAggregatesIt_OverviewHasNoRow()
    {
        // Difference 1 of the review: with no department-level target at all, DepartmentService.LoadKpiRowsAsync
        // (department-level assignments only) finds nothing, while EvaluationService.Dashboard.LoadDashboardKpiRowsAsync
        // falls back to aggregating the in-subtree employees' own targets (Sum here, since the KPI is SUM).
        using var data = NewScenario(KpiAggregationType.Sum);
        RemoveDepartmentLevelTarget(data);
        var second = AddEmployee(data, "RM2");
        var secondTarget = data.Target(data.Quarter, employee: second, value: 60m);
        data.Record(data.EmployeeTarget, new DateOnly(2026, 6, 15), 30m);
        data.Record(secondTarget, new DateOnly(2026, 6, 20), 50m);
        await data.Db.SaveChangesAsync();

        var service = new DepartmentService(
            data.Db, new FakePermissionService(null, new UserPermissionDto("organization", "read", PermissionScopes.All, "ORGANIZATION_READ")),
            new FixedBusinessTime(), Options.Create(new G54.BLL.Common.SystemParametersOptions()));
        var overview = await service.GetOverviewAsync(data.SourceManager.Id, data.SourceId, data.Quarter.Id);
        Assert.Empty(overview.Performance.Kpis); // no department-level target -> DepartmentService never looks at the employees' own

        // Dashboard: no dept-level target for this KPI -> add up the two employees' own targets: 100 + 60 = 160.
        var dashboardKpi = await SingleDashboardKpiAsync(data);
        Assert.Equal(160m, dashboardKpi.TargetValue);
        Assert.Equal(80m, dashboardKpi.ActualValue); // 30 + 50
        Assert.Equal(50m, dashboardKpi.AchievementPercent); // 80/160*100
    }

    [Fact]
    public async Task EmployeeOnlyTarget_BalanceKpi_DashboardAggregatesIt_OverviewHasNoRow()
    {
        // Same difference 1, for a BALANCE KPI: the Balance actual reader itself is identical between the two
        // services (difference 5 of the review); only whether a row exists at all differs here.
        using var data = NewScenario(KpiAggregationType.Balance);
        RemoveDepartmentLevelTarget(data);
        data.Db.KpiBalanceSnapshots.Add(new KpiBalanceSnapshot
        {
            Id = Guid.NewGuid(),
            EmployeeId = data.Employee.Id,
            KpiDefinitionId = data.Kpi.Id,
            BusinessDate = new DateOnly(2026, 9, 29),
            BalanceValue = 120m,
            Revision = 1,
            SourceReference = "test",
        });
        await data.Db.SaveChangesAsync();

        var service = new DepartmentService(
            data.Db, new FakePermissionService(null, new UserPermissionDto("organization", "read", PermissionScopes.All, "ORGANIZATION_READ")),
            new FixedBusinessTime(), Options.Create(new G54.BLL.Common.SystemParametersOptions()));
        var overview = await service.GetOverviewAsync(data.SourceManager.Id, data.SourceId, data.Quarter.Id);
        Assert.Empty(overview.Performance.Kpis); // no department-level target -> DepartmentService finds no row for this KPI

        // Dashboard: no dept-level target -> falls back to the employee's own target (100).
        var dashboardKpi = await SingleDashboardKpiAsync(data);
        Assert.Equal(100m, dashboardKpi.TargetValue);
        Assert.Equal(120m, dashboardKpi.ActualValue);
        Assert.Equal(120m, dashboardKpi.AchievementPercent);
        Assert.Equal("COMPLETE", dashboardKpi.BalanceStatus);
    }

    // ----- helpers ------------------------------------------------------------------------------------------

    private static KpiCalcHistoricalAttributionTests.Scenario NewScenario(KpiAggregationType type)
    {
        var scenario = new KpiCalcHistoricalAttributionTests.Scenario(
            new AppDbContext(new DbContextOptionsBuilder<AppDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options), type);
        DowngradeTestData.Seed(scenario.Db); // GetDepartmentEvaluationDashboardAsync requires ranking_tier_threshold + downgrade
        return scenario;
    }

    /// <summary>Removes the department-level TargetAssignment that Scenario's constructor seeds for <c>SourceId</c>,
    /// so only employee-level targets remain (difference 1 of the review).</summary>
    private static void RemoveDepartmentLevelTarget(KpiCalcHistoricalAttributionTests.Scenario data)
    {
        var deptLevel = data.Db.TargetAssignments.Local
            .Single(t => t.DepartmentId == data.SourceId && t.EvaluationPeriodId == data.Quarter.Id);
        data.Db.TargetAssignments.Remove(deptLevel);
    }

    /// <summary>A second employee in the same department as <see cref="KpiCalcHistoricalAttributionTests.Scenario.Employee"/>,
    /// present from the same date so both readers attribute their rows to the same subtree.</summary>
    private static Employee AddEmployee(KpiCalcHistoricalAttributionTests.Scenario data, string code)
    {
        var position = data.Db.JobPositions.Local.First();
        var employee = new Employee
        {
            Id = Guid.NewGuid(),
            EmployeeCode = code,
            FullName = code,
            Email = $"{code}@test.example",
            DepartmentId = data.SourceId,
            JobPositionId = position.Id,
            Status = EmployeeStatus.Active,
        };
        data.Db.Employees.Add(employee);
        data.Db.EmployeeDepartmentHistories.Add(new EmployeeDepartmentHistory
        {
            Id = Guid.NewGuid(),
            EmployeeId = employee.Id,
            DepartmentId = data.SourceId,
            EffectiveFrom = new DateOnly(2026, 4, 1),
        });
        return employee;
    }

    private static async Task<G54.BLL.Dtos.Department.DepartmentKpiPerformanceDto> SingleKpiAsync(KpiCalcHistoricalAttributionTests.Scenario data)
    {
        var service = new DepartmentService(
            data.Db, new FakePermissionService(null, new UserPermissionDto("organization", "read", PermissionScopes.All, "ORGANIZATION_READ")),
            new FixedBusinessTime(), Options.Create(new G54.BLL.Common.SystemParametersOptions()));
        var overview = await service.GetOverviewAsync(data.SourceManager.Id, data.SourceId, data.Quarter.Id);
        return Assert.Single(overview.Performance.Kpis);
    }

    private static async Task<G54.BLL.Dtos.Evaluation.DepartmentEvaluationGroupKpiDto> SingleDashboardKpiAsync(KpiCalcHistoricalAttributionTests.Scenario data)
    {
        var dashboard = await data.Evaluation(PermissionScopes.Dept)
            .GetDepartmentEvaluationDashboardAsync(data.Quarter.Id, null, data.SourceManager.Id);
        return Assert.Single(dashboard.Performance.KpiGroups.SelectMany(g => g.Kpis));
    }

    private sealed class FixedBusinessTime : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => new(2026, 9, 30, 9, 0, 0, TimeSpan.Zero);
    }
}
