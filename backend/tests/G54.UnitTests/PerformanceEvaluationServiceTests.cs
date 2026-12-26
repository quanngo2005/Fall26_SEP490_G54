using G54.BLL.Common.Constants;
using G54.BLL.Common.Exceptions;
using G54.BLL.Dtos.Performance;
using G54.BLL.Dtos.Permission;
using G54.BLL.Services;
using G54.DAL;
using G54.DAL.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;

namespace G54.UnitTests;

public sealed class PerformanceEvaluationServiceTests
{
    private static readonly DateTimeOffset Now = new(2026, 10, 21, 4, 0, 0, TimeSpan.Zero);
    private static readonly DateOnly PeriodStart = new(2026, 10, 1);
    private static readonly DateOnly PeriodEnd = new(2026, 10, 31);
    private static readonly DateTimeOffset Day10 = new(2026, 10, 10, 8, 0, 0, TimeSpan.Zero);
    private static readonly DateTimeOffset Day11 = new(2026, 10, 11, 8, 0, 0, TimeSpan.Zero);

    // ----- Calculation ----------------------------------------------------------------------

    [Fact]
    public async Task Calculate_GivesTheSameScoreOnEveryRecalculation()
    {
        using var world = await World.CreateAsync();
        world.AddTarget(world.KpiSum, 100m, employeeLevel: false, version: 1);
        world.AddProgress(world.KpiSum, 40m, null, Day10);
        world.ConfirmZero();
        await world.SaveAsync();
        // SUM (share 50) scores 40; AVG and RATIO are a confirmed 0, so the group is 40 x 50% = 20 and the
        // weighted score 20 x 70% = 14. The score comes only from the actual progress.
        Assert.Equal(14m, (await world.Service().CalculateAsync(world.ManagerAccount.Id, world.Evaluation.Id)).TotalScore);
        Assert.Equal(14m, (await world.Service().CalculateAsync(world.ManagerAccount.Id, world.Evaluation.Id)).TotalScore);
    }

    [Fact]
    public async Task Calculate_StoresSnapshotsAndScoresFromTheRealFormula()
    {
        using var world = await World.CreateAsync();
        var target = world.AddTarget(world.KpiSum, 100m, employeeLevel: false, version: 1);
        world.AddProgress(world.KpiSum, 10m, null, Day10);
        var latest = world.AddProgress(world.KpiSum, 30m, null, Day11);
        world.ConfirmZero();
        await world.SaveAsync();

        var dto = await world.Service().CalculateAsync(world.ManagerAccount.Id, world.Evaluation.Id);

        // SUM scores 40 (share 50); AVG and RATIO are a confirmed 0: group 20, total 20 x 70% = 14.
        Assert.Equal(14m, dto.TotalScore);
        Assert.Equal("CALCULATED", dto.Status);
        Assert.Equal(Now, dto.CalculatedAt);
        var group = Assert.Single(dto.Groups);
        Assert.Equal(70m, group.WeightPercent);
        Assert.Equal(20m, group.ComponentScore);
        var kpi = Assert.Single(group.Kpis, k => k.KpiCode == "SUM");
        Assert.Equal(world.KpiSum.Id, kpi.KpiDefinitionId);
        Assert.Equal(target.Id, kpi.TargetAssignmentId);
        Assert.Equal(100m, kpi.TargetValue);
        Assert.Equal(1, kpi.TargetVersion);
        Assert.Equal(40m, kpi.ActualValue);
        Assert.Null(kpi.ActualDenominator);
        Assert.Equal(40m, kpi.AchievementPercentRaw);
        Assert.Equal(40m, kpi.AchievementPercentCapped);
        Assert.Equal(40.0m, kpi.ComponentScore);

        var row = await world.Db.PerformanceContributions.AsNoTracking().SingleAsync(c => c.Id == kpi.ContributionId);
        Assert.Equal(kpi.ContributionId, row.Id);
        Assert.Equal(latest.Id, row.ActualProgressId);
        Assert.Equal(50m, row.WeightSnapshot);
        Assert.Equal(40m, row.AchievementPercentRaw);
        Assert.Equal(40m, row.AchievementPercentCapped);
        Assert.Equal(40m, row.ComponentScore);
        Assert.Equal(world.Employee.Id, row.EmployeeId);
        Assert.Equal(world.Period.Id, row.EvaluationPeriodId);
        Assert.Null(row.RiskEventId);

        var stored = await world.Db.PerformanceEvaluations.AsNoTracking().SingleAsync();
        Assert.Equal(14m, stored.TotalScore);
        Assert.Equal(PerformanceEvaluationStatus.Calculated, stored.Status);
        Assert.Equal(Now, stored.CalculatedAt);
    }

    [Fact]
    public async Task Calculate_IsIdempotent_AndNeverDuplicatesContributions()
    {
        using var world = await World.CreateAsync();
        world.AddTarget(world.KpiSum, 100m, employeeLevel: false, version: 1);
        world.AddProgress(world.KpiSum, 10m, null, Day10);
        await world.SaveAsync();

        var first = await world.Service().CalculateAsync(world.ManagerAccount.Id, world.Evaluation.Id);
        var second = await world.Service().CalculateAsync(world.ManagerAccount.Id, world.Evaluation.Id);

        Assert.Equal(1, await world.Db.ActualProgresses.CountAsync());
        Assert.Equal(1, await world.Db.PerformanceContributions.CountAsync());
        Assert.Equal(first.Groups[0].Kpis[0].ContributionId, second.Groups[0].Kpis[0].ContributionId);
        Assert.Equal(10m, second.Groups[0].Kpis[0].ActualValue);
    }

