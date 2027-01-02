using System.Linq.Expressions;
using G54.BLL.Common;
using G54.BLL.Common.Constants;
using G54.BLL.Common.Extensions;
using G54.BLL.Dtos.Campaign;
using G54.DAL;
using G54.DAL.Entities;
using Microsoft.EntityFrameworkCore;

namespace G54.BLL.Services;

/// <summary>
/// Pace and KPI figures of the campaign list for the SCR-PRF-03 campaign card (docs/api/BRANCH_DASHBOARD_CONTRACT.md §3).
/// </summary>
public sealed partial class CampaignService
{
    /// <summary>
    /// The one definition of a handled customer (CAMPAIGN_CONTRACT.md §3.2): contacted, and a call counts only when it
    /// was answered.
    /// </summary>
    internal static readonly Expression<Func<CampaignCustomer, bool>> IsHandled = c =>
        c.ContactStatus != CampaignContactStatus.NotContacted
        && (c.ContactStatus != CampaignContactStatus.Called || c.CallAnswered == true);

    /// <summary>
    /// The one definition of an agreed customer whose result is confirmed (CAMPAIGN_CONTRACT.md §5.8): by a matched code
    /// when Core feeds the KPI of the product, by the finished work otherwise.
    /// </summary>
    internal static Expression<Func<CampaignCustomer, bool>> IsVerified(AppDbContext db) => c =>
        c.ContactStatus == CampaignContactStatus.Closed
        && c.Work != null
        && (c.Work.WorkType != null && c.Work.WorkType.WorkTypeKpis.Any(k => k.KpiDefinition.DataSource == KpiDataSource.Transaction)
            ? db.WorkTransactions.Any(t => t.WorkId == c.WorkId && t.Status == WorkTransactionStatus.Matched)
            : WorkStatusGroups.Completed.Contains(c.Work.Status));

    /// <summary>
    /// The one definition of a reached customer (CAMPAIGN_CONTRACT.md §5.10): talked to at least once. A later missed call
    /// never takes it away, and giving up on a customer nobody could reach does not count.
    /// </summary>
    internal static Expression<Func<CampaignCustomer, bool>> IsReached(AppDbContext db) => c =>
        c.MetAt != null
        || c.ContactStatus == CampaignContactStatus.AppointmentSet
        || c.ContactStatus == CampaignContactStatus.Met
        || c.ContactStatus == CampaignContactStatus.Closed
        || (c.ContactStatus == CampaignContactStatus.Called && c.CallAnswered == true)
        || (c.ContactStatus == CampaignContactStatus.Lost && c.LostReason != CampaignCustomerService.LostUnreachable)
        || db.CustomerContactResults.Any(r => r.CampaignCustomerId == c.Id && r.Contact.UndoneAt == null
            && r.Result != ContactResult.NoAnswer && r.LostReason != CampaignCustomerService.LostUnreachable)
        || db.WorkActivities.Any(a => a.WorkId == c.WorkId && a.UndoneAt == null
            && (a.ContactResult == ContactResult.Talked || a.ContactResult == ContactResult.Agreed));

    /// <summary>An agreed customer whose codes are sent and none is matched yet.</summary>
    internal static Expression<Func<CampaignCustomer, bool>> IsWaitingCore(AppDbContext db) => c =>
        c.ContactStatus == CampaignContactStatus.Closed
        && c.Work != null
        && c.Work.WorkType != null && c.Work.WorkType.WorkTypeKpis.Any(k => k.KpiDefinition.DataSource == KpiDataSource.Transaction)
        && db.WorkTransactions.Any(t => t.WorkId == c.WorkId && t.Reason != WorkTransactionReason.EnteredByMistake)
        && !db.WorkTransactions.Any(t => t.WorkId == c.WorkId && t.Status == WorkTransactionStatus.Matched);

    /// <summary>Done / total × 100 (1 decimal); 0 when there is nothing to do.</summary>
    public static decimal ProgressPercent(int total, int done) =>
        total > 0 ? Math.Round((decimal)done / total * 100m, 1) : 0m;

    /// <summary>Share of the campaign's days that have started by <paramref name="today"/>, clamped to 0..100 (1 decimal).</summary>
    public static decimal TimeElapsedPercent(DateOnly startDate, DateOnly endDate, DateOnly today)
    {
        var totalDays = endDate.DayNumber - startDate.DayNumber + 1;
        if (totalDays <= 0)
        {
            return 100m;
        }

        var elapsed = (decimal)(today.DayNumber - startDate.DayNumber + 1) / totalDays * 100m;
        return Math.Round(Math.Clamp(elapsed, 0m, 100m), 1);
    }

