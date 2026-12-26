using G54.DAL.Entities;

namespace G54.BLL.Services;

/// <summary>
/// Review 5D M12 (N21, preflight 8.2): the one appeal deadline, read by the personal page and enforced on filing. It runs
/// <c>appealWindowDays</c> from when the numbers were published (else calculated, else last changed), in business time.
/// </summary>
internal static class AppealWindow
{
    public static DateTimeOffset Deadline(PerformanceEvaluation evaluation, int windowDays) =>
        (evaluation.NumbersPublishedAt ?? evaluation.CalculatedAt ?? evaluation.UpdatedAt).AddDays(Math.Max(1, windowDays));

    public static bool IsExpired(PerformanceEvaluation evaluation, int windowDays, DateTimeOffset businessNow) =>
        businessNow > Deadline(evaluation, windowDays);
}
