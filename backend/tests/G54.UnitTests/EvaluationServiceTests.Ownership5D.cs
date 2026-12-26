using G54.BLL.Common.Exceptions;
using G54.BLL.Dtos.Evaluation;
using G54.BLL.Dtos.Permission;
using G54.BLL.Services;
using G54.DAL;
using G54.DAL.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace G54.UnitTests;

// Review 5D-BE-3 group 1: one owning department per evaluation of a period. The evaluation's department; without one,
// the department of the history on the last day of the period; else the current department.
public sealed partial class EvaluationServiceTests
{
    private static async Task<(Department Other, Employee Z)> AddDepartmentBAsync(AppDbContext context, Department dept, JobPosition position)
    {
        var other = new Department
        {
            Id = Guid.NewGuid(),
            Code = "D-OWN-B",
            Name = "Phòng B",
            LevelType = dept.LevelType,
            ParentDepartmentId = dept.ParentDepartmentId,
            Status = RecordStatus.Active,
            LastSyncAt = DateTimeOffset.UtcNow,
            UpdatedAt = DateTimeOffset.UtcNow,
        };
        var z = new Employee
        {
            Id = Guid.NewGuid(),
            EmployeeCode = "NV-OWN-Z",
            FullName = "Nhân viên Z",
            Email = "own-z@progest.local",
            DepartmentId = other.Id,
            JobPositionId = position.Id,
            Status = EmployeeStatus.Active,
            LastSyncAt = DateTimeOffset.UtcNow,
            UpdatedAt = DateTimeOffset.UtcNow,
        };
        context.AddRange(other, z);
        await context.SaveChangesAsync();
        return (other, z);
    }

    private static async Task MoveAsync(AppDbContext context, Guid employeeId, Guid departmentId)
    {
        var moved = await context.Employees.SingleAsync(e => e.Id == employeeId);
        moved.DepartmentId = departmentId;
        await context.SaveChangesAsync();
    }

    // H2: returning department B leaves the evaluation department A kept for an employee moved to B.
    [Fact]
    public async Task Reject_OfTheNewDepartment_LeavesTheTransferredEvaluationAlone()
    {
        var (context, service) = CreateTestEnvironment();
        var (dept, position, period, manager, x) = await SeedBaseScenarioAsync(context);
        var (other, z) = await AddDepartmentBAsync(context, dept, position);
        var xe = await AddEvaluationAsync(context, x, period, position, 92m, PerformanceEvaluationStatus.Submitted);
        var ze = await AddEvaluationAsync(context, z, period, position, 88m, PerformanceEvaluationStatus.Submitted);
        await MoveAsync(context, x.Id, other.Id);

        await service.RejectDepartmentCalibrationAsync(other.Id, new RejectCalibrationRequestDto(period.Id, "Cần rà lại hạng"), manager.Id);

        Assert.Equal(PerformanceEvaluationStatus.Submitted,
            (await context.PerformanceEvaluations.AsNoTracking().SingleAsync(pe => pe.Id == xe.Id)).Status);
        Assert.NotEqual(PerformanceEvaluationStatus.Submitted,
            (await context.PerformanceEvaluations.AsNoTracking().SingleAsync(pe => pe.Id == ze.Id)).Status);
    }

    // Group 1 note: one without an evaluation yet, moved after the period, stays on the old department's board.
    [Fact]
    public async Task Board_EmployeeWithoutEvaluation_MovedAfterThePeriod_StaysWithTheDepartmentOfTheLastDay()
    {
        var (context, service) = CreateTestEnvironment();
        var (dept, position, period, manager, x) = await SeedBaseScenarioAsync(context);
        var (other, _) = await AddDepartmentBAsync(context, dept, position);
        context.EmployeeDepartmentHistories.AddRange(
            new EmployeeDepartmentHistory
            {
                Id = Guid.NewGuid(),
                EmployeeId = x.Id,
                DepartmentId = dept.Id,
                EffectiveFrom = new DateOnly(2026, 1, 1),
                EffectiveTo = period.EndDate.AddDays(10),
            },
            new EmployeeDepartmentHistory
            {
                Id = Guid.NewGuid(),
                EmployeeId = x.Id,
                DepartmentId = other.Id,
                EffectiveFrom = period.EndDate.AddDays(10),
            });
        await context.SaveChangesAsync();
        await MoveAsync(context, x.Id, other.Id);

        var boardA = await service.GetDepartmentCalibrationAsync(period.Id, dept.Id, null, manager.Id);
        var boardB = await service.GetDepartmentCalibrationAsync(period.Id, other.Id, null, manager.Id);

        Assert.Contains(boardA.RankedRoster, r => r.EmployeeId == x.Id && r.DepartmentId == dept.Id);
        Assert.DoesNotContain(boardB.RankedRoster, r => r.EmployeeId == x.Id);
    }

