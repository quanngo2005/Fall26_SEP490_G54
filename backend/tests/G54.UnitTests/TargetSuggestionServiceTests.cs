using G54.BLL.Common;
using G54.BLL.Dtos.TargetAllocation;
using G54.BLL.Services;
using G54.DAL;
using G54.DAL.Entities;
using G54.DAL.Uow;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace G54.UnitTests;

/// <summary>
/// In-memory service tests and pure-math tests for the Target Allocation v3 suggestion engine.
/// </summary>
public sealed class TargetSuggestionServiceTests
{
    [Theory]
    [InlineData(SuggestionRoundingModeWire.Nearest, SuggestionRemainderMethodWire.LargestRemainder, false)]
    [InlineData(SuggestionRoundingModeWire.Up, SuggestionRemainderMethodWire.LargestRemainder, false)]
    [InlineData(SuggestionRoundingModeWire.Down, SuggestionRemainderMethodWire.LargestRemainder, false)]
    [InlineData(SuggestionRoundingModeWire.Nearest, SuggestionRemainderMethodWire.Buffer, false)]
    [InlineData(SuggestionRoundingModeWire.Up, SuggestionRemainderMethodWire.Buffer, false)]
    [InlineData(SuggestionRoundingModeWire.Down, SuggestionRemainderMethodWire.Buffer, false)]
    [InlineData(SuggestionRoundingModeWire.Nearest, SuggestionRemainderMethodWire.LargestRemainder, true)]
    [InlineData(SuggestionRoundingModeWire.Up, SuggestionRemainderMethodWire.LargestRemainder, true)]
    [InlineData(SuggestionRoundingModeWire.Down, SuggestionRemainderMethodWire.LargestRemainder, true)]
    [InlineData(SuggestionRoundingModeWire.Nearest, SuggestionRemainderMethodWire.Buffer, true)]
    [InlineData(SuggestionRoundingModeWire.Up, SuggestionRemainderMethodWire.Buffer, true)]
    [InlineData(SuggestionRoundingModeWire.Down, SuggestionRemainderMethodWire.Buffer, true)]
    public async Task EmptyOnly_FourthEmployeeGetsExactlyTheUnallocatedAmount(
        string mode, string remainder, bool closeFirstQuarter)
    {
        var (result, current, emptyEmployeeId, parentQuarters) = await SuggestRemainingAsync(mode, remainder, closeFirstQuarter);
        var byEmployee = result.Cells.ToDictionary(cell => cell.UnitId);
        Assert.Equal(4, byEmployee.Count);
        foreach (var value in current)
        {
            var cell = byEmployee[value.UnitId];
            Assert.False(cell.Overwritten);
            Assert.Equal((value.Year, value.Q1, value.Q2, value.Q3, value.Q4),
                (cell.Year, cell.Q1, cell.Q2, cell.Q3, cell.Q4));
        }

        var filled = byEmployee[emptyEmployeeId];
        Assert.True(filled.Overwritten);
        Assert.Equal(145m, filled.Year);
        Assert.Equal(145m, filled.Q1 + filled.Q2 + filled.Q3 + filled.Q4);
        Assert.Equal(989m, result.Cells.Sum(cell => cell.Year));
        decimal[] quarterTotals = [result.Cells.Sum(cell => cell.Q1), result.Cells.Sum(cell => cell.Q2),
            result.Cells.Sum(cell => cell.Q3), result.Cells.Sum(cell => cell.Q4)];
        Assert.Equal(parentQuarters, quarterTotals);
        Assert.True(result.SumMatches);
        Assert.Empty(result.LockedQuarterMismatches ?? []);
    }

