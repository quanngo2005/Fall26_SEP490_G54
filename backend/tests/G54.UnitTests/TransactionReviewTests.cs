using G54.BLL.Common.Constants;
using G54.BLL.Common.Exceptions;
using G54.BLL.Dtos.Permission;
using G54.BLL.Dtos.TransactionReview;
using G54.BLL.Services;
using G54.DAL;
using G54.DAL.Entities;
using Microsoft.EntityFrameworkCore;
using static G54.UnitTests.KpiCalcPhase3LedgerTests;
using static G54.UnitTests.WorkBaselineLedgerTests;

namespace G54.UnitTests;

/// <summary>Core rows a person has to decide (docs/api/WORK_LIFECYCLE_CONTRACT.md §4).</summary>
public sealed class TransactionReviewTests
{
    internal static TransactionReviewService Service(AppDbContext db, string scope = PermissionScopes.Dept) =>
        new(db, Clock, new FakePermissionService(null, new UserPermissionDto("verification", "decide", scope)), new WorkTransactionService(db, Clock));

    internal static ResolveTransactionReviewDto Credit(Guid employeeId) => new("CREDIT", employeeId, "Đã đối chiếu chứng từ.");

    private static readonly ResolveTransactionReviewDto Dismiss = new("DISMISS", null, "Không thuộc công việc này.");

    private static Task<Guid> CheckerAsync(AppDbContext db) => db.Accounts.Where(a => a.Username == "checker").Select(a => a.Id).SingleAsync();

    private static async Task<TransactionReviewDto> OnlyWaitingAsync(AppDbContext db) =>
        Assert.Single((await Service(db).ListAsync(await CheckerAsync(db), new TransactionReviewFilterDto())).Items);

    private static async Task<TransactionReviewDto> ResolveAsync(AppDbContext db, Guid id, ResolveTransactionReviewDto request)
    {
        db.ChangeTracker.Clear();
        return await Service(db).ResolveAsync(id, await CheckerAsync(db), request);
    }

    private static async Task<string?> RefusedAsync(AppDbContext db, Guid id, ResolveTransactionReviewDto request) =>
        (await Assert.ThrowsAnyAsync<AppException>(() => ResolveAsync(db, id, request))).ErrorCode;

    private static async Task SetWorkStatusAsync(AppDbContext db, Work work, WorkStatus status)
    {
        db.ChangeTracker.Clear();
        (await db.Works.SingleAsync(w => w.Id == work.Id)).Status = status;
        await db.SaveChangesAsync();
    }

    // W02 · the code was sent, then the work was cancelled before the file came.
    [Fact]
    public async Task CancelledWork_WaitsForTheManager_WhoCreditsItOnceWithoutReopeningTheWork()
    {
        await using var db = CreateDb();
        var (work, _) = await SeedAsync(db);
        await AddCodesAsync(db, work, "GN001");
        await SetWorkStatusAsync(db, work, WorkStatus.Cancelled);
        await ImportAsync(db, work, "GN001", 50 * Million, Day);

        await ReconcileFileAsync(db);
        await ReconcileFileAsync(db);

        Assert.Equal(0m, await ActualAsync(db, work.AssigneeEmployeeId));
        var kpi = (await new WorkTransactionService(db, Clock).ListAsync(work.Id, work.AssigneeEmployeeId)).Kpi;
        Assert.Equal(("NEEDS_REVIEW", "WORK_CLOSED"), (kpi.Status, kpi.Reason));
        var review = await OnlyWaitingAsync(db);
        Assert.Equal(("WORK_CLOSED", "WAITING", true, work.Id), (review.ReviewReason, review.ReviewStatus, review.CanCredit, review.Work!.Id));

        var resolved = await ResolveAsync(db, review.ImportedTransactionId, Credit(work.AssigneeEmployeeId));

        Assert.Equal(("CREDITED", "checker"), (resolved.ReviewStatus, resolved.ResolvedByName));
        Assert.Equal(50m, await ActualAsync(db, work.AssigneeEmployeeId));
        Assert.Equal(WorkStatus.Cancelled, (await db.Works.AsNoTracking().SingleAsync(w => w.Id == work.Id)).Status);
        Assert.Equal(ErrorCodes.TransactionReviewResolved, await RefusedAsync(db, review.ImportedTransactionId, Credit(work.AssigneeEmployeeId)));
        await ReconcileFileAsync(db);
        Assert.Equal(50m, await ActualAsync(db, work.AssigneeEmployeeId));
    }