    [Fact]
    public async Task Calculate_PicksUpNewProgressOnRecalculation()
    {
        using var world = await World.CreateAsync();
        world.AddTarget(world.KpiSum, 100m, employeeLevel: false, version: 1);
        world.AddProgress(world.KpiSum, 10m, null, Day10);
        await world.SaveAsync();
        await world.Service().CalculateAsync(world.ManagerAccount.Id, world.Evaluation.Id);

        var latest = world.AddProgress(world.KpiSum, 5m, null, Day11);
        await world.SaveAsync();
        var dto = await world.Service().CalculateAsync(world.ManagerAccount.Id, world.Evaluation.Id);

        Assert.Equal(15m, dto.Groups[0].Kpis[0].ActualValue);
        var row = await world.Db.PerformanceContributions.AsNoTracking().SingleAsync();
        Assert.Equal(latest.Id, row.ActualProgressId);
    }

    [Fact]
    public async Task Calculate_IgnoresProgressThatIsNotEligible()
    {
        using var world = await World.CreateAsync();
        world.AddTarget(world.KpiSum, 100m, employeeLevel: false, version: 1);
        world.AddProgress(world.KpiSum, 5m, null, Day10);
        world.AddProgress(world.KpiSum, 100m, null, Day11, status: ActualProgressStatus.Invalid);
        world.AddProgress(world.KpiSum, 100m, null, new DateTimeOffset(2026, 11, 2, 8, 0, 0, TimeSpan.Zero));
        world.AddProgress(world.KpiSum, 100m, null, new DateTimeOffset(2026, 9, 30, 8, 0, 0, TimeSpan.Zero));
        world.AddProgress(world.KpiSum, 100m, null, new DateTimeOffset(2026, 10, 12, 8, 0, 0, TimeSpan.Zero), owner: world.OtherEmployee);
        await world.SaveAsync();

        var dto = await world.Service().CalculateAsync(world.ManagerAccount.Id, world.Evaluation.Id);

        var kpi = Assert.Single(Assert.Single(dto.Groups).Kpis);
        Assert.Equal(world.KpiSum.Id, kpi.KpiDefinitionId);
        Assert.Equal(5m, kpi.ActualValue);
    }

    [Fact]
    public async Task Calculate_LeavesRiskEventContributionsUntouched()
    {
        using var world = await World.CreateAsync();
        var risk = new RiskEvent
        {
            Id = Guid.NewGuid(),
            EmployeeId = world.Employee.Id,
            RecordedBy = world.Manager.Id,
            Code = "RISK-1",
            EventType = "LATE",
            Description = "Late delivery",
            OccurredAt = Day10,
            UpdatedAt = Now,
        };
        world.Db.RiskEvents.Add(risk);
        world.Db.PerformanceContributions.Add(new PerformanceContribution
        {
            Id = Guid.NewGuid(),
            PerformanceEvaluationId = world.Evaluation.Id,
            EmployeeId = world.Employee.Id,
            EvaluationPeriodId = world.Period.Id,
            RiskEventId = risk.Id,
            UpdatedAt = Now,
        });
        await world.SaveAsync();

        await world.Service().CalculateAsync(world.ManagerAccount.Id, world.Evaluation.Id);

        var row = await world.Db.PerformanceContributions.AsNoTracking().SingleAsync();
        Assert.Equal(risk.Id, row.RiskEventId);
    }

    [Fact]
    public async Task Calculate_SkipsKpisWithoutTargetOrWithoutData()
    {
        using var world = await World.CreateAsync();
        world.AddTarget(world.KpiSum, 100m, employeeLevel: false, version: 1);
        world.AddTarget(world.KpiAvg, 5m, employeeLevel: false, version: 1);
        world.AddProgress(world.KpiRatio, 1m, 2m, Day10);
        await world.SaveAsync();

        var dto = await world.Service().CalculateAsync(world.ManagerAccount.Id, world.Evaluation.Id);

        Assert.Empty(Assert.Single(dto.Groups).Kpis);
        Assert.Equal(0, await world.Db.PerformanceContributions.CountAsync());
    }

    [Fact]
    public async Task Calculate_AggregatesByKpiAggregationType()
    {
        using var world = await World.CreateAsync();
        world.AddTarget(world.KpiRatio, 10m, employeeLevel: false, version: 1);
        world.AddTarget(world.KpiAvg, 5m, employeeLevel: false, version: 1);
        world.AddProgress(world.KpiRatio, 2m, 10m, Day10);
        world.AddProgress(world.KpiRatio, 3m, 10m, Day11);
        world.AddProgress(world.KpiAvg, 4m, null, Day10);
        world.AddProgress(world.KpiAvg, 5m, null, Day11);
        await world.SaveAsync();

        var dto = await world.Service().CalculateAsync(world.ManagerAccount.Id, world.Evaluation.Id);

        var kpis = Assert.Single(dto.Groups).Kpis;
        var ratio = Assert.Single(kpis, k => k.KpiDefinitionId == world.KpiRatio.Id);
        Assert.Equal(5m, ratio.ActualValue);
        Assert.Equal(20m, ratio.ActualDenominator);
        var avg = Assert.Single(kpis, k => k.KpiDefinitionId == world.KpiAvg.Id);
        Assert.Equal(4.5m, avg.ActualValue);
        Assert.Null(avg.ActualDenominator);
    }

    // ----- Actual ---------------------------------------------------------------------------

    [Fact]
    public async Task Calculate_UsesThePlainSumOfTheProgressAsTheActual()
    {
        // work_result_item.task_weight was removed: there is no per-result multiplier to apply.
        using var world = await World.CreateAsync();
        world.AddTarget(world.KpiSum, 100m, employeeLevel: false, version: 1);
        world.AddProgress(world.KpiSum, 10m, null, Day10);
        world.AddProgress(world.KpiSum, 20m, null, Day11);
        world.ConfirmZero();
        await world.SaveAsync();

        var dto = await world.Service().CalculateAsync(world.ManagerAccount.Id, world.Evaluation.Id);

        var kpi = Assert.Single(Assert.Single(dto.Groups).Kpis, k => k.KpiCode == "SUM");
        Assert.Equal(30m, kpi.ActualValue);
        Assert.Equal(30m, kpi.AchievementPercentRaw);
        // SUM scores 30 (share 50); AVG and RATIO are a confirmed 0: group 15, times the root weight 70%.
        Assert.Equal(10.5m, dto.TotalScore);
    }

