using G54.BLL.Common.Constants;
using G54.BLL.Common.Exceptions;
using G54.BLL.Common.Extensions;
using G54.BLL.Common.Validation;
using G54.BLL.Dtos.Evaluation;
using G54.BLL.Dtos.Permission;
using G54.BLL.Services;
using G54.DAL;
using G54.DAL.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace G54.UnitTests;

// KPI-CALC 5D part B review 2: automatic lock (points 15, 16, 18) and the overdue guard (point 19, N21).
public sealed partial class EvaluationServiceTests
{
    // Point 15: a period moved to IN_REVIEW is locked when its deadline passes, like an open one.
    [Fact]
    public async Task AutoLock_LocksADueInReviewPeriod()
    {
        var (context, _) = CreateTestEnvironment();
        var (_, _, period, _, _) = await SeedBaseScenarioAsync(context);
        period.Status = PeriodStatus.InReview;
        await context.SaveChangesAsync();

        Assert.Equal([period.Id], await LockDueAsync(context));
        Assert.Equal(PeriodStatus.Locked, (await context.EvaluationPeriods.AsNoTracking().SingleAsync(p => p.Id == period.Id)).Status);
    }

    // Point 16 (N17): a month and the quarter ending on the same day lock month first, whatever the insertion order.
    [Fact]
    public async Task AutoLock_SameEndDate_LocksTheMonthBeforeTheQuarter()
    {
        var (context, _) = CreateTestEnvironment();
        var (_, _, month, _, _) = await SeedBaseScenarioAsync(context);
        var quarter = MonthPeriod("2026-Q-OCT", month.EndDate.AddMonths(-2).AddDays(1 - month.EndDate.AddMonths(-2).Day), month.EndDate);
        quarter.PeriodType = PeriodType.Quarter;
        context.EvaluationPeriods.Add(quarter);
        await context.SaveChangesAsync();

        Assert.Equal([month.Id, quarter.Id], await LockDueAsync(context));
    }

    // Point 18 (N28): an employee in the evaluation who never got a row is listed as unpublished; no row is created.
    [Fact]
    public async Task AutoLock_ListsAnEmployeeWithoutAnEvaluationRow_AsUnpublished_WithoutCreatingOne()
    {
        var (context, _) = CreateTestEnvironment();
        var (_, position, period, manager, staff) = await SeedBaseScenarioAsync(context);
        await AddEvaluationAsync(context, manager, period, position, 80m, PerformanceEvaluationStatus.Calculated);

        await LockDueAsync(context);

        var policy = (await context.EvaluationPeriods.AsNoTracking().SingleAsync(p => p.Id == period.Id)).RankingPolicySnapshotJson;
        Assert.Contains(staff.EmployeeCode, policy, StringComparison.Ordinal);
        Assert.Contains(manager.EmployeeCode, policy, StringComparison.Ordinal);
        Assert.False(await context.PerformanceEvaluations.AnyAsync(pe => pe.EmployeeId == staff.Id));
    }

    // N28: once the period is locked, someone who never got an evaluation has no score on the form or the personal page either.
    [Fact]
    public async Task LockedPeriod_WithoutAnEvaluationRow_ShowsNoScore()
    {
        var (context, service) = CreateTestEnvironment();
        var (_, _, period, manager, staff) = await SeedBaseScenarioAsync(context);
        await CompleteBaseScenarioAsync(context, period, staff);
        Assert.NotNull((await service.GetEvaluationFormAsync(staff.Id, period.Id, manager.Id)).Summary.TotalScore);
        Assert.NotNull((await service.GetPersonalEvaluationAsync(period.Id, staff.Account!.Id)).TotalPeScore);

        await LockDueAsync(context);

        Assert.Null((await service.GetEvaluationFormAsync(staff.Id, period.Id, manager.Id)).Summary.TotalScore);
        Assert.Null((await service.GetPersonalEvaluationAsync(period.Id, staff.Account!.Id)).TotalPeScore);
    }

