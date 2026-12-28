using G54.BLL.Common;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace G54.UnitTests;

/// <summary>P6Z-01 (S1-B): one configured calendar, Monday to Friday minus holidays plus make-up days. Dates here are test dates.</summary>
public sealed class ConfiguredWorkingDayCalendarTests
{
    // Two full weeks, Monday 1 to Sunday 14 March 2027. 01/01 marks the year as configured and lies outside.
    private static readonly DateOnly Start = new(2027, 3, 1);
    private static readonly DateOnly End = new(2027, 3, 14);

    [Theory] // TC-D02
    [InlineData(null, null, 10)]
    [InlineData("2027-03-08", null, 9)]
    [InlineData(null, "2027-03-06", 11)]
    [InlineData("2027-03-08", "2027-03-06", 10)]
    [InlineData("2027-03-07", null, 10)] // a holiday on a Sunday
    [InlineData(null, "2027-03-05", 10)] // a make-up day that is worked anyway counts once
    public async Task HolidaysAndMakeUpDaysChangeTheCountOnce(string? holiday, string? makeUp, int expected)
    {
        var days = await Days(["2027-01-01", .. holiday is null ? [] : new[] { holiday, holiday }], makeUp is null ? [] : [makeUp, makeUp]);
        Assert.Equal(expected, days.Count);
        Assert.Equal(days.Count, days.Distinct().Count());
    }

    [Theory] // TC-D06, P6-N10
    [InlineData("2027-03-08", "2027-03-08")]
    [InlineData("08/03/2027", null)]
    [InlineData("2027-02-30", null)]
    [InlineData("2027-01-01", "not-a-date")]
    public async Task AWrongCalendarHasNoWorkingDayAtAll(string holiday, string? makeUp) =>
        Assert.Empty(await Days(["2027-01-01", holiday], makeUp is null ? [] : [makeUp]));

    [Fact] // TC-D06
    public async Task AYearWithoutHolidaysIsNotConfigured() => Assert.Empty(await Days(["2026-01-01"], []));

    [Fact]
    public async Task TheShippedFileIsValidAndCoversTheDemoMonth()
    {
        var file = new ConfigurationBuilder().AddJsonFile(Path.Combine(AppContext.BaseDirectory, "working-calendar.json")).Build();
        var options = file.GetSection(WorkingCalendarOptions.SectionName).Get<WorkingCalendarOptions>()!;
        var calendar = new ConfiguredWorkingDayCalendar(Options.Create(options), NullLogger<ConfiguredWorkingDayCalendar>.Instance);

        var january = await calendar.GetWorkingDaysAsync(null, new(2027, 1, 1), new(2027, 1, 31));
        Assert.Equal((20, 10), (january.Count, january.Count(d => d < new DateOnly(2027, 1, 18))));
        Assert.Equal(15, (await calendar.GetWorkingDaysAsync(null, new(2027, 2, 1), new(2027, 2, 28))).Count);
        Assert.Contains(new DateOnly(2026, 8, 22), await calendar.GetWorkingDaysAsync(null, new(2026, 8, 1), new(2026, 8, 31)));
        Assert.Empty(await calendar.GetWorkingDaysAsync(null, new(2028, 1, 1), new(2028, 1, 31)));
    }

    private static Task<IReadOnlyList<DateOnly>> Days(string[] holidays, string[] makeUpDays) =>
        new ConfiguredWorkingDayCalendar(
            Options.Create(new WorkingCalendarOptions { Holidays = holidays, MakeUpWorkingDays = makeUpDays }),
            NullLogger<ConfiguredWorkingDayCalendar>.Instance).GetWorkingDaysAsync(null, Start, End);
}
