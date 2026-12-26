using G54.BLL.Common.Constants;
using G54.BLL.Common.Exceptions;
using G54.BLL.Dtos.Evaluation;
using G54.BLL.Dtos.Permission;
using G54.BLL.Services;
using G54.DAL;
using G54.DAL.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;

namespace G54.UnitTests;

public sealed class EvaluationBranchScopePublishFinalizeTests
{
    private static readonly DateTimeOffset SeedTime = new(2026, 10, 15, 4, 0, 0, TimeSpan.Zero);

    [Theory]
    [InlineData(PerformanceEvaluationStatus.Submitted)]
    [InlineData(PerformanceEvaluationStatus.Disputed)]
    [InlineData(PerformanceEvaluationStatus.Draft)]
    public async Task Publish_X09_OnlyChangesAndNotifiesTheManagersBranch(PerformanceEvaluationStatus otherStatus)
    {
        await using var db = CreateContext();
        var (period, manager, hn, hl) = await SeedAsync(db);
        // The HL evaluation belongs to HL even after the employee transfers to HN.
        hl.DepartmentId = hl.Employee.DepartmentId;
        hl.Employee.DepartmentId = hn.Employee.DepartmentId;
        hl.Status = otherStatus;
        await db.SaveChangesAsync();
        var before = Snapshot(hl);
        var notifier = new RecordingNotifier();
        var service = CreateService(db, PermissionScopes.Branch, notifier);

        var result = await service.PublishPeriodResultsAsync(new PublishPeriodRequestDto(period.Id, "Published"), manager.Id);

        db.ChangeTracker.Clear();
        Assert.Equal(1, result.TotalPublishedEvaluations);
        Assert.Equal(PerformanceEvaluationStatus.Final, (await db.PerformanceEvaluations.SingleAsync(e => e.Id == hn.Id)).Status);
        Assert.Equal(before, Snapshot(await db.PerformanceEvaluations.SingleAsync(e => e.Id == hl.Id)));
        Assert.Equal(hn.EmployeeId, Assert.Single(notifier.Drafts).RecipientEmployeeId);
        Assert.Equal(PeriodStatus.Open, (await db.EvaluationPeriods.SingleAsync()).Status);
    }

    [Fact]
    public async Task Finalize_BranchRejectsAnEvaluationFromAnotherBranch_WithoutChanges()
    {
        await using var db = CreateContext();
        var (period, manager, hn, hl) = await SeedAsync(db, PerformanceEvaluationStatus.Final);
        var hnBefore = Snapshot(hn);
        var hlBefore = Snapshot(hl);
        var notifier = new RecordingNotifier();
        var service = CreateService(db, PermissionScopes.Branch, notifier);

        var error = await Assert.ThrowsAsync<ConflictException>(() =>
            service.FinalizeAndLockPeriodAsync(new FinalizeEvaluationPeriodRequestDto(period.Id, null, "Lock"), manager.Id));

        Assert.Equal(409, error.StatusCode);
        Assert.Equal(ErrorCodes.PerformanceEvaluationInvalidState, error.ErrorCode);
        Assert.False(db.ChangeTracker.HasChanges());
        db.ChangeTracker.Clear();
        Assert.Equal(PeriodStatus.Open, (await db.EvaluationPeriods.SingleAsync()).Status);
        Assert.Equal(hnBefore, Snapshot(await db.PerformanceEvaluations.SingleAsync(e => e.Id == hn.Id)));
        Assert.Equal(hlBefore, Snapshot(await db.PerformanceEvaluations.SingleAsync(e => e.Id == hl.Id)));
        Assert.Empty(notifier.Drafts);
    }

