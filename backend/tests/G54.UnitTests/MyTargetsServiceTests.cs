using System.Globalization;
using G54.BLL.Common;
using G54.BLL.Common.Constants;
using G54.BLL.Common.Exceptions;
using G54.BLL.Common.Extensions;
using G54.BLL.Dtos.TargetAllocation;
using G54.BLL.Services;
using G54.DAL;
using G54.DAL.Entities;
using G54.DAL.Uow;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.Options;

namespace G54.UnitTests;

public sealed class MyTargetsServiceTests
{
    private sealed record Fixture(
        AppDbContext Db,
        MyTargetsService Service,
        Guid EmployeeId,
        Guid ManagerId,
        Guid DepartmentId,
        Guid KpiId,
        int Year,
        Guid YearRowId,
        Guid TargetAssignmentFeedbackOwnerId);

    private static async Task<Fixture> CreateAsync(KpiAggregationType aggregation = KpiAggregationType.Sum)
    {
        var options = new DbContextOptionsBuilder<AppDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .ConfigureWarnings(w => w.Ignore(InMemoryEventId.TransactionIgnoredWarning))
            .Options;
        var db = new AppDbContext(options);

        var department = new Department { Id = Guid.NewGuid(), Code = "DEPT", Name = "Dept", LevelType = DepartmentLevelType.Department };
        var jobPosition = new JobPosition { Id = Guid.NewGuid(), Code = "JP", Title = "JP" };
        var employee = new Employee
        {
            Id = Guid.NewGuid(),
            EmployeeCode = "E1",
            FullName = "Employee One",
            Email = "e1@test.local",
            DepartmentId = department.Id,
            JobPositionId = jobPosition.Id,
            Status = EmployeeStatus.Active
        };
        var manager = new Employee
        {
            Id = Guid.NewGuid(),
            EmployeeCode = "M1",
            FullName = "Manager One",
            Email = "m1@test.local",
            DepartmentId = department.Id,
            JobPositionId = jobPosition.Id,
            Status = EmployeeStatus.Active
        };

        var group = new KpiGroup { Id = Guid.NewGuid(), Code = "G", Name = "Group" };
        var kpi = new KpiDefinition
        {
            Id = Guid.NewGuid(),
            KpiGroupId = group.Id,
            Code = "KPI_1",
            Name = "KPI One",
            Unit = "VND",
            AggregationType = aggregation,
            Direction = KpiDirection.HigherBetter,
            Status = KpiStatus.Active
        };

        var year = 2027;
        var yearPeriod = new EvaluationPeriod { Id = Guid.NewGuid(), Code = $"{year}", Name = $"Năm {year}", PeriodType = PeriodType.Year, StartDate = new DateOnly(year, 1, 1), EndDate = new DateOnly(year, 12, 31), Status = PeriodStatus.Open };
        var q1 = new EvaluationPeriod { Id = Guid.NewGuid(), Code = $"{year}-Q1", Name = "Q1", PeriodType = PeriodType.Quarter, ParentPeriodId = yearPeriod.Id, StartDate = new DateOnly(year, 1, 1), EndDate = new DateOnly(year, 3, 31), Status = PeriodStatus.Open };
        var q2 = new EvaluationPeriod { Id = Guid.NewGuid(), Code = $"{year}-Q2", Name = "Q2", PeriodType = PeriodType.Quarter, ParentPeriodId = yearPeriod.Id, StartDate = new DateOnly(year, 4, 1), EndDate = new DateOnly(year, 6, 30), Status = PeriodStatus.Open };
        var q3 = new EvaluationPeriod { Id = Guid.NewGuid(), Code = $"{year}-Q3", Name = "Q3", PeriodType = PeriodType.Quarter, ParentPeriodId = yearPeriod.Id, StartDate = new DateOnly(year, 7, 1), EndDate = new DateOnly(year, 9, 30), Status = PeriodStatus.Open };
        var q4 = new EvaluationPeriod { Id = Guid.NewGuid(), Code = $"{year}-Q4", Name = "Q4", PeriodType = PeriodType.Quarter, ParentPeriodId = yearPeriod.Id, StartDate = new DateOnly(year, 10, 1), EndDate = new DateOnly(year, 12, 31), Status = PeriodStatus.Open };

        var yearRow = new TargetAssignment
        {
            Id = Guid.NewGuid(),
            KpiDefinitionId = kpi.Id,
            EmployeeId = employee.Id,
            EvaluationPeriodId = yearPeriod.Id,
            SplitDimension = TargetSplitDimension.Org,
            TargetValue = 100m,
            Status = TargetAssignmentStatus.Active,
            ApprovedAt = DateTimeOffset.UtcNow,
            EffectiveFrom = yearPeriod.StartDate
        };
        var quarterRows = new[] { q1, q2, q3, q4 }.Select((q, i) => new TargetAssignment
        {
            Id = Guid.NewGuid(),
            KpiDefinitionId = kpi.Id,
            EmployeeId = employee.Id,
            EvaluationPeriodId = q.Id,
            ParentAssignmentId = yearRow.Id,
            SplitDimension = TargetSplitDimension.Period,
            TargetValue = 25m,
            Status = TargetAssignmentStatus.Active,
            ApprovedAt = DateTimeOffset.UtcNow,
            EffectiveFrom = q.StartDate
        }).ToList();

        db.Departments.Add(department);
        db.JobPositions.Add(jobPosition);
        db.Employees.AddRange(employee, manager);
        db.KpiGroups.Add(group);
        db.KpiDefinitions.Add(kpi);
        db.EvaluationPeriods.AddRange(yearPeriod, q1, q2, q3, q4);
        db.TargetAssignments.Add(yearRow);
        db.TargetAssignments.AddRange(quarterRows);
        await db.SaveChangesAsync();

        var uow = new UnitOfWork(db);
        var permissions = new AllocationPermissions(admin: true);
        var changeLog = new TargetChangeLogService(db, TimeProvider.System);
        var service = new MyTargetsService(uow, permissions, changeLog, TimeProvider.System, new WeekdayWorkingDayCalendar(), Options.Create(new SystemParametersOptions()), new RecordingNotifier());

        return new Fixture(db, service, employee.Id, manager.Id, department.Id, kpi.Id, year, yearRow.Id, employee.Id);
    }