    // Point 19 (N21): past autoLockAt a period still OPEN refuses KPI data and evaluation writes with 409 PERIOD_LOCKED.
    [Fact]
    public async Task OverduePeriod_StillOpen_RefusesActualAndEvaluationWrites()
    {
        var (context, _) = CreateTestEnvironment();
        var (_, position, period, manager, staff) = await SeedBaseScenarioAsync(context);
        await AddEvaluationAsync(context, staff, period, position, 90m, PerformanceEvaluationStatus.Submitted);

        await PeriodLockGuard.EnsureDateWritableAsync(context, period.EndDate, InsideOctoberWindow, CancellationToken.None);
        var actual = await Assert.ThrowsAsync<ConflictException>(() =>
            PeriodLockGuard.EnsureDateWritableAsync(context, period.EndDate, AfterOctoberLock, CancellationToken.None));
        Assert.Equal(ErrorCodes.PeriodLocked, actual.ErrorCode);

        var late = CreateServiceAt(context, AfterOctoberLock);
        var publish = await Assert.ThrowsAsync<ConflictException>(() =>
            late.PublishPeriodResultsAsync(new PublishPeriodRequestDto(period.Id), manager.Id));
        Assert.Equal(ErrorCodes.PeriodLocked, publish.ErrorCode);
        Assert.Equal(PeriodStatus.Open, (await context.EvaluationPeriods.AsNoTracking().SingleAsync(p => p.Id == period.Id)).Status);
    }

    // N18 (permissions simulated; the root grants are 5E): SYSTEM_ADMIN keeps evaluation read and configure only, so
    // submit, calibrate, approve, publish and calculate are refused with 403 and nothing is written.
    [Fact]
    public async Task SystemAdmin_WithoutWorkflowGrants_IsRefusedEveryEvaluationWrite()
    {
        var (context, _) = CreateTestEnvironment();
        var (dept, position, period, manager, staff) = await SeedBaseScenarioAsync(context);
        var evaluation = await AddEvaluationAsync(context, staff, period, position, 90m, PerformanceEvaluationStatus.Submitted);
        var adminGrants = new FakePermissionService(
            null,
            new UserPermissionDto("evaluation", "read", "All", "EVALUATION_READ"),
            new UserPermissionDto("evaluation", "configure", "All", "EVALUATION_CONFIGURE"));
        var calculator = new PerformanceScoreCalculator(context, new PerformanceScoreFormula());
        var clock = new FixedTimeProvider(InsideOctoberWindow);
        var admin = new EvaluationService(context, NullLogger<EvaluationService>.Instance, adminGrants, calculator, time: clock, notifier: new RecordingNotifier());
        var calculate = new PerformanceEvaluationService(context, adminGrants, calculator, clock, NullLogger<PerformanceEvaluationService>.Instance);
        var before = await context.PerformanceEvaluations.AsNoTracking().SingleAsync(pe => pe.Id == evaluation.Id);

        await Assert.ThrowsAsync<ForbiddenException>(() =>
            admin.SubmitDepartmentCalibrationAsync(new SubmitCalibrationRequestDto(dept.Id, period.Id, []), manager.Id));
        await Assert.ThrowsAsync<ForbiddenException>(() => admin.SaveBranchCalibrationAdjustmentsAsync(
            new SubmitCalibrationRequestDto(dept.Id, period.Id, [new(staff.Id, "A1", "Thử quyền")]), manager.Id));
        await Assert.ThrowsAsync<ForbiddenException>(() =>
            admin.ApproveDepartmentCalibrationAsync(dept.Id, new ApproveDepartmentRankingRequestDto(period.Id), manager.Id));
        await Assert.ThrowsAsync<ForbiddenException>(() =>
            admin.PublishPeriodResultsAsync(new PublishPeriodRequestDto(period.Id), manager.Id));
        await Assert.ThrowsAsync<ForbiddenException>(() => calculate.CalculateAsync(manager.Account!.Id, evaluation.Id));

        var after = await context.PerformanceEvaluations.AsNoTracking().SingleAsync(pe => pe.Id == evaluation.Id);
        Assert.Equal((before.Status, before.FinalTier, before.Comment, before.SnapshotJson), (after.Status, after.FinalTier, after.Comment, after.SnapshotJson));
    }

