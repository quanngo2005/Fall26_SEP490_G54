using G54.BLL.Common.Extensions;
using G54.DAL;
using G54.DAL.Entities;
using Microsoft.EntityFrameworkCore;

namespace G54.BLL.Common;

/// <summary>
/// The part of <c>DepartmentService.LoadKpiRowsAsync</c> and <c>EvaluationService.LoadDashboardKpiRowsAsync</c>
/// that is truly identical once a caller has resolved one <see cref="TargetRow"/> per KPI — which targets count
/// (department-only vs. department-or-employee-level) and the month/quarter fallback differ between the two
/// callers and stay with each of them. Shared from here down: KPI definition
/// lookup, actual read via <see cref="EmployeeDepartmentTimeline"/>, distinct-customer handling (EX06B), BALANCE
/// snapshot handling (B06/B08), campaign actual (BR-26, opt-in) and rounding.
/// </summary>
internal static class KpiUnitRowReader
{
    public sealed record TargetRow(
        Guid KpiDefinitionId,
        int Version,
        decimal TargetValue,
        string Code,
        string Name,
        string Unit,
        KpiDirection Direction,
        KpiAggregationType AggregationType,
        decimal? MaxAchievementPercent);

    public sealed record UnitKpiRow(
        Guid KpiDefinitionId,
        string Code,
        string Name,
        string Unit,
        KpiDirection Direction,
        decimal TargetValue,
        decimal? ActualValue,
        decimal? AchievementPercent,
        decimal? CampaignActualValue,
        int UnattributedActualCount,
        string? BalanceStatus);

    public static async Task<List<UnitKpiRow>> BuildAsync(
        AppDbContext db,
        TimeProvider time,
        List<TargetRow> latest,
        List<Guid> subtree,
        EvaluationPeriod period,
        bool includeCampaign,
        Func<KpiDirection, decimal, decimal?, decimal?, decimal?> achievement,
        CancellationToken cancellationToken)
    {
        if (latest.Count == 0)
        {
            return [];
        }

        var kpiIds = latest.Select(a => a.KpiDefinitionId).ToList();
        var kpis = await db.KpiDefinitions.AsNoTracking().Where(k => kpiIds.Contains(k.Id)).ToListAsync(cancellationToken);
        var progress = await EmployeeDepartmentTimeline.ReadActualsAndRatingsAsync(
            db.ActualProgresses, db.ServiceRatings, db.EmployeeDepartmentHistories, kpis,
            latest.Where(a => EmployeeDepartmentTimeline.UsesHistory(a.AggregationType)).Select(a => a.KpiDefinitionId).ToList(),
            subtree, period.StartDate, period.EndDate, cancellationToken);
        var byKpi = progress.Where(p => !p.Unattributed).ToLookup(p => p.KpiDefinitionId);
        var unattributed = progress.Where(p => p.Unattributed).ToLookup(p => p.KpiDefinitionId);
        var campaign = includeCampaign
            ? await LoadCampaignActualsAsync(db,
                latest.Where(a => a.AggregationType == KpiAggregationType.Sum)
                    .SelectMany(a => byKpi[a.KpiDefinitionId]).Select(p => p.Id).ToList(),
                cancellationToken)
            : [];

        // EX06B: distinct CIF for the unit and period, rebuilt from the employees' rows (never a sum of their counts).
        var distinctRows = latest.Where(a => KpiDistinctCustomerReader.Applies(a.Code)).ToDictionary(a => a.KpiDefinitionId,
            a => byKpi[a.KpiDefinitionId].Select(p => new DistinctProgressRow(p.Id, p.EmployeeId, p.Value)).ToList());
        var cifs = await KpiDistinctCustomerReader.LoadAsync(db.WorkResultItems, distinctRows.Values.SelectMany(r => r).ToList(), cancellationToken);
        var periodClosed = period.Status == PeriodStatus.Closed;

        var balances = await LoadBalanceActualsAsync(db, time,
            latest.Where(a => a.AggregationType == KpiAggregationType.Balance).Select(a => a.KpiDefinitionId).ToList(),
            subtree, period, cancellationToken);

        return latest
            .Select(a =>
            {
                if (a.AggregationType == KpiAggregationType.Balance)
                {
                    var (balanceValue, balanceStatus) = balances[a.KpiDefinitionId];
                    return new UnitKpiRow(
                        a.KpiDefinitionId,
                        a.Code,
                        a.Name,
                        a.Unit,
                        a.Direction,
                        a.TargetValue,
                        balanceValue,
                        achievement(a.Direction, a.TargetValue, balanceValue, a.MaxAchievementPercent),
                        null,
                        0,
                        balanceStatus);
                }

                var actual = distinctRows.TryGetValue(a.KpiDefinitionId, out var distinct)
                    ? KpiDistinctCustomerReader.Count(distinct, cifs, periodClosed).Actual.Actual
                    : AggregateActual(a.AggregationType, a.Unit, byKpi[a.KpiDefinitionId].Select(p => new KpiActualRow(p.Value, p.Denominator)).ToList());
                decimal? campaignActual = includeCampaign && actual.HasValue && a.AggregationType == KpiAggregationType.Sum
                    ? Round(campaign.GetValueOrDefault(a.KpiDefinitionId))
                    : null;
                return new UnitKpiRow(
                    a.KpiDefinitionId,
                    a.Code,
                    a.Name,
                    a.Unit,
                    a.Direction,
                    a.TargetValue,
                    actual,
                    achievement(a.Direction, a.TargetValue, actual, a.MaxAchievementPercent),
                    campaignActual,
                    unattributed[a.KpiDefinitionId].Count(),
                    null);
            })
            .ToList();
    }

