using G54.BLL.Common.Exceptions;
using G54.BLL.Dtos.TargetAllocation;
using G54.DAL.Entities;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace G54.UnitTests;

/// <summary>
/// A balance (outstanding loans) of a sent year on 20/11/2026: 100 for everybody at the end of every month, quarter and the
/// year. What moves stays where it went, and a quarter and the year are their last month.
/// </summary>
public sealed class EmployeeBalanceServiceTests : SentYearTests
{
    /// <summary>As the 2027 sample stores it: every period of an employee hangs from the department's row of that period.</summary>
    private async Task LoansAsync(bool byPeriod = false)
    {
        (await db.KpiDefinitions.SingleAsync(k => k.Id == customers.Id)).AggregationType = KpiAggregationType.Balance;
        var rows = await db.TargetAssignments.Where(t => t.KpiDefinitionId == customers.Id).ToListAsync();
        rows.ForEach(r => r.TargetValue = r.EmployeeId is null ? 200m : 100m);
        foreach (var period in byPeriod ? quarters.Concat(months).ToList() : [])
        {
            var above = Row(customers, null, department.Id, period, 200m, null, TargetSplitDimension.Org);
            foreach (var row in rows.Where(r => r.EmployeeId != null && r.EvaluationPeriodId == period.Id))
            {
                row.ParentAssignmentId = above.Id;
                row.SplitDimension = TargetSplitDimension.Org;
            }
        }

        await db.SaveChangesAsync();
        db.ChangeTracker.Clear();
    }

    private decimal[] Levels(Employee employee) =>
        [Value(employee, months[9]), Value(employee, months[10]), Value(employee, months[11]), Value(employee, quarters[3]), Value(employee, year)];

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AMonth_MovesBetweenEmployees_UntilTheEndOfTheYear(bool byPeriod)
    {
        await LoansAsync(byPeriod);

        await ChangeAsync("MONTH", "M11", (giver, 100m, 70m), (colleague, 100m, 130m));
        // the running month waits for the branch manager
        Assert.Equal([100m, 100m, 100m, 100m, 100m], Levels(giver));
        var request = await db.TargetChangeRequests.AsNoTracking().SingleAsync();
        await service.DecideRequestAsync(request.Id, true, null, Guid.NewGuid(), Ct);
        db.ChangeTracker.Clear();

        Assert.Equal([100m, 70m, 70m, 70m, 70m], Levels(giver));
        Assert.Equal([100m, 130m, 130m, 130m, 130m], Levels(colleague));
        var logs = await db.TargetChangeLogs.Where(l => l.EmployeeId == giver.Id).ToListAsync();
        Assert.Equal(["M11", "M12", "YEAR"], logs.Select(l => l.Period).Order());
        Assert.Equal((100m, 70m), (logs.Single(l => l.Period == "YEAR").OldValue, logs.Single(l => l.Period == "YEAR").NewValue));
        await Assert.ThrowsAsync<BusinessRuleException>(() => ChangeAsync("MONTH", "M12", (giver, 70m, 60m)));
        await Assert.ThrowsAsync<ValidationException>(() => ChangeAsync("RATIO", "Q4", (giver, 70m, 60m)));
    }

    /// <summary>A year that was just sent has quarters only: its months run in a straight line from quarter to quarter.</summary>
    [Fact]
    public async Task MonthsWithoutRows_AreOnTheWayToTheirQuarter_AndTakeTheChange()
    {
        await LoansAsync();
        db.RemoveRange(await db.TargetAssignments.Where(t => t.KpiDefinitionId == customers.Id && t.EmployeeId != null && t.EvaluationPeriod.PeriodType == PeriodType.Month).ToListAsync());
        var last = await db.TargetAssignments.Where(t => t.KpiDefinitionId == customers.Id && t.EmployeeId != null
            && (t.EvaluationPeriodId == quarters[3].Id || t.EvaluationPeriodId == year.Id)).ToListAsync();
        last.ForEach(t => t.TargetValue = 130m);
        await db.SaveChangesAsync();
        db.ChangeTracker.Clear();

        var before = (await service.GetAdjustmentAsync(department.Id, 2026, User, Ct)).Kpis.Single(k => k.KpiId == customers.Id).People.Single(p => p.EmployeeId == giver.Id);
        Assert.Equal([100m, 110m, 120m, 130m], before.Months.Skip(8));

        await ChangeAsync("MONTH", "M12", (giver, 130m, 90m), (colleague, 130m, 170m));
        Assert.Equal([110m, 120m, 90m, 90m, 90m], Levels(giver));
        Assert.Equal([110m, 120m, 170m, 170m, 170m], Levels(colleague));
    }