    private static async Task<int> CountSlowCampaignsAsync(
        IQueryable<BusinessCampaign> query,
        DateOnly today,
        CancellationToken cancellationToken)
    {
        var rows = await query
            .Where(c => c.Status == BusinessCampaignStatus.Running)
            .Select(c => new
            {
                c.StartDate,
                c.EndDate,
                Customers = c.CampaignCustomers.Count,
                Handled = c.CampaignCustomers.AsQueryable().Count(IsHandled),
                Works = c.Works.Count(w => w.Outcome != WorkOutcome.CreatedByMistake),
                Completed = c.Works.Count(w => WorkStatusGroups.Completed.Contains(w.Status)),
            })
            .ToListAsync(cancellationToken);

        return rows.Count(r =>
            (r.Customers > 0 ? ProgressPercent(r.Customers, r.Handled) : ProgressPercent(r.Works, r.Completed))
            < TimeElapsedPercent(r.StartDate, r.EndDate, today));
    }

    /// <summary>Adds progress, pace and the campaign KPI (target / actual) to a page of campaigns.</summary>
    private async Task<List<CampaignSummaryDto>> AddPaceAsync(
        List<CampaignSummaryDto> items,
        DateOnly today,
        CancellationToken cancellationToken)
    {
        var figuresOf = await LoadFiguresAsync(items.ConvertAll(c => c.Id), today, cancellationToken);
        return items.ConvertAll(c =>
        {
            var figures = figuresOf[c.Id];
            var progress = figures.ProgressPercent(c.GeneratedWorksCount, c.CompletedWorksCount);
            var elapsed = TimeElapsedPercent(c.StartDate, c.EndDate, today);
            return c with
            {
                ProgressPercent = progress,
                TimeElapsedPercent = elapsed,
                PaceGap = Math.Round(progress - elapsed, 1),
                KpiCode = figures.Kpi?.Code,
                KpiName = figures.Kpi?.Name,
                TargetUnit = figures.Kpi?.Unit,
                TargetValue = figures.Target,
                ActualValue = figures.Actual,
                CustomerTotal = figures.CustomerTotal,
                CustomerHandled = figures.Handled,
                CustomerClosed = figures.Closed,
            };
        });
    }

    /// <summary>KPI, target, actual and customer counts of each campaign; the list and the detail both read them here.</summary>
    private async Task<Dictionary<Guid, CampaignFigures>> LoadFiguresAsync(
        List<Guid> ids,
        DateOnly today,
        CancellationToken cancellationToken)
    {
        var kpiOf = await ResolveCampaignKpisAsync(ids, today, cancellationToken);
        var isVerified = IsVerified(db);
        var campaigns = await db.BusinessCampaigns.AsNoTracking()
            .Where(c => ids.Contains(c.Id))
            .Select(c => new
            {
                c.Id,
                c.TargetValue,
                c.StartDate,
                c.EndDate,
                Total = c.CampaignCustomers.Count,
                Handled = c.CampaignCustomers.AsQueryable().Count(IsHandled),
                Closed = c.CampaignCustomers.Count(x => x.ContactStatus == CampaignContactStatus.Closed),
                Verified = c.CampaignCustomers.AsQueryable().Count(isVerified),
                Lost = c.CampaignCustomers.Count(x => x.ContactStatus == CampaignContactStatus.Lost),
            })
            .ToListAsync(cancellationToken);

        var workTargets = await db.Works.AsNoTracking()
            .Where(w => w.BusinessCampaignId != null && ids.Contains(w.BusinessCampaignId.Value) && w.TargetValue != null)
            .GroupBy(w => w.BusinessCampaignId!.Value)
            .Select(g => new { CampaignId = g.Key, Target = g.Sum(w => w.TargetValue!.Value) })
            .ToDictionaryAsync(x => x.CampaignId, x => x.Target, cancellationToken);

        var actualItems = await db.WorkResultItems.AsNoTracking()
            .Where(i => i.VerifiedWorkResult.Status == VerifiedResultStatus.Valid)
            .Select(i => new
            {
                CampaignId = i.VerifiedWorkResult.Verification != null
                    ? i.VerifiedWorkResult.Verification.ResultSubmission.Work.BusinessCampaignId
                    : i.VerifiedWorkResult.WorkTransaction != null
                        ? i.VerifiedWorkResult.WorkTransaction.Work.BusinessCampaignId
                        : null,
                i.ActualProgress.TargetAssignment.KpiDefinitionId,
                i.ActualProgress.ProgressDate,
                i.ActualProgress.TargetAssignment.EmployeeId,
                i.RawValue,
            })
            .Where(x => x.CampaignId != null && ids.Contains(x.CampaignId.Value))
            .ToListAsync(cancellationToken);

        // A new-customer KPI is credited by the CIF event, never by the Work, so its results are read from the credits.
        var cifCredits = new List<CampaignCifCredit>();
        if (kpiOf.Values.Any(k => k.CreditedFromCifEvent))
        {
            var from = campaigns.Min(c => c.StartDate);
            var to = campaigns.Max(c => c.EndDate);
            cifCredits = await CampaignCifCreditReader.LoadAsync(
                db, db.CustomerKpiCredits.Where(c => c.ProgressDate >= from && c.ProgressDate <= to), cancellationToken);
        }

        return campaigns.ToDictionary(c => c.Id, c =>
        {
            var kpi = kpiOf.GetValueOrDefault(c.Id);
            var results = kpi is null
                ? []
                : actualItems
                    .Where(x => x.CampaignId == c.Id && x.KpiDefinitionId == kpi.Id
                        && x.ProgressDate >= c.StartDate && x.ProgressDate <= c.EndDate)
                    .Select(x => new CampaignResult(x.EmployeeId, x.RawValue))
                    .Concat(cifCredits
                        .Where(x => x.CampaignId == c.Id && x.KpiDefinitionId == kpi.Id)
                        .Select(x => new CampaignResult(x.EmployeeId, x.Value)))
                    .ToList();
            return new CampaignFigures(
                kpi,
                c.TargetValue ?? (kpi is not null && workTargets.TryGetValue(c.Id, out var target) ? target : null),
                kpi is null ? null : results.Sum(r => r.Value),
                c.Total,
                c.Handled,
                c.Closed,
                c.Verified,
                c.Lost,
                results);
        });
    }

