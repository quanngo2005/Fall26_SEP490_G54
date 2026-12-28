using G54.BLL.Common.Constants;
using G54.BLL.Common.Exceptions;
using G54.BLL.Dtos.TargetAllocation;
using G54.BLL.Services;
using G54.DAL;
using G54.DAL.Entities;
using G54.DAL.Uow;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Xunit;

namespace G54.UnitTests;

/// <summary>Employee plan (DM) on the in-memory provider: flexible drafts, validation and saved versions.</summary>
public sealed class EmployeePlanServiceTests
{
    private static readonly Guid UserId = Guid.NewGuid();
    private static readonly CancellationToken Ct = CancellationToken.None;

    private sealed record Fixture(
        AppDbContext Db, EmployeePlanService Service, Guid DeptId, Guid SumKpi, Guid AvgKpi,
        Guid EmpA, Guid EmpB, Guid Outsider, Guid SumDeptYear);

    private static async Task<Fixture> CreateAsync(TargetAssignmentStatus deptStatus = TargetAssignmentStatus.Active)
    {
        var options = new DbContextOptionsBuilder<AppDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .ConfigureWarnings(w => w.Ignore(InMemoryEventId.TransactionIgnoredWarning))
            .Options;
        var db = new AppDbContext(options);
        var now = DateTimeOffset.UtcNow;
        var branch = new Department { Id = Guid.NewGuid(), Code = "EP-B", Name = "Branch", LevelType = DepartmentLevelType.Branch };
        var dept = new Department { Id = Guid.NewGuid(), Code = "EP-D", Name = "Dept", LevelType = DepartmentLevelType.Department, ParentDepartmentId = branch.Id };
        db.Departments.AddRange(branch, dept);
        var job = new JobPosition { Id = Guid.NewGuid(), Code = "EP-JOB", Title = "Sales", Status = RecordStatus.Active };
        var otherJob = new JobPosition { Id = Guid.NewGuid(), Code = "EP-OTHER", Title = "Other", Status = RecordStatus.Active };
        db.JobPositions.AddRange(job, otherJob);
        Employee Emp(string code, Guid jobId) => new()
        {
            Id = Guid.NewGuid(),
            EmployeeCode = code,
            FullName = code,
            Email = $"{code}@x.local",
            DepartmentId = dept.Id,
            JobPositionId = jobId,
            Status = EmployeeStatus.Active,
        };
        var empA = Emp("EP-A", job.Id);
        var empB = Emp("EP-B", job.Id);
        var outsider = Emp("EP-X", otherJob.Id);
        db.Employees.AddRange(empA, empB, outsider);

        var group = new KpiGroup { Id = Guid.NewGuid(), Code = "EP-G", Name = "Group", Status = KpiStatus.Active };
        KpiDefinition Kpi(string code, KpiAggregationType agg) => new()
        {
            Id = Guid.NewGuid(),
            KpiGroupId = group.Id,
            KpiGroup = group,
            Code = code,
            Name = code,
            Unit = "VND",
            AggregationType = agg,
            Direction = KpiDirection.HigherBetter,
            Status = KpiStatus.Active,
        };
        var sum = Kpi("EP-SUM", KpiAggregationType.Sum);
        var avg = Kpi("EP-AVG", KpiAggregationType.Avg);
        db.KpiGroups.Add(group);
        db.KpiDefinitions.AddRange(sum, avg);
        var workType = new WorkType { Id = Guid.NewGuid(), Code = "EP-WT", Name = "Work", Status = RecordStatus.Active };
        db.WorkTypes.Add(workType);
        db.JobPositionWorkTypes.Add(new JobPositionWorkType { Id = Guid.NewGuid(), JobPositionId = job.Id, WorkTypeId = workType.Id });
        foreach (var kpi in new[] { sum, avg })
        {
            db.WorkTypeKpis.Add(new WorkTypeKpi { Id = Guid.NewGuid(), WorkTypeId = workType.Id, KpiDefinitionId = kpi.Id, EffectiveFrom = new DateOnly(2020, 1, 1) });
        }

        var year = new EvaluationPeriod { Id = Guid.NewGuid(), Code = "2027", Name = "2027", PeriodType = PeriodType.Year, Status = PeriodStatus.Open, StartDate = new(2027, 1, 1), EndDate = new(2027, 12, 31) };
        db.EvaluationPeriods.Add(year);
        var quarters = Enumerable.Range(0, 4).Select(i => new EvaluationPeriod
        {
            Id = Guid.NewGuid(),
            Code = $"2027-Q{i + 1}",
            Name = $"Q{i + 1}",
            PeriodType = PeriodType.Quarter,
            Status = i == 0 ? PeriodStatus.Locked : PeriodStatus.Open,
            StartDate = new DateOnly(2027, i * 3 + 1, 1),
            EndDate = new DateOnly(2027, i * 3 + 3, 1).AddMonths(1).AddDays(-1),
        }).ToList();
        db.EvaluationPeriods.AddRange(quarters);

        TargetAssignment Row(Guid kpiId, Guid periodId, decimal value, Guid? parent, TargetSplitDimension? split, Guid deptId) => new()
        {
            Id = Guid.NewGuid(),
            DepartmentId = deptId,
            KpiDefinitionId = kpiId,
            EvaluationPeriodId = periodId,
            ParentAssignmentId = parent,
            SplitDimension = split,
            TargetValue = value,
            Version = 1,
            Status = parent is null ? TargetAssignmentStatus.Active : deptStatus,
            CreatedAt = now,
            AssignedAt = now,
        };
        Guid sumDeptYear = Guid.Empty;
        foreach (var kpi in new[] { sum, avg })
        {
            var branchYear = Row(kpi.Id, year.Id, 400m, null, null, branch.Id);
            var deptYear = Row(kpi.Id, year.Id, 400m, branchYear.Id, TargetSplitDimension.Org, dept.Id);
            db.TargetAssignments.AddRange(branchYear, deptYear);
            foreach (var quarter in quarters)
            {
                db.TargetAssignments.Add(Row(kpi.Id, quarter.Id, kpi == sum ? 100m : 400m, deptYear.Id, TargetSplitDimension.Period, dept.Id));
            }

            if (kpi == sum)
            {
                sumDeptYear = deptYear.Id;
            }
        }

        await db.SaveChangesAsync();
        db.ChangeTracker.Clear();
        var service = new EmployeePlanService(new UnitOfWork(db), db, new AllocationPermissions(admin: true), new NoOpTargetChangeLogService());
        return new Fixture(db, service, dept.Id, sum.Id, avg.Id, empA.Id, empB.Id, outsider.Id, sumDeptYear);
    }

