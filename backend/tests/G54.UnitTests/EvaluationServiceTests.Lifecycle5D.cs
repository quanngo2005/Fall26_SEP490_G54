using G54.BLL.Common.Constants;
using G54.BLL.Common.Exceptions;
using G54.BLL.Dtos.Evaluation;
using G54.BLL.Services;
using G54.DAL;
using G54.DAL.Entities;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace G54.UnitTests;

// KPI-CALC 5D: calibration limits (P5A-02), outdated calibration, no default tier (P5D-06) and blockers.
public sealed partial class EvaluationServiceTests
{
    private const string PublishedSnapshot = """{"Kind":"PUBLISHED"}""";

    private static async Task<PerformanceEvaluation> AddEvaluationAsync(
        AppDbContext context, Employee employee, EvaluationPeriod period, JobPosition position, decimal? score,
        PerformanceEvaluationStatus status = PerformanceEvaluationStatus.Calculated)
    {
        var evaluation = new PerformanceEvaluation
        {
            Id = Guid.NewGuid(),
            EmployeeId = employee.Id,
            EvaluationPeriodId = period.Id,
            EvaluationProfileId = context.EvaluationProfiles.Single(ep => ep.JobPositionId == position.Id).Id,
            DepartmentId = employee.DepartmentId,
            TotalScore = score,
            Status = status,
            CalculatedAt = score.HasValue ? DateTimeOffset.UtcNow : null,
            UpdatedAt = DateTimeOffset.UtcNow,
        };
        await context.PerformanceEvaluations.AddAsync(evaluation);
        await context.SaveChangesAsync();
        return evaluation;
    }

    // N08: C -> A1 style jump (B -> A1 here, three steps) is refused on all four write paths and nothing is stored.
    [Fact]
    public async Task Calibration_MoreThanOneStepFromTheSystemTier_IsRefusedOnEveryWritePath()
    {
        var (context, service) = CreateTestEnvironment();
        var (dept, position, period, manager, staff) = await SeedBaseScenarioAsync(context);
        await AddEvaluationAsync(context, manager, period, position, 80m);
        var evaluation = await AddEvaluationAsync(context, staff, period, position, 80m);
        var adjustments = new List<CalibrationAdjustmentItemDto> { new(staff.Id, "A1", "Đề xuất vượt bậc") };

        Task[] calls =
        [
            service.SubmitDepartmentCalibrationAsync(new SubmitCalibrationRequestDto(dept.Id, period.Id, adjustments, IsDraft: true), manager.Id),
            service.SubmitDepartmentCalibrationAsync(new SubmitCalibrationRequestDto(dept.Id, period.Id, adjustments), manager.Id),
            service.SaveRankingBoardDraftAsync(new SaveRankingBoardRequestDto(dept.Id, period.Id, [new(staff.Id, "A1", "Đề xuất vượt bậc")]), manager.Id),
        ];
        foreach (var call in calls)
        {
            await AssertCalibrationNotAllowedAsync(call, staff);
        }

        var stored = await context.PerformanceEvaluations.AsNoTracking().SingleAsync(pe => pe.Id == evaluation.Id);
        Assert.DoesNotContain("CALIBRATION_JSON", stored.Comment ?? string.Empty);
        Assert.Equal(PerformanceEvaluationStatus.Calculated, stored.Status);

        // The branch adjustment works on a department already sent.
        foreach (var pe in context.PerformanceEvaluations)
        {
            pe.Status = PerformanceEvaluationStatus.Submitted;
        }
        await context.SaveChangesAsync();
        await AssertCalibrationNotAllowedAsync(
            service.SaveBranchCalibrationAdjustmentsAsync(new SubmitCalibrationRequestDto(dept.Id, period.Id, adjustments), manager.Id), staff);
        stored = await context.PerformanceEvaluations.AsNoTracking().SingleAsync(pe => pe.Id == evaluation.Id);
        Assert.DoesNotContain("CALIBRATION_JSON", stored.Comment ?? string.Empty);
        Assert.Null(stored.FinalTier);
    }

    private static async Task AssertCalibrationNotAllowedAsync(Task call, Employee staff)
    {
        var ex = await Assert.ThrowsAsync<BusinessRuleException>(() => call);
        Assert.Equal(ErrorCodes.CalibrationNotAllowed, ex.ErrorCode);
        Assert.Equal(422, ex.StatusCode);
        Assert.Contains(staff.EmployeeCode, ex.Message);
    }

    // TC-A02: 88 points, system tier A3. One step up with a reason is kept; the score and the system tier never change.
    [Fact]
    public async Task Calibration_OneStepWithAReason_IsKept_AndTheScoreAndSystemTierStay()
    {
        var (context, service) = CreateTestEnvironment();
        var (dept, position, period, manager, staff) = await SeedBaseScenarioAsync(context);
        await AddEvaluationAsync(context, manager, period, position, 80m);
        await AddEvaluationAsync(context, staff, period, position, 88m);

        await service.SubmitDepartmentCalibrationAsync(
            new SubmitCalibrationRequestDto(dept.Id, period.Id, [new(staff.Id, "A2", "Dẫn đầu huy động vốn")]),
            manager.Id);

        var row = (await service.GetDepartmentCalibrationAsync(period.Id, dept.Id, null, manager.Id))
            .RankedRoster.Single(r => r.EmployeeId == staff.Id);
        Assert.Equal(88m, row.TotalScore);
        Assert.Equal("A3", row.ProposedTier);
        Assert.Equal("A2", row.CalibratedTier);
        Assert.False(row.IsCalibrationOutdated);
    }