    [Fact]
    public async Task GetMyTargets_ReturnsYearAndQuarters()
    {
        var f = await CreateAsync();

        var result = await f.Service.GetMyTargetsAsync(f.EmployeeId, f.Year, CancellationToken.None);

        Assert.Equal(f.Year, result.Year);
        Assert.Single(result.Kpis);
        var row = result.Kpis[0];
        Assert.Equal(100m, row.Year);
        Assert.Equal(25m, row.Q1);
        Assert.Equal(25m, row.Q4);
        Assert.False(row.Changed);
        Assert.Equal(EmployeeTargetAckStatus.Pending, result.AckStatus);
    }

    [Fact]
    public async Task GetMyTargets_ReflectsChangeLogAsChanged()
    {
        var f = await CreateAsync();
        await f.Service.GetProgressAsync(f.EmployeeId, f.Year, null, CancellationToken.None); // warm path, no-op assertion
        var changeLog = new TargetChangeLogService(f.Db, TimeProvider.System);
        await changeLog.LogAsync(
            f.ManagerId, TargetChangeLogAction.Adjust, tier: 3, kpiId: f.KpiId, unit: "VND", period: "YEAR",
            oldValue: 100m, newValue: 120m, basis: "MANUAL", employeeId: f.EmployeeId, departmentId: f.DepartmentId, year: f.Year);

        var result = await f.Service.GetMyTargetsAsync(f.EmployeeId, f.Year, CancellationToken.None);

        var row = Assert.Single(result.Kpis);
        Assert.True(row.Changed);
        Assert.Equal(100m, row.ChangedOldValue);
        Assert.Equal(120m, row.ChangedNewValue);
    }