    // W10 · Core names another employee: the manager picks one of the two, never somebody else.
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task EmployeeMismatch_CreditsWhomTheManagerPicks(bool coreEmployee)
    {
        await using var db = CreateDb();
        var (work, _) = await SeedAsync(db);
        var second = await AddSecondSalesAsync(db, work);
        await ImportAsync(db, second, "GN001", 50 * Million, Day);
        await AddCodesAsync(db, work, "GN001");
        var review = await OnlyWaitingAsync(db);
        Assert.Equal(("EMPLOYEE_MISMATCH", second.AssigneeEmployeeId), (review.ReviewReason, review.CoreEmployee.Id));
        await Assert.ThrowsAsync<ValidationException>(() => ResolveAsync(db, review.ImportedTransactionId, Credit(Guid.NewGuid())));
        await Assert.ThrowsAsync<ValidationException>(() => ResolveAsync(db, review.ImportedTransactionId, new("CREDIT", null, "note")));

        var (paid, other) = coreEmployee
            ? (second.AssigneeEmployeeId, work.AssigneeEmployeeId)
            : (work.AssigneeEmployeeId, second.AssigneeEmployeeId);
        await ResolveAsync(db, review.ImportedTransactionId, Credit(paid));

        Assert.Equal((50m, 0m), (await ActualAsync(db, paid), await ActualAsync(db, other)));
        Assert.Equal(WorkStatus.Done, (await db.Works.AsNoTracking().SingleAsync(w => w.Id == work.Id)).Status);
    }

    // T05 · the wrong claim is withdrawn, so the right employee is credited without a manager.
    [Fact]
    public async Task EmployeeMismatch_EndsWhenTheWrongClaimIsRemoved()
    {
        await using var db = CreateDb();
        var (work, _) = await SeedAsync(db);
        var second = await AddSecondSalesAsync(db, work);
        await ImportAsync(db, second, "GN001", 50 * Million, Day);
        var code = Assert.Single((await AddCodesAsync(db, work, "GN001")).Items);

        db.ChangeTracker.Clear();
        await new WorkTransactionService(db, Clock).RemoveAsync(work.Id, code.Id, work.AssigneeEmployeeId);
        Assert.Null((await db.ImportedTransactions.AsNoTracking().SingleAsync()).ReviewStatus);

        await AddCodesAsync(db, second, "GN001");
        Assert.Equal(50m, await ActualAsync(db, second.AssigneeEmployeeId));
    }

    [Fact]
    public async Task Dismissed_IsNeverCreditedLater()
    {
        await using var db = CreateDb();
        var (work, _) = await SeedAsync(db);
        var second = await AddSecondSalesAsync(db, work);
        await ImportAsync(db, second, "GN001", 50 * Million, Day);
        var code = Assert.Single((await AddCodesAsync(db, work, "GN001")).Items);
        await ResolveAsync(db, (await OnlyWaitingAsync(db)).ImportedTransactionId, Dismiss);

        db.ChangeTracker.Clear();
        await new WorkTransactionService(db, Clock).RemoveAsync(work.Id, code.Id, work.AssigneeEmployeeId);
        var item = Assert.Single((await AddCodesAsync(db, second, "GN001")).Items);

        Assert.Equal(("NOT_MATCHED", "REVIEW_DISMISSED"), (item.Status, item.Reason));
        Assert.Equal(0m, await ActualAsync(db, second.AssigneeEmployeeId));
    }

    // W22, X05 · neither a locked month nor a FINAL evaluation takes the amount, whoever asks.
    [Theory]
    [InlineData(true, "LOCKED_PERIOD")]
    [InlineData(false, "FINAL_EVALUATION")]
    public async Task ClosedResult_StaysAsItIs_AndCannotBeCredited(bool locked, string reason)
    {
        await using var db = CreateDb();
        var (work, _) = await SeedAsync(db);
        var month = await db.EvaluationPeriods.SingleAsync(p => p.PeriodType == PeriodType.Month && p.StartDate.Year == 2026);
        if (locked)
        {
            month.Status = PeriodStatus.Locked;
        }
        else
        {
            db.PerformanceEvaluations.Add(new PerformanceEvaluation
            {
                Id = Guid.NewGuid(),
                EmployeeId = work.AssigneeEmployeeId,
                EvaluationPeriodId = month.Id,
                Status = PerformanceEvaluationStatus.Final,
                UpdatedAt = DateTimeOffset.UtcNow,
            });
        }

        await db.SaveChangesAsync();
        await AddCodesAsync(db, work, "GN001");
        await ImportAsync(db, work, "GN001", 1000 * Million, Day);
        await ReconcileFileAsync(db);

        var review = await OnlyWaitingAsync(db);
        Assert.Equal((reason, false, "Month-2026"), (review.ReviewReason, review.CanCredit, review.OriginalPeriod!.Name));
        Assert.Equal(ErrorCodes.PeriodLocked, await RefusedAsync(db, review.ImportedTransactionId, Credit(work.AssigneeEmployeeId)));
        await ResolveAsync(db, review.ImportedTransactionId, Dismiss);
        Assert.Equal(0m, await ActualAsync(db, work.AssigneeEmployeeId));
    }