    // TC-A02: a different tier needs a reason except in a draft.
    [Fact]
    public async Task Calibration_WithoutAReason_IsRefusedWhenSent_ButAllowedInADraft()
    {
        var (context, service) = CreateTestEnvironment();
        var (dept, position, period, manager, staff) = await SeedBaseScenarioAsync(context);
        await AddEvaluationAsync(context, manager, period, position, 80m);
        await AddEvaluationAsync(context, staff, period, position, 88m);
        List<CalibrationAdjustmentItemDto> adjustments = [new(staff.Id, "A2")];

        var ex = await Assert.ThrowsAsync<BusinessRuleException>(() => service.SubmitDepartmentCalibrationAsync(
            new SubmitCalibrationRequestDto(dept.Id, period.Id, adjustments), manager.Id));
        Assert.Equal(ErrorCodes.CalibrationNotAllowed, ex.ErrorCode);

        var draft = await service.SubmitDepartmentCalibrationAsync(
            new SubmitCalibrationRequestDto(dept.Id, period.Id, adjustments, IsDraft: true), manager.Id);
        Assert.Equal("CALCULATED", draft.Status);
    }

    // TC-A02: a tier above the cap of a severe risk event is refused.
    [Fact]
    public async Task Calibration_AboveTheTierCap_IsRefused()
    {
        var (context, service) = CreateTestEnvironment();
        var (dept, position, period, manager, staff) = await SeedBaseScenarioAsync(context);
        await AddEvaluationAsync(context, manager, period, position, 80m);
        await AddEvaluationAsync(context, staff, period, position, 88m);
        await context.RiskEvents.AddAsync(new RiskEvent
        {
            Id = Guid.NewGuid(),
            Code = "RE-CAP",
            EmployeeId = staff.Id,
            RecordedBy = manager.Id,
            EventType = "COMPLIANCE",
            Description = "Vi phạm nghiêm trọng",
            Severity = RiskEventSeverity.Critical,
            Status = RiskEventStatus.Confirmed,
            OccurredAt = new DateTimeOffset(period.StartDate.ToDateTime(TimeOnly.MinValue).AddDays(2), TimeSpan.Zero),
            UpdatedAt = DateTimeOffset.UtcNow,
        });
        await context.SaveChangesAsync();

        var row = (await service.GetDepartmentCalibrationAsync(period.Id, dept.Id, null, manager.Id))
            .RankedRoster.Single(r => r.EmployeeId == staff.Id);
        Assert.Equal("B", row.TierCap);

        var ex = await Assert.ThrowsAsync<BusinessRuleException>(() => service.SubmitDepartmentCalibrationAsync(
            new SubmitCalibrationRequestDto(dept.Id, period.Id, [new(staff.Id, "A3", "Giữ hạng cũ")]), manager.Id));
        Assert.Equal(ErrorCodes.CalibrationNotAllowed, ex.ErrorCode);
    }

    // N09: a calibration made when the system tier was A1 no longer applies once the score falls to 80.
    [Fact]
    public async Task Calibration_MadeOnAnotherSystemTier_IsOutdated_AndTheRowShowsTheSystemTier()
    {
        var (context, service) = CreateTestEnvironment();
        var (dept, position, period, manager, staff) = await SeedBaseScenarioAsync(context);
        await AddEvaluationAsync(context, manager, period, position, 80m);
        var evaluation = await AddEvaluationAsync(context, staff, period, position, 96m);
        await service.SubmitDepartmentCalibrationAsync(
            new SubmitCalibrationRequestDto(dept.Id, period.Id, [new(staff.Id, "A2", "Một khoản chưa đối soát")], IsDraft: true),
            manager.Id);

        var tracked = await context.PerformanceEvaluations.SingleAsync(pe => pe.Id == evaluation.Id);
        tracked.TotalScore = 80m;
        await context.SaveChangesAsync();

        var row = (await service.GetDepartmentCalibrationAsync(period.Id, dept.Id, null, manager.Id))
            .RankedRoster.Single(r => r.EmployeeId == staff.Id);
        Assert.Equal("B", row.ProposedTier);
        Assert.Equal("B", row.CalibratedTier);
        Assert.True(row.IsCalibrationOutdated);
    }

    // N11: approving without any calibration keeps the system tier A1; nobody becomes B by default.
    [Fact]
    public async Task Approve_WithoutCalibration_StoresTheSystemTier_NotB()
    {
        var (context, service) = CreateTestEnvironment();
        var (dept, position, period, manager, staff) = await SeedBaseScenarioAsync(context);
        await AddEvaluationAsync(context, manager, period, position, 80m, PerformanceEvaluationStatus.Submitted);
        var evaluation = await AddEvaluationAsync(context, staff, period, position, 96m, PerformanceEvaluationStatus.Submitted);

        await service.ApproveDepartmentCalibrationAsync(dept.Id, new ApproveDepartmentRankingRequestDto(period.Id, null), manager.Id);

        var stored = await context.PerformanceEvaluations.AsNoTracking().SingleAsync(pe => pe.Id == evaluation.Id);
        Assert.Equal(PerformanceEvaluationStatus.Final, stored.Status);
        Assert.Equal("A1", stored.FinalTier);
    }

