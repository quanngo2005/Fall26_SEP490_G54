namespace G54.BLL.Common.Extensions;

/// <summary>
/// Business-calendar helpers for date-only fields such as <c>work.planned_end_date</c>. Those dates are entered by
/// users in Vietnam, so "today" is the calendar day at UTC+7. Vietnam has no daylight saving, so a fixed offset is
/// safe and avoids Windows/Linux time zone id differences in containers.
/// </summary>
public static class TimeProviderExtensions
{
    public static readonly TimeSpan BusinessUtcOffset = TimeSpan.FromHours(7);

    /// <summary>The current business date: the fixed demo date under <see cref="BusinessClockTimeProvider"/>, otherwise the calendar date at UTC+7.</summary>
    public static DateOnly GetBusinessToday(this TimeProvider time)
    {
        ArgumentNullException.ThrowIfNull(time);
        return time is BusinessClockTimeProvider fixedClock
            ? fixedClock.BusinessDate
            : DateOnly.FromDateTime(time.GetUtcNow().ToOffset(BusinessUtcOffset).DateTime);
    }

    /// <summary>
    /// The current business moment at UTC+7, for business events such as a profile approval. Under a fixed business
    /// date it keeps the real time of day on that date; technical timestamps keep using <see cref="TimeProvider.GetUtcNow"/>.
    /// </summary>
    public static DateTimeOffset GetBusinessNow(this TimeProvider time)
    {
        ArgumentNullException.ThrowIfNull(time);
        var local = time.GetUtcNow().ToOffset(BusinessUtcOffset);
        return new DateTimeOffset(time.GetBusinessToday().ToDateTime(TimeOnly.FromTimeSpan(local.TimeOfDay)), BusinessUtcOffset);
    }
}

/// <summary>
/// KPI-CALC P2R-06: business clock with a fixed business date for demo and testing. Only the business date is fixed;
/// <see cref="TimeProvider.GetUtcNow"/> stays the system clock so audit, logging and security timestamps are real.
/// </summary>
/// <paramref name="system"/> is the machine clock, <see cref="TimeProvider.System"/> unless a test gives another one (N20).
public sealed class BusinessClockTimeProvider(DateOnly businessDate, TimeProvider? system = null) : TimeProvider
{
    public DateOnly BusinessDate { get; } = businessDate;

    public override DateTimeOffset GetUtcNow() => (system ?? System).GetUtcNow();
}
