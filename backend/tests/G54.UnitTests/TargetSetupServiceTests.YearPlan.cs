using G54.BLL.Common.Constants;
using G54.BLL.Common.Exceptions;
using G54.BLL.Dtos.TargetAllocation;
using G54.BLL.Services;
using G54.DAL.Entities;
using G54.DAL.Uow;
using Microsoft.EntityFrameworkCore;

namespace G54.UnitTests;

/// <summary>Year plan: KPI set, year numbers of branch and departments, department quarters (contract "Year plan").</summary>
public sealed partial class TargetSetupServiceTests
{
    [Fact]
    public async Task CreateYearPlan_NewYear_CreatesEmptyDraftRowsForThePickedKpis()
    {
        var f = await CreateAsync();
        var year = await AddYearAsync(f, 2028);

        var plan = await f.Service.CreateYearPlanAsync(new CreateYearPlanRequest(f.BranchId, year, [f.NonRatioKpiId, f.RatioKpiId]), f.UserId, CancellationToken.None);

        Assert.Equal("DRAFT", plan.Status);
        Assert.Equal(2, plan.Kpis.Count);
        Assert.All(plan.Kpis, k => Assert.Null(k.Year.Value));
        Assert.DoesNotContain(plan.Catalog, c => c.KpiId == f.NonRatioKpiId);
        var rows = await f.Db.TargetAssignments.Where(t => t.EvaluationPeriod.Code == "2028").ToListAsync();
        Assert.All(rows, r => Assert.Equal(TargetValueSources.Empty, r.ValueSource));
    }

    [Fact]
    public async Task CreateYearPlan_YearAlreadyHasTargets_Throws409()
    {
        var f = await CreateAsync();

        var ex = await Assert.ThrowsAsync<ConflictException>(() =>
            f.Service.CreateYearPlanAsync(new CreateYearPlanRequest(f.BranchId, f.Year, [f.NonRatioKpiId]), f.UserId, CancellationToken.None));

        Assert.Equal(ErrorCodes.TargetInvalidState, ex.ErrorCode);
    }

    [Fact]
    public async Task SaveYearPlanCells_BranchAndDepartments_NeedNoQuarters()
    {
        var f = await CreateAsync();
        var year = await AddYearAsync(f, 2028);
        var (deptA, deptB) = await AddStaffedDepartmentsAsync(f, f.NonRatioKpiId);
        await f.Service.CreateYearPlanAsync(new CreateYearPlanRequest(f.BranchId, year, [f.NonRatioKpiId]), f.UserId, CancellationToken.None);

        var plan = await f.Service.SaveYearPlanCellsAsync(new SaveYearPlanCellsRequest(f.BranchId, year,
        [
            new YearPlanCellInput(f.NonRatioKpiId, null, 1000m, "SUGGESTED"),
            new YearPlanCellInput(f.NonRatioKpiId, deptA, 600m, null),
            new YearPlanCellInput(f.NonRatioKpiId, deptB, 400m, "IMPORTED"),
        ]), f.UserId, CancellationToken.None);

        var kpi = Assert.Single(plan.Kpis);
        Assert.Equal(new YearPlanValueDto(1000m, "SUGGESTED"), kpi.Year);
        Assert.Equal(new YearPlanValueDto(600m, "USER"), kpi.Departments.Single(d => d.DepartmentId == deptA).Year);
        Assert.Equal(new YearPlanValueDto(400m, "IMPORTED"), kpi.Departments.Single(d => d.DepartmentId == deptB).Year);
        Assert.All(kpi.Departments, d => Assert.All(d.Quarters, q => Assert.Null(q.Value)));
    }

