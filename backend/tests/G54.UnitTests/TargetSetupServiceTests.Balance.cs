using G54.BLL.Common;
using G54.BLL.Common.Exceptions;
using G54.BLL.Dtos.TargetAllocation;
using G54.DAL.Entities;
using Microsoft.EntityFrameworkCore;

namespace G54.UnitTests;

/// <summary>A balance (outstanding loans): the departments add up to the branch, the year is its last quarter.</summary>
public sealed partial class TargetSetupServiceTests
{
    /// <summary>A DRAFT plan of a balance: branch 966, department A 566 and B 400 at the end of the year.</summary>
    private static async Task<(int Year, Guid DeptA, Guid DeptB)> BalancePlanAsync(Fixture f, int year = 2029)
    {
        var kpi = await f.Db.KpiDefinitions.SingleAsync(k => k.Id == f.NonRatioKpiId);
        kpi.AggregationType = KpiAggregationType.Balance;
        kpi.Direction = KpiDirection.HigherBetter;
        await AddYearWithMonthsAsync(f, year);
        var (deptA, deptB) = await AddStaffedDepartmentsAsync(f, f.NonRatioKpiId);
        await f.Service.CreateYearPlanAsync(new CreateYearPlanRequest(f.BranchId, year, [f.NonRatioKpiId]), f.UserId, CancellationToken.None);
        await SaveYearsAsync(f, year, (null, 966m), (deptA, 566m), (deptB, 400m));
        return (year, deptA, deptB);
    }

    private static Task<YearPlanDto> SaveYearsAsync(Fixture f, int year, params (Guid? Dept, decimal? Value)[] cells) =>
        f.Service.SaveYearPlanCellsAsync(new SaveYearPlanCellsRequest(
            f.BranchId, year, [.. cells.Select(c => new YearPlanCellInput(f.NonRatioKpiId, c.Dept, c.Value, null))]), f.UserId, CancellationToken.None);

    private static Task<YearPlanDto> SaveQuartersAsync(Fixture f, int year, params (Guid Dept, decimal?[] Quarters)[] rows) =>
        f.Service.SaveYearPlanQuartersAsync(new SaveYearPlanQuartersRequest(
            f.BranchId, year, [.. rows.Select(r => new YearPlanQuarterInput(f.NonRatioKpiId, r.Dept, r.Quarters, null))]), f.UserId, CancellationToken.None);

    private static decimal?[] QuartersOf(YearPlanDto plan, Guid? dept) =>
        [.. (dept is { } id ? plan.Kpis.Single().Departments.Single(d => d.DepartmentId == id).Quarters : plan.Kpis.Single().Quarters).Select(q => q.Value)];

    [Theory]
    [InlineData(840, 858, new[] { 846, 852, 858 })]
    [InlineData(100, 90, new[] { 97, 93, 90 })]
    public void KpiSplit_TheMonthsOfABalance_AreALineToItsQuarter(int opening, int closing, int[] path) =>
        Assert.Equal(path.Select(v => (decimal)v), KpiSplit.MonthPath(opening, closing));

    [Fact]
    public async Task Balance_TheLastQuarterFollowsTheYear_UntilAnotherNumberIsTyped()
    {
        var f = await CreateAsync();
        var (year, deptA, deptB) = await BalancePlanAsync(f);

        var plan = await f.Service.GetYearPlanAsync(f.BranchId, year, f.UserId, CancellationToken.None);
        Assert.Equal([null, null, null, 566m], QuartersOf(plan, deptA));
        Assert.Equal([null, null, null, 966m], QuartersOf(plan, null));

        // a new year number takes the last quarter along
        plan = await SaveYearsAsync(f, year, (deptA, 570m));
        Assert.Equal((570m, 970m), (QuartersOf(plan, deptA)[3], QuartersOf(plan, null)[3]));

        // another number typed in the last quarter stays, and the year too: the plan is not ready
        plan = await SaveQuartersAsync(f, year, (deptA, [500m, 520m, 540m, 560m]), (deptB, [360m, 370m, 385m, 400m]));
        Assert.Equal([860m, 890m, 925m, 960m], QuartersOf(plan, null));
        plan = await SaveYearsAsync(f, year, (deptA, 566m));
        Assert.Equal(560m, QuartersOf(plan, deptA)[3]);
        Assert.False((await f.Service.GetSetupAsync(f.BranchId, year, f.UserId, CancellationToken.None)).CanPublish);
        await SaveQuartersAsync(f, year, (deptA, [500m, 520m, 540m, 566m]));
        Assert.True((await f.Service.GetSetupAsync(f.BranchId, year, f.UserId, CancellationToken.None)).CanPublish);

        // the departments have to add up to the branch
        await SaveYearsAsync(f, year, (null, 1000m));
        Assert.False((await f.Service.GetSetupAsync(f.BranchId, year, f.UserId, CancellationToken.None)).CanPublish);
    }

