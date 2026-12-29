using G54.BLL.Common.Constants;
using G54.BLL.Common.Exceptions;
using G54.BLL.Dtos.TargetAllocation;
using G54.BLL.Services;
using G54.DAL.Entities;
using G54.DAL.Uow;
using Microsoft.EntityFrameworkCore;

namespace G54.UnitTests;

/// <summary>Sending the employees' targets again: someone who left keeps theirs, the months follow, the branch manager is told.</summary>
public sealed partial class TargetSetupServiceTests
{
    private static SaveEmployeeAllocationEmployeeRequest Numbers(Employee employee, params decimal[] quarters) =>
        new(employee.Id, quarters.Sum(), quarters[0], quarters[1], quarters[2], quarters[3]);

    /// <summary>Splits an employee's quarter (0-3) into 3 months.</summary>
    private static async Task<List<EvaluationPeriod>> GiveMonthsAsync(Fixture f, Employee employee, int quarter, params decimal[] values)
    {
        var row = await f.Db.TargetAssignments.SingleAsync(t => t.EmployeeId == employee.Id && t.EvaluationPeriodId == f.QuarterPeriodIds[quarter]);
        var periods = Enumerable.Range(quarter * 3 + 1, 3).Select(m => new EvaluationPeriod
        {
            Id = Guid.NewGuid(),
            Code = $"{f.Year}-{m:00}",
            Name = $"Month {m}",
            ParentPeriodId = f.QuarterPeriodIds[quarter],
            PeriodType = PeriodType.Month,
            StartDate = new DateOnly(f.Year, m, 1),
            EndDate = new DateOnly(f.Year, m, 1).AddMonths(1).AddDays(-1),
            Status = PeriodStatus.Open,
        }).ToList();
        f.Db.EvaluationPeriods.AddRange(periods);
        f.Db.TargetAssignments.AddRange(periods.Select((p, i) => new TargetAssignment
        {
            Id = Guid.NewGuid(),
            ParentAssignmentId = row.Id,
            EmployeeId = employee.Id,
            KpiDefinitionId = row.KpiDefinitionId,
            EvaluationPeriodId = p.Id,
            TargetValue = values[i],
            SplitDimension = TargetSplitDimension.Period,
            Status = TargetAssignmentStatus.Active,
            Version = 1,
            CreatedAt = DateTimeOffset.UtcNow,
            EffectiveFrom = p.StartDate,
        }));
        await f.Db.SaveChangesAsync();
        return periods;
    }

    private static Task<List<decimal>> MonthsInEffectAsync(Fixture f, Employee employee, List<EvaluationPeriod> months)
    {
        var ids = months.Select(m => m.Id).ToList();
        return f.Db.TargetAssignments.AsNoTracking()
            .Where(t => t.EmployeeId == employee.Id && ids.Contains(t.EvaluationPeriodId) && t.Status == TargetAssignmentStatus.Active)
            .OrderBy(t => t.EvaluationPeriod.StartDate).Select(t => t.TargetValue).ToListAsync();
    }

    [Fact]
    public async Task SendingAgain_SomeoneWhoLeftKeepsTheirNumbers()
    {
        var f = await CreateAsync();
        var dept = await CreateDepartmentAsync(f, "DEPT-LEFT");
        var deptYear = await CreateActiveDeptYearAsync(f, dept.Id, 120m, 30m, 30m, 30m, 30m);
        var first = await GiveAsync(f, deptYear, TargetAssignmentStatus.Active, 40m, 10m, 10m, 10m, 10m);
        var second = await GiveAsync(f, deptYear, TargetAssignmentStatus.Active, 40m, 10m, 10m, 10m, 10m);
        var gone = await GiveAsync(f, deptYear, TargetAssignmentStatus.Active, 40m, 10m, 10m, 10m, 10m);
        (await f.Db.Employees.SingleAsync(e => e.Id == gone.Id)).Status = EmployeeStatus.Terminated;
        await f.Db.SaveChangesAsync();
        Task<EmployeeAllocationDto> Send(params SaveEmployeeAllocationEmployeeRequest[] rows) =>
            f.Service.AdjustEmployeeAllocationAsync(deptYear.Id, new AdjustEmployeeAllocationRequest([.. rows], "Chia lại quý 4"), f.UserId, CancellationToken.None);

        var refused = await Assert.ThrowsAsync<BusinessRuleException>(() =>
            Send(Numbers(first, 10m, 10m, 10m, 5m), Numbers(second, 10m, 10m, 10m, 10m), Numbers(gone, 10m, 10m, 10m, 15m)));
        Assert.Equal(ErrorCodes.TargetEmployeeNotEligible, refused.ErrorCode);
        Assert.Contains(gone.EmployeeCode, refused.Message, StringComparison.Ordinal);

        await Send(Numbers(first, 10m, 10m, 10m, 5m), Numbers(second, 10m, 10m, 10m, 15m), Numbers(gone, 10m, 10m, 10m, 10m));

        var years = await f.Db.TargetAssignments.AsNoTracking()
            .Where(t => t.ParentAssignmentId == deptYear.Id && t.EmployeeId != null && t.Status == TargetAssignmentStatus.Active)
            .ToDictionaryAsync(t => t.EmployeeId!.Value);
        Assert.Equal((35m, 45m, 40m), (years[first.Id].TargetValue, years[second.Id].TargetValue, years[gone.Id].TargetValue));
        Assert.Equal((2, 2, 1), (years[first.Id].Version, years[second.Id].Version, years[gone.Id].Version));
        Assert.False(await f.Db.EmployeeTargetAcks.AnyAsync(a => a.EmployeeId == gone.Id));
    }