    [Fact]
    public async Task SaveYearPlanCells_NullValue_ClearsTheNumberAndTheDepartmentKeepsTheKpi()
    {
        var f = await CreateAsync();
        var year = await AddYearAsync(f, 2028);
        var (deptA, _) = await AddStaffedDepartmentsAsync(f, f.NonRatioKpiId);
        await f.Service.CreateYearPlanAsync(new CreateYearPlanRequest(f.BranchId, year, [f.NonRatioKpiId]), f.UserId, CancellationToken.None);
        await f.Service.SaveYearPlanCellsAsync(new SaveYearPlanCellsRequest(f.BranchId, year,
            [new YearPlanCellInput(f.NonRatioKpiId, null, 500m, null), new YearPlanCellInput(f.NonRatioKpiId, deptA, 500m, null)]), f.UserId, CancellationToken.None);

        var plan = await f.Service.SaveYearPlanCellsAsync(new SaveYearPlanCellsRequest(f.BranchId, year,
            [new YearPlanCellInput(f.NonRatioKpiId, null, null, null), new YearPlanCellInput(f.NonRatioKpiId, deptA, null, null)]), f.UserId, CancellationToken.None);

        var kpi = Assert.Single(plan.Kpis);
        Assert.Null(kpi.Year.Value);
        var cell = kpi.Departments.Single(d => d.DepartmentId == deptA);
        Assert.Null(cell.Year.Value);
        Assert.NotNull(cell.DeptYearId);
    }

    [Fact]
    public async Task SaveYearPlanCells_NegativeValue_Throws400()
    {
        var f = await CreateAsync();
        var year = await AddYearAsync(f, 2028);
        await f.Service.CreateYearPlanAsync(new CreateYearPlanRequest(f.BranchId, year, [f.NonRatioKpiId]), f.UserId, CancellationToken.None);

        await Assert.ThrowsAsync<ValidationException>(() => f.Service.SaveYearPlanCellsAsync(
            new SaveYearPlanCellsRequest(f.BranchId, year, [new YearPlanCellInput(f.NonRatioKpiId, null, -5m, null)]), f.UserId, CancellationToken.None));
    }

    /// <summary>The Excel import refuses more than 100 for a percentage; typing it must not be a way around that.</summary>
    [Fact]
    public async Task SaveYearPlanCells_PercentKpi_TakesAHundredAndNoMore()
    {
        var f = await CreateAsync();
        var year = await AddYearAsync(f, 2028);
        var kpiId = await AddKpiAsync(f, "PCT-1", KpiAggregationType.Avg);
        (await f.Db.KpiDefinitions.SingleAsync(k => k.Id == kpiId)).Unit = "%";
        await f.Db.SaveChangesAsync();
        await f.Service.CreateYearPlanAsync(new CreateYearPlanRequest(f.BranchId, year, [kpiId]), f.UserId, CancellationToken.None);
        Task<YearPlanDto> Save(decimal value) => f.Service.SaveYearPlanCellsAsync(
            new SaveYearPlanCellsRequest(f.BranchId, year, [new YearPlanCellInput(kpiId, null, value, null)]), f.UserId, CancellationToken.None);

        var over = await Assert.ThrowsAsync<ValidationException>(() => Save(100.01m));
        Assert.Equal("KPI PCT-1 tính theo %: chỉ tiêu tối đa 100.", over.Message);
        Assert.Equal(100m, Assert.Single((await Save(100m)).Kpis).Year.Value);
    }

    [Fact]
    public async Task SaveYearPlanCells_PublishedKpi_Throws409AndKeepsTheValue()
    {
        var f = await CreateAsync();
        var year = await AddYearAsync(f, 2028);
        await f.Service.CreateYearPlanAsync(new CreateYearPlanRequest(f.BranchId, year, [f.NonRatioKpiId]), f.UserId, CancellationToken.None);
        await f.Service.SaveYearPlanCellsAsync(new SaveYearPlanCellsRequest(f.BranchId, year,
            [new YearPlanCellInput(f.NonRatioKpiId, null, 500m, null)]), f.UserId, CancellationToken.None);
        var row = await f.Db.TargetAssignments.SingleAsync(t => t.EvaluationPeriod.Code == "2028" && t.ParentAssignmentId == null);
        row.Status = TargetAssignmentStatus.Active;
        await f.Db.SaveChangesAsync();

        var ex = await Assert.ThrowsAsync<ConflictException>(() => f.Service.SaveYearPlanCellsAsync(
            new SaveYearPlanCellsRequest(f.BranchId, year, [new YearPlanCellInput(f.NonRatioKpiId, null, 900m, null)]), f.UserId, CancellationToken.None));

        Assert.Equal(ErrorCodes.TargetInvalidState, ex.ErrorCode);
        Assert.Equal(500m, (await f.Db.TargetAssignments.AsNoTracking().SingleAsync(t => t.Id == row.Id)).TargetValue);
    }

