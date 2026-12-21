using System.Globalization;
using G54.Api.Services;
using G54.BLL;
using G54.BLL.Common.Extensions;
using G54.BLL.Services;
using G54.DAL.Entities;
using G54.DAL.Uow;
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

    private static IServiceCollection Services(
        IEnumerable<KeyValuePair<string, string?>> settings, string environment = Development)
    {
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(settings).Build();
        return new ServiceCollection()
            .AddBusinessClock(configuration, new HostingEnvironment { EnvironmentName = environment })
            .AddBusinessLogic();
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
