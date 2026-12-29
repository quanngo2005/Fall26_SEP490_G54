using System.Globalization;
using G54.Api.Services;
using G54.BLL;
using G54.BLL.Common;
using G54.BLL.Common.Extensions;
using G54.BLL.Services;
using G54.DAL.Entities;
using G54.DAL.Uow;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting.Internal;

namespace G54.UnitTests;

public sealed class BusinessClockTests
{
    private const string Development = "Development";
    private const string Production = "Production";

    [Theory]
    [InlineData("2027-01-18")]
    [InlineData("2026-12-21")]
    public void FixedMode_RegistersSingletonAndKeepsUtcClockReal(string date)
    {
        using var provider = Services(FixedSettings(date)).BuildServiceProvider();
        var clock = provider.GetRequiredService<TimeProvider>();
        var before = TimeProvider.System.GetUtcNow();
        var actual = clock.GetUtcNow();
        var after = TimeProvider.System.GetUtcNow();

        Assert.IsType<BusinessClockTimeProvider>(clock);
        Assert.Same(clock, Assert.Single(provider.GetServices<TimeProvider>()));
        Assert.Same(clock, provider.GetRequiredService<TimeProvider>());
        Assert.Equal(DateOnly.ParseExact(date, "yyyy-MM-dd", CultureInfo.InvariantCulture), clock.GetBusinessToday());
        Assert.Equal(TimeSpan.Zero, actual.Offset);
        Assert.InRange(actual, before, after);
    }

    [Theory]
    [InlineData(true, "2027-01-18")]
    [InlineData(false, null)]
    public async Task BusinessDateHeader_IsSentOnlyForAPinnedDay(bool pinned, string? expected)
    {
        var app = new ApplicationBuilder(Services(pinned ? FixedSettings("2027-01-18") : []).BuildServiceProvider());
        app.UseBusinessDateHeader();
        app.Run(_ => Task.CompletedTask);
        var context = new DefaultHttpContext();

        await app.Build()(context);

        Assert.Equal(expected, (string?)context.Response.Headers["X-Business-Date"]);
    }

    [Fact]
    public void FixedMode_BusinessNowKeepsLocalTimeOfDay()
    {
        using var provider = Services(FixedSettings("2027-01-18")).BuildServiceProvider();
        var clock = provider.GetRequiredService<TimeProvider>();
        var offset = TimeSpan.FromHours(7);
        var before = TimeProvider.System.GetUtcNow().ToOffset(offset);
        var actual = clock.GetBusinessNow();
        var after = TimeProvider.System.GetUtcNow().ToOffset(offset);

        Assert.Equal(new DateOnly(2027, 1, 18), DateOnly.FromDateTime(actual.DateTime));
        Assert.Equal(offset, actual.Offset);
        // Check both dates in case the real clock crosses midnight between the readings.
        Assert.Contains(new[] { before.Date, after.Date }, day =>
        {
            var moment = new DateTimeOffset(day + actual.TimeOfDay, offset);
            return before <= moment && moment <= after;
        });
    }

    [Theory]
    [InlineData("2026-12-31T16:59:59Z", "2026-12-31")]
    [InlineData("2026-12-31T17:00:00Z", "2027-01-01")]
    public void SystemCalendar_RollsOverAtMidnightUtcPlusSeven(string utc, string expected)
    {
        var clock = new FixedUtcTime(DateTimeOffset.Parse(utc, CultureInfo.InvariantCulture));
        Assert.Equal(DateOnly.ParseExact(expected, "yyyy-MM-dd", CultureInfo.InvariantCulture),
            clock.GetBusinessToday());
    }

    [Fact]
    public void NoConfiguration_InProductionUsesSystemSingleton()
    {
        using var provider = Services([], Production).BuildServiceProvider();

        Assert.Same(TimeProvider.System, Assert.Single(provider.GetServices<TimeProvider>()));
    }