    [Fact]
    public async Task SaveYearPlanCells_DepartmentWithoutStaffForTheKpi_Throws422()
    {
        var f = await CreateAsync();
        var year = await AddYearAsync(f, 2028);
        await AddStaffedDepartmentsAsync(f, f.NonRatioKpiId);
        var idle = await AddDepartmentAsync(f, "DEPT-IDLE");
        await f.Service.CreateYearPlanAsync(new CreateYearPlanRequest(f.BranchId, year, [f.NonRatioKpiId]), f.UserId, CancellationToken.None);

        var ex = await Assert.ThrowsAsync<BusinessRuleException>(() => f.Service.SaveYearPlanCellsAsync(
            new SaveYearPlanCellsRequest(f.BranchId, year, [new YearPlanCellInput(f.NonRatioKpiId, idle, 10m, null)]), f.UserId, CancellationToken.None));

        Assert.Equal(ErrorCodes.TargetDepartmentNotEligible, ex.ErrorCode);
    }

    [Fact]
    public async Task SaveYearPlanCells_AverageKpi_EachDepartmentQuarterKeepsItsYearValue()
    {
        var f = await CreateAsync();
        var year = await AddYearAsync(f, 2028);
        var avgKpi = await AddKpiAsync(f, "KPI_CSAT", KpiAggregationType.Avg);
        var (deptA, deptB) = await AddStaffedDepartmentsAsync(f, avgKpi);
        await f.Service.CreateYearPlanAsync(new CreateYearPlanRequest(f.BranchId, year, [avgKpi]), f.UserId, CancellationToken.None);

        var plan = await f.Service.SaveYearPlanCellsAsync(new SaveYearPlanCellsRequest(f.BranchId, year,
        [
            new YearPlanCellInput(avgKpi, null, 4.5m, null),
            new YearPlanCellInput(avgKpi, deptA, 4.6m, null),
            new YearPlanCellInput(avgKpi, deptB, 4.3m, null),
        ]), f.UserId, CancellationToken.None);

        var kpi = Assert.Single(plan.Kpis);
        Assert.All(kpi.Departments.Single(d => d.DepartmentId == deptA).Quarters, q => Assert.Equal(4.6m, q.Value));
        Assert.All(kpi.Quarters, q => Assert.Equal(4.5m, q.Value));
    }

    [Fact]
    public async Task SaveYearPlanQuarters_BranchQuartersAreTheDepartmentTotals()
    {
        var f = await CreateAsync();
        var year = await AddYearAsync(f, 2028);
        var (deptA, deptB) = await AddStaffedDepartmentsAsync(f, f.NonRatioKpiId);
        await f.Service.CreateYearPlanAsync(new CreateYearPlanRequest(f.BranchId, year, [f.NonRatioKpiId]), f.UserId, CancellationToken.None);
        await f.Service.SaveYearPlanCellsAsync(new SaveYearPlanCellsRequest(f.BranchId, year,
        [
            new YearPlanCellInput(f.NonRatioKpiId, null, 1000m, null),
            new YearPlanCellInput(f.NonRatioKpiId, deptA, 600m, null),
            new YearPlanCellInput(f.NonRatioKpiId, deptB, 400m, null),
        ]), f.UserId, CancellationToken.None);

        var plan = await f.Service.SaveYearPlanQuartersAsync(new SaveYearPlanQuartersRequest(f.BranchId, year,
        [
            new YearPlanQuarterInput(f.NonRatioKpiId, deptA, [100m, 150m, 150m, 200m], ["SUGGESTED", "SUGGESTED", "SUGGESTED", "SUGGESTED"]),
            new YearPlanQuarterInput(f.NonRatioKpiId, deptB, [100m, 100m, 100m, null], null),
        ]), f.UserId, CancellationToken.None);

        var kpi = Assert.Single(plan.Kpis);
        Assert.Equal([200m, 250m, 250m, 200m], kpi.Quarters.Select(q => q.Value));
        Assert.Equal("SUGGESTED", kpi.Departments.Single(d => d.DepartmentId == deptA).Quarters[0].Source);
        Assert.Null(kpi.Departments.Single(d => d.DepartmentId == deptB).Quarters[3].Value);
    }

