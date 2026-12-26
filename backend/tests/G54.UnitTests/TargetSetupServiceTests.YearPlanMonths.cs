using G54.BLL.Common.Constants;
using G54.BLL.Common.Exceptions;
using G54.BLL.Dtos.TargetAllocation;
using G54.DAL.Entities;
using Microsoft.EntityFrameworkCore;

namespace G54.UnitTests;

/// <summary>Year plan months, progress and publishing with months and version #1 (contract "Year plan: months, …").</summary>
public sealed partial class TargetSetupServiceTests
{
    [Fact]
    public async Task SaveYearPlanMonths_DepartmentMonths_BranchMonthsAreTheirTotals()
    {
        var f = await CreateAsync();
        var (year, deptA, deptB) = await PlanWithQuartersAsync(f, 2028);

        var plan = await f.Service.SaveYearPlanMonthsAsync(new SaveYearPlanMonthsRequest(f.BranchId, year,
        [
            new YearPlanMonthInput(f.NonRatioKpiId, deptA, 4, [60m, 70m, 70m]),
            new YearPlanMonthInput(f.NonRatioKpiId, deptB, 4, [30m, 30m, 40m]),
        ]), f.UserId, CancellationToken.None);

        var kpi = Assert.Single(plan.Kpis);
        Assert.Equal([90m, 100m, 110m], kpi.Months.Skip(9).Select(m => m.Value));
        Assert.Equal([60m, 70m, 70m], kpi.Departments.Single(d => d.DepartmentId == deptA).Months.Skip(9).Select(m => m.Value));
        Assert.All(kpi.Months.Take(9), m => Assert.Null(m.Value));
        Assert.Equal(17, plan.Periods.Count);
        Assert.Equal(12, plan.Periods.Count(p => p.Type == "MONTH"));
        Assert.Equal(12, kpi.Progress!.ActualMonths.Count);
    }

    [Fact]
    public async Task SaveYearPlanMonths_YearWithoutMonthPeriods_CreatesThem()
    {
        var f = await CreateAsync();
        var year = await AddYearAsync(f, 2028);
        var (deptA, _) = await AddStaffedDepartmentsAsync(f, f.NonRatioKpiId);
        await f.Service.CreateYearPlanAsync(new CreateYearPlanRequest(f.BranchId, year, [f.NonRatioKpiId]), f.UserId, CancellationToken.None);
        await f.Service.SaveYearPlanCellsAsync(new SaveYearPlanCellsRequest(f.BranchId, year,
            [new YearPlanCellInput(f.NonRatioKpiId, null, 100m, null), new YearPlanCellInput(f.NonRatioKpiId, deptA, 100m, null)]),
            f.UserId, CancellationToken.None);
        await f.Service.SaveYearPlanQuartersAsync(new SaveYearPlanQuartersRequest(f.BranchId, year,
            [new YearPlanQuarterInput(f.NonRatioKpiId, deptA, [25m, 25m, 25m, 25m], null)]), f.UserId, CancellationToken.None);

        var plan = await f.Service.SaveYearPlanMonthsAsync(new SaveYearPlanMonthsRequest(f.BranchId, year,
            [new YearPlanMonthInput(f.NonRatioKpiId, deptA, 1, [5m, 10m, 10m])]), f.UserId, CancellationToken.None);

        Assert.Equal(12, await f.Db.EvaluationPeriods.CountAsync(p => p.PeriodType == PeriodType.Month && p.StartDate.Year == year));
        Assert.Equal([5m, 10m, 10m], Assert.Single(plan.Kpis).Months.Take(3).Select(m => m.Value));
    }