    // TC-D06: an employee in the evaluation without an evaluation blocks the approval and is named in the blockers.
    [Fact]
    public async Task Approve_WithAnEmployeeNotEvaluated_IsBlocked_AndTheBlockerNamesThem()
    {
        var (context, service) = CreateTestEnvironment();
        var (dept, position, period, manager, staff) = await SeedBaseScenarioAsync(context);
        var evaluation = await AddEvaluationAsync(context, manager, period, position, 80m, PerformanceEvaluationStatus.Submitted);

        var ex = await Assert.ThrowsAsync<ConflictException>(() => service.ApproveDepartmentCalibrationAsync(
            dept.Id, new ApproveDepartmentRankingRequestDto(period.Id, null), manager.Id));
        Assert.Equal(ErrorCodes.PerformanceEvaluationInvalidState, ex.ErrorCode);
        Assert.Contains(staff.EmployeeCode, ex.Message);

        var overview = await service.GetBranchApprovalOverviewAsync(period.Id, manager.Id);
        var blocker = Assert.Single(overview.Blockers!, b => b.EmployeeId == staff.Id);
        Assert.Equal("NOT_EVALUATED", blocker.Code);
        var stored = await context.PerformanceEvaluations.AsNoTracking().SingleAsync(pe => pe.Id == evaluation.Id);
        Assert.Equal(PerformanceEvaluationStatus.Submitted, stored.Status);
    }

    private static async Task ApproveAsync(EvaluationService service, Department dept, EvaluationPeriod period, Employee manager) =>
        await service.ApproveDepartmentCalibrationAsync(dept.Id, new ApproveDepartmentRankingRequestDto(period.Id, null), manager.Id);

    private static async Task ChangeSourcesAfterApprovalAsync(AppDbContext context, PerformanceEvaluation evaluation)
    {
        // The sources changed after the approval: the fingerprint frozen at approval no longer matches a fresh score.
        var tracked = await context.PerformanceEvaluations.SingleAsync(pe => pe.Id == evaluation.Id);
        tracked.SnapshotJson = tracked.SnapshotJson!.Replace("\"Fingerprint\":null", "\"Fingerprint\":\"OLD\"", StringComparison.Ordinal);
        Assert.Contains("\"Fingerprint\":\"OLD\"", tracked.SnapshotJson);
        await context.SaveChangesAsync();
    }

    // N12, R05: an approved result whose sources changed is stale until published, and publication is refused.
    [Fact]
    public async Task Approved_ButNotPublished_IsStillCheckedForStaleness_AndPublishIsRefused()
    {
        var (context, service) = CreateTestEnvironment();
        var (dept, position, period, manager, staff) = await SeedBaseScenarioAsync(context);
        await AddEvaluationAsync(context, manager, period, position, 80m, PerformanceEvaluationStatus.Submitted);
        var evaluation = await AddEvaluationAsync(context, staff, period, position, 96m, PerformanceEvaluationStatus.Submitted);
        await ApproveAsync(service, dept, period, manager);
        await ChangeSourcesAfterApprovalAsync(context, evaluation);

        var row = (await service.GetDepartmentCalibrationAsync(period.Id, dept.Id, null, manager.Id))
            .RankedRoster.Single(r => r.EmployeeId == staff.Id);
        Assert.True(row.IsStale);
        Assert.False(row.IsPublished);

        var ex = await Assert.ThrowsAsync<ConflictException>(() =>
            service.PublishPeriodResultsAsync(new PublishPeriodRequestDto(period.Id), manager.Id));
        Assert.Equal(ErrorCodes.EvaluationStale, ex.ErrorCode);
        Assert.Contains(staff.EmployeeCode, ex.Message);
    }

    // Contract section 1: returning an approved department reopens it with a draft snapshot so it can be recalculated.
    [Fact]
    public async Task Reject_AnApprovedUnpublishedDepartment_ReturnsItToCalculated_WithADraftSnapshot()
    {
        var (context, service) = CreateTestEnvironment();
        var (dept, position, period, manager, staff) = await SeedBaseScenarioAsync(context);
        await AddEvaluationAsync(context, manager, period, position, 80m, PerformanceEvaluationStatus.Submitted);
        var evaluation = await AddEvaluationAsync(context, staff, period, position, 96m, PerformanceEvaluationStatus.Submitted);
        await ApproveAsync(service, dept, period, manager);

        await service.RejectDepartmentCalibrationAsync(dept.Id, new RejectCalibrationRequestDto(period.Id, "Dữ liệu đổi, tính lại"), manager.Id);

        var stored = await context.PerformanceEvaluations.AsNoTracking().SingleAsync(pe => pe.Id == evaluation.Id);
        Assert.Equal(PerformanceEvaluationStatus.Calculated, stored.Status);
        Assert.Null(stored.FinalTier);
        Assert.Null(stored.ApprovedAt);
        Assert.Contains("\"Kind\":\"DRAFT\"", stored.SnapshotJson);
        Assert.True(EvaluationService.AcceptsDraftSnapshot(stored.SnapshotJson));
        Assert.Contains(context.PerformanceEvaluationHistories, h => h.PerformanceEvaluationId == evaluation.Id
            && h.FromStatus == PerformanceEvaluationStatus.Final && h.ToStatus == PerformanceEvaluationStatus.Calculated);
    }

