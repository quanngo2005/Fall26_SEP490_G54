using G54.BLL.Common.Exceptions;
using G54.BLL.Services;
using G54.DAL.Entities;
using G54.DAL.Uow;
using Microsoft.EntityFrameworkCore;

namespace G54.UnitTests;

/// <summary><c>GET /target-assignments/plan-completion</c> on stored targets and actuals.</summary>
public sealed partial class TargetSetupServiceTests
{
    [Fact]
    public async Task GetPlanCompletion_DepartmentAndBranch_CountTheirOwnResults()
    {
        var f = await CreateAsync();
        var (deptA, _) = await PublishedPastYearAsync(f);

        var branch = await f.Service.GetPlanCompletionAsync(f.BranchId, 2024, null, f.UserId, CancellationToken.None);
        var department = await f.Service.GetPlanCompletionAsync(deptA, 2024, null, f.UserId, CancellationToken.None);

        // branch: 60 + 20 of 200; department A: 60 of 100
        Assert.Equal((1, 1), (branch.KpiCount, branch.Low));
        Assert.Equal(40m, Assert.Single(branch.Groups).Percent);
        Assert.Equal(60m, Assert.Single(department.Groups).Percent);
        Assert.Equal(12, department.Trend.Actual.Count);
        Assert.Equal(60m, department.Trend.Actual[^1]);
    }

    [Fact]
    public async Task GetPlanCompletion_ForAQuarter_ReadsItsTargetsAndActuals()
    {
        var f = await CreateAsync();
        await PublishedPastYearAsync(f);
        var root = await f.Db.TargetAssignments.SingleAsync(t => t.DepartmentId == f.BranchId && t.TargetValue == 200m);
        var period = new EvaluationPeriod
        {
            Id = Guid.NewGuid(),
            Code = "Q1-2024",
            Name = "Q1/2024",
            PeriodType = PeriodType.Quarter,
            StartDate = new DateOnly(2024, 1, 1),
            EndDate = new DateOnly(2024, 3, 31),
        };
        f.Db.EvaluationPeriods.Add(period);
        f.Db.TargetAssignments.Add(new TargetAssignment
        {
            Id = Guid.NewGuid(),
            ParentAssignmentId = root.Id,
            SplitDimension = TargetSplitDimension.Period,
            DepartmentId = f.BranchId,
            KpiDefinitionId = f.NonRatioKpiId,
            EvaluationPeriodId = period.Id,
            TargetValue = 80m,
            Version = 1,
            Status = TargetAssignmentStatus.Active,
            EffectiveFrom = period.StartDate,
        });
        await f.Db.SaveChangesAsync();

        var first = await f.Service.GetPlanCompletionAsync(f.BranchId, 2024, 1, f.UserId, CancellationToken.None);
        var third = await f.Service.GetPlanCompletionAsync(f.BranchId, 2024, 3, f.UserId, CancellationToken.None);

        // 60 in February of the 80 planned for the first quarter; nothing planned for the third
        Assert.Equal(75m, Assert.Single(first.Groups).Percent);
        Assert.Equal([0m, 75m, 75m], first.Trend.Actual);
        Assert.Equal(12, first.StartedMonths);
        Assert.Equal((1, 1), (third.KpiCount, third.NoData));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(5)]
    public async Task GetPlanCompletion_UnknownQuarter_IsRefused(int quarter)
    {
        var f = await CreateAsync();

        await Assert.ThrowsAsync<ValidationException>(() =>
            f.Service.GetPlanCompletionAsync(f.BranchId, 2024, quarter, f.UserId, CancellationToken.None));
    }

    [Fact]
    public async Task GetPlanCompletion_DraftOrMissingYear_IsEmpty()
    {
        var f = await CreateAsync();
        await PublishedPastYearAsync(f, TargetAssignmentStatus.Draft);

        var draft = await f.Service.GetPlanCompletionAsync(f.BranchId, 2024, null, f.UserId, CancellationToken.None);
        var missing = await f.Service.GetPlanCompletionAsync(f.BranchId, 1999, null, f.UserId, CancellationToken.None);

        Assert.Equal(0, draft.KpiCount);
        Assert.Equal(0, missing.KpiCount);
        Assert.Empty(missing.Trend.Actual);
    }