    [Fact]
    public async Task Confirm_FirstTime_SetsConfirmed()
    {
        var f = await CreateAsync();

        var result = await f.Service.ConfirmAsync(f.EmployeeId, f.Year, CancellationToken.None);

        Assert.Equal(EmployeeTargetAckStatus.Confirmed, result.AckStatus);
        var ack = await f.Db.EmployeeTargetAcks.AsNoTracking().SingleAsync(a => a.EmployeeId == f.EmployeeId && a.Year == f.Year);
        Assert.Equal(EmployeeTargetAckStatus.Confirmed, ack.Status);
        Assert.NotNull(ack.ConfirmedAt);
    }

    [Fact]
    public async Task Confirm_AlreadyConfirmed_ThrowsConflict()
    {
        var f = await CreateAsync();
        await f.Service.ConfirmAsync(f.EmployeeId, f.Year, CancellationToken.None);

        var ex = await Assert.ThrowsAsync<ConflictException>(
            () => f.Service.ConfirmAsync(f.EmployeeId, f.Year, CancellationToken.None));

        Assert.Equal(ErrorCodes.TargetAckInvalidState, ex.ErrorCode);
    }

    [Fact]
    public async Task SubmitFeedback_ReasonTooLong_ThrowsMaxLengthExceeded()
    {
        var f = await CreateAsync();
        var request = new SubmitTargetFeedbackRequest(f.KpiId, new string('x', 501), null, null, null, null, null);

        var ex = await Assert.ThrowsAsync<BusinessRuleException>(
            () => f.Service.SubmitFeedbackAsync(f.EmployeeId, f.Year, request, CancellationToken.None));

        Assert.Equal(ErrorCodes.MaxLengthExceeded, ex.ErrorCode);
    }

    [Fact]
    public async Task SubmitFeedback_CumulativeProposalSumMismatch_Throws422()
    {
        var f = await CreateAsync(KpiAggregationType.Sum);
        var request = new SubmitTargetFeedbackRequest(f.KpiId, "Đề xuất tăng", 120m, 25m, 25m, 25m, 25m); // sums to 100, not 120

        var ex = await Assert.ThrowsAsync<BusinessRuleException>(
            () => f.Service.SubmitFeedbackAsync(f.EmployeeId, f.Year, request, CancellationToken.None));

        Assert.Equal(ErrorCodes.TargetFeedbackProposedSumMismatch, ex.ErrorCode);
        Assert.Equal(422, ex.StatusCode);
    }

    [Fact]
    public async Task SubmitFeedback_Valid_PersistsAndLogsChange()
    {
        var f = await CreateAsync();
        var request = new SubmitTargetFeedbackRequest(f.KpiId, "Đề xuất tăng chỉ tiêu quý 4", 120m, 25m, 25m, 25m, 45m);

        var result = await f.Service.SubmitFeedbackAsync(f.EmployeeId, f.Year, request, CancellationToken.None);

        Assert.Equal(120m, result.ProposedYear);
        Assert.Equal("Đề xuất tăng chỉ tiêu quý 4", result.Reason);
        Assert.Null(result.Reply);

        var feedback = await f.Db.TargetAssignmentFeedbacks.AsNoTracking().SingleAsync();
        Assert.Equal(f.EmployeeId, feedback.EmployeeId);

        var changeLog = new TargetChangeLogService(f.Db, TimeProvider.System);
        var logs = await changeLog.GetByEmployeeYearAsync(f.EmployeeId, f.Year, CancellationToken.None);
        Assert.Contains(logs, l => l.Action == TargetChangeLogAction.Feedback);
    }