    [Fact]
    public async Task SendingAgain_TheMonthsFollowTheirQuarter_AndTheBranchManagerIsTold()
    {
        var f = await CreateAsync();
        var dept = await CreateDepartmentAsync(f, "DEPT-MONTHS");
        var deptYear = await CreateActiveDeptYearAsync(f, dept.Id, 480m, 120m, 120m, 120m, 120m);
        var first = await GiveAsync(f, deptYear, TargetAssignmentStatus.Active, 240m, 60m, 60m, 60m, 60m);
        var second = await GiveAsync(f, deptYear, TargetAssignmentStatus.Active, 240m, 60m, 60m, 60m, 60m);
        var third = await GiveMonthsAsync(f, first, 2, 10m, 20m, 30m);
        var fourth = await GiveMonthsAsync(f, first, 3, 30m, 10m, 20m);
        // the first month of the last quarter is locked
        fourth[0].Status = PeriodStatus.Locked;
        var position = new JobPosition { Id = Guid.NewGuid(), Code = JobPositionCodes.BranchManager, Title = "BM", Status = RecordStatus.Active };
        var manager = new Employee { Id = Guid.NewGuid(), EmployeeCode = "BM-1", FullName = "BM", Email = "bm@test.local", DepartmentId = f.BranchId, JobPositionId = position.Id, Status = EmployeeStatus.Active };
        f.Db.AddRange(position, manager);
        await f.Db.SaveChangesAsync();
        var notifier = new RecordingNotifier();
        var service = new TargetSetupService(
            new UnitOfWork(f.Db), new AllocationPermissions(admin: true), new NoOpTargetChangeLogService(), notifier, new NoOpDepartmentService(), new NoOpTargetPlanDraftService());
        Task Send(decimal moved) => service.AdjustEmployeeAllocationAsync(
            deptYear.Id,
            new AdjustEmployeeAllocationRequest([Numbers(first, 60m, 60m, 60m, 60m - moved), Numbers(second, 60m, 60m, 60m, 60m + moved)], "Chuyển khách"),
            f.UserId, CancellationToken.None);

        // the open months of the last quarter hold 30
        var refused = await Assert.ThrowsAsync<ConflictException>(() => Send(40m));
        Assert.Equal(ErrorCodes.PeriodLocked, refused.ErrorCode);
        Assert.Empty(notifier.Drafts);

        await Send(15m);

        Assert.Equal([10m, 20m, 30m], await MonthsInEffectAsync(f, first, third));
        Assert.Equal([30m, 5m, 10m], await MonthsInEffectAsync(f, first, fourth));
        var told = Assert.Single(notifier.Drafts, d => d.RecipientEmployeeId == manager.Id);
        Assert.Equal(("Department DEPT-MONTHS đã điều chỉnh chỉ tiêu nhân viên", NotificationSeverity.Normal), (told.Title, told.Severity));
        Assert.Contains("2 nhân viên có số mới (Chuyển khách)", told.Body, StringComparison.Ordinal);
        Assert.Equal(2, notifier.Drafts.Count(d => d.RecipientEmployeeId != manager.Id));
    }