    [Fact]
    public async Task ATeam_TakesTheSameDifference()
    {
        await LoansAsync(true);
        var team = new Department { Id = Guid.NewGuid(), Code = "TO1", Name = "Tổ 1", LevelType = DepartmentLevelType.Team, ParentDepartmentId = department.Id, Status = RecordStatus.Active };
        db.Add(team);
        var deptYear = await db.TargetAssignments.SingleAsync(t => t.DepartmentId == department.Id && t.KpiDefinitionId == customers.Id && t.EvaluationPeriodId == year.Id);
        foreach (var own in await db.TargetAssignments.Where(t => t.EmployeeId == giver.Id && t.KpiDefinitionId == customers.Id).ToListAsync())
        {
            var period = quarters.Concat(months).Append(year).Single(p => p.Id == own.EvaluationPeriodId);
            own.ParentAssignmentId = Row(customers, null, team.Id, period, 100m, period.Id == year.Id ? deptYear : null, TargetSplitDimension.Org).Id;
        }

        await db.SaveChangesAsync();
        db.ChangeTracker.Clear();

        await ChangeAsync("MONTH", "M12", (giver, 100m, 60m), (colleague, 100m, 140m));

        decimal Of(EvaluationPeriod period) => db.TargetAssignments.AsNoTracking().Single(t => t.DepartmentId == team.Id && t.EvaluationPeriodId == period.Id).TargetValue;
        Assert.Equal((100m, 60m, 60m, 60m), (Of(months[10]), Of(months[11]), Of(quarters[3]), Of(year)));
    }

    [Fact]
    public async Task Leaving_HandsOverTheWholeBalance_AlsoOfTheRunningMonth()
    {
        await LoansAsync(true);
        await SetStatusAsync(giver, EmployeeStatus.PendingResignation);
        var transfer = await service.GetTransferAsync(department.Id, 2026, giver.Id, null, null, User, Ct);
        var kpi = transfer.Kpis.Single(k => k.KpiId == customers.Id);
        Assert.Equal("BALANCE", kpi.AggregationType);
        Assert.Equal([0m, 0m], kpi.Keeps);
        Assert.Equal([100m, 100m], kpi.Transfer);

        // it cannot stay behind
        var cardsPart = new EmployeeTransferKpiInput(cards.Id, [new(colleague.Id, [3m, 8m])], null, null);
        Assert.Contains(customers.Code, (await Assert.ThrowsAsync<ValidationException>(() => SaveAsync("LEAVING", 11, cardsPart))).Message);
        await SaveAsync("LEAVING", 11, cardsPart, new EmployeeTransferKpiInput(customers.Id, [new(colleague.Id, [80m, 70m]), new(joiner.Id, [20m, 30m])], null, null));

        Assert.Equal([100m, 0m, 0m, 0m, 0m], Levels(giver));
        Assert.Equal([100m, 180m, 170m, 170m, 170m], Levels(colleague));
        Assert.Equal([0m, 20m, 30m, 30m, 30m], Levels(joiner));
    }

    [Fact]
    public async Task ASecondaryTarget_IsTheOneOfTheLastQuarter_AndGoesWithTheBalance()
    {
        await LoansAsync();
        await ChangeAsync("SECONDARY", "Q4", (giver, 0m, 5m));
        await service.DecideRequestAsync((await db.TargetChangeRequests.AsNoTracking().SingleAsync()).Id, true, null, Guid.NewGuid(), Ct);
        db.ChangeTracker.Clear();
        Assert.Equal([5m, 0m, 0m, 0m, 5m], await SecondaryAsync(giver));

        await SetStatusAsync(giver, EmployeeStatus.PendingResignation);
        var kpi = (await service.GetTransferAsync(department.Id, 2026, giver.Id, 11, "LEAVING", User, Ct)).Kpis.Single(k => k.KpiId == customers.Id);
        Assert.Equal([5m], kpi.SecondaryMoves);
        await service.SaveTransferAsync(
            new SaveEmployeeTransferRequest(department.Id, 2026, giver.Id, 11, "LEAVING", "Nghỉ việc", "MOVE",
            [
                new(cards.Id, [new(colleague.Id, [3m, 8m])], null, null),
                new(customers.Id, [new(colleague.Id, [100m, 100m])], [new(colleague.Id, [5m])], null),
            ]), User, Ct);
        db.ChangeTracker.Clear();

        Assert.Empty(await SecondaryAsync(giver));
        Assert.Equal([5m, 0m, 0m, 0m, 5m], await SecondaryAsync(colleague));
    }

    /// <summary>The year, then the quarters.</summary>
    private async Task<List<decimal>> SecondaryAsync(Employee employee)
    {
        var rows = await db.TargetAssignments.IgnoreQueryFilters().AsNoTracking()
            .Where(t => t.EmployeeId == employee.Id && t.TargetKind == TargetKinds.Secondary).ToListAsync();
        return quarters.Prepend(year).SelectMany(p => rows.Where(r => r.EvaluationPeriodId == p.Id).Select(r => r.TargetValue)).ToList();
    }

    private async Task ChangeAsync(string kind, string period, params (Employee Who, decimal From, decimal To)[] cells)
    {
        await service.ChangeAsync(
            new SaveEmployeeChangesRequest(department.Id, 2026, kind, period, "OTHER", "Đổi khách hàng vay",
                [.. cells.Select(c => new EmployeeChangeCellInput(customers.Id, c.Who.Id, c.From, c.To))]), User, Ct);
        db.ChangeTracker.Clear();
    }

    private Task SaveAsync(string reason, int month, params EmployeeTransferKpiInput[] kpis) =>
        SaveAndClearAsync(new SaveEmployeeTransferRequest(department.Id, 2026, giver.Id, month, reason, "Nghỉ việc", null, kpis));

    private async Task SaveAndClearAsync(SaveEmployeeTransferRequest request)
    {
        try
        {
            await service.SaveTransferAsync(request, User, Ct);
        }
        finally
        {
            db.ChangeTracker.Clear();
        }
    }
}