    [Fact]
    public async Task ReplyFeedback_OutOfScopeManager_ThrowsForbidden()
    {
        var f = await CreateAsync();
        var request = new SubmitTargetFeedbackRequest(f.KpiId, "Đề xuất tăng", null, null, null, null, null);
        var feedback = await f.Service.SubmitFeedbackAsync(f.EmployeeId, f.Year, request, CancellationToken.None);

        var restrictedUow = new UnitOfWork(f.Db);
        var restrictedPermissions = new AllocationPermissions(admin: false);
        var restrictedChangeLog = new TargetChangeLogService(f.Db, TimeProvider.System);
        var restrictedService = new MyTargetsService(restrictedUow, restrictedPermissions, restrictedChangeLog, TimeProvider.System, new WeekdayWorkingDayCalendar(), Options.Create(new SystemParametersOptions()), new RecordingNotifier());
        var outsiderId = Guid.NewGuid();

        await Assert.ThrowsAsync<ForbiddenException>(() => restrictedService.ReplyFeedbackAsync(
            outsiderId, feedback.Id, new ReplyTargetFeedbackRequest("Đã ghi nhận."), CancellationToken.None));
    }

    [Fact]
    public async Task GetChangeLog_Self_WithoutManagePermission_ReturnsEntries()
    {
        var f = await CreateAsync();
        await new TargetChangeLogService(f.Db, TimeProvider.System).LogAsync(
            f.ManagerId, TargetChangeLogAction.Adjust, tier: 3, kpiId: f.KpiId, unit: "VND", period: "YEAR",
            oldValue: 100m, newValue: 120m, basis: "MANUAL", employeeId: f.EmployeeId, departmentId: f.DepartmentId, year: f.Year);
        var employeeService = new MyTargetsService(new UnitOfWork(f.Db), new AllocationPermissions(admin: false),
            new TargetChangeLogService(f.Db, TimeProvider.System), TimeProvider.System, new WeekdayWorkingDayCalendar(), Options.Create(new SystemParametersOptions()), new RecordingNotifier());

        var result = await employeeService.GetChangeLogAsync(f.EmployeeId, f.Year, f.EmployeeId, null, CancellationToken.None);

        Assert.Single(result);
    }

    [Fact]
    public async Task GetChangeLog_SameDepartmentColleagueWithoutManagePermission_ThrowsForbidden()
    {
        var f = await CreateAsync();
        var colleagueService = new MyTargetsService(new UnitOfWork(f.Db), new AllocationPermissions(admin: false),
            new TargetChangeLogService(f.Db, TimeProvider.System), TimeProvider.System, new WeekdayWorkingDayCalendar(), Options.Create(new SystemParametersOptions()), new RecordingNotifier());

        await Assert.ThrowsAsync<ForbiddenException>(() => colleagueService.GetChangeLogAsync(
            f.ManagerId, f.Year, f.EmployeeId, null, CancellationToken.None));
    }

    [Fact]
    public async Task ReplyFeedback_InScope_SetsReply()
    {
        var f = await CreateAsync();
        var request = new SubmitTargetFeedbackRequest(f.KpiId, "Đề xuất tăng", null, null, null, null, null);
        var feedback = await f.Service.SubmitFeedbackAsync(f.EmployeeId, f.Year, request, CancellationToken.None);

        var result = await f.Service.ReplyFeedbackAsync(
            f.ManagerId, feedback.Id, new ReplyTargetFeedbackRequest("Đã ghi nhận, sẽ xem xét."), CancellationToken.None);

        Assert.Equal("Đã ghi nhận, sẽ xem xét.", result.Reply);
        Assert.Equal((await f.Db.Employees.FindAsync(f.ManagerId))!.FullName, result.RepliedByName);
        Assert.NotNull(result.RepliedAt);
    }

    [Fact]
    public async Task GetProgress_Year_ComputesAchievedAndPace()
    {
        var f = await CreateAsync();
        f.Db.ActualProgresses.Add(new ActualProgress
        {
            Id = Guid.NewGuid(),
            TargetAssignmentId = f.YearRowId,
            ProgressDate = new DateOnly(f.Year, 2, 1),
            Value = 40m,
            Status = ActualProgressStatus.Valid,
            UpdatedAt = DateTimeOffset.UtcNow
        });
        await f.Db.SaveChangesAsync();

        var result = await f.Service.GetProgressAsync(f.EmployeeId, f.Year, "YEAR", CancellationToken.None);

        var row = Assert.Single(result.Kpis);
        Assert.Equal(40m, row.Progress.Achieved);
        Assert.Equal(100m, row.Progress.Target);
        Assert.Equal(0, row.Progress.InReviewCount);
    }

