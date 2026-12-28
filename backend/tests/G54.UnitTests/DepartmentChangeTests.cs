using G54.BLL.Common;
using G54.BLL.Common.Constants;
using G54.BLL.Common.Exceptions;
using G54.BLL.Dtos.TargetAllocation;
using G54.BLL.Services;
using G54.DAL.Entities;
using G54.DAL.Uow;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace G54.UnitTests;

/// <summary>
/// On 20/11/2026 HR schedules the giver for another department from 01/12: the old manager hands over December, the new
/// one gives December numbers of the same KPI, and November stays where it was worked.
/// </summary>
public sealed class DepartmentChangeTests : SentYearTests
{
    private const string Moving = EmployeeTransferReasons.DepartmentChange;
    private static readonly DateOnly MovesOn = new(2026, 12, 1);
    private static readonly DateTimeOffset AfterTheMove = new(2026, 12, 5, 3, 0, 0, TimeSpan.Zero);
    private readonly Department other;
    private readonly Employee host;

    public DepartmentChangeTests()
    {
        var branchId = department.ParentDepartmentId!.Value;
        other = new Department { Id = Guid.NewGuid(), Code = "PGD-CL", Name = "PGD Cổ Linh", LevelType = DepartmentLevelType.Department, ParentDepartmentId = branchId, Status = RecordStatus.Active };
        host = Person("NV015", other.Id, db.JobPositions.Single(j => j.Code == "SALES"));
        db.AddRange(other, host);
        var branchYear = db.TargetAssignments.Single(t => t.DepartmentId == branchId && t.KpiDefinitionId == customers.Id);
        var otherYear = Row(customers, null, other.Id, year, 96m, branchYear, TargetSplitDimension.Org);
        var own = Row(customers, host.Id, null, year, 96m, otherYear, TargetSplitDimension.Org);
        for (var q = 0; q < 4; q++)
        {
            var quarter = Row(customers, host.Id, null, quarters[q], 24m, own, TargetSplitDimension.Period);
            foreach (var month in months.Skip(q * 3).Take(3))
            {
                Row(customers, host.Id, null, month, 8m, quarter, TargetSplitDimension.Period);
            }
        }

        db.AddRange(
            new EmployeeDepartmentHistory { Id = Guid.NewGuid(), EmployeeId = giver.Id, DepartmentId = department.Id, EffectiveFrom = new DateOnly(2024, 1, 1), EffectiveTo = MovesOn },
            new EmployeeDepartmentHistory { Id = Guid.NewGuid(), EmployeeId = giver.Id, DepartmentId = other.Id, EffectiveFrom = MovesOn });
        db.SaveChanges();
        db.ChangeTracker.Clear();
    }

    [Fact]
    public async Task OnceScheduled_TheMonthsFromThatDayMove_TheRunningMonthStays()
    {
        var transfer = await service.GetTransferAsync(department.Id, 2026, giver.Id, null, null, User, Ct);

        Assert.Equal((Moving, 12), (transfer.ReasonType, transfer.FromMonth));
        Assert.Equal([12], transfer.OpenMonths.Select(m => m.Index));
        Assert.All(transfer.Kpis, k => Assert.Equal((8m, 0m, 8m), (k.Current[0], k.Keeps[0], k.Transfer[0])));
        var person = transfer.Employees.Single(e => e.Id == giver.Id);
        Assert.Equal(("PGD Cổ Linh", MovesOn, true), (person.MovesTo, person.MovesOn, person.Active));
        Assert.Equal([Moving, EmployeeTransferReasons.Reassign], person.Reasons);
        Assert.DoesNotContain(giver.Id, (await service.GetTransferAsync(department.Id, 2026, colleague.Id, null, null, User, Ct)).Kpis.SelectMany(k => k.Receivers).Select(r => r.EmployeeId));

        var refused = await Assert.ThrowsAsync<ConflictException>(() => HandOverAsync(service, 11, [8m, 8m]));
        Assert.Equal(ErrorCodes.PeriodLocked, refused.ErrorCode);
        await HandOverAsync(service, 12, [8m]);

        Assert.Equal((8m, 0m, 88m), (Value(giver, months[10]), Value(giver, months[11]), Value(giver, year)));
        Assert.Equal((16m, 104m), (Value(colleague, months[11]), Value(colleague, year)));
    }