    private static SaveEmployeePlanCellsRequest Cells(Fixture f, params EmployeePlanCellInput[] cells) => new(f.DeptId, 2027, cells);

    [Fact]
    public async Task Get_ListsKpisWithEligibleEmployeesOnly()
    {
        var f = await CreateAsync();

        var plan = await f.Service.GetAsync(f.DeptId, 2027, UserId, Ct);

        Assert.Equal(("ACTIVE", "NONE"), (plan.DepartmentStatus, plan.Status));
        Assert.Equal(2, plan.Kpis.Count);
        Assert.Equal([f.EmpA, f.EmpB], plan.Employees.Select(e => e.Id).OrderBy(id => id == f.EmpB).ToList());
        var sum = plan.Kpis.Single(k => k.KpiId == f.SumKpi);
        Assert.Equal([100m, 100m, 100m, 100m], sum.Department.Quarters);
        Assert.All(sum.Employees, e => Assert.Null(e.Year.Value));
    }

    /// <summary>Someone who moved to other work keeps a sent number: listed, not responsible any more. A draft is not.</summary>
    [Theory]
    [InlineData(TargetAssignmentStatus.Active, true)]
    [InlineData(TargetAssignmentStatus.Draft, false)]
    public async Task Get_ListsWhoeverStillHoldsASentNumber(TargetAssignmentStatus status, bool listed)
    {
        var f = await CreateAsync();
        await f.Service.SaveCellsAsync(
            Cells(f, new EmployeePlanCellInput(f.SumKpi, f.EmpA, 300m, null), new EmployeePlanCellInput(f.SumKpi, f.EmpB, 100m, null)), UserId, Ct);
        await f.Db.TargetAssignments.Where(t => t.EmployeeId != null).ForEachAsync(t => t.Status = status);
        var other = await f.Db.JobPositions.SingleAsync(j => j.Code == "EP-OTHER");
        (await f.Db.Employees.SingleAsync(e => e.Id == f.EmpB)).JobPositionId = other.Id;
        await f.Db.SaveChangesAsync();
        f.Db.ChangeTracker.Clear();

        var sum = (await f.Service.GetAsync(f.DeptId, 2027, UserId, Ct)).Kpis.Single(k => k.KpiId == f.SumKpi);

        Assert.True(sum.Employees.Single(e => e.EmployeeId == f.EmpA).Responsible);
        Assert.Equal(listed ? false : null, sum.Employees.SingleOrDefault(e => e.EmployeeId == f.EmpB)?.Responsible);
    }

    /// <summary>A department that gave its targets through teams has a sent plan, with the employees of the teams.</summary>
    [Fact]
    public async Task Get_EmployeesUnderATeam_BelongToTheDepartmentsPlan()
    {
        var f = await CreateAsync();
        await f.Service.SaveCellsAsync(
            Cells(f, new EmployeePlanCellInput(f.SumKpi, f.EmpA, 300m, null), new EmployeePlanCellInput(f.SumKpi, f.EmpB, 100m, null)), UserId, Ct);
        await f.Service.SaveQuartersAsync(new SaveEmployeePlanQuartersRequest(f.DeptId, 2027,
            [new EmployeePlanQuarterInput(f.SumKpi, f.EmpA, [null, 100m, 100m, 100m], null)]), UserId, Ct);
        var deptYear = await f.Db.TargetAssignments.SingleAsync(t => t.Id == f.SumDeptYear);
        var unit = new Department { Id = Guid.NewGuid(), Code = "EP-T", Name = "Team", LevelType = DepartmentLevelType.Team, ParentDepartmentId = f.DeptId };
        var team = new TargetAssignment
        {
            Id = Guid.NewGuid(),
            ParentAssignmentId = f.SumDeptYear,
            DepartmentId = unit.Id,
            KpiDefinitionId = f.SumKpi,
            EvaluationPeriodId = deptYear.EvaluationPeriodId,
            SplitDimension = TargetSplitDimension.Org,
            TargetValue = 400m,
            Version = 1,
            Status = TargetAssignmentStatus.Active,
        };
        f.Db.AddRange(unit, team);
        await f.Db.TargetAssignments.Where(t => t.EmployeeId != null).ForEachAsync(t =>
        {
            t.Status = TargetAssignmentStatus.Active;
            t.ParentAssignmentId = t.SplitDimension == TargetSplitDimension.Org ? team.Id : t.ParentAssignmentId;
        });
        await f.Db.SaveChangesAsync();
        f.Db.ChangeTracker.Clear();

        var plan = await f.Service.GetAsync(f.DeptId, 2027, UserId, Ct);

        Assert.Equal("SENT", plan.Status);
        var employees = plan.Kpis.Single(k => k.KpiId == f.SumKpi).Employees;
        Assert.Equal([300m, 100m], employees.OrderByDescending(e => e.Year.Value).Select(e => e.Year.Value));
        Assert.Equal([null, 100m, 100m, 100m], employees.Single(e => e.EmployeeId == f.EmpA).Quarters.Select(q => q.Value));
        await Assert.ThrowsAsync<ConflictException>(() => f.Service.SaveCellsAsync(Cells(f, new EmployeePlanCellInput(f.SumKpi, f.EmpA, 200m, null)), UserId, Ct));
    }