    [Fact]
    public async Task Calculate_KeepsTheRealActualAndScoresTheProductMultiplierOnTheSumKpi()
    {
        using var world = await World.CreateAsync();
        world.KpiSum.AllowIncentive = true;
        world.AddTarget(world.KpiSum, 10m, employeeLevel: false, version: 1);
        var progress = world.AddProgress(world.KpiSum, 10m, null, Day10); // 10 real cards, as the ledger stores them
        var valid = world.AddResultItem(progress, rawValue: 10m, value: 15m, VerifiedResultStatus.Valid);
        world.AddResultItem(progress, rawValue: 4m, value: 6m, VerifiedResultStatus.Invalid);
        await world.SaveAsync();

        var dto = await world.Service().CalculateAsync(world.ManagerAccount.Id, world.Evaluation.Id);

        var kpi = Assert.Single(Assert.Single(dto.Groups).Kpis);
        Assert.Equal(10m, kpi.ActualValue);
        Assert.Equal(valid.Value, kpi.WeightedActualValue);
        // P5X-06: the plan is worth the approved base multiplier (1), so 15 points against 10 is 150%.
        Assert.Equal(150m, kpi.AchievementPercentRaw);
        Assert.Equal(150m, kpi.ComponentScore);
        Assert.Equal(15m, (await world.Db.PerformanceContributions.AsNoTracking().SingleAsync()).WeightedActualValue);
    }

    [Fact]
    public async Task Calculate_DoesNotApplyTheMultiplierToANonSumKpi()
    {
        using var world = await World.CreateAsync();
        world.AddTarget(world.KpiAvg, 5m, employeeLevel: false, version: 1);
        var progress = world.AddProgress(world.KpiAvg, 5m, null, Day10);
        world.AddResultItem(progress, rawValue: 5m, value: 7.5m, VerifiedResultStatus.Valid);
        await world.SaveAsync();

        var dto = await world.Service().CalculateAsync(world.ManagerAccount.Id, world.Evaluation.Id);

        var kpi = Assert.Single(Assert.Single(dto.Groups).Kpis);
        Assert.Equal(5m, kpi.ActualValue);
        Assert.Equal(5m, kpi.WeightedActualValue);
        Assert.Equal(100m, kpi.AchievementPercentRaw);
    }

    [Fact]
    public async Task Calculate_DoesNotCountAnotherEmployeesProgress()
    {
        using var world = await World.CreateAsync();
        world.AddTarget(world.KpiSum, 100m, employeeLevel: false, version: 1);
        world.AddProgress(world.KpiSum, 10m, null, Day10);
        world.AddProgress(world.KpiSum, 50m, null, Day11, owner: world.OtherEmployee);
        await world.SaveAsync();

        var dto = await world.Service().CalculateAsync(world.ManagerAccount.Id, world.Evaluation.Id);

        Assert.Equal(10m, Assert.Single(Assert.Single(dto.Groups).Kpis).ActualValue);
    }

    // ----- Weight tree ----------------------------------------------------------------------

    [Fact]
    public async Task Calculate_WeightsTheKpisOfAGroupByTheirShare()
    {
        // SUM (50) scores 50 and AVG (30) scores 100; RATIO (20) is a confirmed 0 and keeps its share:
        // (50 x 50 + 100 x 30 + 0 x 20) / 100 = 55 (the plain mean would be 50).
        using var world = await World.CreateAsync();
        world.AddTarget(world.KpiSum, 100m, employeeLevel: false, version: 1);
        world.AddTarget(world.KpiAvg, 10m, employeeLevel: false, version: 1);
        world.AddProgress(world.KpiSum, 50m, null, Day10);
        world.AddProgress(world.KpiAvg, 10m, null, Day10);
        world.ConfirmZero(world.KpiRatio);
        await world.SaveAsync();

        var dto = await world.Service().CalculateAsync(world.ManagerAccount.Id, world.Evaluation.Id);

        var group = Assert.Single(dto.Groups);
        Assert.Equal(55m, group.ComponentScore);
        Assert.Equal(38.5m, dto.TotalScore); // 55 x 70% root weight
    }

    [Fact]
    public async Task Calculate_AKpiWithoutATargetHoldsTheGroupInsteadOfCountingAsZero()
    {
        // Only SUM (share 50) has a target and scores 50; AVG and RATIO hold the group (P5D-04).
        using var world = await World.CreateAsync();
        world.AddTarget(world.KpiSum, 100m, employeeLevel: false, version: 1);
        world.AddProgress(world.KpiSum, 50m, null, Day10);
        await world.SaveAsync();

        var dto = await world.Service().CalculateAsync(world.ManagerAccount.Id, world.Evaluation.Id);

        Assert.Null(Assert.Single(dto.Groups).ComponentScore);
        Assert.Null(dto.TotalScore);
        Assert.Equal(["AVG", "RATIO"], dto.Blockers!.Select(b => b.KpiCode).Order());
        Assert.Single(Assert.Single(dto.Groups).Kpis); // only the scored KPI has a detail row
    }

    [Fact]
    public async Task Calculate_StoresTheLeafWeightAsTheContributionSnapshot()
    {
        using var world = await World.CreateAsync();
        world.AddTarget(world.KpiSum, 100m, employeeLevel: false, version: 1);
        world.AddProgress(world.KpiSum, 50m, null, Day10);
        await world.SaveAsync();

        await world.Service().CalculateAsync(world.ManagerAccount.Id, world.Evaluation.Id);

        var row = await world.Db.PerformanceContributions.AsNoTracking().SingleAsync();
        Assert.Equal(50m, row.WeightSnapshot);
    }