    [Fact]
    public async Task SaveYearPlanMonths_InvalidInput_IsRejected()
    {
        var f = await CreateAsync();
        var (year, deptA, _) = await PlanWithQuartersAsync(f, 2028);
        SaveYearPlanMonthsRequest Request(Guid? dept, int quarter, decimal?[] months) =>
            new(f.BranchId, year, [new YearPlanMonthInput(f.NonRatioKpiId, dept, quarter, months)]);

        await Assert.ThrowsAsync<ValidationException>(() => f.Service.SaveYearPlanMonthsAsync(Request(null, 4, [1m, 1m, 1m]), f.UserId, CancellationToken.None));
        await Assert.ThrowsAsync<ValidationException>(() => f.Service.SaveYearPlanMonthsAsync(Request(deptA, 5, [1m, 1m, 1m]), f.UserId, CancellationToken.None));
        await Assert.ThrowsAsync<ValidationException>(() => f.Service.SaveYearPlanMonthsAsync(Request(deptA, 4, [1m, -1m, 1m]), f.UserId, CancellationToken.None));
        // the 3 months must all be given and add up to the quarter (200 here); all null clears them
        var mismatch = await Assert.ThrowsAsync<ValidationException>(() => f.Service.SaveYearPlanMonthsAsync(Request(deptA, 4, [60m, 70m, 60m]), f.UserId, CancellationToken.None));
        Assert.Contains("phải bằng số quý (200)", mismatch.Message, StringComparison.Ordinal);
        await Assert.ThrowsAsync<ValidationException>(() => f.Service.SaveYearPlanMonthsAsync(Request(deptA, 4, [60m, null, 140m]), f.UserId, CancellationToken.None));
        await f.Service.SaveYearPlanMonthsAsync(Request(deptA, 4, [null, null, null]), f.UserId, CancellationToken.None);
        var noYear = await AddDepartmentAsync(f, "DEPT-C");
        var notReady = await Assert.ThrowsAsync<ConflictException>(() => f.Service.SaveYearPlanMonthsAsync(Request(noYear, 4, [1m, 1m, 1m]), f.UserId, CancellationToken.None));
        Assert.Equal(ErrorCodes.TargetQuartersNotReady, notReady.ErrorCode);

        var december = await f.Db.EvaluationPeriods.SingleAsync(p => p.Code == $"{year}-12");
        december.Status = PeriodStatus.Locked;
        await f.Db.SaveChangesAsync();
        var locked = await Assert.ThrowsAsync<ConflictException>(() => f.Service.SaveYearPlanMonthsAsync(Request(deptA, 4, [60m, 70m, 70m]), f.UserId, CancellationToken.None));
        Assert.Equal(ErrorCodes.PeriodLocked, locked.ErrorCode);
    }

    [Fact]
    public async Task SaveYearPlanMonths_AverageKpi_Throws400()
    {
        var f = await CreateAsync();
        var year = await AddYearWithMonthsAsync(f, 2028);
        var avgKpi = await AddKpiAsync(f, "AVG-M", KpiAggregationType.Avg);
        await f.Service.CreateYearPlanAsync(new CreateYearPlanRequest(f.BranchId, year, [avgKpi]), f.UserId, CancellationToken.None);

        await Assert.ThrowsAsync<ValidationException>(() => f.Service.SaveYearPlanMonthsAsync(
            new SaveYearPlanMonthsRequest(f.BranchId, year, [new YearPlanMonthInput(avgKpi, null, 1, [1m, 1m, 1m])]), f.UserId, CancellationToken.None));
    }

    [Fact]
    public async Task SaveYearPlanQuarters_ChangingAQuarter_ClearsItsMonths()
    {
        var f = await CreateAsync();
        var (year, deptA, _) = await PlanWithQuartersAsync(f, 2028);
        await f.Service.SaveYearPlanMonthsAsync(new SaveYearPlanMonthsRequest(f.BranchId, year,
            [new YearPlanMonthInput(f.NonRatioKpiId, deptA, 4, [60m, 70m, 70m])]), f.UserId, CancellationToken.None);

        var plan = await f.Service.SaveYearPlanQuartersAsync(new SaveYearPlanQuartersRequest(f.BranchId, year,
            [new YearPlanQuarterInput(f.NonRatioKpiId, deptA, [100m, 150m, 160m, 190m], null)]), f.UserId, CancellationToken.None);

        var dept = Assert.Single(plan.Kpis).Departments.Single(d => d.DepartmentId == deptA);
        Assert.All(dept.Months, m => Assert.Null(m.Value));
    }

