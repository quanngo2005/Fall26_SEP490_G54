using G54.BLL.Common.Constants;
using G54.BLL.Common.Exceptions;
using G54.BLL.Common.Extensions;
using G54.BLL.Services;
using G54.DAL.Entities;
using G54.DAL.Uow;
using Microsoft.EntityFrameworkCore;

namespace G54.UnitTests;

/// <summary>`GET year-plan/employees`: the sent targets, the monthly actuals and the secondary targets of each employee.</summary>
public sealed partial class TargetSetupServiceTests
{
    [Fact]
    public async Task GetYearPlanEmployees_GivesTargetsActualsAndSecondaryPerEmployee()
    {
        var f = await CreateAsync();
        var (year, deptA, deptB) = await PublishedPlanAsync(f, false);
        var first = await EmployeeTargetAsync(f, deptA, [60m, 90m, 90m, 120m]);
        var second = await EmployeeTargetAsync(f, deptA, [40m, 60m, 60m, 80m], await NewEmployeeAsync(f, deptA));
        await SecondaryTargetAsync(f, deptA, [0m, 5m, 5m, 10m], TargetAssignmentStatus.Active, second);
        await SecondaryTargetAsync(f, deptB, [1m, 1m, 1m, 1m], TargetAssignmentStatus.Draft);
        await EmployeeMonthAsync(f, first, year, 1, 20m);
        await EmployeeActualAsync(f, first, year, new DateOnly(year, 1, 10), 15m);
        await EmployeeActualAsync(f, first, year, new DateOnly(year, 1, 20), 5m);
        await EmployeeActualAsync(f, first, year, new DateOnly(year, 3, 5), 30m);
        await EmployeeActualAsync(f, first, year, new DateOnly(year, 2, 5), 99m, ActualProgressStatus.Invalid);

        var result = await f.Service.GetYearPlanEmployeesAsync(f.BranchId, year, f.UserId, CancellationToken.None);

        Assert.Equal(year, result.Year);
        Assert.Equal(2, result.Rows.Count); // department B only has a draft
        var a = result.Rows.Single(r => r.EmployeeId == first);
        Assert.Equal((f.NonRatioKpiId, deptA, 360m), (a.KpiId, a.DepartmentId, a.Target));
        Assert.Equal([60m, 90m, 90m, 120m], a.TargetQuarters);
        Assert.Equal(20m, a.TargetMonths[0]);
        Assert.Null(a.TargetMonths[1]);
        Assert.Equal([20m, null, 30m], a.ActualMonths.Take(3));
        Assert.Null(a.Secondary);
        var b = result.Rows.Single(r => r.EmployeeId == second);
        Assert.Equal(("Newcomer", 240m), (b.EmployeeName, b.Target));
        Assert.All(b.ActualMonths, Assert.Null);
        Assert.Equal(20m, b.Secondary!.Year);
        Assert.Equal([0m, 5m, 5m, 10m], b.Secondary.Quarters);
    }

    /// <summary>A balance is shared out too: each month has the last one read, and its targets may hang from the department's row of the period.</summary>
    [Fact]
    public async Task GetYearPlanEmployees_GivesTheBalanceOfEachMonth()
    {
        var f = await CreateAsync();
        var (year, deptA, _) = await PublishedPlanAsync(f, false);
        var employee = await EmployeeTargetAsync(f, deptA, [300m, 320m, 340m, 360m]);
        (await f.Db.KpiDefinitions.SingleAsync(k => k.Id == f.NonRatioKpiId)).AggregationType = KpiAggregationType.Balance;
        var first = await EmployeeQuarterAsync(f, employee, year, 1);
        first.SplitDimension = TargetSplitDimension.Org;
        first.ParentAssignmentId = (await f.Db.TargetAssignments.SingleAsync(t => t.DepartmentId == deptA && t.KpiDefinitionId == f.NonRatioKpiId
            && t.EvaluationPeriodId == first.EvaluationPeriodId)).Id;
        var today = TimeProvider.System.GetBusinessToday();
        f.Db.KpiBalanceSnapshots.Add(new KpiBalanceSnapshot
        {
            Id = Guid.NewGuid(),
            EmployeeId = employee,
            KpiDefinitionId = f.NonRatioKpiId,
            BusinessDate = new DateOnly(year, 1, 31),
            BalanceValue = 310m,
            Revision = 1,
            SourceReference = "test",
        });
        await f.Db.SaveChangesAsync();

        var row = Assert.Single((await f.Service.GetYearPlanEmployeesAsync(f.BranchId, year, f.UserId, CancellationToken.None)).Rows);

        Assert.Equal([300m, 320m, 340m, 360m], row.TargetQuarters);
        Assert.Equal(today > new DateOnly(year, 1, 31) ? 310m : null, row.ActualMonths[0]);
    }

    [Fact]
    public async Task GetYearPlanEmployees_TeamMember_CountsForTheDepartmentOfTheTeam()
    {
        var f = await CreateAsync();
        var (year, deptA, _) = await PublishedPlanAsync(f, false);
        var team = Guid.NewGuid();
        f.Db.Departments.Add(new Department
        {
            Id = team,
            ParentDepartmentId = deptA,
            Code = "TEAM-YP",
            Name = "Team",
            LevelType = DepartmentLevelType.Team,
            LastSyncAt = DateTimeOffset.UtcNow,
            UpdatedAt = DateTimeOffset.UtcNow,
        });
        await f.Db.SaveChangesAsync();
        var member = await EmployeeTargetAsync(f, deptA, [10m, 10m, 10m, 10m], await NewEmployeeAsync(f, team));
        await EmployeeActualAsync(f, member, year, new DateOnly(year, 2, 3), 7m);
        await UnderTeamYearAsync(f, member, team);

        var result = await f.Service.GetYearPlanEmployeesAsync(f.BranchId, year, f.UserId, CancellationToken.None);

        var row = Assert.Single(result.Rows);
        Assert.Equal((deptA, 40m, 7m), (row.DepartmentId, row.Target, row.ActualMonths[1]));
    }