    [Fact]
    public async Task GetYearPlan_HistoryCarriesThePastQuarterTargetsOfTheBranchAndEachDepartment()
    {
        var f = await CreateAsync();
        var past = await AddYearAsync(f, 2028);
        var year = await AddYearAsync(f, 2029);
        var (deptA, deptB) = await AddStaffedDepartmentsAsync(f, f.NonRatioKpiId);
        await f.Service.CreateYearPlanAsync(new CreateYearPlanRequest(f.BranchId, past, [f.NonRatioKpiId]), f.UserId, CancellationToken.None);
        await f.Service.SaveYearPlanCellsAsync(new SaveYearPlanCellsRequest(f.BranchId, past,
        [
            new YearPlanCellInput(f.NonRatioKpiId, null, 1000m, null),
            new YearPlanCellInput(f.NonRatioKpiId, deptA, 600m, null),
            new YearPlanCellInput(f.NonRatioKpiId, deptB, 400m, null),
        ]), f.UserId, CancellationToken.None);
        await f.Service.SaveYearPlanQuartersAsync(new SaveYearPlanQuartersRequest(f.BranchId, past,
        [
            new YearPlanQuarterInput(f.NonRatioKpiId, deptA, [100m, 150m, 150m, 200m], null),
            new YearPlanQuarterInput(f.NonRatioKpiId, deptB, [100m, 100m, 100m, 100m], null),
        ]), f.UserId, CancellationToken.None);
        await f.Service.CreateYearPlanAsync(new CreateYearPlanRequest(f.BranchId, year, [f.NonRatioKpiId]), f.UserId, CancellationToken.None);

        var kpi = Assert.Single((await f.Service.GetYearPlanAsync(f.BranchId, year, f.UserId, CancellationToken.None)).Kpis);

        Assert.Equal([200m, 250m, 250m, 300m], kpi.History.Single(h => h.Year == past).TargetQuarters);
        var deptHistory = kpi.Departments.Single(d => d.DepartmentId == deptA).History.Single(h => h.Year == past);
        Assert.Equal([100m, 150m, 150m, 200m], deptHistory.TargetQuarters);
    }

    [Fact]
    public async Task SaveYearPlanQuarters_DepartmentWithoutYearNumber_Throws409()
    {
        var f = await CreateAsync();
        var year = await AddYearAsync(f, 2028);
        var (deptA, _) = await AddStaffedDepartmentsAsync(f, f.NonRatioKpiId);
        await f.Service.CreateYearPlanAsync(new CreateYearPlanRequest(f.BranchId, year, [f.NonRatioKpiId]), f.UserId, CancellationToken.None);

        var ex = await Assert.ThrowsAsync<ConflictException>(() => f.Service.SaveYearPlanQuartersAsync(
            new SaveYearPlanQuartersRequest(f.BranchId, year, [new YearPlanQuarterInput(f.NonRatioKpiId, deptA, [1m, 1m, 1m, 1m], null)]),
            f.UserId, CancellationToken.None));

        Assert.Equal(ErrorCodes.TargetQuartersNotReady, ex.ErrorCode);
    }

    [Fact]
    public async Task UpdateYearPlanKpis_RemovesAKpiWithItsDraftChildren_AndAddsAnother()
    {
        var f = await CreateAsync();
        var year = await AddYearAsync(f, 2028);
        var (deptA, _) = await AddStaffedDepartmentsAsync(f, f.NonRatioKpiId);
        await f.Service.CreateYearPlanAsync(new CreateYearPlanRequest(f.BranchId, year, [f.NonRatioKpiId]), f.UserId, CancellationToken.None);
        await f.Service.SaveYearPlanCellsAsync(new SaveYearPlanCellsRequest(f.BranchId, year,
            [new YearPlanCellInput(f.NonRatioKpiId, null, 100m, null), new YearPlanCellInput(f.NonRatioKpiId, deptA, 100m, null)]), f.UserId, CancellationToken.None);

        var plan = await f.Service.UpdateYearPlanKpisAsync(new UpdateYearPlanKpisRequest(f.BranchId, year, [f.RatioKpiId], [f.NonRatioKpiId]), f.UserId, CancellationToken.None);

        Assert.Equal(f.RatioKpiId, Assert.Single(plan.Kpis).KpiId);
        Assert.False(await f.Db.TargetAssignments.AnyAsync(t => t.KpiDefinitionId == f.NonRatioKpiId && t.EvaluationPeriod.Code.StartsWith("2028")));
    }

