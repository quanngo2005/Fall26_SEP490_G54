using G54.BLL.Common.Constants;
using G54.BLL.Common.Exceptions;
using G54.BLL.Dtos.Evaluation;
using G54.BLL.Dtos.Permission;
using G54.BLL.Services;
using G54.DAL;
using G54.DAL.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace G54.UnitTests;

public sealed partial class EvaluationServiceTests
{
    private static AppDbContext CreateInMemoryDbContext()
    {
        var options = new DbContextOptionsBuilder<AppDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .Options;
        return new AppDbContext(options);
    }

    // 5D (N21): the base period 2026-10 takes writes until its autoLockAt, 12/11/2026 17:00 +07; the workflow tests run inside
    // that window, after the period end so the ranking lock day has passed.
    private static readonly DateTimeOffset InsideOctoberWindow = new(2026, 11, 10, 9, 0, 0, TimeSpan.FromHours(7));

    private static (AppDbContext Context, EvaluationService Service) CreateTestEnvironment(
        bool seedDowngradeConfiguration = true, INotifier? notifier = null)
    {
        var context = CreateInMemoryDbContext();
        if (seedDowngradeConfiguration)
        {
            DowngradeTestData.Seed(context);
        }

        // Evaluation scopes at All: the scope checks are a no-op for the workflow tests in this file.
        var permissions = new FakePermissionService(
            null,
            new UserPermissionDto("evaluation", "read", "All", "EVALUATION_READ"),
            new UserPermissionDto("evaluation", "submit", "All", "EVALUATION_SUBMIT"),
            new UserPermissionDto("evaluation", "calibrate", "All", "EVALUATION_CALIBRATE"),
            new UserPermissionDto("evaluation", "finalize", "All", "EVALUATION_FINALIZE"));
        var service = new EvaluationService(
            context,
            NullLogger<EvaluationService>.Instance,
            permissions,
            new PerformanceScoreCalculator(context, new PerformanceScoreFormula()),
            time: new FixedTimeProvider(InsideOctoberWindow),
            notifier: notifier ?? new RecordingNotifier());
        return (context, service);
    }

    private static async Task<(Department Dept, JobPosition Position, EvaluationPeriod Period, Employee Manager, Employee Staff)> SeedBaseScenarioAsync(AppDbContext context)
    {
        var now = DateTimeOffset.UtcNow;

        var dept = new Department
        {
            Id = Guid.NewGuid(),
            Code = "D-SALES",
            Name = "Phòng Khách hàng Cá nhân",
            LevelType = DepartmentLevelType.Department,
            Status = RecordStatus.Active,
            LastSyncAt = now,
            UpdatedAt = now,
        };
        await context.Departments.AddAsync(dept);

        var kpiGroupKd = new KpiGroup
        {
            Id = Guid.NewGuid(),
            Code = "KD",
            Name = "Kinh doanh",
            UpdatedAt = now,
            Status = KpiStatus.Active,
        };
        var kpiGroupCldv = new KpiGroup
        {
            Id = Guid.NewGuid(),
            Code = "CLDV",
            Name = "Chất lượng dịch vụ",
            UpdatedAt = now,
            Status = KpiStatus.Active,
        };
        var kpiGroupTt = new KpiGroup
        {
            Id = Guid.NewGuid(),
            Code = "TT",
            Name = "Vận hành & Tuân thủ",
            UpdatedAt = now,
            Status = KpiStatus.Active,
        };
        await context.KpiGroups.AddRangeAsync(kpiGroupKd, kpiGroupCldv, kpiGroupTt);

        var kpiHdv = new KpiDefinition
        {
            Id = Guid.NewGuid(),
            KpiGroupId = kpiGroupKd.Id,
            Code = "HDV",
            Name = "Huy động vốn",
            Unit = "tỷ VND",
            AggregationType = KpiAggregationType.Sum,
            Direction = KpiDirection.HigherBetter,
            Status = KpiStatus.Active,
            UpdatedAt = now,
        };
        var kpiCsat = new KpiDefinition
        {
            Id = Guid.NewGuid(),
            KpiGroupId = kpiGroupCldv.Id,
            Code = "CSAT",
            Name = "Điểm hài lòng CSAT",
            Unit = "điểm",
            AggregationType = KpiAggregationType.Avg,
            Direction = KpiDirection.HigherBetter,
            Status = KpiStatus.Active,
            UpdatedAt = now,
        };
        await context.KpiDefinitions.AddRangeAsync(kpiHdv, kpiCsat);

        var profile = new EvaluationProfile
        {
            Id = Guid.NewGuid(),
            Code = "EP-SALES",
            Name = "Hồ sơ đánh giá RM Khách hàng cá nhân",
            Version = 1,
            EffectiveFrom = new DateOnly(2026, 1, 1),
            Status = EvaluationProfileStatus.Active,
            ApprovedAt = new DateTimeOffset(2025, 12, 20, 2, 0, 0, TimeSpan.Zero),
            UpdatedAt = now,
        };
        await context.EvaluationProfiles.AddAsync(profile);

        var itemKd = new EvaluationProfileItem
        {
            Id = Guid.NewGuid(),
            EvaluationProfileId = profile.Id,
            Name = "Kinh doanh",
            WeightPercent = 40m,
            DisplayOrder = 1,
            UpdatedAt = now,
        };
        var itemCldv = new EvaluationProfileItem
        {
            Id = Guid.NewGuid(),
            EvaluationProfileId = profile.Id,
            Name = "Chat luong dich vu",
            WeightPercent = 30m,
            DisplayOrder = 2,
            UpdatedAt = now,
        };
        var itemTt = new EvaluationProfileItem
        {
            Id = Guid.NewGuid(),
            EvaluationProfileId = profile.Id,
            Name = "Van hanh & Tuan thu",
            WeightPercent = 30m,
            DisplayOrder = 3,
            UpdatedAt = now,
        };
        EvaluationProfileItem Leaf(EvaluationProfileItem parent, KpiDefinition kpi) => new()
        {
            Id = Guid.NewGuid(),
            EvaluationProfileId = profile.Id,
            ParentItemId = parent.Id,
            KpiDefinitionId = kpi.Id,
            WeightPercent = 100m,
            DisplayOrder = 1,
            UpdatedAt = now,
        };
        await context.EvaluationProfileItems.AddRangeAsync(
            itemKd, itemCldv, itemTt, Leaf(itemKd, kpiHdv), Leaf(itemCldv, kpiCsat));
        var position = new JobPosition
        {
            Id = Guid.NewGuid(),
            Code = "SALES",
            Title = "RM Khách hàng cá nhân",
            Status = RecordStatus.Active,
            LastSyncAt = now,
            UpdatedAt = now,
        };
        profile.JobPositionId = position.Id;
        await context.JobPositions.AddAsync(position);

        var period = new EvaluationPeriod
        {
            Id = Guid.NewGuid(),
            Code = "2026-10",
            Name = "Tháng 10/2026",
            PeriodType = PeriodType.Month,
            StartDate = new DateOnly(2026, 10, 1),
            EndDate = new DateOnly(2026, 10, 31),
            Status = PeriodStatus.Open,
            UpdatedAt = now,
        };
        await context.EvaluationPeriods.AddAsync(period);

        var manager = new Employee
        {
            Id = Guid.NewGuid(),
            EmployeeCode = "MGR001",
            FullName = "Nguyễn Văn Quản Lý",
            Email = "manager@progest.local",
            DepartmentId = dept.Id,
            JobPositionId = position.Id,
            Status = EmployeeStatus.Active,
            LastSyncAt = now,
            UpdatedAt = now,
        };
        var managerAccount = new Account
        {
            Id = Guid.NewGuid(),
            EmployeeId = manager.Id,
            Username = manager.Email,
            PasswordHash = "hash",
            LastSyncAt = now,
            UpdatedAt = now,
        };
        manager.Account = managerAccount;
        await context.Employees.AddAsync(manager);
        await context.Accounts.AddAsync(managerAccount);

        var staff = new Employee
        {
            Id = Guid.NewGuid(),
            EmployeeCode = "NV001",
            FullName = "Trần Thị Nhân Viên",
            Email = "staff@progest.local",
            DepartmentId = dept.Id,
            JobPositionId = position.Id,
            ManagerId = manager.Id,
            Status = EmployeeStatus.Active,
            LastSyncAt = now,
            UpdatedAt = now,
        };
        var staffAccount = new Account
        {
            Id = Guid.NewGuid(),
            EmployeeId = staff.Id,
            Username = staff.Email,
            PasswordHash = "hash",
            LastSyncAt = now,
            UpdatedAt = now,
        };
        staff.Account = staffAccount;
        await context.Employees.AddAsync(staff);
        await context.Accounts.AddAsync(staffAccount);

        // Target: HDV = 10 tỷ
        var targetHdv = new TargetAssignment
        {
            Id = Guid.NewGuid(),
            EmployeeId = staff.Id,
            EvaluationPeriodId = period.Id,
            KpiDefinitionId = kpiHdv.Id,
            TargetValue = 10m,
            Version = 1,
            Status = TargetAssignmentStatus.Active,
            CreatedAt = now,
            UpdatedAt = now,
        };
        await context.TargetAssignments.AddAsync(targetHdv);

        // Actual: HDV = 10 tỷ (100% đạt)
        var actualHdv = new ActualProgress
        {
            Id = Guid.NewGuid(),
            TargetAssignmentId = targetHdv.Id,
            Value = 10m,
            ProgressDate = new DateOnly(2026, 10, 15),
            Status = ActualProgressStatus.Valid,
            UpdatedAt = now,
        };
        await context.ActualProgresses.AddAsync(actualHdv);

        await context.SaveChangesAsync();

        return (dept, position, period, manager, staff);
    }

    /// <summary>
    /// Leaves nothing missing (P5D-04): drops the group nobody can score and gives each employee a target and a full actual
    /// for the KPIs of the base scenario they have none for, so everyone scores 100 before risk.
    /// </summary>
    private static async Task CompleteBaseScenarioAsync(AppDbContext context, EvaluationPeriod period, params Employee[] employees)
    {
        var roots = await context.EvaluationProfileItems.Where(i => i.ParentItemId == null).ToListAsync();
        context.EvaluationProfileItems.Remove(roots.Single(i => i.Name == "Van hanh & Tuan thu"));
        roots.Single(i => i.Name == "Kinh doanh").WeightPercent = 60m;
        roots.Single(i => i.Name == "Chat luong dich vu").WeightPercent = 40m;
        foreach (var employee in employees)
        {
            foreach (var kpi in await context.KpiDefinitions.ToListAsync())
            {
                if (await context.TargetAssignments.AnyAsync(t => t.EmployeeId == employee.Id && t.KpiDefinitionId == kpi.Id))
                {
                    continue;
                }

                var target = new TargetAssignment
                {
                    Id = Guid.NewGuid(),
                    EmployeeId = employee.Id,
                    EvaluationPeriodId = period.Id,
                    KpiDefinitionId = kpi.Id,
                    TargetValue = 10m,
                    Version = 1,
                    Status = TargetAssignmentStatus.Active,
                    CreatedAt = DateTimeOffset.UtcNow,
                    UpdatedAt = DateTimeOffset.UtcNow,
                };
                context.TargetAssignments.Add(target);
                context.ActualProgresses.Add(new ActualProgress
                {
                    Id = Guid.NewGuid(),
                    TargetAssignmentId = target.Id,
                    Value = 10m,
                    ProgressDate = new DateOnly(2026, 10, 15),
                    Status = ActualProgressStatus.Valid,
                    UpdatedAt = DateTimeOffset.UtcNow,
                });
            }
        }

        await context.SaveChangesAsync();
    }

    [Fact]
    public async Task GetEvaluationFormAsync_ReturnsPrepopulatedForm()
    {
        var (context, service) = CreateTestEnvironment();
        var (_, _, period, manager, staff) = await SeedBaseScenarioAsync(context);

        var form = await service.GetEvaluationFormAsync(staff.Id, period.Id, manager.Id);

        Assert.NotNull(form);
        Assert.Equal(staff.Id, form.Employee.Id);
        Assert.Equal("NV001", form.Employee.EmployeeCode);
        Assert.Equal(period.Id, form.Period.Id);
        Assert.Equal("EP-SALES", form.Profile.Code);
        Assert.Equal(2, form.CriteriaGroups.Count);
        Assert.DoesNotContain(form.CriteriaGroups, g => g.IsQualitative);
        Assert.True(form.CanEdit);
        Assert.NotNull(form.CriteriaSummary);
        Assert.Equal(1, form.CriteriaSummary!.AchievedCount);
        Assert.Equal(0, form.CriteriaSummary.NearCount);
        Assert.Equal(1, form.CriteriaSummary.BelowCount);
        Assert.Equal(2, form.CriteriaSummary.TotalCount);
        Assert.Equal(50m, form.CriteriaSummary.AchievedRatePercent);
        Assert.NotNull(form.SlaSummary);
        Assert.NotNull(form.FormSettings);
        Assert.Equal(1000, form.FormSettings!.MaxCommentLength);
        Assert.Equal(100m, form.FormSettings.KpiMetThresholdPercent);
        Assert.Equal(85m, form.FormSettings.KpiNearThresholdPercent);

        var kdGroup = form.CriteriaGroups.First(g => g.GroupCode == "KD");
        Assert.Equal(40m, kdGroup.WeightPercent); // P5D-04: the approved weight, never moved from the unscored group
        Assert.Single(kdGroup.KpiItems);

        var hdvItem = kdGroup.KpiItems[0];
        Assert.Equal("HDV", hdvItem.KpiCode);
        Assert.Equal(10m, hdvItem.TargetValue);
        Assert.Equal(10m, hdvItem.ActualValue);
        Assert.Equal(100m, hdvItem.AchievementPercent);
        Assert.Equal(100m, hdvItem.WeightPercent);
        Assert.NotEqual(Guid.Empty, kdGroup.EvaluationProfileItemId);
        Assert.Equal("Kinh doanh", kdGroup.GroupName);
    }

    [Fact]
    public async Task GetEvaluationFormAsync_ThrowsNotFound_WhenEmployeeMissing()
    {
        var (context, service) = CreateTestEnvironment();
        var (_, _, period, manager, _) = await SeedBaseScenarioAsync(context);

        await Assert.ThrowsAsync<NotFoundException>(() =>
            service.GetEvaluationFormAsync(Guid.NewGuid(), period.Id, manager.Id));
    }

    [Fact]
    public async Task ExportEvaluationFormAsync_ReturnsWorkbookNamedAfterEmployeeAndPeriod()
    {
        var (context, service) = CreateTestEnvironment();
        var (_, _, period, manager, staff) = await SeedBaseScenarioAsync(context);

        var export = await service.ExportEvaluationFormAsync(staff.Id, period.Id, manager.Id);

        Assert.Equal((byte)'P', export.Content[0]);
        Assert.Equal((byte)'K', export.Content[1]);
        Assert.Equal($"danh-gia-nhan-vien-NV001-{period.Code}.xlsx", export.FileName);
    }

    [Fact]
    public async Task ExportEvaluationFormAsync_ThrowsNotFound_WhenEmployeeMissing()
    {
        var (context, service) = CreateTestEnvironment();
        var (_, _, period, manager, _) = await SeedBaseScenarioAsync(context);

        await Assert.ThrowsAsync<NotFoundException>(() =>
            service.ExportEvaluationFormAsync(Guid.NewGuid(), period.Id, manager.Id));
    }

    [Fact]
    public async Task SubmitEvaluationAsync_ThrowsBusinessRule_WhenManagerEvaluatesSelf_EnforcingBR02()
    {
        var (context, service) = CreateTestEnvironment();
        var (_, _, period, manager, _) = await SeedBaseScenarioAsync(context);

        var request = new SubmitEvaluationRequestDto(
            EmployeeId: manager.Id, // Self-evaluation attempt
            PeriodId: period.Id,
            Comment: "Self evaluation");

        var ex = await Assert.ThrowsAsync<BusinessRuleException>(() =>
            service.SubmitEvaluationAsync(request, manager.Id));

        Assert.Equal(ErrorCodes.MakerCannotBeChecker, ex.ErrorCode);
    }

    [Fact]
    public async Task SubmitEvaluationAsync_ThrowsBusinessRule_WhenPeriodIsLocked()
    {
        var (context, service) = CreateTestEnvironment();
        var (_, _, period, manager, staff) = await SeedBaseScenarioAsync(context);

        period.Status = PeriodStatus.Locked;
        await context.SaveChangesAsync();

        var request = new SubmitEvaluationRequestDto(
            EmployeeId: staff.Id,
            PeriodId: period.Id,
            Comment: "Attempt on locked period");

        var ex = await Assert.ThrowsAsync<BusinessRuleException>(() =>
            service.SubmitEvaluationAsync(request, manager.Id));

        Assert.Equal(409, ex.StatusCode);
    }

    [Fact]
    public async Task SubmitEvaluationAsync_CalculatesScoreAndSavesCoachingPlan_Successfully()
    {
        var (context, service) = CreateTestEnvironment();
        var (_, _, period, manager, staff) = await SeedBaseScenarioAsync(context);
        await CompleteBaseScenarioAsync(context, period, staff);

        var request = new SubmitEvaluationRequestDto(
            EmployeeId: staff.Id,
            PeriodId: period.Id,
            Comment: "Hoàn thành tốt nhiệm vụ.",
            CoachingPlan: "Tham gia khóa đào tạo kỹ năng bán chéo nâng cao",
            CoachingRequired: true,
            IsDraft: false);

        var result = await service.SubmitEvaluationAsync(request, manager.Id);

        Assert.NotNull(result);
        Assert.Equal(staff.Id, result.EmployeeId);
        Assert.Equal("CALCULATED", result.Status);
        Assert.Equal(100m, result.TotalScore);

        // Verify entity persisted in database
        var savedEvaluation = await context.PerformanceEvaluations
            .FirstOrDefaultAsync(pe => pe.EmployeeId == staff.Id && pe.EvaluationPeriodId == period.Id);

        Assert.NotNull(savedEvaluation);
        Assert.Equal(result.TotalScore, savedEvaluation.TotalScore);
        Assert.Equal(PerformanceEvaluationStatus.Calculated, savedEvaluation.Status);
        Assert.Contains("Tham gia khóa đào tạo kỹ năng bán chéo nâng cao", savedEvaluation.Comment);
    }

    [Fact]
    public async Task GetDepartmentEmployeesForEvaluationAsync_ShowsGeneralQualitativeScore_WhenOneWasSaved()
    {
        var (context, service) = CreateTestEnvironment();
        var (_, _, period, manager, staff) = await SeedBaseScenarioAsync(context);

        // Above the 0-100 group scale, stored as a legacy GENERAL_QUALITATIVE_SCORE marker in the evaluation comment.
        const decimal generalScore = 150m;
        await StoreCommentAsync(context, staff, period, $"<!-- GENERAL_QUALITATIVE_SCORE: {generalScore} -->");

        var rows = await service.GetDepartmentEmployeesForEvaluationAsync(period.Id, staff.DepartmentId, manager.Id);

        Assert.Equal(generalScore, rows.Single(r => r.EmployeeId == staff.Id).QualitativeScore);
    }

    [Fact]
    public async Task SubmitEvaluationAsync_DeductsRiskPenalty_WhenRiskEventsOccurred()
    {
        var (context, service) = CreateTestEnvironment();
        var (_, _, period, manager, staff) = await SeedBaseScenarioAsync(context);

        // Add a CRITICAL risk event during period (penalty = 20 points)
        var risk = new RiskEvent
        {
            Id = Guid.NewGuid(),
            EmployeeId = staff.Id,
            Code = "RSK-001",
            EventType = "VI_PHAM_QUY_TRINH",
            Description = "Lỗi nghiêm trọng giao dịch không kiểm tra CMND",
            Severity = RiskEventSeverity.Critical,
            Status = RiskEventStatus.Confirmed,
            OccurredAt = new DateTimeOffset(2026, 10, 10, 8, 0, 0, TimeSpan.Zero),
            UpdatedAt = DateTimeOffset.UtcNow,
        };
        await context.RiskEvents.AddAsync(risk);
        await context.SaveChangesAsync();

        // Both quantitative KPIs reach 100%, so quantitative weighted score = 100 and Critical risk deducts 20 -> 80.
        var csatKpi = await context.KpiDefinitions.SingleAsync(k => k.Code == "CSAT");
        var csatTarget = new TargetAssignment
        {
            Id = Guid.NewGuid(),
            EmployeeId = staff.Id,
            EvaluationPeriodId = period.Id,
            KpiDefinitionId = csatKpi.Id,
            TargetValue = 10m,
            Version = 1,
            Status = TargetAssignmentStatus.Active,
            CreatedAt = DateTimeOffset.UtcNow,
            UpdatedAt = DateTimeOffset.UtcNow,
        };
        await context.TargetAssignments.AddAsync(csatTarget);
        await context.ActualProgresses.AddAsync(new ActualProgress
        {
            Id = Guid.NewGuid(),
            TargetAssignmentId = csatTarget.Id,
            Value = 10m,
            ProgressDate = new DateOnly(2026, 10, 15),
            Status = ActualProgressStatus.Valid,
            UpdatedAt = DateTimeOffset.UtcNow,
        });
        await context.SaveChangesAsync();

        await CompleteBaseScenarioAsync(context, period, staff);
        var request = new SubmitEvaluationRequestDto(
            EmployeeId: staff.Id,
            PeriodId: period.Id,
            Comment: "Có vi phạm nghiêm trọng trong kỳ",
            IsDraft: false);

        var result = await service.SubmitEvaluationAsync(request, manager.Id);

        Assert.NotNull(result);
        Assert.Equal(80m, result.TotalScore);
        // Tier is null on submit until assigned on the Ranking/Calibration screen
        Assert.Null(result.ProposedTier);
    }

    // ----- Downgrade: every place that decides a tier must apply it the same way ------------

    private static async Task<PerformanceEvaluation> AddScoredEvaluationAsync(
        AppDbContext context, Employee employee, EvaluationPeriod period, EvaluationProfile profile, decimal score,
        PerformanceEvaluationStatus status = PerformanceEvaluationStatus.Calculated)
    {
        var evaluation = new PerformanceEvaluation
        {
            Id = Guid.NewGuid(),
            EmployeeId = employee.Id,
            EvaluationPeriodId = period.Id,
            EvaluationProfileId = profile.Id,
            TotalScore = score,
            Status = status,
            CalculatedAt = DateTimeOffset.UtcNow,
            UpdatedAt = DateTimeOffset.UtcNow,
        };
        await context.PerformanceEvaluations.AddAsync(evaluation);
        await context.SaveChangesAsync();
        return evaluation;
    }

    private static async Task AddRiskEventAsync(
        AppDbContext context, Employee employee, Employee recorder, RiskEventSeverity severity,
        RiskEventStatus status = RiskEventStatus.Confirmed, DateTimeOffset? occurredAt = null)
    {
        await context.RiskEvents.AddAsync(new RiskEvent
        {
            Id = Guid.NewGuid(),
            EmployeeId = employee.Id,
            RecordedBy = recorder.Id,
            Code = $"RSK-{Guid.NewGuid():N}"[..12],
            EventType = "PROCEDURE_VIOLATION",
            Description = "Procedure violation",
            Severity = severity,
            Status = status,
            OccurredAt = occurredAt ?? new DateTimeOffset(2026, 10, 10, 8, 0, 0, TimeSpan.Zero),
            UpdatedAt = DateTimeOffset.UtcNow,
        });
        await context.SaveChangesAsync();
    }

