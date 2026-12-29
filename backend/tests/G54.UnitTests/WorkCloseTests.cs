using System.Text.Json;
using G54.BLL.Common;
using G54.BLL.Common.Constants;
using G54.BLL.Common.Exceptions;
using G54.BLL.Common.Extensions;
using G54.BLL.Dtos.Work;
using G54.BLL.Dtos.WorkTransaction;
using G54.BLL.Services;
using G54.DAL;
using G54.DAL.Entities;
using G54.DAL.Uow;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using static G54.UnitTests.KpiCalcPhase3LedgerTests;
using static G54.UnitTests.WorkBaselineLedgerTests;

namespace G54.UnitTests;

/// <summary>The assignee ends their own work with an outcome (docs/api/WORK_LIFECYCLE_CONTRACT.md §6).</summary>
public sealed class WorkCloseTests
{
    private static readonly DateOnly Sent = new(2026, 12, 9);
    private static readonly DateOnly SentLater = new(2026, 12, 11);
    private static readonly DateOnly Closed = new(2027, 1, 5);

    // GetUtcNow stays real under the business clock, so the days of a result need their own clock.
    private sealed class On(DateOnly day) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => new(day, new TimeOnly(3, 0), TimeSpan.Zero);
    }

    private static WorkService Works(AppDbContext db) => new(
        db,
        new UnitOfWork(db),
        NullLogger<WorkService>.Instance,
        new On(Closed),
        new FakePermissionService("All"),
        new RecordingNotifier(),
        Options.Create(new SystemParametersOptions()));

    private static WorkStatusDto Outcome(string outcome, string status, string? reason = "Lý do", params Guid[] mistaken) =>
        new() { Status = status, Outcome = outcome, Reason = reason, MistakenTransactionIds = mistaken };

    private static Task<WorkDetailDto> CloseAsync(AppDbContext db, Work work, WorkStatusDto request, Guid? actor = null)
    {
        db.ChangeTracker.Clear();
        return Works(db).ChangeStatusAsync(work.Id, actor ?? work.AssigneeEmployeeId, request);
    }

    private static async Task<Guid> SendCodeAsync(AppDbContext db, Work work, string code, DateOnly day)
    {
        db.ChangeTracker.Clear();
        await new WorkTransactionService(db, new On(day))
            .AddAsync(work.Id, work.AssigneeEmployeeId, new AddWorkTransactionsRequestDto([code]));
        return await db.WorkTransactions.Where(t => t.TransactionCode == code && t.WorkId == work.Id).Select(t => t.Id).SingleAsync();
    }

    private static async Task<DateOnly?> CompletedOnAsync(AppDbContext db, Work work) =>
        (await db.Works.AsNoTracking().SingleAsync(w => w.Id == work.Id)).CompletedAt is { } at
            ? DateOnly.FromDateTime(at.ToOffset(TimeSpan.FromHours(7)).DateTime)
            : null;

    private static async Task SetAsync(AppDbContext db, Work work, Action<Work> change)
    {
        db.ChangeTracker.Clear();
        change(db.Works.Single(w => w.Id == work.Id));
        await db.SaveChangesAsync();
    }

    [Theory]
    [InlineData("SUCCESS", "DONE", "CLOSED")]
    [InlineData("REFUSED", "DONE", "CLOSED")]
    [InlineData("UNREACHABLE", "CANCELLED", "STOPPED")]
    [InlineData("NOT_ELIGIBLE", "CANCELLED", "STOPPED")]
    [InlineData("DISCONTINUED", "CANCELLED", "STOPPED")]
    [InlineData("CREATED_BY_MISTAKE", "CANCELLED", "STOPPED")]
    public async Task Assignee_EndsTheWork_WithoutTheManager(string outcome, string status, string action)
    {
        await using var db = CreateDb();
        var (work, _) = await SeedAsync(db);

        var detail = await CloseAsync(db, work, Outcome(outcome, status) with { ReasonCode = "PHONE" });

        Assert.Equal((status, outcome, false), (detail.Status, detail.Outcome, detail.CanClose));
        Assert.Equal(Closed, await CompletedOnAsync(db, work));
        var activity = await db.WorkActivities.AsNoTracking().SingleAsync(a => a.WorkId == work.Id && a.Action == action);
        Assert.Equal(work.AssigneeEmployeeId, activity.ActorEmployeeId);
        using var recorded = JsonDocument.Parse(activity.Detail!);
        Assert.Equal(outcome, recorded.RootElement.GetProperty("outcome").GetString());
        Assert.Equal("PHONE", recorded.RootElement.GetProperty("reasonCode").GetString());
        Assert.Equal("Lý do", recorded.RootElement.GetProperty("reason").GetString());
    }

    [Theory]
    [InlineData("SUCCESS", "CANCELLED", "x")]
    [InlineData("UNREACHABLE", "DONE", "x")]
    [InlineData("WON", "DONE", "x")]
    [InlineData("UNREACHABLE", "CANCELLED", null)]
    public async Task OutcomeThatDoesNotFitTheRequest_IsRefused(string outcome, string status, string? reason)
    {
        await using var db = CreateDb();
        var (work, _) = await SeedAsync(db);

        await Assert.ThrowsAsync<ValidationException>(() => CloseAsync(db, work, Outcome(outcome, status, reason)));

        Assert.Null((await db.Works.AsNoTracking().SingleAsync(w => w.Id == work.Id)).Outcome);
    }

    [Fact]
    public async Task ReasonCodeTooLong_OrMistakenCodesWithoutAnOutcome_IsRefused()
    {
        await using var db = CreateDb();
        var (work, _) = await SeedAsync(db);

        await Assert.ThrowsAsync<ValidationException>(
            () => CloseAsync(db, work, Outcome("SUCCESS", "DONE") with { ReasonCode = new string('x', 51) }));
        await Assert.ThrowsAsync<ValidationException>(
            () => CloseAsync(db, work, new WorkStatusDto { Status = "IN_PROGRESS", MistakenTransactionIds = [Guid.NewGuid()] }));
    }

    [Fact]
    public async Task ClosedWork_CannotBeClosedAgain()
    {
        await using var db = CreateDb();
        var (work, _) = await SeedAsync(db);
        await CloseAsync(db, work, Outcome("REFUSED", "DONE"));

        var error = await Assert.ThrowsAsync<ConflictException>(() => CloseAsync(db, work, Outcome("DISCONTINUED", "CANCELLED")));

        Assert.Equal(ErrorCodes.WorkInvalidState, error.ErrorCode);
    }

    [Fact]
    public async Task SubmissionStillWaiting_MustBeWithdrawnFirst()
    {
        await using var db = CreateDb();
        var (work, _) = await SeedAsync(db);
        var submission = await SubmitAsync(db, work, Day);

        var error = await Assert.ThrowsAsync<BusinessRuleException>(() => CloseAsync(db, work, Outcome("REFUSED", "DONE")));

        Assert.Equal((ErrorCodes.WorkSubmissionPending, 409), (error.ErrorCode, error.StatusCode));
        Assert.Equal(SubmissionStatus.Submitted, (await db.ResultSubmissions.AsNoTracking().SingleAsync(s => s.Id == submission)).Status);
    }

    [Fact]
    public async Task SubmissionSentBackForMoreInformation_IsWithdrawnWithTheWork()
    {
        await using var db = CreateDb();
        var (work, _) = await SeedAsync(db);
        var submission = await SubmitAsync(db, work, Day);
        db.ChangeTracker.Clear();
        (await db.ResultSubmissions.SingleAsync(s => s.Id == submission)).Status = SubmissionStatus.UnderReview;
        await db.SaveChangesAsync();

        await CloseAsync(db, work, Outcome("REFUSED", "DONE"));

        Assert.Equal(SubmissionStatus.Withdrawn, (await db.ResultSubmissions.AsNoTracking().SingleAsync(s => s.Id == submission)).Status);
    }

    // The result belongs to the day it was handed in, not the day Core confirmed it.
    [Fact]
    public async Task CompletedAt_IsTheDayTheLastCodeWasSent_NotTheCoreDay()
    {
        await using var db = CreateDb();
        var (work, _) = await SeedAsync(db);
        await SendCodeAsync(db, work, "GN001", Sent);
        await SendCodeAsync(db, work, "GN002", SentLater);
        await ImportAsync(db, work, "GN001", 50 * Million, Day);
        await ImportAsync(db, work, "GN002", 50 * Million, Day);

        await ReconcileFileAsync(db);

        var stored = await db.Works.AsNoTracking().SingleAsync(w => w.Id == work.Id);
        Assert.Equal((WorkStatus.Done, (string?)null), (stored.Status, stored.Outcome));
        Assert.Equal(SentLater, await CompletedOnAsync(db, work));
    }

    [Fact]
    public async Task CompletedAt_IsTheDayOfTheApprovedSubmission()
    {
        await using var db = CreateDb();
        var (work, _) = await SeedAsync(db);
        var submission = await SubmitAsync(db, work, Day);
        db.ChangeTracker.Clear();
        (await db.ResultSubmissions.SingleAsync(s => s.Id == submission)).SubmittedAt = new On(Sent).GetUtcNow();
        await db.SaveChangesAsync();
        db.ChangeTracker.Clear();

        await ApproveAsync(db, submission);

        Assert.Equal(Sent, await CompletedOnAsync(db, work));
    }

    [Fact]
    public async Task CompletedAt_IgnoresACodeEnteredByMistake()
    {
        await using var db = CreateDb();
        var (work, _) = await SeedAsync(db);
        await SendCodeAsync(db, work, "GN001", Sent);
        var mistaken = await SendCodeAsync(db, work, "GN002", SentLater);

        await CloseAsync(db, work, Outcome("SUCCESS", "DONE", mistaken: mistaken));

        Assert.Equal(Sent, await CompletedOnAsync(db, work));
    }

    [Fact]
    public async Task StoppedWork_CountsFromTheDayItWasStopped()
    {
        await using var db = CreateDb();
        var (work, _) = await SeedAsync(db);
        await SendCodeAsync(db, work, "GN001", Sent);

        await CloseAsync(db, work, Outcome("DISCONTINUED", "CANCELLED"));

        Assert.Equal(Closed, await CompletedOnAsync(db, work));
    }

    [Fact]
    public async Task LoanWork_TakingACodeAfterItIsDone_KeepsItsCompletionDay()
    {
        await using var db = CreateDb();
        var (work, _) = await SeedAsync(db, credit: true);
        await SetAsync(db, work, w => (w.Status, w.CompletedAt) = (WorkStatus.Done, new On(Sent).GetUtcNow()));
        await SendCodeAsync(db, work, "GN001", SentLater);
        await ImportAsync(db, work, "GN001", 50 * Million, Day);

        await ReconcileFileAsync(db);

        Assert.Equal(Sent, await CompletedOnAsync(db, work));
    }

    [Fact]
    public async Task RefusedWork_GetsNoKpiWhenCoreArrives_AndTheManagerDecides()
    {
        await using var db = CreateDb();
        var (work, _) = await SeedAsync(db);
        await SendCodeAsync(db, work, "GN001", Sent);
        await CloseAsync(db, work, Outcome("REFUSED", "DONE"));
        await ImportAsync(db, work, "GN001", 50 * Million, Day);

        await ReconcileFileAsync(db);

        Assert.Empty(await db.ActualProgresses.ToListAsync());
        Assert.Equal(
            (TransactionReviewStatus.Waiting, TransactionReviewReason.WorkClosed),
            await db.ImportedTransactions.Select(t => ValueTuple.Create(t.ReviewStatus, t.ReviewReason)).SingleAsync());
    }

    [Fact]
    public async Task MistakenCode_IsNeverMatched_AndCannotBeRemoved()
    {
        await using var db = CreateDb();
        var (work, _) = await SeedAsync(db);
        var mistaken = await SendCodeAsync(db, work, "GN001", Sent);
        await CloseAsync(db, work, Outcome("CREATED_BY_MISTAKE", "CANCELLED", mistaken: mistaken));
        await ImportAsync(db, work, "GN001", 50 * Million, Day);

        await ReconcileFileAsync(db);

        var code = await db.WorkTransactions.AsNoTracking().SingleAsync();
        Assert.Equal(("NOT_MATCHED", WorkTransactionReason.EnteredByMistake), (code.Status, code.Reason));
        Assert.Empty(await db.ActualProgresses.ToListAsync());
        Assert.Null((await db.ImportedTransactions.AsNoTracking().SingleAsync()).ReviewStatus);
        db.ChangeTracker.Clear();
        await Assert.ThrowsAnyAsync<AppException>(
            () => new WorkTransactionService(db, Clock).RemoveAsync(work.Id, mistaken, work.AssigneeEmployeeId));
    }

    [Fact]
    public async Task MistakenCode_OfAnotherWorkOrAlreadyMatched_IsRefused()
    {
        await using var db = CreateDb();
        var (work, other) = await SeedAsync(db);
        var foreign = await SendCodeAsync(db, other, "GN009", Sent);
        await SendCodeAsync(db, work, "GN001", Sent);
        var matched = await SendCodeAsync(db, work, "GN002", Sent);
        await ImportAsync(db, work, "GN002", 50 * Million, Day);
        await ReconcileFileAsync(db);

        await Assert.ThrowsAsync<ValidationException>(() => CloseAsync(db, work, Outcome("REFUSED", "DONE", mistaken: foreign)));
        var error = await Assert.ThrowsAsync<ConflictException>(() => CloseAsync(db, work, Outcome("REFUSED", "DONE", mistaken: matched)));

        Assert.Equal(ErrorCodes.WorkInvalidState, error.ErrorCode);
    }

    // The code goes to the colleague it belongs to, and the row the manager was deciding follows it.
    [Fact]
    public async Task CodeReleasedByMistake_CanBeSentByAnotherWork_AndCredited()
    {
        await using var db = CreateDb();
        var (work, other) = await SeedAsync(db);
        var mistaken = await SendCodeAsync(db, work, "GN001", Sent);
        await CloseAsync(db, work, Outcome("CREATED_BY_MISTAKE", "CANCELLED", mistaken: mistaken));
        await SendCodeAsync(db, other, "GN001", SentLater);
        await SetAsync(db, other, w => w.Status = WorkStatus.Cancelled);
        await ImportAsync(db, other, "GN001", 50 * Million, Day);
        await ReconcileFileAsync(db);

        var account = await db.Accounts.Where(a => a.Username == "checker").Select(a => a.Id).SingleAsync();
        var review = Assert.Single((await TransactionReviewTests.Service(db).ListAsync(account, new())).Items);
        db.ChangeTracker.Clear();
        await TransactionReviewTests.Service(db).ResolveAsync(review.ImportedTransactionId, account, TransactionReviewTests.Credit(other.AssigneeEmployeeId));

        Assert.Equal(50m, await ActualAsync(db, other.AssigneeEmployeeId));
        Assert.Equal(
            WorkTransactionStatus.Matched,
            (await db.WorkTransactions.AsNoTracking().SingleAsync(t => t.WorkId == other.Id)).Status);
    }
}
