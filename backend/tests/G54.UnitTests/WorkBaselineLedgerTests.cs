using G54.BLL.Common;
using G54.BLL.Common.Constants;
using G54.BLL.Common.Exceptions;
using G54.BLL.Common.Extensions;
using G54.BLL.Dtos.Appeal;
using G54.BLL.Dtos.Permission;
using G54.BLL.Dtos.WorkTransaction;
using G54.BLL.Services;
using G54.DAL;
using G54.DAL.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using static G54.UnitTests.KpiCalcPhase3LedgerTests;

namespace G54.UnitTests;

/// <summary>Work Phase 1: how one result reaches the KPI ledger through approval, Core import and appeal.</summary>
public sealed class WorkBaselineLedgerTests
{
    private static readonly TimeProvider Clock = new BusinessClockTimeProvider(new(2027, 1, 5));

    private static AppDbContext CreateDb() => new(new DbContextOptionsBuilder<AppDbContext>()
        .UseInMemoryDatabase(Guid.NewGuid().ToString())
        .ConfigureWarnings(w => w.Ignore(InMemoryEventId.TransactionIgnoredWarning)).Options);

    private static async Task<decimal> ActualAsync(AppDbContext db, Guid employeeId) =>
        await db.ActualProgresses.Where(p => p.TargetAssignment.EmployeeId == employeeId).SumAsync(p => p.Value) / Million;

    private static async Task ReconcileFileAsync(AppDbContext db)
    {
        db.ChangeTracker.Clear();
        await new WorkTransactionService(db, Clock).ReconcileBatchAsync(Guid.NewGuid());
        db.ChangeTracker.Clear();
    }

    private static Task<WorkTransactionsDto> AddCodesAsync(AppDbContext db, Work work, params string[] codes)
    {
        db.ChangeTracker.Clear();
        return new WorkTransactionService(db, Clock)
            .AddAsync(work.Id, work.AssigneeEmployeeId, new AddWorkTransactionsRequestDto([.. codes]));
    }

    // A second Sales with the same monthly target and one open Work of the same type.
    private static async Task<Work> AddSecondSalesAsync(AppDbContext db, Work like)
    {
        var first = await db.Employees.AsNoTracking().SingleAsync(e => e.Id == like.AssigneeEmployeeId);
        first.Id = Guid.NewGuid();
        first.EmployeeCode = "maker-b";
        first.Email = "maker-b@x.test";
        db.Employees.Add(first);
        foreach (var target in await db.TargetAssignments.AsNoTracking().ToListAsync())
        {
            target.Id = Guid.NewGuid();
            target.EmployeeId = first.Id;
            db.TargetAssignments.Add(target);
        }

        var work = await db.Works.AsNoTracking().SingleAsync(w => w.Id == like.Id);
        work.Id = Guid.NewGuid();
        work.Code = "WB";
        work.AssigneeEmployeeId = first.Id;
        db.Works.Add(work);
        await db.SaveChangesAsync();
        db.ChangeTracker.Clear();
        return work;
    }

    // W01, W03 · Actual 33; the form sends the result and then the code, the manager approves 50, the file brings the same 50.
    [Fact]
    public async Task T01_ResultWithoutCode_ApprovedThenImported_CountsTwice()
    {
        await using var db = CreateDb();
        var (work, other) = await SeedAsync(db);
        await ImportAsync(db, other, "GN000", 33 * Million, Day);
        await AddCodesAsync(db, other, "GN000");
        Assert.Equal(33m, await ActualAsync(db, work.AssigneeEmployeeId));

        var submission = await SubmitAsync(db, work, Day, amount: 50 * Million);
        await AddCodesAsync(db, work, "GN001");
        await ApproveAsync(db, submission);
        WorkBaseline.Gap("T01 after approval", 83m, 33m, await ActualAsync(db, work.AssigneeEmployeeId));

        await ImportAsync(db, work, "GN001", 50 * Million, Day);
        await ReconcileFileAsync(db);
        WorkBaseline.Gap("T01 after import", 133m, 83m, await ActualAsync(db, work.AssigneeEmployeeId));
    }