    // 5D item 10 and review 25: inside preCloseCheckDays before autoLockAt, BM, DM and QA are reminded once per period with
    // the blockers they may see: a DM their own department, QA only the totals of disputes and open risk events.
    [Fact]
    public async Task PreCloseReminder_IsSentOnceInsideTheWindow_WithTheBlockersOfEachScope()
    {
        var (context, _) = CreateTestEnvironment();
        var (dept, _, period, manager, staff) = await SeedBaseScenarioAsync(context);
        var other = new Department { Id = Guid.NewGuid(), Code = "OTHER", Name = "Phòng khác", Status = RecordStatus.Active, UpdatedAt = DateTimeOffset.UtcNow };
        context.Departments.Add(other);
        var otherManager = AddEmployeeWithAccount(context, "DM002", other.Id);
        var qa = AddEmployeeWithAccount(context, "QA001", other.Id);
        Grant(context, RoleCodes.DeptManager, manager.Account!.Id, otherManager.Account!.Id);
        Grant(context, RoleCodes.Verifier, qa.Account!.Id);
        await context.SaveChangesAsync();

        var early = new RecordingNotifier();
        Assert.Empty(await CreateServiceAt(context, new DateTimeOffset(2026, 11, 5, 9, 0, 0, TimeSpan.FromHours(7)), early).SendPreCloseRemindersAsync());
        Assert.Empty(early.Drafts);

        // Another SYSTEM_ALERT on the period is not this reminder.
        context.Notifications.Add(new Notification
        {
            RecipientEmployeeId = manager.Id,
            Type = NotificationType.SystemAlert,
            Severity = NotificationSeverity.Normal,
            Title = "Cảnh báo khác",
            RelatedType = NotificationRelatedType.EvaluationPeriod,
            RelatedId = period.Id,
            CreatedAt = DateTimeOffset.UtcNow,
        });
        await context.SaveChangesAsync();

        var notifier = new RecordingNotifier();
        Assert.Equal([period.Id], await CreateServiceAt(context, InsideOctoberWindow, notifier).SendPreCloseRemindersAsync());
        Assert.All(notifier.Drafts, d => Assert.Equal((NotificationType.SystemAlert, NotificationRelatedType.EvaluationPeriod, period.Id),
            (d.Type, d.RelatedType!.Value, d.RelatedId!.Value)));
        Assert.DoesNotContain(notifier.Drafts, d => d.RecipientEmployeeId == staff.Id);
        var own = Assert.Single(notifier.Drafts, d => d.RecipientEmployeeId == manager.Id);
        Assert.Contains($"{dept.Name}: ", own.Body);
        Assert.Contains("người", own.Body);
        Assert.DoesNotMatch("[A-Z]{3,}_[A-Z_]+", own.Body!);
        var foreign = Assert.Single(notifier.Drafts, d => d.RecipientEmployeeId == otherManager.Id);
        Assert.DoesNotContain(dept.Name, foreign.Body);
        Assert.Contains("Không còn vướng mắc.", foreign.Body);
        var verifier = Assert.Single(notifier.Drafts, d => d.RecipientEmployeeId == qa.Id);
        Assert.DoesNotContain(dept.Name, verifier.Body);
        Assert.DoesNotContain(staff.FullName, verifier.Body);

        // The notifier stores what it sends; the next sweep finds the reminder and sends nothing.
        context.Notifications.Add(new Notification
        {
            RecipientEmployeeId = own.RecipientEmployeeId,
            Type = own.Type,
            Severity = own.Severity,
            Title = own.Title,
            RelatedType = own.RelatedType,
            RelatedId = own.RelatedId,
            CreatedAt = DateTimeOffset.UtcNow,
        });
        await context.SaveChangesAsync();
        var again = new RecordingNotifier();
        Assert.Empty(await CreateServiceAt(context, InsideOctoberWindow.AddHours(5), again).SendPreCloseRemindersAsync());
        Assert.Empty(again.Drafts);
    }