    // Refactor 3.3: a period starts at 00:00 Vietnam time and ends before 00:00 of the day after it.
    [Theory]
    [InlineData("2027-01-01T00:00:00+07:00", true)]
    [InlineData("2027-01-01T06:59:00+07:00", true)]
    [InlineData("2027-01-01T07:00:00+07:00", true)]
    [InlineData("2027-04-01T00:00:00+07:00", false)]
    [InlineData("2027-04-01T06:59:00+07:00", false)]
    [InlineData("2027-04-01T07:00:00+07:00", false)]
    public async Task GetProgress_InReviewCount_UsesVietnameseDays(string createdAt, bool inPeriod)
    {
        var f = await CreateAsync();
        var workType = new WorkType { Id = Guid.NewGuid(), Code = "WT", Name = "WT" };
        var work = new Work { Id = Guid.NewGuid(), Code = "WK", Title = "WK", AssigneeEmployeeId = f.EmployeeId, WorkTypeId = workType.Id };
        f.Db.AddRange(workType, work,
            new WorkTypeKpi { Id = Guid.NewGuid(), WorkTypeId = workType.Id, KpiDefinitionId = f.KpiId },
            new WorkTransaction
            {
                Id = Guid.NewGuid(),
                WorkId = work.Id,
                TransactionCode = "TX",
                Status = WorkTransactionStatus.InReview,
                CreatedAt = DateTimeOffset.Parse(createdAt, CultureInfo.InvariantCulture),
            });
        await f.Db.SaveChangesAsync();

        var result = await f.Service.GetProgressAsync(f.EmployeeId, f.Year, "Q1", CancellationToken.None);

        Assert.Equal(inPeriod ? 1 : 0, Assert.Single(result.Kpis).Progress.InReviewCount);
    }

    // Phase 6: pace of a quarter from the month plans, at the last closed working day (TC-X02, TC-D04).
    [Fact]
    public async Task Progress_ComparesClosedDaysWithTheMonthPlans()
    {
        var f = await CreateAsync();
        var quarter = await f.Db.EvaluationPeriods.SingleAsync(p => p.Code == $"{f.Year}-Q1");
        (await f.Db.TargetAssignments.SingleAsync(t => t.EvaluationPeriodId == quarter.Id)).TargetValue = 100m;
        AddMonth(1, 30m);
        AddMonth(3, 46m);
        AddProgress(new DateOnly(f.Year, 1, 20), 60m);
        // Wednesday 17 March 2027: 12 of 23 working days are closed.
        var today = new DateOnly(f.Year, 3, 17);
        AddProgress(today, 10m);
        f.Db.Add(new ImportBatch
        {
            Id = Guid.NewGuid(),
            FileType = ImportFileType.Transaction,
            FileName = "q1.xlsx",
            ImportedAt = DateTimeOffset.UtcNow,
            DataCompleteThrough = new DateOnly(f.Year, 3, 31),
            CoveredDepartmentId = f.DepartmentId,
        });
        await f.Db.SaveChangesAsync();

        // February has no plan: the expected value is unknown, not smaller.
        var row = await Row("Q1", today);
        Assert.Equal(("UNCLASSIFIED", "NO_PLAN", null), (row.PaceStatus, row.StatusReason, row.ExpectedPacePercent));

        AddMonth(2, 24m);
        await f.Db.SaveChangesAsync();
        // E = 30 + 24 + 46 x 12/23 = 78; closed 60 gives 76.92%. Today's 10 only shows in the total.
        row = await Row("Q1", today);
        Assert.Equal(("AT_RISK", 78m, 76.92m, 70m, 70m),
            (row.PaceStatus, row.ExpectedPacePercent!.Value, row.AdherenceRate!.Value, row.Achieved!.Value, row.AchievedPercent!.Value));

        Assert.Equal("NOT_MET", (await Row("Q1", new DateOnly(f.Year, 4, 1))).PaceStatus);
        Assert.Equal("NOT_STARTED", (await Row("Q2", today)).PaceStatus);
        // The core banking file for April has not been confirmed: nothing recorded is not a zero.
        var empty = await Row("Q2", new DateOnly(f.Year, 4, 10));
        Assert.Equal(("NO_DATA", null, null), (empty.PaceStatus, empty.Achieved, empty.AchievedPercent));

        void AddMonth(int month, decimal target)
        {
            var period = new EvaluationPeriod
            {
                Id = Guid.NewGuid(),
                Code = $"{f.Year}-{month:00}",
                Name = "M",
                PeriodType = PeriodType.Month,
                ParentPeriodId = quarter.Id,
                StartDate = new DateOnly(f.Year, month, 1),
                EndDate = new DateOnly(f.Year, month, 1).AddMonths(1).AddDays(-1),
            };
            f.Db.AddRange(period, new TargetAssignment
            {
                Id = Guid.NewGuid(),
                KpiDefinitionId = f.KpiId,
                EmployeeId = f.EmployeeId,
                EvaluationPeriodId = period.Id,
                TargetValue = target,
                Status = TargetAssignmentStatus.Active,
                EffectiveFrom = period.StartDate,
            });
        }

        void AddProgress(DateOnly date, decimal value) => f.Db.ActualProgresses.Add(new ActualProgress
        {
            Id = Guid.NewGuid(),
            TargetAssignmentId = f.YearRowId,
            ProgressDate = date,
            Value = value,
            Status = ActualProgressStatus.Valid,
            UpdatedAt = DateTimeOffset.UtcNow,
        });

        Task<MyTargetsProgressQuarterDto> Row(string period, DateOnly date) => ProgressAsync(f, period, date);
    }

