using ClosedXML.Excel;
using G54.BLL.Common;
using G54.BLL.Common.Constants;
using G54.BLL.Dtos.Evaluation;
using G54.BLL.Dtos.Permission;
using G54.BLL.Services;
using G54.DAL.Entities;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace G54.UnitTests;

/// <summary>The on-time formula (WORK_LIFECYCLE_CONTRACT §8). Every date is in December 2026.</summary>
public sealed class WorkPunctualityTests
{
    private static readonly DateOnly December1 = new(2026, 12, 1);

    private static DateOnly Day(int day) => new(2026, 12, day);

    private static DateTimeOffset On(int day) => new(2026, 12, day, 10, 0, 0, TimeSpan.FromHours(7));

    private static Work Finished(SalesDashboardTestData data, string code, int due, int? completed, WorkStatus status = WorkStatus.Done)
    {
        var work = data.Work(code, Day(due), status);
        work.CompletedAt = completed is { } day ? On(day) : null;
        return work;
    }

    private static void Return(SalesDashboardTestData data, ResultSubmission submission, int at, int? extra, string? reason)
    {
        submission.Status = SubmissionStatus.UnderReview;
        data.Db.Add(new Verification
        {
            Id = Guid.NewGuid(),
            ResultSubmissionId = submission.Id,
            VerifierEmployeeId = data.OtherEmployee.Id,
            Decision = VerificationDecision.NeedMoreInfo,
            VerifiedAt = On(at),
            RoundNo = 1,
            ResubmitDeadline = extra is { } day ? Day(day) : null,
            ReasonCategory = reason,
        });
    }

    private static void Code(SalesDashboardTestData data, Work work, int at, string? reason = null) =>
        data.Db.Add(new WorkTransaction
        {
            Id = Guid.NewGuid(),
            WorkId = work.Id,
            TransactionCode = Guid.NewGuid().ToString(),
            CreatedAt = On(at),
            Reason = reason,
        });

    private static async Task<EvaluationSlaSummaryDto> SummaryAsync(SalesDashboardTestData data, int today)
    {
        await data.SaveAsync();
        return (await WorkPunctuality.LoadAsync(data.Db, [data.Employee.Id], data.Month, Day(today), default))[data.Employee.Id];
    }

    private static async Task AssertStandingAsync(SalesDashboardTestData data, int today, string expected)
    {
        var s = await SummaryAsync(data, today);
        var counts = (s.OnTimeCompletedCount, s.OverdueCount, s.PendingCount, s.LegacyExcludedCount);
        Assert.Equal(expected switch
        {
            "ON_TIME" => (1, 0, 0, 0),
            "LATE" => (0, 1, 0, 0),
            "PENDING" => (0, 0, 1, 0),
            "LEGACY" => (0, 0, 0, 1),
            _ => (0, 0, 0, 0),
        }, counts);
    }

    [Theory]
    [InlineData(WorkStatus.Done, 10, 10, "ON_TIME")]
    [InlineData(WorkStatus.Done, 10, 11, "LATE")]
    [InlineData(WorkStatus.Verified, 10, null, "LEGACY")]
    [InlineData(WorkStatus.Cancelled, 10, 9, "ON_TIME")]
    [InlineData(WorkStatus.InProgress, 10, null, "LATE")]
    [InlineData(WorkStatus.Overdue, 10, null, "LATE")]
    [InlineData(WorkStatus.InProgress, 12, null, "NONE")]
    [InlineData(WorkStatus.Done, 12, 11, "NONE")]
    public async Task Work_IsJudgedByItsCompletionDay_OnceTheDeadlineIsOver(WorkStatus status, int due, int? completed, string expected)
    {
        using var data = new SalesDashboardTestData();
        Finished(data, "W", due, completed, status);

        await AssertStandingAsync(data, 12, expected);
    }

