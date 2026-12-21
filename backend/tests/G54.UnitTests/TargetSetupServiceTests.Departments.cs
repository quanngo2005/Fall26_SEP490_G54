using G54.BLL.Common.Constants;
using G54.BLL.Common.Exceptions;
using G54.BLL.Dtos.TargetAllocation;
using G54.DAL.Entities;
using Microsoft.EntityFrameworkCore;

namespace G54.UnitTests;

/// <summary>Giving the KPIs of a DRAFT year to departments, and the KPI dictionary of the import template.</summary>
public sealed partial class TargetSetupServiceTests
{
    [Fact]
    public async Task UpdateYearPlanDepartments_GivesTheKpiToThePickedDepartmentOnly()
    {
        var f = await CreateAsync();
        var year = await AddYearAsync(f, 2028);
        var (deptA, deptB) = await AddStaffedDepartmentsAsync(f, f.NonRatioKpiId);
        await f.Service.CreateYearPlanAsync(new CreateYearPlanRequest(f.BranchId, year, [f.NonRatioKpiId]), f.UserId, CancellationToken.None);
        var pair = new YearPlanDepartmentKpiInput(f.NonRatioKpiId, deptA);

        await f.Service.UpdateYearPlanDepartmentsAsync(new UpdateYearPlanDepartmentsRequest(f.BranchId, year, [pair], null), f.UserId, CancellationToken.None);
        var plan = await f.Service.UpdateYearPlanDepartmentsAsync(new UpdateYearPlanDepartmentsRequest(f.BranchId, year, [pair], null), f.UserId, CancellationToken.None);

        var departments = Assert.Single(plan.Kpis).Departments;
        var given = departments.Single(d => d.DepartmentId == deptA);
        Assert.NotNull(given.DeptYearId);
        Assert.Null(given.Year.Value);
        Assert.Null(departments.Single(d => d.DepartmentId == deptB).DeptYearId);
        Assert.Single(await f.Db.TargetAssignments.Where(t => t.DepartmentId == deptA && t.EvaluationPeriod.Code == "2028").ToListAsync());
    }

    [Fact]
    public async Task UpdateYearPlanDepartments_Remove_DeletesTheNumberAndItsQuarters()
    {
        var f = await CreateAsync();
        var year = await AddYearAsync(f, 2028);
        var (deptA, _) = await AddStaffedDepartmentsAsync(f, f.NonRatioKpiId);
        await f.Service.CreateYearPlanAsync(new CreateYearPlanRequest(f.BranchId, year, [f.NonRatioKpiId]), f.UserId, CancellationToken.None);
        await f.Service.SaveYearPlanCellsAsync(new SaveYearPlanCellsRequest(f.BranchId, year,
            [new YearPlanCellInput(f.NonRatioKpiId, null, 400m, null), new YearPlanCellInput(f.NonRatioKpiId, deptA, 400m, null)]), f.UserId, CancellationToken.None);
        await f.Service.SaveYearPlanQuartersAsync(new SaveYearPlanQuartersRequest(f.BranchId, year,
            [new YearPlanQuarterInput(f.NonRatioKpiId, deptA, [100m, 100m, 100m, 100m], null)]), f.UserId, CancellationToken.None);

        await f.Service.UpdateYearPlanDepartmentsAsync(new UpdateYearPlanDepartmentsRequest(
            f.BranchId, year, null, [new YearPlanDepartmentKpiInput(f.NonRatioKpiId, deptA)]), f.UserId, CancellationToken.None);

        Assert.Empty(await f.Db.TargetAssignments.Where(t => t.DepartmentId == deptA && t.EvaluationPeriod.StartDate.Year == year).ToListAsync());
    }

    [Fact]
    public async Task UpdateYearPlanDepartments_DepartmentWithoutStaffOrOutsideTheBranch_Throws422()
    {
        var f = await CreateAsync();
        var year = await AddYearAsync(f, 2028);
        await AddStaffedDepartmentsAsync(f, f.NonRatioKpiId);
        var idle = await AddDepartmentAsync(f, "DEPT-IDLE");
        await f.Service.CreateYearPlanAsync(new CreateYearPlanRequest(f.BranchId, year, [f.NonRatioKpiId]), f.UserId, CancellationToken.None);

        async Task<string?> CodeFor(Guid department) => (await Assert.ThrowsAsync<BusinessRuleException>(() => f.Service.UpdateYearPlanDepartmentsAsync(
            new UpdateYearPlanDepartmentsRequest(f.BranchId, year, [new YearPlanDepartmentKpiInput(f.NonRatioKpiId, department)], null),
            f.UserId, CancellationToken.None))).ErrorCode;

        Assert.Equal(ErrorCodes.TargetDepartmentNotEligible, await CodeFor(idle));
        Assert.Equal(ErrorCodes.TargetDepartmentNotInBranch, await CodeFor(Guid.NewGuid()));
    }