    // Phase 6: a balance is judged on its growth over the viewed period, on the path of the current month (INT-03).
    [Fact]
    public async Task Progress_OfABalance_UsesThePlanAtTheStartOfThePeriod()
    {
        var f = await CreateAsync(KpiAggregationType.Balance);
        var quarter = await f.Db.EvaluationPeriods.SingleAsync(p => p.Code == $"{f.Year}-Q1");
        (await f.Db.TargetAssignments.SingleAsync(t => t.EvaluationPeriodId == quarter.Id)).TargetValue = 858.9m;
        // Monday 15 February 2027: 10 of 20 working days are closed.
        var today = new DateOnly(f.Year, 2, 15);
        foreach (var (start, target) in new[] { (new DateOnly(f.Year - 1, 12, 1), 840m), (new DateOnly(f.Year, 1, 1), 846m), (new DateOnly(f.Year, 2, 1), 849m) })
        {
            var period = new EvaluationPeriod
            {
                Id = Guid.NewGuid(),
                Code = $"{start:yyyy-MM}",
                Name = "M",
                PeriodType = PeriodType.Month,
                StartDate = start,
                EndDate = start.AddMonths(1).AddDays(-1),
            };
            f.Db.AddRange(period, new TargetAssignment
            {
                Id = Guid.NewGuid(),
                KpiDefinitionId = f.KpiId,
                EmployeeId = f.EmployeeId,
                EvaluationPeriodId = period.Id,
                TargetValue = target,
                Status = TargetAssignmentStatus.Active,
                EffectiveFrom = start,
            });
        }

        f.Db.KpiBalanceSnapshots.Add(new KpiBalanceSnapshot
        {
            Id = Guid.NewGuid(),
            EmployeeId = f.EmployeeId,
            KpiDefinitionId = f.KpiId,
            BusinessDate = today.AddDays(-1),
            BalanceValue = 846m,
            Revision = 1,
            SourceReference = "test",
        });
        await f.Db.SaveChangesAsync();

        var row = await ProgressAsync(f, "Q1", today);
        Assert.Equal(("AT_RISK", 80m, 858.9m, 846m), (row.PaceStatus, row.AdherenceRate!.Value, row.Target, row.Achieved!.Value));
        Assert.Null(row.ExpectedPacePercent);
    }