    /// <summary>The employees of a balance add up to the department, and the last quarter is the year.</summary>
    [Fact]
    public async Task Save_ABalance_AddsUpOverEmployees_AndEndsOnTheLastQuarter()
    {
        var f = await CreateAsync();
        (await f.Db.KpiDefinitions.SingleAsync(k => k.Id == f.SumKpi)).AggregationType = KpiAggregationType.Balance;
        await f.Db.TargetAssignments.Where(t => t.KpiDefinitionId == f.SumKpi && t.SplitDimension == TargetSplitDimension.Period && t.EvaluationPeriod.Code == "2027-Q4")
            .ForEachAsync(t => t.TargetValue = 400m);
        await f.Db.EvaluationPeriods.Where(p => p.PeriodType == PeriodType.Quarter).ForEachAsync(p => p.Status = PeriodStatus.Open);
        await f.Db.SaveChangesAsync();
        f.Db.ChangeTracker.Clear();
        EmployeePlanKpiDto Kpi(EmployeePlanDto plan) => plan.Kpis.Single(k => k.KpiId == f.SumKpi);
        decimal?[] Quarters(EmployeePlanDto plan, Guid employee) => [.. Kpi(plan).Employees.Single(e => e.EmployeeId == employee).Quarters.Select(q => q.Value)];

        var plan = await f.Service.SaveCellsAsync(Cells(f, new EmployeePlanCellInput(f.SumKpi, f.EmpA, 250m, null)), UserId, Ct);
        Assert.Equal([100m, 100m, 100m, 400m], Kpi(plan).Department.Quarters);
        Assert.Equal([null, null, null, 250m], Quarters(plan, f.EmpA));
        Assert.False(EmployeePlanService.YearDone(Kpi(plan)));

        plan = await f.Service.SaveCellsAsync(Cells(f, new EmployeePlanCellInput(f.SumKpi, f.EmpB, 150m, null)), UserId, Ct);
        Assert.True(EmployeePlanService.YearDone(Kpi(plan)));
        Assert.False(EmployeePlanService.QuarterDone(Kpi(plan)));

        plan = await f.Service.SaveQuartersAsync(new SaveEmployeePlanQuartersRequest(f.DeptId, 2027,
            [new EmployeePlanQuarterInput(f.SumKpi, f.EmpA, [60m, 60m, 60m, 250m], null), new EmployeePlanQuarterInput(f.SumKpi, f.EmpB, [40m, 40m, 40m, 160m], null)]), UserId, Ct);
        Assert.False(EmployeePlanService.QuarterDone(Kpi(plan)));

        // the typed 160 stays when the year changes to something else, and follows once it is the year again
        plan = await f.Service.SaveCellsAsync(Cells(f, new EmployeePlanCellInput(f.SumKpi, f.EmpB, 160m, null)), UserId, Ct);
        Assert.True(Kpi(plan).Employees.Single(e => e.EmployeeId == f.EmpB).Quarters[3].Value == 160m);
        plan = await f.Service.SaveCellsAsync(Cells(f, new EmployeePlanCellInput(f.SumKpi, f.EmpB, 150m, null)), UserId, Ct);
        Assert.Equal([40m, 40m, 40m, 150m], Quarters(plan, f.EmpB));
        Assert.True(EmployeePlanService.QuarterDone(Kpi(plan)));

        // a stretch ends on its year too, with the same share of the primary number before
        SaveEmployeePlanSecondaryRequest Secondary(decimal year, IReadOnlyList<decimal>? quarters) =>
            new(f.DeptId, 2027, [new EmployeePlanSecondaryInput(f.SumKpi, f.EmpB, year, quarters)]);
        plan = await f.Service.SaveSecondaryAsync(Secondary(15m, null), UserId, Ct);
        Assert.Equal([4m, 4m, 4m, 15m], Kpi(plan).Employees.Single(e => e.EmployeeId == f.EmpB).Secondary!.Quarters);
        await f.Service.SaveSecondaryAsync(Secondary(15m, [0m, 5m, 10m, 15m]), UserId, Ct);
        await Assert.ThrowsAsync<ValidationException>(() => f.Service.SaveSecondaryAsync(Secondary(15m, [0m, 0m, 5m, 10m]), UserId, Ct));
    }

    /// <summary>The result of a balance is the one confirmed on the last day of the quarter, and of the year.</summary>
    [Fact]
    public async Task Get_ABalance_ShowsTheConfirmedBalancesOfLastYear()
    {
        var f = await CreateAsync();
        (await f.Db.KpiDefinitions.SingleAsync(k => k.Id == f.SumKpi)).AggregationType = KpiAggregationType.Balance;
        KpiBalanceSnapshot Balance(Guid employee, DateOnly date, decimal value) => new()
        {
            Id = Guid.NewGuid(),
            EmployeeId = employee,
            KpiDefinitionId = f.SumKpi,
            BusinessDate = date,
            BalanceValue = value,
            Revision = 1,
            SourceReference = "test",
        };
        f.Db.KpiBalanceSnapshots.AddRange(
            Balance(f.EmpA, new DateOnly(2026, 9, 30), 70m), Balance(f.EmpA, new DateOnly(2026, 11, 30), 1m), Balance(f.EmpA, new DateOnly(2026, 12, 31), 90m),
            Balance(f.EmpB, new DateOnly(2026, 12, 31), 30m));
        await f.Db.SaveChangesAsync();
        f.Db.ChangeTracker.Clear();

        var kpi = (await f.Service.GetAsync(f.DeptId, 2027, UserId, Ct)).Kpis.Single(k => k.KpiId == f.SumKpi);

        var own = kpi.Employees.Single(e => e.EmployeeId == f.EmpA).History.Single(h => h.Year == 2026);
        Assert.Equal([null, null, 70m, 90m], own.ActualQuarters);
        Assert.Equal((90m, 120m), (own.Actual, kpi.History.Single(h => h.Year == 2026).Actual));
    }

