using G54.BLL.Common.Constants;
using G54.BLL.Common.Exceptions;
using G54.BLL.Dtos.TargetAllocation;
using G54.BLL.Services;
using G54.DAL.Entities;
using G54.DAL.Uow;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace G54.UnitTests;

/// <summary>
/// Who may hand over what, on 20/11/2026 with two KPIs of 8 a month: someone who stays keeps the running month, someone
/// who leaves hands over everything. The Postgres test covers the writes against the database's own sum rule.
/// </summary>
public sealed class EmployeeTransferServiceTests : SentYearTests
{
    private const string Reassign = EmployeeTransferReasons.Reassign;
    private const string Leaving = EmployeeTransferReasons.Leaving;

    [Fact]
    public async Task Staying_KeepsTheRunningMonth_AndOffersOnlyTheMonthsAhead()
    {
        var transfer = await GetAsync(giver, null, null);

        Assert.Equal(Reassign, transfer.ReasonType);
        Assert.Equal([12], transfer.OpenMonths.Select(m => m.Index));
        Assert.All(transfer.Kpis, k => Assert.Equal(([8m], [8m], [0m]), (k.Current, k.Keeps, k.Transfer), SameNumbers));
        Assert.Equal([Reassign], transfer.Employees.Single(e => e.Id == giver.Id).Reasons);
        var refused = await Assert.ThrowsAsync<ConflictException>(() => SaveAsync(giver, Reassign, 11, null, Split(customers, [(colleague, [1m, 0m])], [1m, 0m])));
        Assert.Equal(ErrorCodes.PeriodLocked, refused.ErrorCode);
    }

    [Fact]
    public async Task Staying_CannotBePassedOffAsLeaving()
    {
        var transfer = await GetAsync(giver, 11, Leaving);
        Assert.Equal(Reassign, transfer.ReasonType);

        foreach (var reason in new[] { Leaving, EmployeeTransferReasons.DepartmentChange })
        {
            var refused = await Assert.ThrowsAsync<ConflictException>(() => SaveAsync(giver, reason, 11, null, Split(customers, [(colleague, [3m, 8m])])));
            Assert.Equal(ErrorCodes.TargetInvalidState, refused.ErrorCode);
        }

        Assert.Empty(notifier.Drafts);
    }

    [Fact]
    public async Task Staying_MovesWhatIsTyped_AlsoToSomeoneNew_AndTellsTheBranchManager()
    {
        await SaveAsync(giver, Reassign, 12, null, Split(customers, [(colleague, [1m]), (joiner, [3m])], [4m]));

        Assert.Equal((4m, 8m, 92m), (Value(giver, months[11]), Value(giver, months[10]), Value(giver, year)));
        Assert.Equal((9m, 97m), (Value(colleague, months[11]), Value(colleague, year)));
        Assert.Equal((3m, 0m, 3m, 3m), (Value(joiner, months[11]), Value(joiner, months[10]), Value(joiner, quarters[3]), Value(joiner, year)));
        // nothing before the quarter they came in: no target to miss
        Assert.False(await db.TargetAssignments.AnyAsync(t => t.EmployeeId == joiner.Id && t.EvaluationPeriodId == quarters[2].Id));
        Assert.Equal(EmployeeTargetAckStatus.Pending, (await db.EmployeeTargetAcks.SingleAsync(a => a.EmployeeId == joiner.Id)).Status);
        var log = await db.TargetChangeLogs.Where(l => l.EmployeeId == joiner.Id).SingleAsync();
        Assert.Equal(("TRANSFER", "M12", 0m, 3m, User, 2026), (log.Basis, log.Period, log.OldValue, log.NewValue, log.ActorId, log.Year));
        Assert.Contains(notifier.Drafts, d => d.RecipientEmployeeId == branchManager.Id && d.Body!.Contains("Chỉ tiêu phòng giữ nguyên"));

        var after = await GetAsync(giver, 12, Reassign);
        var numbers = after.Kpis.Single(k => k.KpiId == customers.Id).People.Single(p => p.EmployeeId == joiner.Id);
        Assert.Equal((3m, null, 0m), (numbers.Year, numbers.Months[8], numbers.Months[10]));
    }

    [Theory]
    [InlineData(9, 9)]
    [InlineData(4, 3)]
    [InlineData(-1, -1)]
    public async Task Staying_WhatMovesMustFit(int moves, int given)
    {
        await Assert.ThrowsAnyAsync<AppException>(() => SaveAsync(giver, Reassign, 12, null, Split(customers, [(colleague, [given])], [moves])));
        Assert.Equal(96m, Value(giver, year));
    }