    // Review 27: a DM also sees the blockers of their teams, and a long list stays within the notification body limit.
    [Fact]
    public async Task PreCloseReminder_DepartmentManagerSeesTheirTeams_AndALongListIsClamped()
    {
        var (context, _) = CreateTestEnvironment();
        var (dept, position, _, manager, _) = await SeedBaseScenarioAsync(context);
        Grant(context, RoleCodes.DeptManager, manager.Account!.Id);
        for (var i = 0; i < 60; i++)
        {
            var team = new Department
            {
                Id = Guid.NewGuid(),
                Code = $"T{i:00}",
                Name = $"Tổ có tên dài để kiểm giới hạn nội dung số {i:00}",
                ParentDepartmentId = dept.Id,
                LevelType = DepartmentLevelType.Team,
                Status = RecordStatus.Active,
                UpdatedAt = DateTimeOffset.UtcNow,
            };
            context.Departments.Add(team);
            AddEmployeeWithAccount(context, $"TV{i:00}", team.Id).JobPositionId = position.Id;
        }

        await context.SaveChangesAsync();

        var notifier = new RecordingNotifier();
        await CreateServiceAt(context, InsideOctoberWindow, notifier).SendPreCloseRemindersAsync();
        var draft = Assert.Single(notifier.Drafts, d => d.RecipientEmployeeId == manager.Id);
        Assert.Contains("Tổ có tên dài để kiểm giới hạn nội dung số 00", draft.Body);
        Assert.True(draft.Body!.Length <= 2000);
    }

    private static Employee AddEmployeeWithAccount(AppDbContext context, string code, Guid departmentId)
    {
        var employee = new Employee
        {
            Id = Guid.NewGuid(),
            EmployeeCode = code,
            FullName = code,
            Email = $"{code}@progest.local",
            DepartmentId = departmentId,
            Status = EmployeeStatus.Active,
            LastSyncAt = DateTimeOffset.UtcNow,
            UpdatedAt = DateTimeOffset.UtcNow,
        };
        employee.Account = new Account
        {
            Id = Guid.NewGuid(),
            EmployeeId = employee.Id,
            Username = employee.Email,
            PasswordHash = "hash",
            LastSyncAt = DateTimeOffset.UtcNow,
            UpdatedAt = DateTimeOffset.UtcNow,
        };
        context.Employees.Add(employee);
        context.Accounts.Add(employee.Account);
        return employee;
    }

    private static void Grant(AppDbContext context, string roleCode, params Guid[] accountIds)
    {
        var role = context.Roles.Local.FirstOrDefault(r => r.Code == roleCode)
            ?? context.Roles.Add(new Role { Id = Guid.NewGuid(), Code = roleCode, Name = roleCode, Status = RecordStatus.Active, UpdatedAt = DateTimeOffset.UtcNow }).Entity;
        context.UserRoles.AddRange(accountIds.Select(id => new UserRole { Id = Guid.NewGuid(), AccountId = id, RoleId = role.Id, UpdatedAt = DateTimeOffset.UtcNow }));
    }

    // N13: autoLockAt of 2027-01 is 12/02/2027 17:00 +07. One second before it the period is open; at 17:00 the sweep locks
    // it. The same moments written in UTC give the same answer, whatever the machine's time zone.
    [Theory]
    [InlineData(7)]
    [InlineData(0)]
    public async Task N13_TheLastSecondBeforeSeventeen_IsOpen_AndSeventeenLocks(int offsetHours)
    {
        var (context, _) = CreateTestEnvironment();
        var (_, position, october, _, staff) = await SeedBaseScenarioAsync(context);
        october.Status = PeriodStatus.Locked;
        var january = MonthPeriod("2027-01", new DateOnly(2027, 1, 1), new DateOnly(2027, 1, 31));
        context.EvaluationPeriods.Add(january);
        await context.SaveChangesAsync();
        var published = await AddEvaluationAsync(context, staff, january, position, 90m, PerformanceEvaluationStatus.Final);
        published.SnapshotJson = PublishedSnapshot;
        await context.SaveChangesAsync();
        var offset = TimeSpan.FromHours(offsetHours);
        var lastSecond = new DateTimeOffset(2027, 2, 12, 10, 0, 0, TimeSpan.Zero).AddSeconds(-1).ToOffset(offset);
        var seventeen = new DateTimeOffset(2027, 2, 12, 10, 0, 0, TimeSpan.Zero).ToOffset(offset);

        Assert.Equal(new DateTimeOffset(2027, 2, 12, 17, 0, 0, TimeSpan.FromHours(7)), PeriodLockGuard.AutoLockAt(january, 12, 17));
        Assert.Empty(await LockDueAsync(context, lastSecond));
        var open = await context.EvaluationPeriods.AsNoTracking().SingleAsync(p => p.Id == january.Id);
        Assert.Equal(PeriodStatus.Open, open.Status);
        Assert.DoesNotContain("lockedBy", open.RankingPolicySnapshotJson ?? string.Empty, StringComparison.Ordinal);
        Assert.False(PeriodLockGuard.IsOverdue(open, lastSecond, 12, 17));

        Assert.Equal([january.Id], await LockDueAsync(context, seventeen));
        var locked = await context.EvaluationPeriods.AsNoTracking().SingleAsync(p => p.Id == january.Id);
        Assert.Equal(PeriodStatus.Locked, locked.Status);
        Assert.Contains("\"lockedBy\":\"SYSTEM\"", locked.RankingPolicySnapshotJson, StringComparison.Ordinal);
        Assert.Contains("\"lockedAt\":\"2027-02-12T10:00:00", locked.RankingPolicySnapshotJson, StringComparison.Ordinal);
        Assert.True(PeriodLockGuard.IsOverdue(locked, seventeen, 12, 17));
    }