    // TC-A02: a calibration saved as a draft without a reason cannot be sent by an empty submission, nor approved.
    [Fact]
    public async Task Calibration_DraftedWithoutAReason_IsRefusedWhenSentEmpty_AndWhenApproved()
    {
        var (context, service) = CreateTestEnvironment();
        var (dept, position, period, manager, staff) = await SeedBaseScenarioAsync(context);
        await AddEvaluationAsync(context, manager, period, position, 80m);
        await AddEvaluationAsync(context, staff, period, position, 88m);
        await service.SubmitDepartmentCalibrationAsync(
            new SubmitCalibrationRequestDto(dept.Id, period.Id, [new(staff.Id, "A2")], IsDraft: true), manager.Id);

        await AssertCalibrationNotAllowedAsync(
            service.SubmitDepartmentCalibrationAsync(new SubmitCalibrationRequestDto(dept.Id, period.Id, []), manager.Id), staff);

        foreach (var pe in context.PerformanceEvaluations)
        {
            pe.Status = PerformanceEvaluationStatus.Submitted;
        }
        await context.SaveChangesAsync();
        await AssertCalibrationNotAllowedAsync(ApproveAsync(service, dept, period, manager), staff);
    }

    // Review 5D-1 point 5: publishing never skips a department manager still waiting for the branch manager's approval.
    [Fact]
    public async Task Publish_WithADepartmentManagerNotApproved_IsRefused()
    {
        var (context, service) = CreateTestEnvironment();
        var (dept, position, period, manager, staff) = await SeedBaseScenarioAsync(context);
        var dm = await AddEvaluationAsync(context, manager, period, position, 80m);
        await AddEvaluationAsync(context, staff, period, position, 96m, PerformanceEvaluationStatus.Final);
        var tracked = await context.PerformanceEvaluations.SingleAsync(pe => pe.EmployeeId == staff.Id);
        tracked.FinalTier = "A1";
        await context.SaveChangesAsync();

        var ex = await Assert.ThrowsAsync<ConflictException>(() =>
            service.PublishPeriodResultsAsync(new PublishPeriodRequestDto(period.Id), manager.Id));
        Assert.Contains(manager.EmployeeCode, ex.Message);
        var stored = await context.PerformanceEvaluations.AsNoTracking().SingleAsync(pe => pe.Id == dm.Id);
        Assert.DoesNotContain("UNPUBLISHED_AT_LOCK", stored.SnapshotJson ?? string.Empty);
    }

    // P5D-06: approval is internal; the employee sees the tier and rank once published.
    [Fact]
    public async Task PersonalPage_ShowsTheTierAndRank_OnlyOncePublished()
    {
        var (context, service) = CreateTestEnvironment();
        var (dept, position, period, manager, staff) = await SeedBaseScenarioAsync(context);
        await AddEvaluationAsync(context, manager, period, position, 80m, PerformanceEvaluationStatus.Submitted);
        await AddEvaluationAsync(context, staff, period, position, 96m, PerformanceEvaluationStatus.Submitted);
        await ApproveAsync(service, dept, period, manager);

        var approved = await service.GetPersonalEvaluationAsync(period.Id, staff.Account!.Id);
        Assert.Null(approved.Tier);
        Assert.Null(approved.RankingPosition);
        Assert.False(approved.IsPublished);

        await service.PublishPeriodResultsAsync(new PublishPeriodRequestDto(period.Id), manager.Id);
        var published = await service.GetPersonalEvaluationAsync(period.Id, staff.Account!.Id);
        Assert.Equal("A1", published.Tier);
        Assert.NotNull(published.RankingPosition);
        Assert.True(published.IsPublished);
    }

    // Review 5D-2 point 13: a result with a fingerprint that can no longer be scored (no profile covers the period) is stale.
    [Fact]
    public async Task Evaluation_WithAFingerprint_ThatCannotBeScoredAnyMore_IsStale()
    {
        var (context, service) = CreateTestEnvironment();
        var (dept, position, period, manager, staff) = await SeedBaseScenarioAsync(context);
        await AddEvaluationAsync(context, manager, period, position, 80m);
        var evaluation = await AddEvaluationAsync(context, staff, period, position, 88m);
        evaluation.SnapshotJson = """{"Kind":"DRAFT","Fingerprint":"OLD"}""";
        // The employee moved to a position that has no profile for the period, so the result can no longer be scored.
        var unprofiled = new JobPosition
        {
            Id = Guid.NewGuid(),
            Code = "NO-PROFILE",
            Title = "Chưa có hồ sơ",
            Status = RecordStatus.Active,
            LastSyncAt = DateTimeOffset.UtcNow,
            UpdatedAt = DateTimeOffset.UtcNow,
        };
        await context.JobPositions.AddAsync(unprofiled);
        staff.JobPositionId = unprofiled.Id;
        await context.SaveChangesAsync();

        var row = (await service.GetDepartmentCalibrationAsync(period.Id, dept.Id, null, manager.Id))
            .RankedRoster.Single(r => r.EmployeeId == staff.Id);
        Assert.True(row.IsStale);
    }