    [Fact]
    public async Task Staying_NeedsTheTypedNumbers()
    {
        await Assert.ThrowsAsync<ValidationException>(() => SaveAsync(giver, Reassign, 12, null, Split(customers, [(colleague, [1m])])));
    }

    [Fact]
    public async Task SomeoneNew_ReceivesFromTheMonthTheyJoined()
    {
        await SetStatusAsync(giver, EmployeeStatus.PendingResignation);
        var person = await db.Employees.SingleAsync(e => e.Id == joiner.Id);
        person.HireDate = new DateOnly(2026, 12, 1);
        await db.SaveChangesAsync();
        db.ChangeTracker.Clear();

        var refused = await Assert.ThrowsAsync<ValidationException>(() => SaveAsync(giver, Leaving, 11, null,
            Split(customers, [(joiner, [3m, 8m])]), Split(cards, [(colleague, [3m, 8m])])));

        Assert.Contains("tháng 12", refused.Message);
    }

    [Fact]
    public async Task Leaving_KeepsTheAchieved_AndHandsOverEveryKpi()
    {
        await SetStatusAsync(giver, EmployeeStatus.PendingResignation);
        var transfer = await GetAsync(giver, null, null);
        Assert.Equal((Leaving, 11), (transfer.ReasonType, transfer.FromMonth));
        Assert.All(transfer.Kpis, k => Assert.Equal(([8m, 8m], [5m, 0m], [3m, 8m]), (k.Current, k.Keeps, k.Transfer), SameNumbers));

        var refused = await Assert.ThrowsAsync<ValidationException>(() => SaveAsync(giver, Leaving, 11, null, Split(customers, [(colleague, [3m, 8m])])));
        Assert.Contains(cards.Code, refused.Message);

        await SaveAsync(giver, Leaving, 11, null, Split(customers, [(colleague, [3m, 8m])]), Split(cards, [(colleague, [3m, 8m])]));
        Assert.Equal((5m, 0m, 85m), (Value(giver, months[10]), Value(giver, months[11]), Value(giver, year)));
        Assert.Equal((11m, 16m, 107m), (Value(colleague, months[10]), Value(colleague, months[11]), Value(colleague, year)));
    }

    [Fact]
    public async Task SomeoneWhoLeft_StaysInTheYearPage_SoTheDepartmentStillAddsUp()
    {
        await SetStatusAsync(giver, EmployeeStatus.Terminated);
        var plans = new EmployeePlanService(new UnitOfWork(db), db, new AllocationPermissions(admin: true), new NoOpTargetChangeLogService());

        var plan = await plans.GetAsync(department.Id, 2026, User, Ct);

        var kpi = plan.Kpis.Single(k => k.KpiId == customers.Id);
        Assert.Equal(kpi.Department.Year, kpi.Employees.Sum(c => c.Year.Value));
        Assert.Contains(plan.Employees, e => e.Id == giver.Id);
    }

    [Fact]
    public async Task SomeoneNew_WithoutNumbersForTheQuartersBefore_LeavesTheSentPlanDone()
    {
        await SaveAsync(giver, Reassign, 12, null, Split(customers, [(joiner, [4m])], [4m]));
        var plans = new EmployeePlanService(new UnitOfWork(db), db, new AllocationPermissions(admin: true), new NoOpTargetChangeLogService());

        var kpi = (await plans.GetAsync(department.Id, 2026, User, Ct)).Kpis.Single(k => k.KpiId == customers.Id);

        Assert.Null(kpi.Employees.Single(e => e.EmployeeId == joiner.Id).Quarters[0].Value);
        Assert.True(EmployeePlanService.QuarterDone(kpi));
    }

    [Fact]
    public async Task SecondaryTarget_CannotStayWithSomeoneWhoGivesTheKpiAway()
    {
        await AddSecondaryAsync(giver, 4m);
        var kpi = (await GetAsync(giver, null, null)).Kpis.Single(k => k.KpiId == customers.Id);
        Assert.Equal(([4m], [4m]), (kpi.Secondary!, kpi.SecondaryMoves!), SameNumbers2);

        await Assert.ThrowsAsync<ValidationException>(() => SaveAsync(giver, Reassign, 12, null, Split(customers, [(colleague, [4m])], [4m])));
        await SaveAsync(giver, Reassign, 12, "MOVE", Split(customers, [(colleague, [4m])], [4m], [(colleague, [4m])]));

        var left = await db.TargetAssignments.IgnoreQueryFilters().Where(t => t.TargetKind == TargetKinds.Secondary && t.EvaluationPeriodId == year.Id).ToListAsync();
        Assert.Equal((colleague.Id, 4m), Assert.Single(left.Select(t => (t.EmployeeId!.Value, t.TargetValue))));
    }