    [Theory]
    [InlineData("System", null, "Missing/Zone", Development, "could not be resolved")]
    [InlineData("System", null, "Asia/Singapore", Development, "UTC+07:00")]
    [InlineData("System", null, "Asia/Hovd", Development, "UTC+07:00")]
    [InlineData("Fixed", "2027-1-18", null, Development, "yyyy-MM-dd")]
    [InlineData("Fixed", "2027-02-29", null, Development, "yyyy-MM-dd")]
    [InlineData("Fixed", null, null, Development, "BusinessClock:BusinessDate")]
    [InlineData("Demo", null, null, Development, "BusinessClock:Mode")]
    [InlineData("sYsTeM", "2027-01-18", null, Development, "must be omitted")]
    [InlineData("Fixed", "2027-01-18", null, Production, "forbidden in Production")]
    public void InvalidConfiguration_ThrowsDuringRegistration(
        string mode, string? date, string? timeZone, string environment, string expectedMessage)
    {
        var settings = new Dictionary<string, string?> { ["BusinessClock:Mode"] = mode };
        if (date is not null)
        {
            settings["BusinessClock:BusinessDate"] = date;
        }

        if (timeZone is not null)
        {
            settings["BusinessClock:TimeZone"] = timeZone;
        }

        var error = Assert.Throws<InvalidOperationException>(() => Services(settings, environment));
        Assert.Contains(expectedMessage, error.Message);
    }

    [Theory]
    [InlineData("BusinessClock", "BusinessClock must be a configuration section")]
    [InlineData("BusinessClock:BusinessDate:0", "BusinessClock:BusinessDate must be a single value")]
    public void MalformedConfiguration_ThrowsDuringRegistration(string key, string expectedMessage)
    {
        var settings = new Dictionary<string, string?> { [key] = "2027-01-18" };

        var error = Assert.Throws<InvalidOperationException>(() => Services(settings));
        Assert.Contains(expectedMessage, error.Message);
    }

    [Theory]
    [InlineData("2026-06-30", 30)]
    [InlineData("2026-12-21", 100)]
    public async Task EmployeePeriod_UsesConfiguredDateToCutOffHistoricalActuals(string date, int expectedActual)
    {
        using var data = new KpiCalcHistoricalAttributionTests.Scenario();
        var juneClosing = new DateOnly(2026, 6, 30);
        data.Record(data.EmployeeTarget, juneClosing, 30m);
        data.Record(data.EmployeeTarget, juneClosing.AddDays(1), 70m);
        for (var month = 1; month <= 12; month++)
        {
            var start = new DateOnly(2026, month, 1);
            data.Period($"2026-{month:00}", PeriodType.Month, start, start.AddMonths(1).AddDays(-1));
            if ((month - 1) % 3 == 0)
            {
                data.Period($"2026-Q{(month + 2) / 3}", PeriodType.Quarter, start, start.AddMonths(3).AddDays(-1));
            }
        }

        await data.Db.SaveChangesAsync();
        using var provider = Services(FixedSettings(date))
            .AddScoped<IUnitOfWork>(_ => new UnitOfWork(data.Db))
            .AddScoped<IPermissionService>(_ => new AllocationPermissions(admin: true))
            .AddScoped<ITargetChangeLogService, NoOpTargetChangeLogService>()
            .AddScoped<INotifier, RecordingNotifier>()
            .BuildServiceProvider();
        using var scope = provider.CreateScope();
        var service = scope.ServiceProvider.GetRequiredService<IEmployeePeriodService>();

        var result = await service.GetAsync(data.SourceId, 2026, "YEAR", data.SourceManager.Id, CancellationToken.None);

        Assert.Equal(DateOnly.ParseExact(date, "yyyy-MM-dd", CultureInfo.InvariantCulture), result.Today);
        Assert.Equal((decimal)expectedActual, Assert.Single(result.Kpis).Actual);
    }

    private static IServiceCollection Services(
        IEnumerable<KeyValuePair<string, string?>> settings, string environment = Development)
    {
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(settings).Build();
        return new ServiceCollection()
            .AddBusinessClock(configuration, new HostingEnvironment { EnvironmentName = environment })
            .AddBusinessLogic()
            .AddOptions<SystemParametersOptions>().Services
            .AddSingleton<IWorkingDayCalendar, WeekdayWorkingDayCalendar>();
    }

    private static Dictionary<string, string?> FixedSettings(string date) => new()
    {
        ["BusinessClock:Mode"] = "fIxEd",
        ["BusinessClock:BusinessDate"] = date,
        ["BusinessClock:TimeZone"] = "Asia/Ho_Chi_Minh",
    };

    private sealed class FixedUtcTime(DateTimeOffset utc) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => utc;
    }
}
