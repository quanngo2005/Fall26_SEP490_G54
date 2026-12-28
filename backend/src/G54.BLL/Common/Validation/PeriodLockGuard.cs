using G54.BLL.Common.Constants;
using G54.BLL.Common.Exceptions;
using G54.BLL.Common.Extensions;
using G54.BLL.Services;
using G54.DAL;
using G54.DAL.Entities;
using Microsoft.EntityFrameworkCore;

namespace G54.BLL.Common.Validation;

/// <summary>
/// KPI data of a locked evaluation period is read-only. Contract: docs/api/PERIOD_LOCK_CONTRACT.md.
/// A period is locked when its status is <see cref="PeriodStatus.Locked"/> or <see cref="PeriodStatus.Closed"/>.
/// </summary>
internal static class PeriodLockGuard
{
    /// <summary>Throws 409 <see cref="ErrorCodes.PeriodLocked"/> when the period is locked.</summary>
    public static void EnsureWritable(EvaluationPeriod? period)
    {
        if (period?.Status is PeriodStatus.Locked or PeriodStatus.Closed)
        {
            throw new ConflictException(
                ErrorCodes.GetDefaultMessage(ErrorCodes.PeriodLocked),
                ErrorCodes.PeriodLocked);
        }
    }

    /// <summary>
    /// BR-29: throws 409 <see cref="ErrorCodes.PeriodLocked"/> when any evaluation period containing <paramref name="date"/>
    /// (month, quarter, half-year or year) is locked, so an open month under a locked quarter or year takes no new KPI data.
    /// Same rule as the transaction import, which rejects a row dated in any locked period.
    /// </summary>
    /// <remarks>
    /// 5D (N21): a period past its autoLockAt is locked too, even when the sweep has not reached it yet, so no write slips in
    /// between the deadline and the lock (background jobs included).
    /// </remarks>
    public static async Task EnsureDateWritableAsync(AppDbContext db, DateOnly date, DateTimeOffset now, CancellationToken cancellationToken)
    {
        var periods = await db.EvaluationPeriods.AsNoTracking()
            .Where(p => p.StartDate <= date && p.EndDate >= date)
            .ToListAsync(cancellationToken);
        if (await AnyLockedAsync(db, periods, now, cancellationToken))
        {
            throw new ConflictException(
                ErrorCodes.GetDefaultMessage(ErrorCodes.PeriodLocked),
                ErrorCodes.PeriodLocked);
        }
    }

    /// <summary>The automatic lock time: end date + <paramref name="days"/> at <paramref name="hour"/>, Vietnam time (P5Z-01).</summary>
    public static DateTimeOffset AutoLockAt(EvaluationPeriod period, int days, int hour) =>
        new(period.EndDate.AddDays(Math.Max(1, days)).ToDateTime(new TimeOnly(Math.Clamp(hour, 0, 23), 0)), TimeProviderExtensions.BusinessUtcOffset);

    /// <summary>A period the system locks (not a day or a week, which have no lock of their own) that is past its autoLockAt.</summary>
    public static bool IsOverdue(EvaluationPeriod period, DateTimeOffset now, int days, int hour) =>
        period.PeriodType is not (PeriodType.Day or PeriodType.Week) && AutoLockAt(period, days, hour) <= now;

    /// <summary>
    /// 5D (N21): 409 <see cref="ErrorCodes.PeriodLocked"/> when the period is locked or past its autoLockAt, whether or not
    /// the sweep has locked it yet.
    /// </summary>
    public static async Task EnsureWritableAtAsync(AppDbContext db, EvaluationPeriod period, DateTimeOffset now, CancellationToken cancellationToken)
    {
        EnsureWritable(period);
        var (days, hour) = await LockRuleAsync(db, cancellationToken);
        if (IsOverdue(period, now, days, hour))
        {
            throw new ConflictException(
                ErrorCodes.GetDefaultMessage(ErrorCodes.PeriodLocked),
                ErrorCodes.PeriodLocked);
        }
    }

    /// <summary>Whether any of <paramref name="periods"/> is locked or past its autoLockAt under the lock rule in force (N21).</summary>
    public static async Task<bool> AnyLockedAsync(AppDbContext db, IReadOnlyCollection<EvaluationPeriod> periods, DateTimeOffset now, CancellationToken cancellationToken)
    {
        var (days, hour) = periods.Count == 0 ? default : await LockRuleAsync(db, cancellationToken);
        return periods.Any(p => p.Status is PeriodStatus.Locked or PeriodStatus.Closed || IsOverdue(p, now, days, hour));
    }

    /// <summary>The lock rule in force: <c>preCloseDeadlineDays</c> and <c>preCloseDeadlineHour</c> as stored, else the defaults.</summary>
    private static async Task<(int Days, int Hour)> LockRuleAsync(AppDbContext db, CancellationToken cancellationToken)
    {
        var defaults = new SystemParametersOptions();
        var stored = await db.SystemParameters.AsNoTracking()
            .Where(p => !p.IsDeleted && (p.Key == "preCloseDeadlineDays" || p.Key == "preCloseDeadlineHour"))
            .ToDictionaryAsync(p => p.Key, p => p.Value, cancellationToken);
        return (Stored(stored, "preCloseDeadlineDays") ?? defaults.PreCloseDeadlineDays,
            Stored(stored, "preCloseDeadlineHour") ?? defaults.PreCloseDeadlineHour);
    }

    // An out-of-range or malformed row is not trusted; the catalog decides (SystemParameter contract).
    private static int? Stored(Dictionary<string, string> stored, string key) =>
        stored.TryGetValue(key, out var raw) && SystemParameterCatalog.Find(key)!.TryValidateStoredText(raw, out var text)
            ? (int)decimal.Parse(text, System.Globalization.CultureInfo.InvariantCulture)
            : null;

    /// <summary>
    /// Throws 409 <see cref="ErrorCodes.MonthHardLocked"/> (BR-29) when <paramref name="date"/> falls in or before
    /// the hard-lock watermark month of <paramref name="period"/>. A target cannot be made effective in a month
    /// that is already hard-locked.
    /// </summary>
    public static void EnsureMonthOpen(EvaluationPeriod? period, DateOnly date)
    {
        if (period?.HardLockedThrough is not { } lockedThrough)
        {
            return;
        }

        var dateMonth = date.Year * 12 + date.Month;
        var lockedMonth = lockedThrough.Year * 12 + lockedThrough.Month;
        if (dateMonth <= lockedMonth)
        {
            throw new ConflictException(
                ErrorCodes.GetDefaultMessage(ErrorCodes.MonthHardLocked),
                ErrorCodes.MonthHardLocked);
        }
    }
}