    [Fact]
    public async Task EmptyOnly_StoredLockedQuartersExceedTheDraftRemainder_ReturnsNoOverwrites()
    {
        var (result, _, _, _) = await SuggestRemainingAsync(
            SuggestionRoundingModeWire.Nearest, SuggestionRemainderMethodWire.LargestRemainder,
            closeFirstQuarter: true, storedLockConflict: true);

        Assert.DoesNotContain(result.Cells, cell => cell.Overwritten);
        Assert.False(result.SumMatches);
        Assert.Contains(result.Warnings, warning => warning.Contains("1.055") && warning.Contains("989"));
        Assert.Equal("New payment accounts", result.KpiName);
        Assert.Equal(
            new SuggestionLockedQuarterMismatchDto[] { new(1, -22m), new(2, -22m), new(3, -22m) },
            result.LockedQuarterMismatches);
        Assert.DoesNotContain(result.Warnings, warning => warning.Contains("(đã khóa):"));
    }

    private static async Task<(SuggestedKpiDto Result, List<SuggestionCurrentValueDto> Current, Guid EmptyEmployeeId, decimal[] ParentQuarters)>
        SuggestRemainingAsync(string mode, string remainder, bool closeFirstQuarter, bool storedLockConflict = false)
    {
        await using var db = new AppDbContext(new DbContextOptionsBuilder<AppDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
        var year = DateTime.UtcNow.Year + 1;
        var yearPeriod = new EvaluationPeriod
        {
            Id = Guid.NewGuid(),
            Code = "Y",
            Name = "Year",
            PeriodType = PeriodType.Year,
            StartDate = new DateOnly(year, 1, 1),
            EndDate = new DateOnly(year, 12, 31),
            Status = PeriodStatus.Open,
        };
        var department = new Department
        {
            Id = Guid.NewGuid(),
            Code = "D",
            Name = "Department",
            LevelType = DepartmentLevelType.Department,
        };
        var job = new JobPosition { Id = Guid.NewGuid(), Code = "JOB", Title = "Job" };
        var group = new KpiGroup { Id = Guid.NewGuid(), Code = "G", Name = "Group" };
        var kpi = new KpiDefinition
        {
            Id = Guid.NewGuid(),
            KpiGroupId = group.Id,
            Code = "K",
            Name = "New payment accounts",
            Unit = "count",
            AggregationType = KpiAggregationType.Sum,
        };
        var workType = new WorkType { Id = Guid.NewGuid(), Code = "WT", Name = "Work type" };
        var employees = Enumerable.Range(1, 4).Select(i => new Employee
        {
            Id = Guid.NewGuid(),
            EmployeeCode = $"E{i}",
            FullName = $"Employee {i}",
            Email = $"e{i}@example.test",
            DepartmentId = department.Id,
            JobPositionId = job.Id,
            Status = EmployeeStatus.Active,
        }).ToArray();

        var departmentYear = new TargetAssignment
        {
            Id = Guid.NewGuid(),
            DepartmentId = department.Id,
            KpiDefinitionId = kpi.Id,
            EvaluationPeriodId = yearPeriod.Id,
            ParentAssignmentId = Guid.NewGuid(),
            SplitDimension = TargetSplitDimension.Org,
            TargetValue = 989m,
            Status = TargetAssignmentStatus.Active,
        };
        db.AddRange(yearPeriod, department, job, group, kpi, workType, departmentYear,
            new JobPositionWorkType { Id = Guid.NewGuid(), JobPositionId = job.Id, WorkTypeId = workType.Id },
            new WorkTypeKpi { Id = Guid.NewGuid(), WorkTypeId = workType.Id, KpiDefinitionId = kpi.Id, EffectiveFrom = yearPeriod.StartDate });
        db.Employees.AddRange(employees);

        var fourthEmployeeYear = new TargetAssignment
        {
            Id = Guid.NewGuid(),
            EmployeeId = employees[3].Id,
            KpiDefinitionId = kpi.Id,
            EvaluationPeriodId = yearPeriod.Id,
            ParentAssignmentId = departmentYear.Id,
            SplitDimension = TargetSplitDimension.Org,
            TargetValue = 240m,
        };
        if (storedLockConflict)
        {
            db.TargetAssignments.Add(fourthEmployeeYear);
        }

        // Closed Q1 is already fully allocated; when open, the fourth employee has room in every quarter.
        decimal[] parentQuarters = closeFirstQuarter ? [82m, 200m, 300m, 407m] : [100m, 200m, 300m, 389m];
        decimal[] storedEmployeeQuarters = [49m, 55m, 60m, 76m];
        if (storedLockConflict)
        {
            parentQuarters = [198m, 227m, 247m, 317m];
        }

        for (var q = 0; q < parentQuarters.Length; q++)
        {
            var start = new DateOnly(year, 1 + 3 * q, 1);
            var quarter = new EvaluationPeriod
            {
                Id = Guid.NewGuid(),
                Code = $"Q{q + 1}",
                Name = $"Quarter {q + 1}",
                PeriodType = PeriodType.Quarter,
                StartDate = start,
                EndDate = start.AddMonths(3).AddDays(-1),
                Status = (q == 0 && closeFirstQuarter) || (q < 3 && storedLockConflict) ? PeriodStatus.Closed : PeriodStatus.Open,
            };
            db.AddRange(quarter, new TargetAssignment
            {
                Id = Guid.NewGuid(),
                DepartmentId = department.Id,
                KpiDefinitionId = kpi.Id,
                EvaluationPeriodId = quarter.Id,
                ParentAssignmentId = departmentYear.Id,
                SplitDimension = TargetSplitDimension.Period,
                TargetValue = parentQuarters[q],
            });
            if (storedLockConflict)
            {
                db.TargetAssignments.Add(new TargetAssignment
                {
                    Id = Guid.NewGuid(),
                    EmployeeId = fourthEmployeeYear.EmployeeId,
                    KpiDefinitionId = kpi.Id,
                    EvaluationPeriodId = quarter.Id,
                    ParentAssignmentId = fourthEmployeeYear.Id,
                    SplitDimension = TargetSplitDimension.Period,
                    TargetValue = storedEmployeeQuarters[q],
                });
            }
        }

        await db.SaveChangesAsync();

        List<SuggestionCurrentValueDto> current =
        [
            new(employees[0].Id, 265m, 25m, 55m, 80m, 105m, false, kpi.Id),
            new(employees[1].Id, 273m, 27m, 54m, 82m, 110m, false, kpi.Id),
            new(employees[2].Id, 306m, 30m, 61m, 91m, 124m, false, kpi.Id),
        ];
        if (storedLockConflict)
        {
            current =
            [
                new(employees[0].Id, 265m, 54m, 61m, 65m, 85m, false, kpi.Id),
                new(employees[1].Id, 273m, 55m, 63m, 68m, 87m, false, kpi.Id),
                new(employees[2].Id, 306m, 62m, 70m, 76m, 98m, false, kpi.Id),
            ];
        }

        var emptyEmployeeId = employees[3].Id;
        var request = new SuggestTargetsRequest(
            3, SuggestionBasis.TargetLastYear, departmentYear.Id, [kpi.Id], null, SuggestionEmployeeScope.All,
            SuggestionPeriodScope.YearPlus4Q, SuggestionOverwrite.EmptyOnly,
            [.. current, new SuggestionCurrentValueDto(emptyEmployeeId, null, null, null, null, null, false, kpi.Id)],
            new SuggestionRoundingDto(null, 10m, mode),
            new SuggestionRemainderDto(remainder, remainder == SuggestionRemainderMethodWire.Buffer ? emptyEmployeeId : null));
        var service = new TargetSuggestionService(
            new UnitOfWork(db), db, new AllocationPermissions(admin: true), Options.Create(new SystemParametersOptions()));

        var response = await service.SuggestAsync(year, request, Guid.NewGuid(), CancellationToken.None);

        return (Assert.Single(response.Kpis), current, emptyEmployeeId, parentQuarters);
    }

    // =========================================================================
    // RoundToStep
    // =========================================================================

    // xUnit [Theory]/[InlineData] values must be public-visible, so the (internal) mode travels as an int and is
    // cast back just inside the test body.
    [Theory]
    [InlineData(1_234_567, 1_000_000, (int)SuggestionRoundingMode.Nearest, 1_000_000)]
    [InlineData(1_634_567, 1_000_000, (int)SuggestionRoundingMode.Nearest, 2_000_000)]
    [InlineData(1_234_567, 1_000_000, (int)SuggestionRoundingMode.Up, 2_000_000)]
    [InlineData(1_234_567, 1_000_000, (int)SuggestionRoundingMode.Down, 1_000_000)]
    [InlineData(2_000_000, 1_000_000, (int)SuggestionRoundingMode.Nearest, 2_000_000)]
    public void RoundToStep_RoundsToTheRequestedStepAndDirection(decimal value, decimal step, int modeValue, decimal expected)
    {
        Assert.Equal(expected, SuggestionMath.RoundToStep(value, step, (SuggestionRoundingMode)modeValue));
    }

    [Fact]
    public void RoundToStep_NonPositiveStep_ReturnsValueUnchanged()
    {
        Assert.Equal(1_234_567m, SuggestionMath.RoundToStep(1_234_567m, 0m, SuggestionRoundingMode.Nearest));
        Assert.Equal(1_234_567m, SuggestionMath.RoundToStep(1_234_567m, -5m, SuggestionRoundingMode.Up));
    }

    // =========================================================================
    // DistributeByShare: the invariant that must always hold is sum(result) == total.
    // =========================================================================

    [Theory]
    [InlineData((int)SuggestionRoundingMode.Nearest)]
    [InlineData((int)SuggestionRoundingMode.Up)]
    [InlineData((int)SuggestionRoundingMode.Down)]
    public void DistributeByShare_SumIsPreservedAfterRounding_ForEveryMode(int modeValue)
    {
        var mode = (SuggestionRoundingMode)modeValue;
        decimal[] weights = [1_320_000_000m, 1_440_000_000m, 1_500_000_000m, 1_740_000_000m];
        var result = SuggestionMath.DistributeByShare(6_000_000_000m, weights, 10_000_000m, mode, SuggestionRemainderMethod.LargestRemainder);

        Assert.Equal(6_000_000_000m, result.Sum());
        Assert.All(result, v => Assert.Equal(0m, v % 10_000_000m));
    }

    [Fact]
    public void DistributeByShare_SumIsPreserved_WhenStepDoesNotDivideWeightsEvenly()
    {
        decimal[] weights = [1m, 1m, 1m]; // 1,000/3 is not a whole number of steps
        var result = SuggestionMath.DistributeByShare(1_000m, weights, 1m, SuggestionRoundingMode.Nearest, SuggestionRemainderMethod.LargestRemainder);

        Assert.Equal(1_000m, result.Sum());
    }

    [Fact]
    public void DistributeByShare_LargestRemainder_BreaksTiesByWeightThenIndex()
    {
        // Four equal-weight cells splitting 1,003 at a step of 1 leaves a remainder of 3 units; with every weight
        // (and therefore every fractional remainder) tied, the lowest-index cells win, deterministically.
        decimal[] weights = [1m, 1m, 1m, 1m];
        var result = SuggestionMath.DistributeByShare(1_003m, weights, 1m, SuggestionRoundingMode.Down, SuggestionRemainderMethod.LargestRemainder);

        Assert.Equal(1_003m, result.Sum());
        Assert.Equal([251m, 251m, 251m, 250m], result);
    }

    [Fact]
    public void DistributeByShare_LargestRemainder_PrefersTheCellRoundedDownTheMost()
    {
        // Ideal shares (weights [1,2,3,4] of total 110): [11, 22, 33, 44]. DOWN-rounded to a step of 10:
        // [10, 20, 30, 40] (sum 100, diff 10 = exactly one step). Every cell's fractional remainder differs
        // ([1, 2, 3, 4]); the largest (the last cell, rounded down the most in absolute terms) gets the extra step.
        decimal[] weights = [1m, 2m, 3m, 4m];
        var result = SuggestionMath.DistributeByShare(110m, weights, 10m, SuggestionRoundingMode.Down, SuggestionRemainderMethod.LargestRemainder);

        Assert.Equal(110m, result.Sum());
        Assert.Equal([10m, 20m, 30m, 50m], result);
    }

    [Fact]
    public void DistributeByShare_Buffer_AbsorbsTheWholeRemainderIntoTheChosenCell()
    {
        decimal[] weights = [1m, 1m, 1m];
        var result = SuggestionMath.DistributeByShare(1_000m, weights, 1m, SuggestionRoundingMode.Down, SuggestionRemainderMethod.Buffer, bufferIndex: 2);

        Assert.Equal(1_000m, result.Sum());
        Assert.Equal(333m, result[0]);
        Assert.Equal(333m, result[1]);
        Assert.Equal(334m, result[2]); // 1,000 - 333 - 333
    }

    [Fact]
    public void DistributeByShare_Buffer_DefaultsToTheLastCellWhenNoIndexGiven()
    {
        decimal[] weights = [1m, 1m, 1m];
        var result = SuggestionMath.DistributeByShare(1_000m, weights, 1m, SuggestionRoundingMode.Down, SuggestionRemainderMethod.Buffer);

        Assert.Equal(1_000m, result.Sum());
        Assert.Equal(334m, result[^1]);
    }

    [Fact]
    public void DistributeByShare_UpMode_StillClosesANegativeRemainderByTakingStepsBack()
    {
        // UP rounds every ideal share (3.33, 3.33, 3.33) up to 4 first, overshooting the total of 10 by 2; the
        // overshoot (a negative diff, exactly 2 whole steps) must be removed by taking a step back from cells,
        // never by an equal split, and the result must still sum to the total.
        decimal[] weights = [1m, 1m, 1m];
        var result = SuggestionMath.DistributeByShare(10m, weights, 1m, SuggestionRoundingMode.Up, SuggestionRemainderMethod.LargestRemainder);

        Assert.Equal(10m, result.Sum());
        Assert.Equal([3m, 3m, 4m], result);
        Assert.All(result, v => Assert.True(v >= 0m));
    }

    [Fact]
    public void DistributeByShare_StepLessThanOrEqualToZero_ExactProportionalSplitStillSumsToTotal()
    {
        decimal[] weights = [1m, 2m, 7m];
        var result = SuggestionMath.DistributeByShare(1_000m, weights, 0m, SuggestionRoundingMode.Nearest, SuggestionRemainderMethod.LargestRemainder);

        Assert.Equal(1_000m, result.Sum());
    }

    [Fact]
    public void DistributeByShare_ZeroWeightSum_ThrowsInsteadOfFallingBackToAnEqualSplit()
    {
        // "No equal split anywhere" (docs/plans/TARGET_ALLOCATION_V3_DECISIONS.md, D6): a unit set with no history
        // and no fallback weight must never be silently split evenly by this function; the caller is expected to
        // resolve that case upstream (typically a KPI-level disabledReason = "no_history").
        decimal[] weights = [0m, 0m, 0m];
        Assert.Throws<ArgumentException>(() => SuggestionMath.DistributeByShare(900m, weights, 10m, SuggestionRoundingMode.Nearest, SuggestionRemainderMethod.LargestRemainder));
    }

    [Fact]
    public void DistributeByShare_NegativeWeightSum_Throws()
    {
        decimal[] weights = [-5m, -5m];
        Assert.Throws<ArgumentException>(() => SuggestionMath.DistributeByShare(100m, weights, 10m, SuggestionRoundingMode.Nearest, SuggestionRemainderMethod.LargestRemainder));
    }

    [Fact]
    public void DistributeByShare_SingleWeight_ReturnsTheWholeTotal()
    {
        var result = SuggestionMath.DistributeByShare(500m, [1m], 10m, SuggestionRoundingMode.Nearest, SuggestionRemainderMethod.LargestRemainder);

        Assert.Equal([500m], result);
    }

    [Fact]
    public void DistributeByShare_EmptyWeights_ReturnsEmpty()
    {
        var result = SuggestionMath.DistributeByShare(500m, [], 10m, SuggestionRoundingMode.Nearest, SuggestionRemainderMethod.LargestRemainder);

        Assert.Empty(result);
    }

    [Fact]
    public void DistributeByShare_WeightsProportionalToIdealShares()
    {
        // A department with twice the previous-year weight of another should end up with roughly twice the share.
        decimal[] weights = [1m, 2m];
        var result = SuggestionMath.DistributeByShare(300m, weights, 1m, SuggestionRoundingMode.Nearest, SuggestionRemainderMethod.LargestRemainder);

        Assert.Equal(300m, result.Sum());
        Assert.Equal(100m, result[0]);
        Assert.Equal(200m, result[1]);
    }

    // =========================================================================
    // No-history fallback weights
    // =========================================================================

    [Fact]
    public void ProgressiveQuarterWeights_SplitTenTwentyThirtyForty_AndKeepTheExactSum()
    {
        var result = SuggestionMath.DistributeByShare(
            1_000_000_000m, SuggestionMath.ProgressiveQuarterWeights, 10_000_000m, SuggestionRoundingMode.Nearest, SuggestionRemainderMethod.LargestRemainder);

        Assert.Equal([100_000_000m, 200_000_000m, 300_000_000m, 400_000_000m], result);
    }

    [Fact]
    public void ProgressiveQuarterWeights_ClosesTheRemainderOnTheExactSum()
    {
        var result = SuggestionMath.DistributeByShare(
            1_000_000_001m, SuggestionMath.ProgressiveQuarterWeights, 1m, SuggestionRoundingMode.Nearest, SuggestionRemainderMethod.LargestRemainder);

        Assert.Equal(1_000_000_001m, result.Sum());
    }

    [Fact]
    public void QuarterShapeOrProgressive_KeepsAParentShapeAndFallsBackToProgressive()
    {
        decimal[] parent = [50m, 10m, 10m, 30m];

        Assert.Same(parent, SuggestionMath.QuarterShapeOrProgressive(parent));
        Assert.Same(SuggestionMath.ProgressiveQuarterWeights, SuggestionMath.QuarterShapeOrProgressive([0m, 0m, 0m, 0m]));
    }

    [Fact]
    public void HeadcountWeights_SplitTheYearByPeople()
    {
        // Tier 2 with no history: departments of 2, 3 and 5 people share 1000 as 200 / 300 / 500.
        var result = SuggestionMath.DistributeByShare(1000m, [2m, 3m, 5m], 1m, SuggestionRoundingMode.Nearest, SuggestionRemainderMethod.LargestRemainder);

        Assert.Equal([200m, 300m, 500m], result);
    }

    // =========================================================================
    // SplitIntoQuarters
    // =========================================================================

    [Fact]
    public void SplitIntoQuarters_RowsSumToYearAndColumnsToParentQuarters()
    {
        // Real case: department 7/8/9/10 = 34, employees 20 and 14.
        decimal[] rows = [20m, 14m];
        decimal[] parent = [7m, 8m, 9m, 10m];

        var result = SuggestionMath.SplitIntoQuarters(rows, [null, null], parent, 1m, SuggestionRoundingMode.Nearest);

        Assert.Equal(20m, result[0].Sum());
        Assert.Equal(14m, result[1].Sum());
        for (var q = 0; q < 4; q++)
        {
            Assert.Equal(parent[q], result[0][q] + result[1][q]);
        }
    }

    [Fact]
    public void SplitIntoQuarters_KeepsFixedRowAndFillsTheRestToTheColumns()
    {
        decimal[] fixedRow = [4m, 5m, 5m, 6m];
        var result = SuggestionMath.SplitIntoQuarters([20m, 14m], [fixedRow, null], [7m, 8m, 9m, 10m], 1m, SuggestionRoundingMode.Nearest);

        Assert.Equal(fixedRow, result[0]);
        Assert.Equal([3m, 3m, 4m, 4m], result[1]);
    }

    [Fact]
    public void SplitIntoQuarters_FallsBackToTheParentShapeWhenRowsDoNotAddUp()
    {
        var result = SuggestionMath.SplitIntoQuarters([10m], [null], [7m, 8m, 9m, 10m], 1m, SuggestionRoundingMode.Nearest);

        Assert.Equal(10m, result[0].Sum());
    }

    [Fact]
    public void DistributeByShare_OffGridTotal_DistributesWholeStepsByLargestRemainderBeforeSubStepResidual()
    {
        // total=1025 with step=10 and DOWN rounding gives base=[250,250,250,250], diff=25 (2 whole steps + 5).
        // Whole steps go to the first two cells by Largest Remainder tie-break, and only the sub-step 5 goes to cell 0.
        decimal[] weights = [1m, 1m, 1m, 1m];
        var result = SuggestionMath.DistributeByShare(1025m, weights, 10m, SuggestionRoundingMode.Down, SuggestionRemainderMethod.LargestRemainder);

        Assert.Equal(1025m, result.Sum());
        Assert.Equal([265m, 260m, 250m, 250m], result);
    }

    [Fact]
    public void DistributeByShare_BufferWithUpRounding_ClampsAtZeroAndShedsOvershoot()
    {
        // UP rounding gives [10, 10, 10] (sum 30, diff -20); buffer cell 2 only holds 10 so it clamps at 0
        // and the remaining -10 overshoot is shed from cell 0 rather than pushing cell 2 to -10.
        decimal[] weights = [10m, 10m, 1m];
        var result = SuggestionMath.DistributeByShare(10m, weights, 10m, SuggestionRoundingMode.Up, SuggestionRemainderMethod.Buffer, bufferIndex: 2);

        Assert.Equal(10m, result.Sum());
        Assert.All(result, v => Assert.True(v >= 0m));
        Assert.Equal(0m, result[2]);
    }

    [Fact]
    public void DistributeByShare_LargestRemainderWithUpRounding_NeverGoesNegative()
    {
        // 5 cells summing to 11 with step=10 and UP rounding: ideal [2.2*5], base [10*5]=50, diff=-39.
        decimal[] weights = [1m, 1m, 1m, 1m, 1m];
        var result = SuggestionMath.DistributeByShare(11m, weights, 10m, SuggestionRoundingMode.Up, SuggestionRemainderMethod.LargestRemainder);

        Assert.Equal(11m, result.Sum());
        Assert.All(result, v => Assert.True(v >= 0m));
    }

    [Fact]
    public void SplitIntoQuarters_RepairRotatesAcrossDonorsInStepsInsteadOfDrainingOneRow()
    {
        // 3 equal rows of 100 each split by [10,20,30,40] -> [10,20,30,40] each (col sums [30,60,90,120]).
        // Parent actually needs [30,60,120,90], so Q4 is over by 30 and Q3 is under by 30.
        // Rotating 10-step moves across the 3 donors reduces each row's Q4 from 40 -> 30 instead of draining row 0 to 10.
        decimal[] rows = [100m, 100m, 100m];
        decimal[] parent = [30m, 60m, 120m, 90m];

        var result = SuggestionMath.SplitIntoQuarters(rows, [null, null, null], parent, 10m, SuggestionRoundingMode.Nearest);

        Assert.All(result, r =>
        {
            Assert.Equal(100m, r.Sum());
            Assert.All(r, v => Assert.Equal(0m, v % 10m));
        });
        Assert.Equal([30m, 30m, 30m], [result[0][3], result[1][3], result[2][3]]);
        for (var q = 0; q < 4; q++)
        {
            Assert.Equal(parent[q], result[0][q] + result[1][q] + result[2][q]);
        }
    }
}