    [Fact]
    public async Task GetYearPlanEmployees_DraftPlanOrNoYear_IsEmpty()
    {
        var f = await CreateAsync();
        var (year, _, _) = await PlanWithQuartersAsync(f, 2028);

        Assert.Empty((await f.Service.GetYearPlanEmployeesAsync(f.BranchId, year, f.UserId, CancellationToken.None)).Rows);
        Assert.Empty((await f.Service.GetYearPlanEmployeesAsync(f.BranchId, 2091, f.UserId, CancellationToken.None)).Rows);
        await Assert.ThrowsAsync<NotFoundException>(() =>
            f.Service.GetYearPlanEmployeesAsync(Guid.NewGuid(), year, f.UserId, CancellationToken.None));
    }

    [Fact]
    public async Task GetYearPlanEmployees_OtherBranch_ThrowsForbidden()
    {
        var f = await CreateAsync();
        var other = new Department { Id = Guid.NewGuid(), Code = "BRANCH-YP", Name = "Other", LevelType = DepartmentLevelType.Branch };
        f.Db.Departments.Add(other);
        await f.Db.SaveChangesAsync();
        var restricted = new TargetSetupService(
            new UnitOfWork(f.Db), new AllocationPermissions(admin: false), new NoOpTargetChangeLogService(), new RecordingNotifier(),
            new NoOpDepartmentService(), new NoOpTargetPlanDraftService());

        await Assert.ThrowsAsync<ForbiddenException>(() =>
            restricted.GetYearPlanEmployeesAsync(other.Id, f.Year, f.UserId, CancellationToken.None));
    }

    /// <summary>A secondary (DM stretch) year with its 4 quarters for one employee of the department.</summary>
    private static async Task SecondaryTargetAsync(
        Fixture f, Guid departmentId, decimal[] quarters, TargetAssignmentStatus status, Guid? employeeId = null)
    {
        var known = await f.Db.TargetAssignments.IgnoreQueryFilters().Select(t => t.Id).ToListAsync();
        await EmployeeTargetAsync(f, departmentId, quarters, employeeId);
        foreach (var row in await f.Db.TargetAssignments.Where(t => !known.Contains(t.Id)).ToListAsync())
        {
            row.TargetKind = TargetKinds.Secondary;
            row.Status = status;
        }

        await f.Db.SaveChangesAsync();
    }

    /// <summary>Puts a year row of the team between the department-year and the employee's year.</summary>
    private static async Task UnderTeamYearAsync(Fixture f, Guid employeeId, Guid teamId)
    {
        var own = await f.Db.TargetAssignments.SingleAsync(t => t.EmployeeId == employeeId && t.SplitDimension == TargetSplitDimension.Org);
        var teamYear = new TargetAssignment
        {
            Id = Guid.NewGuid(),
            ParentAssignmentId = own.ParentAssignmentId,
            DepartmentId = teamId,
            KpiDefinitionId = own.KpiDefinitionId,
            EvaluationPeriodId = own.EvaluationPeriodId,
            SplitDimension = TargetSplitDimension.Org,
            TargetValue = own.TargetValue,
            Version = 1,
            Status = TargetAssignmentStatus.Active,
            EffectiveFrom = own.EffectiveFrom,
        };
        f.Db.TargetAssignments.Add(teamYear);
        own.ParentAssignmentId = teamYear.Id;
        await f.Db.SaveChangesAsync();
    }

    /// <summary>A month row under the employee's quarter.</summary>
    private static async Task EmployeeMonthAsync(Fixture f, Guid employeeId, int year, int month, decimal value)
    {
        var quarter = await EmployeeQuarterAsync(f, employeeId, year, month);
        var period = await f.Db.EvaluationPeriods.SingleAsync(p => p.PeriodType == PeriodType.Month && p.StartDate == new DateOnly(year, month, 1));
        f.Db.TargetAssignments.Add(new TargetAssignment
        {
            Id = Guid.NewGuid(),
            ParentAssignmentId = quarter.Id,
            EmployeeId = employeeId,
            KpiDefinitionId = quarter.KpiDefinitionId,
            EvaluationPeriodId = period.Id,
            SplitDimension = TargetSplitDimension.Period,
            TargetValue = value,
            Version = 1,
            Status = TargetAssignmentStatus.Active,
            EffectiveFrom = period.StartDate,
        });
        await f.Db.SaveChangesAsync();
    }

    private static async Task EmployeeActualAsync(
        Fixture f, Guid employeeId, int year, DateOnly date, decimal value, ActualProgressStatus status = ActualProgressStatus.Valid)
    {
        var quarter = await EmployeeQuarterAsync(f, employeeId, year, date.Month);
        f.Db.ActualProgresses.Add(new ActualProgress
        {
            Id = Guid.NewGuid(),
            TargetAssignmentId = quarter.Id,
            ProgressDate = date,
            Value = value,
            Status = status,
            UpdatedAt = DateTimeOffset.UtcNow,
        });
        await f.Db.SaveChangesAsync();
    }

    private static Task<TargetAssignment> EmployeeQuarterAsync(Fixture f, Guid employeeId, int year, int month) =>
        f.Db.TargetAssignments.SingleAsync(t => t.EmployeeId == employeeId
            && t.EvaluationPeriod.PeriodType == PeriodType.Quarter
            && t.EvaluationPeriod.StartDate == new DateOnly(year, ((month - 1) / 3 * 3) + 1, 1));
}
