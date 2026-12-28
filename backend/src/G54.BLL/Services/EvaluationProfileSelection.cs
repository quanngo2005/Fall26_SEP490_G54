using G54.DAL.Entities;

namespace G54.BLL.Services;

/// <summary>
/// Which profile scores a period (P5X-08): approved, and in effect from its first to its last day. A period is never
/// split between two profiles and never falls back to the newest ACTIVE one.
/// </summary>
internal static class EvaluationProfileSelection
{
    /// <summary>Approved profiles (ACTIVE, or INACTIVE once superseded) in effect for the whole period.</summary>
    public static IQueryable<EvaluationProfile> UsableFor(this IQueryable<EvaluationProfile> profiles, EvaluationPeriod period) =>
        profiles.Where(p => (p.Status == EvaluationProfileStatus.Active || p.Status == EvaluationProfileStatus.Inactive)
            && p.ApprovedAt != null
            && p.EffectiveFrom <= period.StartDate
            && (p.EffectiveTo == null || p.EffectiveTo >= period.EndDate));

    /// <summary>The rule of <see cref="UsableFor"/> on a loaded profile.</summary>
    public static bool IsUsable(EvaluationProfile profile, EvaluationPeriod period) =>
        profile.Status is EvaluationProfileStatus.Active or EvaluationProfileStatus.Inactive
        && profile.ApprovedAt is not null
        && profile.EffectiveFrom <= period.StartDate
        && (profile.EffectiveTo is null || profile.EffectiveTo >= period.EndDate);

    /// <summary>The latest version among the usable profiles of each position.</summary>
    public static Dictionary<Guid, EvaluationProfile> LatestByPosition(this IEnumerable<EvaluationProfile> profiles) =>
        profiles.GroupBy(p => p.JobPositionId).ToDictionary(
            g => g.Key,
            g => g.OrderByDescending(p => p.EffectiveFrom).ThenByDescending(p => p.Version).ThenBy(p => p.Id).First());
}
