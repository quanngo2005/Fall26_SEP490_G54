using G54.DAL.Entities;

namespace G54.BLL.Common;

/// <summary>Why a KPI has no forecast.</summary>
public static class KpiForecastReason
{
    public const string NotSupported = "NOT_SUPPORTED";
    public const string PeriodNotRunning = "PERIOD_NOT_RUNNING";
    public const string NoTarget = "NO_TARGET";
    public const string NoData = "NO_DATA";
    public const string NoPlan = "NO_PLAN";
    public const string TooEarly = "TOO_EARLY";
    public const string NegativeCount = "NEGATIVE_COUNT";
}

/// <param name="Value">Projected value at the end of the period if the pace against the plan holds.</param>
/// <param name="Rate">Forecast over target, percent; equals the adherence.</param>
/// <param name="Shortfall">Projected distance to the target, 0 when it is reached.</param>
/// <param name="IsHigh">Over 200% of the target: shown with a warning, never capped (P6F-04).</param>
/// <param name="Reason">Set, with every value null, when there is no forecast.</param>
public sealed record KpiForecast(decimal? Value, decimal? Rate, decimal? Shortfall, bool IsHigh, string? Reason);

/// <param name="Required">What must be done per remaining working day; null once met or out of days.</param>
/// <param name="Current">What was done per closed working day.</param>
/// <param name="IncreasePercent">Required over current minus one, percent; null without a positive current pace.</param>
public sealed record KpiPace(decimal? Required, decimal? Current, decimal? IncreasePercent);

/// <summary>Seasonal forecast and required pace of a SUM higher-is-better KPI at the closed cutoff (P6F-01 to P6F-06). Never rounded.</summary>
public static class KpiForecastCalculator
{
    private const int MinClosedDays = 5;
    private const decimal MinExpectedPercent = 10m;
    private const decimal HighRatePercent = 200m;

    public static KpiForecast Forecast(KpiDefinition kpi, KpiRiskInput input, SystemParametersOptions settings)
    {
        if (!KpiRiskPolicy.For(kpi.Code, settings).SupportsForecast)
        {
            return None(KpiForecastReason.NotSupported);
        }

        if (input.Clock.Phase != KpiPeriodPhase.Running)
        {
            return None(KpiForecastReason.PeriodNotRunning);
        }

        if (input.Target <= 0m)
        {
            return None(KpiForecastReason.NoTarget);
        }

        if (input.Actual is not decimal actual)
        {
            return None(KpiForecastReason.NoData);
        }

        if (input.Expected is not decimal expected)
        {
            return None(KpiForecastReason.NoPlan);
        }

        if (input.Clock.ClosedDays < MinClosedDays || expected <= 0m || expected * 100m < input.Target * MinExpectedPercent)
        {
            return None(KpiForecastReason.TooEarly);
        }

        if (actual < 0m && KpiRiskPolicy.IsCount(kpi))
        {
            return None(KpiForecastReason.NegativeCount);
        }

        var value = input.Target * actual / expected;
        var rate = actual * 100m / expected;
        return new KpiForecast(value, rate, Math.Max(0m, input.Target - value), rate > HighRatePercent, null);
    }

    /// <summary>Does not wait for the forecast conditions (P6F-05).</summary>
    public static KpiPace Pace(KpiRiskInput input)
    {
        if (input.Clock.Phase != KpiPeriodPhase.Running || input.Actual is not decimal actual)
        {
            return new KpiPace(null, null, null);
        }

        var missing = input.Target - actual;
        decimal? required = missing > 0m && input.Clock.RemainingDays > 0 ? missing / input.Clock.RemainingDays : null;
        decimal? current = input.Clock.ClosedDays > 0 ? actual / input.Clock.ClosedDays : null;
        return new KpiPace(required, current, required.HasValue && current > 0m ? (required / current - 1m) * 100m : null);
    }

    private static KpiForecast None(string reason) => new(null, null, null, false, reason);
}