    /// <summary>The 2027 sample keeps a balance as one tree per quarter; a month without a number of its own has its quarter's, not the year's.</summary>
    [Fact]
    public async Task ABalance_ShowsItsQuarters_WhicheverRowTheyHangFrom()
    {
        var f = await CreateAsync(KpiAggregationType.Balance);
        foreach (var row in await f.Db.TargetAssignments.Where(t => t.EvaluationPeriod.PeriodType == PeriodType.Quarter).ToListAsync())
        {
            (row.ParentAssignmentId, row.SplitDimension) = (Guid.NewGuid(), TargetSplitDimension.Org);
        }

        f.Db.Add(new EvaluationPeriod
        {
            Id = Guid.NewGuid(),
            Code = $"{f.Year}-05",
            Name = "T5",
            PeriodType = PeriodType.Month,
            StartDate = new DateOnly(f.Year, 5, 1),
            EndDate = new DateOnly(f.Year, 5, 31),
        });
        await f.Db.SaveChangesAsync();

        var kpi = Assert.Single((await f.Service.GetMyTargetsAsync(f.EmployeeId, f.Year, CancellationToken.None)).Kpis);
        Assert.Equal((100m, 25m, 25m), (kpi.Year, kpi.Q1, kpi.Q4));
        Assert.Equal(25m, (await ProgressAsync(f, $"{f.Year}-05", new DateOnly(f.Year, 2, 15))).Target);
    }

    private static async Task<MyTargetsProgressQuarterDto> ProgressAsync(Fixture f, string period, DateOnly today)
    {
        var clock = new BusinessClockTimeProvider(today);
        var service = new MyTargetsService(new UnitOfWork(f.Db), new AllocationPermissions(admin: true),
            new TargetChangeLogService(f.Db, clock), clock, new WeekdayWorkingDayCalendar(), Options.Create(new SystemParametersOptions()), new RecordingNotifier());
        return Assert.Single((await service.GetProgressAsync(f.EmployeeId, f.Year, period, CancellationToken.None)).Kpis).Progress;
    }

    // KPI-CALC Phase 4D: My Targets shows the same Actual as the department and evaluation screens.
    [Theory]
    [InlineData(KpiAggregationType.Avg, 900, 10, 100, 2, 83.33)]
    [InlineData(KpiAggregationType.Ratio, 30, 40, 18, 20, 80)]
    [InlineData(KpiAggregationType.NoAggregation, 790, null, 800, null, 800)]
    [InlineData(KpiAggregationType.Sum, -30, null, 50, null, 20)]
    public async Task Actual_FollowsTheAggregationType_ThisYearAndLastYear(
        KpiAggregationType type, int value1, int? count1, int value2, int? count2, double expected)
    {
        var f = await CreateAsync(type);
        (await f.Db.KpiDefinitions.SingleAsync()).Unit = "%";
        var last = new EvaluationPeriod
        {
            Id = Guid.NewGuid(),
            Code = $"{f.Year - 1}",
            Name = "Năm trước",
            PeriodType = PeriodType.Year,
            StartDate = new DateOnly(f.Year - 1, 1, 1),
            EndDate = new DateOnly(f.Year - 1, 12, 31),
            Status = PeriodStatus.Closed,
        };
        f.Db.EvaluationPeriods.Add(last);
        foreach (var year in new[] { f.Year, f.Year - 1 })
        {
            f.Db.ActualProgresses.AddRange(Reading(year, 1, value1, count1), Reading(year, 2, value2, count2));
        }

        await f.Db.SaveChangesAsync();

        var progress = await f.Service.GetProgressAsync(f.EmployeeId, f.Year, "Q1", CancellationToken.None);
        Assert.Equal((decimal)expected, Assert.Single(progress.Kpis).Progress.Achieved);
        var targets = await f.Service.GetMyTargetsAsync(f.EmployeeId, f.Year, CancellationToken.None);
        Assert.Equal((decimal)expected, Assert.Single(targets.Kpis).PreviousYearActual);

        ActualProgress Reading(int year, int month, int value, int? count) => new()
        {
            Id = Guid.NewGuid(),
            TargetAssignmentId = f.YearRowId,
            ProgressDate = new DateOnly(year, month, 15),
            Value = value,
            Denominator = count,
            Status = ActualProgressStatus.Valid,
            UpdatedAt = DateTimeOffset.UtcNow,
        };
    }

