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
        // KPI-CALC 5D (P5D-06): only an approved department is published, with the tier the approval stored.
        hn.Status = PerformanceEvaluationStatus.Final;
        hn.FinalTier = "A2";
        DowngradeTestData.Seed(db);
        await db.SaveChangesAsync();
        var before = Snapshot(hl);
        var notifier = new RecordingNotifier();
        var service = CreateService(db, PermissionScopes.Branch, notifier);

        var result = await service.PublishPeriodResultsAsync(new PublishPeriodRequestDto(period.Id, "Published"), manager.Id);

        db.ChangeTracker.Clear();
        Assert.Equal(1, result.TotalPublishedEvaluations);
        var published = await db.PerformanceEvaluations.SingleAsync(e => e.Id == hn.Id);
        Assert.Equal(PerformanceEvaluationStatus.Final, published.Status);
        Assert.Contains("\"Kind\":\"PUBLISHED\"", published.SnapshotJson);
        Assert.Equal(before, Snapshot(await db.PerformanceEvaluations.SingleAsync(e => e.Id == hl.Id)));
        Assert.Equal(hn.EmployeeId, Assert.Single(notifier.Drafts).RecipientEmployeeId);
        Assert.Equal(PeriodStatus.Open, (await db.EvaluationPeriods.SingleAsync()).Status);
    }

    // Refactor 3.2: a second publication tells only the people it published; neither someone published before nor
    // someone approved outside the ranking (no tier, D01) hears about it.
    [Fact]
    public async Task PublishAgain_NotifiesOnlyTheNewlyPublished()
    {
        await using var db = CreateContext();
        var (period, manager, hn, _) = await SeedAsync(db);
        hn.Status = PerformanceEvaluationStatus.Final;
        hn.FinalTier = "A2";
        DowngradeTestData.Seed(db);
        await db.SaveChangesAsync();
        await CreateService(db, PermissionScopes.Branch, new RecordingNotifier())
            .PublishPeriodResultsAsync(new PublishPeriodRequestDto(period.Id, null), manager.Id);
        var late = AddApproved("RM-LATE", "B");
        AddApproved("RM-LEFT", null);
        await db.SaveChangesAsync();
        var second = new RecordingNotifier();
        var third = new RecordingNotifier();

        var result = await CreateService(db, PermissionScopes.Branch, second)
            .PublishPeriodResultsAsync(new PublishPeriodRequestDto(period.Id, null), manager.Id);
        await CreateService(db, PermissionScopes.Branch, third)
            .PublishPeriodResultsAsync(new PublishPeriodRequestDto(period.Id, null), manager.Id);

        Assert.Equal(1, result.TotalPublishedEvaluations);
        Assert.Equal(late.Id, Assert.Single(second.Drafts).RecipientEmployeeId);
        Assert.Empty(third.Drafts);

        Employee AddApproved(string code, string? tier)
        {
            var employee = new Employee
            {
                Id = Guid.NewGuid(),
                EmployeeCode = code,
                FullName = code,
                Email = $"{code}@example.test",
                DepartmentId = manager.DepartmentId,
                JobPositionId = manager.JobPositionId,
                Status = EmployeeStatus.Active,
            };
            db.AddRange(employee, new PerformanceEvaluation
            {
                Id = Guid.NewGuid(),
                EmployeeId = employee.Id,
                EvaluationPeriodId = period.Id,
                Status = PerformanceEvaluationStatus.Final,
                FinalTier = tier,
                TotalScore = 80m,
                UpdatedAt = SeedTime,
            });
            return employee;
        }
    }

    // KPI-CALC CP-D01: the shared period also covers CN-HL when CN-HL has no evaluation yet, so a Branch-scoped
    // finalize is rejected; it used to lock the period as soon as CN-HL had no evaluation.


    // R07 (replaces the removed Branch-scoped finalize tests): a branch manager of CN-HN who sends CN-HL's department id
    // to approve or send back gets 403/404, and the CN-HL evaluation is left exactly as it was.
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ApproveOrReject_R07_OtherBranchDepartment_IsRefused_AndLeavesItUntouched(bool approve)
    {
        await using var db = CreateContext();
        var (period, manager, _, hl) = await SeedAsync(db);
        hl.Status = approve ? PerformanceEvaluationStatus.Submitted : PerformanceEvaluationStatus.Final;
        hl.FinalTier = approve ? null : "A2";
        DowngradeTestData.Seed(db);
        await db.SaveChangesAsync();
        var hlDepartmentId = (await db.Employees.SingleAsync(e => e.Id == hl.EmployeeId)).DepartmentId;
        var before = Snapshot(hl);
        var service = CreateService(db, PermissionScopes.Branch, new RecordingNotifier());

        var refused = await Assert.ThrowsAnyAsync<AppException>(() => approve
            ? service.ApproveDepartmentCalibrationAsync(hlDepartmentId, new ApproveDepartmentRankingRequestDto(period.Id), manager.Id)
            : service.RejectDepartmentCalibrationAsync(hlDepartmentId, new RejectCalibrationRequestDto(period.Id, "Sai phạm vi"), manager.Id));

        Assert.True(refused.StatusCode is 403 or 404, $"status {refused.StatusCode}");
        db.ChangeTracker.Clear();
        Assert.Equal(before, Snapshot(await db.PerformanceEvaluations.SingleAsync(e => e.Id == hl.Id)));
    }

    private static AppDbContext CreateContext() => new(new DbContextOptionsBuilder<AppDbContext>()
        .UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);

    private static EvaluationService CreateService(AppDbContext db, string scope, RecordingNotifier notifier) => new(
        db,
        NullLogger<EvaluationService>.Instance,
        new FakePermissionService(null, new UserPermissionDto("evaluation", "finalize", scope, "EVALUATION_FINALIZE")),
        new PerformanceScoreCalculator(db, new PerformanceScoreFormula()),
        notifier,
        time: new OctoberClock());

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

    // N21: the clock sits inside the October window, before its auto-lock deadline.
    private sealed class OctoberClock : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => new(2026, 11, 10, 2, 0, 0, TimeSpan.Zero);
    }
}
