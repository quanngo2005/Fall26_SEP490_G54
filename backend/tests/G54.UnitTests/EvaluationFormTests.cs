using ClosedXML.Excel;
using G54.BLL.Common.Constants;
using G54.BLL.Common.Exceptions;
using G54.BLL.Dtos.Permission;
using G54.BLL.Services;
using G54.DAL;
using G54.DAL.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace G54.UnitTests;

/// <summary>
/// The evaluation form (SCR-EVL-01-D1) and the roster of the evaluation list: the fields the form adds to the
/// calculation, the edit gate, the previous-period comparison and the department subtree the roster covers.
/// Branch -> Sales dept (manager) -> Team 1 (staff 1, staff 2) and Team 2 (staff 3); Support dept (staff 4) is a sibling.
/// </summary>
public sealed class EvaluationFormTests
{
    private sealed record Scenario(
        Department Sales,
        Department Team1,
        Department Team2,
        Department SupportDept,
        EvaluationPeriod Period,
        EvaluationProfile Profile,
        KpiGroup KpiGroup,
        KpiDefinition Kpi,
        Employee Manager,
        Employee Staff1,
        Employee Staff2,
        Employee Staff3,
        Employee SupportStaff);

    private static AppDbContext CreateContext()
    {
        var context = new AppDbContext(new DbContextOptionsBuilder<AppDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
        DowngradeTestData.Seed(context);
        return context;
    }

    private static EvaluationService CreateService(AppDbContext context, string readScope, string? submitScope)
    {
        var grants = new List<UserPermissionDto> { new("evaluation", "read", readScope, "EVALUATION_READ") };
        if (submitScope is not null)
        {
            grants.Add(new("evaluation", "submit", submitScope, "EVALUATION_SUBMIT"));
        }

        return new EvaluationService(
            context,
            NullLogger<EvaluationService>.Instance,
            new FakePermissionService(null, grants.ToArray()),
            new PerformanceScoreCalculator(context, new PerformanceScoreFormula()),
            new RecordingNotifier());
    }

    private static async Task<Scenario> SeedAsync(AppDbContext context)
    {
        var now = DateTimeOffset.UtcNow;

        Department Dept(string code, DepartmentLevelType level, Guid? parentId) => new()
        {
            Id = Guid.NewGuid(),
            Code = code,
            Name = $"Unit {code}",
            LevelType = level,
            ParentDepartmentId = parentId,
            Status = RecordStatus.Active,
            LastSyncAt = now,
            UpdatedAt = now,
        };

        var branch = Dept("BR", DepartmentLevelType.Branch, null);
        var sales = Dept("SALES", DepartmentLevelType.Department, branch.Id);
        var support = Dept("SUPPORT", DepartmentLevelType.Department, branch.Id);
        var team1 = Dept("T1", DepartmentLevelType.Team, sales.Id);
        var team2 = Dept("T2", DepartmentLevelType.Team, sales.Id);
        context.Departments.AddRange(branch, sales, support, team1, team2);

        var position = new JobPosition
        {
            Id = Guid.NewGuid(),
            Code = "P-FORM",
            Title = "Specialist",
            Status = RecordStatus.Active,
            LastSyncAt = now,
            UpdatedAt = now,
        };
        context.JobPositions.Add(position);

        var group = new KpiGroup { Id = Guid.NewGuid(), Code = "KD", Name = "Business", Status = KpiStatus.Active, UpdatedAt = now };
        var kpi = new KpiDefinition
        {
            Id = Guid.NewGuid(),
            KpiGroupId = group.Id,
            Code = "HDV",
            Name = "Deposits",
            Unit = "bn",
            AggregationType = KpiAggregationType.Sum,
            Direction = KpiDirection.HigherBetter,
            Status = KpiStatus.Active,
            UpdatedAt = now,
        };
        var profile = new EvaluationProfile
        {
            Id = Guid.NewGuid(),
            JobPositionId = position.Id,
            Code = "EP-FORM",
            Name = "Form profile",
            Version = 1,
            EffectiveFrom = new DateOnly(2026, 1, 1),
            Status = EvaluationProfileStatus.Active,
            ApprovedAt = new DateTimeOffset(2025, 12, 20, 2, 0, 0, TimeSpan.Zero),
            UpdatedAt = now,
        };
        context.KpiGroups.Add(group);
        context.KpiDefinitions.Add(kpi);
        context.EvaluationProfiles.Add(profile);
        var rootItem = new EvaluationProfileItem
        {
            Id = Guid.NewGuid(),
            EvaluationProfileId = profile.Id,
            Name = "Business",
            WeightPercent = 100m,
            DisplayOrder = 1,
            UpdatedAt = now,
        };
        context.EvaluationProfileItems.AddRange(
            rootItem,
            new EvaluationProfileItem
            {
                Id = Guid.NewGuid(),
                EvaluationProfileId = profile.Id,
                ParentItemId = rootItem.Id,
                KpiDefinitionId = kpi.Id,
                WeightPercent = 100m,
                DisplayOrder = 1,
                UpdatedAt = now,
            });

        EvaluationPeriod Period(string code, DateOnly start, DateOnly end, PeriodStatus status) => new()
        {
            Id = Guid.NewGuid(),
            Code = code,
            Name = code,
            PeriodType = PeriodType.Month,
            StartDate = start,
            EndDate = end,
            Status = status,
            UpdatedAt = now,
        };

        var period = Period("2026-10", new DateOnly(2026, 10, 1), new DateOnly(2026, 10, 31), PeriodStatus.Open);
        context.EvaluationPeriods.AddRange(period, Period("2026-09", new DateOnly(2026, 9, 1), new DateOnly(2026, 9, 30), PeriodStatus.Closed));

        Employee Emp(string code, Department dept) => new()
        {
            Id = Guid.NewGuid(),
            EmployeeCode = code,
            FullName = $"Employee {code}",
            Email = $"{code.ToLowerInvariant()}@bpms.com",
            DepartmentId = dept.Id,
            JobPositionId = position.Id,
            Status = EmployeeStatus.Active,
            LastSyncAt = now,
            UpdatedAt = now,
        };

        var manager = Emp("MGR", sales);
        var staff1 = Emp("S1", team1);
        var staff2 = Emp("S2", team1);
        var staff3 = Emp("S3", team2);
        var supportStaff = Emp("S4", support);
        context.Employees.AddRange(manager, staff1, staff2, staff3, supportStaff);
        foreach (var employee in new[] { manager, staff1, staff2, staff3, supportStaff })
        {
            context.Accounts.Add(new Account
            {
                Id = employee.Id,
                EmployeeId = employee.Id,
                Username = employee.Email,
                PasswordHash = "hash",
                LastSyncAt = now,
                UpdatedAt = now,
            });
        }

        await context.SaveChangesAsync();
        return new Scenario(sales, team1, team2, support, period, profile, group, kpi, manager, staff1, staff2, staff3, supportStaff);
    }

    private static async Task<PerformanceEvaluation> AddEvaluationAsync(
        AppDbContext context,
        Scenario s,
        Employee employee,
        EvaluationPeriod period,
        decimal? score,
        PerformanceEvaluationStatus status = PerformanceEvaluationStatus.Calculated)
    {
        var evaluation = new PerformanceEvaluation
        {
            Id = Guid.NewGuid(),
            EmployeeId = employee.Id,
            EvaluationPeriodId = period.Id,
            EvaluationProfileId = s.Profile.Id,
            TotalScore = score,
            Status = status,
            CalculatedAt = DateTimeOffset.UtcNow,
            UpdatedAt = DateTimeOffset.UtcNow,
        };
        context.PerformanceEvaluations.Add(evaluation);
        await context.SaveChangesAsync();
        return evaluation;
    }

    private static async Task AssignTargetAsync(AppDbContext context, Scenario s, Employee employee, decimal target)
    {
        context.TargetAssignments.Add(new TargetAssignment
        {
            Id = Guid.NewGuid(),
            EmployeeId = employee.Id,
            EvaluationPeriodId = s.Period.Id,
            KpiDefinitionId = s.Kpi.Id,
            TargetValue = target,
            Version = 1,
            Status = TargetAssignmentStatus.Active,
            CreatedAt = DateTimeOffset.UtcNow,
            UpdatedAt = DateTimeOffset.UtcNow,
        });
        await context.SaveChangesAsync();
    }

    // ----- the roster covers the department subtree ------------------------------------------------

    [Fact]
    public async Task Roster_DeptManager_CoversTheOwnDepartmentAndEveryDepartmentBeneathIt()
    {
        using var context = CreateContext();
        var s = await SeedAsync(context);
        var service = CreateService(context, PermissionScopes.Dept, PermissionScopes.Dept);

        var roster = await service.GetDepartmentEmployeesForEvaluationAsync(s.Period.Id, null, s.Manager.Id);

        Assert.Equal(
            new[] { s.Manager.Id, s.Staff1.Id, s.Staff2.Id, s.Staff3.Id }.Order(),
            roster.Select(r => r.EmployeeId).Order());
        Assert.DoesNotContain(roster, r => r.EmployeeId == s.SupportStaff.Id);
    }

    [Fact]
    public async Task Roster_LeavesOutInactiveEmployees()
    {
        using var context = CreateContext();
        var s = await SeedAsync(context);
        s.Staff2.Status = EmployeeStatus.Inactive;
        await context.SaveChangesAsync();
        var service = CreateService(context, PermissionScopes.Dept, PermissionScopes.Dept);

        var roster = await service.GetDepartmentEmployeesForEvaluationAsync(s.Period.Id, null, s.Manager.Id);

        Assert.DoesNotContain(roster, r => r.EmployeeId == s.Staff2.Id);
        Assert.Contains(roster, r => r.EmployeeId == s.Staff1.Id);
    }

    [Fact]
    public async Task Roster_BranchScope_RequestedForASubDepartment_StaysInsideThatSubtree()
    {
        using var context = CreateContext();
        var s = await SeedAsync(context);
        var service = CreateService(context, PermissionScopes.Branch, PermissionScopes.Branch);

        var roster = await service.GetDepartmentEmployeesForEvaluationAsync(s.Period.Id, s.Team1.Id, s.Manager.Id);

        Assert.Equal(new[] { s.Staff1.Id, s.Staff2.Id }.Order(), roster.Select(r => r.EmployeeId).Order());
    }

    [Fact]
    public async Task Roster_CanEvaluate_FollowsTheRowOwnDepartmentAndExcludesTheCaller()
    {
        using var context = CreateContext();
        var s = await SeedAsync(context);
        var service = CreateService(context, PermissionScopes.Dept, PermissionScopes.Dept);

        var roster = await service.GetDepartmentEmployeesForEvaluationAsync(s.Period.Id, null, s.Manager.Id);

        Assert.False(roster.Single(r => r.EmployeeId == s.Manager.Id).CanEvaluate);
        Assert.All(
            roster.Where(r => r.EmployeeId != s.Manager.Id),
            row => Assert.True(row.CanEvaluate, $"{row.EmployeeCode} lies beneath the caller's department"));
    }

    [Fact]
    public async Task Roster_CallerWithoutSubmitPermission_CanEvaluateNobody()
    {
        using var context = CreateContext();
        var s = await SeedAsync(context);
        var service = CreateService(context, PermissionScopes.Dept, submitScope: null);

        var roster = await service.GetDepartmentEmployeesForEvaluationAsync(s.Period.Id, null, s.Manager.Id);

        Assert.NotEmpty(roster);
        Assert.All(roster, row => Assert.False(row.CanEvaluate));
    }

    [Fact]
    public async Task Roster_ClosedPeriod_CanEvaluateNobody()
    {
        using var context = CreateContext();
        var s = await SeedAsync(context);
        s.Period.Status = PeriodStatus.Closed;
        await context.SaveChangesAsync();
        var service = CreateService(context, PermissionScopes.Dept, PermissionScopes.Dept);

        var roster = await service.GetDepartmentEmployeesForEvaluationAsync(s.Period.Id, null, s.Manager.Id);

        Assert.All(roster, row => Assert.False(row.CanEvaluate));
    }

    // ----- the edit gate ----------------------------------------------------------------------------

    [Fact]
    public async Task Form_CanEdit_ManagerWithSubmitScopeOverTheEmployeeDepartment()
    {
        using var context = CreateContext();
        var s = await SeedAsync(context);
        var service = CreateService(context, PermissionScopes.Dept, PermissionScopes.Dept);

        var form = await service.GetEvaluationFormAsync(s.Staff1.Id, s.Period.Id, s.Manager.Id);

        Assert.True(form.CanEdit);
    }

    [Fact]
    public async Task Form_CanEdit_IsFalseForAReaderWithoutSubmitPermission()
    {
        using var context = CreateContext();
        var s = await SeedAsync(context);
        var service = CreateService(context, PermissionScopes.All, submitScope: null);

        var form = await service.GetEvaluationFormAsync(s.Staff1.Id, s.Period.Id, s.Manager.Id);

        Assert.False(form.CanEdit);
    }

    [Fact]
    public async Task Form_CanEdit_IsFalseWhenTheReaderIsTheEvaluatedEmployee()
    {
        using var context = CreateContext();
        var s = await SeedAsync(context);
        var service = CreateService(context, PermissionScopes.Dept, PermissionScopes.Dept);

        var form = await service.GetEvaluationFormAsync(s.Manager.Id, s.Period.Id, s.Manager.Id);

        Assert.False(form.CanEdit);
    }

    [Fact]
    public async Task Form_CanEdit_IsFalseOnceTheEvaluationIsInReview()
    {
        using var context = CreateContext();
        var s = await SeedAsync(context);
        await AddEvaluationAsync(context, s, s.Staff1, s.Period, 80m, PerformanceEvaluationStatus.Submitted);
        var service = CreateService(context, PermissionScopes.Dept, PermissionScopes.Dept);

        var form = await service.GetEvaluationFormAsync(s.Staff1.Id, s.Period.Id, s.Manager.Id);

        Assert.False(form.CanEdit);
    }

    [Fact]
    public async Task Form_CanEdit_IsFalseWhenTheScoreIsDisputed_AndReportsTheDispute()
    {
        using var context = CreateContext();
        var s = await SeedAsync(context);
        await AddEvaluationAsync(context, s, s.Staff1, s.Period, 80m, PerformanceEvaluationStatus.Disputed);
        var service = CreateService(context, PermissionScopes.Dept, PermissionScopes.Dept);

        var form = await service.GetEvaluationFormAsync(s.Staff1.Id, s.Period.Id, s.Manager.Id);

        Assert.False(form.CanEdit);
        Assert.True(form.HasOpenDispute);
    }

    [Fact]
    public async Task Form_CanEdit_IsFalseOnAClosedPeriod()
    {
        using var context = CreateContext();
        var s = await SeedAsync(context);
        s.Period.Status = PeriodStatus.Closed;
        await context.SaveChangesAsync();
        var service = CreateService(context, PermissionScopes.Dept, PermissionScopes.Dept);

        var form = await service.GetEvaluationFormAsync(s.Staff1.Id, s.Period.Id, s.Manager.Id);

        Assert.False(form.CanEdit);
    }

    // ----- counts and the dispute flag ----------------------------------------------------------------

    [Fact]
    public async Task Form_OpenAppealCount_CountsOnlyOpenAndUnderReviewAppeals()
    {
        using var context = CreateContext();
        var s = await SeedAsync(context);
        await AddEvaluationAsync(context, s, s.Staff1, s.Period, 80m);
        var submittedAt = new DateTimeOffset(2026, 10, 12, 9, 0, 0, TimeSpan.Zero);
        var work = new Work
        {
            Id = Guid.NewGuid(),
            Code = "W-APPEAL",
            Title = "Work",
            AssigneeEmployeeId = s.Staff1.Id,
            CreatedBy = s.Manager.Id,
            Status = WorkStatus.Rejected,
            Priority = WorkPriority.Medium,
            UpdatedAt = submittedAt,
        };
        var submission = new ResultSubmission
        {
            Id = Guid.NewGuid(),
            WorkId = work.Id,
            SubmitterEmployeeId = s.Staff1.Id,
            SubmissionNo = 1,
            Status = SubmissionStatus.Rejected,
            SubmittedAt = submittedAt,
            UpdatedAt = submittedAt,
        };
        context.Works.Add(work);
        context.ResultSubmissions.Add(submission);
        var eval = await context.PerformanceEvaluations.SingleAsync(e => e.EmployeeId == s.Staff1.Id && e.EvaluationPeriodId == s.Period.Id);
        foreach (var status in new[] { AppealStatus.Open, AppealStatus.ForwardedToBm, AppealStatus.Withdrawn })
        {
            context.Appeals.Add(new Appeal
            {
                Id = Guid.NewGuid(),
                EmployeeId = s.Staff1.Id,
                PerformanceEvaluationId = eval.Id,
                AppealType = AppealTargetTypes.Work,
                WorkId = work.Id,
                Reason = "Disagree",
                Status = status,
                FiledAt = DateTimeOffset.UtcNow,
                UpdatedAt = DateTimeOffset.UtcNow,
            });
        }

        await context.SaveChangesAsync();
        var service = CreateService(context, PermissionScopes.Dept, PermissionScopes.Dept);

        var form = await service.GetEvaluationFormAsync(s.Staff1.Id, s.Period.Id, s.Manager.Id);

        Assert.Equal(2, form.OpenAppealCount);
        Assert.True(form.HasOpenDispute);
        Assert.False(form.CanEdit);
    }

    [Fact]
    public async Task Form_OpenAppealCount_UsesVietnamBusinessDayBoundsMatchingAppealService()
    {
        using var context = CreateContext();
        var s = await SeedAsync(context);
        await AddEvaluationAsync(context, s, s.Staff1, s.Period, 80m);
        var octEval = await context.PerformanceEvaluations.SingleAsync(e => e.EmployeeId == s.Staff1.Id && e.EvaluationPeriodId == s.Period.Id);
        var novPeriod = new EvaluationPeriod
        {
            Id = Guid.NewGuid(),
            Code = "2026-11-TZ",
            Name = "Nov 2026",
            PeriodType = PeriodType.Month,
            StartDate = new DateOnly(2026, 11, 1),
            EndDate = new DateOnly(2026, 11, 30),
            Status = PeriodStatus.Open,
            UpdatedAt = DateTimeOffset.UtcNow,
        };
        context.EvaluationPeriods.Add(novPeriod);
        var novEval = await AddEvaluationAsync(context, s, s.Staff1, novPeriod, 80m);
        var octStartVn = new DateTimeOffset(2026, 9, 30, 17, 30, 0, TimeSpan.Zero);
        var novStartVn = new DateTimeOffset(2026, 10, 31, 17, 30, 0, TimeSpan.Zero);
        var number = 0;
        foreach (var (submittedAt, targetEvalId) in new[] { (octStartVn, octEval.Id), (novStartVn, novEval.Id) })
        {
            var work = new Work
            {
                Id = Guid.NewGuid(),
                Code = $"W-TZ-{++number}",
                Title = "Work",
                AssigneeEmployeeId = s.Staff1.Id,
                CreatedBy = s.Manager.Id,
                Status = WorkStatus.Rejected,
                Priority = WorkPriority.Medium,
                UpdatedAt = submittedAt,
            };
            var submission = new ResultSubmission
            {
                Id = Guid.NewGuid(),
                WorkId = work.Id,
                SubmitterEmployeeId = s.Staff1.Id,
                SubmissionNo = 1,
                Status = SubmissionStatus.Rejected,
                SubmittedAt = submittedAt,
                UpdatedAt = submittedAt,
            };
            context.Works.Add(work);
            context.ResultSubmissions.Add(submission);
            context.Appeals.Add(new Appeal
            {
                Id = Guid.NewGuid(),
                EmployeeId = s.Staff1.Id,
                PerformanceEvaluationId = targetEvalId,
                AppealType = AppealTargetTypes.Work,
                WorkId = work.Id,
                Reason = "Disagree",
                Status = AppealStatus.Open,
                FiledAt = submittedAt.AddHours(1),
                UpdatedAt = submittedAt.AddHours(1),
            });
        }

        await context.SaveChangesAsync();
        var service = CreateService(context, PermissionScopes.Dept, PermissionScopes.Dept);

        var form = await service.GetEvaluationFormAsync(s.Staff1.Id, s.Period.Id, s.Manager.Id);

        Assert.Equal(1, form.OpenAppealCount);
        Assert.True(form.HasOpenDispute);
    }

    [Fact]
    public async Task Form_PendingSubmissionCount_CountsSubmittedAndUnderReviewInsideThePeriodOnly()
    {
        using var context = CreateContext();
        var s = await SeedAsync(context);
        var inside = new DateTimeOffset(2026, 10, 12, 9, 0, 0, TimeSpan.Zero);
        var outside = new DateTimeOffset(2026, 9, 12, 9, 0, 0, TimeSpan.Zero);
        var cases = new (SubmissionStatus Status, DateTimeOffset At)[]
        {
            (SubmissionStatus.Submitted, inside),
            (SubmissionStatus.UnderReview, inside),
            (SubmissionStatus.Approved, inside),
            (SubmissionStatus.Submitted, outside),
        };

        var number = 0;
        foreach (var (status, at) in cases)
        {
            var work = new Work
            {
                Id = Guid.NewGuid(),
                Code = $"W-{++number}",
                Title = "Work",
                AssigneeEmployeeId = s.Staff1.Id,
                CreatedBy = s.Manager.Id,
                Status = WorkStatus.Submitted,
                Priority = WorkPriority.Medium,
                UpdatedAt = at,
            };
            context.Works.Add(work);
            context.ResultSubmissions.Add(new ResultSubmission
            {
                Id = Guid.NewGuid(),
                WorkId = work.Id,
                SubmitterEmployeeId = s.Staff1.Id,
                SubmissionNo = 1,
                Status = status,
                SubmittedAt = at,
                UpdatedAt = at,
            });
        }

        await context.SaveChangesAsync();
        var service = CreateService(context, PermissionScopes.Dept, PermissionScopes.Dept);

        var form = await service.GetEvaluationFormAsync(s.Staff1.Id, s.Period.Id, s.Manager.Id);

        Assert.Equal(2, form.PendingSubmissionCount);
    }

    // ----- the previous period ------------------------------------------------------------------------

    [Fact]
    public async Task Form_PreviousPeriod_IsNullWhenTheEmployeeHasNoEarlierScoredEvaluation()
    {
        using var context = CreateContext();
        var s = await SeedAsync(context);
        var service = CreateService(context, PermissionScopes.Dept, PermissionScopes.Dept);

        var form = await service.GetEvaluationFormAsync(s.Staff1.Id, s.Period.Id, s.Manager.Id);

        Assert.Null(form.PreviousPeriod);
    }

    [Fact]
    public async Task Form_PreviousPeriod_CarriesTheEarlierScoreTierAndTheDifference()
    {
        using var context = CreateContext();
        var s = await SeedAsync(context);
        var earlier = context.EvaluationPeriods.Single(p => p.Code == "2026-09");
        const decimal earlierScore = 70m;
        await AddEvaluationAsync(context, s, s.Staff1, earlier, earlierScore, PerformanceEvaluationStatus.Final);
        var service = CreateService(context, PermissionScopes.Dept, PermissionScopes.Dept);

        var form = await service.GetEvaluationFormAsync(s.Staff1.Id, s.Period.Id, s.Manager.Id);

        Assert.NotNull(form.PreviousPeriod);
        Assert.Equal("2026-09", form.PreviousPeriod!.PeriodCode);
        Assert.Equal(earlierScore, form.PreviousPeriod.TotalScore);
        Assert.Equal(form.Summary.TotalScore - earlierScore, form.PreviousPeriod.ScoreDifference);
        // Review 5D H4: the earlier period is approved, not published, so its tier stays hidden (none worked out instead).
        Assert.Null(form.PreviousPeriod.Tier);
    }

    [Fact]
    public async Task Form_PreviousPeriod_IgnoresAnEarlierEvaluationWithoutAScore()
    {
        using var context = CreateContext();
        var s = await SeedAsync(context);
        var earlier = context.EvaluationPeriods.Single(p => p.Code == "2026-09");
        await AddEvaluationAsync(context, s, s.Staff1, earlier, score: null, PerformanceEvaluationStatus.Draft);
        var service = CreateService(context, PermissionScopes.Dept, PermissionScopes.Dept);

        var form = await service.GetEvaluationFormAsync(s.Staff1.Id, s.Period.Id, s.Manager.Id);

        Assert.Null(form.PreviousPeriod);
    }

    [Fact]
    public async Task Form_ComparePeriod_UsesTheSelectedPeriodAndListsTheOptions()
    {
        using var context = CreateContext();
        var s = await SeedAsync(context);
        var earlier = context.EvaluationPeriods.Single(p => p.Code == "2026-09");
        const decimal earlierScore = 70m;
        await AddEvaluationAsync(context, s, s.Staff1, earlier, earlierScore, PerformanceEvaluationStatus.Final);
        var service = CreateService(context, PermissionScopes.Dept, PermissionScopes.Dept);

        var form = await service.GetEvaluationFormAsync(s.Staff1.Id, s.Period.Id, s.Manager.Id, earlier.Id);

        Assert.Equal(earlier.Id, form.ComparePeriod!.Id);
        Assert.Equal(earlierScore, form.PreviousPeriod!.TotalScore);
        Assert.Contains(form.CompareOptions!, option => option.Id == earlier.Id);
    }

    [Fact]
    public async Task Form_ComparePeriod_RejectsAPeriodThatIsNotEarlierOfTheSameType()
    {
        using var context = CreateContext();
        var s = await SeedAsync(context);
        var service = CreateService(context, PermissionScopes.Dept, PermissionScopes.Dept);

        await Assert.ThrowsAsync<ValidationException>(() =>
            service.GetEvaluationFormAsync(s.Staff1.Id, s.Period.Id, s.Manager.Id, s.Period.Id));
    }


    // ----- the calculation ----------------------------------------------------------------------------

    [Fact]
    public async Task Form_Kpi_WithoutATarget_HasNoTargetValueInsteadOfZero()
    {
        using var context = CreateContext();
        var s = await SeedAsync(context);
        var service = CreateService(context, PermissionScopes.Dept, PermissionScopes.Dept);

        var form = await service.GetEvaluationFormAsync(s.Staff1.Id, s.Period.Id, s.Manager.Id);

        Assert.Null(form.CriteriaGroups.Single().KpiItems.Single().TargetValue);
    }

    [Fact]
    public async Task Form_Kpi_WithATarget_ReturnsThatTarget()
    {
        using var context = CreateContext();
        var s = await SeedAsync(context);
        const decimal target = 225m;
        await AssignTargetAsync(context, s, s.Staff1, target);
        var service = CreateService(context, PermissionScopes.Dept, PermissionScopes.Dept);

        var form = await service.GetEvaluationFormAsync(s.Staff1.Id, s.Period.Id, s.Manager.Id);

        Assert.Equal(target, form.CriteriaGroups.Single().KpiItems.Single().TargetValue);
    }

    [Fact]
    public async Task Form_Summary_WeightedScoreIsTheTotalBeforeThePenalty()
    {
        using var context = CreateContext();
        var s = await SeedAsync(context);
        const decimal target = 10m;
        await AssignTargetAsync(context, s, s.Staff1, target);
        var progressTarget = context.TargetAssignments.Single();
        context.ActualProgresses.Add(new ActualProgress
        {
            Id = Guid.NewGuid(),
            TargetAssignmentId = progressTarget.Id,
            Value = target / 2,
            ProgressDate = new DateOnly(2026, 10, 15),
            Status = ActualProgressStatus.Valid,
            UpdatedAt = DateTimeOffset.UtcNow,
        });
        await context.SaveChangesAsync();
        var service = CreateService(context, PermissionScopes.Dept, PermissionScopes.Dept);

        var form = await service.GetEvaluationFormAsync(s.Staff1.Id, s.Period.Id, s.Manager.Id);

        var group = form.CriteriaGroups.Single();
        Assert.Equal(group.GroupScore * group.WeightPercent / 100m, form.Summary.WeightedScore);
        Assert.Equal(form.Summary.WeightedScore - form.Summary.TotalRiskPenalty, form.Summary.TotalScore);
    }

    [Fact]
    public async Task Form_Group_WithoutActiveKpis_IsExcludedFromForm()
    {
        using var context = CreateContext();
        var s = await SeedAsync(context);
        s.Kpi.Status = KpiStatus.Inactive;
        await context.SaveChangesAsync();
        var service = CreateService(context, PermissionScopes.Dept, PermissionScopes.Dept);

        var form = await service.GetEvaluationFormAsync(s.Staff1.Id, s.Period.Id, s.Manager.Id);

        Assert.Empty(form.CriteriaGroups);
    }

    [Fact]
    public async Task Form_Group_WithActiveKpis_IsNotQualitative()
    {
        using var context = CreateContext();
        var s = await SeedAsync(context);
        var service = CreateService(context, PermissionScopes.Dept, PermissionScopes.Dept);

        var form = await service.GetEvaluationFormAsync(s.Staff1.Id, s.Period.Id, s.Manager.Id);

        Assert.False(form.CriteriaGroups.Single().IsQualitative);
    }

    [Fact]
    public async Task Form_KpiItem_CarriesItsShareOfTheGroupAsWeightPercent()
    {
        using var context = CreateContext();
        var s = await SeedAsync(context);
        var service = CreateService(context, PermissionScopes.Dept, PermissionScopes.Dept);

        var form = await service.GetEvaluationFormAsync(s.Staff1.Id, s.Period.Id, s.Manager.Id);

        Assert.Equal(100m, form.CriteriaGroups.Single().KpiItems.Single().WeightPercent);
    }

    [Fact]
    public async Task Form_KpiItems_ShareTheGroupThroughNestedWeights()
    {
        // Business (100) -> [ Sales (60) -> [ HDV 25, KH_MOI 75 ], Service (40) -> [ CSAT 100 ] ]
        using var context = CreateContext();
        var s = await SeedAsync(context);
        var business = await context.EvaluationProfileItems.SingleAsync(i => i.Name == "Business");
        var hdvLeaf = await context.EvaluationProfileItems.SingleAsync(i => i.KpiDefinitionId == s.Kpi.Id);
        context.EvaluationProfileItems.Remove(hdvLeaf);
        await context.SaveChangesAsync();

        KpiDefinition Kpi(string code) => new()
        {
            Id = Guid.NewGuid(),
            KpiGroupId = s.KpiGroup.Id,
            Code = code,
            Name = code,
            Unit = "unit",
            AggregationType = KpiAggregationType.Sum,
            Direction = KpiDirection.HigherBetter,
            Status = KpiStatus.Active,
            UpdatedAt = DateTimeOffset.UtcNow,
        };
        EvaluationProfileItem Node(Guid? parent, string? name, KpiDefinition? kpi, decimal weight, int order) => new()
        {
            Id = Guid.NewGuid(),
            EvaluationProfileId = s.Profile.Id,
            ParentItemId = parent,
            Name = name,
            KpiDefinitionId = kpi?.Id,
            WeightPercent = weight,
            DisplayOrder = order,
            UpdatedAt = DateTimeOffset.UtcNow,
        };

        var hdv = Kpi("N-HDV");
        var khMoi = Kpi("N-KH");
        var csat = Kpi("N-CSAT");
        context.KpiDefinitions.AddRange(hdv, khMoi, csat);
        var sales = Node(business.Id, "Sales", null, 60m, 1);
        var service = Node(business.Id, "Service", null, 40m, 2);
        context.EvaluationProfileItems.AddRange(
            sales,
            service,
            Node(sales.Id, null, hdv, 25m, 1),
            Node(sales.Id, null, khMoi, 75m, 2),
            Node(service.Id, null, csat, 100m, 1));
        await context.SaveChangesAsync();
        var form = await CreateService(context, PermissionScopes.Dept, PermissionScopes.Dept)
            .GetEvaluationFormAsync(s.Staff1.Id, s.Period.Id, s.Manager.Id);

        var items = form.CriteriaGroups.Single().KpiItems.ToDictionary(k => k.KpiCode, k => k.WeightPercent);
        Assert.Equal(15m, items["N-HDV"]);   // 60% x 25%
        Assert.Equal(45m, items["N-KH"]);    // 60% x 75%
        Assert.Equal(40m, items["N-CSAT"]);  // 40% x 100%
        Assert.Equal(100m, items.Values.Sum());
    }

    [Fact]
    public async Task Form_WeightPercent_DoesNotChangeWhenAKpiHasNoTarget()
    {
        using var context = CreateContext();
        var s = await SeedAsync(context);
        var service = CreateService(context, PermissionScopes.Dept, PermissionScopes.Dept);

        var form = await service.GetEvaluationFormAsync(s.Staff1.Id, s.Period.Id, s.Manager.Id);

        var item = form.CriteriaGroups.Single().KpiItems.Single();
        Assert.Null(item.TargetValue);
        Assert.Equal(100m, item.WeightPercent);
    }

    [Fact]
    public async Task Form_KpiItems_ShareTheGroupOverTheActiveKpisOnly()
    {
        // Business (100) -> [ Sales (60) -> [ HDV 25, KH_MOI 75 (inactive) ], Service (40) -> [ CSAT 100 ] ]
        using var context = CreateContext();
        var s = await SeedAsync(context);
        var business = await context.EvaluationProfileItems.SingleAsync(i => i.Name == "Business");
        context.EvaluationProfileItems.Remove(await context.EvaluationProfileItems.SingleAsync(i => i.KpiDefinitionId == s.Kpi.Id));
        await context.SaveChangesAsync();

        KpiDefinition Kpi(string code, KpiStatus status) => new()
        {
            Id = Guid.NewGuid(),
            KpiGroupId = s.KpiGroup.Id,
            Code = code,
            Name = code,
            Unit = "unit",
            AggregationType = KpiAggregationType.Sum,
            Direction = KpiDirection.HigherBetter,
            Status = status,
            UpdatedAt = DateTimeOffset.UtcNow,
        };
        EvaluationProfileItem Node(Guid? parent, string? name, KpiDefinition? kpi, decimal weight, int order) => new()
        {
            Id = Guid.NewGuid(),
            EvaluationProfileId = s.Profile.Id,
            ParentItemId = parent,
            Name = name,
            KpiDefinitionId = kpi?.Id,
            WeightPercent = weight,
            DisplayOrder = order,
            UpdatedAt = DateTimeOffset.UtcNow,
        };

        var hdv = Kpi("N-HDV", KpiStatus.Active);
        var khMoi = Kpi("N-KH", KpiStatus.Inactive);
        var csat = Kpi("N-CSAT", KpiStatus.Active);
        context.KpiDefinitions.AddRange(hdv, khMoi, csat);
        var sales = Node(business.Id, "Sales", null, 60m, 1);
        var serviceNode = Node(business.Id, "Service", null, 40m, 2);
        context.EvaluationProfileItems.AddRange(
            sales,
            serviceNode,
            Node(sales.Id, null, hdv, 25m, 1),
            Node(sales.Id, null, khMoi, 75m, 2),
            Node(serviceNode.Id, null, csat, 100m, 1));
        await context.SaveChangesAsync();

        var form = await CreateService(context, PermissionScopes.Dept, PermissionScopes.Dept)
            .GetEvaluationFormAsync(s.Staff1.Id, s.Period.Id, s.Manager.Id);

        // Sales keeps only HDV, so the group splits 60 : 40 between Sales and Service.
        var items = form.CriteriaGroups.Single().KpiItems.ToDictionary(k => k.KpiCode, k => k.WeightPercent);
        Assert.Equal(2, items.Count);
        Assert.Equal(60m, items["N-HDV"]);
        Assert.Equal(40m, items["N-CSAT"]);
        Assert.Equal(100m, items.Values.Sum());
    }

    // ----- a qualitative-only profile leaves no quantitative criteria to score on the form ------------

    [Fact]
    public async Task Form_QualitativeGroup_WithoutActiveKpis_GivesNullQuantitativeScores()
    {
        using var context = CreateContext();
        var s = await SeedAsync(context);
        s.Kpi.Status = KpiStatus.Inactive;
        await context.SaveChangesAsync();
        var service = CreateService(context, PermissionScopes.Dept, PermissionScopes.Dept);

        var form = await service.GetEvaluationFormAsync(s.Staff1.Id, s.Period.Id, s.Manager.Id);

        Assert.Empty(form.CriteriaGroups);
        Assert.Null(form.Summary.WeightedScore);
        Assert.Null(form.Summary.TotalScore);
    }

    // ----- the previous period keeps the tier that was stored ---------------------------------------

    [Fact]
    public async Task Form_PreviousPeriod_UsesTheStoredCalibratedTier_WhenThereIsOne()
    {
        using var context = CreateContext();
        var s = await SeedAsync(context);
        var earlier = context.EvaluationPeriods.Single(p => p.Code == "2026-09");
        const decimal earlierScore = 70m;
        var withoutCalibration = await AddEvaluationAsync(context, s, s.Staff1, earlier, earlierScore, PerformanceEvaluationStatus.Final);
        var service = CreateService(context, PermissionScopes.Dept, PermissionScopes.Dept);
        var recalculated = (await service.GetEvaluationFormAsync(s.Staff1.Id, s.Period.Id, s.Manager.Id)).PreviousPeriod!.Tier;

        // A stored tier different from the recalculated one proves the stored one wins.
        var storedTier = recalculated == "A1" ? "C" : "A1";
        withoutCalibration.Comment = $"<!-- CALIBRATION_JSON: {{\"CalibratedTier\":\"{storedTier}\",\"Reason\":null,\"CoachingFlag\":false}} -->";
        await context.SaveChangesAsync();

        var form = await service.GetEvaluationFormAsync(s.Staff1.Id, s.Period.Id, s.Manager.Id);

        Assert.Equal(storedTier, form.PreviousPeriod!.Tier);
        Assert.Equal(earlierScore, form.PreviousPeriod.TotalScore);
    }

    // ----- Excel export of the form (GET /evaluations/form/export) ---------------------------------

    [Fact]
    public async Task ExportForm_WritesSummaryCriteriaAndRiskSheets()
    {
        using var context = CreateContext();
        var s = await SeedAsync(context);
        await AssignTargetAsync(context, s, s.Staff1, 100m);
        await AddEvaluationAsync(context, s, s.Staff1, s.Period, 80m, PerformanceEvaluationStatus.Submitted);
        AddRiskEvent(context, s.Staff1, "RSK-EXP-1", RiskEventSeverity.High, 5m, new DateTimeOffset(2026, 10, 15, 3, 0, 0, TimeSpan.Zero));
        AddRiskEvent(context, s.Staff1, "RSK-EXP-2", RiskEventSeverity.Medium, 2m, new DateTimeOffset(2026, 10, 16, 3, 0, 0, TimeSpan.Zero));
        AddRiskEvent(context, s.Staff1, "RSK-EXP-3", RiskEventSeverity.Low, null, new DateTimeOffset(2026, 10, 17, 3, 0, 0, TimeSpan.Zero));
        await context.SaveChangesAsync();
        var service = CreateService(context, PermissionScopes.Dept, PermissionScopes.Dept);

        var export = await service.ExportEvaluationFormAsync(s.Staff1.Id, s.Period.Id, s.Manager.Id);

        Assert.Equal("danh-gia-nhan-vien-S1-2026-10.xlsx", export.FileName);
        using var workbook = new XLWorkbook(new MemoryStream(export.Content));
        Assert.Equal(["Tieu chi & KPI", "Su kien rui ro"], workbook.Worksheets.Select(w => w.Name));

        var criteria = workbook.Worksheet("Tieu chi & KPI");
        Assert.Equal("CHI TIẾT NHÓM TIÊU CHÍ & KPI", criteria.Cell(1, 1).GetString());
        Assert.Contains("S1 · Employee S1", criteria.Cell(2, 1).GetString(), StringComparison.Ordinal);
        Assert.Contains("Trạng thái: Đã nộp BM", criteria.Cell(2, 1).GetString(), StringComparison.Ordinal);
        var kpiRow = criteria.RowsUsed().Single(r => r.Cell(5).GetString() == "HDV");
        Assert.Equal("Định lượng", kpiRow.Cell(4).GetString());
        Assert.Equal("Deposits", kpiRow.Cell(6).GetString());
        Assert.Equal(100m, kpiRow.Cell(9).GetValue<decimal>());

        var risks = workbook.Worksheet("Su kien rui ro");
        var codes = risks.RowsUsed().Select(r => r.Cell(1).GetString()).Where(c => c.StartsWith("RSK-EXP", StringComparison.Ordinal)).ToList();
        Assert.Equal(3, codes.Count);
        var high = risks.RowsUsed().Single(r => r.Cell(1).GetString() == "RSK-EXP-1");
        Assert.Equal("15/10/2026 03:00", high.Cell(6).GetString());
        Assert.Equal(5m, high.Cell(5).GetValue<decimal>());
    }

    [Theory]
    [InlineData(PerformanceEvaluationStatus.Draft, "Nháp")]
    [InlineData(PerformanceEvaluationStatus.Calculated, "Đã chốt số")]
    [InlineData(PerformanceEvaluationStatus.Disputed, "Đang khiếu nại")]
    [InlineData(PerformanceEvaluationStatus.Final, "Đã chốt")]
    public async Task ExportForm_TranslatesTheEvaluationStatus(PerformanceEvaluationStatus status, string label)
    {
        using var context = CreateContext();
        var s = await SeedAsync(context);
        await AddEvaluationAsync(context, s, s.Staff1, s.Period, 70m, status);
        var service = CreateService(context, PermissionScopes.Dept, PermissionScopes.Dept);

        var export = await service.ExportEvaluationFormAsync(s.Staff1.Id, s.Period.Id, s.Manager.Id);

        using var workbook = new XLWorkbook(new MemoryStream(export.Content));
        Assert.Contains($"Trạng thái: {label}", workbook.Worksheet("Tieu chi & KPI").Cell(2, 1).GetString(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task ExportForm_ReplacesCharactersAFileNameCannotHold()
    {
        using var context = CreateContext();
        var s = await SeedAsync(context);
        s.Staff1.EmployeeCode = "S1/A";
        await context.SaveChangesAsync();
        var service = CreateService(context, PermissionScopes.Dept, PermissionScopes.Dept);

        var export = await service.ExportEvaluationFormAsync(s.Staff1.Id, s.Period.Id, s.Manager.Id);

        Assert.Equal("danh-gia-nhan-vien-S1-A-2026-10.xlsx", export.FileName);
        Assert.NotEmpty(export.Content);
    }

    [Fact]
    public async Task ExportForm_OutsideTheReaderScope_IsRefusedLikeTheForm()
    {
        using var context = CreateContext();
        var s = await SeedAsync(context);
        var service = CreateService(context, PermissionScopes.Dept, PermissionScopes.Dept);

        await Assert.ThrowsAnyAsync<Exception>(() =>
            service.ExportEvaluationFormAsync(s.SupportStaff.Id, s.Period.Id, s.Manager.Id));
    }

    private static string ValueOf(IXLWorksheet sheet, string label) =>
        sheet.RowsUsed().Single(r => r.Cell(1).GetString() == label).Cell(2).GetString();

    private static void AddRiskEvent(
        AppDbContext context, Employee employee, string code, RiskEventSeverity severity, decimal? penalty, DateTimeOffset occurredAt) =>
        context.RiskEvents.Add(new RiskEvent
        {
            Id = Guid.NewGuid(),
            Code = code,
            EmployeeId = employee.Id,
            RecordedBy = employee.Id,
            EventType = "VIOLATION",
            Description = code,
            Severity = severity,
            Status = RiskEventStatus.Confirmed,
            PenaltyPoints = penalty,
            OccurredAt = occurredAt,
            RecordedAt = occurredAt,
            UpdatedAt = occurredAt,
        });

    [Fact]
    public async Task ExportEvaluationFormAsync_ReturnsAWorkbookWithTheThreeSheetsAndASafeFileName()
    {
        using var context = CreateContext();
        var s = await SeedAsync(context);
        var service = CreateService(context, PermissionScopes.All, PermissionScopes.All);

        var export = await service.ExportEvaluationFormAsync(s.Staff1.Id, s.Period.Id, s.Manager.Id);

        using var workbook = new ClosedXML.Excel.XLWorkbook(new MemoryStream(export.Content));
        Assert.Equal(["Tieu chi & KPI", "Su kien rui ro"], workbook.Worksheets.Select(w => w.Name).ToArray());
        Assert.EndsWith(".xlsx", export.FileName);
        Assert.StartsWith("danh-gia-nhan-vien-", export.FileName);
        Assert.DoesNotContain(export.FileName, c => c is '/' or '\\' or ' ');
        Assert.Contains(s.Staff1.EmployeeCode, workbook.Worksheet("Tieu chi & KPI").Cell(2, 1).GetString(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task ExportEvaluationFormAsync_ForAnEmployeeTheReaderCannotSee_Throws()
    {
        using var context = CreateContext();
        var s = await SeedAsync(context);
        var service = CreateService(context, PermissionScopes.Own, submitScope: null);

        await Assert.ThrowsAnyAsync<Exception>(() => service.ExportEvaluationFormAsync(s.Staff1.Id, s.Period.Id, s.Manager.Id));
    }
}