    // N20: under a fixed business date of 18/01/2027 the machine clock does not matter. On 22/12/2026 or on 20/02/2027 the
    // sweep locks the 17 periods of 2026 and leaves 2027-01 open; a risk event on 18/01 is taken and 19/01 is in the future.
    // M12: the personal page shows the very deadline filing enforces (AppealWindow), in business time.
    [Theory]
    [InlineData(18, true)]
    [InlineData(20, false)]
    public async Task M12_ThePersonalPageShowsTheDeadlineFilingEnforces(int businessDay, bool open)
    {
        var clock = new BusinessClockTimeProvider(new DateOnly(2027, 1, businessDay));
        var (context, _) = CreateTestEnvironment();
        var (_, position, _, _, staff) = await SeedBaseScenarioAsync(context);
        var january = MonthPeriod("2027-01", new DateOnly(2027, 1, 1), new DateOnly(2027, 1, 31));
        context.EvaluationPeriods.Add(january);
        await context.SaveChangesAsync();
        var evaluation = await AddEvaluationAsync(context, staff, january, position, 90m, PerformanceEvaluationStatus.Calculated);
        evaluation.NumbersPublishedAt = new DateTimeOffset(2027, 1, 12, 9, 0, 0, TimeSpan.FromHours(7));
        await context.SaveChangesAsync();

        var view = await CreateServiceAt(context, clock.GetUtcNow(), customParams: new G54.BLL.Common.SystemParametersOptions { AppealWindowDays = 7 }, clock: clock).GetPersonalEvaluationAsync(january.Id, staff.Account!.Id);

        var deadline = AppealWindow.Deadline(evaluation, 7);
        Assert.Equal(open, !AppealWindow.IsExpired(evaluation, 7, clock.GetBusinessNow()));
        Assert.Equal(open, view.CanAppeal);
        Assert.Equal(open ? deadline.ToOffset(TimeSpan.FromHours(7)).ToString("HH:mm dd/MM/yyyy", System.Globalization.CultureInfo.InvariantCulture) : "—", view.AppealDeadlineText);
    }