    // W01, W05 · three codes of 50 and a result of 150; two codes match before the manager approves.
    [Fact]
    public async Task T02_TwoOfThreeCodesMatched_ThenApproved_AddsTheWholeResult()
    {
        await using var db = CreateDb();
        var (work, _) = await SeedAsync(db);
        var submission = await SubmitAsync(db, work, Day, amount: 150 * Million);
        await AddCodesAsync(db, work, "GN001", "GN002", "GN003");
        await ImportAsync(db, work, "GN001", 50 * Million, Day);
        await ImportAsync(db, work, "GN002", 50 * Million, Day);
        await ReconcileFileAsync(db);
        Assert.Equal(100m, await ActualAsync(db, work.AssigneeEmployeeId));

        await ApproveAsync(db, submission);
        WorkBaseline.Gap("T02 after approval", 250m, 100m, await ActualAsync(db, work.AssigneeEmployeeId));

        await ImportAsync(db, work, "GN003", 50 * Million, Day);
        await ReconcileFileAsync(db);
        WorkBaseline.Gap("T02 after the third code", 300m, 150m, await ActualAsync(db, work.AssigneeEmployeeId));
    }

    // W03 · the code is refused on the second Work, but the result submitted before it still earns the KPI.
    [Fact]
    public async Task T04_CodeHeldByAnotherWork_TheResultIsStillCredited()
    {
        await using var db = CreateDb();
        var (second, first) = await SeedAsync(db);
        await ImportAsync(db, first, "GN001", 50 * Million, Day);
        await AddCodesAsync(db, first, "GN001");

        var submission = await SubmitAsync(db, second, Day, amount: 50 * Million);
        var error = await Assert.ThrowsAsync<BusinessRuleException>(() => AddCodesAsync(db, second, "GN001"));
        Assert.Equal(ErrorCodes.WorkTransactionDuplicate, error.ErrorCode);
        db.ChangeTracker.Clear();
        await ApproveAsync(db, submission);

        Assert.Equal(SubmissionStatus.Approved, (await db.ResultSubmissions.AsNoTracking().SingleAsync()).Status);
        WorkBaseline.Gap("T04", 100m, 50m, await ActualAsync(db, second.AssigneeEmployeeId));
    }

    // W03, W17 · two Sales claim one transaction; Core names the first one.
    [Fact]
    public async Task T05_TwoSalesClaimOneTransaction_BothAreCredited()
    {
        await using var db = CreateDb();
        var (_, workA) = await SeedAsync(db);
        var workB = await AddSecondSalesAsync(db, workA);
        await ImportAsync(db, workA, "GN001", 50 * Million, Day);
        await AddCodesAsync(db, workA, "GN001");

        await ApproveAsync(db, await SubmitAsync(db, workB, Day, amount: 50 * Million));

        Assert.Equal(50m, await ActualAsync(db, workA.AssigneeEmployeeId));
        WorkBaseline.Gap("T05 second Sales", 50m, 0m, await ActualAsync(db, workB.AssigneeEmployeeId));
    }

    // W05 · every code matches and the Work closes, but its submission stays open and nobody can decide it any more.
    [Fact]
    public async Task T07_AllCodesMatched_TheSubmissionStaysOpen()
    {
        await using var db = CreateDb();
        var (work, _) = await SeedAsync(db);
        var submission = await SubmitAsync(db, work, Day, amount: 150 * Million);
        await AddCodesAsync(db, work, "GN001", "GN002", "GN003");
        await ImportAsync(db, work, "GN001", 50 * Million, Day);
        await ImportAsync(db, work, "GN002", 50 * Million, Day);
        await ReconcileFileAsync(db);
        Assert.Equal(WorkStatus.Submitted, (await db.Works.AsNoTracking().SingleAsync(w => w.Id == work.Id)).Status);

        await ImportAsync(db, work, "GN003", 50 * Million, Day);
        await ReconcileFileAsync(db);

        Assert.Equal(150m, await ActualAsync(db, work.AssigneeEmployeeId));
        Assert.Equal(WorkStatus.Done, (await db.Works.AsNoTracking().SingleAsync(w => w.Id == work.Id)).Status);
        WorkBaseline.Gap("T07", SubmissionStatus.Submitted, SubmissionStatus.Approved,
            (await db.ResultSubmissions.AsNoTracking().SingleAsync(s => s.Id == submission)).Status);
        var stuck = await Assert.ThrowsAsync<ConflictException>(() => ApproveAsync(db, submission));
        Assert.Equal(ErrorCodes.VerificationInvalidState, stuck.ErrorCode);
    }