    /// <summary>
    /// BALANCE KPIs (B06/B08): a unit's Actual is the sum of each attributed employee's closing-date balance
    /// snapshot, attribution decided by department HISTORY at the closing date (not Employee.DepartmentId).
    /// </summary>
    private static async Task<Dictionary<Guid, (decimal? Value, string Status)>> LoadBalanceActualsAsync(
        AppDbContext db,
        TimeProvider time,
        List<Guid> balanceKpiIds,
        List<Guid> subtree,
        EvaluationPeriod period,
        CancellationToken cancellationToken)
    {
        var result = new Dictionary<Guid, (decimal?, string)>();
        if (balanceKpiIds.Count == 0)
        {
            return result;
        }

        var closingDate = KpiBalanceSnapshotReader.ClosingDate(period.EndDate, time.GetBusinessToday());
        var candidateEmployeeIds = await db.EmployeeDepartmentHistories.AsNoTracking()
            .Where(h => h.EffectiveFrom <= closingDate && (h.EffectiveTo == null || h.EffectiveTo > closingDate)
                && subtree.Contains(h.DepartmentId))
            .Select(h => h.EmployeeId)
            .Distinct()
            .ToListAsync(cancellationToken);
        var timeline = await EmployeeDepartmentTimeline.LoadAsync(
            db.EmployeeDepartmentHistories, candidateEmployeeIds, closingDate, closingDate, cancellationToken);

        foreach (var kpiId in balanceKpiIds)
        {
            result[kpiId] = await KpiBalanceSnapshotReader.UnitBalanceAsync(
                db, candidateEmployeeIds, subtree, kpiId, closingDate, timeline.DepartmentOn, cancellationToken);
        }

        return result;
    }

    /// <summary>
    /// Sum of the raw values that VALID verified results of campaign work added to the progress rows counted in the
    /// KPI actual (same KPI, period and subtree filters), by KPI. A verified result reaches its work through the
    /// verification's submission or through the matched transaction. New-customer credits have no work and are added from
    /// <see cref="CampaignCifCreditReader"/>.
    /// </summary>
    private static async Task<Dictionary<Guid, decimal>> LoadCampaignActualsAsync(
        AppDbContext db,
        List<Guid> progressIds,
        CancellationToken cancellationToken)
    {
        if (progressIds.Count == 0)
        {
            return [];
        }

        var actuals = await db.WorkResultItems.AsNoTracking()
            .Where(i => i.VerifiedWorkResult.Status == VerifiedResultStatus.Valid
                && i.ActualProgress.Status == ActualProgressStatus.Valid
                && progressIds.Contains(i.ActualProgressId)
                && ((i.VerifiedWorkResult.Verification != null
                        && i.VerifiedWorkResult.Verification.ResultSubmission.Work.BusinessCampaign!.StartDate <= i.ActualProgress.ProgressDate
                        && i.VerifiedWorkResult.Verification.ResultSubmission.Work.BusinessCampaign!.EndDate >= i.ActualProgress.ProgressDate)
                    || (i.VerifiedWorkResult.WorkTransaction != null
                        && i.VerifiedWorkResult.WorkTransaction.Work.BusinessCampaign!.StartDate <= i.ActualProgress.ProgressDate
                        && i.VerifiedWorkResult.WorkTransaction.Work.BusinessCampaign!.EndDate >= i.ActualProgress.ProgressDate)))
            .GroupBy(i => i.ActualProgress.TargetAssignment.KpiDefinitionId)
            .Select(g => new { KpiDefinitionId = g.Key, Value = g.Sum(i => i.RawValue) })
            .ToDictionaryAsync(x => x.KpiDefinitionId, x => x.Value, cancellationToken);
        var cifCredits = await CampaignCifCreditReader.LoadAsync(
            db, db.CustomerKpiCredits.Where(c => progressIds.Contains(c.ActualProgressId)), cancellationToken);
        foreach (var credit in cifCredits)
        {
            actuals[credit.KpiDefinitionId] = actuals.GetValueOrDefault(credit.KpiDefinitionId) + credit.Value;
        }

        return actuals;
    }

    private static decimal? AggregateActual(KpiAggregationType type, string unit, IReadOnlyCollection<KpiActualRow> rows)
    {
        var actual = KpiActualCalculator.Aggregate(type, unit, rows).Actual;
        return actual.HasValue ? Round(actual.Value) : null;
    }

    private static decimal Round(decimal value) => Math.Round(value, 2, MidpointRounding.AwayFromZero);
}