    [Theory]
    [InlineData("2026-12-22T10:00:00+07:00")]
    [InlineData("2027-02-20T10:00:00+07:00")]
    public async Task N20_TheSameBusinessDate_WhateverTheMachineClock(string machine)
    {
        var machineNow = DateTimeOffset.Parse(machine, System.Globalization.CultureInfo.InvariantCulture);
        var clock = new BusinessClockTimeProvider(new DateOnly(2027, 1, 18), new FixedTimeProvider(machineNow));
        var (context, _) = CreateTestEnvironment();
        var (_, position, october, manager, staff) = await SeedBaseScenarioAsync(context);
        var year2026 = new List<EvaluationPeriod> { october };
        for (var month = 1; month <= 12; month++)
        {
            if (month != october.StartDate.Month)
            {
                var start = new DateOnly(2026, month, 1);
                year2026.Add(MonthPeriod($"2026-{month:00}", start, start.AddMonths(1).AddDays(-1)));
            }
        }

        for (var quarter = 0; quarter < 4; quarter++)
        {
            var start = new DateOnly(2026, quarter * 3 + 1, 1);
            var q = MonthPeriod($"2026-Q{quarter + 1}", start, start.AddMonths(3).AddDays(-1));
            q.PeriodType = PeriodType.Quarter;
            year2026.Add(q);
        }

        var year = MonthPeriod("2026", new DateOnly(2026, 1, 1), new DateOnly(2026, 12, 31));
        year.PeriodType = PeriodType.Year;
        year2026.Add(year);
        var january = MonthPeriod("2027-01", new DateOnly(2027, 1, 1), new DateOnly(2027, 1, 31));
        context.EvaluationPeriods.AddRange(year2026.Where(p => p.Id != october.Id));
        context.EvaluationPeriods.Add(january);
        context.Works.Add(new Work
        {
            Id = Guid.NewGuid(),
            Code = "TSK-N20",
            Title = "Công việc N20",
            AssigneeEmployeeId = staff.Id,
            CreatedBy = manager.Id,
            Status = WorkStatus.InProgress,
            Priority = WorkPriority.Medium,
            AssignedAt = machineNow,
            UpdatedAt = machineNow,
        });
        await context.SaveChangesAsync();
        var published = await AddEvaluationAsync(context, staff, january, position, 90m, PerformanceEvaluationStatus.Calculated);
        published.NumbersPublishedAt = new DateTimeOffset(2027, 1, 10, 9, 0, 0, TimeSpan.FromHours(7));
        await context.SaveChangesAsync();

        Assert.Equal(new DateOnly(2027, 1, 18), clock.GetBusinessToday());
        Assert.Equal(new DateTimeOffset(2027, 1, 18, 10, 0, 0, TimeSpan.FromHours(7)), clock.GetBusinessNow());
        Assert.Equal(machineNow, clock.GetUtcNow());

        var service = CreateServiceAt(context, machineNow, clock: clock);
        var first = await service.LockDuePeriodsAsync();
        Assert.Equal(17, first.Count);
        Assert.Equal(year2026.Select(p => p.Id).Order(), first.Order());
        Assert.Empty(await service.LockDuePeriodsAsync());
        Assert.Equal(PeriodStatus.Open, (await context.EvaluationPeriods.AsNoTracking().SingleAsync(p => p.Id == january.Id)).Status);

        // Appeal deadline: 10/01 09:00 + 7 days = 17/01 09:00, already past on business day 18/01 whatever the machine says.
        Assert.Equal(new DateTimeOffset(2027, 1, 17, 9, 0, 0, TimeSpan.FromHours(7)), AppealWindow.Deadline(published, 7));
        Assert.True(AppealWindow.IsExpired(published, 7, clock.GetBusinessNow()));

        // The personal page opens January 2027 (the business month), and shows the appeal closed as filing enforces it.
        var view = await service.GetPersonalEvaluationAsync(null, staff.Account!.Id);
        Assert.Equal(january.Id, view.PeriodId);
        Assert.False(view.CanAppeal);

        var risks = new RiskEventService(context, NullLogger<RiskEventService>.Instance, clock);
        var today = RiskEventRequest(staff.Id, new DateTimeOffset(2027, 1, 18, 8, 0, 0, TimeSpan.FromHours(7)));
        var tomorrow = RiskEventRequest(staff.Id, new DateTimeOffset(2027, 1, 19, 8, 0, 0, TimeSpan.FromHours(7)));
        Assert.Equal("OPEN", (await risks.CreateAsync(today, manager.Account!.Id)).Status);
        await Assert.ThrowsAsync<ValidationException>(() => risks.CreateAsync(tomorrow, manager.Account!.Id));
    }

    private static G54.BLL.Dtos.RiskEvent.CreateRiskEventRequestDto RiskEventRequest(Guid employeeId, DateTimeOffset occurredAt) =>
        new()
        {
            EmployeeId = employeeId,
            EventType = "COMPLIANCE",
            Description = "Thiếu chữ ký",
            Severity = "LOW",
            OccurredAt = occurredAt,
            WorkCode = "TSK-N20",
        };
}