    // P0-2b, W16 · one Work of 200 appealed for December and for the fourth quarter, accepted in one call.
    [Fact]
    public async Task P0_2b_MonthAndQuarterAppealsAcceptedTogether_CountTwice()
    {
        await using var db = CreateDb();
        var (work, _) = await SeedAsync(db);
        var maker = await db.Employees.AsNoTracking().SingleAsync(e => e.Id == work.AssigneeEmployeeId);
        var checkerAccount = await db.Accounts.Select(a => a.Id).SingleAsync();
        (await db.Works.SingleAsync(w => w.Id == work.Id)).TargetValue = 200 * Million;
        var makerAccount = new Account { Id = Guid.NewGuid(), EmployeeId = maker.Id, Username = "maker", PasswordHash = "h", UpdatedAt = DateTimeOffset.UtcNow };
        var profile = new EvaluationProfile
        {
            Id = Guid.NewGuid(),
            JobPositionId = maker.JobPositionId,
            Code = "PROF",
            Name = "PROF",
            Version = 1,
            EffectiveFrom = new(2026, 1, 1),
            Status = EvaluationProfileStatus.Active,
            UpdatedAt = DateTimeOffset.UtcNow,
        };
        db.AddRange(makerAccount, profile);
        var periods = await db.EvaluationPeriods
            .Where(p => p.StartDate.Year == 2026 && p.PeriodType != PeriodType.Year).Select(p => p.Id).ToListAsync();
        var evaluations = periods.Select(periodId => new PerformanceEvaluation
        {
            Id = Guid.NewGuid(),
            EmployeeId = maker.Id,
            EvaluationPeriodId = periodId,
            EvaluationProfileId = profile.Id,
            DepartmentId = maker.DepartmentId,
            Status = PerformanceEvaluationStatus.Draft,
            UpdatedAt = DateTimeOffset.UtcNow,
        }).ToList();
        db.AddRange(evaluations);
        await db.SaveChangesAsync();
        db.ChangeTracker.Clear();

        var service = new AppealService(
            db,
            new FakePermissionService(null, new UserPermissionDto("verification", "decide", "All")),
            new StorageService(new ConfigurationBuilder().Build(), NullLogger<StorageService>.Instance),
            NullLogger<AppealService>.Instance,
            Clock,
            Options.Create(new SystemParametersOptions()));
        foreach (var evaluation in evaluations)
        {
            var appeal = await service.CreateEvaluationAppealAsync(evaluation.Id, makerAccount.Id,
                new CreateEvaluationAppealRequestDto { AppealType = AppealTypes.Work, WorkId = work.Id, Reason = "Core chưa có giao dịch 200 triệu" });
            await service.DmReviewAppealAsync(appeal.Id, checkerAccount, new DmReviewAppealRequestDto { Action = DmAppealActions.Forward });
        }

        db.ChangeTracker.Clear();
        var result = await service.SubmitWorkAppealsToHeadOfficeAsync(checkerAccount, new SubmitWorkAppealsToHeadOfficeRequestDto());

        Assert.Equal(2, result.ProcessedCount);
        WorkBaseline.Gap("P0-2b invented Core rows", 2, 0, await db.ImportedTransactions.CountAsync(t => t.TransactionCode.StartsWith("HO-")));
        WorkBaseline.Gap("P0-2b", 400m, 0m, await ActualAsync(db, maker.Id));
    }

    // P0-10c · a CASA decrease with a referrer throws outside AppException, so the valid code after it is never reconciled.
    [Fact]
    public async Task P0_10c_NegativeCasaWithReferrer_StopsTheWholeBatch()
    {
        await using var db = CreateDb();
        var (casa, other) = await SeedAsync(db);
        (await db.KpiDefinitions.SingleAsync()).AllowsNegativeActual = true;
        await db.SaveChangesAsync();
        await AddCodesAsync(db, casa, "GN001");
        await AddCodesAsync(db, other, "GN002");
        await ImportAsync(db, casa, "GN001", -20 * Million, Day);
        (await db.ImportedTransactions.SingleAsync()).ReferEmployeeCode = "checker";
        await db.SaveChangesAsync();
        await ImportAsync(db, other, "GN002", 50 * Million, Day);

        var error = await Record.ExceptionAsync(() => ReconcileFileAsync(db));

        WorkBaseline.Gap("P0-10c exception", typeof(ArgumentOutOfRangeException), null, error?.GetType());
        db.ChangeTracker.Clear();
        // The processor keeps 70 % of -20; the referrer has no target, so the other 30 % is not credited: -14 + 50.
        WorkBaseline.Gap("P0-10c", 0m, 36m, await ActualAsync(db, casa.AssigneeEmployeeId));
    }
}
