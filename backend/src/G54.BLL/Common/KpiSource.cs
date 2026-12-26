using G54.BLL.Services;
using G54.DAL.Entities;
using Microsoft.EntityFrameworkCore;

namespace G54.BLL.Common;

/// <summary>Where the readings of a KPI come from, which decides how their completeness is proven (P6D-05).</summary>
public enum KpiSourceKind
{
    /// <summary>Core Banking file: complete through the day its import batch confirms.</summary>
    CoreBanking,

    /// <summary>Service rating file: complete through the day its import batch confirms.</summary>
    ServiceRating,

    /// <summary>Recorded in BPMS itself on the event (CIF credit): always up to date.</summary>
    Internal,

    /// <summary>A dated balance snapshot proves itself; a missing one is already "no data".</summary>
    Balance,

    /// <summary>Entered as single readings with no feed behind them, so nothing can prove that none is missing.</summary>
    Unproven,
}

/// <summary>How far each imported source is confirmed complete for the viewed units; null means nobody confirmed it.</summary>
public sealed record KpiSourceMarks(DateOnly? CoreBanking, DateOnly? ServiceRating)
{
    private static readonly HashSet<string> UnprovenCodes = new(StringComparer.Ordinal)
    {
        "KPI_LEAD_CONV", "KPI_RISK_SEVERE", "KPI_COMPLAINT", "KPI_DOC_COMPLIANCE", KpiRiskPolicy.Training,
    };

    public static KpiSourceKind KindOf(KpiDefinition kpi) =>
        kpi.AggregationType == KpiAggregationType.Balance ? KpiSourceKind.Balance
        : kpi.CreditedFromCifEvent ? KpiSourceKind.Internal
        : UnprovenCodes.Contains(kpi.Code) ? KpiSourceKind.Unproven
        : kpi.DataSource == KpiDataSource.ServiceRating ? KpiSourceKind.ServiceRating
        : KpiSourceKind.CoreBanking;

    /// <summary>
    /// The marks shared by all the given departments: each one takes the latest mark of itself or a unit above it, and the
    /// slowest department decides. A batch with row errors confirms nothing, because the rejected rows are missing.
    /// </summary>
    internal static async Task<KpiSourceMarks> LoadAsync(
        IQueryable<ImportBatch> batches, DepartmentHierarchy hierarchy, IReadOnlyCollection<Guid> departmentIds, CancellationToken ct) =>
        Of(await ConfirmedAsync(batches, ct), hierarchy, departmentIds);

    /// <summary>The latest confirmed day of every unit and source, read once for a screen that shows many units.</summary>
    internal static async Task<IReadOnlyList<KpiUnitMark>> ConfirmedAsync(IQueryable<ImportBatch> batches, CancellationToken ct) =>
        await batches.AsNoTracking()
            .Where(b => b.DataCompleteThrough != null && b.CoveredDepartmentId != null && b.ErrorRows == 0)
            .GroupBy(b => new { b.FileType, DepartmentId = b.CoveredDepartmentId!.Value })
            .Select(g => new KpiUnitMark(g.Key.FileType, g.Key.DepartmentId, g.Max(b => b.DataCompleteThrough)!.Value))
            .ToListAsync(ct);

    internal static KpiSourceMarks Of(
        IReadOnlyList<KpiUnitMark> marks, DepartmentHierarchy hierarchy, IReadOnlyCollection<Guid> departmentIds)
    {
        var chains = departmentIds.Distinct().Where(hierarchy.Nodes.ContainsKey)
            .Select(id => hierarchy.Ancestors(id).Select(a => a.Id).Append(id).ToHashSet()).ToArray();
        DateOnly? Shared(ImportFileType type)
        {
            var own = chains.Select(chain => marks.Where(m => m.FileType == type && chain.Contains(m.DepartmentId))
                .Max(m => (DateOnly?)m.Through)).ToArray();
            return own.Length == 0 || own.Any(m => m is null) ? null : own.Min();
        }

        return new KpiSourceMarks(Shared(ImportFileType.Transaction), Shared(ImportFileType.ServiceRating));
    }

    /// <summary>The last day the source must cover: files arrive every working day, so a weekend or holiday needs nothing new.</summary>
    public static DateOnly RequiredThrough(IEnumerable<DateOnly> workingDays, DateOnly end, DateOnly today)
    {
        var lastClosed = end < today ? end : today.AddDays(-1);
        return workingDays.Where(d => d <= lastClosed).Select(d => (DateOnly?)d).Max() ?? lastClosed;
    }

    /// <param name="isFinal">The period is locked or closed: its result was settled and is not questioned again.</param>
    public KpiSourceCheck Check(KpiDefinition kpi, DateOnly requiredThrough, bool isFinal)
    {
        var kind = KindOf(kpi);
        var isImported = kind is KpiSourceKind.CoreBanking or KpiSourceKind.ServiceRating;
        var mark = kind == KpiSourceKind.ServiceRating ? ServiceRating : kind == KpiSourceKind.CoreBanking ? CoreBanking : null;
        var isProven = kind == KpiSourceKind.Internal || mark >= requiredThrough;
        return new KpiSourceCheck(mark, isProven,
            !isImported || isFinal || isProven ? null : mark is null ? KpiRiskReason.SourceUnknown : KpiRiskReason.SourceLate);
    }
}

internal sealed record KpiUnitMark(ImportFileType FileType, Guid DepartmentId, DateOnly Through);

/// <param name="CompleteThrough">Day the source is confirmed complete through; null when unknown or not imported.</param>
/// <param name="IsProven">The source covers the whole viewed time, so a volume KPI without readings is a real 0.</param>
/// <param name="Reason">Why the current Risk cannot be concluded; null when it can.</param>
public sealed record KpiSourceCheck(DateOnly? CompleteThrough, bool IsProven, string? Reason)
{
    /// <summary>The first day not covered yet: actual and E are compared before it when the source is late, else before today.</summary>
    public DateOnly CutoffDay(DateOnly start, DateOnly today) =>
        Reason == KpiRiskReason.SourceLate && CompleteThrough!.Value >= start && CompleteThrough.Value.AddDays(1) < today
            ? CompleteThrough.Value.AddDays(1)
            : today;

    /// <summary>
    /// Withdraws a conclusion the missing data could still change. A reached volume and a confirmed violation stay: more rows
    /// cannot undo them. The adherence of a late source is kept, because it is exact on the day the data is complete.
    /// </summary>
    public KpiRiskResult Apply(KpiDefinition kpi, KpiRiskResult risk)
    {
        if (Reason is null || !KpiRiskStatus.IsConcluded(risk.Status))
        {
            return risk;
        }

        var isSum = kpi.AggregationType == KpiAggregationType.Sum;
        var isFixed = isSum && (kpi.Direction == KpiDirection.HigherBetter
            ? risk.Status == KpiRiskStatus.Met && !kpi.AllowsNegativeActual
            : kpi.Direction == KpiDirection.LowerBetter && risk.Status is KpiRiskStatus.AtRisk or KpiRiskStatus.NotMet);
        return isFixed ? risk
            : new KpiRiskResult(KpiRiskStatus.Unclassified, Reason == KpiRiskReason.SourceLate ? risk.Adherence : null, Reason: Reason);
    }
}