    /// <summary>A level may be stored under the department's row of the same quarter: the sent plan still reads it as split.</summary>
    [Fact]
    public async Task Get_LevelsStoredByQuarter_AreTheQuartersOfTheEmployee()
    {
        var f = await CreateAsync();
        await f.Service.SaveCellsAsync(
            Cells(f, new EmployeePlanCellInput(f.AvgKpi, f.EmpA, 420m, null), new EmployeePlanCellInput(f.AvgKpi, f.EmpB, 400m, null)), UserId, Ct);
        var rows = await f.Db.TargetAssignments.Where(t => t.KpiDefinitionId == f.AvgKpi).ToListAsync();
        foreach (var row in rows.Where(t => t.EmployeeId != null))
        {
            row.Status = TargetAssignmentStatus.Active;
            if (row.SplitDimension == TargetSplitDimension.Period)
            {
                row.SplitDimension = TargetSplitDimension.Org;
                row.ParentAssignmentId = rows.Single(t => t.DepartmentId == f.DeptId && t.EvaluationPeriodId == row.EvaluationPeriodId).Id;
            }
        }

        await f.Db.SaveChangesAsync();
        f.Db.ChangeTracker.Clear();

        var kpi = (await f.Service.GetAsync(f.DeptId, 2027, UserId, Ct)).Kpis.Single(k => k.KpiId == f.AvgKpi);

        Assert.All(kpi.Employees, e => Assert.All(e.Quarters, q => Assert.Equal(e.EmployeeId == f.EmpA ? 420m : 400m, q.Value)));
        Assert.True(EmployeePlanService.QuarterDone(kpi));

        // changed from Q2 on: still split
        await f.Db.TargetAssignments.Where(t => t.EmployeeId == f.EmpA && t.EvaluationPeriod.Code != "2027-Q1").ForEachAsync(t => t.TargetValue = 410m);
        await f.Db.SaveChangesAsync();
        f.Db.ChangeTracker.Clear();
        kpi = (await f.Service.GetAsync(f.DeptId, 2027, UserId, Ct)).Kpis.Single(k => k.KpiId == f.AvgKpi);
        Assert.Equal([420m, 410m, 410m, 410m], kpi.Employees.Single(e => e.EmployeeId == f.EmpA).Quarters.Select(q => q.Value));
        Assert.True(EmployeePlanService.QuarterDone(kpi));
    }

    [Fact]
    public async Task Get_UnknownOrBranchDepartment_IsNotFound()
    {
        var f = await CreateAsync();
        var branchId = (await f.Db.Departments.SingleAsync(d => d.Code == "EP-B")).Id;

        await Assert.ThrowsAsync<NotFoundException>(() => f.Service.GetAsync(Guid.NewGuid(), 2027, UserId, Ct));
        await Assert.ThrowsAsync<NotFoundException>(() => f.Service.ListAsync(branchId, UserId, Ct));
    }

    [Fact]
    public async Task YearDone_OnlyAssignedEmployeesMustAddUp()
    {
        var f = await CreateAsync();

        // EmpB left empty, then 0: both mean "not assigned"; EmpA alone carries the department number
        var plan = await f.Service.SaveCellsAsync(Cells(f, new EmployeePlanCellInput(f.SumKpi, f.EmpA, 400m, null)), UserId, Ct);
        Assert.True(EmployeePlanService.YearDone(plan.Kpis.Single(k => k.KpiId == f.SumKpi)));

        plan = await f.Service.SaveCellsAsync(Cells(f, new EmployeePlanCellInput(f.SumKpi, f.EmpB, 0m, null)), UserId, Ct);
        Assert.True(EmployeePlanService.YearDone(plan.Kpis.Single(k => k.KpiId == f.SumKpi)));
        Assert.False(EmployeePlanService.QuarterDone(plan.Kpis.Single(k => k.KpiId == f.SumKpi)));
    }

    [Fact]
    public async Task SaveCells_ShortOfTheDepartment_IsSavedAsDraft()
    {
        var f = await CreateAsync();

        var plan = await f.Service.SaveCellsAsync(Cells(f, new EmployeePlanCellInput(f.SumKpi, f.EmpA, 150m, "SUGGESTED"), new EmployeePlanCellInput(f.SumKpi, f.EmpB, 100m, null)), UserId, Ct);

        var sum = plan.Kpis.Single(k => k.KpiId == f.SumKpi);
        Assert.Equal("DRAFT", plan.Status);
        Assert.Equal(new YearPlanValueDto(150m, "SUGGESTED"), sum.Employees.Single(e => e.EmployeeId == f.EmpA).Year);
        Assert.False(EmployeePlanService.YearDone(sum));
        var summary = Assert.Single(await f.Service.ListAsync(f.DeptId, UserId, Ct));
        Assert.Equal((2027, "DRAFT", 0), (summary.Year, summary.Status, summary.YearDone));
    }