    [Fact]
    public async Task UpdateYearPlanDepartments_KpiOutsideThePlan_Throws404_AndPublishedKpi_Throws409()
    {
        var f = await CreateAsync();
        var year = await AddYearAsync(f, 2028);
        var (deptA, _) = await AddStaffedDepartmentsAsync(f, f.NonRatioKpiId);
        await f.Service.CreateYearPlanAsync(new CreateYearPlanRequest(f.BranchId, year, [f.NonRatioKpiId]), f.UserId, CancellationToken.None);
        Task Give(Guid kpi) => f.Service.UpdateYearPlanDepartmentsAsync(
            new UpdateYearPlanDepartmentsRequest(f.BranchId, year, [new YearPlanDepartmentKpiInput(kpi, deptA)], null), f.UserId, CancellationToken.None);

        await Assert.ThrowsAsync<NotFoundException>(() => Give(f.RatioKpiId));
        var row = await f.Db.TargetAssignments.SingleAsync(t => t.EvaluationPeriod.Code == "2028");
        row.Status = TargetAssignmentStatus.Active;
        await f.Db.SaveChangesAsync();
        await Assert.ThrowsAsync<ConflictException>(() => Give(f.NonRatioKpiId));
    }

    [Fact]
    public async Task GetSetup_KpiGivenToNoDepartment_OrToOneWithoutANumber_BlocksPublishing()
    {
        var f = await CreateAsync();
        var year = await AddYearAsync(f, 2028);
        var avgKpi = await AddKpiAsync(f, "KPI_CSAT", KpiAggregationType.Avg);
        var (deptA, deptB) = await AddStaffedDepartmentsAsync(f, avgKpi);
        await f.Service.CreateYearPlanAsync(new CreateYearPlanRequest(f.BranchId, year, [avgKpi]), f.UserId, CancellationToken.None);
        Task Cell(Guid? dept, decimal value) => f.Service.SaveYearPlanCellsAsync(
            new SaveYearPlanCellsRequest(f.BranchId, year, [new YearPlanCellInput(avgKpi, dept, value, null)]), f.UserId, CancellationToken.None);
        async Task<bool> CanPublish() => (await f.Service.GetSetupAsync(f.BranchId, year, f.UserId, CancellationToken.None)).CanPublish;

        await Cell(null, 4.5m);
        Assert.False(await CanPublish()); // no department has it

        await Cell(deptA, 4.6m);
        Assert.True(await CanPublish());

        await f.Service.UpdateYearPlanDepartmentsAsync(new UpdateYearPlanDepartmentsRequest(
            f.BranchId, year, [new YearPlanDepartmentKpiInput(avgKpi, deptB)], null), f.UserId, CancellationToken.None);
        Assert.False(await CanPublish()); // the second department has no number yet
    }

    [Fact]
    public async Task GetKpiDictionary_ListsEveryKpiInUseWithTheYearsBefore()
    {
        var f = await CreateAsync();
        var retired = await AddKpiAsync(f, "KPI_RETIRED", KpiAggregationType.Sum);
        (await f.Db.KpiDefinitions.SingleAsync(k => k.Id == retired)).Status = KpiStatus.Inactive;
        await f.Db.SaveChangesAsync();
        var target = await f.Db.TargetAssignments.AsNoTracking().FirstAsync(t => t.DepartmentId == f.BranchId && t.ParentAssignmentId == null && t.KpiDefinitionId == f.NonRatioKpiId);

        var dictionary = await f.Service.GetKpiDictionaryAsync(f.BranchId, f.Year + 1, f.UserId, CancellationToken.None);

        Assert.False(dictionary.Kpis.Single(k => k.Code == "KPI_RETIRED").IsActive);
        var code = (await f.Db.KpiDefinitions.SingleAsync(k => k.Id == f.NonRatioKpiId)).Code;
        var kpi = dictionary.Kpis.Single(k => k.Code == code);
        Assert.Equal([f.Year - 1, f.Year], kpi.History.Select(h => h.Year));
        Assert.Equal(target.TargetValue, kpi.History[1].Target);
        Assert.Null(kpi.Target);
    }

    [Fact]
    public async Task GetKpiDictionary_AchievedNumbersCountWhatTheDepartmentsDid_AndABalanceKpiTakesItsLatestMonth()
    {
        var f = await CreateAsync();
        await AddYearAsync(f, 2024);
        var balance = await AddKpiAsync(f, "KPI_BALANCE", KpiAggregationType.NoAggregation);
        var (deptA, _) = await AddStaffedDepartmentsAsync(f, f.NonRatioKpiId);
        var sum = await AddYearRowAsync(f, 2024, f.NonRatioKpiId, f.BranchId, null, 100m, TargetAssignmentStatus.Active);
        var ofDepartment = await AddYearRowAsync(f, 2024, f.NonRatioKpiId, deptA, sum, 100m, TargetAssignmentStatus.Active);
        var ofBranch = await AddYearRowAsync(f, 2024, balance, f.BranchId, null, 500m, TargetAssignmentStatus.Active);
        AddActual(f, ofDepartment, 2, 30m);
        AddActual(f, ofDepartment, 8, 40m);
        AddActual(f, ofBranch, 3, 400m);
        AddActual(f, ofBranch, 11, 480m);
        await f.Db.SaveChangesAsync();

        var dictionary = await f.Service.GetKpiDictionaryAsync(f.BranchId, 2025, f.UserId, CancellationToken.None);

        var code = (await f.Db.KpiDefinitions.SingleAsync(k => k.Id == f.NonRatioKpiId)).Code;
        Assert.Equal(70m, dictionary.Kpis.Single(k => k.Code == code).History[1].Actual);
        Assert.Equal(480m, dictionary.Kpis.Single(k => k.Code == "KPI_BALANCE").History[1].Actual);
    }
}