    // N27: a published result keeps the rank frozen at approval on the board (and so in its export).
    [Fact]
    public async Task Board_OfAPublishedResult_ShowsTheRankFrozenInTheSnapshot()
    {
        var (context, service) = CreateTestEnvironment();
        var (dept, position, period, manager, staff) = await SeedBaseScenarioAsync(context);
        await AddEvaluationAsync(context, manager, period, position, 80m, PerformanceEvaluationStatus.Submitted);
        var evaluation = await AddEvaluationAsync(context, staff, period, position, 96m, PerformanceEvaluationStatus.Submitted);
        await ApproveAsync(service, dept, period, manager);
        await service.PublishPeriodResultsAsync(new PublishPeriodRequestDto(period.Id), manager.Id);

        var tracked = await context.PerformanceEvaluations.SingleAsync(pe => pe.Id == evaluation.Id);
        Assert.Contains("\"Rank\":1", tracked.SnapshotJson);
        tracked.SnapshotJson = tracked.SnapshotJson!.Replace("\"Rank\":1", "\"Rank\":7", StringComparison.Ordinal);
        await context.SaveChangesAsync();

        var row = (await service.GetDepartmentCalibrationAsync(period.Id, dept.Id, null, manager.Id))
            .RankedRoster.Single(r => r.EmployeeId == staff.Id);
        Assert.Equal(7, row.Rank);
        var personal = await service.GetPersonalEvaluationAsync(period.Id, staff.Account!.Id);
        Assert.Equal(7, personal.RankingPosition);
    }

    // Review 5D-BE-3 M9: a published row of the ranking board reads its penalty and risk events from the snapshot. A risk
    // event confirmed after publication changes nothing on the board.
    [Fact]
    public async Task RankingBoard_OfAPublishedRow_IgnoresARiskEventConfirmedAfterPublication()
    {
        var (context, service) = CreateTestEnvironment();
        var (dept, position, period, manager, staff) = await SeedBaseScenarioAsync(context);
        await AddEvaluationAsync(context, manager, period, position, 80m, PerformanceEvaluationStatus.Submitted);
        await AddEvaluationAsync(context, staff, period, position, 96m, PerformanceEvaluationStatus.Submitted);
        await ApproveAsync(service, dept, period, manager);
        await service.PublishPeriodResultsAsync(new PublishPeriodRequestDto(period.Id), manager.Id);
        var before = (await service.GetRankingBoardAsync(period.Id, dept.Id, null, manager.Id)).StaffRows.Single(r => r.EmployeeId == staff.Id);

        context.RiskEvents.Add(new RiskEvent
        {
            Id = Guid.NewGuid(),
            Code = "RE-M9",
            EmployeeId = staff.Id,
            RecordedBy = manager.Id,
            EventType = "COMPLIANCE",
            Description = "Xác nhận sau công bố",
            Severity = RiskEventSeverity.High,
            PenaltyPoints = 20m,
            Status = RiskEventStatus.Confirmed,
            OccurredAt = new DateTimeOffset(period.StartDate.ToDateTime(TimeOnly.MinValue).AddDays(3), TimeSpan.Zero),
            UpdatedAt = DateTimeOffset.UtcNow,
        });
        await context.SaveChangesAsync();

        var after = (await service.GetRankingBoardAsync(period.Id, dept.Id, null, manager.Id)).StaffRows.Single(r => r.EmployeeId == staff.Id);

        Assert.Equal(before.RiskPenalty.Value, after.RiskPenalty.Value);
        Assert.Equal(before.RiskEventCount.Value, after.RiskEventCount.Value);
        Assert.DoesNotContain(after.RiskEvents, r => r.Code == "RE-M9");
    }