    [Fact]
    public async Task DeleteYearPlan_DraftYear_EmptiesThePlanSoItOpensOnThePicker()
    {
        var f = await CreateAsync();
        var year = await AddYearAsync(f, 2028);
        await f.Service.CreateYearPlanAsync(new CreateYearPlanRequest(f.BranchId, year, [f.NonRatioKpiId]), f.UserId, CancellationToken.None);

        await f.Service.DeleteYearPlanAsync(f.BranchId, year, f.UserId, CancellationToken.None);

        var plan = await f.Service.GetYearPlanAsync(f.BranchId, year, f.UserId, CancellationToken.None);
        Assert.Empty(plan.Kpis);
        Assert.Equal("NONE", plan.Status);
        Assert.False(await f.Db.TargetAssignments.AnyAsync(t => t.KpiDefinitionId == f.NonRatioKpiId
            && t.EvaluationPeriod.Code.StartsWith("2028") && t.Status != TargetAssignmentStatus.Superseded));
    }

    [Fact]
    public async Task DeleteYearPlan_PublishedRow_Throws409AndKeepsTheRows()
    {
        var f = await CreateAsync();
        var year = await AddYearAsync(f, 2028);
        await f.Service.CreateYearPlanAsync(new CreateYearPlanRequest(f.BranchId, year, [f.NonRatioKpiId]), f.UserId, CancellationToken.None);
        var rows = await f.Db.TargetAssignments.Where(t => t.DepartmentId == f.BranchId && t.KpiDefinitionId == f.NonRatioKpiId).ToListAsync();
        foreach (var row in rows)
        {
            row.Status = TargetAssignmentStatus.Active;
        }

        await f.Db.SaveChangesAsync();

        var ex = await Assert.ThrowsAsync<ConflictException>(() =>
            f.Service.DeleteYearPlanAsync(f.BranchId, year, f.UserId, CancellationToken.None));

        Assert.Equal(ErrorCodes.TargetInvalidState, ex.ErrorCode);
        Assert.True(await f.Db.TargetAssignments.AnyAsync(t => t.KpiDefinitionId == f.NonRatioKpiId && t.Status == TargetAssignmentStatus.Active));
    }

    [Fact]
    public async Task DeleteYearPlan_RowsBelowTheQuarters_AreRemovedWithTheVersions()
    {
        var f = await CreateAsync();
        var year = await AddYearAsync(f, 2028);
        await f.Service.CreateYearPlanAsync(new CreateYearPlanRequest(f.BranchId, year, [f.NonRatioKpiId]), f.UserId, CancellationToken.None);
        var root = await f.Db.TargetAssignments.SingleAsync(t => t.DepartmentId == f.BranchId
            && t.KpiDefinitionId == f.NonRatioKpiId && t.EvaluationPeriod.Code == "2028");
        // a department-year row, then a row split once more below it (team / employee level)
        var deptYear = ChildOf(root, TargetSplitDimension.Org);
        var below = ChildOf(deptYear, TargetSplitDimension.Org);
        f.Db.TargetAssignments.AddRange(deptYear, below);
        await f.Db.SaveChangesAsync();
        await f.Db.TargetPlanDrafts.AddAsync(new TargetPlanDraft { BranchId = f.BranchId, Year = year, Name = "Bản A", Payload = "{}" });
        await f.Db.SaveChangesAsync();

        await WithDrafts(f).DeleteYearPlanAsync(f.BranchId, year, f.UserId, CancellationToken.None);

        var ids = new[] { root.Id, deptYear.Id, below.Id };
        Assert.False(await f.Db.TargetAssignments.AnyAsync(t => ids.Contains(t.Id)));
        Assert.False(await f.Db.TargetPlanDrafts.AnyAsync(d => d.BranchId == f.BranchId && d.Year == year && !d.IsDeleted));
    }

    [Fact]
    public async Task CreateYearPlan_EmptyStartTwice_Throws409AndKeepsOneVersion()
    {
        var f = await CreateAsync();
        var year = await AddYearAsync(f, 2028);
        var service = WithDrafts(f);
        await service.CreateYearPlanAsync(new CreateYearPlanRequest(f.BranchId, year, []), f.UserId, CancellationToken.None);

        var ex = await Assert.ThrowsAsync<ConflictException>(() =>
            service.CreateYearPlanAsync(new CreateYearPlanRequest(f.BranchId, year, []), f.UserId, CancellationToken.None));

        Assert.Equal(ErrorCodes.TargetInvalidState, ex.ErrorCode);
        Assert.Equal(1, await f.Db.TargetPlanDrafts.CountAsync(d => d.BranchId == f.BranchId && d.Year == year && !d.IsDeleted));
    }