    [Fact]
    public async Task SelfCreatedAndConfirmedExclusions_AreNotCounted_ButUnknownSourceIs()
    {
        using var data = new SalesDashboardTestData();
        Finished(data, "SELF", 5, 9).CreationSource = WorkCreationSource.Self;
        Finished(data, "EXCLUDED", 5, 9, WorkStatus.Cancelled).ExclusionConfirmedAt = On(10);
        data.Work("NO-DEADLINE", null, WorkStatus.InProgress);
        data.Work("OTHER-MONTH", new DateOnly(2026, 11, 30), WorkStatus.InProgress);
        Finished(data, "UNKNOWN", 5, 4);

        await AssertStandingAsync(data, 12, "ON_TIME");
    }

    // X03 · due 10/12, the customer asks for more until 15/12, handed over again on 14/12.
    [Fact]
    public async Task CustomerRequest_MovesTheDeadline()
    {
        using var data = new SalesDashboardTestData();
        var work = data.Work("X03", Day(10), WorkStatus.Submitted);
        Return(data, data.Submit(work, On(9)), 10, 15, ResubmitReason.CustomerRequest);
        data.Submit(work, On(14), 2);

        await AssertStandingAsync(data, 14, "NONE");
        await AssertStandingAsync(data, 16, "PENDING");

        work.Status = WorkStatus.Done;
        work.CompletedAt = On(14);
        await AssertStandingAsync(data, 17, "ON_TIME");
    }

    // The employee's own mistake keeps the original deadline 10/12, whatever extra time was given.
    [Theory]
    [InlineData(8, "PENDING")]
    [InlineData(11, "LATE")]
    [InlineData(null, "LATE")]
    public async Task EmployeeError_KeepsTheOriginalDeadline(int? resubmitted, string expected)
    {
        using var data = new SalesDashboardTestData();
        var work = data.Work("ERR", Day(10), resubmitted is null ? WorkStatus.InProgress : WorkStatus.Submitted);
        Return(data, data.Submit(work, On(6)), 7, 15, ResubmitReason.EmployeeError);
        if (resubmitted is { } day)
        {
            data.Submit(work, On(day), 2);
        }

        await AssertStandingAsync(data, 12, expected);
    }

    // A first result handed over waits for the manager; how late it was is judged when it is approved.
    [Theory]
    [InlineData(SubmissionStatus.Submitted, "PENDING")]
    [InlineData(SubmissionStatus.UnderReview, "PENDING")]
    [InlineData(SubmissionStatus.Withdrawn, "LATE")]
    [InlineData(SubmissionStatus.Rejected, "LATE")]
    public async Task FirstSubmission_WaitsForTheManager(SubmissionStatus status, string expected)
    {
        using var data = new SalesDashboardTestData();
        var work = data.Work("FIRST", Day(10), WorkStatus.InProgress);
        data.Submit(work, On(9), status: status);

        await AssertStandingAsync(data, 12, expected);
    }

    // Core has not confirmed the codes on 12/12: the day of the last code decides. A mistaken code does not count.
    [Theory]
    [InlineData(9, "PENDING")]
    [InlineData(11, "LATE")]
    public async Task WaitingForCore_FollowsTheLastCode(int lastCode, string expected)
    {
        using var data = new SalesDashboardTestData();
        var work = data.Work("CORE", Day(10), WorkStatus.Submitted);
        Code(data, work, 8);
        Code(data, work, lastCode);
        Code(data, work, 11, WorkTransactionReason.EnteredByMistake);

        await AssertStandingAsync(data, 12, expected);
    }

    [Fact]
    public async Task OnlyWaitingWorks_GiveNoRate()
    {
        using var data = new SalesDashboardTestData();
        data.Submit(data.Work("WAIT", Day(10), WorkStatus.Submitted), On(9));

        Assert.Null((await SummaryAsync(data, 12)).OnTimeRatePercent);
    }