    // P3D-08: CSAT comes from the ratings; the ledger answers only for the days before the first rating.
    [Fact]
    public async Task RatingKpi_ReadsTheRatings_ThisYearAndLastYear()
    {
        var f = await CreateAsync(KpiAggregationType.Avg);
        var kpi = await f.Db.KpiDefinitions.SingleAsync();
        (kpi.Code, kpi.Unit, kpi.DataSource) = ("KPI_CSAT", "điểm", KpiDataSource.ServiceRating);
        f.Db.EvaluationPeriods.Add(new EvaluationPeriod
        {
            Id = Guid.NewGuid(),
            Code = $"{f.Year - 1}",
            Name = "Năm trước",
            PeriodType = PeriodType.Year,
            StartDate = new DateOnly(f.Year - 1, 1, 1),
            EndDate = new DateOnly(f.Year - 1, 12, 31),
            Status = PeriodStatus.Closed,
        });
        f.Db.ServiceRatings.AddRange(TestRatings.Of(f.EmployeeId, new(f.Year - 1, 6, 1), 5, 4, 4)
            .Concat(TestRatings.Of(f.EmployeeId, new(f.Year, 1, 10), 5, 4))
            .Concat(TestRatings.Of(f.ManagerId, new(f.Year, 1, 10), 1)));
        f.Db.ActualProgresses.AddRange(Ledger(new(f.Year - 1, 5, 31), 3m), Ledger(new(f.Year - 1, 6, 30), 1m), Ledger(new(f.Year, 1, 31), 1m));
        await f.Db.SaveChangesAsync();

        var progress = await f.Service.GetProgressAsync(f.EmployeeId, f.Year, "Q1", CancellationToken.None);
        Assert.Equal(4.5m, Assert.Single(progress.Kpis).Progress.Achieved);
        var targets = await f.Service.GetMyTargetsAsync(f.EmployeeId, f.Year, CancellationToken.None);
        Assert.Equal(4m, Assert.Single(targets.Kpis).PreviousYearActual);

        ActualProgress Ledger(DateOnly date, decimal value) => new()
        {
            Id = Guid.NewGuid(),
            TargetAssignmentId = f.YearRowId,
            ProgressDate = date,
            Value = value,
            Status = ActualProgressStatus.Valid,
            UpdatedAt = DateTimeOffset.UtcNow,
        };
    }

    // EX06B: My Targets counts distinct customers; the same CIF in January and February is one customer for the year.
    [Fact]
    public async Task Ex06_YearActual_IsDistinctCustomers_NotRecordedResults()
    {
        var f = await CreateAsync();
        (await f.Db.KpiDefinitions.SingleAsync()).Code = "KPI_EBANK_ACTIVE";
        Ex06TestData.Record(f.Db, f.YearRowId, f.EmployeeId, "CIF-A", new DateOnly(f.Year, 1, 10));
        Ex06TestData.Record(f.Db, f.YearRowId, f.EmployeeId, "CIF-A", new DateOnly(f.Year, 2, 10));
        Ex06TestData.Record(f.Db, f.YearRowId, f.EmployeeId, "CIF-B", new DateOnly(f.Year, 2, 20));
        await f.Db.SaveChangesAsync();

        var progress = await f.Service.GetProgressAsync(f.EmployeeId, f.Year, "Q1", CancellationToken.None);
        Assert.Equal(2m, Assert.Single(progress.Kpis).Progress.Achieved);
    }
}

