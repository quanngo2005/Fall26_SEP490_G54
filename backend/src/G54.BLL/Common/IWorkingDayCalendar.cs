using System.Globalization;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace G54.BLL.Common;

/// <summary>The one working-day calendar behind the expected progress, Risk, forecast and required pace (P6D-01, P6D-02).</summary>
public interface IWorkingDayCalendar
{
    /// <summary>
    /// Working days in [from, to] inclusive. A year without a configured calendar, or a calendar with an error, has none, so
    /// callers report the missing calendar instead of a pace (P6D-06). <paramref name="employeeId"/> is ignored: personal
    /// leave never lowers the plan (P6D-03).
    /// </summary>
    Task<IReadOnlyList<DateOnly>> GetWorkingDaysAsync(Guid? employeeId, DateOnly from, DateOnly until, CancellationToken ct = default);
}

/// <summary>Content of <c>working-calendar.json</c>: local dates as yyyy-MM-dd, shared by every unit.</summary>
public sealed class WorkingCalendarOptions
{
    public const string SectionName = "WorkingCalendar";

    /// <summary>Days off. A year counts as configured once it has at least one.</summary>
    public string[] Holidays { get; set; } = [];

    /// <summary>Days worked although they fall on a weekend.</summary>
    public string[] MakeUpWorkingDays { get; set; } = [];
}

/// <summary>Monday to Friday, minus the configured holidays, plus the configured make-up days.</summary>
public sealed partial class ConfiguredWorkingDayCalendar : IWorkingDayCalendar
{
    private readonly HashSet<DateOnly> _holidays;
    private readonly HashSet<DateOnly> _makeUpDays;
    private readonly HashSet<int> _years = [];

    public ConfiguredWorkingDayCalendar(IOptions<WorkingCalendarOptions> options, ILogger<ConfiguredWorkingDayCalendar> logger)
    {
        var errors = new List<string>();
        _holidays = Parse(options.Value.Holidays, errors);
        _makeUpDays = Parse(options.Value.MakeUpWorkingDays, errors);
        errors.AddRange(_holidays.Intersect(_makeUpDays).Select(d => $"{d:yyyy-MM-dd} is both a holiday and a make-up day"));
        if (errors.Count > 0)
        {
            LogInvalid(logger, string.Join("; ", errors));
            return;
        }

        _years = _holidays.Select(d => d.Year).ToHashSet();
    }

    public Task<IReadOnlyList<DateOnly>> GetWorkingDaysAsync(Guid? employeeId, DateOnly from, DateOnly until, CancellationToken ct = default)
    {
        var days = new List<DateOnly>();
        for (var day = from; day <= until; day = day.AddDays(1))
        {
            var isWeekday = day.DayOfWeek is not (DayOfWeek.Saturday or DayOfWeek.Sunday);
            if (_years.Contains(day.Year) && (_makeUpDays.Contains(day) || (isWeekday && !_holidays.Contains(day))))
            {
                days.Add(day);
            }
        }

        return Task.FromResult<IReadOnlyList<DateOnly>>(days);
    }

    private static HashSet<DateOnly> Parse(string[] values, List<string> errors)
    {
        var dates = new HashSet<DateOnly>();
        foreach (var value in values)
        {
            if (DateOnly.TryParseExact(value, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var date))
            {
                dates.Add(date);
            }
            else
            {
                errors.Add($"'{value}' is not a yyyy-MM-dd date");
            }
        }

        return dates;
    }

    [LoggerMessage(Level = LogLevel.Error, Message = "Working calendar ignored, no pace or Risk will be calculated: {Errors}")]
    private static partial void LogInvalid(ILogger logger, string errors);
}