    [Fact]
    public async Task Publish_NoMonthsAndNoLastYearActuals_IsBlockedNamingTheQuarter()
    {
        var f = await CreateAsync();
        var (year, _, _) = await PlanWithQuartersAsync(f, 2028);
        var branchYearId = Assert.Single((await f.Service.GetYearPlanAsync(f.BranchId, year, f.UserId, CancellationToken.None)).Kpis).BranchYearId;

        var error = await Assert.ThrowsAsync<BusinessRuleException>(() => f.Service.PublishAsync(branchYearId, f.UserId, CancellationToken.None));

        Assert.Equal(ErrorCodes.TargetPublishBlocked, error.ErrorCode);
        Assert.Contains("DEPT-A – Quý 1", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Publish_SplitsMonthsByLastYearActuals_AndStoresVersionOne()
    {
        var f = await CreateAsync();
        var past = await AddYearWithMonthsAsync(f, 2028);
        var (year, deptA, deptB) = await PlanWithQuartersAsync(f, 2029);
        await AddLastYearActualsAsync(f, past, deptA);
        await AddLastYearActualsAsync(f, past, deptB);
        var service = WithDrafts(f);
        var branchYearId = Assert.Single((await service.GetYearPlanAsync(f.BranchId, year, f.UserId, CancellationToken.None)).Kpis).BranchYearId;

        await service.PublishAsync(branchYearId, f.UserId, CancellationToken.None);

        var plan = await service.GetYearPlanAsync(f.BranchId, year, f.UserId, CancellationToken.None);
        var kpi = Assert.Single(plan.Kpis);
        // department A, Q4 = 200 split by last year's Oct/Nov/Dec actuals (10 : 11 : 12)
        var q4 = kpi.Departments.Single(d => d.DepartmentId == deptA).Months.Skip(9).Select(m => m.Value!.Value).ToList();
        Assert.Equal(200m, q4.Sum());
        Assert.Equal([60m, 67m, 73m], q4);
        Assert.Equal(1000m, kpi.Months.Sum(m => m.Value));
        var version = Assert.Single(plan.Versions);
        Assert.Equal((1, "APPLIED", $"Ban hành {year}"), (version.Number, version.Status, version.Name));
        var listed = (await service.ListYearPlansAsync(f.BranchId, f.UserId, CancellationToken.None)).Single(y => y.Year == year);
        Assert.Equal(1, Assert.Single(listed.Versions).Number);
        Assert.Equal(
            4 + 12 + 1 + 2 * (1 + 4 + 12),
            await f.Db.TargetPlanVersionLines.CountAsync(l => l.Version.Year == year));
    }

    /// <summary>
    /// A DRAFT plan of the year for the SUM KPI: branch 1000, department A 600 (100/150/150/200) and department B 400
    /// (100 each quarter); the year has its 12 months.
    /// </summary>
    // P3D-08: last year's CSAT comes from the ratings; the ledger answers only for the days before the first rating.
    [Fact]
    public async Task YearPlanHistory_RatingKpi_ReadsTheRatings_ForTheBranchAndEachDepartment()
    {
        var f = await CreateAsync();
        var past = await AddYearWithMonthsAsync(f, 2028);
        var (year, deptA, deptB) = await PlanWithQuartersAsync(f, 2029);
        var kpi = await f.Db.KpiDefinitions.SingleAsync(k => k.Id == f.NonRatioKpiId);
        (kpi.AggregationType, kpi.DataSource) = (KpiAggregationType.Avg, KpiDataSource.ServiceRating);
        await AddLastYearActualsAsync(f, past, deptA); // month number as the value, on the 15th of every month
        var (inA, inB) = ((await f.Db.Employees.FirstAsync(e => e.DepartmentId == deptA)).Id, (await f.Db.Employees.FirstAsync(e => e.DepartmentId == deptB)).Id);
        f.Db.ServiceRatings.AddRange(TestRatings.Of(inA, new(past, 3, 1), 5, 4).Concat(TestRatings.Of(inB, new(past, 3, 2), 3)));
        await f.Db.SaveChangesAsync();

        var plan = Assert.Single((await f.Service.GetYearPlanAsync(f.BranchId, year, f.UserId, CancellationToken.None)).Kpis);
        Assert.Equal([1m, 2m, 4m, null], plan.History.Single(h => h.Year == past).ActualMonths.Take(4));
        Assert.Equal([1m, 2m, 4.5m, null], plan.Departments.Single(d => d.DepartmentId == deptA).History.Single(h => h.Year == past).ActualMonths.Take(4));
        Assert.Equal([null, null, 3m, null], plan.Departments.Single(d => d.DepartmentId == deptB).History.Single(h => h.Year == past).ActualMonths.Take(4));
    }

    private static async Task<(int Year, Guid DeptA, Guid DeptB)> PlanWithQuartersAsync(Fixture f, int year)
    {
        await AddYearWithMonthsAsync(f, year);
        var (deptA, deptB) = await AddStaffedDepartmentsAsync(f, f.NonRatioKpiId);
        await f.Service.CreateYearPlanAsync(new CreateYearPlanRequest(f.BranchId, year, [f.NonRatioKpiId]), f.UserId, CancellationToken.None);
        await f.Service.SaveYearPlanCellsAsync(new SaveYearPlanCellsRequest(f.BranchId, year,
        [
            new YearPlanCellInput(f.NonRatioKpiId, null, 1000m, null),
            new YearPlanCellInput(f.NonRatioKpiId, deptA, 600m, null),
            new YearPlanCellInput(f.NonRatioKpiId, deptB, 400m, null),
        ]), f.UserId, CancellationToken.None);
        await f.Service.SaveYearPlanQuartersAsync(new SaveYearPlanQuartersRequest(f.BranchId, year,
        [
            new YearPlanQuarterInput(f.NonRatioKpiId, deptA, [100m, 150m, 150m, 200m], null),
            new YearPlanQuarterInput(f.NonRatioKpiId, deptB, [100m, 100m, 100m, 100m], null),
        ]), f.UserId, CancellationToken.None);
        return (year, deptA, deptB);
    }

    /// <summary>Adds an OPEN year with its 4 quarters and 12 months.</summary>
    private static async Task<int> AddYearWithMonthsAsync(Fixture f, int year)
    {
        await AddYearAsync(f, year);
        var quarters = await f.Db.EvaluationPeriods.Where(p => p.PeriodType == PeriodType.Quarter && p.StartDate.Year == year).ToListAsync();
        for (var m = 1; m <= 12; m++)
        {
            var start = new DateOnly(year, m, 1);
            f.Db.EvaluationPeriods.Add(new EvaluationPeriod
            {
                Id = Guid.NewGuid(),
                Code = $"{year}-{m:00}",
                Name = $"T{m}",
                ParentPeriodId = quarters.Single(q => q.StartDate <= start && q.EndDate >= start).Id,
                PeriodType = PeriodType.Month,
                StartDate = start,
                EndDate = start.AddMonths(1).AddDays(-1),
                Status = PeriodStatus.Open,
            });
        }

        await f.Db.SaveChangesAsync();
        return year;
    }

    /// <summary>A department target of the past year with a VALID actual of <c>month</c> in each month (1, 2 … 12).</summary>
    private static async Task AddLastYearActualsAsync(Fixture f, int past, Guid departmentId)
    {
        var yearPeriod = await f.Db.EvaluationPeriods.SingleAsync(p => p.Code == past.ToString(System.Globalization.CultureInfo.InvariantCulture));
        var target = new TargetAssignment
        {
            Id = Guid.NewGuid(),
            DepartmentId = departmentId,
            KpiDefinitionId = f.NonRatioKpiId,
            EvaluationPeriodId = yearPeriod.Id,
            TargetValue = 0m,
            Version = 1,
            Status = TargetAssignmentStatus.Active,
            EffectiveFrom = yearPeriod.StartDate,
        };
        f.Db.TargetAssignments.Add(target);
        for (var m = 1; m <= 12; m++)
        {
            f.Db.ActualProgresses.Add(new ActualProgress
            {
                Id = Guid.NewGuid(),
                TargetAssignmentId = target.Id,
                ProgressDate = new DateOnly(past, m, 15),
                Value = m,
                Status = ActualProgressStatus.Valid,
                UpdatedAt = DateTimeOffset.UtcNow,
            });
        }

        await f.Db.SaveChangesAsync();
    }
}