    [Fact]
    public async Task AfterTheMove_TheOldDepartmentStillSeesAndHandsOverTheRest()
    {
        await MoveAsync();
        var late = NewService(admin: true, AfterTheMove);

        var transfer = await late.GetTransferAsync(department.Id, 2026, giver.Id, null, null, User, Ct);
        var person = transfer.Employees.Single(e => e.Id == giver.Id);
        Assert.False(person.Active);
        Assert.Equal([Moving], person.Reasons);
        Assert.All(transfer.Kpis, k => Assert.Equal(8m, k.Transfer[0]));

        await HandOverAsync(late, 12, [8m]);
        Assert.Equal((0m, 88m), (Value(giver, months[11]), Value(giver, year)));

        // the months worked here, with their results, are still in the department's own view
        var november = await late.GetAsync(department.Id, 2026, "M11", User, Ct);
        var cell = november.Kpis.Single(k => k.KpiId == customers.Id).Employees.Single(c => c.EmployeeId == giver.Id);
        Assert.Equal((8m, 5m), (cell.Target, cell.Actual));
        var plans = new EmployeePlanService(new UnitOfWork(db), db, new AllocationPermissions(admin: true), new NoOpTargetChangeLogService(), new FixedTime(AfterTheMove));
        var plan = (await plans.GetAsync(department.Id, 2026, User, Ct)).Kpis.Single(k => k.KpiId == customers.Id);
        Assert.Equal((88m, false), (plan.Employees.Single(e => e.EmployeeId == giver.Id).Year.Value, plan.Employees.Single(e => e.EmployeeId == giver.Id).Responsible));
    }

    [Fact]
    public async Task TheNewDepartment_GivesTheSameKpi_FromTheMonthTheyCome()
    {
        await HandOverAsync(service, 12, [8m]);
        var transfer = await service.GetTransferAsync(other.Id, 2026, host.Id, null, null, User, Ct);
        Assert.Equal(12, transfer.Employees.Single(e => e.Id == giver.Id).JoinedMonth);
        // nothing of the numbers in the other department shows here
        Assert.Null(Assert.Single(transfer.Kpis).People.Single(p => p.EmployeeId == giver.Id).Year);

        await service.SaveTransferAsync(new SaveEmployeeTransferRequest(
            other.Id, 2026, host.Id, 12, EmployeeTransferReasons.Reassign, "Chia lại", null,
            [new EmployeeTransferKpiInput(customers.Id, [new EmployeeTransferValuesInput(giver.Id, [3m])], null, [3m])]), User, Ct);
        db.ChangeTracker.Clear();

        Assert.Empty(await KpisLeftAsync());
        Assert.Equal([3m, 88m], await db.TargetAssignments.Where(t => t.EmployeeId == giver.Id && t.KpiDefinitionId == customers.Id && t.EvaluationPeriodId == year.Id)
            .Select(t => t.TargetValue).OrderBy(v => v).ToListAsync());
        var mine = await MyTargetsAsync();
        var row = Assert.Single(mine.Kpis, r => r.KpiId == customers.Id);
        Assert.Equal((91m, 24m, 19m), (row.Year, row.Q1, row.Q4));
        var plan = KpiMonthPlan.Build(await KpiMonthPlan.Query(db.TargetAssignments, year.StartDate, year.EndDate)
            .Where(t => t.EmployeeId == giver.Id).ToListAsync());
        Assert.Equal([8m, 8m, 3m], plan[(giver.Id, customers.Id)].TakeLast(3).Select(p => p.Target));
    }