    [Fact]
    public async Task SaveCells_PrimaryOverTheDepartment_IsKeptAsADraft()
    {
        var f = await CreateAsync();

        // the over part is only blocked at publish, so numbers can be moved between employees one cell at a time
        var plan = await f.Service.SaveCellsAsync(
            Cells(f, new EmployeePlanCellInput(f.SumKpi, f.EmpA, 300m, null), new EmployeePlanCellInput(f.SumKpi, f.EmpB, 150m, null)), UserId, Ct);

        Assert.Equal(450m, plan.Kpis.Single(k => k.KpiId == f.SumKpi).Employees.Sum(e => e.Year.Value ?? 0m));
    }

    [Fact]
    public async Task SaveSecondary_AddsAStretchOnTop_SplitLikeThePrimaryQuarters()
    {
        var f = await CreateAsync();
        await f.Service.SaveCellsAsync(Cells(f, new EmployeePlanCellInput(f.SumKpi, f.EmpA, 400m, null)), UserId, Ct);
        await f.Service.SaveQuartersAsync(
            new SaveEmployeePlanQuartersRequest(f.DeptId, 2027, [new(f.SumKpi, f.EmpA, [null, 100m, 100m, 100m], null)]), UserId, Ct);
        SaveEmployeePlanSecondaryRequest Secondary(Guid kpi, decimal? year, IReadOnlyList<decimal>? quarters) =>
            new(f.DeptId, 2027, [new EmployeePlanSecondaryInput(kpi, f.EmpA, year, quarters)]);

        var plan = await f.Service.SaveSecondaryAsync(Secondary(f.SumKpi, 30m, null), UserId, Ct);

        var kpi = plan.Kpis.Single(k => k.KpiId == f.SumKpi);
        var secondary = kpi.Employees.Single(e => e.EmployeeId == f.EmpA).Secondary!;
        Assert.Equal(30m, secondary.Year);
        Assert.Equal([0m, 10m, 10m, 10m], secondary.Quarters);
        Assert.Equal(400m, kpi.Employees.Sum(e => e.Year.Value ?? 0m));
        Assert.Equal(5, await f.Db.TargetAssignments.IgnoreQueryFilters().CountAsync(t => t.TargetKind == TargetKinds.Secondary && t.EmployeeId == f.EmpA));

        plan = await f.Service.SaveSecondaryAsync(Secondary(f.SumKpi, 40m, [0m, 0m, 20m, 20m]), UserId, Ct);
        Assert.Equal([0m, 0m, 20m, 20m], plan.Kpis.Single(k => k.KpiId == f.SumKpi).Employees.Single(e => e.EmployeeId == f.EmpA).Secondary!.Quarters);
        await Assert.ThrowsAsync<ValidationException>(() => f.Service.SaveSecondaryAsync(Secondary(f.SumKpi, 40m, [10m, 10m, 10m, 0m]), UserId, Ct));
        await Assert.ThrowsAsync<ValidationException>(() => f.Service.SaveSecondaryAsync(Secondary(f.AvgKpi, 1m, null), UserId, Ct));
        var locked = await Assert.ThrowsAsync<ConflictException>(() => f.Service.SaveSecondaryAsync(Secondary(f.SumKpi, 40m, [10m, 10m, 10m, 10m]), UserId, Ct));
        Assert.Equal(ErrorCodes.PeriodLocked, locked.ErrorCode);
        await Assert.ThrowsAsync<ValidationException>(() => f.Service.SaveSecondaryAsync(
            new SaveEmployeePlanSecondaryRequest(f.DeptId, 2027, [new(f.SumKpi, f.EmpA, 1m, null), new(f.SumKpi, f.EmpA, 2m, null)]), UserId, Ct));

        // no primary target needed: an even split over the open quarters, in whole steps of 10 million VND
        plan = await f.Service.SaveSecondaryAsync(
            new SaveEmployeePlanSecondaryRequest(f.DeptId, 2027, [new(f.SumKpi, f.EmpB, 100_000_000m, null)]), UserId, Ct);
        var other = plan.Kpis.Single(k => k.KpiId == f.SumKpi).Employees.Single(e => e.EmployeeId == f.EmpB).Secondary!;
        Assert.Equal(0m, other.Quarters[0]);
        Assert.Equal(100_000_000m, other.Quarters.Sum(q => q ?? 0m));
        Assert.All(other.Quarters, q => Assert.Equal(0m, q!.Value % 10_000_000m));
        plan = await f.Service.SaveSecondaryAsync(
            new SaveEmployeePlanSecondaryRequest(f.DeptId, 2027, [new(f.SumKpi, f.EmpB, 0m, null)]), UserId, Ct);
        Assert.Null(plan.Kpis.Single(k => k.KpiId == f.SumKpi).Employees.Single(e => e.EmployeeId == f.EmpB).Secondary);

        plan = await f.Service.SaveSecondaryAsync(Secondary(f.SumKpi, null, null), UserId, Ct);
        Assert.Null(plan.Kpis.Single(k => k.KpiId == f.SumKpi).Employees.Single(e => e.EmployeeId == f.EmpA).Secondary);
        Assert.Equal(0, await f.Db.TargetAssignments.IgnoreQueryFilters().CountAsync(t => t.TargetKind == TargetKinds.Secondary));
    }

    [Fact]
    public async Task Delete_AlsoRemovesTheSecondaryTargets()
    {
        var f = await CreateAsync();
        await f.Service.SaveCellsAsync(Cells(f, new EmployeePlanCellInput(f.SumKpi, f.EmpA, 400m, null)), UserId, Ct);
        await f.Service.SaveSecondaryAsync(
            new SaveEmployeePlanSecondaryRequest(f.DeptId, 2027, [new EmployeePlanSecondaryInput(f.SumKpi, f.EmpA, 40m, null)]), UserId, Ct);

        await f.Service.DeleteAsync(f.DeptId, 2027, UserId, Ct);

        Assert.Equal(0, await f.Db.TargetAssignments.IgnoreQueryFilters().CountAsync(t => t.EmployeeId != null));
    }