    // N27: after publication the roster stands still. The RM moved to another department, changed position and left: the
    // old department keeps the row with its department and position, and the new department gets no row for that period.
    [Fact]
    public async Task Roster_OfAPublishedPeriod_StaysPut_WhenTheEmployeeMovesOrLeaves()
    {
        var (context, service) = CreateTestEnvironment();
        var (dept, position, period, manager, staff) = await SeedBaseScenarioAsync(context);
        await AddEvaluationAsync(context, manager, period, position, 80m, PerformanceEvaluationStatus.Submitted);
        await AddEvaluationAsync(context, staff, period, position, 96m, PerformanceEvaluationStatus.Submitted);
        await ApproveAsync(service, dept, period, manager);
        await service.PublishPeriodResultsAsync(new PublishPeriodRequestDto(period.Id), manager.Id);
        var before = await service.GetRankingBoardAsync(period.Id, dept.Id, null, manager.Id);

        var other = new Department
        {
            Id = Guid.NewGuid(),
            Code = "D-OTHER",
            Name = "Phòng khác",
            LevelType = DepartmentLevelType.Department,
            ParentDepartmentId = dept.ParentDepartmentId,
            Status = RecordStatus.Active,
            LastSyncAt = DateTimeOffset.UtcNow,
            UpdatedAt = DateTimeOffset.UtcNow,
        };
        var newPosition = new JobPosition
        {
            Id = Guid.NewGuid(),
            Code = "NEW-POS",
            Title = "Vị trí mới",
            Status = RecordStatus.Active,
            LastSyncAt = DateTimeOffset.UtcNow,
            UpdatedAt = DateTimeOffset.UtcNow,
        };
        context.AddRange(other, newPosition);
        var moved = await context.Employees.SingleAsync(e => e.Id == staff.Id);
        moved.DepartmentId = other.Id;
        moved.JobPositionId = newPosition.Id;
        moved.Status = EmployeeStatus.Terminated;
        await context.SaveChangesAsync();

        var board = await service.GetRankingBoardAsync(period.Id, dept.Id, null, manager.Id);
        Assert.Equal(before.StaffRows.Count, board.StaffRows.Count);
        var row = Assert.Single(board.StaffRows, r => r.EmployeeId == staff.Id);
        Assert.Equal(before.StaffRows.Single(r => r.EmployeeId == staff.Id).Rank, row.Rank);
        var roster = (await service.GetDepartmentCalibrationAsync(period.Id, dept.Id, null, manager.Id))
            .RankedRoster.Single(r => r.EmployeeId == staff.Id);
        Assert.Equal((dept.Id, position.Id), (roster.DepartmentId, roster.JobPositionId));

        var otherBoard = await service.GetDepartmentCalibrationAsync(period.Id, other.Id, null, manager.Id);
        Assert.DoesNotContain(otherBoard.RankedRoster, r => r.EmployeeId == staff.Id);

        var dashboard = await service.GetBranchEvaluationDashboardAsync(period.Id, null, dept.Id, manager.Id);
        var dashboardRow = Assert.Single(dashboard.StaffRows, r => r.EmployeeId == staff.Id);
        Assert.Equal(96m, dashboardRow.TotalScore);
    }

    // Review 5D point 14 (A03): the branch manager lowers an approved tier; the whole department, its team included, is
    // frozen again so the published rank follows the new tier.
    [Fact]
    public async Task BranchAdjustment_AfterApproval_RefreezesTheRanksOfTheDepartment_TeamIncluded()
    {
        var (context, service) = CreateTestEnvironment();
        var (dept, position, period, manager, x) = await SeedBaseScenarioAsync(context);
        var team = new Department
        {
            Id = Guid.NewGuid(),
            Code = "D-SALES-T1",
            Name = "Tổ 1",
            LevelType = DepartmentLevelType.Team,
            ParentDepartmentId = dept.Id,
            Status = RecordStatus.Active,
            LastSyncAt = DateTimeOffset.UtcNow,
            UpdatedAt = DateTimeOffset.UtcNow,
        };
        var y = new Employee
        {
            Id = Guid.NewGuid(),
            EmployeeCode = "NV-Y",
            FullName = "Nhân viên Y",
            Email = "y@progest.local",
            DepartmentId = team.Id,
            JobPositionId = position.Id,
            Status = EmployeeStatus.Active,
            LastSyncAt = DateTimeOffset.UtcNow,
            UpdatedAt = DateTimeOffset.UtcNow,
        };
        context.AddRange(team, y);
        await context.SaveChangesAsync();
        await AddEvaluationAsync(context, manager, period, position, 80m, PerformanceEvaluationStatus.Submitted);
        var xe = await AddEvaluationAsync(context, x, period, position, 92m, PerformanceEvaluationStatus.Submitted);
        var ye = await AddEvaluationAsync(context, y, period, position, 91m, PerformanceEvaluationStatus.Submitted);
        await ApproveAsync(service, dept, period, manager);
        Assert.Contains("\"Rank\":1,", (await context.PerformanceEvaluations.AsNoTracking().SingleAsync(pe => pe.Id == xe.Id)).SnapshotJson);

        await service.SaveBranchCalibrationAdjustmentsAsync(
            new SubmitCalibrationRequestDto(dept.Id, period.Id, [new(x.Id, "A3", "Hồ sơ tín dụng chưa đủ")]), manager.Id);
        await service.PublishPeriodResultsAsync(new PublishPeriodRequestDto(period.Id), manager.Id);

        var storedX = await context.PerformanceEvaluations.AsNoTracking().SingleAsync(pe => pe.Id == xe.Id);
        var storedY = await context.PerformanceEvaluations.AsNoTracking().SingleAsync(pe => pe.Id == ye.Id);
        Assert.Equal("A3", storedX.FinalTier);
        Assert.Contains("\"FinalTier\":\"A3\"", storedX.SnapshotJson);
        Assert.Contains("\"Rank\":2,", storedX.SnapshotJson);
        Assert.Contains("\"Rank\":1,", storedY.SnapshotJson);
        Assert.Contains(context.PerformanceEvaluationHistories, h => h.PerformanceEvaluationId == xe.Id && (h.Comment ?? string.Empty).Contains("A3", StringComparison.Ordinal));
    }

