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

// KPI-CALC P3R-02: Actual changes must block transitions without replacing the stored ranking.
// 5D (P5D-06): publishing needs an approved department, so the publish cases start from an approved (FINAL) evaluation, and
// the tier scale is seeded because approval and publishing read the tier from the calibration board. An evaluation calculated
// before 5D has no input fingerprint, so these cases still exercise the Actual timestamp comparison.
// T03 (finalize blocked when stale) is gone with the finalize endpoint: the system lock never waits (P5Z-01); a stale
// result is stopped at approval and publication instead (T02, T04, T05).
public sealed class KpiCalcPhase3StaleEvaluationTests
{
    private static readonly DateTimeOffset ChangedAt = new(2026, 10, 15, 4, 0, 0, TimeSpan.Zero);

    [Fact]
    public async Task P3R02_T01_PublishIsBlockedWhenActualChangedAfterCalculation()
    {
        await using var db = CreateContext();
        var (service, period, manager, evaluation) = await SeedAsync(db);
        AddActual(db, evaluation.EmployeeId, period.Id, period.StartDate, ChangedAt.AddDays(-1));
        AddActual(db, evaluation.EmployeeId, period.Id, period.EndDate.AddDays(1), ChangedAt);
        await db.SaveChangesAsync();

        var error = await Assert.ThrowsAsync<ConflictException>(() =>
            service.PublishPeriodResultsAsync(new PublishPeriodRequestDto(period.Id, null), manager.Id));

        Assert.Equal(409, error.StatusCode);
        Assert.Equal(ErrorCodes.EvaluationStale, error.ErrorCode);
        Assert.Contains("RM-HN", error.Message);
    }

    [Fact]
    public async Task P3R02_T02_PublishSucceedsAfterRecalculation()
    {
        await using var db = CreateContext();
        var (service, period, manager, evaluation) = await SeedAsync(db);
        AddActual(db, evaluation.EmployeeId, period.Id, period.StartDate, ChangedAt);
        await db.SaveChangesAsync();
        evaluation.CalculatedAt = ChangedAt.AddMinutes(1);
        evaluation.Status = PerformanceEvaluationStatus.Final;
        evaluation.FinalTier = "A2";
        await db.SaveChangesAsync();

        var result = await service.PublishPeriodResultsAsync(new PublishPeriodRequestDto(period.Id, null), manager.Id);

        Assert.Equal(1, result.TotalPublishedEvaluations);
        db.ChangeTracker.Clear();
        Assert.Equal(PerformanceEvaluationStatus.Final, (await db.PerformanceEvaluations.SingleAsync()).Status);
    }

    [Fact]
    public async Task P3R02_T04_ApproveDepartmentIsBlockedWhenStale()
    {
        await using var db = CreateContext();
        var (service, period, manager, evaluation) = await SeedAsync(db);
        evaluation.Status = PerformanceEvaluationStatus.Calculated;
        AddActual(db, evaluation.EmployeeId, Guid.NewGuid(), period.StartDate, ChangedAt);
        await db.SaveChangesAsync();

        var error = await Assert.ThrowsAsync<ConflictException>(() =>
            service.ApproveDepartmentCalibrationAsync(manager.DepartmentId,
                new ApproveDepartmentRankingRequestDto(period.Id), manager.Id));

        Assert.Equal(ErrorCodes.EvaluationStale, error.ErrorCode);
        Assert.Equal(PerformanceEvaluationStatus.Calculated, evaluation.Status);
        Assert.False(db.ChangeTracker.HasChanges());
    }

    [Fact]
    public async Task P3R02_T05_ChangeInAnotherPeriodOrEmployeeDoesNotBlock()
    {
        await using var db = CreateContext();
        var (service, period, manager, evaluation) = await SeedAsync(db);
        AddActual(db, evaluation.EmployeeId, Guid.NewGuid(), period.StartDate.AddDays(-1), ChangedAt);
        AddActual(db, manager.Id, period.Id, period.StartDate, ChangedAt);
        AddActual(db, evaluation.EmployeeId, period.Id, period.StartDate, ChangedAt.AddMinutes(-1));
        evaluation.Status = PerformanceEvaluationStatus.Final;
        evaluation.FinalTier = "A2";
        await db.SaveChangesAsync();

        var result = await service.PublishPeriodResultsAsync(new PublishPeriodRequestDto(period.Id, null), manager.Id);

        Assert.Equal(1, result.TotalPublishedEvaluations);
        Assert.Equal(PerformanceEvaluationStatus.Final, evaluation.Status);
    }