    // 7 on time, 2 late, 1 waiting: 7 / 9 = 77.78% on every screen and in the file.
    [Fact]
    public async Task EveryScreen_ShowsTheSameRate()
    {
        using var data = new SalesDashboardTestData();
        await SeedSevenTwoOneAsync(data);
        var evaluation = Evaluation(data);

        var dashboard = await evaluation.GetDepartmentEvaluationDashboardAsync(data.Month.Id, null, data.Account.Id);
        var department = await Departments(data).GetOverviewAsync(data.Account.Id, data.Employee.DepartmentId, data.Month.Id);
        var sales = await data.Service.GetSalesAsync(data.Account.Id, data.Month.Id);

        var operations = dashboard.Operations;
        Assert.Equal((7, 2, 1, 0, 77.78m), (operations.OnTimeCompletedCount, operations.OverdueCount, operations.PendingCount,
            operations.LegacyExcludedCount, operations.OnTimeRatePercent));
        var row = Assert.Single(dashboard.StaffRows, r => r.EmployeeId == data.Employee.Id);
        Assert.Equal((1, 77.78m), (row.PendingCount, row.OnTimeSlaPercent));
        foreach (var summary in new[] { department.Operational.SlaSummary, sales.Overview.SlaSummary })
        {
            Assert.Equal((7, 2, 1, 77.78m),
                (summary!.OnTimeCompletedCount, summary.OverdueCount, summary.PendingCount, summary.OnTimeRatePercent));
        }

        var file = await evaluation.ExportDepartmentEvaluationDashboardAsync(data.Month.Id, null, data.Account.Id);
        using var workbook = new XLWorkbook(new MemoryStream(file.Content));
        Assert.Contains(workbook.Worksheets.SelectMany(w => w.CellsUsed()), c => c.Value.IsNumber && c.GetDouble() == 77.78);
    }

    // A published result keeps the figures it was published with, also when an old snapshot has no waiting count.
    [Fact]
    public async Task PublishedResult_KeepsItsStoredFigures()
    {
        using var data = new SalesDashboardTestData();
        await SeedSevenTwoOneAsync(data);
        const string stored = """{"version":2,"isPublished":true,"slaSummary":{"onTimeCompletedCount":3,"overdueCount":1,"inProgressCount":0,"onTimeRatePercent":75,"completedWithDeadlineCount":4}}""";
        data.Db.Add(new PerformanceEvaluation
        {
            Id = Guid.NewGuid(),
            EmployeeId = data.Employee.Id,
            EvaluationPeriodId = data.Month.Id,
            Status = PerformanceEvaluationStatus.Final,
            SnapshotJson = stored,
        });
        await data.SaveAsync();

        var sales = await data.Service.GetSalesAsync(data.Account.Id, data.Month.Id);

        Assert.Equal((3, 1, 0, 75m), (sales.Overview.SlaSummary!.OnTimeCompletedCount, sales.Overview.SlaSummary.OverdueCount,
            sales.Overview.SlaSummary.PendingCount, sales.Overview.SlaSummary.OnTimeRatePercent));
        Assert.Equal(stored, Assert.Single(data.Db.PerformanceEvaluations).SnapshotJson);
    }

    private static async Task SeedSevenTwoOneAsync(SalesDashboardTestData data)
    {
        for (var day = 1; day <= 9; day++)
        {
            Finished(data, $"W{day}", day, day <= 7 ? day : day + 1);
        }

        data.Submit(data.Work("WAIT", Day(10), WorkStatus.Submitted), On(9));
        DowngradeTestData.Seed(data.Db);
        data.Db.Add(new EmployeeDepartmentHistory
        {
            Id = Guid.NewGuid(),
            EmployeeId = data.Employee.Id,
            DepartmentId = data.Employee.DepartmentId,
            EffectiveFrom = December1,
        });
        await data.SaveAsync();
    }

    private static EvaluationService Evaluation(SalesDashboardTestData data) => new(
        data.Db,
        NullLogger<EvaluationService>.Instance,
        new FakePermissionService(null, new UserPermissionDto("evaluation", "read", PermissionScopes.Dept, "EVALUATION_READ")),
        new PerformanceScoreCalculator(data.Db, new PerformanceScoreFormula()),
        new RecordingNotifier(),
        new WorkBaselineClock(data.Now));

    private static DepartmentService Departments(SalesDashboardTestData data) => new(
        data.Db,
        new FakePermissionService(null, new UserPermissionDto("organization", "read", PermissionScopes.All, "ORGANIZATION_READ")),
        new WorkBaselineClock(data.Now),
        Options.Create(new SystemParametersOptions()));
}