    /// <summary>
    /// The KPI each campaign is measured by: the KPI of its work types (effective today, required first, then earliest),
    /// only when every work type of the campaign maps to the same one.
    /// </summary>
    private async Task<Dictionary<Guid, CampaignKpi>> ResolveCampaignKpisAsync(
        List<Guid> campaignIds,
        DateOnly today,
        CancellationToken cancellationToken)
    {
        var campaignTypes = await db.CampaignWorkTypes.AsNoTracking()
            .Where(cwt => campaignIds.Contains(cwt.BusinessCampaignId))
            .Select(cwt => new { cwt.BusinessCampaignId, cwt.WorkTypeId })
            .ToListAsync(cancellationToken);

        var workTypeIds = campaignTypes.Select(x => x.WorkTypeId).Distinct().ToList();
        var typeKpis = (await db.WorkTypeKpis.AsNoTracking()
                .Where(k => workTypeIds.Contains(k.WorkTypeId)
                    && k.EffectiveFrom <= today
                    && (k.EffectiveTo == null || k.EffectiveTo >= today))
                .OrderByDescending(k => k.IsRequired).ThenBy(k => k.EffectiveFrom).ThenBy(k => k.Id)
                .Select(k => new
                {
                    k.WorkTypeId,
                    Kpi = new CampaignKpi(k.KpiDefinitionId, k.KpiDefinition.Code, k.KpiDefinition.Name, k.KpiDefinition.Unit,
                        k.KpiDefinition.CreditedFromCifEvent),
                })
                .ToListAsync(cancellationToken))
            .GroupBy(k => k.WorkTypeId)
            .ToDictionary(g => g.Key, g => g.First().Kpi);

        var result = new Dictionary<Guid, CampaignKpi>();
        foreach (var campaign in campaignTypes.GroupBy(x => x.BusinessCampaignId))
        {
            var kpis = campaign.Select(x => typeKpis.GetValueOrDefault(x.WorkTypeId)).ToList();
            if (kpis.All(k => k is not null) && kpis.Select(k => k!.Id).Distinct().Count() == 1)
            {
                result[campaign.Key] = kpis[0]!;
            }
        }

        return result;
    }

    private sealed record CampaignKpi(Guid Id, string Code, string Name, string Unit, bool CreditedFromCifEvent);

    private sealed record CampaignResult(Guid? EmployeeId, decimal Value);

    private sealed record CampaignFigures(
        CampaignKpi? Kpi, decimal? Target, decimal? Actual, int CustomerTotal, int Handled, int Closed, int Verified, int Lost,
        IReadOnlyList<CampaignResult> Results)
    {
        /// <summary>Handled customers over all customers; a campaign without customers is measured by its works.</summary>
        public decimal ProgressPercent(int totalWorks, int completedWorks) => CustomerTotal > 0
            ? CampaignService.ProgressPercent(CustomerTotal, Handled)
            : CampaignService.ProgressPercent(totalWorks, completedWorks);
    }
}