    [Fact]
    public async Task ListYearPlans_DraftYear_ShowsKpiCountAndYearProgress()
    {
        var f = await CreateAsync();
        var year = await AddYearAsync(f, 2028);
        await f.Service.CreateYearPlanAsync(new CreateYearPlanRequest(f.BranchId, year, [f.NonRatioKpiId, f.RatioKpiId]), f.UserId, CancellationToken.None);
        await f.Service.SaveYearPlanCellsAsync(new SaveYearPlanCellsRequest(f.BranchId, year,
            [new YearPlanCellInput(f.NonRatioKpiId, null, 100m, null)]), f.UserId, CancellationToken.None);

        var plans = await f.Service.ListYearPlansAsync(f.BranchId, f.UserId, CancellationToken.None);

        var plan = Assert.Single(plans, p => p.Year == year);
        Assert.Equal("DRAFT", plan.Status);
        Assert.Equal(2, plan.KpiCount);
        Assert.Equal(1, plan.YearDone);
        Assert.NotNull(plan.UpdatedAt);
        Assert.Equal(plans.OrderByDescending(p => p.Year).Select(p => p.Year), plans.Select(p => p.Year));
    }

    [Fact]
    public async Task ListYearPlans_DeletedYear_IsNoLongerListed()
    {
        var f = await CreateAsync();
        var year = await AddYearAsync(f, 2028);
        await f.Service.CreateYearPlanAsync(new CreateYearPlanRequest(f.BranchId, year, [f.NonRatioKpiId]), f.UserId, CancellationToken.None);
        await f.Service.DeleteYearPlanAsync(f.BranchId, year, f.UserId, CancellationToken.None);

        var plans = await f.Service.ListYearPlansAsync(f.BranchId, f.UserId, CancellationToken.None);

        Assert.DoesNotContain(plans, p => p.Year == year);
    }

    [Fact]
    public async Task GetSetup_KpiWithoutBranchNumber_BlocksPublishing()
    {
        var f = await CreateAsync();
        var year = await AddYearAsync(f, 2028);
        await f.Service.CreateYearPlanAsync(new CreateYearPlanRequest(f.BranchId, year, [f.RatioKpiId]), f.UserId, CancellationToken.None);

        var setup = await f.Service.GetSetupAsync(f.BranchId, year, f.UserId, CancellationToken.None);

        Assert.False(setup.CanPublish);
        Assert.Contains(setup.Blockers, b => b.KpiId == f.RatioKpiId);
    }

    // ---------------------------------------------------------------- helpers

    /// <summary>The service with the real saved-version store on the same database.</summary>
    private static TargetSetupService WithDrafts(Fixture f)
    {
        var permissions = new AllocationPermissions(admin: true);
        var uow = new UnitOfWork(f.Db);
        return new TargetSetupService(uow, permissions, new NoOpTargetChangeLogService(), new RecordingNotifier(), new NoOpDepartmentService(),
            new TargetPlanDraftService(uow, f.Db, permissions));
    }

    private static TargetAssignment ChildOf(TargetAssignment parent, TargetSplitDimension split) => new()
    {
        Id = Guid.NewGuid(),
        ParentAssignmentId = parent.Id,
        SplitDimension = split,
        DepartmentId = parent.DepartmentId,
        KpiDefinitionId = parent.KpiDefinitionId,
        EvaluationPeriodId = parent.EvaluationPeriodId,
        TargetValue = 0m,
        ValueSource = parent.ValueSource,
        Version = 1,
        Status = TargetAssignmentStatus.Draft,
        CreatedAt = DateTimeOffset.UtcNow,
        AssignedAt = DateTimeOffset.UtcNow,
        EffectiveFrom = parent.EffectiveFrom,
    };