    [Fact]
    public async Task SaveCells_AverageKpi_KeepsTheYearInEveryQuarter_AndNullRemovesIt()
    {
        var f = await CreateAsync();

        var plan = await f.Service.SaveCellsAsync(Cells(f, new EmployeePlanCellInput(f.AvgKpi, f.EmpA, 4.5m, null)), UserId, Ct);
        var cell = plan.Kpis.Single(k => k.KpiId == f.AvgKpi).Employees.Single(e => e.EmployeeId == f.EmpA);
        Assert.All(cell.Quarters, q => Assert.Equal(4.5m, q.Value));

        plan = await f.Service.SaveCellsAsync(Cells(f, new EmployeePlanCellInput(f.AvgKpi, f.EmpA, null, null)), UserId, Ct);
        cell = plan.Kpis.Single(k => k.KpiId == f.AvgKpi).Employees.Single(e => e.EmployeeId == f.EmpA);
        Assert.Null(cell.Year.Value);
        Assert.All(cell.Quarters, q => Assert.Null(q.Value));
        Assert.Equal(0, await f.Db.TargetAssignments.CountAsync(t => t.EmployeeId == f.EmpA));
    }

    [Fact]
    public async Task SaveCells_Rejections()
    {
        var f = await CreateAsync();

        await Assert.ThrowsAsync<BusinessRuleException>(() => f.Service.SaveCellsAsync(Cells(f, new EmployeePlanCellInput(f.SumKpi, f.Outsider, 10m, null)), UserId, Ct));
        await Assert.ThrowsAsync<ValidationException>(() => f.Service.SaveCellsAsync(Cells(f, new EmployeePlanCellInput(f.SumKpi, f.EmpA, -1m, null)), UserId, Ct));
        await Assert.ThrowsAsync<ValidationException>(() => f.Service.SaveCellsAsync(Cells(f, new EmployeePlanCellInput(f.SumKpi, f.EmpA, 1m, "IMPORTED")), UserId, Ct));
        await Assert.ThrowsAsync<NotFoundException>(() => f.Service.SaveCellsAsync(Cells(f, new EmployeePlanCellInput(Guid.NewGuid(), f.EmpA, 1m, null)), UserId, Ct));
        var closed = await Assert.ThrowsAsync<ConflictException>(() => f.Service.SaveCellsAsync(new SaveEmployeePlanCellsRequest(f.DeptId, 2031, []), UserId, Ct));
        Assert.Equal(ErrorCodes.TargetPeriodNotOpen, closed.ErrorCode);
    }

    [Fact]
    public async Task SaveCells_DepartmentNotPublished_IsTierNotPublished()
    {
        var f = await CreateAsync(TargetAssignmentStatus.Draft);

        var ex = await Assert.ThrowsAsync<ConflictException>(() => f.Service.SaveCellsAsync(Cells(f, new EmployeePlanCellInput(f.SumKpi, f.EmpA, 10m, null)), UserId, Ct));

        Assert.Equal(ErrorCodes.TargetTierNotPublished, ex.ErrorCode);
    }

    [Fact]
    public async Task SaveQuarters_FlexibleUntilPublish_WithLockAndReadinessRules()
    {
        var f = await CreateAsync();
        var notReady = await Assert.ThrowsAsync<ConflictException>(() => f.Service.SaveQuartersAsync(
            new SaveEmployeePlanQuartersRequest(f.DeptId, 2027, [new(f.SumKpi, f.EmpA, [null, 10m, 10m, 10m], null)]), UserId, Ct));
        Assert.Equal(ErrorCodes.TargetQuartersNotReady, notReady.ErrorCode);

        await f.Service.SaveCellsAsync(Cells(f, new EmployeePlanCellInput(f.SumKpi, f.EmpA, 400m, null)), UserId, Ct);
        var locked = await Assert.ThrowsAsync<ConflictException>(() => f.Service.SaveQuartersAsync(
            new SaveEmployeePlanQuartersRequest(f.DeptId, 2027, [new(f.SumKpi, f.EmpA, [100m, 100m, 100m, 100m], null)]), UserId, Ct));
        Assert.Equal(ErrorCodes.PeriodLocked, locked.ErrorCode);
        await Assert.ThrowsAsync<ValidationException>(() => f.Service.SaveQuartersAsync(
            new SaveEmployeePlanQuartersRequest(f.DeptId, 2027, [new(f.AvgKpi, f.EmpA, [null, 1m, 1m, 1m], null)]), UserId, Ct));
        await Assert.ThrowsAsync<ValidationException>(() => f.Service.SaveQuartersAsync(
            new SaveEmployeePlanQuartersRequest(f.DeptId, 2027, [new(f.SumKpi, f.EmpA, [null, 1m, 1m], null)]), UserId, Ct));

        var plan = await f.Service.SaveQuartersAsync(
            new SaveEmployeePlanQuartersRequest(f.DeptId, 2027, [new(f.SumKpi, f.EmpA, [null, 150m, 100m, 100m], [null, "SUGGESTED", null, null])]), UserId, Ct);
        var cell = plan.Kpis.Single(k => k.KpiId == f.SumKpi).Employees.Single(e => e.EmployeeId == f.EmpA);
        Assert.Equal([null, 150m, 100m, 100m], cell.Quarters.Select(q => q.Value).ToList());
        Assert.Equal("SUGGESTED", cell.Quarters[1].Source);
        Assert.False(EmployeePlanService.QuarterDone(plan.Kpis.Single(k => k.KpiId == f.SumKpi)));
    }