    [Fact]
    public async Task Finalize_BranchRejectsPendingCarryOverFromAnotherBranch_WithoutChanges()
    {
        await using var db = CreateContext();
        var (period, manager, hn, hl) = await SeedAsync(db, PerformanceEvaluationStatus.Final);
        db.PerformanceEvaluations.Remove(hl);
        db.EvaluationPeriods.Add(new EvaluationPeriod
        {
            Id = Guid.NewGuid(),
            Code = "2026-11",
            Name = "2026-11",
            PeriodType = PeriodType.Month,
            StartDate = new DateOnly(2026, 11, 1),
            EndDate = new DateOnly(2026, 11, 30),
            Status = PeriodStatus.Open,
        });
        var pending = new ResultSubmission
        {
            Id = Guid.NewGuid(),
            WorkId = Guid.NewGuid(),
            SubmitterEmployeeId = hl.EmployeeId,
            SubmissionNo = 1,
            Status = SubmissionStatus.Submitted,
            SubmittedAt = SeedTime,
            UpdatedAt = SeedTime,
        };
        db.ResultSubmissions.Add(pending);
        await db.SaveChangesAsync();
        var before = Snapshot(hn);
        var notifier = new RecordingNotifier();
        var service = CreateService(db, PermissionScopes.Branch, notifier);

        var error = await Assert.ThrowsAsync<ConflictException>(() =>
            service.FinalizeAndLockPeriodAsync(new FinalizeEvaluationPeriodRequestDto(period.Id), manager.Id));

        Assert.Equal(409, error.StatusCode);
        Assert.Equal(ErrorCodes.PerformanceEvaluationInvalidState, error.ErrorCode);
        Assert.False(db.ChangeTracker.HasChanges());
        db.ChangeTracker.Clear();
        Assert.Equal(PeriodStatus.Open, (await db.EvaluationPeriods.SingleAsync(p => p.Id == period.Id)).Status);
        Assert.Equal(before, Snapshot(await db.PerformanceEvaluations.SingleAsync()));
        var storedPending = await db.ResultSubmissions.SingleAsync();
        Assert.Null(storedPending.CarriedOverToPeriodId);
        Assert.Equal(SubmissionStatus.Submitted, storedPending.Status);
        Assert.Equal(SeedTime, storedPending.UpdatedAt);
        Assert.Empty(notifier.Drafts);
    }

    // KPI-CALC CP-D01: the shared period also covers CN-HL when CN-HL has no evaluation yet, so a Branch-scoped
    // finalize is rejected; it used to lock the period as soon as CN-HL had no evaluation.
    [Fact]
    public async Task Finalize_BranchRejectsWhenAnotherBranchHasNoEvaluation_WithoutChanges()
    {
        await using var db = CreateContext();
        var (period, manager, hn, hl) = await SeedAsync(db, PerformanceEvaluationStatus.Final);
        db.PerformanceEvaluations.Remove(hl);
        await db.SaveChangesAsync();
        var before = Snapshot(hn);
        var service = CreateService(db, PermissionScopes.Branch, new RecordingNotifier());

        var error = await Assert.ThrowsAsync<ConflictException>(() =>
            service.FinalizeAndLockPeriodAsync(new FinalizeEvaluationPeriodRequestDto(period.Id), manager.Id));

        Assert.Equal(409, error.StatusCode);
        Assert.Equal(ErrorCodes.PerformanceEvaluationInvalidState, error.ErrorCode);
        db.ChangeTracker.Clear();
        Assert.Equal(PeriodStatus.Open, (await db.EvaluationPeriods.SingleAsync()).Status);
        Assert.Equal(before, Snapshot(await db.PerformanceEvaluations.SingleAsync()));
    }

    [Theory]
    [InlineData(PermissionScopes.All, true)]
    [InlineData(PermissionScopes.Branch, false)]
    public async Task Finalize_LocksWhenScopeCoversThePeriod(string scope, bool otherBranchExists)
    {
        await using var db = CreateContext();
        var (period, manager, _, hl) = await SeedAsync(db, PerformanceEvaluationStatus.Final);
        if (!otherBranchExists)
        {
            var hlEmployee = await db.Employees.SingleAsync(e => e.Id == hl.EmployeeId);
            db.PerformanceEvaluations.Remove(hl);
            db.Employees.Remove(hlEmployee);
            db.Departments.Remove(await db.Departments.SingleAsync(d => d.Id == hlEmployee.DepartmentId));
            await db.SaveChangesAsync();
        }
        var service = CreateService(db, scope, new RecordingNotifier());

        var result = await service.FinalizeAndLockPeriodAsync(new FinalizeEvaluationPeriodRequestDto(period.Id), manager.Id);

        db.ChangeTracker.Clear();
        var storedPeriod = await db.EvaluationPeriods.SingleAsync();
        Assert.Equal("LOCKED", result.PeriodStatus);
        Assert.Equal(PeriodStatus.Locked, storedPeriod.Status);
        Assert.Equal(storedPeriod.EndDate, storedPeriod.HardLockedThrough);
    }