    [Fact]
    public async Task Calculate_ReportsTheRootGroupByItsTreeNode()
    {
        using var world = await World.CreateAsync();
        await world.SaveAsync();

        var dto = await world.Service().CalculateAsync(world.ManagerAccount.Id, world.Evaluation.Id);

        var group = Assert.Single(dto.Groups);
        Assert.Equal(world.RootItem.Id, group.EvaluationProfileItemId);
        Assert.Equal("Kinh doanh", group.GroupName);
        Assert.Equal(70m, group.WeightPercent);
    }
    [Fact]
    public async Task Calculate_RemovesContributionsOfKpisThatLostTheirData()
    {
        using var world = await World.CreateAsync();
        world.AddTarget(world.KpiSum, 100m, employeeLevel: false, version: 1);
        world.AddProgress(world.KpiSum, 10m, null, Day10);
        await world.SaveAsync();
        await world.Service().CalculateAsync(world.ManagerAccount.Id, world.Evaluation.Id);

        foreach (var row in await world.Db.ActualProgresses.ToListAsync())
        {
            row.Status = ActualProgressStatus.Invalid;
        }

        await world.Db.SaveChangesAsync();
        var dto = await world.Service().CalculateAsync(world.ManagerAccount.Id, world.Evaluation.Id);

        Assert.Empty(Assert.Single(dto.Groups).Kpis);
        Assert.Equal(0, await world.Db.PerformanceContributions.CountAsync());
    }

    // ----- Targets --------------------------------------------------------------------------

    [Fact]
    public async Task Calculate_PrefersEmployeeTargetOverDepartmentTarget()
    {
        using var world = await World.CreateAsync();
        world.AddTarget(world.KpiSum, 100m, employeeLevel: false, version: 1);
        world.AddTarget(world.KpiSum, 120m, employeeLevel: false, version: 2);
        var employeeTarget = world.AddTarget(world.KpiSum, 80m, employeeLevel: true, version: 1);
        world.AddTarget(world.KpiSum, 999m, employeeLevel: true, version: 5, status: TargetAssignmentStatus.Draft);
        world.AddTarget(world.KpiSum, 888m, employeeLevel: true, version: 6, status: TargetAssignmentStatus.Superseded);
        world.AddProgress(world.KpiSum, 10m, null, Day10);
        await world.SaveAsync();

        var dto = await world.Service().CalculateAsync(world.ManagerAccount.Id, world.Evaluation.Id);

        var kpi = Assert.Single(Assert.Single(dto.Groups).Kpis);
        Assert.Equal(employeeTarget.Id, kpi.TargetAssignmentId);
        Assert.Equal(80m, kpi.TargetValue);
    }

    [Fact]
    public async Task Calculate_UsesHighestActiveDepartmentTargetVersion()
    {
        using var world = await World.CreateAsync();
        world.AddTarget(world.KpiSum, 100m, employeeLevel: false, version: 1);
        world.AddTarget(world.KpiSum, 120m, employeeLevel: false, version: 2);
        world.AddTarget(world.KpiSum, 777m, employeeLevel: false, version: 3, departmentId: world.DeptB.Id);
        world.AddProgress(world.KpiSum, 10m, null, Day10);
        await world.SaveAsync();

        var dto = await world.Service().CalculateAsync(world.ManagerAccount.Id, world.Evaluation.Id);

        var kpi = Assert.Single(Assert.Single(dto.Groups).Kpis);
        Assert.Equal(120m, kpi.TargetValue);
        Assert.Equal(2, kpi.TargetVersion);
    }

    // ----- Scoring --------------------------------------------------------------------------

    [Fact]
    public async Task Calculate_WithDefinedFormula_RoundsScoresAndMarksCalculated()
    {
        using var world = await World.CreateAsync();
        world.AddTarget(world.KpiSum, 100m, employeeLevel: false, version: 1);
        world.AddProgress(world.KpiSum, 10m, null, Day10);
        world.ConfirmZero();
        await world.SaveAsync();
        var formula = new FakeScoreFormula(
            new KpiScoreResult(12.34565m, 12.34555m, 1.00005m),
            groupScore: 2.00015m,
            totalScore: 1.23445m);

        var dto = await world.Service(formula).CalculateAsync(world.ManagerAccount.Id, world.Evaluation.Id);

        Assert.Equal(1.2344m, dto.TotalScore);
        Assert.Equal("CALCULATED", dto.Status);
        Assert.Equal(Now, dto.CalculatedAt);
        var group = Assert.Single(dto.Groups);
        Assert.Equal(2.0002m, group.ComponentScore);
        var kpi = Assert.Single(group.Kpis, k => k.KpiCode == "SUM");
        Assert.Equal(70m, Assert.Single(Assert.Single(formula.TotalInputs)).WeightPercent);
        Assert.Equal(12.3456m, kpi.AchievementPercentRaw);
        Assert.Equal(12.3456m, kpi.AchievementPercentCapped);
        Assert.Equal(1.0000m, kpi.ComponentScore);

        var stored = await world.Db.PerformanceEvaluations.AsNoTracking().SingleAsync();
        Assert.Equal(1.2344m, stored.TotalScore);
        Assert.Equal(PerformanceEvaluationStatus.Calculated, stored.Status);
        Assert.Equal(Now, stored.CalculatedAt);
    }