    // Refactor 1.1: X left department A for B after the period; its evaluation has no department of its own.
    private static async Task<(EvaluationService Service, Department A, Department B, EvaluationPeriod Period, Employee Manager)> MovedAfterThePeriodAsync()
    {
        var (context, service) = CreateTestEnvironment();
        var (dept, position, period, manager, x) = await SeedBaseScenarioAsync(context);
        var branch = await AttachBranchAsync(context, dept);
        await MoveAsync(context, manager.Id, branch.Id);
        var (other, z) = await AddDepartmentBAsync(context, dept, position);
        (await AddEvaluationAsync(context, x, period, position, 92m, PerformanceEvaluationStatus.Final)).DepartmentId = null;
        await AddEvaluationAsync(context, z, period, position, 88m, PerformanceEvaluationStatus.Final);
        context.EmployeeDepartmentHistories.AddRange(
            new EmployeeDepartmentHistory
            {
                Id = Guid.NewGuid(),
                EmployeeId = x.Id,
                DepartmentId = dept.Id,
                EffectiveFrom = new DateOnly(2026, 1, 1),
                EffectiveTo = period.EndDate.AddDays(2),
            },
            new EmployeeDepartmentHistory
            {
                Id = Guid.NewGuid(),
                EmployeeId = x.Id,
                DepartmentId = other.Id,
                EffectiveFrom = period.EndDate.AddDays(2),
            });
        await MoveAsync(context, x.Id, other.Id);
        return (service, dept, other, period, manager);
    }

    [Fact]
    public async Task BranchOverview_EmployeeMovedAfterThePeriod_CountsOnceInTheOldDepartment()
    {
        var (service, a, b, period, manager) = await MovedAfterThePeriodAsync();

        var overview = await service.GetBranchApprovalOverviewAsync(period.Id, manager.Id);

        var rowA = Assert.Single(overview.Departments, d => d.DepartmentId == a.Id);
        var rowB = Assert.Single(overview.Departments, d => d.DepartmentId == b.Id);
        Assert.Equal((1, 1, 92m, "FINAL"), (rowA.TotalEmployees, rowA.EvaluatedEmployees, rowA.AverageScore, rowA.Status));
        Assert.Equal((1, 1, 88m, "FINAL"), (rowB.TotalEmployees, rowB.EvaluatedEmployees, rowB.AverageScore, rowB.Status));
    }

    [Fact]
    public async Task PreCloseCheck_EmployeeMovedAfterThePeriod_ApprovesTheOldDepartment()
    {
        var (service, _, _, period, manager) = await MovedAfterThePeriodAsync();

        var check = await service.GetPreCloseCheckAsync(period.Id, manager.Id);

        Assert.Equal(0, Assert.Single(check.Items, i => i.Code == "UNAPPROVED_DEPARTMENTS").RemainingCount);
    }

    [Fact]
    public async Task BranchPeriods_EmployeeMovedAfterThePeriod_ApprovesTheOldDepartment()
    {
        var (service, _, _, period, manager) = await MovedAfterThePeriodAsync();

        var overview = await service.GetBranchEvaluationPeriodsOverviewAsync(null, null, null, manager.Id);

        var row = Assert.Single(overview.Periods, p => p.Id == period.Id);
        Assert.Equal((2, 2, 2), (row.TotalDepartmentCount, row.SubmittedDepartmentCount, row.ApprovedDepartmentCount));
    }