    [Fact]
    public async Task P3R02_T06_BlockedPublishLeavesStatusAndRankingUnchanged()
    {
        await using var db = CreateContext();
        var (service, period, manager, evaluation) = await SeedAsync(db);
        evaluation.FinalTier = "B";
        AddActual(db, evaluation.EmployeeId, period.Id, period.EndDate, ChangedAt);
        await db.SaveChangesAsync();

        var error = await Assert.ThrowsAsync<ConflictException>(() =>
            service.PublishPeriodResultsAsync(new PublishPeriodRequestDto(period.Id, "Publish"), manager.Id));

        Assert.Equal(ErrorCodes.EvaluationStale, error.ErrorCode);
        Assert.False(db.ChangeTracker.HasChanges());
        db.ChangeTracker.Clear();
        var stored = await db.PerformanceEvaluations.SingleAsync();
        Assert.Equal(PerformanceEvaluationStatus.Submitted, stored.Status);
        Assert.Equal("B", stored.FinalTier);
        Assert.Equal(90m, stored.TotalScore);
        Assert.Equal(ChangedAt.AddMinutes(-1), stored.CalculatedAt);
        Assert.Null(stored.ApprovedAt);
        Assert.Null(stored.Comment);
    }

    private static AppDbContext CreateContext() => new(new DbContextOptionsBuilder<AppDbContext>()
        .UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);

    private static async Task<(EvaluationService Service, EvaluationPeriod Period, Employee Manager, PerformanceEvaluation Evaluation)>
        SeedAsync(AppDbContext db)
    {
        var branch = new Department { Id = Guid.NewGuid(), Code = "CN-HN", Name = "CN-HN", LevelType = DepartmentLevelType.Branch };
        var position = new JobPosition { Id = Guid.NewGuid(), Code = "SALES", Title = "Sales" };
        var manager = Employee("BM-HN");
        var staff = Employee("RM-HN");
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
        var evaluation = new PerformanceEvaluation
        {
            Id = Guid.NewGuid(),
            EmployeeId = staff.Id,
            EvaluationPeriodId = period.Id,
            Status = PerformanceEvaluationStatus.Submitted,
            TotalScore = 90m,
            CalculatedAt = ChangedAt.AddMinutes(-1),
            UpdatedAt = ChangedAt.AddMinutes(-1),
        };
        db.AddRange(branch, position, manager, staff, period, evaluation);
        DowngradeTestData.Seed(db);
        await db.SaveChangesAsync();

        var service = new EvaluationService(
            db,
            NullLogger<EvaluationService>.Instance,
            new FakePermissionService(null, new UserPermissionDto("evaluation", "finalize", PermissionScopes.All, "EVALUATION_FINALIZE")),
            new PerformanceScoreCalculator(db, new PerformanceScoreFormula()),
            new RecordingNotifier(),
            time: new OctoberClock());
        return (service, period, manager, evaluation);

        Employee Employee(string code) => new()
        {
            Id = Guid.NewGuid(),
            EmployeeCode = code,
            FullName = code,
            Email = $"{code}@example.test",
            DepartmentId = branch.Id,
            JobPositionId = position.Id,
            Status = EmployeeStatus.Active,
        };
    }

    private static void AddActual(AppDbContext db, Guid employeeId, Guid periodId, DateOnly date, DateTimeOffset updatedAt)
    {
        db.ActualProgresses.Add(new ActualProgress
        {
            Id = Guid.NewGuid(),
            TargetAssignment = new TargetAssignment
            {
                Id = Guid.NewGuid(),
                EmployeeId = employeeId,
                EvaluationPeriodId = periodId,
                KpiDefinitionId = Guid.NewGuid(),
            },
            ProgressDate = date,
            UpdatedAt = updatedAt,
        });
    }

    // N21: the clock sits inside the October window, before its auto-lock deadline.
    private sealed class OctoberClock : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => new(2026, 11, 10, 2, 0, 0, TimeSpan.Zero);
    }
}