    [Fact]
    public async Task Calculate_PassesTargetActualAndWeightToTheFormula()
    {
        using var world = await World.CreateAsync();
        world.AddTarget(world.KpiRatio, 10m, employeeLevel: false, version: 1);
        world.AddProgress(world.KpiRatio, 2m, 10m, Day10);
        await world.SaveAsync();
        var formula = new FakeScoreFormula(new KpiScoreResult(null, null, null), null, null);

        await world.Service(formula).CalculateAsync(world.ManagerAccount.Id, world.Evaluation.Id);

        var kpiInput = Assert.Single(formula.KpiInputs);
        Assert.Equal(world.KpiRatio.Id, kpiInput.KpiDefinitionId);
        Assert.Equal(KpiDirection.LowerBetter, kpiInput.Direction);
        Assert.Equal(KpiAggregationType.Ratio, kpiInput.AggregationType);
        Assert.Equal(120m, kpiInput.MaxAchievementPercent);
        Assert.Equal(10m, kpiInput.TargetValue);
        Assert.Equal(2m, kpiInput.ActualValue);
        Assert.Equal(10m, kpiInput.ActualDenominator);
        var groupInput = Assert.Single(formula.GroupInputs);
        Assert.Equal(70m, groupInput.WeightPercent);
        // The group holds SUM (50), AVG (30) and RATIO (20); only RATIO has a target and data, so only it has a score.
        Assert.Equal([50m, 30m, 20m], groupInput.Parts.Select(p => p.WeightPercent).ToArray());
        Assert.Single(groupInput.Parts, p => p.WeightPercent == 20m);
        Assert.Equal([true, true, false], groupInput.Parts.Select(p => p.IsMissing).ToArray());
        Assert.Empty(formula.TotalInputs); // P5D-04: SUM and AVG are missing, so there is no total to ask for
    }

    [Fact]
    public async Task Calculate_WhenTotalIsNull_ClearsTheStaleScore()
    {
        using var world = await World.CreateAsync();
        world.Evaluation.Status = PerformanceEvaluationStatus.Calculated;
        world.Evaluation.TotalScore = 50m;
        world.Evaluation.CalculatedAt = Now.AddDays(-1);
        await world.SaveAsync();
        var formula = new FakeScoreFormula(new KpiScoreResult(null, null, null), null, null);

        var dto = await world.Service(formula).CalculateAsync(world.ManagerAccount.Id, world.Evaluation.Id);

        Assert.Null(dto.TotalScore);
        Assert.Null(dto.CalculatedAt);
        Assert.Equal("DRAFT", dto.Status);
    }

    [Fact]
    public async Task Calculate_WithNoData_StaysADraftWithoutAScore()
    {
        using var world = await World.CreateAsync();

        var dto = await world.Service().CalculateAsync(world.ManagerAccount.Id, world.Evaluation.Id);

        Assert.Null(dto.TotalScore);
        Assert.Equal("DRAFT", dto.Status);
        Assert.Null(Assert.Single(dto.Groups).ComponentScore);
        Assert.Equal(3, dto.Blockers!.Count);
        Assert.Empty(Assert.Single(dto.Groups).Kpis);
    }

    [Fact]
    public async Task Calculate_AllowsRecalculationOfACalculatedEvaluation()
    {
        using var world = await World.CreateAsync();
        world.Evaluation.Status = PerformanceEvaluationStatus.Calculated;
        world.Evaluation.TotalScore = 50m;
        world.ConfirmZero(world.KpiSum, world.KpiAvg, world.KpiRatio);
        await world.SaveAsync();
        var formula = new FakeScoreFormula(new KpiScoreResult(null, null, null), 75m, 75m);

        var dto = await world.Service(formula).CalculateAsync(world.ManagerAccount.Id, world.Evaluation.Id);

        Assert.Equal("CALCULATED", dto.Status);
        Assert.Equal(75m, dto.TotalScore);
        Assert.Equal(Now, dto.CalculatedAt);
    }

    // ----- Errors ---------------------------------------------------------------------------

    [Fact]
    public async Task Calculate_WhenEvaluationDoesNotExist_ThrowsNotFound()
    {
        using var world = await World.CreateAsync();

        var ex = await Assert.ThrowsAsync<NotFoundException>(
            () => world.Service().CalculateAsync(world.ManagerAccount.Id, Guid.NewGuid()));

        Assert.Equal(ErrorCodes.NotFound, ex.ErrorCode);
    }

    [Theory]
    [InlineData(PerformanceEvaluationStatus.Submitted)]
    [InlineData(PerformanceEvaluationStatus.Final)]
    [InlineData(PerformanceEvaluationStatus.Disputed)]
    public async Task Calculate_WhenEvaluationIsPastCalculation_ThrowsConflict(PerformanceEvaluationStatus status)
    {
        using var world = await World.CreateAsync();
        world.Evaluation.Status = status;
        await world.SaveAsync();

        var ex = await Assert.ThrowsAsync<ConflictException>(
            () => world.Service().CalculateAsync(world.ManagerAccount.Id, world.Evaluation.Id));

        Assert.Equal(ErrorCodes.PerformanceEvaluationInvalidState, ex.ErrorCode);
        Assert.Equal(409, ex.StatusCode);
        Assert.Equal(0, await world.Db.PerformanceContributions.CountAsync());
    }

    [Theory]
    [InlineData(PeriodStatus.Locked)]
    [InlineData(PeriodStatus.Closed)]
    public async Task Calculate_WhenPeriodIsLockedOrClosed_ThrowsConflict(PeriodStatus status)
    {
        using var world = await World.CreateAsync();
        world.Period.Status = status;
        await world.SaveAsync();

        var ex = await Assert.ThrowsAsync<ConflictException>(
            () => world.Service().CalculateAsync(world.ManagerAccount.Id, world.Evaluation.Id));

        Assert.Equal(ErrorCodes.PeriodLocked, ex.ErrorCode);
    }

    [Theory]
    [InlineData(PeriodStatus.Open)]
    [InlineData(PeriodStatus.InReview)]
    public async Task Calculate_WhenPeriodIsOpenOrInReview_Succeeds(PeriodStatus status)
    {
        using var world = await World.CreateAsync();
        world.Period.Status = status;
        await world.SaveAsync();

        var dto = await world.Service().CalculateAsync(world.ManagerAccount.Id, world.Evaluation.Id);

        Assert.Equal(world.Evaluation.Id, dto.Id);
    }

    // ----- Authorization --------------------------------------------------------------------

    [Fact]
    public async Task Calculate_WithoutPermission_ThrowsForbidden()
    {
        using var world = await World.CreateAsync();

        await Assert.ThrowsAsync<ForbiddenException>(
            () => world.Service(scope: null).CalculateAsync(world.ManagerAccount.Id, world.Evaluation.Id));
    }