    // Refactor E2: the board and the snapshot frozen at approval name the department that owns the evaluation, not the new one.
    [Fact]
    public async Task Approve_TransferredEmployee_FreezesTheNameOfTheOwningDepartment()
    {
        var (context, service) = CreateTestEnvironment();
        var (dept, position, period, manager, staff) = await SeedBaseScenarioAsync(context);
        var (other, _) = await AddDepartmentBAsync(context, dept, position);
        await AddEvaluationAsync(context, manager, period, position, 80m, PerformanceEvaluationStatus.Submitted);
        var evaluation = await AddEvaluationAsync(context, staff, period, position, 96m, PerformanceEvaluationStatus.Submitted);
        await MoveAsync(context, staff.Id, other.Id);

        var row = Assert.Single((await service.GetDepartmentCalibrationAsync(period.Id, dept.Id, null, manager.Id)).RankedRoster,
            r => r.EmployeeId == staff.Id);
        await ApproveAsync(service, dept, period, manager);

        Assert.Equal((dept.Id, dept.Name), (row.DepartmentId, row.DepartmentName));
        var saved = await context.PerformanceEvaluations.AsNoTracking().SingleAsync(pe => pe.Id == evaluation.Id);
        using var snapshot = System.Text.Json.JsonDocument.Parse(saved.SnapshotJson!);
        Assert.Equal(dept.Id, snapshot.RootElement.GetProperty("DepartmentId").GetGuid());
        Assert.Equal(dept.Name, snapshot.RootElement.GetProperty("DepartmentName").GetString());
    }

    // Refactor E4: a later transfer out of the branch leaves the period where it was.
    [Fact]
    public async Task BranchPeriods_EmployeeMovedToAnotherBranch_KeepsThePeriodAsItWas()
    {
        var (context, service) = CreateTestEnvironment();
        var (dept, position, period, manager, staff) = await SeedBaseScenarioAsync(context);
        await AttachBranchAsync(context, dept);
        await AddEvaluationAsync(context, staff, period, position, 90m, PerformanceEvaluationStatus.Submitted);
        var foreign = new Department
        {
            Id = Guid.NewGuid(),
            Code = "BR-2",
            Name = "Chi nhánh khác",
            LevelType = DepartmentLevelType.Branch,
            Status = RecordStatus.Active,
            LastSyncAt = DateTimeOffset.UtcNow,
            UpdatedAt = DateTimeOffset.UtcNow,
        };
        context.Departments.Add(foreign);
        await MoveAsync(context, staff.Id, foreign.Id);

        var row = Assert.Single((await service.GetBranchEvaluationPeriodsOverviewAsync(null, null, null, manager.Id)).Periods);

        Assert.Equal(("IN_REVIEW", 1), (row.DisplayStatus, row.SubmittedDepartmentCount));
    }

    // Refactor E4: leaving after the last day keeps the evaluation in the period; leaving before it takes an unapproved one
    // out, as on the calibration board (P5D-01).
    [Theory]
    [InlineData(EmployeeStatus.PendingResignation, null, "IN_REVIEW", 1)]
    [InlineData(EmployeeStatus.Terminated, 5, "IN_REVIEW", 1)]
    [InlineData(EmployeeStatus.Terminated, -5, "IN_PROGRESS", 0)]
    public async Task BranchPeriods_Leaver_CountsWhenAtWorkOnTheLastDay(EmployeeStatus status, int? leftDaysAfterEnd, string expected, int submitted)
    {
        var (context, service) = CreateTestEnvironment();
        var (dept, position, period, manager, staff) = await SeedBaseScenarioAsync(context);
        await AttachBranchAsync(context, dept);
        await AddEvaluationAsync(context, staff, period, position, 90m, PerformanceEvaluationStatus.Submitted);
        if (leftDaysAfterEnd is { } days)
        {
            context.EmployeeDepartmentHistories.Add(new EmployeeDepartmentHistory
            {
                Id = Guid.NewGuid(),
                EmployeeId = staff.Id,
                DepartmentId = dept.Id,
                EffectiveFrom = new DateOnly(2026, 1, 1),
                EffectiveTo = period.EndDate.AddDays(days),
            });
        }
        (await context.Employees.SingleAsync(e => e.Id == staff.Id)).Status = status;
        await context.SaveChangesAsync();

        var row = Assert.Single((await service.GetBranchEvaluationPeriodsOverviewAsync(null, null, null, manager.Id)).Periods);

        Assert.Equal((expected, submitted), (row.DisplayStatus, row.SubmittedDepartmentCount));
    }

