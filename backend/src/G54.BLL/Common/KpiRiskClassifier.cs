using G54.DAL.Entities;

namespace G54.BLL.Common;

/// <summary>Status of a KPI on the dashboards. The first four are the Risk states of a running period.</summary>
public static class KpiRiskStatus
{
    public const string Met = "MET";
    public const string OnTrack = "ON_TRACK";
    public const string Slow = "SLOW";
    public const string AtRisk = "AT_RISK";

    /// <summary>The period is over and the target was not reached.</summary>
    public const string NotMet = "NOT_MET";
    public const string NotStarted = "NOT_STARTED";
    public const string NoTarget = "NO_TARGET";
    public const string NoData = "NO_DATA";

    /// <summary>There is a value but no approved rule or basis to judge it; <see cref="KpiRiskResult.Reason"/> says which.</summary>
    public const string Unclassified = "UNCLASSIFIED";

    /// <summary>Whether the KPI has a conclusion, i.e. belongs to the denominator of the risk card (P6P-01).</summary>
    public static bool IsConcluded(string status) => status is Met or OnTrack or Slow or AtRisk or NotMet;
}

/// <summary>Why a KPI with a value stays <see cref="KpiRiskStatus.Unclassified"/>.</summary>
public static class KpiRiskReason
{
    public const string NoCalendar = "NO_CALENDAR";
    public const string NoClosedDay = "NO_CLOSED_DAY";
    public const string NoPlan = "NO_PLAN";

    /// <summary>Days are closed but the plan up to them is 0, so there is nothing to compare with.</summary>
    public const string NothingDueYet = "NOTHING_DUE_YET";
    public const string NoOpeningPlan = "NO_OPENING_PLAN";
    public const string NoGrowthPlan = "NO_GROWTH_PLAN";
    public const string NoPolicy = "NO_POLICY";
    /// <summary>No duty of the period has fallen due (P6Z-07); also the answer when every duty was exempted.</summary>
    public const string NotDue = "NOT_DUE";
    public const string OutOfCatalog = "OUT_OF_CATALOG";

    /// <summary>Nobody confirmed how far the imported source is complete.</summary>
    public const string SourceUnknown = "SOURCE_UNKNOWN";

    /// <summary>The imported source is confirmed only up to an earlier working day.</summary>
    public const string SourceLate = "SOURCE_LATE";

    /// <summary>Part of the unit has no reading at the closing date, so the total is too low to conclude.</summary>
    public const string SourcePartial = "SOURCE_PARTIAL";
}

/// <summary>Actual and expected value at the same closed cutoff, unrounded.</summary>
/// <param name="Target">Plan or threshold of the viewed period.</param>
/// <param name="Actual">Actual up to the last closed day; null when there is no data.</param>
/// <param name="Expected">E; null when it cannot be known.</param>
/// <param name="Clock">Working days of the viewed period.</param>
/// <param name="OpeningPlan">BALANCE only: planned balance at the start of the viewed period.</param>
/// <param name="Observations">Cases behind an average or a ratio; 0 when readings exist but nothing was due.</param>
/// <param name="PeriodEnd">Last day of the viewed period; decides whether a withdrawn KPI still belongs to it.</param>
public sealed record KpiRiskInput(
    decimal Target, decimal? Actual, decimal? Expected, KpiPeriodClock Clock, decimal? OpeningPlan = null,
    decimal? Observations = null, DateOnly? PeriodEnd = null);

/// <param name="Adherence">Percent of the expected progress reached; null when the KPI has no pace.</param>
/// <param name="GapRatio">Adverse gap as a ratio, used only to break priority ties (P6P-05); null when it has no positive base.</param>
public sealed record KpiRiskResult(string Status, decimal? Adherence = null, decimal? GapRatio = null, string? Reason = null);

/// <summary>The one place that turns an Actual into a dashboard status (Phase 6 calculation spec, section 3). Compares before rounding.</summary>
public static class KpiRiskClassifier
{
    private const decimal SingleUnitSlowShare = 0.5m;
    private const decimal SingleUnitAtRiskShare = 0.8m;
    private const decimal BalanceFloorShare = 0.25m;

    public static bool IsTargetValid(KpiDirection direction, decimal target) =>
        direction == KpiDirection.LowerBetter ? target >= 0m : target > 0m;