    /// <summary>A KPI nobody had when the year was sent: given with a reason once another KPI of the department is out.</summary>
    [Fact]
    public async Task SendingAgain_AKpiNobodyHad_IsGivenForTheFirstTime()
    {
        var f = await CreateAsync();
        var dept = await CreateDepartmentAsync(f, "DEPT-FIRST");
        var deptYear = await CreateActiveDeptYearAsync(f, dept.Id, 400m, 100m, 100m, 100m, 100m);
        await AddEligibleEmployeeAsync(f.Db, dept.Id, f.NonRatioKpiId);
        var employee = await f.Db.Employees.FirstAsync(e => e.DepartmentId == dept.Id);
        Task Give(Guid id, decimal year = 400m) => f.Service.AdjustEmployeeAllocationAsync(
            deptYear.Id, new AdjustEmployeeAllocationRequest([new SaveEmployeeAllocationEmployeeRequest(id, year, year - 300m, 100m, 100m, 100m)], "Có người phụ trách"),
            f.UserId, CancellationToken.None);

        // nothing of the department was sent: it goes with the draft
        Assert.Equal(ErrorCodes.TargetInvalidState, (await Assert.ThrowsAsync<ConflictException>(() => Give(employee.Id))).ErrorCode);
        var other = new TargetAssignment { Id = Guid.NewGuid(), DepartmentId = dept.Id, KpiDefinitionId = f.RatioKpiId, EvaluationPeriodId = f.YearPeriodId, SplitDimension = TargetSplitDimension.Org, Status = TargetAssignmentStatus.Active, Version = 1 };
        f.Db.TargetAssignments.AddRange(other, new TargetAssignment { Id = Guid.NewGuid(), ParentAssignmentId = other.Id, EmployeeId = employee.Id, KpiDefinitionId = f.RatioKpiId, EvaluationPeriodId = f.YearPeriodId, SplitDimension = TargetSplitDimension.Org, Status = TargetAssignmentStatus.Active, Version = 1 });
        await f.Db.SaveChangesAsync();

        await Assert.ThrowsAsync<BusinessRuleException>(() => Give(employee.Id, 390m));
        Assert.Equal(ErrorCodes.TargetEmployeeNotEligible, (await Assert.ThrowsAsync<BusinessRuleException>(() => Give(Guid.NewGuid()))).ErrorCode);
        await Give(employee.Id);

        var rows = await f.Db.TargetAssignments.AsNoTracking()
            .Where(t => t.EmployeeId == employee.Id && t.KpiDefinitionId == f.NonRatioKpiId).ToListAsync();
        Assert.Equal([100m, 100m, 100m, 100m, 400m], rows.Select(r => r.TargetValue).Order());
        Assert.All(rows, r => Assert.Equal((TargetAssignmentStatus.Active, 1), (r.Status, r.Version)));
        Assert.Equal(deptYear.Id, rows.Single(r => r.SplitDimension == TargetSplitDimension.Org).ParentAssignmentId);
        Assert.Equal(EmployeeTargetAckStatus.Pending, (await f.Db.EmployeeTargetAcks.AsNoTracking().SingleAsync(a => a.EmployeeId == employee.Id)).Status);
    }

    /// <summary>Employees under two teams: their numbers move between the teams, whose year, quarter and months follow.</summary>
    [Fact]
    public async Task SendingAgain_ThroughTeams_TheTeamRowsAddUpAgain()
    {
        var f = await CreateAsync();
        var dept = await CreateDepartmentAsync(f, "DEPT-TEAMS");
        var deptYear = await CreateActiveDeptYearAsync(f, dept.Id, 240m, 60m, 60m, 60m, 60m);
        var first = await GiveAsync(f, deptYear, TargetAssignmentStatus.Active, 120m, 30m, 30m, 30m, 30m);
        var second = await GiveAsync(f, deptYear, TargetAssignmentStatus.Active, 120m, 30m, 30m, 30m, 30m);
        var months = await GiveMonthsAsync(f, first, 3, 10m, 10m, 10m);
        var teams = new List<TargetAssignment>();
        foreach (var employee in new[] { first, second })
        {
            // the same rows once more for the team, and the employee's year under it
            var rows = await f.Db.TargetAssignments.Where(t => t.EmployeeId == employee.Id).ToListAsync();
            var copies = rows.ToDictionary(r => r.Id, _ => Guid.NewGuid());
            var unit = Guid.NewGuid();
            f.Db.Departments.Add(new Department { Id = unit, Code = $"T-{employee.EmployeeCode}", Name = "Team", ParentDepartmentId = dept.Id, LevelType = DepartmentLevelType.Team, Status = RecordStatus.Active });
            f.Db.TargetAssignments.AddRange(rows.Select(r => new TargetAssignment
            {
                Id = copies[r.Id],
                ParentAssignmentId = copies.GetValueOrDefault(r.ParentAssignmentId!.Value, deptYear.Id),
                DepartmentId = unit,
                KpiDefinitionId = r.KpiDefinitionId,
                EvaluationPeriodId = r.EvaluationPeriodId,
                TargetValue = r.TargetValue,
                SplitDimension = r.SplitDimension,
                Status = r.Status,
                Version = 1,
                EffectiveFrom = r.EffectiveFrom,
            }));
            var year = rows.Single(r => r.ParentAssignmentId == deptYear.Id);
            year.ParentAssignmentId = copies[year.Id];
            teams.Add(new TargetAssignment { Id = copies[year.Id], DepartmentId = unit });
        }

        await f.Db.SaveChangesAsync();
        f.Db.ChangeTracker.Clear();

        await f.Service.AdjustEmployeeAllocationAsync(
            deptYear.Id, new AdjustEmployeeAllocationRequest([Numbers(first, 30m, 30m, 30m, 15m), Numbers(second, 30m, 30m, 30m, 45m)], "Chuyển khách"),
            f.UserId, CancellationToken.None);

        f.Db.ChangeTracker.Clear();
        async Task<List<decimal>> TeamAsync(int i) => await f.Db.TargetAssignments
            .Where(t => t.DepartmentId == teams[i].DepartmentId && t.Status == TargetAssignmentStatus.Active)
            .OrderBy(t => t.EvaluationPeriod.PeriodType == PeriodType.Year ? 0 : t.EvaluationPeriod.PeriodType == PeriodType.Quarter ? 1 : 2)
            .ThenBy(t => t.EvaluationPeriod.StartDate).Select(t => t.TargetValue).ToListAsync();
        Assert.Equal([105m, 30m, 30m, 30m, 15m, 5m, 5m, 5m], await TeamAsync(0));
        Assert.Equal([135m, 30m, 30m, 30m, 45m], await TeamAsync(1));
        Assert.Equal([5m, 5m, 5m], await MonthsInEffectAsync(f, first, months));
        Assert.Equal(teams.Select(t => t.Id).Order(), (await f.Db.TargetAssignments
            .Where(t => t.EmployeeId != null && t.SplitDimension == TargetSplitDimension.Org && t.Status == TargetAssignmentStatus.Active && t.KpiDefinitionId == deptYear.KpiDefinitionId)
            .Select(t => t.ParentAssignmentId!.Value).ToListAsync()).Order());
    }