    // Refactor E5: someone evaluated directly under the branch refuses the publication, so the approval screen says so too.
    [Fact]
    public async Task BranchOverview_BlockerOutsideTheDepartments_DoesNotOfferPublishing()
    {
        var (context, service) = CreateTestEnvironment();
        var (dept, position, period, manager, staff) = await SeedBaseScenarioAsync(context);
        var branch = await AttachBranchAsync(context, dept);
        await MoveAsync(context, manager.Id, branch.Id);
        await AddEvaluationAsync(context, staff, period, position, 96m, PerformanceEvaluationStatus.Submitted);
        await ApproveAsync(service, dept, period, manager);

        var overview = await service.GetBranchApprovalOverviewAsync(period.Id, manager.Id);
        var refused = await Assert.ThrowsAsync<ConflictException>(
            () => service.PublishPeriodResultsAsync(new PublishPeriodRequestDto(period.Id), manager.Id));

        Assert.False(overview.CanPublish);
        Assert.Contains(Assert.Single(overview.Blockers!).EmployeeCode, refused.Message);
    }

    // Refactor E5: a reader without evaluation:finalize still opens the screen and sees the blockers, never the publish button.
    [Fact]
    public async Task BranchOverview_ReaderWithoutFinalize_SeesBlockersButNoPublish()
    {
        var (context, _) = CreateTestEnvironment();
        var (dept, position, period, manager, staff) = await SeedBaseScenarioAsync(context);
        var branch = await AttachBranchAsync(context, dept);
        await MoveAsync(context, manager.Id, branch.Id);
        await AddEvaluationAsync(context, staff, period, position, 96m, PerformanceEvaluationStatus.Submitted);
        var reader = new EvaluationService(context, NullLogger<EvaluationService>.Instance,
            new FakePermissionService(null, new UserPermissionDto("evaluation", "read", "Branch", "EVALUATION_READ")),
            new PerformanceScoreCalculator(context, new PerformanceScoreFormula()),
            time: new FixedTimeProvider(InsideOctoberWindow), notifier: new RecordingNotifier());

        var overview = await reader.GetBranchApprovalOverviewAsync(period.Id, manager.Id);

        Assert.False(overview.CanPublish);
        Assert.Contains(overview.Blockers!, b => b.EmployeeId == staff.Id);
    }

    // Refactor 1.2: the director is told about a sent board only once the deviation reason is saved with it.
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task SendRankingBoard_NotifiesOnlyWhenEverythingIsSaved(bool reasonFails)
    {
        var notifier = new RecordingNotifier();
        var (context, service) = CreateTestEnvironment(notifier: notifier);
        var (dept, position, period, manager, staff) = await SeedBaseScenarioAsync(context);
        var (_, director) = await AddDepartmentBAsync(context, dept, position);
        (await context.Employees.SingleAsync(e => e.Id == manager.Id)).ManagerId = director.Id;
        await AddEvaluationAsync(context, manager, period, position, 80m, PerformanceEvaluationStatus.Calculated);
        await AddEvaluationAsync(context, staff, period, position, 90m, PerformanceEvaluationStatus.Calculated);
        await context.SaveChangesAsync();
        context.SavingChanges += (_, _) =>
        {
            if (reasonFails && context.ChangeTracker.Entries<PerformanceEvaluation>().Any(e => e.Entity.DepartmentDeviationReason is not null))
            {
                throw new DbUpdateException("Lưu lý do bị lỗi");
            }
        };
        var request = new SaveRankingBoardRequestDto(dept.Id, period.Id, [], "Phòng có nhiều hồ sơ lớn hoàn tất trong kỳ");

        var error = await Record.ExceptionAsync(() => service.SendRankingBoardToDirectorAsync(request, manager.Id));

        Assert.Equal(reasonFails, error is DbUpdateException);
        Assert.Equal(reasonFails ? 0 : 1, notifier.Drafts.Count(d => d.RecipientEmployeeId == director.Id));
    }

