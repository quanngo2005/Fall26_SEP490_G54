using G54.BLL.Dtos.Evaluation;
using G54.BLL.Services;
using G54.DAL;
using G54.DAL.Entities;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace G54.UnitTests;

// KPI-CALC P3D-08: Exercise rating attribution through the employee score calculator.
public sealed class KpiCalcPhase3CsatTests
{
    private static readonly DateOnly Start = new(2026, 10, 1);
    private static readonly DateOnly End = new(2026, 10, 31);

    [Fact]
    public async Task P3D08_T01_FiveRatingsGiveTwentyOneOverFive()
    {
        var result = await ScoreAsync([(Start, 5), (Start, 4), (Start, 5), (End, 3), (End, 4)]);

        Assert.Equal(4.2m, result.ResolvedActualValue);
        Assert.True(result.HasContribution);
        Assert.Null(result.AnchorProgressId);
    }

    [Fact]
    public async Task P3D08_T02_NoRatingIsMissingDataNotZero()
    {
        var result = await ScoreAsync([], progress: 5m);

        Assert.Null(result.ActualValue);
        Assert.Null(result.ResolvedActualValue);
        Assert.False(result.HasContribution);
    }

    [Fact]
    public async Task P3D08_T03_SeededActualProgressForCsatIsIgnored()
    {
        var result = await ScoreAsync([(Start, 3), (End, 3)], progress: 5m);

        Assert.Equal(3m, result.ResolvedActualValue);
        Assert.Null(result.AnchorProgressId);
    }

    [Fact]
    public async Task P3D08_T04_RatingsOutsideTheWindowAreNotCounted()
    {
        var result = await ScoreAsync([(Start.AddDays(-1), 1), (Start, 2), (End, 4), (End.AddDays(1), 1)]);

        Assert.Equal(3m, result.ResolvedActualValue);
    }

    [Fact]
    public async Task P3D08_T05_OtherKpisStillUseActualProgress()
    {
        var average = await ScoreAsync([(Start, 1)], progress: 4m, source: KpiDataSource.Transaction);
        var ratio = await ScoreAsync([(Start, 1)], progress: 2m, aggregation: KpiAggregationType.Ratio);

        Assert.Equal(4m, average.ResolvedActualValue);
        Assert.NotNull(average.AnchorProgressId);
        Assert.Equal(0.5m, ratio.ResolvedActualValue);
        Assert.NotNull(ratio.AnchorProgressId);
    }

    [Fact] // TC-X05: 87/20, not the 4.50 average of the three daily averages.
    public async Task TheAverageWeighsEveryRatingAndNotEveryDay()
    {
        (DateOnly, short)[] ratings =
        [
            .. Enumerable.Repeat((Start, (short)5), 2),
            .. Enumerable.Repeat((Start.AddDays(1), (short)4), 8),
            .. Enumerable.Repeat((Start.AddDays(2), (short)4), 5),
            .. Enumerable.Repeat((Start.AddDays(2), (short)5), 5),
        ];

        Assert.Equal(4.35m, (await ScoreAsync(ratings)).ResolvedActualValue);
    }

    // SA17: KPI_1STAR_RATE = 100 x one-star ratings / ratings, over the same ratings as CSAT.
    [Fact]
    public async Task SA17_OneAndFive_GiveCsatThreeAndHalfOneStar()
    {
        var csat = await ScoreAsync([(Start, 1), (Start, 5)]);
        var oneStar = await ScoreAsync([(Start, 1), (Start, 5)], code: "KPI_1STAR_RATE");

        Assert.Equal(3m, csat.ResolvedActualValue);
        Assert.Equal(50m, oneStar.ResolvedActualValue);
    }

    [Fact]
    public async Task SA17_OneOneStarInTwenty_IsFivePercent()
    {
        var ratings = Enumerable.Range(0, 20).Select(i => (Start, (short)(i == 0 ? 1 : 4))).ToArray();

        var result = await ScoreAsync(ratings, code: "KPI_1STAR_RATE", targetValue: 2m);

        Assert.Equal(5m, result.ResolvedActualValue);
        Assert.False(result.IsBaselineMet);
    }

    [Fact]
    public async Task SA17_NoOneStarInTwenty_IsZeroAndMet()
    {
        var ratings = Enumerable.Range(0, 20).Select(_ => (Start, (short)5)).ToArray();

        var result = await ScoreAsync(ratings, code: "KPI_1STAR_RATE", targetValue: 2m);

        Assert.Equal(0m, result.ResolvedActualValue);
        Assert.True(result.IsBaselineMet);
    }

    [Fact]
    public async Task SA17_NoRating_IsNoSampleNotZero()
    {
        var result = await ScoreAsync([], code: "KPI_1STAR_RATE");

        Assert.Null(result.ResolvedActualValue);
    }