    [Fact]
    public async Task Delete_RemovesTheEmployeeSplitAndVersions_KeepsDepartmentNumbers()
    {
        var f = await CreateAsync();
        await f.Service.SaveCellsAsync(Cells(f, new EmployeePlanCellInput(f.AvgKpi, f.EmpA, 3m, null), new EmployeePlanCellInput(f.SumKpi, f.EmpB, 100m, null)), UserId, Ct);
        await f.Service.CreateDraftAsync(new CreateEmployeePlanDraftRequest(f.DeptId, 2027, null, null), UserId, Ct);

        await f.Service.DeleteAsync(f.DeptId, 2027, UserId, Ct);

        Assert.Equal(0, await f.Db.TargetAssignments.CountAsync(t => t.EmployeeId != null));
        Assert.Empty(await f.Service.ListDraftsAsync(f.DeptId, 2027, UserId, Ct));
        Assert.Equal(400m, (await f.Db.TargetAssignments.SingleAsync(t => t.Id == f.SumDeptYear)).TargetValue);
    }

    [Fact]
    public async Task Drafts_CanBeCreatedRenamedReadAndDeleted()
    {
        var f = await CreateAsync();

        var created = await f.Service.CreateDraftAsync(new CreateEmployeePlanDraftRequest(f.DeptId, 2028, null, null), UserId, Ct);
        Assert.StartsWith("Bản nháp ", created.Name);
        Assert.Equal("{}", created.Payload);

        var renamed = await f.Service.UpdateDraftAsync(created.Id, new UpdateEmployeePlanDraftRequest(" Bản A ", "{\"cells\":[]}"), UserId, Ct);
        Assert.Equal(("Bản A", "{\"cells\":[]}"), (renamed.Name, renamed.Payload));
        Assert.Equal("Bản A", (await f.Service.GetDraftAsync(created.Id, UserId, Ct)).Name);

        // a year with only a saved version is a DRAFT in the list
        var summary = (await f.Service.ListAsync(f.DeptId, UserId, Ct)).Single(s => s.Year == 2028);
        Assert.Equal(("DRAFT", 1), (summary.Status, summary.VersionCount));
        Assert.Equal("DRAFT", (await f.Service.GetAsync(f.DeptId, 2028, UserId, Ct)).Status);

        await Assert.ThrowsAsync<ValidationException>(() => f.Service.UpdateDraftAsync(created.Id, new UpdateEmployeePlanDraftRequest(" ", null), UserId, Ct));
        await Assert.ThrowsAsync<ValidationException>(() => f.Service.CreateDraftAsync(new CreateEmployeePlanDraftRequest(f.DeptId, 2028, "x", "[1]"), UserId, Ct));
        await Assert.ThrowsAsync<ValidationException>(() => f.Service.CreateDraftAsync(new CreateEmployeePlanDraftRequest(f.DeptId, 2028, "x", "nope"), UserId, Ct));
        await Assert.ThrowsAsync<ValidationException>(() => f.Service.CreateDraftAsync(new CreateEmployeePlanDraftRequest(f.DeptId, 1999, "x", null), UserId, Ct));
        await Assert.ThrowsAsync<ValidationException>(() => f.Service.CreateDraftAsync(new CreateEmployeePlanDraftRequest(f.DeptId, 2028, new string('x', 121), null), UserId, Ct));

        await f.Service.DeleteDraftAsync(created.Id, UserId, Ct);
        await Assert.ThrowsAsync<NotFoundException>(() => f.Service.GetDraftAsync(created.Id, UserId, Ct));
    }

    [Fact]
    public void DepartmentChanged_NeedsAPreviousValueAndAMismatchedSum()
    {
        static EmployeePlanKpiDto Kpi(decimal? previous, decimal employeeYear) => new(
            Guid.NewGuid(), "K", "K", "VND", "SUM", "HIGHER_BETTER", "G", "G", Guid.NewGuid(), "ACTIVE", "DRAFT",
            new EmployeePlanDepartmentDto(500m, [125m, 125m, 125m, 125m], previous, previous is null ? null : DateTimeOffset.UtcNow),
            [],
            [new EmployeePlanCellDto(Guid.NewGuid(), new YearPlanValueDto(employeeYear, "USER"), [], [])]);

        Assert.True(EmployeePlanService.DepartmentChanged(Kpi(400m, 400m)));
        Assert.False(EmployeePlanService.DepartmentChanged(Kpi(400m, 500m)));
        Assert.False(EmployeePlanService.DepartmentChanged(Kpi(null, 400m)));
    }

    // KPI-CALC Phase 4D: AVG history divides by observations (Denominator), not by stored rows, and the year is built
    // from the year totals rather than averaging the quarter averages.
    [Fact]
    public async Task History_Avg_UsesObservationCounts_AndYearFromTotals()
    {
        var f = await CreateAsync();
        var past = new EvaluationPeriod { Id = Guid.NewGuid(), Code = "2026", Name = "2026", PeriodType = PeriodType.Year, Status = PeriodStatus.Closed, StartDate = new(2026, 1, 1), EndDate = new(2026, 12, 31) };
        var row = new TargetAssignment
        {
            Id = Guid.NewGuid(),
            EmployeeId = f.EmpA,
            KpiDefinitionId = f.AvgKpi,
            EvaluationPeriodId = past.Id,
            TargetValue = 80m,
            Version = 1,
            Status = TargetAssignmentStatus.Active,
            CreatedAt = DateTimeOffset.UtcNow,
            AssignedAt = DateTimeOffset.UtcNow,
        };
        f.Db.EvaluationPeriods.Add(past);
        f.Db.TargetAssignments.Add(row);
        f.Db.ActualProgresses.AddRange(Progress(row.Id, new(2026, 1, 15), 900m, 10m), Progress(row.Id, new(2026, 4, 15), 100m, 2m));
        await f.Db.SaveChangesAsync();

        var plan = await f.Service.GetAsync(f.DeptId, 2027, UserId, Ct);
        var history = plan.Kpis.Single(k => k.KpiId == f.AvgKpi).Employees.Single(e => e.EmployeeId == f.EmpA).History.Single(h => h.Year == 2026);
        Assert.Equal(90m, history.ActualQuarters[0]);
        Assert.Equal(50m, history.ActualQuarters[1]);
        Assert.Equal(83.3333m, history.Actual);
    }