    public static KpiRiskResult Classify(KpiDefinition kpi, KpiRiskInput input, SystemParametersOptions settings)
    {
        if (!IsTargetValid(kpi.Direction, input.Target))
        {
            return new KpiRiskResult(KpiRiskStatus.NoTarget);
        }

        if (input.Clock.Phase == KpiPeriodPhase.NotStarted)
        {
            return new KpiRiskResult(KpiRiskStatus.NotStarted);
        }

        if (kpi.Code == KpiRiskPolicy.Training && input.Observations == 0m)
        {
            return Unclassified(KpiRiskReason.NotDue);
        }

        // P6Z-06A: a withdrawn KPI keeps the results up to its last period.
        if (!KpiWithdrawal.IsJudgedIn(kpi, input.PeriodEnd ?? DateOnly.MinValue, input.Clock.Phase == KpiPeriodPhase.Ended))
        {
            return Unclassified(KpiRiskReason.OutOfCatalog);
        }

        if (input.Actual is not decimal actual)
        {
            return new KpiRiskResult(KpiRiskStatus.NoData);
        }

        var miss = kpi.Direction switch
        {
            KpiDirection.LowerBetter => actual - input.Target,
            KpiDirection.OnTarget => Math.Abs(actual - input.Target),
            _ => input.Target - actual,
        };
        decimal? targetGap = input.Target > 0m ? Math.Max(0m, miss) / input.Target : null;
        if (input.Clock.Phase == KpiPeriodPhase.Ended)
        {
            return new KpiRiskResult(miss <= 0m ? KpiRiskStatus.Met : KpiRiskStatus.NotMet, GapRatio: targetGap);
        }

        if (kpi.Code == KpiRiskPolicy.RetiredLoanDisbursement)
        {
            return Unclassified(KpiRiskReason.OutOfCatalog);
        }

        if (kpi.Direction == KpiDirection.HigherBetter && kpi.AggregationType == KpiAggregationType.Sum)
        {
            return Volume(kpi, input, actual, settings);
        }

        if (kpi.Direction == KpiDirection.HigherBetter && kpi.AggregationType == KpiAggregationType.Balance)
        {
            return Balance(input, actual, settings);
        }

        // Zero tolerance (P6YE-04): one confirmed case is enough.
        if (kpi.Direction == KpiDirection.LowerBetter && kpi.AggregationType == KpiAggregationType.Sum && input.Target == 0m)
        {
            return new KpiRiskResult(miss <= 0m ? KpiRiskStatus.OnTrack : KpiRiskStatus.AtRisk);
        }

        if (KpiRiskPolicy.For(kpi.Code, settings).Margin is decimal margin)
        {
            return new KpiRiskResult(
                miss <= 0m ? KpiRiskStatus.OnTrack : miss <= margin ? KpiRiskStatus.Slow : KpiRiskStatus.AtRisk,
                GapRatio: targetGap);
        }

        // P6Z-07: the value is the share of due duties completed on time, so one late duty keeps it below 100 even when made up later.
        return kpi.Code == KpiRiskPolicy.Training && input.Target == 100m
            ? new KpiRiskResult(miss <= 0m ? KpiRiskStatus.OnTrack : KpiRiskStatus.AtRisk, GapRatio: targetGap)
            : Unclassified(KpiRiskReason.NoPolicy);
    }

    private static KpiRiskResult Volume(KpiDefinition kpi, KpiRiskInput input, decimal actual, SystemParametersOptions settings)
    {
        var expected = input.Expected;
        decimal? adherence = expected > 0m ? actual / expected.Value * 100m : null;
        decimal? gap = expected > 0m ? Math.Max(0m, expected.Value - actual) / expected.Value : null;
        KpiRiskResult Result(string status) => new(status, adherence, gap);

        if (actual >= input.Target)
        {
            return Result(KpiRiskStatus.Met);
        }

        if (input.Clock.ClosedShare is not decimal share)
        {
            return Unclassified(KpiRiskReason.NoCalendar);
        }

        var isCount = KpiRiskPolicy.IsCount(kpi);
        if (isCount && input.Target == 1m)
        {
            return Result(share < SingleUnitSlowShare ? KpiRiskStatus.OnTrack
                : share < SingleUnitAtRiskShare ? KpiRiskStatus.Slow
                : KpiRiskStatus.AtRisk);
        }

        if (expected is not decimal e)
        {
            return Unclassified(KpiRiskReason.NoPlan);
        }

        if (e <= 0m)
        {
            return Unclassified(input.Clock.ClosedDays == 0 ? KpiRiskReason.NoClosedDay : KpiRiskReason.NothingDueYet);
        }

        // Less than one whole product is due so far (P6Y-03).
        return Result(isCount && e < 1m ? KpiRiskStatus.OnTrack : ByAdherence(actual, e, settings));
    }

    private static KpiRiskResult Balance(KpiRiskInput input, decimal actual, SystemParametersOptions settings)
    {
        if (actual >= input.Target)
        {
            return new KpiRiskResult(KpiRiskStatus.Met, GapRatio: 0m);
        }

        if (input.OpeningPlan is not decimal opening)
        {
            return Unclassified(KpiRiskReason.NoOpeningPlan);
        }

        var growth = input.Target - opening;
        if (growth <= 0m)
        {
            return Unclassified(KpiRiskReason.NoGrowthPlan);
        }

        if (input.Expected is not decimal expected)
        {
            return Unclassified(input.Clock.ClosedShare is null ? KpiRiskReason.NoCalendar : KpiRiskReason.NoPlan);
        }

        var allowed = Math.Max(expected - opening, BalanceFloorShare * growth);
        var reached = allowed - (expected - actual);
        return new KpiRiskResult(
            ByAdherence(reached, allowed, settings), reached / allowed * 100m, Math.Max(0m, expected - actual) / allowed);
    }

    private static string ByAdherence(decimal actual, decimal expected, SystemParametersOptions settings) =>
        actual * 100m >= expected * settings.PersonalOnTrackPercent ? KpiRiskStatus.OnTrack
        : actual * 100m >= expected * settings.PersonalSlowPercent ? KpiRiskStatus.Slow
        : KpiRiskStatus.AtRisk;

    private static KpiRiskResult Unclassified(string reason) => new(KpiRiskStatus.Unclassified, Reason: reason);
}