    [Fact]
    public async Task SA17_TheYearPoolsRatings_NotTheMonthlyRates()
    {
        // October 1 of 2 (50%), December 0 of 8 (0%): pooled 1/10 = 10%, a monthly average would be 25%.
        var december = new DateOnly(2026, 12, 15);
        (DateOnly, short)[] ratings = [(Start, 1), (Start, 5), .. Enumerable.Range(0, 8).Select(_ => (december, (short)5))];

        var result = await ScoreAsync(ratings, code: "KPI_1STAR_RATE", end: new DateOnly(2026, 12, 31));

        Assert.Equal(10m, result.ResolvedActualValue);
    }

    [Fact] // A quality KPI measured against its baseline has no target of its own.
    public async Task RatingsScoreAKpiThatHasOnlyABaseline()
    {
        var csat = await ScoreAsync([(Start, 1), (Start, 5)], targetValue: null, baseline: 4m);
        var oneStar = await ScoreAsync([(Start, 1), (Start, 5)], code: "KPI_1STAR_RATE", targetValue: null, baseline: 2m);
        var none = await ScoreAsync([], targetValue: null, baseline: 4m);

        Assert.Equal((3m, 50m, null), (csat.ResolvedActualValue, oneStar.ResolvedActualValue, none.ResolvedActualValue));
        Assert.False(csat.IsBaselineMet);
    }

    [Fact]
    public async Task ATargetOfZeroIsATarget()
    {
        var result = await ScoreAsync([(Start, 5)], code: "KPI_1STAR_RATE", targetValue: 0m);

        Assert.Equal(0m, result.ResolvedActualValue);
    }

    private static async Task<ScoredKpi> ScoreAsync(
        (DateOnly Date, short Score)[] ratings,
        decimal? progress = null,
        KpiDataSource source = KpiDataSource.ServiceRating,
        KpiAggregationType aggregation = KpiAggregationType.Avg,
        string? code = null,
        DateOnly? end = null,
        decimal? targetValue = 5m,
        decimal? baseline = null)
    {
        await using var db = new AppDbContext(new DbContextOptionsBuilder<AppDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
        var employeeId = Guid.NewGuid();
        var period = new EvaluationPeriod
        {
            Id = Guid.NewGuid(),
            PeriodType = PeriodType.Month,
            Status = PeriodStatus.Open,
            StartDate = Start,
            EndDate = end ?? End,
        };
        var kpi = new KpiDefinition
        {
            Id = Guid.NewGuid(),
            Code = code ?? Guid.NewGuid().ToString("N"),
            Name = source.ToString(),
            Unit = "unit",
            DataSource = source,
            AggregationType = aggregation,
            Direction = code is null ? KpiDirection.HigherBetter : KpiDirection.LowerBetter,
            Status = KpiStatus.Active,
        };
        var root = new EvaluationProfileItem { Id = Guid.NewGuid(), Name = "Group", WeightPercent = 100m };
        var profile = new EvaluationProfile
        {
            Id = Guid.NewGuid(),
            Status = EvaluationProfileStatus.Active,
            EffectiveFrom = Start,
            ApprovedAt = new DateTimeOffset(2025, 12, 20, 2, 0, 0, TimeSpan.Zero),
            EvaluationProfileItems =
            [
                root,
                new EvaluationProfileItem
                {
                    Id = Guid.NewGuid(), ParentItemId = root.Id, KpiDefinitionId = kpi.Id,
                    KpiDefinition = kpi, WeightPercent = 100m,
                },
            ],
        };
        var target = new TargetAssignment
        {
            Id = Guid.NewGuid(),
            EmployeeId = employeeId,
            EvaluationPeriodId = period.Id,
            KpiDefinitionId = kpi.Id,
            Version = 1,
            TargetValue = targetValue ?? 0m,
            EffectiveFrom = Start,
            Status = TargetAssignmentStatus.Active,
        };
        kpi.BaselineValue = baseline;
        db.KpiDefinitions.Add(kpi);
        if (targetValue.HasValue)
        {
            db.TargetAssignments.Add(target);
        }

        if (progress.HasValue)
        {
            db.ActualProgresses.Add(new ActualProgress
            {
                Id = Guid.NewGuid(),
                TargetAssignmentId = target.Id,
                ProgressDate = Start,
                Value = progress.Value,
                Denominator = aggregation == KpiAggregationType.Ratio ? 4m : null,
                Status = ActualProgressStatus.Valid,
            });
        }

        foreach (var (date, score) in ratings)
        {
            db.ServiceRatings.Add(new ServiceRating
            {
                Id = Guid.NewGuid(),
                EmployeeId = employeeId,
                TransactionCode = Guid.NewGuid().ToString("N"),
                RatingDate = date,
                Score = score,
            });
        }

        await db.SaveChangesAsync();
        var subject = new PerformanceScoreSubject(employeeId, Guid.NewGuid(), profile, new Dictionary<Guid, QualitativeScoreInputDto>());
        var calculator = new PerformanceScoreCalculator(db, new PerformanceScoreFormula());
        var results = await calculator.CalculateAsync([subject], period);
        return Assert.Single(Assert.Single(results[employeeId].Groups).Kpis);
    }
}
