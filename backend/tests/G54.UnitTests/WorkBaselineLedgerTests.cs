using G54.BLL.Common;
using G54.BLL.Common.Constants;
using G54.BLL.Common.Exceptions;
using G54.BLL.Common.Extensions;
using G54.BLL.Dtos.Appeal;
using G54.BLL.Dtos.Permission;
using G54.BLL.Dtos.Verification;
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
    internal static readonly TimeProvider Clock = new BusinessClockTimeProvider(new(2027, 1, 5));

    internal static AppDbContext CreateDb() => new(new DbContextOptionsBuilder<AppDbContext>()
        .UseInMemoryDatabase(Guid.NewGuid().ToString())
        .ConfigureWarnings(w => w.Ignore(InMemoryEventId.TransactionIgnoredWarning)).Options);

    internal static async Task<decimal> ActualAsync(AppDbContext db, Guid employeeId) =>
        await db.ActualProgresses.Where(p => p.TargetAssignment.EmployeeId == employeeId).SumAsync(p => p.Value) / Million;

    internal static async Task ReconcileFileAsync(AppDbContext db)
    {
        db.ChangeTracker.Clear();
        await new WorkTransactionService(db, Clock).ReconcileBatchAsync(Guid.NewGuid());
        db.ChangeTracker.Clear();
    }

    internal static Task<WorkTransactionsDto> AddCodesAsync(AppDbContext db, Work work, params string[] codes)
    {
        db.ChangeTracker.Clear();
        return new WorkTransactionService(db, Clock)
            .AddAsync(work.Id, work.AssigneeEmployeeId, new AddWorkTransactionsRequestDto([.. codes]));
    }

    private static async Task DecideAsync(AppDbContext db, Guid submissionId, string decision)
    {
        var permissions = new FakePermissionService(null, new UserPermissionDto("verification", "decide", "All"));
        await new VerificationService(db, NullLogger<VerificationService>.Instance, Clock, permissions).SubmitDecisionAsync(
            submissionId,
            await db.Accounts.Select(a => a.Id).SingleAsync(),
            new SubmitVerificationDecisionDto
            {
                Decision = decision,
                Feedback = "Bổ sung chứng từ gốc.",
                ResubmitDeadline = Clock.GetBusinessNow().AddDays(2),
            });
    }

    // A second Sales with the same monthly target and one open Work of the same type.
    internal static async Task<Work> AddSecondSalesAsync(AppDbContext db, Work like)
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
    public async Task T01_ResultWithoutCode_ApprovedThenImported_CountsOnce()
    {
        await using var db = CreateDb();
        var (work, other) = await SeedAsync(db);
        await ImportAsync(db, other, "GN000", 33 * Million, Day);
        await AddCodesAsync(db, other, "GN000");
        Assert.Equal(33m, await ActualAsync(db, work.AssigneeEmployeeId));

        var submission = await SubmitAsync(db, work, Day, amount: 50 * Million);
        await AddCodesAsync(db, work, "GN001");
        await ApproveAsync(db, submission);
        Assert.Equal(33m, await ActualAsync(db, work.AssigneeEmployeeId));

        await ImportAsync(db, work, "GN001", 50 * Million, Day);
        await ReconcileFileAsync(db);
        Assert.Equal(83m, await ActualAsync(db, work.AssigneeEmployeeId));
    }

    // W01, W05 · three codes of 50 and a result of 150; two codes match before the manager approves.
    [Fact]
    public async Task T02_TwoOfThreeCodesMatched_ThenApproved_AddsOnlyCoreAmounts()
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
        Assert.Equal(100m, await ActualAsync(db, work.AssigneeEmployeeId));

        await ImportAsync(db, work, "GN003", 50 * Million, Day);
        await ReconcileFileAsync(db);
        Assert.Equal(150m, await ActualAsync(db, work.AssigneeEmployeeId));
    }

    // W03 · the code is refused on the second Work, and the result submitted before it earns no KPI.
    [Fact]
    public async Task T04_CodeHeldByAnotherWork_TheResultIsNotCredited()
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
        Assert.Equal(50m, await ActualAsync(db, second.AssigneeEmployeeId));
    }

    // W03, W17 · two Sales claim one transaction; Core names the first one.
    [Fact]
    public async Task T05_TwoSalesClaimOneTransaction_OnlyTheOneCoreNamesIsCredited()
    {
        await using var db = CreateDb();
        var (_, workA) = await SeedAsync(db);
        var workB = await AddSecondSalesAsync(db, workA);
        await ImportAsync(db, workA, "GN001", 50 * Million, Day);
        await AddCodesAsync(db, workA, "GN001");

        await ApproveAsync(db, await SubmitAsync(db, workB, Day, amount: 50 * Million));

        Assert.Equal(50m, await ActualAsync(db, workA.AssigneeEmployeeId));
        Assert.Equal(0m, await ActualAsync(db, workB.AssigneeEmployeeId));
    }

    // W05 · every code matches, so the Work and its submission close without a manager decision.
    [Fact]
    public async Task T07_AllCodesMatched_CoreApprovesTheSubmission()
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
        Assert.Equal(SubmissionStatus.Approved, (await db.ResultSubmissions.AsNoTracking().SingleAsync(s => s.Id == submission)).Status);
        Assert.False(await db.Verifications.AnyAsync());
        var closed = await Assert.ThrowsAsync<BusinessRuleException>(() => ApproveAsync(db, submission));
        Assert.Equal(ErrorCodes.EvidenceLocked, closed.ErrorCode);
    }

    // Contract §3.7 · returned on the 10th, 20 million sent and matched on the 11th: KPI +20, the Work still waits for a new dossier.
    [Fact]
    public async Task RejectedWork_TakesACodeAndKpi_ButStaysRejected_UntilANewSubmissionIsApproved()
    {
        await using var db = CreateDb();
        var (work, _) = await SeedAsync(db);
        var returned = await SubmitAsync(db, work, Day);
        await DecideAsync(db, returned, "REJECTED");
        await ImportAsync(db, work, "GN001", 20 * Million, Day);

        var sent = await AddCodesAsync(db, work, "GN001");

        Assert.Equal("REJECTED", sent.WorkStatus);
        Assert.Equal(new WorkKpiStatusDto("CONFIRMED", 1, 1, null), sent.Kpi);
        Assert.Equal(20m, await ActualAsync(db, work.AssigneeEmployeeId));
        Assert.Equal(SubmissionStatus.Rejected, (await db.ResultSubmissions.AsNoTracking().SingleAsync()).Status);

        db.ChangeTracker.Clear();
        var second = await SubmitAsync(db, work, Day);
        await ReconcileFileAsync(db);
        Assert.Equal(second, (await db.WorkTransactions.AsNoTracking().SingleAsync()).SubmissionId);
        Assert.Equal(WorkStatus.Submitted, (await db.Works.AsNoTracking().SingleAsync(w => w.Id == work.Id)).Status);

        await ApproveAsync(db, second);
        Assert.Equal(WorkStatus.Done, (await db.Works.AsNoTracking().SingleAsync(w => w.Id == work.Id)).Status);
        Assert.Equal(20m, await ActualAsync(db, work.AssigneeEmployeeId));
    }

    // W05, contract §3.5 · Core closes the Work, so no open submission is left waiting, also one no code points to.
    [Fact]
    public async Task AllCodesMatched_CoreApprovesEveryOpenSubmission()
    {
        await using var db = CreateDb();
        var (work, _) = await SeedAsync(db);
        var first = await SubmitAsync(db, work, Day);
        await AddCodesAsync(db, work, "GN001");
        await DecideAsync(db, first, "REVISION_REQUIRED");
        db.ChangeTracker.Clear();
        var (withdrawn, rejected) = (Guid.NewGuid(), Guid.NewGuid());
        foreach (var (id, no, status) in new[] { (withdrawn, 2, SubmissionStatus.Withdrawn), (rejected, 3, SubmissionStatus.Rejected) })
        {
            db.ResultSubmissions.Add(new ResultSubmission
            {
                Id = id,
                WorkId = work.Id,
                SubmitterEmployeeId = work.AssigneeEmployeeId,
                SubmissionNo = no,
                Status = status,
                SubmittedAt = DateTimeOffset.UtcNow,
                UpdatedAt = DateTimeOffset.UtcNow,
            });
        }

        await db.SaveChangesAsync();
        db.ChangeTracker.Clear();
        var newest = await SubmitAsync(db, work, Day);
        Assert.Equal(first, (await db.WorkTransactions.AsNoTracking().SingleAsync()).SubmissionId);

        await ImportAsync(db, work, "GN001", 50 * Million, Day);
        await ReconcileFileAsync(db);

        Assert.Equal(WorkStatus.Done, (await db.Works.AsNoTracking().SingleAsync(w => w.Id == work.Id)).Status);
        var statuses = await db.ResultSubmissions.AsNoTracking().ToDictionaryAsync(s => s.Id, s => s.Status);
        Assert.Equal(
            (SubmissionStatus.Approved, SubmissionStatus.Withdrawn, SubmissionStatus.Rejected, SubmissionStatus.Approved),
            (statuses[first], statuses[withdrawn], statuses[rejected], statuses[newest]));
        Assert.Equal(VerificationDecision.NeedMoreInfo, (await db.Verifications.AsNoTracking().SingleAsync()).Decision);
    }

    // W05, contract §3.6 · approved first, matched later.
    [Fact]
    public async Task ApprovedFirst_ThenEveryCodeMatches_TheWorkIsDone()
    {
        await using var db = CreateDb();
        var (work, _) = await SeedAsync(db);
        var submission = await SubmitAsync(db, work, Day);
        await AddCodesAsync(db, work, "GN001");
        await ApproveAsync(db, submission);
        Assert.Equal(WorkStatus.Verified, (await db.Works.AsNoTracking().SingleAsync(w => w.Id == work.Id)).Status);

        await ImportAsync(db, work, "GN001", 50 * Million, Day);
        await ReconcileFileAsync(db);

        Assert.Equal(WorkStatus.Done, (await db.Works.AsNoTracking().SingleAsync(w => w.Id == work.Id)).Status);
        Assert.Equal(50m, await ActualAsync(db, work.AssigneeEmployeeId));
    }

    // Contract §2 · the first matching line decides kpi.status.
    [Theory]
    [InlineData("WAITING_CORE", null)]
    [InlineData("WAITING_CORE", null, "IN_REVIEW")]
    [InlineData("WAITING_CORE", "NO_IMPORT_TIMEOUT", "IN_REVIEW", "NOT_MATCHED:NO_IMPORT_TIMEOUT")]
    [InlineData("PARTIAL", null, "MATCHED", "IN_REVIEW")]
    [InlineData("CONFIRMED", null, "MATCHED", "MATCHED")]
    [InlineData("NEEDS_REVIEW", "PRODUCT_MISMATCH", "MATCHED", "NOT_MATCHED:PRODUCT_MISMATCH")]
    public async Task KpiStatus_IsDerivedFromTheCodes(string status, string? reason, params string[] codes)
    {
        await using var db = CreateDb();
        var (work, _) = await SeedAsync(db);
        foreach (var (code, index) in codes.Select((c, i) => (c.Split(':'), i)))
        {
            db.WorkTransactions.Add(new WorkTransaction
            {
                Id = Guid.NewGuid(),
                WorkId = work.Id,
                TransactionCode = $"GN{index}",
                Status = code[0],
                Reason = code.ElementAtOrDefault(1),
            });
        }

        await db.SaveChangesAsync();

        var kpi = (await new WorkTransactionService(db, Clock).ListAsync(work.Id, work.AssigneeEmployeeId)).Kpi;

        Assert.Equal(new WorkKpiStatusDto(status, codes.Count(c => c == "MATCHED"), codes.Length, reason), kpi);
    }

    [Fact]
    public async Task KpiStatus_IsNotApplicable_WhenCoreFeedsNoKpiOfTheWorkType()
    {
        await using var db = CreateDb();
        var (work, _) = await SeedAsync(db);
        (await db.KpiDefinitions.SingleAsync()).DataSource = KpiDataSource.ServiceRating;
        await db.SaveChangesAsync();

        Assert.Equal("NOT_APPLICABLE", (await new WorkTransactionService(db, Clock).ListAsync(work.Id, work.AssigneeEmployeeId)).Kpi.Status);
    }

    // P0-2b, W16 · one Work of 200 appealed for December and for the fourth quarter, accepted in one call: nothing until
    // Core sends the real row, then 200 once.
    [Fact]
    public async Task P0_2b_MonthAndQuarterAppealsAcceptedTogether_WaitForTheCoreRowAndCountOnce()
    {
        await using var db = CreateDb();
        var (work, _) = await SeedAsync(db);

        var result = await AcceptMonthAndQuarterAppealsAsync(db, work);

        Assert.All(result.Appeals, a => Assert.Equal(("ACCEPTED", "WAITING_CORE", "IN_PROGRESS"), (a.Status, a.CoreStatus, a.WorkStatus)));
        Assert.Empty(await db.ImportedTransactions.ToListAsync());
        Assert.Empty(await db.WorkTransactions.ToListAsync());
        Assert.Equal(0m, await ActualAsync(db, work.AssigneeEmployeeId));

        await AddCodesAsync(db, work, "GN001");
        await ImportAsync(db, work, "GN001", 200 * Million, Day);
        await ReconcileFileAsync(db);
        Assert.Equal(200m, await ActualAsync(db, work.AssigneeEmployeeId));
    }

    // W16 · the code was refused for a wrong CIF that has been corrected since: accepting two appeals credits it once and
    // leaves the Core row as imported.
    [Fact]
    public async Task AcceptingAppeals_RetriesARefusedCodeOnce_AndNeverEditsTheCoreRow()
    {
        await using var db = CreateDb();
        var (work, _) = await SeedAsync(db);
        await SetCifAsync("CIF-WRONG");
        await AddCodesAsync(db, work, "GN001");
        await ImportAsync(db, work, "GN001", 200 * Million, Day);
        (await db.ImportedTransactions.SingleAsync()).CustomerCode = "CIF-CORE";
        await db.SaveChangesAsync();
        await ReconcileFileAsync(db);
        Assert.Equal("CUSTOMER_MISMATCH", (await db.WorkTransactions.AsNoTracking().SingleAsync()).Reason);
        await SetCifAsync("CIF-CORE");

        var result = await AcceptMonthAndQuarterAppealsAsync(db, work);

        Assert.All(result.Appeals, a => Assert.Equal("CONFIRMED", a.CoreStatus));
        Assert.Equal(200m, await ActualAsync(db, work.AssigneeEmployeeId));
        Assert.Single(await db.TransactionEvents.ToListAsync());
        var core = await db.ImportedTransactions.AsNoTracking().SingleAsync();
        Assert.Equal(("GN001", "CIF-CORE", 200 * Million, Day), (core.TransactionCode, core.CustomerCode, core.Amount, core.TransactionDate));

        async Task SetCifAsync(string cif)
        {
            db.ChangeTracker.Clear();
            (await db.Works.SingleAsync(w => w.Id == work.Id)).CustomerCif = cif;
            await db.SaveChangesAsync();
            db.ChangeTracker.Clear();
        }
    }

    private static async Task<HeadOfficeSyncResultDto> AcceptMonthAndQuarterAppealsAsync(AppDbContext db, Work work)
    {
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
            Options.Create(new SystemParametersOptions()),
            workTransactions: new WorkTransactionService(db, Clock));
        foreach (var evaluation in evaluations)
        {
            var appeal = await service.CreateEvaluationAppealAsync(evaluation.Id, makerAccount.Id,
                new CreateEvaluationAppealRequestDto { AppealType = AppealTypes.Work, WorkId = work.Id, Reason = "Core chưa có giao dịch 200 triệu" });
            await service.DmReviewAppealAsync(appeal.Id, checkerAccount, new DmReviewAppealRequestDto { Action = DmAppealActions.Forward });
        }

        db.ChangeTracker.Clear();
        var result = await service.SubmitWorkAppealsToHeadOfficeAsync(checkerAccount, new SubmitWorkAppealsToHeadOfficeRequestDto());

        Assert.Equal(2, result.ProcessedCount);
        db.ChangeTracker.Clear();
        return result;
    }

    // P0-10c · a CASA decrease with a referrer is split like an increase and does not stop the codes after it.
    [Fact]
    public async Task P0_10c_NegativeCasaWithReferrer_IsSharedAndTheBatchGoesOn()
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

        await ReconcileFileAsync(db);

        db.ChangeTracker.Clear();
        // The processor keeps 70 % of -20; the referrer has no target, so the other 30 % is not credited: -14 + 50.
        Assert.Equal(36m, await ActualAsync(db, casa.AssigneeEmployeeId));
    }
}