    // P3D-08: CSAT history comes from the ratings; the ledger answers only for the days before the first rating.
    [Fact]
    public async Task History_RatingKpi_ReadsTheRatings_ForTheDepartmentAndEachEmployee()
    {
        var f = await CreateAsync();
        (await f.Db.KpiDefinitions.SingleAsync(k => k.Id == f.AvgKpi)).DataSource = KpiDataSource.ServiceRating;
        var past = new EvaluationPeriod { Id = Guid.NewGuid(), Code = "2026", Name = "2026", PeriodType = PeriodType.Year, Status = PeriodStatus.Closed, StartDate = new(2026, 1, 1), EndDate = new(2026, 12, 31) };
        var row = new TargetAssignment
        {
            Id = Guid.NewGuid(),
            EmployeeId = f.EmpA,
            KpiDefinitionId = f.AvgKpi,
            EvaluationPeriodId = past.Id,
            TargetValue = 4m,
            Version = 1,
            Status = TargetAssignmentStatus.Active,
            CreatedAt = DateTimeOffset.UtcNow,
            AssignedAt = DateTimeOffset.UtcNow,
        };
        f.Db.EvaluationPeriods.Add(past);
        f.Db.TargetAssignments.Add(row);
        f.Db.ActualProgresses.AddRange(Progress(row.Id, new(2026, 1, 15), 5m, null), Progress(row.Id, new(2026, 4, 30), 1m, null));
        f.Db.ServiceRatings.AddRange(TestRatings.Of(f.EmpA, new(2026, 4, 10), 5, 4, 3).Concat(TestRatings.Of(f.EmpB, new(2026, 4, 10), 2)));
        await f.Db.SaveChangesAsync();

        var kpi = (await f.Service.GetAsync(f.DeptId, 2027, UserId, Ct)).Kpis.Single(k => k.KpiId == f.AvgKpi);
        var employee = kpi.Employees.Single(e => e.EmployeeId == f.EmpA).History.Single(h => h.Year == 2026);
        Assert.Equal((5m, 4m, 4.25m), (employee.ActualQuarters[0], employee.ActualQuarters[1], employee.Actual));
        var department = kpi.History.Single(h => h.Year == 2026);
        Assert.Equal((5m, 3.5m, 3.8m), (department.ActualQuarters[0], department.ActualQuarters[1], department.Actual));
    }

    // EX06B: each quarter and the year rebuild their CIF set; the year is not the sum of the quarters.
    [Fact]
    public async Task History_Ex06_QuarterAndYear_AreDistinctCustomers()
    {
        var f = await CreateAsync();
        (await f.Db.KpiDefinitions.SingleAsync(k => k.Id == f.SumKpi)).Code = "KPI_EBANK_ACTIVE";
        var past = new EvaluationPeriod { Id = Guid.NewGuid(), Code = "2026", Name = "2026", PeriodType = PeriodType.Year, Status = PeriodStatus.Closed, StartDate = new(2026, 1, 1), EndDate = new(2026, 12, 31) };
        var row = new TargetAssignment
        {
            Id = Guid.NewGuid(),
            EmployeeId = f.EmpA,
            KpiDefinitionId = f.SumKpi,
            EvaluationPeriodId = past.Id,
            TargetValue = 10m,
            Version = 1,
            Status = TargetAssignmentStatus.Active,
            CreatedAt = DateTimeOffset.UtcNow,
            AssignedAt = DateTimeOffset.UtcNow,
        };
        f.Db.EvaluationPeriods.Add(past);
        f.Db.TargetAssignments.Add(row);
        Ex06TestData.Record(f.Db, row.Id, f.EmpA, "CIF-A", new(2026, 1, 15));
        Ex06TestData.Record(f.Db, row.Id, f.EmpA, "CIF-A", new(2026, 2, 15));
        Ex06TestData.Record(f.Db, row.Id, f.EmpA, "CIF-A", new(2026, 4, 15));
        await f.Db.SaveChangesAsync();

        var plan = await f.Service.GetAsync(f.DeptId, 2027, UserId, Ct);
        var history = plan.Kpis.Single(k => k.KpiId == f.SumKpi).Employees.Single(e => e.EmployeeId == f.EmpA).History.Single(h => h.Year == 2026);
        Assert.Equal(1m, history.ActualQuarters[0]);
        Assert.Equal(1m, history.ActualQuarters[1]);
        Assert.Equal(1m, history.Actual);
    }

    private static ActualProgress Progress(Guid assignmentId, DateOnly date, decimal value, decimal? denominator) => new()
    {
        Id = Guid.NewGuid(),
        TargetAssignmentId = assignmentId,
        ProgressDate = date,
        Value = value,
        Denominator = denominator,
        Status = ActualProgressStatus.Valid,
        UpdatedAt = DateTimeOffset.UtcNow,
    };
}