    [Fact]
    public async Task Finalize_RejectsClosedPeriod()
    {
        await using var db = CreateContext();
        var (period, manager, _, _) = await SeedAsync(db, PerformanceEvaluationStatus.Final);
        period.Status = PeriodStatus.Closed;
        await db.SaveChangesAsync();
        var service = CreateService(db, PermissionScopes.All, new RecordingNotifier());

        var error = await Assert.ThrowsAsync<BusinessRuleException>(() =>
            service.FinalizeAndLockPeriodAsync(new FinalizeEvaluationPeriodRequestDto(period.Id), manager.Id));

        Assert.Equal(409, error.StatusCode);
        Assert.Equal(ErrorCodes.Conflict, error.ErrorCode);
        db.ChangeTracker.Clear();
        Assert.Equal(PeriodStatus.Closed, (await db.EvaluationPeriods.SingleAsync()).Status);
    }

    private static AppDbContext CreateContext() => new(new DbContextOptionsBuilder<AppDbContext>()
        .UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);

    private static EvaluationService CreateService(AppDbContext db, string scope, RecordingNotifier notifier) => new(
        db,
        NullLogger<EvaluationService>.Instance,
        new FakePermissionService(null, new UserPermissionDto("evaluation", "finalize", scope, "EVALUATION_FINALIZE")),
        new PerformanceScoreCalculator(db, new PerformanceScoreFormula()),
        notifier);

    private static (PerformanceEvaluationStatus, string?, DateTimeOffset?, string?, DateTimeOffset, string?, Guid?)
        Snapshot(PerformanceEvaluation evaluation) => (
            evaluation.Status, evaluation.FinalTier, evaluation.ApprovedAt, evaluation.Comment,
            evaluation.UpdatedAt, evaluation.SnapshotJson, evaluation.DepartmentId);

    private static async Task<(EvaluationPeriod Period, Employee Manager, PerformanceEvaluation Hn, PerformanceEvaluation Hl)>
        SeedAsync(AppDbContext db, PerformanceEvaluationStatus status = PerformanceEvaluationStatus.Submitted)
    {
        var hn = new Department { Id = Guid.NewGuid(), Code = "CN-HN", Name = "CN-HN", LevelType = DepartmentLevelType.Branch };
        var hl = new Department { Id = Guid.NewGuid(), Code = "CN-HL", Name = "CN-HL", LevelType = DepartmentLevelType.Branch };
        var position = new JobPosition { Id = Guid.NewGuid(), Code = "SALES", Title = "Sales" };
        var manager = Employee("BM-HN", hn);
        var hnStaff = Employee("RM-HN", hn);
        var hlStaff = Employee("RM-HL", hl);
        var period = new EvaluationPeriod
        {
            Id = Guid.NewGuid(),
            Code = "2026-10",
            Name = "2026-10",
            PeriodType = PeriodType.Month,
            StartDate = new DateOnly(2026, 10, 1),
            EndDate = new DateOnly(2026, 10, 31),
            Status = PeriodStatus.Open,
        };
        var hnEvaluation = Evaluation(hnStaff);
        var hlEvaluation = Evaluation(hlStaff);
        db.Departments.AddRange(hn, hl);
        db.JobPositions.Add(position);
        db.Employees.AddRange(manager, hnStaff, hlStaff);
        db.EvaluationPeriods.Add(period);
        db.PerformanceEvaluations.AddRange(hnEvaluation, hlEvaluation);
        await db.SaveChangesAsync();
        return (period, manager, hnEvaluation, hlEvaluation);

        Employee Employee(string code, Department branch) => new()
        {
            Id = Guid.NewGuid(),
            EmployeeCode = code,
            FullName = code,
            Email = $"{code}@example.test",
            DepartmentId = branch.Id,
            JobPositionId = position.Id,
            Status = EmployeeStatus.Active,
        };

        PerformanceEvaluation Evaluation(Employee employee) => new()
        {
            Id = Guid.NewGuid(),
            EmployeeId = employee.Id,
            EvaluationPeriodId = period.Id,
            Status = status,
            TotalScore = 90m,
            Comment = "Original comment",
            UpdatedAt = SeedTime,
        };
    }
}