    [Fact]
    public async Task Calculate_WithOwnScope_ThrowsForbidden()
    {
        using var world = await World.CreateAsync();

        await Assert.ThrowsAsync<ForbiddenException>(
            () => world.Service(scope: PermissionScopes.Own).CalculateAsync(world.ManagerAccount.Id, world.Evaluation.Id));
    }

    [Fact]
    public async Task Calculate_ForEmployeeOutsideTheCallersDepartment_ThrowsForbidden()
    {
        using var world = await World.CreateAsync();

        var ex = await Assert.ThrowsAsync<ForbiddenException>(
            () => world.Service().CalculateAsync(world.OtherDeptManagerAccount.Id, world.Evaluation.Id));

        Assert.Equal(403, ex.StatusCode);
        Assert.Equal(0, await world.Db.PerformanceContributions.CountAsync());
        Assert.Equal(0, await world.Db.ActualProgresses.CountAsync());
    }

    [Fact]
    public async Task Calculate_WithBranchScope_AllowsEmployeesOfSiblingDepartments()
    {
        using var world = await World.CreateAsync();

        var dto = await world.Service(scope: PermissionScopes.Branch)
            .CalculateAsync(world.OtherDeptManagerAccount.Id, world.Evaluation.Id);

        Assert.Equal(world.Evaluation.Id, dto.Id);
    }

    [Fact]
    public async Task Calculate_WithAllScope_AllowsAnyEmployee()
    {
        using var world = await World.CreateAsync();

        var dto = await world.Service(scope: PermissionScopes.All)
            .CalculateAsync(world.OtherDeptManagerAccount.Id, world.Evaluation.Id);

        Assert.Equal(world.Evaluation.Id, dto.Id);
    }

    [Fact]
    public async Task Calculate_WithDepartmentScope_AllowsEmployeesOfDescendantTeams()
    {
        using var world = await World.CreateAsync();

        var dto = await world.Service().CalculateAsync(world.ManagerAccount.Id, world.Evaluation.Id);

        Assert.Equal(world.Employee.Id, dto.EmployeeId);
    }

    [Fact]
    public async Task Calculate_WithLockedAccount_ThrowsForbidden()
    {
        using var world = await World.CreateAsync();
        world.ManagerAccount.IsLocked = true;
        await world.SaveAsync();

        await Assert.ThrowsAsync<ForbiddenException>(
            () => world.Service().CalculateAsync(world.ManagerAccount.Id, world.Evaluation.Id));
    }

    [Fact]
    public async Task Calculate_WithInactiveEmployee_ThrowsForbidden()
    {
        using var world = await World.CreateAsync();
        world.Manager.Status = EmployeeStatus.Inactive;
        await world.SaveAsync();

        await Assert.ThrowsAsync<ForbiddenException>(
            () => world.Service().CalculateAsync(world.ManagerAccount.Id, world.Evaluation.Id));
    }

    [Fact]
    public async Task Calculate_WithUnknownAccount_ThrowsForbidden()
    {
        using var world = await World.CreateAsync();

        await Assert.ThrowsAsync<ForbiddenException>(
            () => world.Service().CalculateAsync(Guid.NewGuid(), world.Evaluation.Id));
    }

    // ----- Fixture --------------------------------------------------------------------------

    private sealed class World : IDisposable
    {
        private readonly Dictionary<(Guid KpiId, Guid EmployeeId), TargetAssignment> _carriers = [];

        public required AppDbContext Db { get; init; }
        public required Department Branch { get; init; }
        public required Department DeptA { get; init; }
        public required Department DeptB { get; init; }
        public required Department TeamA1 { get; init; }
        public required Employee Employee { get; init; }
        public required Employee OtherEmployee { get; init; }
        public required Employee Manager { get; init; }
        public required Account ManagerAccount { get; init; }
        public required Account OtherDeptManagerAccount { get; init; }
        public required EvaluationPeriod Period { get; init; }
        public required Dictionary<DateOnly, Guid> DayPeriods { get; init; }
        public required KpiDefinition KpiSum { get; init; }
        public required KpiDefinition KpiRatio { get; init; }
        public required KpiDefinition KpiAvg { get; init; }
        public required EvaluationProfileItem RootItem { get; init; }
        public required PerformanceEvaluation Evaluation { get; init; }