    [Fact]
    public async Task GetPlanCompletion_WithoutAccessOrUnknownUnit_IsRefused()
    {
        var f = await CreateAsync();
        var (deptA, _) = await PublishedPastYearAsync(f);
        var outsider = new TargetSetupService(new UnitOfWork(f.Db), new AllocationPermissions(admin: false),
            new NoOpTargetChangeLogService(), new RecordingNotifier(), new NoOpDepartmentService(), f.Drafts);

        await Assert.ThrowsAnyAsync<AppException>(() => outsider.GetPlanCompletionAsync(deptA, 2024, null, Guid.NewGuid(), CancellationToken.None));
        await Assert.ThrowsAsync<NotFoundException>(() => f.Service.GetPlanCompletionAsync(Guid.NewGuid(), 2024, null, f.UserId, CancellationToken.None));
    }

    [Theory]
    [InlineData("điểm", 0.8)]
    [InlineData("%", 80)]
    public async Task GetPlanCompletion_RatioKpi_DividesByItsDenominatorsInTheUnitOfTheTarget(string unit, double target)
    {
        var f = await CreateAsync();
        var kpiId = await AddKpiAsync(f, "RATIO-1", KpiAggregationType.Ratio);
        (await f.Db.KpiDefinitions.SingleAsync(k => k.Id == kpiId)).Unit = unit;
        var row = await AddYearRowAsync(f, await AddYearAsync(f, 2024), kpiId, f.BranchId, null, (decimal)target, TargetAssignmentStatus.Active);
        AddActual(f, row, 1, 30m, 100m);
        AddActual(f, row, 1, 90m, 200m);
        await f.Db.SaveChangesAsync();

        var result = await f.Service.GetPlanCompletionAsync(f.BranchId, 2024, null, f.UserId, CancellationToken.None);

        // (30 + 90) / (100 + 200) = 0.4 of 0.8, or 40 of 80 percentage points
        Assert.Equal(50m, Assert.Single(result.Groups).Percent);
    }

    private static async Task<(Guid DeptA, Guid DeptB)> PublishedPastYearAsync(Fixture f, TargetAssignmentStatus status = TargetAssignmentStatus.Active)
    {
        var year = await AddYearAsync(f, 2024);
        var deptA = await AddDepartmentAsync(f, "DONE-A");
        var deptB = await AddDepartmentAsync(f, "DONE-B");
        var root = await AddYearRowAsync(f, year, f.NonRatioKpiId, f.BranchId, null, 200m, status);
        var rowA = await AddYearRowAsync(f, year, f.NonRatioKpiId, deptA, root, 100m, status);
        var rowB = await AddYearRowAsync(f, year, f.NonRatioKpiId, deptB, root, 100m, status);
        AddActual(f, rowA, 2, 60m);
        AddActual(f, rowB, 5, 20m);
        await f.Db.SaveChangesAsync();
        return (deptA, deptB);
    }

    private static async Task<Guid> AddYearRowAsync(
        Fixture f, int year, Guid kpiId, Guid departmentId, Guid? parentId, decimal value, TargetAssignmentStatus status)
    {
        var period = await f.Db.EvaluationPeriods.SingleAsync(p => p.PeriodType == PeriodType.Year && p.StartDate.Year == year);
        var row = new TargetAssignment
        {
            Id = Guid.NewGuid(),
            ParentAssignmentId = parentId,
            SplitDimension = parentId is null ? null : TargetSplitDimension.Org,
            DepartmentId = departmentId,
            KpiDefinitionId = kpiId,
            EvaluationPeriodId = period.Id,
            TargetValue = value,
            Version = 1,
            Status = status,
            EffectiveFrom = period.StartDate,
        };
        f.Db.TargetAssignments.Add(row);
        await f.Db.SaveChangesAsync();
        return row.Id;
    }

    private static void AddActual(Fixture f, Guid targetId, int month, decimal value, decimal? denominator = null) =>
        f.Db.ActualProgresses.Add(new ActualProgress
        {
            Id = Guid.NewGuid(),
            TargetAssignmentId = targetId,
            ProgressDate = new DateOnly(2024, month, 15),
            Value = value,
            Denominator = denominator,
            Status = ActualProgressStatus.Valid,
            UpdatedAt = DateTimeOffset.UtcNow,
        });
}