    // Contract §4 · the state of the period and the evaluation now decides, not the reason stored when the row came in.
    [Theory]
    [InlineData(true, "LOCKED_PERIOD")]
    [InlineData(false, "FINAL_EVALUATION")]
    public async Task Credit_FollowsTheCurrentLock_NotTheStoredReason(bool locked, string reason)
    {
        await using var db = CreateDb();
        var (work, _) = await SeedAsync(db);
        var monthId = await db.EvaluationPeriods.Where(p => p.PeriodType == PeriodType.Month && p.StartDate.Year == 2026).Select(p => p.Id).SingleAsync();
        var evaluationId = Guid.NewGuid();
        db.PerformanceEvaluations.Add(new PerformanceEvaluation
        {
            Id = evaluationId,
            EmployeeId = work.AssigneeEmployeeId,
            EvaluationPeriodId = monthId,
            Status = PerformanceEvaluationStatus.Disputed,
            UpdatedAt = DateTimeOffset.UtcNow,
        });
        await db.SaveChangesAsync();

        async Task CloseAsync(bool closed)
        {
            db.ChangeTracker.Clear();
            if (locked)
            {
                (await db.EvaluationPeriods.SingleAsync(p => p.Id == monthId)).Status = closed ? PeriodStatus.Locked : PeriodStatus.Open;
            }
            else
            {
                (await db.PerformanceEvaluations.SingleAsync(e => e.Id == evaluationId)).Status =
                    closed ? PerformanceEvaluationStatus.Final : PerformanceEvaluationStatus.Disputed;
            }

            await db.SaveChangesAsync();
        }

        await CloseAsync(true);
        await AddCodesAsync(db, work, "GN001");
        await ImportAsync(db, work, "GN001", 50 * Million, Day);
        await ReconcileFileAsync(db);
        await SetWorkStatusAsync(db, work, WorkStatus.Cancelled);

        await CloseAsync(false);
        await ReconcileFileAsync(db);
        var review = await OnlyWaitingAsync(db);
        Assert.Equal((reason, true), (review.ReviewReason, review.CanCredit));

        await CloseAsync(true);
        Assert.False((await OnlyWaitingAsync(db)).CanCredit);
        Assert.Equal(ErrorCodes.PeriodLocked, await RefusedAsync(db, review.ImportedTransactionId, Credit(work.AssigneeEmployeeId)));
        Assert.Equal(0m, await ActualAsync(db, work.AssigneeEmployeeId));

        await CloseAsync(false);
        Assert.Equal("CREDITED", (await ResolveAsync(db, review.ImportedTransactionId, Credit(work.AssigneeEmployeeId))).ReviewStatus);
        Assert.Equal(50m, await ActualAsync(db, work.AssigneeEmployeeId));
    }

    // Contract §4 · scope covers both the Core employee and the assignee, and nobody decides their own transaction.
    [Fact]
    public async Task Review_NeedsScopeOverBothEmployees_AndAnotherPerson()
    {
        await using var db = CreateDb();
        var (work, _) = await SeedAsync(db);
        var second = await AddSecondSalesAsync(db, work);
        var checker = await db.Employees.SingleAsync(e => e.EmployeeCode == "checker");
        var other = new Department
        {
            Id = Guid.NewGuid(),
            Code = "D2",
            Name = "D2",
            LevelType = DepartmentLevelType.Department,
            ParentDepartmentId = (await db.Departments.SingleAsync(d => d.Code == "B")).Id,
            Status = RecordStatus.Active,
        };
        db.Departments.Add(other);
        (await db.Employees.SingleAsync(e => e.Id == second.AssigneeEmployeeId)).DepartmentId = other.Id;
        await db.SaveChangesAsync();
        await ImportAsync(db, second, "GN001", 50 * Million, Day);
        await AddCodesAsync(db, work, "GN001");
        db.ChangeTracker.Clear();
        var account = await CheckerAsync(db);
        var row = (await db.ImportedTransactions.AsNoTracking().SingleAsync()).Id;

        Assert.Empty((await Service(db).ListAsync(account, new())).Items);
        await Assert.ThrowsAsync<ForbiddenException>(() => Service(db).ResolveAsync(row, account, Dismiss));
        await Assert.ThrowsAsync<ForbiddenException>(() => Service(db, PermissionScopes.Own).ListAsync(account, new()));
        Assert.Single((await Service(db, PermissionScopes.Branch).ListAsync(account, new() { DepartmentId = other.Id })).Items);

        (await db.Works.SingleAsync(w => w.Id == work.Id)).AssigneeEmployeeId = checker.Id;
        await db.SaveChangesAsync();
        await Assert.ThrowsAsync<ForbiddenException>(() => Service(db, PermissionScopes.Branch).ResolveAsync(row, account, Credit(second.AssigneeEmployeeId)));
        await Assert.ThrowsAsync<NotFoundException>(() => Service(db).ResolveAsync(Guid.NewGuid(), account, Dismiss));
        Assert.Equal("WAITING", (await db.ImportedTransactions.AsNoTracking().SingleAsync()).ReviewStatus);
    }

    [Theory]
    [InlineData("APPROVE", "note")]
    [InlineData("DISMISS", " ")]
    [InlineData(null, "note")]
    public async Task Resolve_RejectsABadBody(string? action, string note)
    {
        await using var db = CreateDb();
        await SeedAsync(db);

        await Assert.ThrowsAsync<ValidationException>(() => ResolveAsync(db, Guid.NewGuid(), new(action, null, note)));
    }
}