    [Fact]
    public async Task SendingAgain_ARatioChangesItsOpenMonthsToTheNewLevel()
    {
        var f = await CreateAsync();
        (await f.Db.KpiDefinitions.SingleAsync(k => k.Id == f.NonRatioKpiId)).AggregationType = KpiAggregationType.Ratio;
        var dept = await CreateDepartmentAsync(f, "DEPT-LEVEL");
        var deptYear = await CreateActiveDeptYearAsync(f, dept.Id, 90m, 90m, 90m, 90m, 90m);
        var employee = await GiveAsync(f, deptYear, TargetAssignmentStatus.Active, 90m, 90m, 90m, 90m, 90m);
        var months = await GiveMonthsAsync(f, employee, 3, 90m, 90m, 90m);
        months[0].Status = PeriodStatus.Locked;
        await f.Db.SaveChangesAsync();

        await f.Service.AdjustEmployeeAllocationAsync(
            deptYear.Id,
            new AdjustEmployeeAllocationRequest([new SaveEmployeeAllocationEmployeeRequest(employee.Id, 95m, 95m, 95m, 95m, 95m)], "Nâng mức"),
            f.UserId, CancellationToken.None);

        Assert.Equal([90m, 95m, 95m], await MonthsInEffectAsync(f, employee, months));
    }

    [Fact]
    public async Task Sending_DropsTheDraftOfSomeoneWhoLeft()
    {
        var f = await CreateAsync();
        var dept = await CreateDepartmentAsync(f, "DEPT-DRAFT");
        var deptYear = await CreateActiveDeptYearAsync(f, dept.Id, 40m, 10m, 10m, 10m, 10m);
        var stays = await GiveAsync(f, deptYear, TargetAssignmentStatus.Draft, 40m, 10m, 10m, 10m, 10m);
        var gone = await GiveAsync(f, deptYear, TargetAssignmentStatus.Draft, 20m, 5m, 5m, 5m, 5m);
        (await f.Db.Employees.SingleAsync(e => e.Id == gone.Id)).Status = EmployeeStatus.Terminated;
        await f.Db.SaveChangesAsync();

        var sent = await f.Service.PublishEmployeesAsync(deptYear.Id, f.UserId, CancellationToken.None);

        Assert.Equal((1, 4), (sent.EmployeeYearCount, sent.EmployeeQuarterCount));
        Assert.False(await f.Db.TargetAssignments.AnyAsync(t => t.EmployeeId == gone.Id));
        Assert.Equal(5, await f.Db.TargetAssignments.CountAsync(t => t.EmployeeId == stays.Id && t.Status == TargetAssignmentStatus.Active));
    }
}