    [Fact]
    public async Task Balance_TheMonthsEndOnTheQuarter_AndPublishingDrawsTheMissingOnes()
    {
        var f = await CreateAsync();
        var (year, deptA, deptB) = await BalancePlanAsync(f);
        await SaveQuartersAsync(f, year, (deptA, [506m, 526m, 546m, 566m]), (deptB, [370m, 379m, 391m, 400m]));
        Task<YearPlanDto> Months(decimal? a, decimal? b, decimal? c) => f.Service.SaveYearPlanMonthsAsync(
            new SaveYearPlanMonthsRequest(f.BranchId, year, [new YearPlanMonthInput(f.NonRatioKpiId, deptA, 2, [a, b, c])]), f.UserId, CancellationToken.None);

        Assert.Contains("tháng cuối", (await Assert.ThrowsAsync<ValidationException>(() => Months(510m, 520m, 525m))).Message, StringComparison.Ordinal);
        await Months(510m, 520m, 526m);
        await f.Service.PublishAsync(
            (await f.Service.GetYearPlanAsync(f.BranchId, year, f.UserId, CancellationToken.None)).Kpis.Single().BranchYearId, f.UserId, CancellationToken.None);

        var plan = (await f.Service.GetYearPlanAsync(f.BranchId, year, f.UserId, CancellationToken.None)).Kpis.Single();
        Assert.Equal([876m, 905m, 937m, 966m], plan.Quarters.Select(q => q.Value));
        // no balance is known at the end of last year: the first quarter is flat
        Assert.Equal([506m, 506m, 506m, 510m, 520m, 526m, 533m, 539m, 546m, 553m, 559m, 566m],
            plan.Departments.Single(d => d.DepartmentId == deptA).Months.Select(m => m.Value));
        Assert.Equal([876m, 876m, 876m, 883m, 896m, 905m, 916m, 926m, 937m, 947m, 956m, 966m], plan.Months.Select(m => m.Value));
    }

    [Fact]
    public async Task Balance_AVersionRaisesTheLastQuarter_TheYearAndTheEmployeesFollow()
    {
        var f = await CreateAsync();
        var (year, deptA, deptB) = await BalancePlanAsync(f);
        await SaveQuartersAsync(f, year, (deptA, [506m, 526m, 546m, 566m]), (deptB, [370m, 379m, 391m, 400m]));
        var service = WithDrafts(f);
        await service.PublishAsync((await service.GetYearPlanAsync(f.BranchId, year, f.UserId, CancellationToken.None)).Kpis.Single().BranchYearId, f.UserId, CancellationToken.None);
        var first = await BalanceEmployeeAsync(f, deptA, [300m, 310m, 320m, 326m]);
        var second = await BalanceEmployeeAsync(f, deptA, [206m, 216m, 226m, 240m], await NewEmployeeAsync(f, deptA));
        var versions = Versions(f);
        var draft = await versions.CreateAsync(new CreateTargetPlanVersionRequest(f.BranchId, year, "Tăng dư nợ"), f.UserId, CancellationToken.None);
        Task<TargetPlanVersionDetailDto> Type(string period, int index, decimal value) => versions.SaveCellsAsync(
            draft.Id, new SaveTargetPlanVersionCellsRequest([new TargetPlanVersionCellInput(f.NonRatioKpiId, deptA, period, index, value)]), f.UserId, CancellationToken.None);

        // the year is the last quarter, whichever is typed; the other quarters stay
        var row = (await Type("YEAR", 1, 580m)).Kpis.Single();
        Assert.Equal([506m, 526m, 546m, 580m, 580m], row.Departments.Single(d => d.DepartmentId == deptA).Quarters.Append(row.Departments.Single(d => d.DepartmentId == deptA).Year).Select(v => v.Value));
        var typed = await Type("QUARTER", 4, 596m);
        row = typed.Kpis.Single();
        Assert.Equal((996m, 966m, 996m), (row.Branch.Year.Value, row.Branch.Year.Applied, row.Branch.Quarters[3].Value));
        Assert.Equal([563m, 579m, 596m], row.Departments.Single(d => d.DepartmentId == deptA).Months.Skip(9).Select(m => m.Value));
        Assert.Equal("BRANCH", typed.Kind);

        await versions.ApplyAsync(draft.Id, new ApplyTargetPlanVersionRequest("DOCUMENT", "Tăng 30"), f.UserId, CancellationToken.None);
        var kpi = Assert.Single((await versions.GetRevisionAsync(deptA, year, f.UserId, CancellationToken.None))!.Kpis);
        Assert.Equal([343m, 253m], kpi.Employees.OrderByDescending(e => e.Current[0]).Select(e => e.Suggested[0]));
        Assert.All(kpi.Employees, e => Assert.Null(e.Achieved[0]));
        Task<EmployeeRevisionDto> Confirm(decimal a, decimal b) => versions.ConfirmRevisionAsync(new ConfirmEmployeeRevisionRequest(deptA, draft.Id,
            [new EmployeeRevisionRowInput(f.NonRatioKpiId, first, [a]), new EmployeeRevisionRowInput(f.NonRatioKpiId, second, [b])]), f.UserId, CancellationToken.None);
        await Assert.ThrowsAsync<ValidationException>(() => Confirm(343m, 250m));
        Assert.Equal("APPLIED", (await Confirm(346m, 250m)).Status);

        f.Db.ChangeTracker.Clear();
        async Task<List<decimal>> Rows(Guid employee) => await f.Db.TargetAssignments
            .Where(t => t.EmployeeId == employee && t.KpiDefinitionId == f.NonRatioKpiId)
            .OrderBy(t => t.SplitDimension == TargetSplitDimension.Org ? 1 : 0).ThenBy(t => t.EvaluationPeriod.StartDate).Select(t => t.TargetValue).ToListAsync();
        Assert.Equal([300m, 310m, 320m, 346m, 346m], await Rows(first));
        Assert.Equal([206m, 216m, 226m, 250m, 250m], await Rows(second));
    }

    /// <summary>The ACTIVE rows of an employee holding a balance: the year is the last quarter.</summary>
    private static async Task<Guid> BalanceEmployeeAsync(Fixture f, Guid departmentId, decimal[] quarters, Guid? employeeId = null)
    {
        var employee = await EmployeeTargetAsync(f, departmentId, quarters, employeeId);
        (await f.Db.TargetAssignments.SingleAsync(t => t.EmployeeId == employee && t.SplitDimension == TargetSplitDimension.Org)).TargetValue = quarters[3];
        await f.Db.SaveChangesAsync();
        return employee;
    }
}