        public static async Task<World> CreateAsync()
        {
            var options = new DbContextOptionsBuilder<AppDbContext>()
                .UseInMemoryDatabase(Guid.NewGuid().ToString())
                .Options;
            var db = new AppDbContext(options);

            var branch = Dept("BR", DepartmentLevelType.Branch, null);
            var depts = Dept("DA", DepartmentLevelType.Department, branch.Id);
            var deptB = Dept("DB", DepartmentLevelType.Department, branch.Id);
            var team = Dept("TA1", DepartmentLevelType.Team, depts.Id);
            db.Departments.AddRange(branch, depts, deptB, team);

            var position = new JobPosition
            {
                Id = Guid.NewGuid(),
                Code = "POS",
                Title = "Position",
                Status = RecordStatus.Active,
                UpdatedAt = Now,
            };
            db.JobPositions.Add(position);

            var employee = Person("E001", team, position);
            var other = Person("E002", team, position);
            var manager = Person("M001", depts, position);
            var otherManager = Person("M002", deptB, position);
            db.Employees.AddRange(employee, other, manager, otherManager);

            var managerAccount = Login(manager);
            var otherManagerAccount = Login(otherManager);
            db.Accounts.AddRange(managerAccount, otherManagerAccount);

            var group = new KpiGroup
            {
                Id = Guid.NewGuid(),
                Code = "KD",
                Name = "Kinh doanh",
                Status = KpiStatus.Active,
                UpdatedAt = Now,
            };
            db.KpiGroups.Add(group);

            var sum = Kpi("SUM", group, KpiAggregationType.Sum, KpiDirection.HigherBetter, 150m);
            var ratio = Kpi("RATIO", group, KpiAggregationType.Ratio, KpiDirection.LowerBetter, 120m);
            var avg = Kpi("AVG", group, KpiAggregationType.Avg, KpiDirection.HigherBetter, null);
            db.KpiDefinitions.AddRange(sum, ratio, avg);

            var profile = new EvaluationProfile
            {
                Id = Guid.NewGuid(),
                JobPositionId = position.Id,
                Code = "EP",
                Name = "Profile",
                Version = 1,
                EffectiveFrom = PeriodStart,
                Status = EvaluationProfileStatus.Active,
                ApprovedAt = new DateTimeOffset(2025, 12, 20, 2, 0, 0, TimeSpan.Zero),
                UpdatedAt = Now,
            };
            db.EvaluationProfiles.Add(profile);

            // One root group (70) with the three KPIs beneath it; the siblings total 100 (SUM 50, AVG 30, RATIO 20).
            var rootItem = new EvaluationProfileItem
            {
                Id = Guid.NewGuid(),
                EvaluationProfileId = profile.Id,
                Name = "Kinh doanh",
                WeightPercent = 70m,
                DisplayOrder = 1,
                UpdatedAt = Now,
            };
            db.EvaluationProfileItems.AddRange(
                rootItem,
                Leaf(profile, rootItem, sum, 50m, 1),
                Leaf(profile, rootItem, avg, 30m, 2),
                Leaf(profile, rootItem, ratio, 20m, 3));
            var period = new EvaluationPeriod
            {
                Id = Guid.NewGuid(),
                Code = "2026-10",
                Name = "ThÃƒÂ¡ng 10/2026",
                PeriodType = PeriodType.Month,
                StartDate = PeriodStart,
                EndDate = PeriodEnd,
                Status = PeriodStatus.Open,
                UpdatedAt = Now,
            };
            db.EvaluationPeriods.Add(period);

            var dayPeriods = new Dictionary<DateOnly, Guid>();
            foreach (var day in new[] { 10, 11 })
            {
                var date = new DateOnly(2026, 10, day);
                var dayPeriod = new EvaluationPeriod
                {
                    Id = Guid.NewGuid(),
                    Code = $"D{date:yyyy-MM-dd}",
                    Name = $"NgÃƒÂ y {date:dd/MM/yyyy}",
                    PeriodType = PeriodType.Day,
                    ParentPeriodId = period.Id,
                    StartDate = date,
                    EndDate = date,
                    Status = PeriodStatus.Open,
                    UpdatedAt = Now,
                };
                db.EvaluationPeriods.Add(dayPeriod);
                dayPeriods[date] = dayPeriod.Id;
            }

            var evaluation = new PerformanceEvaluation
            {
                Id = Guid.NewGuid(),
                EmployeeId = employee.Id,
                EvaluationPeriodId = period.Id,
                EvaluationProfileId = profile.Id,
                Status = PerformanceEvaluationStatus.Draft,
                UpdatedAt = Now,
            };
            db.PerformanceEvaluations.Add(evaluation);

            await db.SaveChangesAsync();

            return new World
            {
                Db = db,
                Branch = branch,
                DeptA = depts,
                DeptB = deptB,
                TeamA1 = team,
                Employee = employee,
                OtherEmployee = other,
                Manager = manager,
                ManagerAccount = managerAccount,
                OtherDeptManagerAccount = otherManagerAccount,
                Period = period,
                DayPeriods = dayPeriods,
                KpiSum = sum,
                KpiRatio = ratio,
                KpiAvg = avg,
                RootItem = rootItem,
                Evaluation = evaluation,
            };
        }

        public PerformanceEvaluationService Service(
            IPerformanceScoreFormula? formula = null,
            string? scope = PermissionScopes.Dept) =>
            new(
                Db,
                new FakePermissions(scope),
                new PerformanceScoreCalculator(Db, formula ?? new PerformanceScoreFormula()),
                new FixedTime(Now),
                NullLogger<PerformanceEvaluationService>.Instance);

        public Task<int> SaveAsync() => Db.SaveChangesAsync();

        public TargetAssignment AddTarget(
            KpiDefinition kpi,
            decimal value,
            bool employeeLevel,
            int version,
            TargetAssignmentStatus status = TargetAssignmentStatus.Active,
            Guid? departmentId = null)
        {
            var target = new TargetAssignment
            {
                Id = Guid.NewGuid(),
                KpiDefinitionId = kpi.Id,
                EmployeeId = employeeLevel ? Employee.Id : null,
                DepartmentId = employeeLevel ? null : departmentId ?? TeamA1.Id,
                EvaluationPeriodId = Period.Id,
                Version = version,
                TargetValue = value,
                Status = status,
                CreatedAt = Now,
                UpdatedAt = Now,
            };
            Db.TargetAssignments.Add(target);
            return target;
        }

        /// <summary>
        /// Records progress on the owner's own target for the KPI, as verification does.
        /// The carrier target is superseded so it never competes in target resolution.
        /// </summary>
        public ActualProgress AddProgress(
            KpiDefinition kpi,
            decimal value,
            decimal? denominator,
            DateTimeOffset recordedAt,
            Employee? owner = null,
            ActualProgressStatus status = ActualProgressStatus.Valid)
        {
            var employee = owner ?? Employee;
            if (!_carriers.TryGetValue((kpi.Id, employee.Id), out var carrier))
            {
                carrier = new TargetAssignment
                {
                    Id = Guid.NewGuid(),
                    KpiDefinitionId = kpi.Id,
                    EmployeeId = employee.Id,
                    EvaluationPeriodId = Period.Id,
                    Version = 1,
                    TargetValue = 0m,
                    Status = TargetAssignmentStatus.Superseded,
                    CreatedAt = Now,
                    UpdatedAt = Now,
                };
                Db.TargetAssignments.Add(carrier);
                _carriers[(kpi.Id, employee.Id)] = carrier;
            }

            var progress = new ActualProgress
            {
                Id = Guid.NewGuid(),
                TargetAssignmentId = carrier.Id,
                ProgressDate = DateOnly.FromDateTime(recordedAt.UtcDateTime),
                Value = value,
                Denominator = denominator,
                Status = status,
                UpdatedAt = Now,
            };
            Db.ActualProgresses.Add(progress);
            return progress;
        }