    // Review 5D point 14c: the board sends every row of the department; only the one changed tier writes history,
    // with the old tier, the new tier and the reason.
    [Fact]
    public async Task BranchAdjustment_WholeDepartmentSent_OnlyTheChangedTierWritesHistory()
    {
        var (context, service) = CreateTestEnvironment();
        var (dept, position, period, manager, x) = await SeedBaseScenarioAsync(context);
        await AddEvaluationAsync(context, manager, period, position, 80m, PerformanceEvaluationStatus.Submitted);
        var xe = await AddEvaluationAsync(context, x, period, position, 92m, PerformanceEvaluationStatus.Submitted);
        await ApproveAsync(service, dept, period, manager);
        var approved = await context.PerformanceEvaluations.AsNoTracking()
            .Where(pe => pe.EvaluationPeriodId == period.Id).ToDictionaryAsync(pe => pe.EmployeeId, pe => pe.FinalTier);
        var historyBefore = await context.PerformanceEvaluationHistories.CountAsync();

        await service.SaveBranchCalibrationAdjustmentsAsync(new SubmitCalibrationRequestDto(dept.Id, period.Id,
            [new(x.Id, "A3", "Hồ sơ tín dụng chưa đủ"), new(manager.Id, approved[manager.Id]!, null)]), manager.Id);

        var added = await context.PerformanceEvaluationHistories.AsNoTracking()
            .Where(h => (h.Comment ?? string.Empty).Contains("chỉnh loại", StringComparison.Ordinal)).ToListAsync();
        var row = Assert.Single(added);
        Assert.Equal(historyBefore + 1, await context.PerformanceEvaluationHistories.CountAsync());
        Assert.Equal(xe.Id, row.PerformanceEvaluationId);
        Assert.Contains($"{approved[x.Id]} → A3", row.Comment, StringComparison.Ordinal);
        Assert.Contains("Hồ sơ tín dụng chưa đủ", row.Comment, StringComparison.Ordinal);
    }

    // Review 5D point 14a: an employee approved in department A then moved to B stays out of B's refreeze; A's snapshot
    // is not overwritten and B's head count does not grow.
    [Fact]
    public async Task BranchAdjustment_OfTheNewDepartment_LeavesATransferredApprovalAlone()
    {
        var (context, service) = CreateTestEnvironment();
        var (dept, position, period, manager, x) = await SeedBaseScenarioAsync(context);
        var other = new Department
        {
            Id = Guid.NewGuid(),
            Code = "D-OTHER",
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
            EmployeeCode = "NV-Z",
            FullName = "Nhân viên Z",
            Email = "z@progest.local",
            DepartmentId = other.Id,
            JobPositionId = position.Id,
            Status = EmployeeStatus.Active,
            LastSyncAt = DateTimeOffset.UtcNow,
            UpdatedAt = DateTimeOffset.UtcNow,
        };
        context.AddRange(other, z);
        await context.SaveChangesAsync();
        await AddEvaluationAsync(context, manager, period, position, 80m, PerformanceEvaluationStatus.Submitted);
        var xe = await AddEvaluationAsync(context, x, period, position, 92m, PerformanceEvaluationStatus.Submitted);
        var ze = await AddEvaluationAsync(context, z, period, position, 88m, PerformanceEvaluationStatus.Submitted);
        await ApproveAsync(service, dept, period, manager);
        await ApproveAsync(service, other, period, manager);
        var snapshotX = (await context.PerformanceEvaluations.AsNoTracking().SingleAsync(pe => pe.Id == xe.Id)).SnapshotJson;

        var moved = await context.Employees.SingleAsync(e => e.Id == x.Id);
        moved.DepartmentId = other.Id;
        await context.SaveChangesAsync();
        await service.SaveBranchCalibrationAdjustmentsAsync(
            new SubmitCalibrationRequestDto(other.Id, period.Id, [new(z.Id, "B", "Chưa đạt chỉ tiêu")]), manager.Id);

        Assert.Equal(snapshotX, (await context.PerformanceEvaluations.AsNoTracking().SingleAsync(pe => pe.Id == xe.Id)).SnapshotJson);
        var storedZ = await context.PerformanceEvaluations.AsNoTracking().SingleAsync(pe => pe.Id == ze.Id);
        Assert.Equal("B", storedZ.FinalTier);
        Assert.Contains("\"RankTotal\":1", storedZ.SnapshotJson, StringComparison.Ordinal);
    }