    /// <summary>Adds an OPEN year with its 4 quarters (no target yet) and returns the year.</summary>
    private static async Task<int> AddYearAsync(Fixture f, int year)
    {
        var yearPeriod = new EvaluationPeriod
        {
            Id = Guid.NewGuid(),
            Code = year.ToString(System.Globalization.CultureInfo.InvariantCulture),
            Name = $"Year {year}",
            PeriodType = PeriodType.Year,
            StartDate = new DateOnly(year, 1, 1),
            EndDate = new DateOnly(year, 12, 31),
            Status = PeriodStatus.Open,
        };
        f.Db.EvaluationPeriods.Add(yearPeriod);
        for (var q = 0; q < 4; q++)
        {
            var start = new DateOnly(year, (q * 3) + 1, 1);
            f.Db.EvaluationPeriods.Add(new EvaluationPeriod
            {
                Id = Guid.NewGuid(),
                Code = $"{year}-Q{q + 1}",
                Name = $"Q{q + 1}",
                ParentPeriodId = yearPeriod.Id,
                PeriodType = PeriodType.Quarter,
                StartDate = start,
                EndDate = start.AddMonths(3).AddDays(-1),
                Status = PeriodStatus.Open,
            });
        }

        await f.Db.SaveChangesAsync();
        return year;
    }

    private static async Task<Guid> AddKpiAsync(Fixture f, string code, KpiAggregationType aggregation)
    {
        var kpi = new KpiDefinition
        {
            Id = Guid.NewGuid(),
            KpiGroupId = f.Db.KpiGroups.First().Id,
            Code = code,
            Name = code,
            Unit = "điểm",
            AggregationType = aggregation,
            Direction = KpiDirection.HigherBetter,
            Status = KpiStatus.Active,
        };
        f.Db.KpiDefinitions.Add(kpi);
        await f.Db.SaveChangesAsync();
        return kpi.Id;
    }

    private static async Task<Guid> AddDepartmentAsync(Fixture f, string code)
    {
        var dept = new Department { Id = Guid.NewGuid(), Code = code, Name = code, ParentDepartmentId = f.BranchId, LevelType = DepartmentLevelType.Department };
        f.Db.Departments.Add(dept);
        await f.Db.SaveChangesAsync();
        return dept.Id;
    }

    /// <summary>
    /// Two departments, each with one employee whose job position carries <paramref name="kpiId"/>, both as a direct
    /// position ↔ KPI link and through its evaluation profile, so the department is eligible under either rule.
    /// </summary>
    private static async Task<(Guid DeptA, Guid DeptB)> AddStaffedDepartmentsAsync(Fixture f, Guid kpiId)
    {
        var deptA = await AddDepartmentAsync(f, "DEPT-A");
        var deptB = await AddDepartmentAsync(f, "DEPT-B");
        var jobPosition = new JobPosition { Id = Guid.NewGuid(), Code = $"JP-{kpiId:N}"[..12], Title = "RM Khách hàng cá nhân", Status = RecordStatus.Active, LastSyncAt = DateTimeOffset.UtcNow };
        jobPosition.KpiDefinitions.Add(await f.Db.KpiDefinitions.SingleAsync(k => k.Id == kpiId));
        var profile = new EvaluationProfile
        {
            Id = Guid.NewGuid(),
            JobPositionId = jobPosition.Id,
            Code = $"P-{kpiId:N}"[..12],
            Name = "Profile",
            Status = EvaluationProfileStatus.Active,
            ApprovedAt = new DateTimeOffset(2025, 12, 20, 2, 0, 0, TimeSpan.Zero),
            EffectiveFrom = new DateOnly(2020, 1, 1),
        };
        profile.EvaluationProfileItems.Add(new EvaluationProfileItem { Id = Guid.NewGuid(), EvaluationProfileId = profile.Id, KpiDefinitionId = kpiId, WeightPercent = 100m, DisplayOrder = 1 });
        f.Db.JobPositions.Add(jobPosition);
        f.Db.EvaluationProfiles.Add(profile);
        foreach (var (dept, i) in new[] { (deptA, 1), (deptB, 2) })
        {
            f.Db.Employees.Add(new Employee
            {
                Id = Guid.NewGuid(),
                EmployeeCode = $"YP{i}{kpiId:N}"[..10],
                FullName = $"Employee {i}",
                Email = $"yp{i}-{kpiId:N}@test.com",
                DepartmentId = dept,
                JobPositionId = jobPosition.Id,
                Status = EmployeeStatus.Active,
                LastSyncAt = DateTimeOffset.UtcNow,
                UpdatedAt = DateTimeOffset.UtcNow,
            });
        }

        await f.Db.SaveChangesAsync();
        return (deptA, deptB);
    }
}