    [Fact]
    public async Task Downgrade_CapsTheRosterTier_AndTheCalibrationTier_ForAnEmployeeWithASevereRiskEvent()
    {
        var (context, service) = CreateTestEnvironment();
        var (dept, position, period, manager, staff) = await SeedBaseScenarioAsync(context);
        var profile = context.EvaluationProfiles.Single(ep => ep.JobPositionId == position.Id);
        await AddScoredEvaluationAsync(context, staff, period, profile, 98m);
        await AddRiskEventAsync(context, staff, manager, RiskEventSeverity.Critical);

        var roster = await service.GetDepartmentEmployeesForEvaluationAsync(period.Id, dept.Id, manager.Id);
        var calibration = await service.GetDepartmentCalibrationAsync(period.Id, dept.Id, null, manager.Id);

        var rosterTier = roster.Single(r => r.EmployeeId == staff.Id).ProposedTier;
        var calibrationTier = calibration.RankedRoster.Single(r => r.EmployeeId == staff.Id).ProposedTier;
        Assert.Equal("B", rosterTier);
        Assert.Equal(rosterTier, calibrationTier);
    }

    [Fact]
    public async Task Downgrade_IsNotAppliedToAnEmployeeWithoutASevereRiskEvent()
    {
        var (context, service) = CreateTestEnvironment();
        var (dept, position, period, manager, staff) = await SeedBaseScenarioAsync(context);
        var profile = context.EvaluationProfiles.Single(ep => ep.JobPositionId == position.Id);
        await AddScoredEvaluationAsync(context, staff, period, profile, 98m);

        var roster = await service.GetDepartmentEmployeesForEvaluationAsync(period.Id, dept.Id, manager.Id);

        Assert.Equal("A1", roster.Single(r => r.EmployeeId == staff.Id).ProposedTier);
    }

    [Fact]
    public async Task Downgrade_IgnoresADismissedRiskEvent_AndOneOutsideThePeriod()
    {
        var (context, service) = CreateTestEnvironment();
        var (dept, position, period, manager, staff) = await SeedBaseScenarioAsync(context);
        var profile = context.EvaluationProfiles.Single(ep => ep.JobPositionId == position.Id);
        await AddScoredEvaluationAsync(context, staff, period, profile, 98m);
        await AddRiskEventAsync(context, staff, manager, RiskEventSeverity.Critical, RiskEventStatus.Dismissed);
        await AddRiskEventAsync(
            context, staff, manager, RiskEventSeverity.Critical,
            occurredAt: new DateTimeOffset(2026, 9, 30, 23, 0, 0, TimeSpan.FromHours(7))); // Vietnamese day (P5Y-04)

        var roster = await service.GetDepartmentEmployeesForEvaluationAsync(period.Id, dept.Id, manager.Id);

        Assert.Equal("A1", roster.Single(r => r.EmployeeId == staff.Id).ProposedTier);
    }

    [Fact]
    public async Task Downgrade_CountsTowardsTheTierAQuotaInTheApprovalOverview_LikeTheCalibrationScreen()
    {
        var (context, service) = CreateTestEnvironment();
        var (dept, position, period, manager, staff) = await SeedBaseScenarioAsync(context);
        var profile = context.EvaluationProfiles.Single(ep => ep.JobPositionId == position.Id);
        await AddScoredEvaluationAsync(context, staff, period, profile, 98m, PerformanceEvaluationStatus.Submitted);
        await AddRiskEventAsync(context, staff, manager, RiskEventSeverity.Critical);

        var overview = await service.GetBranchApprovalOverviewAsync(period.Id, manager.Id);

        var summary = overview.Departments.Single(d => d.DepartmentId == dept.Id);
        Assert.Equal(0, summary.TierACount);
        Assert.True(summary.TierBCount >= 1);
    }

    [Fact]
    public async Task Downgrade_ApprovalOverview_WithoutARiskEvent_CountsTheEmployeeInTierA()
    {
        var (context, service) = CreateTestEnvironment();
        var (dept, position, period, manager, staff) = await SeedBaseScenarioAsync(context);
        var profile = context.EvaluationProfiles.Single(ep => ep.JobPositionId == position.Id);
        await AddScoredEvaluationAsync(context, staff, period, profile, 98m, PerformanceEvaluationStatus.Submitted);

        var overview = await service.GetBranchApprovalOverviewAsync(period.Id, manager.Id);

        Assert.Equal(1, overview.Departments.Single(d => d.DepartmentId == dept.Id).TierACount);
    }

    [Fact]
    public async Task Downgrade_ReadsTheConfigurationFromTheDatabase_NotFromTheCode()
    {
        // Different from the defaults: the downgrade caps at A3 and triggers from High upwards.
        var context = CreateInMemoryDbContext();
        DowngradeTestData.Seed(context, downgradeSeverity: RiskEventSeverity.High, downgradeCapTier: "A3");
        var permissions = new FakePermissionService(
            null,
            new UserPermissionDto("evaluation", "read", "All", "EVALUATION_READ"));
        var service = new EvaluationService(
            context,
            NullLogger<EvaluationService>.Instance,
            permissions,
            new PerformanceScoreCalculator(context, new PerformanceScoreFormula()),
            new RecordingNotifier());
        var (dept, position, period, manager, staff) = await SeedBaseScenarioAsync(context);
        var profile = context.EvaluationProfiles.Single(ep => ep.JobPositionId == position.Id);
        await AddScoredEvaluationAsync(context, staff, period, profile, 98m);
        await AddRiskEventAsync(context, staff, manager, RiskEventSeverity.High);

        var roster = await service.GetDepartmentEmployeesForEvaluationAsync(period.Id, dept.Id, manager.Id);

        Assert.Equal("A3", roster.Single(r => r.EmployeeId == staff.Id).ProposedTier);
    }

    [Fact]
    public async Task Downgrade_WithoutConfiguration_FailsClearlyInsteadOfUsingBuiltInNumbers()
    {
        var (context, service) = CreateTestEnvironment(seedDowngradeConfiguration: false);
        var (dept, position, period, manager, staff) = await SeedBaseScenarioAsync(context);
        var profile = context.EvaluationProfiles.Single(ep => ep.JobPositionId == position.Id);
        await AddScoredEvaluationAsync(context, staff, period, profile, 98m);

        var ex = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            service.GetDepartmentEmployeesForEvaluationAsync(period.Id, dept.Id, manager.Id));