    // Review 5D point 23: department B cannot write the evaluation that department A kept for an employee moved to B.
    // Naming that employee refuses the whole request; sending B's board leaves A's evaluation where it was.
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Calibration_OfTheNewDepartment_NeverWritesATransferredEvaluation(bool namesTheTransferred)
    {
        var (context, service) = CreateTestEnvironment();
        var (dept, position, period, manager, x) = await SeedBaseScenarioAsync(context);
        var other = new Department
        {
            Id = Guid.NewGuid(),
            Code = "D-OTHER",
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
            EmployeeCode = "NV-Z",
            FullName = "Nhân viên Z",
            Email = "z@progest.local",
            DepartmentId = other.Id,
            JobPositionId = position.Id,
            Status = EmployeeStatus.Active,
            LastSyncAt = DateTimeOffset.UtcNow,
            UpdatedAt = DateTimeOffset.UtcNow,
        };
        context.AddRange(other, z);
        await context.SaveChangesAsync();
        var xe = await AddEvaluationAsync(context, x, period, position, 92m, PerformanceEvaluationStatus.Calculated);
        xe.DepartmentId = dept.Id;
        await AddEvaluationAsync(context, z, period, position, 88m, PerformanceEvaluationStatus.Calculated);
        var moved = await context.Employees.SingleAsync(e => e.Id == x.Id);
        moved.DepartmentId = other.Id;
        await context.SaveChangesAsync();
        var before = await context.PerformanceEvaluations.AsNoTracking().SingleAsync(pe => pe.Id == xe.Id);

        if (namesTheTransferred)
        {
            await service.SubmitDepartmentCalibrationAsync(new SubmitCalibrationRequestDto(other.Id, period.Id, []), manager.Id);
            await Assert.ThrowsAsync<ValidationException>(() => service.SaveBranchCalibrationAdjustmentsAsync(
                new SubmitCalibrationRequestDto(other.Id, period.Id, [new(x.Id, "A1", "Ghi đè từ phòng B")]), manager.Id));
        }
        else
        {
            await service.SubmitDepartmentCalibrationAsync(new SubmitCalibrationRequestDto(other.Id, period.Id, []), manager.Id);
        }

        var after = await context.PerformanceEvaluations.AsNoTracking().SingleAsync(pe => pe.Id == xe.Id);
        Assert.Equal((before.Status, before.FinalTier, before.Comment), (after.Status, after.FinalTier, after.Comment));
    }

    // Review 5D item 3: the recalculation reads the stored qualitative score; without it the qualitative group is
    // GROUP_NOT_SCORED, the total is null and the evaluation would never be restaged.
    [Fact]
    public async Task BulkCalculate_UsesTheStoredQualitativeScore()
    {
        var (context, service) = CreateTestEnvironment();
        var (dept, _, period, manager, staff) = await SeedBaseScenarioAsync(context);
        var qualitativeRoot = await context.EvaluationProfileItems.FirstAsync(i => i.Name == "Van hanh & Tuan thu");
        await CompleteBaseScenarioAsync(context, period, staff);
        var roots = await context.EvaluationProfileItems.Where(i => i.ParentItemId == null).ToListAsync();
        roots.Single(i => i.Name == "Kinh doanh").WeightPercent = 40m;
        roots.Single(i => i.Name == "Chat luong dich vu").WeightPercent = 30m;
        context.EvaluationProfileItems.Add(qualitativeRoot); // a qualitative group (no KPI) of 30%
        await context.SaveChangesAsync();
        await StoreCommentAsync(context, staff, period,
            $$"""<!-- QUALITATIVE_JSON: [{"evaluationProfileItemId":"{{qualitativeRoot.Id}}","score":70,"notes":"tốt"}] -->""");
        var before = await context.PerformanceEvaluations.AsNoTracking().SingleAsync(pe => pe.EmployeeId == staff.Id);

        await service.BulkCalculateDepartmentAsync(new BulkCalculateRankingBoardRequestDto(dept.Id, period.Id), manager.Id);

        var after = await context.PerformanceEvaluations.AsNoTracking().SingleAsync(pe => pe.EmployeeId == staff.Id);
        Assert.NotNull(after.TotalScore);
        Assert.NotEqual(before.SnapshotJson, after.SnapshotJson);
        Assert.Contains("QUALITATIVE_JSON", after.Comment!, StringComparison.Ordinal);
    }

    // M7: an approved result whose sources changed before the lock keeps its stored score; today's detail is left out
    // and the snapshot says it was stale at the lock.
    [Fact]
    public async Task Lock_OfAnApprovedResultWithChangedSources_KeepsTheScore_DropsTheNewDetail_AndMarksItStale()
    {
        var (context, service) = CreateTestEnvironment();
        var (dept, position, period, manager, staff) = await SeedBaseScenarioAsync(context);
        await AddEvaluationAsync(context, manager, period, position, 80m, PerformanceEvaluationStatus.Submitted);
        var evaluation = await AddEvaluationAsync(context, staff, period, position, 96m, PerformanceEvaluationStatus.Submitted);
        await ApproveAsync(service, dept, period, manager);
        await ChangeSourcesAfterApprovalAsync(context, evaluation);

        await CreateServiceAt(context, new DateTimeOffset(2026, 11, 13, 3, 0, 0, TimeSpan.Zero)).LockDuePeriodsAsync();

        var locked = await context.PerformanceEvaluations.AsNoTracking().SingleAsync(pe => pe.Id == evaluation.Id);
        Assert.Equal(96m, locked.TotalScore);
        Assert.Contains("\"StaleAtLock\":true", locked.SnapshotJson, StringComparison.Ordinal);
        Assert.Contains("\"CriteriaGroups\":[]", locked.SnapshotJson, StringComparison.Ordinal);
        Assert.Contains("\"TotalScore\":96", locked.SnapshotJson, StringComparison.Ordinal);
    }
}
