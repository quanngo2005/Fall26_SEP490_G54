namespace G54.DbMigrator.PostSeed;

/// <summary>
/// The clock the business services see during the post-seed run. Each step moves it to the simulated moment of the
/// action it replays (creation, start, submission, verification), so ledger and history carry their business dates
/// instead of the machine time. It never moves to or past 00:00 of the business date (Vietnam time).
/// </summary>
public sealed class SeedClock(DateOnly businessDate) : TimeProvider
{
    public static readonly TimeSpan VietnamOffset = TimeSpan.FromHours(7);
    private DateTimeOffset _now = new(businessDate.AddDays(-1).ToDateTime(new TimeOnly(17, 0)), VietnamOffset);

    public DateOnly BusinessDate { get; } = businessDate;

    /// <summary>00:00 of the business date, Vietnam time: nothing may happen from this moment on.</summary>
    public DateTimeOffset Cutoff { get; } = new(businessDate.ToDateTime(TimeOnly.MinValue), VietnamOffset);

    public override DateTimeOffset GetUtcNow() => _now.ToUniversalTime();

    public void Set(DateTimeOffset moment)
    {
        if (moment >= Cutoff)
        {
            throw new InvalidOperationException($"Post-seed cannot act at {moment:yyyy-MM-dd HH:mm zzz}: business date is {BusinessDate:yyyy-MM-dd}.");
        }

        _now = moment;
    }
}