        Assert.Contains("ranking_tier_threshold", ex.Message);
    }

    [Fact]
    public async Task GetEvaluationPeriodsAsync_ReturnsPeriods()
    {
        var (context, service) = CreateTestEnvironment();
        await SeedBaseScenarioAsync(context);

        var periods = await service.GetEvaluationPeriodsAsync();

        Assert.NotEmpty(periods);
        Assert.Contains(periods, p => p.Code == "2026-10");
    }

    [Fact]
    public async Task GetDepartmentEmployeesForEvaluationAsync_ReturnsRoster()
    {
        var (context, service) = CreateTestEnvironment();
        var (dept, _, period, manager, staff) = await SeedBaseScenarioAsync(context);

        var roster = await service.GetDepartmentEmployeesForEvaluationAsync(period.Id, dept.Id, manager.Id);

        Assert.NotEmpty(roster);
        Assert.Contains(roster, r => r.EmployeeId == staff.Id);
    }

    [Fact]
    public async Task GetDepartmentCalibrationAsync_ReturnsRankedRoster_AndGaussianPoints_AndQuota()
    {
        var (context, service) = CreateTestEnvironment();
        var (dept, position, period, manager, staff) = await SeedBaseScenarioAsync(context);

        var staff2 = new Employee
        {
            Id = Guid.NewGuid(),
            EmployeeCode = "NV002",
            FullName = "Lê Văn B",
            Email = "staff2@progest.local",
            DepartmentId = dept.Id,
            JobPositionId = position.Id,
            ManagerId = manager.Id,
            Status = EmployeeStatus.Active,
            LastSyncAt = DateTimeOffset.UtcNow,
            UpdatedAt = DateTimeOffset.UtcNow,
        };
        await context.Employees.AddAsync(staff2);

        var eval1 = new PerformanceEvaluation
        {
            Id = Guid.NewGuid(),
            EmployeeId = staff.Id,
            EvaluationPeriodId = period.Id,
            EvaluationProfileId = context.EvaluationProfiles.Single(ep => ep.JobPositionId == position.Id).Id,
            TotalScore = 90m,
            Status = PerformanceEvaluationStatus.Calculated,
            CalculatedAt = DateTimeOffset.UtcNow,
            UpdatedAt = DateTimeOffset.UtcNow,
        };
        var eval2 = new PerformanceEvaluation
        {
            Id = Guid.NewGuid(),
            EmployeeId = staff2.Id,
            EvaluationPeriodId = period.Id,
            EvaluationProfileId = context.EvaluationProfiles.Single(ep => ep.JobPositionId == position.Id).Id,
            TotalScore = 75m,
            Status = PerformanceEvaluationStatus.Calculated,
            CalculatedAt = DateTimeOffset.UtcNow,
            UpdatedAt = DateTimeOffset.UtcNow,
        };
        await context.PerformanceEvaluations.AddRangeAsync(eval1, eval2);
        await context.SaveChangesAsync();

        var result = await service.GetDepartmentCalibrationAsync(period.Id, dept.Id, null, manager.Id);

        Assert.NotNull(result);
        Assert.Equal(dept.Id, result.Department.Id);
        Assert.True(result.RankedRoster.Count >= 2);
        Assert.Equal(staff.Id, result.RankedRoster[0].EmployeeId);
        Assert.Equal(1, result.RankedRoster[0].Rank);
        Assert.NotEmpty(result.BellCurve.Points);
        Assert.NotNull(result.Quota);
        Assert.True(result.Quota.MaxTierAQuota >= 1);
    }

    [Fact]
    public async Task SubmitDepartmentCalibrationAsync_SavesDraft_WithoutEnforcingTierACap()
    {
        var (context, service) = CreateTestEnvironment();
        var (dept, position, period, manager, staff) = await SeedBaseScenarioAsync(context);

        var eval = new PerformanceEvaluation
        {
            Id = Guid.NewGuid(),
            EmployeeId = staff.Id,
            EvaluationPeriodId = period.Id,
            EvaluationProfileId = context.EvaluationProfiles.Single(ep => ep.JobPositionId == position.Id).Id,
            TotalScore = 80m,
            Status = PerformanceEvaluationStatus.Calculated,
            CalculatedAt = DateTimeOffset.UtcNow,
            UpdatedAt = DateTimeOffset.UtcNow,
        };
        await context.PerformanceEvaluations.AddAsync(eval);
        await context.SaveChangesAsync();

        var request = new SubmitCalibrationRequestDto(
            DepartmentId: dept.Id,
            PeriodId: period.Id,
            Adjustments: new List<CalibrationAdjustmentItemDto>
            {
                // P5A-02: one step above the system tier B; a draft never enforces the tier A quota.
                new(staff.Id, "A3", null, false)
            },
            Notes: "Lưu nháp thử nghiệm",
            IsDraft: true);

        var result = await service.SubmitDepartmentCalibrationAsync(request, manager.Id);

        Assert.NotNull(result);
        Assert.Equal("CALCULATED", result.Status);

        var updatedEval = await context.PerformanceEvaluations.FindAsync(eval.Id);
        Assert.NotNull(updatedEval);
        Assert.Contains("CALIBRATION_JSON", updatedEval.Comment);
    }

    [Fact]
    public async Task SubmitDepartmentCalibrationAsync_RejectsAnUnknownTier_AndStoresNothing()
    {
        var (context, service) = CreateTestEnvironment();
        var (dept, position, period, manager, staff) = await SeedBaseScenarioAsync(context);

        var eval = new PerformanceEvaluation
        {
            Id = Guid.NewGuid(),
            EmployeeId = staff.Id,
            EvaluationPeriodId = period.Id,
            EvaluationProfileId = context.EvaluationProfiles.Single(ep => ep.JobPositionId == position.Id).Id,
            TotalScore = 80m,
            Status = PerformanceEvaluationStatus.Calculated,
            CalculatedAt = DateTimeOffset.UtcNow,
            UpdatedAt = DateTimeOffset.UtcNow,
        };
        await context.PerformanceEvaluations.AddAsync(eval);
        await context.SaveChangesAsync();

        var request = new SubmitCalibrationRequestDto(
            DepartmentId: dept.Id,
            PeriodId: period.Id,
            Adjustments: new List<CalibrationAdjustmentItemDto> { new(staff.Id, "ZZ", "Tier không tồn tại", false) },
            Notes: null,
            IsDraft: false);

        await Assert.ThrowsAsync<ValidationException>(() => service.SubmitDepartmentCalibrationAsync(request, manager.Id));

        var stored = await context.PerformanceEvaluations.FindAsync(eval.Id);
        Assert.DoesNotContain("CALIBRATION_JSON", stored!.Comment ?? string.Empty);
        Assert.Equal(PerformanceEvaluationStatus.Calculated, stored.Status);
    }

    [Fact]
    public async Task SaveRankingBoardDraftAsync_RejectsAnUnknownTier_AndStoresNothing()
    {
        var (context, service) = CreateTestEnvironment();
        var (dept, position, period, manager, staff) = await SeedBaseScenarioAsync(context);
        var eval = new PerformanceEvaluation
        {
            Id = Guid.NewGuid(),
            EmployeeId = staff.Id,
            EvaluationPeriodId = period.Id,
            EvaluationProfileId = context.EvaluationProfiles.Single(ep => ep.JobPositionId == position.Id).Id,
            TotalScore = 80m,
            Status = PerformanceEvaluationStatus.Calculated,
            CalculatedAt = DateTimeOffset.UtcNow,
            UpdatedAt = DateTimeOffset.UtcNow,
        };
        await context.PerformanceEvaluations.AddAsync(eval);
        await context.SaveChangesAsync();

        var request = new SaveRankingBoardRequestDto(dept.Id, period.Id, [new RankingBoardAdjustmentItemDto(staff.Id, "ZZ", "Tier không tồn tại")]);

        await Assert.ThrowsAsync<ValidationException>(() => service.SaveRankingBoardDraftAsync(request, manager.Id));

        var stored = await context.PerformanceEvaluations.FindAsync(eval.Id);
        Assert.DoesNotContain("CALIBRATION_JSON", stored!.Comment ?? string.Empty);
    }

    [Fact]
    public async Task SubmitDepartmentCalibrationAsync_ThrowsBusinessRuleException_WhenTierAExceedsCap()
    {
        var (context, service) = CreateTestEnvironment();
        var (dept, position, period, manager, _) = await SeedBaseScenarioAsync(context);

        var staffList = new List<Employee>();
        var evalList = new List<PerformanceEvaluation>();
        for (int i = 1; i <= 10; i++)
        {
            var emp = new Employee
            {
                Id = Guid.NewGuid(),
                EmployeeCode = $"EMP{i:D3}",
                FullName = $"Nhân Viên {i}",
                Email = $"emp{i}@progest.local",
                DepartmentId = dept.Id,
                JobPositionId = position.Id,
                ManagerId = manager.Id,
                Status = EmployeeStatus.Active,
                LastSyncAt = DateTimeOffset.UtcNow,
                UpdatedAt = DateTimeOffset.UtcNow,
            };
            staffList.Add(emp);

            evalList.Add(new PerformanceEvaluation
            {
                Id = Guid.NewGuid(),
                EmployeeId = emp.Id,
                EvaluationPeriodId = period.Id,
                EvaluationProfileId = context.EvaluationProfiles.Single(ep => ep.JobPositionId == position.Id).Id,
                TotalScore = 70m + i,
                Status = PerformanceEvaluationStatus.Calculated,
                CalculatedAt = DateTimeOffset.UtcNow,
                UpdatedAt = DateTimeOffset.UtcNow,
            });
        }
        await context.Employees.AddRangeAsync(staffList);
        await context.PerformanceEvaluations.AddRangeAsync(evalList);
        await context.SaveChangesAsync();

        var adjustments = new List<CalibrationAdjustmentItemDto>
        {
            new(staffList[0].Id, "A1", "Vượt trội 1", false),
            new(staffList[1].Id, "A1", "Vượt trội 2", false),
            new(staffList[2].Id, "A2", "Vượt trội 3", false),
            new(staffList[3].Id, "A3", "Vượt trội 4", false),
        };

        var request = new SubmitCalibrationRequestDto(
            DepartmentId: dept.Id,
            PeriodId: period.Id,
            Adjustments: adjustments,
            Notes: "Trình duyệt vượt hạn mức",
            IsDraft: false);

        var ex = await Assert.ThrowsAsync<BusinessRuleException>(() =>
            service.SubmitDepartmentCalibrationAsync(request, manager.Id));

        Assert.Equal(ErrorCodes.TierAQuotaExceeded, ex.ErrorCode);
    }

    [Fact]
    public async Task SubmitDepartmentCalibrationAsync_UpdatesStatusToInReview_WhenValid()
    {
        var (context, service) = CreateTestEnvironment();
        var (dept, position, period, manager, staff) = await SeedBaseScenarioAsync(context);

        var eval = new PerformanceEvaluation
        {
            Id = Guid.NewGuid(),
            EmployeeId = staff.Id,
            EvaluationPeriodId = period.Id,
            EvaluationProfileId = context.EvaluationProfiles.Single(ep => ep.JobPositionId == position.Id).Id,
            TotalScore = 88m,
            Status = PerformanceEvaluationStatus.Calculated,
            CalculatedAt = DateTimeOffset.UtcNow,
            UpdatedAt = DateTimeOffset.UtcNow,
        };
        await context.PerformanceEvaluations.AddAsync(eval);
        await context.SaveChangesAsync();

        var request = new SubmitCalibrationRequestDto(
            DepartmentId: dept.Id,
            PeriodId: period.Id,
            Adjustments: new List<CalibrationAdjustmentItemDto>
            {
                new(staff.Id, "A2", "Đạt chuẩn nâng hạng A2", false)
            },
            Notes: "Trình duyệt đúng quota",
            IsDraft: false);

        var result = await service.SubmitDepartmentCalibrationAsync(request, manager.Id);

        Assert.NotNull(result);
        Assert.Equal("SUBMITTED", result.Status);
        Assert.True(result.IsQuotaCompliant);

        var updatedEval = await context.PerformanceEvaluations.FindAsync(eval.Id);
        Assert.NotNull(updatedEval);
        Assert.Equal(PerformanceEvaluationStatus.Submitted, updatedEval.Status);
    }

    [Fact]
    public async Task GetBranchApprovalOverviewAsync_ReturnsAllDepartments_AndBranchTotals()
    {
        var (context, service) = CreateTestEnvironment();
        var (dept, position, period, manager, staff) = await SeedBaseScenarioAsync(context);

        var eval = new PerformanceEvaluation
        {
            Id = Guid.NewGuid(),
            EmployeeId = staff.Id,
            EvaluationPeriodId = period.Id,
            EvaluationProfileId = context.EvaluationProfiles.Single(ep => ep.JobPositionId == position.Id).Id,
            TotalScore = 85m,
            Status = PerformanceEvaluationStatus.Submitted,
            CalculatedAt = DateTimeOffset.UtcNow,
            UpdatedAt = DateTimeOffset.UtcNow,
        };
        await context.PerformanceEvaluations.AddAsync(eval);
        await context.SaveChangesAsync();

        var overview = await service.GetBranchApprovalOverviewAsync(period.Id, manager.Id);

        Assert.NotNull(overview);
        Assert.Equal(period.Id, overview.Period.Id);
        Assert.NotEmpty(overview.Departments);
        Assert.Contains(overview.Departments, d => d.DepartmentId == dept.Id);
        Assert.True(overview.TotalEvaluated >= 1);
    }

    [Fact]
    // Contract section 1 (5D): an approved but unpublished evaluation goes back to CALCULATED; a published one is refused (409).
    public async Task RejectDepartmentCalibrationAsync_RefusesAPublishedEvaluation()
    {
        var (context, service) = CreateTestEnvironment();
        var (dept, position, period, manager, staff) = await SeedBaseScenarioAsync(context);
        var eval = new PerformanceEvaluation
        {
            Id = Guid.NewGuid(),
            EmployeeId = staff.Id,
            EvaluationPeriodId = period.Id,
            EvaluationProfileId = context.EvaluationProfiles.Single(ep => ep.JobPositionId == position.Id).Id,
            TotalScore = 90m,
            Status = PerformanceEvaluationStatus.Final,
            FinalTier = "A2",
            SnapshotJson = """{"Kind":"PUBLISHED"}""",
            CalculatedAt = DateTimeOffset.UtcNow,
            UpdatedAt = DateTimeOffset.UtcNow,
        };
        await context.PerformanceEvaluations.AddAsync(eval);
        await context.SaveChangesAsync();

        var ex = await Assert.ThrowsAsync<ConflictException>(() => service.RejectDepartmentCalibrationAsync(
            dept.Id, new RejectCalibrationRequestDto(period.Id, "Cần hiệu chuẩn lại"), manager.Id));
        Assert.Equal(ErrorCodes.PerformanceEvaluationInvalidState, ex.ErrorCode);

        var stored = await context.PerformanceEvaluations.AsNoTracking().SingleAsync(pe => pe.Id == eval.Id);
        Assert.Equal(PerformanceEvaluationStatus.Final, stored!.Status);
        Assert.DoesNotContain("RECALIBRATION_REASON", stored.Comment ?? string.Empty);
    }

    [Fact]
    public async Task RejectDepartmentCalibrationAsync_RevertsToCalculated_AndStoresFeedback()
    {
        var (context, service) = CreateTestEnvironment();
        var (dept, position, period, manager, staff) = await SeedBaseScenarioAsync(context);

        var eval = new PerformanceEvaluation
        {
            Id = Guid.NewGuid(),
            EmployeeId = staff.Id,
            EvaluationPeriodId = period.Id,
            EvaluationProfileId = context.EvaluationProfiles.Single(ep => ep.JobPositionId == position.Id).Id,
            TotalScore = 90m,
            Status = PerformanceEvaluationStatus.Submitted,
            CalculatedAt = DateTimeOffset.UtcNow,
            UpdatedAt = DateTimeOffset.UtcNow,
        };
        await context.PerformanceEvaluations.AddAsync(eval);
        await context.SaveChangesAsync();

        var request = new RejectCalibrationRequestDto(period.Id, "Tỷ lệ Tier A chưa đồng đều, đề nghị cân chỉnh lại.");
        var result = await service.RejectDepartmentCalibrationAsync(dept.Id, request, manager.Id);

        Assert.NotNull(result);
        Assert.Equal("REVISION_REQUIRED", result.Status);

        var updatedEval = await context.PerformanceEvaluations.FindAsync(eval.Id);
        Assert.NotNull(updatedEval);
        Assert.Equal(PerformanceEvaluationStatus.Calculated, updatedEval.Status);
        Assert.Contains("RECALIBRATION_REASON", updatedEval.Comment);
        Assert.Contains("Tỷ lệ Tier A chưa đồng đều", updatedEval.Comment);
    }

    // P5Z-01: the system locks a period at its autoLockAt (2026-10 -> 12/11/2026 17:00 +07); nobody finalizes by hand.
    private static readonly DateTimeOffset AfterOctoberLock = new(2026, 11, 13, 9, 0, 0, TimeSpan.FromHours(7));

    private static Task<IReadOnlyList<Guid>> LockDueAsync(AppDbContext context, DateTimeOffset? at = null, INotifier? notifier = null) =>
        CreateServiceAt(context, at ?? AfterOctoberLock, notifier).LockDuePeriodsAsync();

    [Fact]
    public async Task AutoLock_LocksADuePeriod_AndMarksEveryUnpublishedResult_ApprovedIncluded()
    {
        var (context, _) = CreateTestEnvironment();
        var (_, position, period, manager, staff) = await SeedBaseScenarioAsync(context);
        var notDue = MonthPeriod("2026-11", new DateOnly(2026, 11, 1), new DateOnly(2026, 11, 30));
        context.EvaluationPeriods.Add(notDue);
        var approved = new PerformanceEvaluation
        {
            Id = Guid.NewGuid(),
            EmployeeId = staff.Id,
            EvaluationPeriodId = period.Id,
            EvaluationProfileId = context.EvaluationProfiles.Single(ep => ep.JobPositionId == position.Id).Id,
            TotalScore = 92m,
            Status = PerformanceEvaluationStatus.Final,
            FinalTier = "A1",
            CalculatedAt = DateTimeOffset.UtcNow,
            UpdatedAt = DateTimeOffset.UtcNow,
        };
        var calculated = new PerformanceEvaluation
        {
            Id = Guid.NewGuid(),
            EmployeeId = manager.Id,
            EvaluationPeriodId = period.Id,
            EvaluationProfileId = approved.EvaluationProfileId,
            TotalScore = 80m,
            Status = PerformanceEvaluationStatus.Calculated,
            CalculatedAt = DateTimeOffset.UtcNow,
            UpdatedAt = DateTimeOffset.UtcNow,
        };
        context.PerformanceEvaluations.AddRange(approved, calculated);
        await context.SaveChangesAsync();

        Assert.Empty(await LockDueAsync(context, AfterOctoberLock.AddHours(-17)));
        var locked = await LockDueAsync(context);

        Assert.Equal([period.Id], locked);
        var storedPeriod = await context.EvaluationPeriods.AsNoTracking().SingleAsync(p => p.Id == period.Id);
        Assert.Equal(PeriodStatus.Locked, storedPeriod.Status);
        Assert.Contains("\"lockedBy\":\"SYSTEM\"", storedPeriod.RankingPolicySnapshotJson);
        Assert.Contains(manager.EmployeeCode, storedPeriod.RankingPolicySnapshotJson);
        Assert.Equal(PeriodStatus.Open, (await context.EvaluationPeriods.AsNoTracking().SingleAsync(p => p.Id == notDue.Id)).Status);
        // Contract section 5 (N19): only a published result is official. The approved one keeps its status and data, but its
        // snapshot shows no tier and no rank.
        var storedApproved = await context.PerformanceEvaluations.AsNoTracking().SingleAsync(pe => pe.Id == approved.Id);
        Assert.Contains("\"Kind\":\"UNPUBLISHED_AT_LOCK\"", storedApproved.SnapshotJson);
        Assert.Contains("\"FinalTier\":null", storedApproved.SnapshotJson);
        Assert.Equal((PerformanceEvaluationStatus.Final, "A1"), (storedApproved.Status, storedApproved.FinalTier));
        Assert.Contains(staff.EmployeeCode, storedPeriod.RankingPolicySnapshotJson);
        var storedCalculated = await context.PerformanceEvaluations.AsNoTracking().SingleAsync(pe => pe.Id == calculated.Id);
        Assert.Contains("\"Kind\":\"UNPUBLISHED_AT_LOCK\"", storedCalculated.SnapshotJson);
        Assert.Null(storedCalculated.FinalTier);
    }

    // ----- Carry-over: a result still SUBMITTED/UNDER_REVIEW when the period locks moves to the next period -----

    private static ResultSubmission AddResultSubmission(
        AppDbContext context, Employee submitter, SubmissionStatus status, DateTimeOffset submittedAt, Guid? carriedOverToPeriodId = null)
    {
        var submission = new ResultSubmission
        {
            Id = Guid.NewGuid(),
            WorkId = Guid.NewGuid(),
            SubmitterEmployeeId = submitter.Id,
            SubmissionNo = 1,
            Status = status,
            SubmittedAt = submittedAt,
            UpdatedAt = submittedAt,
            CarriedOverToPeriodId = carriedOverToPeriodId,
        };
        context.ResultSubmissions.Add(submission);
        return submission;
    }

    private static EvaluationPeriod MonthPeriod(string code, DateOnly start, DateOnly end, PeriodStatus status = PeriodStatus.Open) => new()
    {
        Id = Guid.NewGuid(),
        Code = code,
        Name = code,
        PeriodType = PeriodType.Month,
        StartDate = start,
        EndDate = end,
        Status = status,
        UpdatedAt = DateTimeOffset.UtcNow,
    };

    private sealed class ThrowingNotifier : INotifier
    {
        public Task PublishAsync(IReadOnlyCollection<NotificationDraft> drafts, CancellationToken cancellationToken = default) =>
            throw new InvalidOperationException("notifier is down");

        public Task TryPublishAsync(IReadOnlyCollection<NotificationDraft> drafts, CancellationToken cancellationToken = default) =>
            throw new InvalidOperationException("notifier is down");
    }

    [Fact]
    public async Task AutoLock_CarriesOverPendingResults_ToTheNextPeriod_AndNotifiesSubmitters()
    {
        var notifier = new RecordingNotifier();
        var (context, service) = CreateTestEnvironment(notifier: notifier);
        var (_, _, period, manager, staff) = await SeedBaseScenarioAsync(context);
        var nextPeriod = MonthPeriod("2026-11", new DateOnly(2026, 11, 1), new DateOnly(2026, 11, 30));
        context.EvaluationPeriods.Add(nextPeriod);

        var otherSubmitter = new Employee
        {
            Id = Guid.NewGuid(),
            EmployeeCode = "NV777",
            FullName = "Nhân viên khác",
            Email = "other@progest.local",
            DepartmentId = staff.DepartmentId,
            JobPositionId = staff.JobPositionId,
            Status = EmployeeStatus.Active,
            LastSyncAt = DateTimeOffset.UtcNow,
            UpdatedAt = DateTimeOffset.UtcNow,
        };
        context.Employees.Add(otherSubmitter);

        var submittedAt = new DateTimeOffset(2026, 10, 15, 4, 0, 0, TimeSpan.Zero);
        var s1 = AddResultSubmission(context, staff, SubmissionStatus.Submitted, submittedAt);
        var s2 = AddResultSubmission(context, otherSubmitter, SubmissionStatus.UnderReview, submittedAt);
        await context.SaveChangesAsync();

        await LockDueAsync(context, notifier: notifier);

        Assert.Equal(PeriodStatus.Locked, (await context.EvaluationPeriods.SingleAsync(p => p.Id == period.Id)).Status);

        Assert.Equal(nextPeriod.Id, (await context.ResultSubmissions.SingleAsync(r => r.Id == s1.Id)).CarriedOverToPeriodId);
        Assert.Equal(nextPeriod.Id, (await context.ResultSubmissions.SingleAsync(r => r.Id == s2.Id)).CarriedOverToPeriodId);

        Assert.Equal(2, notifier.Drafts.Count);
        Assert.All(notifier.Drafts, d => Assert.Equal(NotificationType.ResultCarriedOver, d.Type));
        Assert.Contains(notifier.Drafts, d => d.RecipientEmployeeId == staff.Id);
        Assert.Contains(notifier.Drafts, d => d.RecipientEmployeeId == otherSubmitter.Id);
    }

    [Fact]
    public async Task AutoLock_CarriesOverToTheNextPeriod_EvenWithAGapBetweenPeriods()
    {
        var (context, service) = CreateTestEnvironment();
        var (_, _, period, manager, staff) = await SeedBaseScenarioAsync(context);
        // A gap of a few days between the locked period and the next one of the same type is fine.
        var nextPeriod = MonthPeriod("2026-11-gap", period.EndDate.AddDays(3), period.EndDate.AddDays(33));
        context.EvaluationPeriods.Add(nextPeriod);
        var submission = AddResultSubmission(context, staff, SubmissionStatus.Submitted, new DateTimeOffset(2026, 10, 15, 4, 0, 0, TimeSpan.Zero));
        await context.SaveChangesAsync();

        await LockDueAsync(context);

        Assert.Equal(nextPeriod.Id, (await context.ResultSubmissions.SingleAsync(r => r.Id == submission.Id)).CarriedOverToPeriodId);
    }

    [Fact]
    public async Task AutoLock_SkipsAnInReviewPeriod_AndCarriesOverToTheNextOpenOne()
    {
        var (context, service) = CreateTestEnvironment();
        var (_, _, period, manager, staff) = await SeedBaseScenarioAsync(context);
        var inReview = MonthPeriod("2026-11-review", period.EndDate.AddDays(1), period.EndDate.AddDays(30));
        inReview.Status = PeriodStatus.InReview;
        var open = MonthPeriod("2026-12-open", period.EndDate.AddDays(31), period.EndDate.AddDays(61));
        context.EvaluationPeriods.AddRange(inReview, open);
        var submission = AddResultSubmission(context, staff, SubmissionStatus.Submitted, new DateTimeOffset(2026, 10, 15, 4, 0, 0, TimeSpan.Zero));
        await context.SaveChangesAsync();

        await LockDueAsync(context);

        Assert.Equal(open.Id, (await context.ResultSubmissions.SingleAsync(r => r.Id == submission.Id)).CarriedOverToPeriodId);
    }

    [Fact]
    public async Task AutoLock_WithNoNextPeriod_StillLocks_AndLeavesPendingResultsUnchanged()
    {
        var (context, service) = CreateTestEnvironment();
        var (_, _, period, manager, staff) = await SeedBaseScenarioAsync(context);
        var submittedAt = new DateTimeOffset(2026, 10, 15, 4, 0, 0, TimeSpan.Zero);
        var s1 = AddResultSubmission(context, staff, SubmissionStatus.Submitted, submittedAt);
        var s2 = AddResultSubmission(context, staff, SubmissionStatus.UnderReview, submittedAt);
        await context.SaveChangesAsync();

        await LockDueAsync(context);

        Assert.Equal(PeriodStatus.Locked, (await context.EvaluationPeriods.SingleAsync(p => p.Id == period.Id)).Status);

        var stored1 = await context.ResultSubmissions.SingleAsync(r => r.Id == s1.Id);
        var stored2 = await context.ResultSubmissions.SingleAsync(r => r.Id == s2.Id);
        Assert.Null(stored1.CarriedOverToPeriodId);
        Assert.Null(stored2.CarriedOverToPeriodId);
        Assert.Equal(SubmissionStatus.Submitted, stored1.Status);
        Assert.Equal(SubmissionStatus.UnderReview, stored2.Status);
    }

    [Fact]
    public async Task AutoLock_DoesNotCarryOverApprovedRejectedOrDraftSubmissions()
    {
        var (context, service) = CreateTestEnvironment();
        var (_, _, period, manager, staff) = await SeedBaseScenarioAsync(context);
        var nextPeriod = MonthPeriod("2026-11", new DateOnly(2026, 11, 1), new DateOnly(2026, 11, 30));
        context.EvaluationPeriods.Add(nextPeriod);
        var submittedAt = new DateTimeOffset(2026, 10, 15, 4, 0, 0, TimeSpan.Zero);
        var approved = AddResultSubmission(context, staff, SubmissionStatus.Approved, submittedAt);
        var rejected = AddResultSubmission(context, staff, SubmissionStatus.Rejected, submittedAt);
        var draft = AddResultSubmission(context, staff, SubmissionStatus.Draft, submittedAt);
        await context.SaveChangesAsync();

        await LockDueAsync(context);

        foreach (var id in new[] { approved.Id, rejected.Id, draft.Id })
        {
            Assert.Null((await context.ResultSubmissions.SingleAsync(r => r.Id == id)).CarriedOverToPeriodId);
        }
    }

    [Fact]
    public async Task AutoLock_ACarriedResult_IsCarriedAgain_WhenItsNewPeriodAlsoLocks()
    {
        var (context, service) = CreateTestEnvironment();
        var (_, _, period, manager, staff) = await SeedBaseScenarioAsync(context);
        var nextPeriod = MonthPeriod("2026-11", new DateOnly(2026, 11, 1), new DateOnly(2026, 11, 30));
        var thirdPeriod = MonthPeriod("2026-12", new DateOnly(2026, 12, 1), new DateOnly(2026, 12, 31));
        context.EvaluationPeriods.AddRange(nextPeriod, thirdPeriod);
        var submission = AddResultSubmission(context, staff, SubmissionStatus.Submitted, new DateTimeOffset(2026, 10, 15, 4, 0, 0, TimeSpan.Zero));
        await context.SaveChangesAsync();

        await LockDueAsync(context);
        Assert.Equal(nextPeriod.Id, (await context.ResultSubmissions.SingleAsync(r => r.Id == submission.Id)).CarriedOverToPeriodId);

        // 2026-11 locks at 12/12/2026 17:00; 2026-12 is not due yet.
        await LockDueAsync(context, new DateTimeOffset(2026, 12, 13, 9, 0, 0, TimeSpan.FromHours(7)));

        Assert.Equal(PeriodStatus.Locked, (await context.EvaluationPeriods.SingleAsync(p => p.Id == nextPeriod.Id)).Status);
        Assert.Equal(thirdPeriod.Id, (await context.ResultSubmissions.SingleAsync(r => r.Id == submission.Id)).CarriedOverToPeriodId);
    }

    [Fact]
    public async Task AutoLock_WhenTheNotifierThrows_StillLocksAndCarriesOver()
    {
        var (context, _) = CreateTestEnvironment();
        var (_, _, period, _, staff) = await SeedBaseScenarioAsync(context);
        var nextPeriod = MonthPeriod("2026-11", new DateOnly(2026, 11, 1), new DateOnly(2026, 11, 30));
        context.EvaluationPeriods.Add(nextPeriod);
        var submission = AddResultSubmission(context, staff, SubmissionStatus.Submitted, new DateTimeOffset(2026, 10, 15, 4, 0, 0, TimeSpan.Zero));
        await context.SaveChangesAsync();

        await LockDueAsync(context, notifier: new ThrowingNotifier());

        Assert.Equal(nextPeriod.Id, (await context.ResultSubmissions.SingleAsync(r => r.Id == submission.Id)).CarriedOverToPeriodId);
        Assert.Equal(PeriodStatus.Locked, (await context.EvaluationPeriods.SingleAsync(p => p.Id == period.Id)).Status);
    }

    // ----- Pre-close check: IN_REVIEW_SUBMISSIONS is non-blocking, and its count uses the business-day boundary -----

    private static async Task<(AppDbContext Context, EvaluationService Service, EvaluationPeriod Period, Employee Manager, Employee Staff)>
        PrepareForPreCloseCheckAsync()
    {
        var (context, service) = CreateTestEnvironment();
        var (_, position, period, manager, staff) = await SeedBaseScenarioAsync(context);

        // Pre-close passes every other item: the department's only evaluation is FINAL, and the Core Banking
        // import covers the whole period.
        var profile = context.EvaluationProfiles.Single(ep => ep.JobPositionId == position.Id);
        await AddScoredEvaluationAsync(context, staff, period, profile, 90m, PerformanceEvaluationStatus.Final);
        // L2: a remaining blocker refuses publication, so the manager is approved too (no NOT_EVALUATED).
        await AddScoredEvaluationAsync(context, manager, period, profile, 85m, PerformanceEvaluationStatus.Final);
        var progress = await context.ActualProgresses.SingleAsync();
        progress.ProgressDate = period.EndDate;
        await context.SaveChangesAsync();

        return (context, service, period, manager, staff);
    }

    [Fact]
    public async Task GetPreCloseCheckAsync_InReviewSubmissions_IsNonBlocking_WhileEverythingElsePasses()
    {
        var (context, service, period, manager, staff) = await PrepareForPreCloseCheckAsync();
        AddResultSubmission(context, staff, SubmissionStatus.Submitted, new DateTimeOffset(2026, 10, 15, 4, 0, 0, TimeSpan.Zero));
        await context.SaveChangesAsync();

        var overview = await service.GetPreCloseCheckAsync(period.Id, manager.Id);

        var inReviewItem = overview.Items.Single(i => i.Code == "IN_REVIEW_SUBMISSIONS");
        Assert.False(inReviewItem.IsPassed);
        Assert.False(inReviewItem.IsBlocking);
        Assert.True(overview.CanPublish);
    }

    [Fact]
    public async Task GetPreCloseCheckAsync_InReviewCount_UsesTheBusinessDayBoundary_NotUtcMidnight()
    {
        var (context, service, period, manager, staff) = await PrepareForPreCloseCheckAsync();
        // 23:30 Vietnam time on the period's last day (Oct 31) = 16:30 UTC -> inside the period.
        AddResultSubmission(context, staff, SubmissionStatus.Submitted, new DateTimeOffset(2026, 10, 31, 16, 30, 0, TimeSpan.Zero));
        // 00:30 Vietnam time the next day (Nov 1) = 17:30 UTC on Oct 31 -> outside the period.
        AddResultSubmission(context, staff, SubmissionStatus.Submitted, new DateTimeOffset(2026, 10, 31, 17, 30, 0, TimeSpan.Zero));
        await context.SaveChangesAsync();

        var overview = await service.GetPreCloseCheckAsync(period.Id, manager.Id);

        Assert.Equal(1, overview.Items.Single(i => i.Code == "IN_REVIEW_SUBMISSIONS").RemainingCount);
    }

    [Fact]
    public async Task GetPreCloseCheckAsync_InReviewCount_IncludesResultsOfTeamMembers()
    {
        var (context, service, period, manager, staff) = await PrepareForPreCloseCheckAsync();
        var team = new Department
        {
            Id = Guid.NewGuid(),
            Code = "D-SALES-T1",
            Name = "Nhóm 1",
            LevelType = DepartmentLevelType.Team,
            ParentDepartmentId = staff.DepartmentId,
            Status = RecordStatus.Active,
            LastSyncAt = DateTimeOffset.UtcNow,
            UpdatedAt = DateTimeOffset.UtcNow,
        };
        context.Departments.Add(team);
        staff.DepartmentId = team.Id;
        AddResultSubmission(context, staff, SubmissionStatus.Submitted, new DateTimeOffset(2026, 10, 15, 4, 0, 0, TimeSpan.Zero));
        await context.SaveChangesAsync();

        var overview = await service.GetPreCloseCheckAsync(period.Id, manager.Id);

        Assert.Equal(1, overview.Items.Single(i => i.Code == "IN_REVIEW_SUBMISSIONS").RemainingCount);
    }

    // ----- BR-31: Disputed_Pending scores are hidden from ranking and block the lock --------

    private static async Task<(Employee Peer, PerformanceEvaluation Disputed, PerformanceEvaluation Ranked)> SeedDisputedAndRankedAsync(
        AppDbContext context, Department dept, JobPosition position, EvaluationPeriod period, Employee staff)
    {
        var now = DateTimeOffset.UtcNow;
        var peer = new Employee
        {
            Id = Guid.NewGuid(),
            EmployeeCode = "NV002",
            FullName = "Lê Văn Tranh Chấp",
            Email = "peer@progest.local",
            DepartmentId = dept.Id,
            JobPositionId = position.Id,
            Status = EmployeeStatus.Active,
            LastSyncAt = now,
            UpdatedAt = now,
        };
        await context.Employees.AddAsync(peer);
        var profile = context.EvaluationProfiles.Single(ep => ep.JobPositionId == position.Id);
        var ranked = await AddScoredEvaluationAsync(context, staff, period, profile, 80m, PerformanceEvaluationStatus.Submitted);
        var disputed = await AddScoredEvaluationAsync(context, peer, period, profile, 99m, PerformanceEvaluationStatus.Disputed);
        return (peer, disputed, ranked);
    }

    [Fact]
    public async Task GetDepartmentCalibrationAsync_HidesDisputedPendingScoresFromRosterAndQuota()
    {
        var (context, service) = CreateTestEnvironment();
        var (dept, position, period, manager, staff) = await SeedBaseScenarioAsync(context);
        var (peer, _, _) = await SeedDisputedAndRankedAsync(context, dept, position, period, staff);

        var overview = await service.GetDepartmentCalibrationAsync(period.Id, dept.Id, null, manager.Id);

        Assert.DoesNotContain(overview.RankedRoster, r => r.EmployeeId == peer.Id);
        Assert.Contains(overview.RankedRoster, r => r.EmployeeId == staff.Id && r.Rank == 1);
        Assert.Equal(1, overview.DisputedPendingCount);
        Assert.DoesNotContain(overview.RankedRoster, r => r.EvaluationStatus == "DISPUTED");
        // The manager has no result yet: listed without a rank and outside the quota (P5D-04).
        Assert.Null(overview.RankedRoster.Single(r => r.EmployeeId == manager.Id).TotalScore);
        Assert.Equal(overview.RankedRoster.Count(r => r.Rank.HasValue), overview.Quota.TotalEmployees);
    }

    [Fact]
    public async Task SubmitDepartmentCalibrationAsync_DoesNotTouchADisputedPendingScore()
    {
        var (context, service) = CreateTestEnvironment();
        var (dept, position, period, manager, staff) = await SeedBaseScenarioAsync(context);
        var (peer, disputed, _) = await SeedDisputedAndRankedAsync(context, dept, position, period, staff);

        var request = new SubmitCalibrationRequestDto(
            dept.Id,
            period.Id,
            [
                new CalibrationAdjustmentItemDto(staff.Id, "B", "Điều chỉnh"),
                new CalibrationAdjustmentItemDto(peer.Id, "A1"),
            ],
            IsDraft: false);
        var result = await service.SubmitDepartmentCalibrationAsync(request, manager.Id);

        Assert.Equal(1, result.TotalAdjusted);
        Assert.Equal(0, result.TierACount);
        var stored = await context.PerformanceEvaluations.FindAsync(disputed.Id);
        Assert.Equal(PerformanceEvaluationStatus.Disputed, stored!.Status);
        Assert.Null(stored.Comment);
    }

    [Fact]
    public async Task GetBranchApprovalOverviewAsync_ExcludesDisputedPendingScores_AndBlocksFinalize()
    {
        var (context, service) = CreateTestEnvironment();
        var (dept, position, period, manager, staff) = await SeedBaseScenarioAsync(context);
        await SeedDisputedAndRankedAsync(context, dept, position, period, staff);

        var overview = await service.GetBranchApprovalOverviewAsync(period.Id, manager.Id);

        var summary = overview.Departments.Single(d => d.DepartmentId == dept.Id);
        Assert.Equal(1, overview.DisputedPendingCount);
        Assert.Equal(1, overview.TotalEvaluated);
        Assert.Equal(80m, summary.AverageScore);
        Assert.False(overview.CanFinalize);
    }

    [Fact]
    // P5Z-01: a dispute no longer holds the period open; the system locks it on time and the appeal is concluded as an
    // exception after the lock, the disputed result is kept as is.
    public async Task AutoLock_LocksOnTime_EvenWhileAScoreIsDisputedPending()
    {
        var (context, _) = CreateTestEnvironment();
        var (dept, position, period, _, staff) = await SeedBaseScenarioAsync(context);
        var (_, disputed, ranked) = await SeedDisputedAndRankedAsync(context, dept, position, period, staff);

        await LockDueAsync(context);

        Assert.Equal(PeriodStatus.Locked, (await context.EvaluationPeriods.AsNoTracking().SingleAsync(p => p.Id == period.Id)).Status);
        Assert.Equal(PerformanceEvaluationStatus.Disputed, (await context.PerformanceEvaluations.AsNoTracking().SingleAsync(pe => pe.Id == disputed.Id)).Status);
        Assert.Equal(PerformanceEvaluationStatus.Submitted, (await context.PerformanceEvaluations.AsNoTracking().SingleAsync(pe => pe.Id == ranked.Id)).Status);
    }

    [Fact]
    public async Task SubmitEvaluationAsync_ThrowsForADisputedPendingScore_AndKeepsItDisputed()
    {
        var (context, service) = CreateTestEnvironment();
        var (dept, position, period, manager, staff) = await SeedBaseScenarioAsync(context);
        var profile = context.EvaluationProfiles.Single(ep => ep.JobPositionId == position.Id);
        var disputed = await AddScoredEvaluationAsync(context, staff, period, profile, 90m, PerformanceEvaluationStatus.Disputed);

        var ex = await Assert.ThrowsAsync<ConflictException>(() => service.SubmitEvaluationAsync(
            new SubmitEvaluationRequestDto(staff.Id, period.Id, "Cập nhật"), manager.Id));

        Assert.Equal(ErrorCodes.EvaluationDisputePending, ex.ErrorCode);
        Assert.Equal(409, ex.StatusCode);
        var stored = await context.PerformanceEvaluations.FindAsync(disputed.Id);
        Assert.Equal(PerformanceEvaluationStatus.Disputed, stored!.Status);
        Assert.Equal(90m, stored.TotalScore);
    }

    [Fact]
    public async Task RejectDepartmentCalibrationAsync_LeavesADisputedPendingScoreDisputed()
    {
        var (context, service) = CreateTestEnvironment();
        var (dept, position, period, manager, staff) = await SeedBaseScenarioAsync(context);
        var (_, disputed, ranked) = await SeedDisputedAndRankedAsync(context, dept, position, period, staff);

        await service.RejectDepartmentCalibrationAsync(dept.Id, new RejectCalibrationRequestDto(period.Id, "Cần hiệu chuẩn lại"), manager.Id);

        Assert.Equal(PerformanceEvaluationStatus.Disputed, (await context.PerformanceEvaluations.FindAsync(disputed.Id))!.Status);
        Assert.Equal(PerformanceEvaluationStatus.Calculated, (await context.PerformanceEvaluations.FindAsync(ranked.Id))!.Status);
    }

    [Fact]
    public async Task AutoLock_LeavesAPeriodAlreadyLockedUntouched()
    {
        var (context, _) = CreateTestEnvironment();
        var (_, _, period, _, _) = await SeedBaseScenarioAsync(context);

        period.Status = PeriodStatus.Locked;
        await context.SaveChangesAsync();

        Assert.Empty(await LockDueAsync(context));
        Assert.Null((await context.EvaluationPeriods.AsNoTracking().SingleAsync(p => p.Id == period.Id)).RankingPolicySnapshotJson);
    }

    // ----- Qualitative scores: keyed by the root group of the profile tree ---------------------

    private sealed class CapturingLogger : ILogger<EvaluationService>
    {
        public List<(LogLevel Level, string Message)> Entries { get; } = [];

        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(
            LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter) =>
            Entries.Add((logLevel, formatter(state, exception)));
    }

    private static async Task StoreCommentAsync(
        AppDbContext context,
        Employee employee,
        EvaluationPeriod period,
        string comment,
        PerformanceEvaluationStatus status = PerformanceEvaluationStatus.Calculated)
    {
        var profile = context.EvaluationProfiles.Single();
        var evaluation = await AddScoredEvaluationAsync(context, employee, period, profile, 80m, status);
        evaluation.Comment = comment;
        await context.SaveChangesAsync();
    }

    private static EvaluationService CreateServiceWith(AppDbContext context, ILogger<EvaluationService> logger) =>
        new(context, logger, new FakePermissionService(
            null,
            new UserPermissionDto("evaluation", "read", "All", "EVALUATION_READ"),
            new UserPermissionDto("evaluation", "submit", "All", "EVALUATION_SUBMIT")),
            new PerformanceScoreCalculator(context, new PerformanceScoreFormula()),
            new RecordingNotifier());

    [Fact]
    public async Task SubmitEvaluationAsync_Complete_ThrowsValidation_WhenCommentIsBlank()
    {
        var (context, service) = CreateTestEnvironment();
        var (_, _, period, manager, staff) = await SeedBaseScenarioAsync(context);

        var ex = await Assert.ThrowsAsync<ValidationException>(() => service.SubmitEvaluationAsync(
            new SubmitEvaluationRequestDto(staff.Id, period.Id, Comment: "   ", IsDraft: false), manager.Id));

        Assert.Equal(400, ex.StatusCode);
        Assert.Empty(context.PerformanceEvaluations);
    }

    [Fact]
    public async Task SubmitEvaluationAsync_IgnoresQualitativeScoresSent_AndRefusesAProfileWithAnUnscoredGroup()
    {
        var (context, service) = CreateTestEnvironment();
        var (_, _, period, manager, staff) = await SeedBaseScenarioAsync(context);
        var qualitativeRoot = await context.EvaluationProfileItems.FirstAsync(i => i.Name == "Van hanh & Tuan thu");

        await CompleteBaseScenarioAsync(context, period, staff);
        qualitativeRoot.WeightPercent = 30m;
        context.EvaluationProfileItems.Add(qualitativeRoot);
        await context.SaveChangesAsync();

        // P5D-04: the form no longer collects this score, and its 30% never moves to the KPI groups (40 / 70 = 57.14 before).
        var ex = await Assert.ThrowsAsync<ValidationException>(() => service.SubmitEvaluationAsync(
            new SubmitEvaluationRequestDto(
                staff.Id,
                period.Id,
                Comment: "Nhận xét hoàn tất",
                QualitativeScores: [new(qualitativeRoot.Id, 64m, "Ghi chú")],
                IsDraft: false),
            manager.Id));
        var form = await service.GetEvaluationFormAsync(staff.Id, period.Id, manager.Id);

        Assert.Contains("Van hanh & Tuan thu", ex.Message);
        Assert.Empty(context.PerformanceEvaluations);
        Assert.DoesNotContain(form.CriteriaGroups, g => g.EvaluationProfileItemId == qualitativeRoot.Id);
        Assert.Null(form.Summary.TotalScore);
        Assert.Contains(form.Summary.Blockers!, b => b is { Code: "GROUP_NOT_SCORED", GroupName: "Van hanh & Tuan thu" });
    }

    [Fact]
    public async Task GetEvaluationFormAsync_SkipsEmptyAndDuplicateStoredQualitativeScores_AndLogsAWarning()
    {
        var (context, _) = CreateTestEnvironment();
        var (_, _, period, manager, staff) = await SeedBaseScenarioAsync(context);
        var qualitativeRoot = await context.EvaluationProfileItems.FirstAsync(i => i.Name == "Van hanh & Tuan thu");
        var json = $$"""
            [{"kpiGroupId":"{{Guid.NewGuid()}}","score":55,"notes":"cũ"},
             {"evaluationProfileItemId":"{{qualitativeRoot.Id}}","score":70,"notes":"đầu"},
             {"evaluationProfileItemId":"{{qualitativeRoot.Id}}","score":20,"notes":"trùng"}]
            """;
        await StoreCommentAsync(context, staff, period, $"Nhận xét\n\n<!-- QUALITATIVE_JSON: {json} -->");
        var logger = new CapturingLogger();

        var form = await CreateServiceWith(context, logger).GetEvaluationFormAsync(staff.Id, period.Id, manager.Id);

        Assert.DoesNotContain(form.CriteriaGroups, g => g.EvaluationProfileItemId == qualitativeRoot.Id);
        Assert.Equal(2, logger.Entries.Count(e => e.Level == LogLevel.Warning));
    }

    [Fact]
    public async Task GetEvaluationFormAsync_DoesNotThrow_WhenTheStoredQualitativeJsonIsMalformed_AndLogsAWarning()
    {
        var (context, _) = CreateTestEnvironment();
        var (_, _, period, manager, staff) = await SeedBaseScenarioAsync(context);
        await StoreCommentAsync(context, staff, period, "<!-- QUALITATIVE_JSON: [{not json -->");
        var logger = new CapturingLogger();

        var form = await CreateServiceWith(context, logger).GetEvaluationFormAsync(staff.Id, period.Id, manager.Id);

        Assert.All(form.CriteriaGroups, g => Assert.Null(g.QualitativeScore));
        Assert.Single(logger.Entries, e => e.Level == LogLevel.Warning);
    }

    // ----- Stored qualitative data the reader skips must survive writes that do not own it --------

    private const string LegacyQualitativeMarker =
        "<!-- QUALITATIVE_JSON: [{\"kpiGroupId\":\"6f1b0f0e-0000-4000-8000-000000000001\",\"score\":55,\"notes\":\"cũ\"}] -->";

    private const string MalformedQualitativeMarker = "<!-- QUALITATIVE_JSON: [{not json -->";

    private static async Task<string?> ReadStoredCommentAsync(AppDbContext context, Guid employeeId, Guid periodId)
    {
        context.ChangeTracker.Clear();
        return (await context.PerformanceEvaluations
            .AsNoTracking()
            .SingleAsync(pe => pe.EmployeeId == employeeId && pe.EvaluationPeriodId == periodId)).Comment;
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task SubmitDepartmentCalibrationAsync_KeepsSkippedQualitativeEntries(bool malformed)
    {
        var (context, service) = CreateTestEnvironment();
        var (dept, _, period, manager, staff) = await SeedBaseScenarioAsync(context);
        var marker = malformed ? MalformedQualitativeMarker : LegacyQualitativeMarker;
        await StoreCommentAsync(context, staff, period, $"Nhận xét\n\n{marker}");

        await service.SubmitDepartmentCalibrationAsync(
            new SubmitCalibrationRequestDto(
                dept.Id, period.Id, [new(staff.Id, "A3", "Hiệu chỉnh", false)], "Ghi chú", IsDraft: true),
            manager.Id);

        var stored = await ReadStoredCommentAsync(context, staff.Id, period.Id);
        Assert.Contains(marker, stored);
        Assert.Contains("CALIBRATION_JSON", stored);
        Assert.StartsWith("Nhận xét", stored);
    }

    [Fact]
    public async Task SubmitDepartmentCalibrationAsync_ReplacesThePreviousCalibrationMarker_InsteadOfDuplicatingIt()
    {
        var (context, service) = CreateTestEnvironment();
        var (dept, _, period, manager, staff) = await SeedBaseScenarioAsync(context);
        await StoreCommentAsync(context, staff, period, $"Nhận xét\n\n{LegacyQualitativeMarker}");

        for (var i = 0; i < 2; i++)
        {
            await service.SubmitDepartmentCalibrationAsync(
                new SubmitCalibrationRequestDto(
                    dept.Id, period.Id, [new(staff.Id, i == 0 ? "A3" : "B", "Hiệu chỉnh", false)], null, IsDraft: true),
                manager.Id);
        }

        // P5A-02: both tiers stay within one step of the system tier B.
        var stored = await ReadStoredCommentAsync(context, staff.Id, period.Id);
        Assert.Equal(1, System.Text.RegularExpressions.Regex.Count(stored!, "CALIBRATION_JSON"));
        Assert.Contains("\"CalibratedTier\":\"B\"", stored);
        Assert.DoesNotContain("\"CalibratedTier\":\"A3\"", stored);
        Assert.Contains(LegacyQualitativeMarker, stored);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task RejectDepartmentCalibrationAsync_KeepsSkippedQualitativeEntries(bool malformed)
    {
        var (context, service) = CreateTestEnvironment();
        var (dept, _, period, manager, staff) = await SeedBaseScenarioAsync(context);
        var marker = malformed ? MalformedQualitativeMarker : LegacyQualitativeMarker;
        await StoreCommentAsync(context, staff, period, $"Nhận xét\n\n{marker}");

        await service.RejectDepartmentCalibrationAsync(
            dept.Id, new RejectCalibrationRequestDto(period.Id, "Cần hiệu chuẩn lại"), manager.Id);

        var stored = await ReadStoredCommentAsync(context, staff.Id, period.Id);
        Assert.Contains(marker, stored);
        Assert.Contains("RECALIBRATION_REASON: Cần hiệu chuẩn lại", stored);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task AutoLock_KeepsSkippedQualitativeEntries(bool malformed)
    {
        var (context, _) = CreateTestEnvironment();
        var (_, _, period, _, staff) = await SeedBaseScenarioAsync(context);
        var marker = malformed ? MalformedQualitativeMarker : LegacyQualitativeMarker;
        await StoreCommentAsync(context, staff, period, $"Nhận xét\n\n{marker}", PerformanceEvaluationStatus.Final);

        await LockDueAsync(context);

        var stored = await ReadStoredCommentAsync(context, staff.Id, period.Id);
        Assert.Contains(marker, stored);
    }

    private static async Task<Department> AttachBranchAsync(AppDbContext context, Department dept)
    {
        var now = DateTimeOffset.UtcNow;
        var branch = new Department
        {
            Id = Guid.NewGuid(),
            Code = "BR-TEST",
            Name = "Chi nhánh kiểm thử",
            LevelType = DepartmentLevelType.Branch,
            Status = RecordStatus.Active,
            LastSyncAt = now,
            UpdatedAt = now,
        };
        await context.Departments.AddAsync(branch);
        var tracked = await context.Departments.SingleAsync(d => d.Id == dept.Id);
        tracked.ParentDepartmentId = branch.Id;
        await context.SaveChangesAsync();
        return branch;
    }

    private static async Task AddEvaluationAsync(
        AppDbContext context, Employee employee, EvaluationPeriod period, PerformanceEvaluationStatus status)
    {
        await context.PerformanceEvaluations.AddAsync(new PerformanceEvaluation
        {
            Id = Guid.NewGuid(),
            EmployeeId = employee.Id,
            EvaluationPeriodId = period.Id,
            EvaluationProfileId = context.EvaluationProfiles.First().Id,
            TotalScore = 80m,
            Status = status,
            CalculatedAt = DateTimeOffset.UtcNow,
            UpdatedAt = DateTimeOffset.UtcNow,
        });
        await context.SaveChangesAsync();
    }

    [Fact]
    public async Task GetBranchEvaluationPeriodsOverviewAsync_ReturnsRealBranchAndCountsWithoutInventedFields()
    {
        var (context, service) = CreateTestEnvironment();
        var (dept, _, period, manager, staff) = await SeedBaseScenarioAsync(context);
        var branch = await AttachBranchAsync(context, dept);
        await AddEvaluationAsync(context, staff, period, PerformanceEvaluationStatus.Submitted);

        var overview = await service.GetBranchEvaluationPeriodsOverviewAsync(null, null, null, manager.Id);

        Assert.Equal(branch.Name, overview.BranchName);
        Assert.Equal(branch.Code, overview.BranchCode);
        var row = Assert.Single(overview.Periods);
        Assert.Equal("MONTH", row.PeriodType);
        Assert.Equal("OPEN", row.Status);
        Assert.Equal("IN_REVIEW", row.DisplayStatus);
        Assert.Equal(1, row.TotalDepartmentCount);
        Assert.Equal(1, row.SubmittedDepartmentCount);
        Assert.Equal(0, row.ApprovedDepartmentCount);
        Assert.Null(row.QualityRatio);
        Assert.Null(row.AppealWindow);
        Assert.True(row.CanOpen);
        Assert.False(row.CanLock);
        Assert.False(row.CanViewHistory);
    }

    [Fact]
    public async Task GetBranchEvaluationPeriodsOverviewAsync_ThrowsNotFound_WhenNoBranchExists()
    {
        var (context, service) = CreateTestEnvironment();
        var (_, _, _, manager, _) = await SeedBaseScenarioAsync(context);

        await Assert.ThrowsAsync<NotFoundException>(() =>
            service.GetBranchEvaluationPeriodsOverviewAsync(null, null, null, manager.Id));
    }

    // Review 5D M6 (contract section 1, P5Z-01): an approval alone is not a publication, and nobody locks by hand.
    [Fact]
    public async Task GetBranchEvaluationPeriodsOverviewAsync_AllApprovedNotPublished_IsInReviewAndNeverLockable()
    {
        var (context, service) = CreateTestEnvironment();
        var (dept, _, period, manager, staff) = await SeedBaseScenarioAsync(context);
        await AttachBranchAsync(context, dept);
        await AddEvaluationAsync(context, staff, period, PerformanceEvaluationStatus.Final);

        Assert.Empty((await service.GetBranchEvaluationPeriodsOverviewAsync(null, null, "published", manager.Id)).Periods);
        var row = Assert.Single((await service.GetBranchEvaluationPeriodsOverviewAsync(null, null, null, manager.Id)).Periods);

        Assert.Equal("IN_REVIEW", row.DisplayStatus);
        Assert.Equal(1, row.ApprovedDepartmentCount);
        Assert.False(row.CanLock);
    }

    // Review 5D-BE-3 M6 (D01): a FINAL evaluation outside the ranking (no tier) is never published and does not hold the
    // period back: two published and one excluded leaver make the period PUBLISHED.
    [Fact]
    public async Task GetBranchEvaluationPeriodsOverviewAsync_TwoPublishedAndOneExcluded_IsPublished()
    {
        var (context, service) = CreateTestEnvironment();
        var (dept, position, period, manager, staff) = await SeedBaseScenarioAsync(context);
        await AttachBranchAsync(context, dept);
        var leaver = new Employee
        {
            Id = Guid.NewGuid(),
            EmployeeCode = "NV-M6-L",
            FullName = "Người nghỉ việc",
            Email = "m6-leaver@progest.local",
            DepartmentId = dept.Id,
            JobPositionId = staff.JobPositionId,
            Status = EmployeeStatus.Active,
            LastSyncAt = DateTimeOffset.UtcNow,
            UpdatedAt = DateTimeOffset.UtcNow,
        };
        context.Employees.Add(leaver);
        await context.SaveChangesAsync();
        foreach (var (employee, tier) in new[] { (staff, (string?)"A"), (manager, "B"), (leaver, null) })
        {
            var pe = await AddEvaluationAsync(context, employee, period, position, 80m, PerformanceEvaluationStatus.Final);
            var tracked = await context.PerformanceEvaluations.SingleAsync(e => e.Id == pe.Id);
            tracked.FinalTier = tier;
            tracked.SnapshotJson = tier is null ? null : """{"Kind":"PUBLISHED"}""";
        }

        await context.SaveChangesAsync();

        var row = Assert.Single((await service.GetBranchEvaluationPeriodsOverviewAsync(null, null, null, manager.Id)).Periods);

        Assert.Equal("PUBLISHED", row.DisplayStatus);
    }

    [Fact]
    public async Task GetBranchEvaluationPeriodsOverviewAsync_DisputedEvaluation_BlocksLocking()
    {
        var (context, service) = CreateTestEnvironment();
        var (dept, _, period, manager, staff) = await SeedBaseScenarioAsync(context);
        await AttachBranchAsync(context, dept);
        await AddEvaluationAsync(context, staff, period, PerformanceEvaluationStatus.Disputed);

        var row = Assert.Single((await service.GetBranchEvaluationPeriodsOverviewAsync(null, null, null, manager.Id)).Periods);

        Assert.False(row.CanLock);
        Assert.NotEqual("PUBLISHED", row.DisplayStatus);
    }

    [Fact]
    public async Task GetBranchEvaluationPeriodsOverviewAsync_LockedPeriod_CountsFromDataNotFromTotals()
    {
        var (context, service) = CreateTestEnvironment();
        var (dept, _, period, manager, _) = await SeedBaseScenarioAsync(context);
        await AttachBranchAsync(context, dept);
        var tracked = await context.EvaluationPeriods.SingleAsync(p => p.Id == period.Id);
        tracked.Status = PeriodStatus.Locked;
        await context.SaveChangesAsync();

        var row = Assert.Single((await service.GetBranchEvaluationPeriodsOverviewAsync(null, null, null, manager.Id)).Periods);

        Assert.Equal("LOCKED", row.DisplayStatus);
        Assert.Equal(0, row.SubmittedDepartmentCount);
        Assert.Equal(0, row.ApprovedDepartmentCount);
        Assert.Equal(1, row.TotalDepartmentCount);
        Assert.Null(row.AppealWindow);
        Assert.True(row.CanViewHistory);
    }

    [Fact]
    public async Task GetBranchEvaluationPeriodsOverviewAsync_FiltersByYearTypeAndStatus()
    {
        var (context, service) = CreateTestEnvironment();
        var (dept, _, _, manager, _) = await SeedBaseScenarioAsync(context);
        await AttachBranchAsync(context, dept);
        var now = DateTimeOffset.UtcNow;
        await context.EvaluationPeriods.AddAsync(new EvaluationPeriod
        {
            Id = Guid.NewGuid(),
            Code = "2025-H2",
            Name = "Nửa năm 2/2025",
            PeriodType = PeriodType.HalfYear,
            StartDate = new DateOnly(2025, 7, 1),
            EndDate = new DateOnly(2025, 12, 31),
            Status = PeriodStatus.Open,
            UpdatedAt = now,
        });
        await context.SaveChangesAsync();

        var byYear = await service.GetBranchEvaluationPeriodsOverviewAsync(2025, null, null, manager.Id);
        var byType = await service.GetBranchEvaluationPeriodsOverviewAsync(null, "half_year", null, manager.Id);
        var byStatus = await service.GetBranchEvaluationPeriodsOverviewAsync(null, null, "LOCKED", manager.Id);

        Assert.Equal([2026, 2025], byYear.AvailableYears);
        Assert.Equal("HALF_YEAR", Assert.Single(byYear.Periods).PeriodType);
        Assert.Equal("2025-H2", Assert.Single(byType.Periods).Code);
        Assert.Empty(byStatus.Periods);
    }

    [Fact]
    public async Task GetBranchEvaluationPeriodsOverviewAsync_ThrowsValidation_ForUnknownFilters()
    {
        var (context, service) = CreateTestEnvironment();
        var (dept, _, _, manager, _) = await SeedBaseScenarioAsync(context);
        await AttachBranchAsync(context, dept);

        await Assert.ThrowsAsync<ValidationException>(() =>
            service.GetBranchEvaluationPeriodsOverviewAsync(null, "FORTNIGHT", null, manager.Id));
        await Assert.ThrowsAsync<ValidationException>(() =>
            service.GetBranchEvaluationPeriodsOverviewAsync(null, null, "BOGUS", manager.Id));
    }

    // ----- Qualitative group: a score is accepted only for a group without an active KPI -----------

    [Fact]
    public async Task GetEvaluationFormAsync_ExcludesGroup_WhenEveryKpiOfTheGroupIsInactive()
    {
        var (context, service) = CreateTestEnvironment();
        var (_, _, period, manager, staff) = await SeedBaseScenarioAsync(context);
        await CompleteBaseScenarioAsync(context, period, staff);
        var serviceGroup = await context.EvaluationProfileItems.FirstAsync(i => i.Name == "Chat luong dich vu");
        (await context.KpiDefinitions.SingleAsync(k => k.Code == "CSAT")).Status = KpiStatus.Inactive;
        await context.SaveChangesAsync();

        var form = await service.GetEvaluationFormAsync(staff.Id, period.Id, manager.Id);
        await Assert.ThrowsAsync<ValidationException>(() => service.SubmitEvaluationAsync(
            new SubmitEvaluationRequestDto(staff.Id, period.Id, Comment: "Hoàn tất", IsDraft: false),
            manager.Id));

        Assert.DoesNotContain(form.CriteriaGroups, g => g.EvaluationProfileItemId == serviceGroup.Id);
        var kdGroup = Assert.Single(form.CriteriaGroups);
        Assert.Equal(60m, kdGroup.WeightPercent); // P5D-04: the approved weight, not normalised to 100
        Assert.Equal(100m, kdGroup.GroupScore);
        Assert.Null(form.Summary.TotalScore);
        Assert.Contains(form.Summary.Blockers!, b => b.GroupName == "Chat luong dich vu");
    }

    [Fact]
    public async Task SubmitEvaluationAsync_Complete_SucceedsWithoutQualitativeScores_WhenCommentIsProvided()
    {
        var (context, service) = CreateTestEnvironment();
        var (_, _, period, manager, staff) = await SeedBaseScenarioAsync(context);
        await CompleteBaseScenarioAsync(context, period, staff);

        var result = await service.SubmitEvaluationAsync(
            new SubmitEvaluationRequestDto(staff.Id, period.Id, Comment: "Hoàn thành tốt", IsDraft: false),
            manager.Id);

        Assert.Equal("CALCULATED", result.Status);
        Assert.Equal(100m, result.TotalScore);
    }

    [Fact]
    public async Task SubmitEvaluationAsync_Complete_IsRefusedWithPeriodNotLockedYet_BeforeRankingLockDay()
    {
        var (context, _) = CreateTestEnvironment();
        var (_, _, period, manager, staff) = await SeedBaseScenarioAsync(context);
        var service = CreateServiceAt(context, new DateTimeOffset(2026, 10, 19, 9, 0, 0, TimeSpan.FromHours(7)));

        var ex = await Assert.ThrowsAsync<ConflictException>(() => service.SubmitEvaluationAsync(
            new SubmitEvaluationRequestDto(staff.Id, period.Id, Comment: "Hoàn thành tốt", IsDraft: false),
            manager.Id));

        Assert.Equal(ErrorCodes.PeriodNotLockedYet, ex.ErrorCode);
        var stored = await context.PerformanceEvaluations.SingleOrDefaultAsync(pe => pe.EmployeeId == staff.Id);
        Assert.True(stored is null || stored.Status == PerformanceEvaluationStatus.Draft);
    }

    [Fact]
    public async Task SubmitEvaluationAsync_Draft_IsAllowedBeforeRankingLockDay()
    {
        var (context, _) = CreateTestEnvironment();
        var (_, _, period, manager, staff) = await SeedBaseScenarioAsync(context);
        var service = CreateServiceAt(context, new DateTimeOffset(2026, 10, 19, 9, 0, 0, TimeSpan.FromHours(7)));

        var result = await service.SubmitEvaluationAsync(
            new SubmitEvaluationRequestDto(staff.Id, period.Id, Comment: "Nháp", IsDraft: true),
            manager.Id);

        Assert.Equal("DRAFT", result.Status);
    }

    [Fact]
    public async Task SubmitEvaluationAsync_Complete_FromRankingLockDay_MovesDraftToCalculated()
    {
        var (context, _) = CreateTestEnvironment();
        var (_, _, period, manager, staff) = await SeedBaseScenarioAsync(context);
        await CompleteBaseScenarioAsync(context, period, staff);
        var service = CreateServiceAt(context, new DateTimeOffset(2026, 10, 20, 9, 0, 0, TimeSpan.FromHours(7)));

        var result = await service.SubmitEvaluationAsync(
            new SubmitEvaluationRequestDto(staff.Id, period.Id, Comment: "Hoàn thành tốt", IsDraft: false),
            manager.Id);

        Assert.Equal("CALCULATED", result.Status);
    }

    [Fact]
    public async Task SubmitEvaluationAsync_Complete_RaisesEvaluationCalculatedOnce_ForTheEmployee()
    {
        var (context, _) = CreateTestEnvironment();
        var (_, _, period, manager, staff) = await SeedBaseScenarioAsync(context);
        await CompleteBaseScenarioAsync(context, period, staff);
        var notifier = new RecordingNotifier();
        var service = CreateServiceAt(context, new DateTimeOffset(2026, 10, 20, 9, 0, 0, TimeSpan.FromHours(7)), notifier);

        await service.SubmitEvaluationAsync(
            new SubmitEvaluationRequestDto(staff.Id, period.Id, Comment: "Hoàn thành tốt", IsDraft: false),
            manager.Id);
        await service.SubmitEvaluationAsync(
            new SubmitEvaluationRequestDto(staff.Id, period.Id, Comment: "Hoàn thành tốt", IsDraft: false),
            manager.Id);

        var draft = Assert.Single(notifier.Drafts, d => d.Type == NotificationType.EvaluationCalculated);
        Assert.Equal(staff.Id, draft.RecipientEmployeeId);
    }

    [Fact]
    public async Task SubmitEvaluationAsync_Draft_DoesNotRaiseEvaluationCalculated()
    {
        var (context, _) = CreateTestEnvironment();
        var (_, _, period, manager, staff) = await SeedBaseScenarioAsync(context);
        var notifier = new RecordingNotifier();
        var service = CreateServiceAt(context, new DateTimeOffset(2026, 10, 19, 9, 0, 0, TimeSpan.FromHours(7)), notifier);

        await service.SubmitEvaluationAsync(
            new SubmitEvaluationRequestDto(staff.Id, period.Id, Comment: "Nháp", IsDraft: true),
            manager.Id);

        Assert.DoesNotContain(notifier.Drafts, d => d.Type == NotificationType.EvaluationCalculated);
    }

    [Fact]
    public async Task GetEvaluationFormAsync_CanComplete_IsFalseBeforeRankingLockDay_AndTrueFromIt()
    {
        var (context, _) = CreateTestEnvironment();
        var (_, _, period, manager, staff) = await SeedBaseScenarioAsync(context);

        var before = await CreateServiceAt(context, new DateTimeOffset(2026, 10, 19, 9, 0, 0, TimeSpan.FromHours(7)))
            .GetEvaluationFormAsync(staff.Id, period.Id, manager.Id);
        var from = await CreateServiceAt(context, new DateTimeOffset(2026, 10, 20, 9, 0, 0, TimeSpan.FromHours(7)))
            .GetEvaluationFormAsync(staff.Id, period.Id, manager.Id);

        Assert.True(before.CanEdit);
        Assert.False(before.CanComplete);
        Assert.True(from.CanComplete);
    }

    [Fact]
    public async Task GetPersonalEvaluationAsync_CanAppeal_IsTrueWhenCalculated()
    {
        var (context, _) = CreateTestEnvironment();
        var (_, _, period, _, staff) = await SeedBaseScenarioAsync(context);
        var now = DateTimeOffset.UtcNow;
        period.EndDate = DateOnly.FromDateTime(now.UtcDateTime).AddDays(30);
        await context.PerformanceEvaluations.AddAsync(new PerformanceEvaluation
        {
            Id = Guid.NewGuid(),
            EmployeeId = staff.Id,
            EvaluationPeriodId = period.Id,
            Status = PerformanceEvaluationStatus.Calculated,
            TotalScore = 85m,
            CalculatedAt = now,
            UpdatedAt = now,
        });
        await context.SaveChangesAsync();

        var view = await CreateServiceAt(context, now)
            .GetPersonalEvaluationAsync(period.Id, staff.Account!.Id);

        Assert.True(view.CanAppeal);
        Assert.Null(view.Tier);
        Assert.Null(view.RankingPercentile);
        Assert.Null(view.RankingPosition);
        Assert.Null(view.RankingTotalEmployees);
    }

    [Fact]
    public async Task GetRankingBoardAsync_BlocksSendingUntilEveryStaffIsCalculated()
    {
        var (context, _) = CreateTestEnvironment();
        var (dept, _, period, manager, _) = await SeedBaseScenarioAsync(context);
        var service = CreateServiceAt(context, new DateTimeOffset(2026, 10, 20, 9, 0, 0, TimeSpan.FromHours(7)));

        var board = await service.GetRankingBoardAsync(period.Id, dept.Id, null, manager.Id);

        Assert.False(board.CanSendToDirector);
        Assert.Contains(board.SendBlockers, b => b.Contains("chưa hoàn tất tính điểm"));
    }

    [Fact]
    public async Task GetRankingBoardAsync_BlocksSendingWhileAStaffIsDisputed()
    {
        var (context, _) = CreateTestEnvironment();
        var (dept, _, period, manager, staff) = await SeedBaseScenarioAsync(context);
        var now = DateTimeOffset.UtcNow;
        await context.PerformanceEvaluations.AddAsync(new PerformanceEvaluation
        {
            Id = Guid.NewGuid(),
            EmployeeId = staff.Id,
            EvaluationPeriodId = period.Id,
            Status = PerformanceEvaluationStatus.Disputed,
            TotalScore = 85m,
            CalculatedAt = now,
            UpdatedAt = now,
        });
        await context.SaveChangesAsync();
        var service = CreateServiceAt(context, new DateTimeOffset(2026, 10, 20, 9, 0, 0, TimeSpan.FromHours(7)));

        var board = await service.GetRankingBoardAsync(period.Id, dept.Id, null, manager.Id);

        Assert.False(board.CanSendToDirector);
        Assert.Contains(board.SendBlockers, b => b.Contains("đang khiếu nại"));
    }

    [Fact]
    public async Task AutoAssignRankingBoardAsync_ThrowsConflict_BeforeRankingLockDay()
    {
        var (context, _) = CreateTestEnvironment();
        var (dept, _, period, manager, _) = await SeedBaseScenarioAsync(context);
        var service = CreateServiceAt(context, new DateTimeOffset(2026, 10, 19, 9, 0, 0, TimeSpan.FromHours(7)));

        await Assert.ThrowsAsync<BusinessRuleException>(() =>
            service.AutoAssignRankingBoardAsync(
                new AutoAssignRankingBoardRequestDto(dept.Id, period.Id),
                manager.Id));
    }

    [Fact]
    public async Task AutoAssignRankingBoardAsync_FillsTiersInScoreOrder_FromTheLockDay()
    {
        var (context, _) = CreateTestEnvironment();
        var (dept, _, period, manager, staff) = await SeedBaseScenarioAsync(context);
        var now = DateTimeOffset.UtcNow;
        await context.PerformanceEvaluations.AddAsync(new PerformanceEvaluation
        {
            Id = Guid.NewGuid(),
            EmployeeId = staff.Id,
            EvaluationPeriodId = period.Id,
            Status = PerformanceEvaluationStatus.Calculated,
            TotalScore = 85m,
            CalculatedAt = now,
            UpdatedAt = now,
        });
        await context.SaveChangesAsync();
        var service = CreateServiceAt(context, new DateTimeOffset(2026, 10, 20, 9, 0, 0, TimeSpan.FromHours(7)));

        var board = await service.AutoAssignRankingBoardAsync(
            new AutoAssignRankingBoardRequestDto(dept.Id, period.Id),
            manager.Id);

        Assert.Equal("A3", board.StaffRows.Single(r => r.EmployeeId == staff.Id).FinalTier);
    }

    [Fact]
    public async Task ExportRankingBoardAsync_ReturnsWorkbookNamedAfterThePeriod()
    {
        var (context, _) = CreateTestEnvironment();
        var (dept, _, period, manager, _) = await SeedBaseScenarioAsync(context);
        var service = CreateServiceAt(context, new DateTimeOffset(2026, 10, 20, 9, 0, 0, TimeSpan.FromHours(7)));

        var export = await service.ExportRankingBoardAsync(period.Id, dept.Id, manager.Id);

        Assert.Equal((byte)'P', export.Content[0]);
        Assert.Equal((byte)'K', export.Content[1]);
        Assert.Equal($"xep-hang-phong-{period.Code}.xlsx", export.FileName);
    }

    private static EvaluationService CreateServiceAt(
        AppDbContext context,
        DateTimeOffset now,
        INotifier? notifier = null,
        G54.BLL.Common.SystemParametersOptions? customParams = null,
        TimeProvider? clock = null) =>
        new(
            context,
            NullLogger<EvaluationService>.Instance,
            new FakePermissionService(
                null,
                new UserPermissionDto("evaluation", "read", "All", "EVALUATION_READ"),
                new UserPermissionDto("evaluation", "submit", "All", "EVALUATION_SUBMIT"),
                new UserPermissionDto("evaluation", "calibrate", "All", "EVALUATION_CALIBRATE"),
                new UserPermissionDto("evaluation", "finalize", "All", "EVALUATION_FINALIZE")),
            new PerformanceScoreCalculator(context, new PerformanceScoreFormula()),
            time: clock ?? new FixedTimeProvider(now),
            notifier: notifier ?? new RecordingNotifier(),
            parameters: customParams is null ? null : Microsoft.Extensions.Options.Options.Create(customParams));

    [Fact]
    public async Task GetDepartmentCalibrationAsync_ReadsStoredQualitativeMarker_WhenPresent()
    {
        var (context, service) = CreateTestEnvironment();
        var (dept, _, period, manager, staff) = await SeedBaseScenarioAsync(context);
        var qualitativeRoot = await context.EvaluationProfileItems.FirstAsync(i => i.Name == "Van hanh & Tuan thu");

        await CompleteBaseScenarioAsync(context, period, staff);
        context.EvaluationProfileItems.Add(qualitativeRoot);
        foreach (var root in await context.EvaluationProfileItems.Where(i => i.ParentItemId == null && i.Id != qualitativeRoot.Id).ToListAsync())
        {
            root.WeightPercent = 35m;
        }

        await context.SaveChangesAsync();

        var unscored = (await service.GetDepartmentCalibrationAsync(period.Id, dept.Id, null, manager.Id))
            .RankedRoster.Single(e => e.EmployeeId == staff.Id);
        var json = $$"""[{"evaluationProfileItemId":"{{qualitativeRoot.Id}}","score":70,"notes":null}]""";
        await StoreCommentAsync(context, staff, period, $"<!-- QUALITATIVE_JSON: {json} -->", PerformanceEvaluationStatus.Draft);
        var scored = (await service.GetDepartmentCalibrationAsync(period.Id, dept.Id, null, manager.Id))
            .RankedRoster.Single(e => e.EmployeeId == staff.Id);

        Assert.Null(unscored.QualitativeScore); // P5D-04: not scored is not 0
        Assert.Equal(70m, scored.QualitativeScore);
        Assert.Null(unscored.TotalScore);
        Assert.Equal(91m, scored.TotalScore); // HDV and CSAT 100 x 70% + 70 x 30%
    }

    // ----- Save and lock rules enforced by the service, not only by the form's flags ---------------

    [Theory]
    [InlineData(PerformanceEvaluationStatus.Submitted)]
    [InlineData(PerformanceEvaluationStatus.Final)]
    public async Task SubmitEvaluationAsync_ThrowsConflict_WhenTheEvaluationIsAlreadyPastCalculated(PerformanceEvaluationStatus status)
    {
        var (context, service) = CreateTestEnvironment();
        var (_, _, period, manager, staff) = await SeedBaseScenarioAsync(context);
        await StoreCommentAsync(context, staff, period, "Nhận xét gốc", status);

        var ex = await Assert.ThrowsAsync<ConflictException>(() => service.SubmitEvaluationAsync(
            new SubmitEvaluationRequestDto(staff.Id, period.Id, Comment: "Ghi đè", IsDraft: true), manager.Id));

        Assert.Equal(ErrorCodes.PerformanceEvaluationInvalidState, ex.ErrorCode);
        var stored = await context.PerformanceEvaluations.AsNoTracking().SingleAsync();
        Assert.Equal(status, stored.Status);
        Assert.Equal("Nhận xét gốc", stored.Comment);
    }

    [Theory]
    [InlineData(PerformanceEvaluationStatus.Draft)]
    [InlineData(PerformanceEvaluationStatus.Calculated)]
    public async Task SubmitEvaluationAsync_Saves_WhenTheEvaluationIsStillDraftOrCalculated(PerformanceEvaluationStatus status)
    {
        var (context, service) = CreateTestEnvironment();
        var (_, _, period, manager, staff) = await SeedBaseScenarioAsync(context);
        await StoreCommentAsync(context, staff, period, "Nhận xét gốc", status);

        await service.SubmitEvaluationAsync(
            new SubmitEvaluationRequestDto(staff.Id, period.Id, Comment: "Nhận xét mới", IsDraft: true), manager.Id);

        var stored = await ReadStoredCommentAsync(context, staff.Id, period.Id);
        Assert.Equal("Nhận xét mới", stored);
    }

    [Theory]
    [InlineData(PerformanceEvaluationStatus.Draft)]
    [InlineData(PerformanceEvaluationStatus.Calculated)]
    // P5Z-01: a result never sent for review does not hold the period open; it is locked as unpublished, never approved.
    public async Task AutoLock_LocksAResultNeverSentForReview_AsUnpublished(PerformanceEvaluationStatus status)
    {
        var (context, _) = CreateTestEnvironment();
        var (_, _, period, _, staff) = await SeedBaseScenarioAsync(context);
        await StoreCommentAsync(context, staff, period, "Nhận xét", status);

        await LockDueAsync(context);

        context.ChangeTracker.Clear();
        Assert.Equal(PeriodStatus.Locked, (await context.EvaluationPeriods.AsNoTracking().SingleAsync(p => p.Id == period.Id)).Status);
        var stored = await context.PerformanceEvaluations.AsNoTracking().SingleAsync();
        Assert.Equal(status, stored.Status);
        Assert.Equal("Nhận xét", stored.Comment);
        Assert.Null(stored.ApprovedAt);
        Assert.Null(stored.FinalTier);
        Assert.Contains("\"Kind\":\"UNPUBLISHED_AT_LOCK\"", stored.SnapshotJson);
    }

    [Fact]
    public async Task AutoLock_KeepsTheApprovalTimeOfAnEvaluationThatIsAlreadyFinal()
    {
        var (context, _) = CreateTestEnvironment();
        var (dept, position, period, manager, staff) = await SeedBaseScenarioAsync(context);
        var profile = context.EvaluationProfiles.Single(ep => ep.JobPositionId == position.Id);
        var earlier = new DateTimeOffset(2026, 10, 20, 8, 0, 0, TimeSpan.Zero);
        var final = await AddScoredEvaluationAsync(context, staff, period, profile, 90m, PerformanceEvaluationStatus.Final);
        final.ApprovedAt = earlier;
        var peer = new Employee
        {
            Id = Guid.NewGuid(),
            EmployeeCode = "NV-FINAL",
            FullName = "Nhân viên chờ chốt",
            Email = "inreview@progest.local",
            DepartmentId = dept.Id,
            JobPositionId = position.Id,
            Status = EmployeeStatus.Active,
            LastSyncAt = DateTimeOffset.UtcNow,
            UpdatedAt = DateTimeOffset.UtcNow,
        };
        await context.Employees.AddAsync(peer);
        await context.SaveChangesAsync();
        await AddScoredEvaluationAsync(context, peer, period, profile, 80m, PerformanceEvaluationStatus.Final);

        await LockDueAsync(context);

        context.ChangeTracker.Clear();
        var stored = await context.PerformanceEvaluations.AsNoTracking().ToListAsync();
        Assert.All(stored, pe => Assert.Equal(PerformanceEvaluationStatus.Final, pe.Status));
        Assert.Equal(earlier, stored.Single(pe => pe.EmployeeId == staff.Id).ApprovedAt);
    }

    [Fact]
    public async Task GetBranchApprovalOverviewAsync_CannotFinalize_WhenAnEvaluationOfTheDepartmentWasNeverSentForReview()
    {
        var (context, service) = CreateTestEnvironment();
        var (dept, position, period, manager, staff) = await SeedBaseScenarioAsync(context);
        var profile = context.EvaluationProfiles.Single(ep => ep.JobPositionId == position.Id);
        var peer = new Employee
        {
            Id = Guid.NewGuid(),
            EmployeeCode = "NV-NOTREADY",
            FullName = "Nhân viên chưa trình duyệt",
            Email = "notready@progest.local",
            DepartmentId = dept.Id,
            JobPositionId = position.Id,
            Status = EmployeeStatus.Active,
            LastSyncAt = DateTimeOffset.UtcNow,
            UpdatedAt = DateTimeOffset.UtcNow,
        };
        await context.Employees.AddAsync(peer);
        await context.SaveChangesAsync();
        await AddScoredEvaluationAsync(context, staff, period, profile, 90m, PerformanceEvaluationStatus.Submitted);
        await AddScoredEvaluationAsync(context, peer, period, profile, 80m, PerformanceEvaluationStatus.Calculated);

        var overview = await service.GetBranchApprovalOverviewAsync(period.Id, manager.Id);

        // The department reads IN_REVIEW because one evaluation is, yet finalizing would be refused: the flag must agree.
        Assert.Equal("IN_REVIEW", overview.Departments.Single(d => d.DepartmentId == dept.Id).Status);
        Assert.False(overview.CanFinalize);
    }

    [Fact]
    public async Task GetBranchApprovalOverviewAsync_CanFinalize_WhenEveryEvaluationWasSentForReview()
    {
        var (context, service) = CreateTestEnvironment();
        var (_, position, period, manager, staff) = await SeedBaseScenarioAsync(context);
        var profile = context.EvaluationProfiles.Single(ep => ep.JobPositionId == position.Id);
        await AddScoredEvaluationAsync(context, staff, period, profile, 90m, PerformanceEvaluationStatus.Final);

        var overview = await service.GetBranchApprovalOverviewAsync(period.Id, manager.Id);

        // KPI-CALC 5D (P5Z-01): the period locks itself at autoLockAt; nobody can close it from the overview.
        Assert.False(overview.CanFinalize);
        Assert.False(overview.CanClosePeriod);
        Assert.Empty(overview.CloseBlockers!);
        Assert.Equal(new DateTimeOffset(period.EndDate.AddDays(12).ToDateTime(new TimeOnly(17, 0)), TimeSpan.FromHours(7)), overview.AutoLockAt);
    }

    // ----- Free text never becomes system data (markers) and stays within the configured limit -----

    private const string FakeCalibrationMarker = "<!-- CALIBRATION_JSON: {\"CalibratedTier\":\"A1\",\"Reason\":\"x\",\"CoachingFlag\":false} -->";

    [Fact]
    public async Task SubmitEvaluationAsync_ThrowsValidation_WhenTheCommentCarriesAMarker()
    {
        var (context, service) = CreateTestEnvironment();
        var (_, _, period, manager, staff) = await SeedBaseScenarioAsync(context);

        var ex = await Assert.ThrowsAsync<ValidationException>(() => service.SubmitEvaluationAsync(
            new SubmitEvaluationRequestDto(staff.Id, period.Id, Comment: $"Nhận xét {FakeCalibrationMarker}", IsDraft: true),
            manager.Id));

        Assert.Equal(400, ex.StatusCode);
        Assert.Empty(context.PerformanceEvaluations);
    }

    [Theory]
    [InlineData("<!-- ")]
    [InlineData(" -->")]
    public async Task SubmitEvaluationAsync_ThrowsValidation_WhenTheCoachingPlanBreaksAMarkerDelimiter(string fragment)
    {
        var (context, service) = CreateTestEnvironment();
        var (_, _, period, manager, staff) = await SeedBaseScenarioAsync(context);

        var ex = await Assert.ThrowsAsync<ValidationException>(() => service.SubmitEvaluationAsync(
            new SubmitEvaluationRequestDto(staff.Id, period.Id, CoachingPlan: $"Kèm cặp{fragment}", IsDraft: true), manager.Id));

        Assert.Equal(400, ex.StatusCode);
        Assert.Empty(context.PerformanceEvaluations);
    }

    [Fact]
    public async Task SubmitDepartmentCalibrationAsync_ThrowsValidation_WhenTheNotesCarryAMarker()
    {
        var (context, service) = CreateTestEnvironment();
        var (dept, _, period, manager, staff) = await SeedBaseScenarioAsync(context);

        var ex = await Assert.ThrowsAsync<ValidationException>(() => service.SubmitDepartmentCalibrationAsync(
            new SubmitCalibrationRequestDto(
                dept.Id, period.Id, [new(staff.Id, "B")], Notes: FakeCalibrationMarker, IsDraft: true),
            manager.Id));

        Assert.Equal(400, ex.StatusCode);
        Assert.Empty(context.PerformanceEvaluations);
    }

    [Fact]
    public async Task RejectDepartmentCalibrationAsync_ThrowsValidation_WhenTheReasonCarriesAMarker()
    {
        var (context, service) = CreateTestEnvironment();
        var (dept, _, period, manager, staff) = await SeedBaseScenarioAsync(context);
        await StoreCommentAsync(context, staff, period, "Nhận xét", PerformanceEvaluationStatus.Submitted);

        var ex = await Assert.ThrowsAsync<ValidationException>(() => service.RejectDepartmentCalibrationAsync(
            dept.Id, new RejectCalibrationRequestDto(period.Id, FakeCalibrationMarker), manager.Id));

        Assert.Equal(400, ex.StatusCode);
        var stored = await context.PerformanceEvaluations.AsNoTracking().SingleAsync();
        Assert.Equal(PerformanceEvaluationStatus.Submitted, stored.Status);
        Assert.Equal("Nhận xét", stored.Comment);
    }

    [Theory]
    [InlineData("Comment")]
    [InlineData("CoachingPlan")]
    public async Task EvaluationFreeText_IsLimitedBySystemParameter_EvalCommentMaxLength(string fieldName)
    {
        var (context, _) = CreateTestEnvironment();
        var (_, _, period, manager, staff) = await SeedBaseScenarioAsync(context);
        var options = Microsoft.Extensions.Options.Options.Create(
            new G54.BLL.Common.SystemParametersOptions { EvalCommentMaxLength = 60 });
        var permissions = new FakePermissionService(
            null,
            new UserPermissionDto("evaluation", "read", "All", "EVALUATION_READ"),
            new UserPermissionDto("evaluation", "submit", "All", "EVALUATION_SUBMIT"));
        var customService = new EvaluationService(
            context,
            NullLogger<EvaluationService>.Instance,
            permissions,
            new PerformanceScoreCalculator(context, new PerformanceScoreFormula()),
            time: new FixedTimeProvider(InsideOctoberWindow),
            notifier: new RecordingNotifier(),
            parameters: options);

        var validText = new string('a', 60);
        var tooLongText = new string('a', 61);

        var okRequest = fieldName == "Comment"
            ? new SubmitEvaluationRequestDto(staff.Id, period.Id, Comment: validText, IsDraft: true)
            : new SubmitEvaluationRequestDto(staff.Id, period.Id, Comment: "ok", CoachingPlan: validText, IsDraft: true);
        var saved = await customService.SubmitEvaluationAsync(okRequest, manager.Id);
        Assert.NotEqual(Guid.Empty, saved.EvaluationId);

        var badRequest = fieldName == "Comment"
            ? new SubmitEvaluationRequestDto(staff.Id, period.Id, Comment: tooLongText, IsDraft: true)
            : new SubmitEvaluationRequestDto(staff.Id, period.Id, Comment: "ok", CoachingPlan: tooLongText, IsDraft: true);
        var ex = await Assert.ThrowsAsync<ValidationException>(
            () => customService.SubmitEvaluationAsync(badRequest, manager.Id));
        Assert.Contains("60", ex.Message);
    }

    [Fact]
    public async Task GetEvaluationFormAsync_AppliesConfiguredThresholds_AndCalculatesEmployeeSlaSummary()
    {
        var (context, _) = CreateTestEnvironment();
        var (_, _, period, manager, staff) = await SeedBaseScenarioAsync(context);
        var csatKpi = await context.KpiDefinitions.SingleAsync(k => k.Code == "CSAT");
        var csatTarget = new TargetAssignment
        {
            Id = Guid.NewGuid(),
            EmployeeId = staff.Id,
            EvaluationPeriodId = period.Id,
            KpiDefinitionId = csatKpi.Id,
            TargetValue = 100m,
            Version = 1,
            Status = TargetAssignmentStatus.Active,
            CreatedAt = DateTimeOffset.UtcNow,
            UpdatedAt = DateTimeOffset.UtcNow,
        };
        await context.TargetAssignments.AddAsync(csatTarget);
        await context.ActualProgresses.AddAsync(new ActualProgress
        {
            Id = Guid.NewGuid(),
            TargetAssignmentId = csatTarget.Id,
            Value = 92m,
            ProgressDate = new DateOnly(2026, 10, 15),
            Status = ActualProgressStatus.Valid,
            UpdatedAt = DateTimeOffset.UtcNow,
        });

        var workType = new WorkType
        {
            Id = Guid.NewGuid(),
            Code = "WT-SLA",
            Name = "SLA Work",
            Status = RecordStatus.Active,
            UpdatedAt = DateTimeOffset.UtcNow,
        };
        await context.WorkTypes.AddAsync(workType);
        await context.Works.AddRangeAsync(
            new Work
            {
                Id = Guid.NewGuid(),
                Code = "W-ONTIME",
                Title = "On time",
                WorkTypeId = workType.Id,
                AssigneeEmployeeId = staff.Id,
                CreatedBy = manager.Id,
                Status = WorkStatus.Done,
                PlannedEndDate = new DateOnly(2026, 10, 20),
                UpdatedAt = new DateTimeOffset(2026, 10, 18, 10, 0, 0, TimeSpan.FromHours(7)),
                CompletedAt = new DateTimeOffset(2026, 10, 18, 10, 0, 0, TimeSpan.FromHours(7)),
                AssignedAt = DateTimeOffset.UtcNow,
            },
            new Work
            {
                Id = Guid.NewGuid(),
                Code = "W-LATE",
                Title = "Late",
                WorkTypeId = workType.Id,
                AssigneeEmployeeId = staff.Id,
                CreatedBy = manager.Id,
                Status = WorkStatus.Done,
                PlannedEndDate = new DateOnly(2026, 10, 10),
                UpdatedAt = new DateTimeOffset(2026, 10, 12, 10, 0, 0, TimeSpan.FromHours(7)),
                CompletedAt = new DateTimeOffset(2026, 10, 12, 10, 0, 0, TimeSpan.FromHours(7)),
                AssignedAt = DateTimeOffset.UtcNow,
            },
            new Work
            {
                Id = Guid.NewGuid(),
                Code = "W-OPEN",
                Title = "In progress",
                WorkTypeId = workType.Id,
                AssigneeEmployeeId = staff.Id,
                CreatedBy = manager.Id,
                Status = WorkStatus.InProgress,
                PlannedEndDate = new DateOnly(2026, 10, 28),
                UpdatedAt = DateTimeOffset.UtcNow,
                AssignedAt = DateTimeOffset.UtcNow,
            });
        await context.SaveChangesAsync();

        var options = Microsoft.Extensions.Options.Options.Create(new G54.BLL.Common.SystemParametersOptions
        {
            EvalKpiMetThresholdPercent = 95m,
            EvalKpiNearThresholdPercent = 90m,
            EvalCommentMaxLength = 750,
        });
        var permissions = new FakePermissionService(
            null,
            new UserPermissionDto("evaluation", "read", "All", "EVALUATION_READ"),
            new UserPermissionDto("evaluation", "submit", "All", "EVALUATION_SUBMIT"));
        var fixedTime = new FixedTimeProvider(new DateTimeOffset(2026, 10, 22, 9, 0, 0, TimeSpan.FromHours(7)));
        var customService = new EvaluationService(
            context,
            NullLogger<EvaluationService>.Instance,
            permissions,
            new PerformanceScoreCalculator(context, new PerformanceScoreFormula()),
            new RecordingNotifier(),
            time: fixedTime,
            parameters: options);

        var form = await customService.GetEvaluationFormAsync(staff.Id, period.Id, manager.Id);

        Assert.Equal(750, form.FormSettings!.MaxCommentLength);
        Assert.Equal(95m, form.FormSettings.KpiMetThresholdPercent);
        Assert.Equal(90m, form.FormSettings.KpiNearThresholdPercent);
        // HDV = 100% (>= 95 achieved), CSAT = 92% (90..95 near)
        Assert.Equal(1, form.CriteriaSummary!.AchievedCount);
        Assert.Equal(1, form.CriteriaSummary.NearCount);
        Assert.Equal(0, form.CriteriaSummary.BelowCount);
        Assert.Equal(2, form.CriteriaSummary.TotalCount);
        Assert.Equal(50m, form.CriteriaSummary.AchievedRatePercent);
        // SLA: 1 on-time completed, 1 late completed, 1 in-progress -> 50%
        Assert.Equal(1, form.SlaSummary!.OnTimeCompletedCount);
        Assert.Equal(1, form.SlaSummary.OverdueCount);
        Assert.Equal(1, form.SlaSummary.InProgressCount);
        Assert.Equal(50m, form.SlaSummary.OnTimeRatePercent);
    }

    private sealed class FixedTimeProvider(DateTimeOffset utcNow) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => utcNow;
    }
    // ----- A concurrent first save of the same evaluation ----------------------------------------

    private sealed class DuplicateEvaluationInterceptor : SaveChangesInterceptor
    {
        public bool Armed { get; set; }

        public override ValueTask<InterceptionResult<int>> SavingChangesAsync(
            DbContextEventData eventData, InterceptionResult<int> result, CancellationToken cancellationToken = default) =>
            Armed
                ? throw new DbUpdateException(
                    "duplicate key",
                    new Npgsql.PostgresException("duplicate key", "ERROR", "ERROR", Npgsql.PostgresErrorCodes.UniqueViolation))
                : base.SavingChangesAsync(eventData, result, cancellationToken);
    }

    [Fact]
    public async Task SubmitEvaluationAsync_ThrowsConflict_WhenTheDatabaseRejectsTheEvaluationAsADuplicate()
    {
        var interceptor = new DuplicateEvaluationInterceptor();
        var context = new AppDbContext(new DbContextOptionsBuilder<AppDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .AddInterceptors(interceptor)
            .Options);
        DowngradeTestData.Seed(context);
        var (_, _, period, manager, staff) = await SeedBaseScenarioAsync(context);
        var service = CreateServiceWith(context, NullLogger<EvaluationService>.Instance);
        interceptor.Armed = true;

        var ex = await Assert.ThrowsAsync<ConflictException>(() => service.SubmitEvaluationAsync(
            new SubmitEvaluationRequestDto(staff.Id, period.Id, Comment: "Nhận xét", IsDraft: true), manager.Id));

        Assert.Equal(409, ex.StatusCode);
    }

    // ----- A save that loses a race with another request is a 409, never a server error ---------

    private sealed class FailingSaveInterceptor(Func<Exception> failure) : SaveChangesInterceptor
    {
        public bool Armed { get; set; }

        public override ValueTask<InterceptionResult<int>> SavingChangesAsync(
            DbContextEventData eventData, InterceptionResult<int> result, CancellationToken cancellationToken = default) =>
            Armed ? throw failure() : base.SavingChangesAsync(eventData, result, cancellationToken);
    }

    public static TheoryData<string> SaveRaceFailures => new() { "unique", "concurrency" };

    private static Exception SaveRaceFailure(string kind) => kind == "unique"
        ? new DbUpdateException(
            "duplicate key",
            new Npgsql.PostgresException("duplicate key", "ERROR", "ERROR", Npgsql.PostgresErrorCodes.UniqueViolation))
        : new DbUpdateConcurrencyException("row changed or removed by another request");

    /// <summary>
    /// A service and a context that fails on save once armed, plus a second context on the same store (no interceptor) to
    /// show that nothing was written.
    /// </summary>
    private static (AppDbContext Context, AppDbContext Check, EvaluationService Service, FailingSaveInterceptor Interceptor) CreateFailingSaveEnvironment(string kind)
    {
        var name = Guid.NewGuid().ToString();
        var interceptor = new FailingSaveInterceptor(() => SaveRaceFailure(kind));
        var context = new AppDbContext(new DbContextOptionsBuilder<AppDbContext>()
            .UseInMemoryDatabase(name)
            .AddInterceptors(interceptor)
            .Options);
        var check = new AppDbContext(new DbContextOptionsBuilder<AppDbContext>().UseInMemoryDatabase(name).Options);
        DowngradeTestData.Seed(context);
        var service = new EvaluationService(
            context,
            NullLogger<EvaluationService>.Instance,
            new FakePermissionService(
                null,
                new UserPermissionDto("evaluation", "read", "All", "EVALUATION_READ"),
                new UserPermissionDto("evaluation", "submit", "All", "EVALUATION_SUBMIT"),
                new UserPermissionDto("evaluation", "calibrate", "All", "EVALUATION_CALIBRATE")),
            new PerformanceScoreCalculator(context, new PerformanceScoreFormula()),
            new RecordingNotifier());
        return (context, check, service, interceptor);
    }

    [Theory]
    [MemberData(nameof(SaveRaceFailures))]
    public async Task SubmitEvaluationAsync_ThrowsConflict_WhenTheSaveLosesARaceWithAnotherRequest(string kind)
    {
        var (context, check, service, interceptor) = CreateFailingSaveEnvironment(kind);
        var (_, _, period, manager, staff) = await SeedBaseScenarioAsync(context);
        interceptor.Armed = true;

        var ex = await Assert.ThrowsAsync<ConflictException>(() => service.SubmitEvaluationAsync(
            new SubmitEvaluationRequestDto(staff.Id, period.Id, Comment: "Nhận xét", IsDraft: true), manager.Id));

        Assert.Equal(409, ex.StatusCode);
        Assert.Empty(check.PerformanceEvaluations);
        Assert.Empty(check.PerformanceContributions);
    }

    [Theory]
    [MemberData(nameof(SaveRaceFailures))]
    public async Task SubmitDepartmentCalibrationAsync_ThrowsConflict_WhenTheSaveLosesARaceWithAnotherRequest(string kind)
    {
        var (context, check, service, interceptor) = CreateFailingSaveEnvironment(kind);
        var (dept, _, period, manager, staff) = await SeedBaseScenarioAsync(context);
        await CompleteBaseScenarioAsync(context, period, staff);
        // P5A-02: the calibration keeps the system tier, so only the lost race can refuse it.
        var systemTier = (await service.GetDepartmentCalibrationAsync(period.Id, dept.Id, null, manager.Id))
            .RankedRoster.Single(r => r.EmployeeId == staff.Id).ProposedTier!;
        interceptor.Armed = true;

        // The employee has no evaluation yet, so the calibration creates one together with its KPI rows.
        var ex = await Assert.ThrowsAsync<ConflictException>(() => service.SubmitDepartmentCalibrationAsync(
            new SubmitCalibrationRequestDto(
                dept.Id, period.Id, [new CalibrationAdjustmentItemDto(staff.Id, systemTier, null, false)], IsDraft: true),
            manager.Id));

        Assert.Equal(409, ex.StatusCode);
        Assert.Empty(check.PerformanceEvaluations);
        Assert.Empty(check.PerformanceContributions);
    }

    [Fact]
    public async Task ApproveDepartmentCalibrationAsync_ApprovesInReviewEvaluations()
    {
        var (context, service) = CreateTestEnvironment();
        var (dept, position, period, manager, staff) = await SeedBaseScenarioAsync(context);
        // P5D-06: the manager is in the department's evaluation too.
        await AddEvaluationAsync(context, manager, period, position, 80m, PerformanceEvaluationStatus.Submitted);

        var pe = new PerformanceEvaluation
        {
            Id = Guid.NewGuid(),
            EmployeeId = staff.Id,
            EvaluationPeriodId = period.Id,
            Status = PerformanceEvaluationStatus.Submitted,
            TotalScore = 85m,
            CalculatedAt = DateTimeOffset.UtcNow,
            UpdatedAt = DateTimeOffset.UtcNow,
        };
        await context.PerformanceEvaluations.AddAsync(pe);
        await context.SaveChangesAsync();

        var result = await service.ApproveDepartmentCalibrationAsync(
            dept.Id,
            new ApproveDepartmentRankingRequestDto(period.Id, "Duyệt theo đề xuất"),
            manager.Id);

        Assert.Equal("FINAL", result.Status);
        Assert.Equal(2, result.ApprovedEvaluationsCount);

        var updated = await context.PerformanceEvaluations.FindAsync(pe.Id);
        Assert.NotNull(updated);
        Assert.Equal(PerformanceEvaluationStatus.Final, updated.Status);
    }

    [Fact]
    public async Task ApproveDepartmentCalibrationAsync_ThrowsNotFound_WhenNoEvaluationsExist()
    {
        var (context, service) = CreateTestEnvironment();
        var (dept, _, period, manager, _) = await SeedBaseScenarioAsync(context);

        // KPI-CALC 5D (P5D-06): employees in the evaluation without one block the approval instead of a 404.
        var ex = await Assert.ThrowsAsync<ConflictException>(() => service.ApproveDepartmentCalibrationAsync(
            dept.Id,
            new ApproveDepartmentRankingRequestDto(period.Id, "Duyệt"),
            manager.Id));
        Assert.Equal(ErrorCodes.PerformanceEvaluationInvalidState, ex.ErrorCode);
        Assert.Empty(context.PerformanceEvaluations);
    }

    [Fact]
    public async Task ApproveDepartmentCalibrationAsync_ThrowsBusiness_WhenPeriodIsLockedOrClosed()
    {
        var (context, service) = CreateTestEnvironment();
        var (dept, _, period, manager, staff) = await SeedBaseScenarioAsync(context);

        period.Status = PeriodStatus.Locked;
        await context.SaveChangesAsync();

        var pe = new PerformanceEvaluation
        {
            Id = Guid.NewGuid(),
            EmployeeId = staff.Id,
            EvaluationPeriodId = period.Id,
            Status = PerformanceEvaluationStatus.Submitted,
            TotalScore = 85m,
            CalculatedAt = DateTimeOffset.UtcNow,
            UpdatedAt = DateTimeOffset.UtcNow,
        };
        await context.PerformanceEvaluations.AddAsync(pe);
        await context.SaveChangesAsync();

        var ex = await Assert.ThrowsAsync<BusinessRuleException>(() => service.ApproveDepartmentCalibrationAsync(
            dept.Id,
            new ApproveDepartmentRankingRequestDto(period.Id, "Duyệt"),
            manager.Id));

        Assert.Equal(ErrorCodes.Conflict, ex.ErrorCode);
    }

    [Fact]
    public async Task ApproveDepartmentCalibrationAsync_ThrowsBusiness_WhenDepartmentHasActiveDispute()
    {
        var (context, service) = CreateTestEnvironment();
        var (dept, _, period, manager, staff) = await SeedBaseScenarioAsync(context);

        var pe = new PerformanceEvaluation
        {
            Id = Guid.NewGuid(),
            EmployeeId = staff.Id,
            EvaluationPeriodId = period.Id,
            Status = PerformanceEvaluationStatus.Disputed,
            TotalScore = 80m,
            CalculatedAt = DateTimeOffset.UtcNow,
            UpdatedAt = DateTimeOffset.UtcNow,
        };
        await context.PerformanceEvaluations.AddAsync(pe);
        await context.SaveChangesAsync();

        var ex = await Assert.ThrowsAsync<ConflictException>(() => service.ApproveDepartmentCalibrationAsync(
            dept.Id,
            new ApproveDepartmentRankingRequestDto(period.Id, "Duyệt"),
            manager.Id));

        Assert.Equal(ErrorCodes.EvaluationDisputePending, ex.ErrorCode);
    }

    [Fact]
    public async Task GetPreCloseCheckAsync_ReturnsCorrectChecklistItems()
    {
        var (context, service) = CreateTestEnvironment();
        var (dept, _, period, manager, staff) = await SeedBaseScenarioAsync(context);

        var check = await service.GetPreCloseCheckAsync(period.Id, manager.Id);

        Assert.NotNull(check);
        Assert.Equal(period.Id, check.PeriodId);
        Assert.Equal(period.Code, check.PeriodCode);
        Assert.Equal(5, check.Items.Count);
        Assert.Contains(check.Items, i => i.Code == "IN_REVIEW_SUBMISSIONS");
        Assert.Contains(check.Items, i => i.Code == "MANUAL_WORK_ITEMS");
        Assert.Contains(check.Items, i => i.Code == "OPEN_DISPUTES");
        Assert.Contains(check.Items, i => i.Code == "UNAPPROVED_DEPARTMENTS");
        Assert.Contains(check.Items, i => i.Code == "CORE_BANKING_IMPORT");
    }

    [Fact]
    public async Task GetPreCloseCheckAsync_DetectsOpenDisputes_AndSetsCanPublishFalse()
    {
        var (context, service) = CreateTestEnvironment();
        var (dept, _, period, manager, staff) = await SeedBaseScenarioAsync(context);

        var pe = new PerformanceEvaluation
        {
            Id = Guid.NewGuid(),
            EmployeeId = staff.Id,
            EvaluationPeriodId = period.Id,
            Status = PerformanceEvaluationStatus.Disputed,
            TotalScore = 75m,
            CalculatedAt = DateTimeOffset.UtcNow,
            UpdatedAt = DateTimeOffset.UtcNow,
        };
        await context.PerformanceEvaluations.AddAsync(pe);
        await context.SaveChangesAsync();

        var check = await service.GetPreCloseCheckAsync(period.Id, manager.Id);

        Assert.NotNull(check);
        Assert.False(check.CanPublish);
        Assert.True(check.TotalUnresolvedCount > 0);
        var disputeItem = check.Items.Single(i => i.Code == "OPEN_DISPUTES");
        Assert.False(disputeItem.IsPassed);
        Assert.Equal(1, disputeItem.RemainingCount);
    }

    [Fact]
    public async Task GetPersonalEvaluationAsync_ReturnsCriteriaScoresTierAndPreviousComparison()
    {
        var (context, service) = CreateTestEnvironment();
        var (dept, position, period, _, staff) = await SeedBaseScenarioAsync(context);
        var now = DateTimeOffset.UtcNow;

        var prevPeriod = new EvaluationPeriod
        {
            Id = Guid.NewGuid(),
            Code = "2026-09",
            Name = "Tháng 09/2026",
            PeriodType = PeriodType.Month,
            StartDate = new DateOnly(2026, 9, 1),
            EndDate = new DateOnly(2026, 9, 30),
            Status = PeriodStatus.Closed,
            UpdatedAt = now,
        };
        await context.EvaluationPeriods.AddAsync(prevPeriod);

        await context.PerformanceEvaluations.AddRangeAsync(
            new PerformanceEvaluation
            {
                Id = Guid.NewGuid(),
                EmployeeId = staff.Id,
                EvaluationPeriodId = prevPeriod.Id,
                Status = PerformanceEvaluationStatus.Final,
                TotalScore = 75m,
                CalculatedAt = now,
                UpdatedAt = now,
            },
            new PerformanceEvaluation
            {
                Id = Guid.NewGuid(),
                EmployeeId = staff.Id,
                EvaluationPeriodId = period.Id,
                Status = PerformanceEvaluationStatus.Final,
                TotalScore = 88m,
                Comment = "Hoàn thành tốt chỉ tiêu tháng.",
                CalculatedAt = now,
                UpdatedAt = now,
            });
        await context.SaveChangesAsync();

        var view = await service.GetPersonalEvaluationAsync(period.Id, staff.Account!.Id);

        Assert.Equal(period.Id, view.PeriodId);
        Assert.Equal("FINAL", view.Status);
        Assert.Equal(88m, view.TotalPeScore);
        Assert.Equal(13m, view.ScoreDelta);
        Assert.Equal("Tháng 09/2026", view.PreviousPeriodName);
        Assert.Equal(75m, view.PreviousPeriodScore);
        Assert.Equal("Hoàn thành tốt chỉ tiêu tháng.", view.ManagerFeedback);
        Assert.Equal("RM Khách hàng cá nhân", view.RankingRoleTitle);
        Assert.DoesNotContain("ngày", view.AppealDeadlineText);
        Assert.NotEmpty(view.Criteria);
        Assert.Contains(view.Criteria, c => c.HasDrilldown && c.KpiDefinitionId.HasValue);
        Assert.All(view.Criteria, c =>
        {
            Assert.False(string.IsNullOrWhiteSpace(c.TargetDisplay));
            Assert.False(string.IsNullOrWhiteSpace(c.ActualDisplay));
        });
        Assert.Contains(view.Criteria, c =>
            c.HasDrilldown && c.TargetDisplay != "—" && c.ActualDisplay != "—");
    }

    [Fact]
    public async Task GetPersonalEvaluationAsync_CalculatesDeterministicPeerRanking_OnTiedScores()
    {
        var (context, service) = CreateTestEnvironment();
        var (dept, position, period, manager, staff) = await SeedBaseScenarioAsync(context);
        var now = DateTimeOffset.UtcNow;

        // manager has same Dept & Position in SeedBaseScenarioAsync; add a 3rd peer tied with staff
        var tiedPeer = new Employee
        {
            Id = Guid.NewGuid(),
            EmployeeCode = "NV002",
            FullName = "Lê Văn Đồng Hạng",
            Email = "peer2@progest.local",
            DepartmentId = dept.Id,
            JobPositionId = position.Id,
            ManagerId = manager.Id,
            Status = EmployeeStatus.Active,
            LastSyncAt = now,
            UpdatedAt = now,
        };
        await context.Employees.AddAsync(tiedPeer);

        await context.PerformanceEvaluations.AddRangeAsync(
            new PerformanceEvaluation
            {
                Id = Guid.NewGuid(),
                EmployeeId = manager.Id,
                EvaluationPeriodId = period.Id,
                Status = PerformanceEvaluationStatus.Final,
                SnapshotJson = PublishedSnapshot,
                TotalScore = 95m,
                CalculatedAt = now,
                UpdatedAt = now,
            },
            new PerformanceEvaluation
            {
                Id = Guid.NewGuid(),
                EmployeeId = staff.Id,
                EvaluationPeriodId = period.Id,
                Status = PerformanceEvaluationStatus.Final,
                SnapshotJson = PublishedSnapshot,
                TotalScore = 82m,
                CalculatedAt = now,
                UpdatedAt = now,
            },
            new PerformanceEvaluation
            {
                Id = Guid.NewGuid(),
                EmployeeId = tiedPeer.Id,
                EvaluationPeriodId = period.Id,
                Status = PerformanceEvaluationStatus.Final,
                SnapshotJson = PublishedSnapshot,
                TotalScore = 82m,
                CalculatedAt = now,
                UpdatedAt = now,
            });
        await context.SaveChangesAsync();

        // P5D-06: the rank is shown once the result is published.
        var staffView = await service.GetPersonalEvaluationAsync(period.Id, staff.Id);
        var tiedPeerView = await service.GetPersonalEvaluationAsync(period.Id, tiedPeer.Id);

        Assert.Equal(3, staffView.RankingTotalEmployees);
        Assert.Equal(2, staffView.RankingPosition);
        Assert.Equal(2, tiedPeerView.RankingPosition);
    }

    [Fact]
    public async Task GetPersonalCriteriaLedgerAsync_ReturnsOnlyOwnProgressItems_SortedByDateDesc()
    {
        var (context, service) = CreateTestEnvironment();
        var (_, _, period, manager, staff) = await SeedBaseScenarioAsync(context);
        var kpiHdv = await context.KpiDefinitions.FirstAsync(k => k.Code == "HDV");
        var now = DateTimeOffset.UtcNow;

        // Add another actual progress for staff on an earlier date
        var staffTarget = await context.TargetAssignments.FirstAsync(t => t.EmployeeId == staff.Id && t.KpiDefinitionId == kpiHdv.Id);
        var earlierAp = new ActualProgress
        {
            Id = Guid.NewGuid(),
            TargetAssignmentId = staffTarget.Id,
            Value = 2.5m,
            ProgressDate = new DateOnly(2026, 10, 5),
            Status = ActualProgressStatus.Valid,
            UpdatedAt = now,
        };

        // Add another employee's progress on the same KPI/period (must NOT leak to staff)
        var otherTarget = new TargetAssignment
        {
            Id = Guid.NewGuid(),
            EmployeeId = manager.Id,
            EvaluationPeriodId = period.Id,
            KpiDefinitionId = kpiHdv.Id,
            TargetValue = 10m,
            Version = 1,
            Status = TargetAssignmentStatus.Active,
            CreatedAt = now,
            UpdatedAt = now,
        };
        var otherAp = new ActualProgress
        {
            Id = Guid.NewGuid(),
            TargetAssignmentId = otherTarget.Id,
            Value = 99m,
            ProgressDate = new DateOnly(2026, 10, 20),
            Status = ActualProgressStatus.Valid,
            UpdatedAt = now,
        };
        await context.TargetAssignments.AddAsync(otherTarget);
        await context.ActualProgresses.AddRangeAsync(earlierAp, otherAp);
        await context.SaveChangesAsync();

        var items = await service.GetPersonalCriteriaLedgerAsync(period.Id, kpiHdv.Id, staff.Account!.Id);

        Assert.Equal(2, items.Count);
        Assert.Equal("15/10/2026", items[0].Date);
        Assert.Equal("05/10/2026", items[1].Date);
        Assert.DoesNotContain(items, i => i.KpiContribution == 99m);
    }

    [Theory] // P3D-08: a rating KPI lists the employee's own ratings of the period, not the ledger rows they replace.
    [InlineData("KPI_CSAT", 5, 1)]
    [InlineData("KPI_1STAR_RATE", 0, 1)]
    public async Task GetPersonalCriteriaLedgerAsync_ListsTheRatingsOfARatingKpi(string code, int fiveStars, int oneStar)
    {
        var (context, service) = CreateTestEnvironment();
        var (_, _, period, manager, staff) = await SeedBaseScenarioAsync(context);
        var kpi = await context.KpiDefinitions.FirstAsync(k => k.Code == "HDV");
        (kpi.Code, kpi.AggregationType, kpi.DataSource) = (code, KpiAggregationType.Avg, KpiDataSource.ServiceRating);
        context.ServiceRatings.AddRange(TestRatings.Of(staff.Id, new(2026, 10, 1), 5)
            .Concat(TestRatings.Of(staff.Id, new(2026, 10, 20), 1))
            .Concat(TestRatings.Of(staff.Id, new(2026, 11, 1), 4))
            .Concat(TestRatings.Of(manager.Id, new(2026, 10, 2), 3)));
        await context.SaveChangesAsync();
        var target = await context.TargetAssignments.FirstAsync(t => t.EmployeeId == staff.Id && t.KpiDefinitionId == kpi.Id);

        foreach (var criteriaId in new[] { kpi.Id, target.Id })
        {
            var items = await service.GetPersonalCriteriaLedgerAsync(period.Id, criteriaId, staff.Account!.Id);

            Assert.Equal([("R-20261020-0", "20/10/2026", "1/5", oneStar), ("R-20261001-0", "01/10/2026", "5/5", fiveStars)],
                items.Select(i => (i.TxCode, i.Date, i.Amount, (int)i.KpiContribution)));
        }
    }

    [Fact]
    public async Task GetPersonalCriteriaLedgerAsync_ReturnsTheWorkBehindEachTransaction()
    {
        var (context, service) = CreateTestEnvironment();
        var (_, _, period, manager, staff) = await SeedBaseScenarioAsync(context);
        var kpiHdv = await context.KpiDefinitions.FirstAsync(k => k.Code == "HDV");
        var now = DateTimeOffset.UtcNow;
        var staffTarget = await context.TargetAssignments.FirstAsync(t => t.EmployeeId == staff.Id && t.KpiDefinitionId == kpiHdv.Id);

        Work NewWork(string code) => new()
        {
            Id = Guid.NewGuid(),
            Code = code,
            Title = $"Work {code}",
            AssigneeEmployeeId = staff.Id,
            CreatedBy = manager.Id,
            Status = WorkStatus.Done,
            Priority = WorkPriority.Medium,
            UpdatedAt = now,
        };

        ActualProgress NewProgress() => new()
        {
            Id = Guid.NewGuid(),
            TargetAssignmentId = staffTarget.Id,
            Value = 1m,
            ProgressDate = new DateOnly(2026, 10, 7),
            Status = ActualProgressStatus.Valid,
            UpdatedAt = now,
        };

        var txWork = NewWork("W-TX");
        var txProgress = NewProgress();
        var txResult = new VerifiedWorkResult { Id = Guid.NewGuid(), VerifiedAt = now, UpdatedAt = now, Status = VerifiedResultStatus.Valid };
        var transaction = new WorkTransaction
        {
            Id = Guid.NewGuid(),
            WorkId = txWork.Id,
            TransactionCode = "TX-LINKED",
            Status = WorkTransactionStatus.Matched,
            CreatedAt = now,
            UpdatedAt = now,
        };
        txResult.WorkTransactionId = transaction.Id;

        var manualWork = NewWork("W-MANUAL");
        var manualProgress = NewProgress();
        var submission = new ResultSubmission
        {
            Id = Guid.NewGuid(),
            WorkId = manualWork.Id,
            SubmitterEmployeeId = staff.Id,
            SubmissionNo = 1,
            SubmittedAt = now,
            UpdatedAt = now,
        };
        var verification = new Verification
        {
            Id = Guid.NewGuid(),
            ResultSubmissionId = submission.Id,
            VerifierEmployeeId = manager.Id,
            RoundNo = 1,
            UpdatedAt = now,
        };
        var manualResult = new VerifiedWorkResult
        {
            Id = Guid.NewGuid(),
            VerificationId = verification.Id,
            VerifiedAt = now,
            UpdatedAt = now,
            Status = VerifiedResultStatus.Valid,
        };

        context.Works.AddRange(txWork, manualWork);
        context.WorkTransactions.Add(transaction);
        context.ResultSubmissions.Add(submission);
        context.Verifications.Add(verification);
        context.VerifiedWorkResults.AddRange(txResult, manualResult);
        context.ActualProgresses.AddRange(txProgress, manualProgress);
        context.WorkResultItems.AddRange(
            new WorkResultItem { Id = Guid.NewGuid(), VerifiedWorkResultId = txResult.Id, ActualProgressId = txProgress.Id, EmployeeId = staff.Id, Value = 1m, RawValue = 1m, UpdatedAt = now },
            new WorkResultItem { Id = Guid.NewGuid(), VerifiedWorkResultId = manualResult.Id, ActualProgressId = manualProgress.Id, EmployeeId = staff.Id, Value = 1m, RawValue = 1m, UpdatedAt = now });
        await context.SaveChangesAsync();

        var items = await service.GetPersonalCriteriaLedgerAsync(period.Id, kpiHdv.Id, staff.Account!.Id);

        var linked = Assert.Single(items, i => i.TxCode == "TX-LINKED");
        Assert.Equal(txWork.Id, linked.WorkId);
        Assert.Equal("W-TX", linked.WorkCode);
        Assert.Equal("MATCHED", linked.Status);
        var manual = Assert.Single(items, i => i.WorkCode == "W-MANUAL");
        Assert.Equal(manualWork.Id, manual.WorkId);
        Assert.Equal("Work W-MANUAL", manual.WorkTitle);
        Assert.Equal("VALID", manual.Status);
    }

    [Fact]
    public async Task GetPersonalEvaluationAsync_ThrowsNotFound_WhenPeriodDoesNotExist()
    {
        var (context, service) = CreateTestEnvironment();
        var (_, _, _, _, staff) = await SeedBaseScenarioAsync(context);

        await Assert.ThrowsAsync<NotFoundException>(() =>
            service.GetPersonalEvaluationAsync(Guid.NewGuid(), staff.Account!.Id));
    }

    [Fact]
    public async Task GetPersonalEvaluationAsync_DisplaysResolvedRatioAndBlankTarget_WhenTargetMissingWithBaseline()
    {
        var (context, service) = CreateTestEnvironment();
        var (dept, _, period, _, staff) = await SeedBaseScenarioAsync(context);
        var now = DateTimeOffset.UtcNow;

        var cldvGroup = await context.KpiGroups.FirstAsync(g => g.Code == "CLDV");
        var kpiCsat = await context.KpiDefinitions.FirstAsync(k => k.Code == "CSAT");
        var kpiError = new KpiDefinition
        {
            Id = Guid.NewGuid(),
            KpiGroupId = cldvGroup.Id,
            Code = "TY_LE_LOI",
            Name = "Tỷ lệ lỗi giao dịch",
            Unit = "%",
            AggregationType = KpiAggregationType.Ratio,
            Direction = KpiDirection.LowerBetter,
            MaxAchievementPercent = 100m,
            BaselineValue = 2m,
            Status = KpiStatus.Active,
            UpdatedAt = now,
        };
        await context.KpiDefinitions.AddAsync(kpiError);

        var profile = await context.EvaluationProfiles.FirstAsync();
        var cldvItem = await context.EvaluationProfileItems
            .FirstAsync(i => i.EvaluationProfileId == profile.Id && i.ParentItemId == null && i.Name == "Chat luong dich vu");
        await context.EvaluationProfileItems.AddAsync(new EvaluationProfileItem
        {
            Id = Guid.NewGuid(),
            EvaluationProfileId = profile.Id,
            ParentItemId = cldvItem.Id,
            KpiDefinitionId = kpiError.Id,
            WeightPercent = 50m,
            DisplayOrder = 2,
            UpdatedAt = now,
        });

        var otherPeriod = new EvaluationPeriod
        {
            Id = Guid.NewGuid(),
            Code = "2026-Q4",
            Name = "Quý 4/2026",
            PeriodType = PeriodType.Quarter,
            StartDate = new DateOnly(2026, 10, 1),
            EndDate = new DateOnly(2026, 12, 31),
            Status = PeriodStatus.Open,
            UpdatedAt = now,
        };
        await context.EvaluationPeriods.AddAsync(otherPeriod);

        // Targets exist only in Q4, not in the requested monthly period; progress occurs inside the month.
        var errorTarget = new TargetAssignment
        {
            Id = Guid.NewGuid(),
            EmployeeId = staff.Id,
            DepartmentId = dept.Id,
            EvaluationPeriodId = otherPeriod.Id,
            KpiDefinitionId = kpiError.Id,
            TargetValue = 2m,
            Version = 1,
            Status = TargetAssignmentStatus.Active,
            CreatedAt = now,
            UpdatedAt = now,
        };
        var csatTarget = new TargetAssignment
        {
            Id = Guid.NewGuid(),
            EmployeeId = staff.Id,
            DepartmentId = dept.Id,
            EvaluationPeriodId = otherPeriod.Id,
            KpiDefinitionId = kpiCsat.Id,
            TargetValue = 4.5m,
            Version = 1,
            Status = TargetAssignmentStatus.Active,
            CreatedAt = now,
            UpdatedAt = now,
        };
        await context.TargetAssignments.AddRangeAsync(errorTarget, csatTarget);

        await context.ActualProgresses.AddRangeAsync(
            new ActualProgress
            {
                Id = Guid.NewGuid(),
                TargetAssignmentId = errorTarget.Id,
                Value = 15m,
                Denominator = 300m,
                ProgressDate = new DateOnly(2026, 10, 15),
                Status = ActualProgressStatus.Valid,
                UpdatedAt = now,
            },
            new ActualProgress
            {
                Id = Guid.NewGuid(),
                TargetAssignmentId = csatTarget.Id,
                Value = 4.25m,
                ProgressDate = new DateOnly(2026, 10, 15),
                Status = ActualProgressStatus.Valid,
                UpdatedAt = now,
            });
        await context.SaveChangesAsync();

        var view = await service.GetPersonalEvaluationAsync(period.Id, staff.Account!.Id);

        var errorRow = Assert.Single(view.Criteria, c => c.Id == kpiError.Id);
        Assert.Equal("—", errorRow.TargetDisplay);
        Assert.Equal("5 %", errorRow.ActualDisplay);
        Assert.Equal(40.00m, errorRow.Score); // LOWER_BETTER rule: 2% allowed / 5% actual
        Assert.True(errorRow.HasDrilldown);

        var csatRow = Assert.Single(view.Criteria, c => c.Id == kpiCsat.Id);
        Assert.Equal("—", csatRow.TargetDisplay);
        Assert.Equal("4.25 điểm", csatRow.ActualDisplay);
        Assert.Null(csatRow.Score);
        Assert.Null(csatRow.WeightedScore);
        Assert.True(csatRow.HasDrilldown);
    }

    [Fact]
    public async Task RankingBoard_TeamLevel_BlocksSendingToDirector_AllowsDraft()
    {
        var (context, service) = CreateTestEnvironment(seedDowngradeConfiguration: true);
        var (dept, position, period, manager, staff) = await SeedBaseScenarioAsync(context);
        var now = DateTimeOffset.UtcNow;

        var teamDept = new Department
        {
            Id = Guid.NewGuid(),
            Code = "TEAM-KD-1",
            Name = "Nhóm Kinh doanh 1",
            LevelType = DepartmentLevelType.Team,
            ParentDepartmentId = dept.Id,
            Status = RecordStatus.Active,
            LastSyncAt = now,
            UpdatedAt = now,
        };
        await context.Departments.AddAsync(teamDept);

        staff.DepartmentId = teamDept.Id;
        manager.DepartmentId = teamDept.Id;
        await context.SaveChangesAsync();

        var board = await service.GetRankingBoardAsync(period.Id, teamDept.Id, null, manager.Account!.Id);
        Assert.True(board.IsTeam);
        Assert.False(board.CanSendToDirector);
        Assert.Contains(board.SendBlockers, b => b.Contains("Cấp nhóm chỉ được phép lưu đề xuất"));

        var sendEx = await Assert.ThrowsAsync<BusinessRuleException>(() =>
            service.SendRankingBoardToDirectorAsync(
                new SaveRankingBoardRequestDto(teamDept.Id, period.Id, []),
                manager.Account!.Id));
        Assert.Equal(409, sendEx.StatusCode);
        Assert.Contains("Cấp nhóm (Team Lead) chỉ được phép lưu đề xuất", sendEx.Message);

        var calibEx = await Assert.ThrowsAsync<BusinessRuleException>(() =>
            service.SubmitDepartmentCalibrationAsync(
                new SubmitCalibrationRequestDto(teamDept.Id, period.Id, [], null, false),
                manager.Account!.Id));
        Assert.Equal(409, calibEx.StatusCode);

        var draftBoard = await service.SaveRankingBoardDraftAsync(
            new SaveRankingBoardRequestDto(teamDept.Id, period.Id, []),
            manager.Account!.Id);
        Assert.NotNull(draftBoard);
        Assert.True(draftBoard.IsTeam);
    }

    [Fact]
    public async Task FocusKpiGate_UnmetFocusKpis_CapsToA3AndBlocksA1A2_UntilAllFocusKpisMet()
    {
        var (context, _) = CreateTestEnvironment();
        var (dept, _, period, manager, staff) = await SeedBaseScenarioAsync(context);
        var kpiHdv = await context.KpiDefinitions.FirstAsync(k => k.Code == "HDV");
        var kpiCsat = await context.KpiDefinitions.FirstAsync(k => k.Code == "CSAT");
        period.FocusKpiIds = System.Text.Json.JsonSerializer.Serialize(new[] { kpiHdv.Id, kpiCsat.Id });

        var now = DateTimeOffset.UtcNow;
        var targetCsat = new TargetAssignment
        {
            Id = Guid.NewGuid(),
            EvaluationPeriodId = period.Id,
            EmployeeId = staff.Id,
            KpiDefinitionId = kpiCsat.Id,
            TargetValue = 100m,
            Version = 1,
            Status = TargetAssignmentStatus.Active,
            CreatedAt = now,
            UpdatedAt = now,
        };
        await context.TargetAssignments.AddAsync(targetCsat);

        var apCsat = new ActualProgress
        {
            Id = Guid.NewGuid(),
            TargetAssignmentId = targetCsat.Id,
            ProgressDate = period.EndDate,
            Value = 50m,
            Status = ActualProgressStatus.Valid,
            UpdatedAt = now,
        };
        await context.ActualProgresses.AddAsync(apCsat);

        await context.PerformanceEvaluations.AddAsync(new PerformanceEvaluation
        {
            Id = Guid.NewGuid(),
            EmployeeId = staff.Id,
            EvaluationPeriodId = period.Id,
            Status = PerformanceEvaluationStatus.Calculated,
            TotalScore = 97m,
            CalculatedAt = now,
            UpdatedAt = now,
        });
        await context.SaveChangesAsync();

        var service = CreateServiceAt(context, new DateTimeOffset(2026, 10, 20, 9, 0, 0, TimeSpan.FromHours(7)));

        var board1 = await service.GetRankingBoardAsync(period.Id, dept.Id, null, manager.Id);
        Assert.Equal(2, board1.FocusKpis!.Count);
        var row1 = board1.StaffRows.Single(r => r.EmployeeId == staff.Id);
        Assert.Equal(1, row1.FocusKpisMet);
        Assert.Equal(2, row1.FocusKpisTotal);
        Assert.Equal("A3", row1.MaxAllowedTier);
        Assert.Equal("A3", row1.SystemTier);

        // KPI-CALC 5D (P5A-02): a tier above the cap is refused, even with a reason.
        var overCap = await Assert.ThrowsAsync<BusinessRuleException>(() => service.SaveRankingBoardDraftAsync(
            new SaveRankingBoardRequestDto(dept.Id, period.Id, [new(staff.Id, "A2", "Override A2 with justification")]),
            manager.Id));
        Assert.Equal(ErrorCodes.CalibrationNotAllowed, overCap.ErrorCode);

        // Now meet the second focus KPI as well (2/2)
        apCsat.Value = 100m;
        await context.SaveChangesAsync();

        var board2 = await service.GetRankingBoardAsync(period.Id, dept.Id, null, manager.Id);
        var row2 = board2.StaffRows.Single(r => r.EmployeeId == staff.Id);
        Assert.Equal(2, row2.FocusKpisMet);
        Assert.Equal("A1", row2.MaxAllowedTier);

        var saved = await service.SaveRankingBoardDraftAsync(
            new SaveRankingBoardRequestDto(dept.Id, period.Id, [new(staff.Id, "A1", "Met all focus KPIs")]),
            manager.Id);
        Assert.Equal("A1", saved.StaffRows.Single(r => r.EmployeeId == staff.Id).FinalTier);
    }

    [Fact]
    public async Task BulkCalculate_PublishNumbers_DmExclude_BmPublishAndStaticLockSnapshot_WorkEndToEnd()
    {
        var (context, _) = CreateTestEnvironment();
        var (dept, _, period, manager, staff) = await SeedBaseScenarioAsync(context);
        var branch = new Department { Id = Guid.NewGuid(), Code = "BR-E2E", Name = "Branch", LevelType = DepartmentLevelType.Branch, Status = RecordStatus.Active };
        dept.ParentDepartmentId = branch.Id;
        await context.Departments.AddAsync(branch);

        var dmRole = new Role
        {
            Id = Guid.NewGuid(),
            Code = G54.BLL.Common.Constants.RoleCodes.DeptManager,
            Name = "Department Manager",
            Status = RecordStatus.Active,
            UpdatedAt = DateTimeOffset.UtcNow,
        };
        await context.Roles.AddAsync(dmRole);
        await context.UserRoles.AddAsync(new UserRole
        {
            Id = Guid.NewGuid(),
            AccountId = manager.Account!.Id,
            RoleId = dmRole.Id,
            UpdatedAt = DateTimeOffset.UtcNow,
        });

        var staff2 = new Employee
        {
            Id = Guid.NewGuid(),
            EmployeeCode = "STAFF-PIP",
            FullName = "PIP Staff",
            Email = "pip@bank.test",
            DepartmentId = dept.Id,
            JobPositionId = staff.JobPositionId,
            ManagerId = manager.Id,
            Status = EmployeeStatus.Active,
            IsOnPip = true,
            LastSyncAt = DateTimeOffset.UtcNow,
            UpdatedAt = DateTimeOffset.UtcNow,
        };
        await context.Employees.AddAsync(staff2);

        // Seed Disputed evaluation for staff2 and Draft for staff
        await context.PerformanceEvaluations.AddRangeAsync(
            new PerformanceEvaluation
            {
                Id = Guid.NewGuid(),
                EmployeeId = staff.Id,
                EvaluationPeriodId = period.Id,
                EvaluationProfileId = (await context.EvaluationProfiles.FirstAsync()).Id,
                Status = PerformanceEvaluationStatus.Draft,
                TotalScore = 88m,
                UpdatedAt = DateTimeOffset.UtcNow,
            },
            new PerformanceEvaluation
            {
                Id = Guid.NewGuid(),
                EmployeeId = staff2.Id,
                EvaluationPeriodId = period.Id,
                EvaluationProfileId = (await context.EvaluationProfiles.FirstAsync()).Id,
                Status = PerformanceEvaluationStatus.Disputed,
                PreDisputeStatus = PerformanceEvaluationStatus.Calculated,
                DisputedAt = DateTimeOffset.UtcNow,
                TotalScore = 70m,
                UpdatedAt = DateTimeOffset.UtcNow,
            });
        await context.SaveChangesAsync();

        await CompleteBaseScenarioAsync(context, period, manager, staff, staff2);

        // Actuals were entered before the simulated calculation time, so the stale guard sees fresh results.
        var simulatedNow = new DateTimeOffset(2026, 10, 15, 10, 0, 0, TimeSpan.FromHours(7));
        foreach (var actual in await context.ActualProgresses.ToListAsync())
        {
            actual.UpdatedAt = simulatedNow.AddHours(-1);
        }

        await context.SaveChangesAsync();

        var customParams = new G54.BLL.Common.SystemParametersOptions { RankingLockDay = 15, AppealWindowDays = 6 };
        var service = CreateServiceAt(context, new DateTimeOffset(2026, 10, 15, 10, 0, 0, TimeSpan.FromHours(7)), customParams: customParams);

        // 1. Bulk calculate moves Draft -> Calculated while skipping Disputed
        var bulk = await service.BulkCalculateDepartmentAsync(new BulkCalculateRankingBoardRequestDto(dept.Id, period.Id), manager.Id);
        Assert.Equal(1, bulk.SkippedDisputedCount);
        var staffEval = await context.PerformanceEvaluations.SingleAsync(pe => pe.EmployeeId == staff.Id);
        var pipEval = await context.PerformanceEvaluations.SingleAsync(pe => pe.EmployeeId == staff2.Id);
        Assert.Equal(PerformanceEvaluationStatus.Calculated, staffEval.Status);
        Assert.Equal(PerformanceEvaluationStatus.Disputed, pipEval.Status);

        // 2. Publish numbers stamps NumbersPublishedAt and sets custom AppealWindowDays = 6
        var pubNums = await service.PublishDepartmentNumbersAsync(new PublishDepartmentNumbersRequestDto(dept.Id, period.Id), manager.Id);
        Assert.Equal(6, pubNums.AppealWindowDays);
        var personal = await service.GetPersonalEvaluationAsync(period.Id, staff.Id);
        Assert.Equal(6, personal.AppealWindowDays);
        Assert.True(personal.CanAppeal);

        // Release staff2 dispute so DM can send subordinate proposals (excluding DM)
        pipEval.Status = PerformanceEvaluationStatus.Calculated;
        pipEval.PreDisputeStatus = null;
        pipEval.DisputedAt = null;
        await context.SaveChangesAsync();

        // Abnormal (TC-A03): changing tier without adjustment reason is rejected with 409 Conflict
        await Assert.ThrowsAsync<BusinessRuleException>(() => service.SendRankingBoardToDirectorAsync(
            new SaveRankingBoardRequestDto(dept.Id, period.Id, [new(staff.Id, "A1", null), new(staff2.Id, "B", null)]),
            manager.Id));

        var sendRes = await service.SendRankingBoardToDirectorAsync(
            new SaveRankingBoardRequestDto(
                dept.Id,
                period.Id,
                [new(staff.Id, "A1", "Đạt xuất sắc"), new(staff2.Id, "B", "Điều chỉnh theo thực tế PIP")],
                "Phòng có nhân sự đạt xuất sắc vượt kế hoạch kỳ."),
            manager.Id);
        Assert.Equal("SUBMITTED", sendRes.Status);
        Assert.Equal(PerformanceEvaluationStatus.Submitted, (await context.PerformanceEvaluations.SingleAsync(pe => pe.EmployeeId == staff.Id)).Status);
        Assert.NotEqual(PerformanceEvaluationStatus.Submitted, (await context.PerformanceEvaluations.SingleAsync(pe => pe.EmployeeId == manager.Id)).Status);

        // 3. BM ranks DM at its system tier, approves the department (P5D-06) and publishes (Final, period not Locked yet)
        var dmTier = (await service.GetDepartmentCalibrationAsync(period.Id, dept.Id, null, manager.Id))
            .RankedRoster.Single(r => r.EmployeeId == manager.Id).ProposedTier!;
        await service.SaveBranchCalibrationAdjustmentsAsync(
            new SubmitCalibrationRequestDto(dept.Id, period.Id, [new(manager.Id, dmTier, "Good dept")], IsDraft: false),
            manager.Id);
        await service.ApproveDepartmentCalibrationAsync(dept.Id, new ApproveDepartmentRankingRequestDto(period.Id, "Approve"), manager.Id);

        var pubPeriod = await service.PublishPeriodResultsAsync(new PublishPeriodRequestDto(period.Id, "Publish all"), manager.Id);
        Assert.NotEqual("LOCKED", pubPeriod.PeriodStatus);
        Assert.Equal(PerformanceEvaluationStatus.Final, (await context.PerformanceEvaluations.SingleAsync(pe => pe.EmployeeId == staff.Id)).Status);

        // KPI-CALC 5D (P5A-06): a published result is frozen; the branch manager can no longer re-edit it.
        var republish = await Assert.ThrowsAsync<ConflictException>(() => service.SaveBranchCalibrationAdjustmentsAsync(
            new SubmitCalibrationRequestDto(dept.Id, period.Id, [new(staff.Id, "A2", "BM adjusted post-publish")], IsDraft: false),
            manager.Id));
        Assert.Equal(ErrorCodes.PerformanceEvaluationInvalidState, republish.ErrorCode);
        Assert.Equal("A1", (await context.PerformanceEvaluations.SingleAsync(pe => pe.EmployeeId == staff.Id)).FinalTier);

        // 4. The system lock (P5Z-01) freezes SnapshotJson and PeriodStatus.Locked
        Assert.Equal([period.Id], await LockDueAsync(context));

        var lockedPersonal = await service.GetPersonalEvaluationAsync(period.Id, staff.Id);
        Assert.True(lockedPersonal.IsStaticSnapshot);
        Assert.Equal("A1", lockedPersonal.Tier);
        Assert.False(lockedPersonal.CanAppeal);
    }

    [Fact]
    public async Task PublishNumbers_Again_KeepsTheAppealWindowOfUnchangedResults()
    {
        var (context, _) = CreateTestEnvironment();
        var (dept, position, period, manager, staff) = await SeedBaseScenarioAsync(context);
        var profile = context.EvaluationProfiles.Single(ep => ep.JobPositionId == position.Id);
        var firstDay = new DateTimeOffset(2026, 10, 5, 10, 0, 0, TimeSpan.FromHours(7));
        var unchanged = await AddScoredEvaluationAsync(context, manager, period, profile, 80m, PerformanceEvaluationStatus.Calculated);
        var recalculated = await AddScoredEvaluationAsync(context, staff, period, profile, 90m, PerformanceEvaluationStatus.Calculated);
        unchanged.CalculatedAt = recalculated.CalculatedAt = firstDay.AddHours(-1);
        await context.SaveChangesAsync();
        var request = new PublishDepartmentNumbersRequestDto(dept.Id, period.Id);

        var first = await CreateServiceAt(context, firstDay).PublishDepartmentNumbersAsync(request, manager.Id);
        Assert.Equal(2, first.PublishedCount);
        Assert.Equal(firstDay, unchanged.NumbersPublishedAt);

        recalculated.CalculatedAt = firstDay.AddDays(2);
        await context.SaveChangesAsync();
        var notifier = new RecordingNotifier();
        var second = await CreateServiceAt(context, firstDay.AddDays(4), notifier).PublishDepartmentNumbersAsync(request, manager.Id);
        Assert.Equal(1, second.PublishedCount);
        Assert.Equal(firstDay, unchanged.NumbersPublishedAt);
        Assert.Equal(firstDay.AddDays(4), recalculated.NumbersPublishedAt);
        Assert.Single(notifier.Drafts);

        notifier.Drafts.Clear();
        var third = await CreateServiceAt(context, firstDay.AddDays(5), notifier).PublishDepartmentNumbersAsync(request, manager.Id);
        Assert.Equal(0, third.PublishedCount);
        Assert.Equal(firstDay, unchanged.NumbersPublishedAt);
        Assert.Equal(firstDay.AddDays(4), recalculated.NumbersPublishedAt);
        Assert.Empty(notifier.Drafts);
    }

    [Fact]
    public async Task PublishAndCloseGuards_EnforceAllFinalBeforeLock_AndSeparateStaffVsDmWithFlexibleCeiling()
    {
        var (context, service) = CreateTestEnvironment();
        var (dept, position, period, manager, staff) = await SeedBaseScenarioAsync(context);
        var branch = await AttachBranchAsync(context, dept);
        var profile = context.EvaluationProfiles.Single(ep => ep.JobPositionId == position.Id);

        // Give manager DEPT_MANAGER role so branch overview separates staff vs DM
        var dmRole = new Role
        {
            Id = Guid.NewGuid(),
            Code = G54.BLL.Common.Constants.RoleCodes.DeptManager,
            Name = "Department Manager",
            Status = RecordStatus.Active,
            UpdatedAt = DateTimeOffset.UtcNow,
        };
        await context.Roles.AddAsync(dmRole);
        await context.UserRoles.AddAsync(new UserRole
        {
            Id = Guid.NewGuid(),
            AccountId = manager.Account!.Id,
            RoleId = dmRole.Id,
            UpdatedAt = DateTimeOffset.UtcNow,
        });

        // Add 4 more subordinate staff (5 staff + 1 DM)
        var extraStaff = new List<Employee>();
        for (var i = 2; i <= 5; i++)
        {
            var emp = new Employee
            {
                Id = Guid.NewGuid(),
                EmployeeCode = $"NV00{i}",
                FullName = $"Nhân viên {i}",
                Email = $"staff{i}@progest.local",
                DepartmentId = dept.Id,
                JobPositionId = position.Id,
                ManagerId = manager.Id,
                Status = EmployeeStatus.Active,
                LastSyncAt = DateTimeOffset.UtcNow,
                UpdatedAt = DateTimeOffset.UtcNow,
            };
            extraStaff.Add(emp);
        }
        await context.Employees.AddRangeAsync(extraStaff);
        await context.SaveChangesAsync();

        // Seed 5 staff evaluations as Submitted (1 A1, 2 A2, 1 B, 1 C) and 1 DM evaluation unranked (Calculated, no tier)
        await AddScoredEvaluationAsync(context, staff, period, profile, 95m, PerformanceEvaluationStatus.Submitted);
        var staffEval = await context.PerformanceEvaluations.SingleAsync(pe => pe.EmployeeId == staff.Id);
        staffEval.FinalTier = "A1";

        await AddScoredEvaluationAsync(context, extraStaff[0], period, profile, 90m, PerformanceEvaluationStatus.Submitted);
        await AddScoredEvaluationAsync(context, extraStaff[1], period, profile, 89m, PerformanceEvaluationStatus.Submitted);
        await AddScoredEvaluationAsync(context, extraStaff[2], period, profile, 78m, PerformanceEvaluationStatus.Submitted);
        await AddScoredEvaluationAsync(context, extraStaff[3], period, profile, 65m, PerformanceEvaluationStatus.Submitted);
        await AddScoredEvaluationAsync(context, manager, period, profile, 88m, PerformanceEvaluationStatus.Calculated);
        await context.SaveChangesAsync();

        // A second DM whose position has no profile is never evaluated: they cannot be ranked, so they are not counted below.
        var unscoredPosition = new JobPosition
        {
            Id = Guid.NewGuid(),
            Code = "DM-UNSCORED",
            Title = "Trưởng phòng không chấm điểm",
            Status = RecordStatus.Active,
            LastSyncAt = DateTimeOffset.UtcNow,
            UpdatedAt = DateTimeOffset.UtcNow,
        };
        var unscoredDm = new Employee
        {
            Id = Guid.NewGuid(),
            EmployeeCode = "NV099",
            FullName = "Trưởng phòng không chấm điểm",
            Email = "dm99@progest.local",
            DepartmentId = dept.Id,
            JobPositionId = unscoredPosition.Id,
            Status = EmployeeStatus.Active,
            LastSyncAt = DateTimeOffset.UtcNow,
            UpdatedAt = DateTimeOffset.UtcNow,
        };
        var unscoredAccount = new Account
        {
            Id = Guid.NewGuid(),
            EmployeeId = unscoredDm.Id,
            Username = "dm99",
            PasswordHash = "hash",
            LastSyncAt = DateTimeOffset.UtcNow,
            UpdatedAt = DateTimeOffset.UtcNow,
        };
        context.AddRange(unscoredPosition, unscoredDm, unscoredAccount, new UserRole
        {
            Id = Guid.NewGuid(),
            AccountId = unscoredAccount.Id,
            RoleId = dmRole.Id,
            UpdatedAt = DateTimeOffset.UtcNow,
        });
        await context.SaveChangesAsync();

        // 1. Before DM is ranked: Publish is blocked, Close is blocked
        var overviewBeforeDm = await service.GetBranchApprovalOverviewAsync(period.Id, manager.Id);
        Assert.Equal(5, overviewBeforeDm.TotalStaffEmployees);
        Assert.Equal(1, overviewBeforeDm.TotalDmEmployees);
        Assert.Equal(0, overviewBeforeDm.RankedDmCount);
        Assert.False(overviewBeforeDm.CanPublish);
        Assert.False(overviewBeforeDm.CanClosePeriod);
        Assert.NotEmpty(overviewBeforeDm.PublishBlockers!);
        // KPI-CALC 5D (P5Z-01): only the system locks a period, so there is never anything to close by hand.
        Assert.Empty(overviewBeforeDm.CloseBlockers!);
        Assert.Contains(overviewBeforeDm.Blockers!, b => b.EmployeeId == manager.Id && b.Code == "NOT_SUBMITTED");

        await Assert.ThrowsAsync<ConflictException>(() =>
            service.PublishPeriodResultsAsync(new PublishPeriodRequestDto(period.Id), manager.Id));

        // Department approval is also blocked until BM ranks & saves the department's DM
        await Assert.ThrowsAsync<ConflictException>(() =>
            service.ApproveDepartmentCalibrationAsync(dept.Id, new ApproveDepartmentRankingRequestDto(period.Id, "Approve"), manager.Id));

        // 2. Rank the DM one step from the system tier A3 (P5A-02), approve the department (P5D-06), then publish.
        await service.SaveBranchCalibrationAdjustmentsAsync(
            new SubmitCalibrationRequestDto(dept.Id, period.Id, [new(manager.Id, "A2", "Đạt xuất sắc")], IsDraft: false),
            manager.Id);
        await service.ApproveDepartmentCalibrationAsync(dept.Id, new ApproveDepartmentRankingRequestDto(period.Id, "Approve"), manager.Id);

        var overviewAfterApproval = await service.GetBranchApprovalOverviewAsync(period.Id, manager.Id);
        Assert.Equal(1, overviewAfterApproval.RankedDmCount);
        Assert.DoesNotContain(overviewAfterApproval.PublishBlockers!, b => b.Contains("Trưởng phòng (DM)"));
        // More tier A staff than the branch ceiling is a warning only (decision of 23/12/2026).
        Assert.True(overviewAfterApproval.TotalTierACount > 1);
        Assert.False(overviewAfterApproval.IsBranchCapCompliant);
        Assert.Contains("vượt trần", Assert.Single(overviewAfterApproval.PublishWarnings!));
        Assert.True(overviewAfterApproval.CanPublish);

        var pub = await service.PublishPeriodResultsAsync(new PublishPeriodRequestDto(period.Id, "Publish final"), manager.Id);
        Assert.Equal(6, pub.TotalPublishedEvaluations);

        // 3. After Publish every evaluation is published; the period still waits for the automatic lock.
        var overviewAfterPublish = await service.GetBranchApprovalOverviewAsync(period.Id, manager.Id);
        Assert.True(overviewAfterPublish.IsPublished);
        Assert.False(overviewAfterPublish.CanClosePeriod);
        Assert.Empty(overviewAfterPublish.CloseBlockers!);
        Assert.NotNull(overviewAfterPublish.AutoLockAt);
    }

    [Fact]
    public async Task PeriodRankingRatioConfig_CalculatesRealtimeDistribution_AndEnforcesDeviationReasonWhenExceedingTolerance()
    {
        var (context, _) = CreateTestEnvironment();
        var (dept, position, period, manager, staff) = await SeedBaseScenarioAsync(context);
        var branch = await AttachBranchAsync(context, dept);
        var profile = context.EvaluationProfiles.Single(ep => ep.JobPositionId == position.Id);

        // Give manager DEPT_MANAGER role so realtime distribution excludes DM and covers staff only
        var dmRole = new Role
        {
            Id = Guid.NewGuid(),
            Code = G54.BLL.Common.Constants.RoleCodes.DeptManager,
            Name = "Department Manager",
            Status = RecordStatus.Active,
            UpdatedAt = DateTimeOffset.UtcNow,
        };
        await context.Roles.AddAsync(dmRole);
        await context.UserRoles.AddAsync(new UserRole
        {
            Id = Guid.NewGuid(),
            AccountId = manager.Account!.Id,
            RoleId = dmRole.Id,
            UpdatedAt = DateTimeOffset.UtcNow,
        });

        var peer = new Employee
        {
            Id = Guid.NewGuid(),
            EmployeeCode = "NV-RATIO-2",
            FullName = "Nhân viên Ratio 2",
            Email = "ratio2@progest.local",
            DepartmentId = dept.Id,
            JobPositionId = position.Id,
            ManagerId = manager.Id,
            Status = EmployeeStatus.Active,
            LastSyncAt = DateTimeOffset.UtcNow,
            UpdatedAt = DateTimeOffset.UtcNow,
        };
        await context.Employees.AddAsync(peer);
        await AddScoredEvaluationAsync(context, manager, period, profile, 90m, PerformanceEvaluationStatus.Calculated);
        await AddScoredEvaluationAsync(context, staff, period, profile, 95m, PerformanceEvaluationStatus.Calculated);
        await AddScoredEvaluationAsync(context, peer, period, profile, 75m, PerformanceEvaluationStatus.Calculated);
        await context.SaveChangesAsync();

        var customParams = new G54.BLL.Common.SystemParametersOptions
        {
            RankingLockDay = 20,
            RankingRatioTolerancePercent = 7m,
            MinReasonLength = 10,
        };
        var service = CreateServiceAt(context, new DateTimeOffset(2026, 10, 21, 9, 0, 0, TimeSpan.FromHours(7)), customParams: customParams);

        // 1. Default tolerance reads from SystemParametersOptions.RankingRatioTolerancePercent = 7
        var initialCfg = await service.GetPeriodRankingRatioConfigAsync(period.Id, manager.Id);
        Assert.Equal(7m, initialCfg.DeviationTolerancePercent);
        Assert.Null(initialCfg.PublishedAt);
        Assert.Equal(2, initialCfg.RealtimeStaffCount);

        // 2. BM saves branch-wide ratio config: 10% A1, 20% A2, 20% A3, 40% B, 10% C, +/- 5% tolerance
        var savedCfg = await service.UpdatePeriodRankingRatioConfigAsync(
            new UpdatePeriodRankingRatioConfigRequestDto(period.Id, 10m, 20m, 20m, 40m, 10m, 5m),
            manager.Id);
        Assert.NotNull(savedCfg.PublishedAt);
        Assert.Equal(10m, savedCfg.ConfiguredRatios.A1Percent);

        // 3. Department has 2 staff -> ranking both (or 1/2 = 50% A1 > 10%+5%=15%) triggers exceeded ratio guard
        var board = await service.GetRankingBoardAsync(period.Id, dept.Id, null, manager.Id);
        Assert.NotNull(board.TargetRatios);
        Assert.Contains("A1", board.ExceededRatioTiers!);

        // Abnormal: Submitting without DepartmentDeviationReason throws 409
        await Assert.ThrowsAsync<BusinessRuleException>(() => service.SendRankingBoardToDirectorAsync(
            new SaveRankingBoardRequestDto(dept.Id, period.Id, [new(staff.Id, "A1", null), new(peer.Id, "B", null)]),
            manager.Id));

        // Normal: Submitting with valid DepartmentDeviationReason succeeds and surfaces on BM Approval Board
        var sent = await service.SendRankingBoardToDirectorAsync(
            new SaveRankingBoardRequestDto(
                dept.Id,
                period.Id,
                [new(staff.Id, "A1", null), new(peer.Id, "B", null)],
                DepartmentDeviationReason: "Phòng vượt chỉ tiêu huy động vốn kỳ này nên 50% nhân sự đạt A1."),
            manager.Id);
        Assert.Equal("SUBMITTED", sent.Status);

        var bmOverview = await service.GetBranchApprovalOverviewAsync(period.Id, manager.Id);
        var deptSummary = bmOverview.Departments.Single(d => d.DepartmentId == dept.Id);
        Assert.Contains("A1", deptSummary.ExceededRatioTiers!);
        Assert.Contains("huy động vốn", deptSummary.DepartmentDeviationReason!);
    }
}
