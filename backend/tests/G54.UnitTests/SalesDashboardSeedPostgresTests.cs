using G54.BLL.Common;
using G54.BLL.Services;
using G54.DAL;
using G54.DAL.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace G54.UnitTests;

[Trait("CiPart", "Seed")]
public sealed class SalesDashboardSeedPostgresTests(DemoSeedDatabaseFixture fixture)
    : IClassFixture<DemoSeedDatabaseFixture>
{
    private static readonly int[] ThreeRatings = [0, 0, 0, 1, 2];

    [PostgresFact]
    public async Task FullSeedCanRunTwiceAndDashboardReturnsOnlyTheCallersAcceptanceData()
    {
        await using var scope = fixture.Provider!.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var today = await db.Database.SqlQuery<DateOnly>($"""SELECT CURRENT_DATE AS "Value" """).SingleAsync();
        var period = await db.EvaluationPeriods.SingleOrDefaultAsync(p => p.PeriodType == PeriodType.Month
            && p.StartDate <= today && p.EndDate >= today);
        var seeder = scope.ServiceProvider.GetRequiredService<DatabaseSeeder>();
        await seeder.SeedAsync("demo-password-hash");
        var accounts = await db.Accounts.AsNoTracking()
            .Where(a => a.Username == "so1@bpms.com" || a.Username == "so2@bpms.com")
            .ToDictionaryAsync(a => a.Username, a => a.Id);
        Assert.Equal(2, accounts.Count);
        if (period is null)
        {
            Assert.False(await db.Works.AnyAsync(w => w.Code.StartsWith("W-ACCEPT-SO-")));
            return;
        }

        var service = new MyDashboardService(db, new WeekdayWorkingDayCalendar(), new PerformanceScoreFormula(),
            new FrozenTimeProvider(new DateTimeOffset(today.ToDateTime(new TimeOnly(12, 0)), TimeSpan.Zero)),
            Options.Create(new SystemParametersOptions()));
        var first = await service.GetSalesAsync(accounts["so1@bpms.com"], period.Id);
        Assert.Equal(1, first.Overview.OverdueWorkCount);
        Assert.Equal(2, first.Overview.DueTodayWorkCount);
        Assert.Equal(1, first.Waiting.OpenAppealCount);
        Assert.Contains(first.ActionItems, a => a.Type == "NOT_MATCHED");
        Assert.Contains(first.ActionItems, a => a.Type == "TARGET_CONFIRMATION" && a.Year == today.Year + 1);
        var deposit = Assert.Single(first.Scopes[0].Kpis, k => k.Code == "KPI_TERM_DEP");
        Assert.Equal(70m, deposit.AchievementRate);
        Assert.Equal(30_000_000m, deposit.Gap);
        Assert.Equal(1, deposit.PendingCount);
        Assert.Equal(20_000_000m, deposit.PendingValue);
        Assert.Equal(1, deposit.ReturnedCount);
        Assert.Equal(5_000_000m, deposit.ReturnedValue);
        // One card of ten: nothing to compare with before a working day is closed, and at most one card is due after two.
        var cardStatus = first.Scopes[0].ElapsedWorkingDays switch
        {
            0 => KpiRiskStatus.Unclassified,
            <= 2 => KpiRiskStatus.OnTrack,
            _ => KpiRiskStatus.AtRisk,
        };
        Assert.Equal(cardStatus, Assert.Single(first.Scopes[0].Kpis, k => k.Code == "KPI_CARD_CREDIT").Status);
        // The seed dates the three ratings 5..3 days ago, clamped to the first day of the month.
        var csat = Assert.Single(first.Scopes[0].Kpis, k => k.Code == "KPI_CSAT");
        Assert.Equal(3m, csat.SampleCount);
        Assert.Equal(4.67m, csat.Actual);
        Assert.Equal(ThreeRatings, csat.RatingDistribution);
        var qualityDate = today.AddDays(-3) < period.StartDate ? period.StartDate : today.AddDays(-3);
        Assert.Equal(qualityDate, first.QualityDate);
        // A locked month was settled with what it had, so a late source no longer makes it partial.
        Assert.Equal(!first.Period.IsClosed && qualityDate < today.AddDays(-1), csat.IsPartial);

        Assert.Equal(6, first.Trend.Count);
        Assert.Single(first.Trend, month => !month.BusinessRate.HasValue);

        var second = await service.GetSalesAsync(accounts["so2@bpms.com"], period.Id);
        Assert.Equal(0, second.Overview.OverdueWorkCount);
        Assert.Equal(1, second.Overview.DueTodayWorkCount);
        var only = Assert.Single(second.Scopes[0].Kpis);
        Assert.Equal("KPI_TERM_DEP", only.Code);
        Assert.Equal(30m, only.AchievementRate);
        Assert.Equal(0, only.PendingCount);
        Assert.Equal(0, only.ReturnedCount);
    }

    private sealed class FrozenTimeProvider(DateTimeOffset today) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => today;
    }
}
