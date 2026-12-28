using G54.DAL.Entities;

namespace G54.BLL.Common;

/// <summary>
/// Dashboard rules per KPI (Phase 6 KPI risk matrix): SLOW margin, low-sample mark and forecast support. The numbers come
/// from the system parameters; a KPI without an approved rule has null and is never given a default.
/// </summary>
public sealed record KpiRiskPolicy(decimal? Margin, int? SampleMark, bool SupportsForecast)
{
    /// <summary>Replaced by KPI_DIRECT_LOAN_DISB; still shown, outside Risk while its period runs.</summary>
    public const string RetiredLoanDisbursement = "KPI_LOAN_DISB";
    public const string Training = "KPI_TRAINING";
    public const string Casa = "KPI_CASA";

    private static readonly HashSet<string> ForecastCodes = new(StringComparer.Ordinal)
    {
        "KPI_NFI", "KPI_FEE_CARD", "KPI_INSURANCE", Casa, "KPI_TERM_DEP", "KPI_ACC_OPEN", "KPI_NEW_CUST", "KPI_CARD_DEBIT",
        "KPI_CARD_CREDIT", "KPI_EBANK_ACTIVE", "KPI_INSURANCE_CNT", "KPI_AUTO_SAVING", "KPI_FX_FEE", "KPI_QR", "KPI_DIRECT_LOAN_DISB",
    };

    public static KpiRiskPolicy For(string code, SystemParametersOptions settings)
    {
        (decimal? Margin, int? Mark) = code switch
        {
            "KPI_CARD_ACTIVE" => (settings.RiskMarginCardActive, settings.LowSampleCardActive),
            "KPI_LEAD_CONV" => (settings.RiskMarginLeadConv, settings.LowSampleLeadConv),
            "KPI_CROSS_SELL" => (settings.RiskMarginCrossSell, settings.LowSampleCrossSell),
            "KPI_CSAT" => (settings.RiskMarginCsat, settings.LowSampleCsat),
            "KPI_DOC_COMPLIANCE" => (settings.RiskMarginDocCompliance, settings.LowSampleDocCompliance),
            "KPI_1STAR_RATE" => (settings.RiskMarginOneStar, settings.LowSampleOneStar),
            "KPI_CHURN" => (settings.RiskMarginChurn, null),
            _ => ((decimal?)null, (int?)null),
        };
        return new KpiRiskPolicy(Margin, Mark, ForecastCodes.Contains(code));
    }

    /// <summary>Whole products or cases: a SUM KPI measured in neither money nor percent.</summary>
    public static bool IsCount(KpiDefinition kpi) =>
        kpi.AggregationType == KpiAggregationType.Sum
        && !kpi.Unit.Contains("VND", StringComparison.OrdinalIgnoreCase)
        && !kpi.Unit.Contains('%');

    /// <summary>LOW_SAMPLE label (P6YE-06): 0 &lt; n &lt; mark. A label only; it never changes the status.</summary>
    public bool IsLowSample(decimal? samples) => SampleMark is int mark && samples > 0m && samples < mark;
}