    /// <summary>An average is not handed over: the new department gives its own level, which counts from the day of the change.</summary>
    [Fact]
    public async Task TheNewDepartment_GivesItsOwnLevelOfAnAverage_TheTwoAreNeverAdded()
    {
        var rating = Kpi("KPI_CSAT", customers.KpiGroup);
        rating.AggregationType = KpiAggregationType.Avg;
        db.Attach(customers.KpiGroup);
        db.Add(rating);
        var branchYear = Row(rating, null, department.ParentDepartmentId, year, 4.5m, null);
        var oldYear = Row(rating, null, department.Id, year, 4.5m, branchYear, TargetSplitDimension.Org);
        var newYear = Row(rating, null, other.Id, year, 4.8m, branchYear, TargetSplitDimension.Org);
        Row(rating, host.Id, null, year, 4.8m, newYear, TargetSplitDimension.Org);
        var own = Row(rating, giver.Id, null, year, 4.5m, oldYear, TargetSplitDimension.Org);
        quarters.ForEach(q => Row(rating, giver.Id, null, q, 4.5m, own, TargetSplitDimension.Period));
        months.ForEach(m => Row(rating, giver.Id, null, m, 4.5m, own, TargetSplitDimension.Period));
        (await db.JobPositions.Include(j => j.KpiDefinitions).SingleAsync(j => j.Code == "SALES")).KpiDefinitions.Add(rating);
        await db.SaveChangesAsync();
        db.ChangeTracker.Clear();

        var result = await service.ChangeAsync(new SaveEmployeeChangesRequest(
            other.Id, 2026, "RATIO", "Q4", "HANDOVER", "Nhận về phòng", [new EmployeeChangeCellInput(rating.Id, giver.Id, 0m, 4.8m)]), User, Ct);
        db.ChangeTracker.Clear();

        Assert.Equal(["KPI_CSAT"], result.Applied);
        var row = Assert.Single((await MyTargetsAsync()).Kpis, r => r.KpiId == rating.Id);
        Assert.Equal((4.8m, 4.5m, 4.8m), (row.Year, row.Q3, row.Q4));
        Assert.Equal((4.5m, 4.8m), (row.ChangedOldValue, row.ChangedNewValue));
        var plan = KpiMonthPlan.Build(await KpiMonthPlan.Query(db.TargetAssignments, year.StartDate, year.EndDate)
            .Where(t => t.EmployeeId == giver.Id).ToListAsync());
        Assert.Equal([4.5m, 4.5m, 4.8m], plan[(giver.Id, rating.Id)].TakeLast(3).Select(p => p.Target));
        // each department keeps its own level of the person
        Assert.Equal(4.5m, await LevelInAsync(department));
        Assert.Equal(4.8m, await LevelInAsync(other));

        async Task<decimal?> LevelInAsync(Department unit) => (await service.GetAdjustmentAsync(unit.Id, 2026, User, Ct))
            .Kpis.Single(k => k.KpiId == rating.Id).People.Single(p => p.EmployeeId == giver.Id).Year;
    }

    [Fact]
    public async Task TheKpisLeft_CountFromTheDay_AndTheManagersAreTold()
    {
        Assert.Equal(2, (await KpisLeftAsync())[giver.Id]);
        var role = new Role { Id = Guid.NewGuid(), Code = RoleCodes.DeptManager, Name = "DM", Status = RecordStatus.Active };
        var (oldManager, newManager) = (Manager("NV031", department, role), Manager("NV016", other, role));
        await db.SaveChangesAsync();
        var move = new DepartmentMove(giver.Id, giver.EmployeeCode, giver.FullName, department.Id, other.Id, MovesOn);

        await DepartmentHandover.TellManagersAsync(db, notifier, [move, move with { To = department.Id }], Ct);

        var (old, coming) = (Assert.Single(notifier.Drafts, d => d.RecipientEmployeeId == oldManager), Assert.Single(notifier.Drafts, d => d.RecipientEmployeeId == newManager));
        Assert.Contains("PGD Cổ Linh từ 01/12/2026. Còn 2 KPI", old.Body, StringComparison.Ordinal);
        Assert.Equal((NotificationSeverity.Important, department.Id), (old.Severity, old.RelatedId));
        Assert.Contains("chuyển đến từ PGD Hàng Đậu", coming.Body, StringComparison.Ordinal);

        db.ChangeTracker.Clear();
        await HandOverAsync(service, 12, [8m]);
        Assert.Empty(await KpisLeftAsync());
    }