        /// <summary>
        /// Gives the KPIs (AVG and RATIO by default) a target and a recorded actual of 0: a real zero, not a gap (P5X-03).
        /// </summary>
        public void ConfirmZero(params KpiDefinition[] kpis)
        {
            KpiRatio.Direction = KpiDirection.HigherBetter; // 0 on a lower-is-better KPI would be the best result
            foreach (var kpi in kpis.Length == 0 ? [KpiAvg, KpiRatio] : kpis)
            {
                AddTarget(kpi, 100m, employeeLevel: false, version: 1);
                AddProgress(kpi, 0m, kpi == KpiRatio ? 10m : null, Day10);
            }
        }

        /// <summary>Records a verified result that fed the progress row with its real amount and its multiplied value.</summary>
        public WorkResultItem AddResultItem(ActualProgress progress, decimal rawValue, decimal value, VerifiedResultStatus status)
        {
            var result = new VerifiedWorkResult
            {
                Id = Guid.NewGuid(),
                VerificationId = Guid.NewGuid(),
                VerifiedAt = Now,
                UpdatedAt = Now,
                Status = status,
            };
            var item = new WorkResultItem
            {
                Id = Guid.NewGuid(),
                VerifiedWorkResultId = result.Id,
                ActualProgressId = progress.Id,
                EmployeeId = Employee.Id,
                RawValue = rawValue,
                Value = value,
                MultiplierApplied = rawValue == 0m ? 1m : value / rawValue,
                UpdatedAt = Now,
            };
            Db.VerifiedWorkResults.Add(result);
            Db.WorkResultItems.Add(item);
            return item;
        }

        public void Dispose() => Db.Dispose();

        private static EvaluationProfileItem Leaf(
            EvaluationProfile profile,
            EvaluationProfileItem parent,
            KpiDefinition kpi,
            decimal weight,
            int order) => new()
            {
                Id = Guid.NewGuid(),
                EvaluationProfileId = profile.Id,
                ParentItemId = parent.Id,
                KpiDefinitionId = kpi.Id,
                WeightPercent = weight,
                DisplayOrder = order,
                UpdatedAt = Now,
            };

        private static Department Dept(string code, DepartmentLevelType level, Guid? parentId) => new()
        {
            Id = Guid.NewGuid(),
            Code = code,
            Name = code,
            LevelType = level,
            ParentDepartmentId = parentId,
            Status = RecordStatus.Active,
            UpdatedAt = Now,
        };

        private static Employee Person(string code, Department department, JobPosition position) => new()
        {
            Id = Guid.NewGuid(),
            EmployeeCode = code,
            FullName = code,
            Email = $"{code.ToLowerInvariant()}@example.test",
            DepartmentId = department.Id,
            JobPositionId = position.Id,
            Status = EmployeeStatus.Active,
            LastSyncAt = Now,
            UpdatedAt = Now,
        };

        private static Account Login(Employee employee) => new()
        {
            Id = Guid.NewGuid(),
            EmployeeId = employee.Id,
            Username = employee.Email,
            PasswordHash = "hash",
            LastSyncAt = Now,
            UpdatedAt = Now,
        };

        private static KpiDefinition Kpi(
            string code,
            KpiGroup group,
            KpiAggregationType aggregation,
            KpiDirection direction,
            decimal? max) => new()
            {
                Id = Guid.NewGuid(),
                KpiGroupId = group.Id,
                Code = code,
                Name = code,
                Unit = "unit",
                AggregationType = aggregation,
                Direction = direction,
                MaxAchievementPercent = max,
                Status = KpiStatus.Active,
                UpdatedAt = Now,
            };
    }

    private sealed class FakeScoreFormula(KpiScoreResult kpiScore, decimal? groupScore, decimal? totalScore)
        : IPerformanceScoreFormula
    {
        public List<KpiScoreInput> KpiInputs { get; } = [];
        public List<GroupScoreInput> GroupInputs { get; } = [];
        public List<IReadOnlyList<GroupScoreEntry>> TotalInputs { get; } = [];

        public KpiScoreResult CalculateKpi(KpiScoreInput input)
        {
            KpiInputs.Add(input);
            return kpiScore;
        }

        public decimal? CalculateGroup(GroupScoreInput input)
        {
            GroupInputs.Add(input);
            return groupScore;
        }

        public decimal? CalculateTotal(IReadOnlyList<GroupScoreEntry> groups)
        {
            TotalInputs.Add(groups);
            return totalScore;
        }
    }

    private sealed class FixedTime(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now;
    }

    private sealed class FakePermissions(string? scope) : IPermissionService
    {
        public Task<UserPermissionsResponseDto?> GetUserPermissionsAsync(Guid id, CancellationToken cancellationToken) =>
            Task.FromResult<UserPermissionsResponseDto?>(null);

        public Task<IReadOnlyList<UserPermissionDto>> GetEffectivePermissionsAsync(Guid id, CancellationToken cancellationToken)
        {
            IReadOnlyList<UserPermissionDto> result = scope is null
                ? []
                : [new UserPermissionDto("evaluation", "calculate", scope, "EVALUATION_CALCULATE")];
            return Task.FromResult(result);
        }

        public Task<bool> HasPermissionAsync(Guid id, string resource, string action, string requiredScope, CancellationToken cancellationToken) =>
            Task.FromResult(false);

        public Task InvalidateUserPermissionsAsync(Guid id, CancellationToken cancellationToken) => Task.CompletedTask;

        public Task InvalidateRolePermissionsAsync(Guid roleId, CancellationToken cancellationToken) => Task.CompletedTask;
    }
}