    [Fact]
    public async Task SecondaryTarget_KeepsWhatTheQuarterAlreadyBroughtOverThePrimary()
    {
        await AddSecondaryAsync(giver, 4m);
        var month = await db.TargetAssignments.SingleAsync(t => t.EmployeeId == giver.Id && t.KpiDefinitionId == customers.Id && t.EvaluationPeriodId == months[9].Id);
        db.Add(new ActualProgress { Id = Guid.NewGuid(), TargetAssignmentId = month.Id, ProgressDate = new DateOnly(2026, 10, 5), Value = 22m, Status = ActualProgressStatus.Valid });
        await db.SaveChangesAsync();
        db.ChangeTracker.Clear();

        // 27 done in the quarter against 24: 3 of the 4 are already there
        var kpi = (await GetAsync(giver, null, null)).Kpis.Single(k => k.KpiId == customers.Id);
        Assert.Equal([1m], kpi.SecondaryMoves);

        await SaveAsync(giver, Reassign, 12, "DROP", Split(customers, [(colleague, [4m])], [4m]));
        var left = await db.TargetAssignments.IgnoreQueryFilters().SingleAsync(t => t.TargetKind == TargetKinds.Secondary && t.EvaluationPeriodId == year.Id);
        Assert.Equal((giver.Id, 3m), (left.EmployeeId!.Value, left.TargetValue));
    }

    [Fact]
    public async Task History_ListsWhoGaveWhatToWhom()
    {
        await SaveAsync(giver, Reassign, 12, null, Split(customers, [(colleague, [4m])], [4m]));

        var entry = Assert.Single(await service.GetTransferHistoryAsync(department.Id, 2026, User, Ct));

        Assert.Equal((giver.Id, Reassign, "Nhận thêm việc"), (entry.FromEmployeeId, entry.ReasonType, entry.Reason));
        Assert.Equal([("NV034", 8m, 4m), ("NV032", 8m, 12m)], entry.Cells.Select(c => (c.EmployeeCode, c.From, c.To)));
        Assert.Empty(await service.GetTransferHistoryAsync(department.Id, 2025, User, Ct));
    }

    // ---------------------------------------------------------------- world

    private Task<EmployeeTransferDto> GetAsync(Employee from, int? month, string? reason) =>
        service.GetTransferAsync(department.Id, 2026, from.Id, month, reason, User, Ct);

    private async Task SaveAsync(Employee from, string reason, int month, string? secondary, params EmployeeTransferKpiInput[] kpis)
    {
        await service.SaveTransferAsync(new SaveEmployeeTransferRequest(department.Id, 2026, from.Id, month, reason, "Nhận thêm việc", secondary, kpis), User, Ct);
        db.ChangeTracker.Clear();
    }

    private static EmployeeTransferKpiInput Split(
        KpiDefinition kpi, (Employee Who, decimal[] Values)[] receivers, decimal[]? moves = null, (Employee Who, decimal[] Values)[]? secondary = null) =>
        new(kpi.Id, Values(receivers), secondary is null ? null : Values(secondary), moves);

    private static List<EmployeeTransferValuesInput> Values((Employee Who, decimal[] Values)[] parts) =>
        parts.Select(p => new EmployeeTransferValuesInput(p.Who.Id, p.Values)).ToList();

    private static bool SameNumbers(
        (IReadOnlyList<decimal>, IReadOnlyList<decimal>, IReadOnlyList<decimal>) a, (IReadOnlyList<decimal>, IReadOnlyList<decimal>, IReadOnlyList<decimal>) b) =>
        a.Item1.SequenceEqual(b.Item1) && a.Item2.SequenceEqual(b.Item2) && a.Item3.SequenceEqual(b.Item3);

    private static bool SameNumbers2((IReadOnlyList<decimal>, IReadOnlyList<decimal>) a, (IReadOnlyList<decimal>, IReadOnlyList<decimal>) b) =>
        a.Item1.SequenceEqual(b.Item1) && a.Item2.SequenceEqual(b.Item2);
}
