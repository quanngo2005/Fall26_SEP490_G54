using G54.BLL.Common.Constants;
using G54.BLL.Common.Exceptions;
using G54.BLL.Dtos.TargetAllocation;
using G54.BLL.Services;
using G54.DAL.Entities;
using Microsoft.EntityFrameworkCore;

namespace G54.UnitTests;

/// <summary>
/// The target that goes with a work handed over on 20/11/2026: November has begun, so the branch manager answers for it,
/// December changes at once. A target that cannot go stays where it is.
/// </summary>
public sealed class WorkTargetMoveTests : SentYearTests
{
    private static readonly DateOnly November = new(2026, 11, 20), December = new(2026, 12, 1);
    private readonly Guid bm = Guid.NewGuid();

    public WorkTargetMoveTests()
    {
        db.Add(new Account { Id = bm, EmployeeId = branchManager.Id, Username = "bm", PasswordHash = "x" });
        db.SaveChanges();
        db.ChangeTracker.Clear();
    }

    [Fact]
    public async Task TheRunningMonth_WaitsForTheBranch()
    {
        var result = await MoveAsync(November, colleague, 3m);

        Assert.Equal((0, "KPI_NEW_CUST"), (result.Applied.Count, Assert.Single(result.Requested)));
        Assert.Equal((8m, 8m), (Value(giver, months[10]), Value(colleague, months[10])));
        var request = await db.TargetChangeRequests.Include(r => r.Lines).SingleAsync();
        Assert.Equal((TargetChangeKinds.Month, TargetChangeReasons.Reassign, "Bàn giao công việc W-1"), (request.Kind, request.ReasonType, request.Reason));
        Assert.Equal([(8m, 5m), (8m, 11m)], new[] { giver, colleague }.Select(e => request.Lines.Single(l => l.EmployeeId == e.Id)).Select(l => (l.OldValue, l.NewValue)));
        Assert.Equal(NotificationType.TargetChangeRequested, Assert.Single(notifier.Drafts, d => d.RecipientEmployeeId == branchManager.Id).Type);

        // one request per KPI and month: the next work leaves the target alone until it is answered
        db.ChangeTracker.Clear();
        Assert.Empty((await MoveAsync(November, colleague, 1m)).Requested);
        Assert.Single(db.TargetChangeRequests);

        db.ChangeTracker.Clear();
        await service.DecideRequestAsync(request.Id, true, null, bm, Ct);
        Assert.Equal((5m, 11m, 93m), (Value(giver, months[10]), Value(colleague, months[10]), Value(giver, year)));
    }

    [Fact]
    public async Task TheNextMonth_ChangesAtOnce_AndEverybodyIsTold()
    {
        var result = await MoveAsync(December, colleague, 3m, customers, cards);

        Assert.Equal(["KPI_CARD_DEBIT", "KPI_NEW_CUST"], result.Applied.Order());
        Assert.Equal((5m, 11m, 93m, 99m), (Value(giver, months[11]), Value(colleague, months[11]), Value(giver, year), Value(colleague, year)));
        Assert.Empty(db.TargetChangeRequests);
        Assert.Equal(4, await db.TargetChangeLogs.CountAsync(l => l.Period == "M12"));
        Assert.Equal(
            new[] { branchManager.Id, giver.Id, colleague.Id }.Order(), notifier.Drafts.Select(d => d.RecipientEmployeeId).Distinct().Order());
    }

    [Fact]
    public async Task TheBranchManager_DecidesByHandingOver()
    {
        var result = await MoveAsync(November, colleague, 3m, by: bm);

        Assert.Equal(["KPI_NEW_CUST"], result.Applied);
        Assert.Equal((5m, 11m), (Value(giver, months[10]), Value(colleague, months[10])));
        Assert.Empty(db.TargetChangeRequests);
    }

    [Fact]
    public async Task NeverMoreThanTheGiverHas_AlsoToSomeoneWithoutTheKpiYet()
    {
        await MoveAsync(December, joiner, 30m);

        Assert.Equal((0m, 8m), (Value(giver, months[11]), Value(joiner, months[11])));
        db.ChangeTracker.Clear();
        // nothing left to give
        Assert.Empty((await MoveAsync(December, colleague, 1m)).Applied);
    }

    [Theory]
    [InlineData("ratio")]
    [InlineData("other department")]
    [InlineData("locked month")]
    public async Task WhatCannotGo_Stays(string why)
    {
        var to = colleague;
        switch (why)
        {
            case "ratio":
                (await db.KpiDefinitions.SingleAsync(k => k.Id == customers.Id)).AggregationType = KpiAggregationType.Ratio;
                break;
            case "locked month":
                (await db.EvaluationPeriods.SingleAsync(p => p.Id == months[11].Id)).Status = PeriodStatus.Locked;
                break;
            default:
                to = branchManager;
                break;
        }

        await db.SaveChangesAsync();
        db.ChangeTracker.Clear();

        var result = await MoveAsync(December, to, 3m);

        Assert.Equal((0, 0), (result.Applied.Count, result.Requested.Count));
        Assert.Equal(8m, Value(giver, months[11]));
    }

    [Fact]
    public async Task AYearNotSentYet_IsRefused()
    {
        await db.TargetAssignments.Where(t => t.EmployeeId != null).ForEachAsync(t => t.Status = TargetAssignmentStatus.Draft);
        await db.SaveChangesAsync();
        db.ChangeTracker.Clear();

        var refused = await Assert.ThrowsAsync<ConflictException>(() => MoveAsync(December, colleague, 3m));

        Assert.Equal(ErrorCodes.TargetInvalidState, refused.ErrorCode);
    }

    private Task<EmployeeChangesResultDto> MoveAsync(DateOnly month, Employee to, decimal amount, params KpiDefinition[] kpis) => MoveAsync(month, to, amount, User, kpis);

    private Task<EmployeeChangesResultDto> MoveAsync(DateOnly month, Employee to, decimal amount, Guid by, params KpiDefinition[] kpis) => service.MoveWithWorkAsync(
        new WorkTargetMove(department.Id, month, giver.Id, to.Id, (kpis.Length > 0 ? kpis : [customers]).Select(k => k.Id).ToList(), amount, "Bàn giao công việc W-1"), by, Ct);
}