    // H1: an evaluation created from the form records its owning department.
    [Fact]
    public async Task FormSave_NewEvaluation_RecordsItsDepartment()
    {
        var (context, service) = CreateTestEnvironment();
        var (dept, _, period, manager, staff) = await SeedBaseScenarioAsync(context);

        await service.SubmitEvaluationAsync(new SubmitEvaluationRequestDto(staff.Id, period.Id, "Nháp", IsDraft: true), manager.Id);

        Assert.Equal(dept.Id, (await context.PerformanceEvaluations.AsNoTracking()
            .SingleAsync(pe => pe.EmployeeId == staff.Id && pe.EvaluationPeriodId == period.Id)).DepartmentId);
    }

    // H3: an open risk event of an employee whose evaluation department A kept blocks A's approval, not B's.
    [Fact]
    public async Task OpenRiskEvent_OfATransferredEmployee_BlocksTheOwningDepartmentOnly()
    {
        var (context, service) = CreateTestEnvironment();
        var (dept, position, period, manager, x) = await SeedBaseScenarioAsync(context);
        var (other, z) = await AddDepartmentBAsync(context, dept, position);
        await AddEvaluationAsync(context, manager, period, position, 80m, PerformanceEvaluationStatus.Submitted);
        await AddEvaluationAsync(context, x, period, position, 92m, PerformanceEvaluationStatus.Submitted);
        await AddEvaluationAsync(context, z, period, position, 88m, PerformanceEvaluationStatus.Submitted);
        context.RiskEvents.Add(new RiskEvent
        {
            Id = Guid.NewGuid(),
            Code = "RE-OWN",
            EmployeeId = x.Id,
            RecordedBy = manager.Id,
            EventType = "COMPLIANCE",
            Description = "Đang xác minh",
            Severity = RiskEventSeverity.Low,
            Status = RiskEventStatus.Open,
            OccurredAt = new DateTimeOffset(period.StartDate.ToDateTime(TimeOnly.MinValue).AddDays(2), TimeSpan.Zero),
            UpdatedAt = DateTimeOffset.UtcNow,
        });
        await context.SaveChangesAsync();
        await MoveAsync(context, x.Id, other.Id);

        await ApproveAsync(service, other, period, manager);
        var blocked = await Assert.ThrowsAnyAsync<AppException>(() => ApproveAsync(service, dept, period, manager));
        Assert.Equal(409, blocked.StatusCode);
    }

    // Review 5D group 4: one hired after the last day of the period is not in its evaluation (NV046-SO case).
    [Fact]
    public async Task Board_EmployeeHiredAfterThePeriod_IsNotInIt()
    {
        var (context, service) = CreateTestEnvironment();
        var (dept, _, period, manager, staff) = await SeedBaseScenarioAsync(context);
        var hired = await context.Employees.SingleAsync(e => e.Id == staff.Id);
        hired.HireDate = period.EndDate.AddDays(1);
        await context.SaveChangesAsync();

        var board = await service.GetDepartmentCalibrationAsync(period.Id, dept.Id, null, manager.Id);

        Assert.DoesNotContain(board.RankedRoster, r => r.EmployeeId == staff.Id);
    }

    // Review 5D-BE-3 H4 (P5D-06, N19): before publication the employee's own form carries no tier; the manager's does.
    [Fact]
    public async Task Form_ApprovedNotPublished_HidesTheTierFromTheEmployeeOnly()
    {
        var (context, service) = CreateTestEnvironment();
        var (_, position, period, manager, staff) = await SeedBaseScenarioAsync(context);
        var pe = await AddEvaluationAsync(context, staff, period, position, 92m, PerformanceEvaluationStatus.Final);
        pe.FinalTier = "A2";
        await context.SaveChangesAsync();

        var own = await service.GetEvaluationFormAsync(staff.Id, period.Id, staff.Id);
        var managers = await service.GetEvaluationFormAsync(staff.Id, period.Id, manager.Id);

        Assert.Null(own.CurrentEvaluation.FinalTierCode);
        Assert.Equal("A2", managers.CurrentEvaluation.FinalTierCode);
    }
}
