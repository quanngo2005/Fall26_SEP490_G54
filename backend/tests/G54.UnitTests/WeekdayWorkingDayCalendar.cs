using G54.BLL.Common;

namespace G54.UnitTests;

/// <summary>Plain Monday-Friday calendar without holidays, for tests that are not about the calendar.</summary>
internal sealed class WeekdayWorkingDayCalendar : IWorkingDayCalendar
{
    public Task<IReadOnlyList<DateOnly>> GetWorkingDaysAsync(Guid? employeeId, DateOnly from, DateOnly until, CancellationToken ct = default) =>
        Task.FromResult<IReadOnlyList<DateOnly>>(Enumerable.Range(0, Math.Max(0, until.DayNumber - from.DayNumber + 1)).Select(from.AddDays)
            .Where(d => d.DayOfWeek is not (DayOfWeek.Saturday or DayOfWeek.Sunday)).ToList());
}