    private async Task<Dictionary<Guid, int>> KpisLeftAsync() => await DepartmentHandover.KpisLeftAsync(
        db, await DepartmentHierarchy.LoadAsync(db.Departments, Ct), new() { [giver.Id] = department.Id }, MovesOn, Ct);

    [Fact]
    public async Task ALockedMonth_LeavesNothingToHandOver()
    {
        (await db.EvaluationPeriods.SingleAsync(p => p.Id == months[11].Id)).Status = PeriodStatus.Locked;
        await db.SaveChangesAsync();

        Assert.Empty(await KpisLeftAsync());
        Assert.Empty((await service.GetTransferAsync(department.Id, 2026, giver.Id, null, null, User, Ct)).OpenMonths);
    }

    [Fact]
    public async Task NextYearsPlan_ListsPeopleWhereTheyWillWork()
    {
        var next = new EvaluationPeriod { Id = Guid.NewGuid(), Code = "2027", Name = "2027", PeriodType = PeriodType.Year, Status = PeriodStatus.Open, StartDate = new(2027, 1, 1), EndDate = new(2027, 12, 31) };
        async Task<List<Guid>> PeopleAsync(Department unit, EvaluationPeriod period) =>
            (await TargetEmployeeEligibility.LoadAsync(new UnitOfWork(db), unit.Id, customers.Id, period, new DateOnly(2026, 11, 20), Ct)).Eligible.Select(e => e.Id).ToList();

        Assert.DoesNotContain(giver.Id, await PeopleAsync(department, next));
        Assert.Contains(giver.Id, await PeopleAsync(other, next));
        // this year: here until the end of November, there from December
        Assert.Contains(giver.Id, await PeopleAsync(department, year));
        Assert.Contains(giver.Id, await PeopleAsync(other, year));
    }

    // ---------------------------------------------------------------- world

    private async Task HandOverAsync(EmployeePeriodService by, int month, decimal[] values)
    {
        await by.SaveTransferAsync(new SaveEmployeeTransferRequest(
            department.Id, 2026, giver.Id, month, Moving, "Chuyển sang PGD Cổ Linh", null,
            [.. new[] { customers, cards }.Select(k => new EmployeeTransferKpiInput(k.Id, [new EmployeeTransferValuesInput(colleague.Id, values)], null))]), User, Ct);
        db.ChangeTracker.Clear();
    }

    /// <summary>What the background sync does on the day.</summary>
    private async Task MoveAsync()
    {
        (await db.Employees.SingleAsync(e => e.Id == giver.Id)).DepartmentId = other.Id;
        await db.SaveChangesAsync();
        db.ChangeTracker.Clear();
    }

    private Guid Manager(string code, Department unit, Role role)
    {
        var manager = Person(code, unit.Id, new JobPosition { Id = Guid.NewGuid(), Code = $"DM-{code}", Title = "DM" });
        var account = new Account { Id = Guid.NewGuid(), EmployeeId = manager.Id, Username = code, PasswordHash = "x" };
        db.AddRange(manager, account, new UserRole { Id = Guid.NewGuid(), AccountId = account.Id, Role = role });
        return manager.Id;
    }

    private Task<MyTargetsDto> MyTargetsAsync() => new MyTargetsService(
        new UnitOfWork(db), new AllocationPermissions(admin: true), new TargetChangeLogService(db, new FixedTime()), new FixedTime(),
        new WeekdayWorkingDayCalendar(), Options.Create(new SystemParametersOptions()), notifier).GetMyTargetsAsync(giver.Id, 2026, Ct);
}
