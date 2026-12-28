using G54.BLL.Common;
using G54.DAL.Entities;

namespace G54.BLL.Services;

/// <summary>
/// A node of an evaluation profile's weight tree: a group (a name and children) or a KPI leaf
/// (<see cref="EvaluationProfileItem.KpiDefinitionId"/>). The weight of a node is relative to its siblings.
/// </summary>
/// <param name="PeriodEnd">Last day of the scored period; null for the catalog as it is now.</param>
public sealed record ProfileNode(EvaluationProfileItem Item, IReadOnlyList<ProfileNode> Children, DateOnly? PeriodEnd = null)
{
    public bool IsLeaf => Item.KpiDefinitionId.HasValue;

    /// <summary>
    /// The KPI of a leaf; null for a group. A leaf whose definition was not loaded is a caller error (a missing
    /// <c>Include</c>) and throws, so such a KPI is never silently treated as inactive.
    /// </summary>
    public KpiDefinition? Kpi => Item.KpiDefinitionId.HasValue
        ? Item.KpiDefinition ?? throw new InvalidOperationException(
            $"The KPI definition of evaluation profile item {Item.Id} was not loaded; include EvaluationProfileItems.KpiDefinition.")
        : null;

    /// <summary>Whether this is a KPI leaf that takes part in the period: active, or withdrawn only after it (<see cref="KpiWithdrawal"/>).</summary>
    public bool Counts => Kpi is { } kpi
        && (PeriodEnd is DateOnly end ? KpiWithdrawal.CountsIn(kpi, end) : kpi.Status == KpiStatus.Active);
}

/// <summary>Builds and scores the weight tree of an evaluation profile from its flat items.</summary>
public static class EvaluationProfileTree
{
    /// <summary>The root nodes in display order. Items must be loaded flat; parents are linked by id.</summary>
    /// <param name="items">Every item of the profile.</param>
    /// <param name="periodEnd">Last day of the period being scored, so a KPI withdrawn later still counts; null for the catalog now.</param>
    public static IReadOnlyList<ProfileNode> Build(IEnumerable<EvaluationProfileItem> items, DateOnly? periodEnd = null)
    {
        var all = items.ToList();
        var childrenOf = all
            .Where(i => i.ParentItemId.HasValue)
            .ToLookup(i => i.ParentItemId!.Value);

        return all
            .Where(i => !i.ParentItemId.HasValue)
            .OrderBy(i => i.DisplayOrder)
            .Select(i => BuildNode(i, childrenOf, periodEnd))
            .ToList();
    }

    /// <summary>
    /// Name of a root node: a group's own name. The database allows a KPI leaf at the root but the API rejects it, so
    /// the fallback to the KPI name only serves data that was not written through the API (for example a manual edit).
    /// </summary>
    public static string NodeName(ProfileNode node) =>
        node.Item.Name ?? node.Item.KpiDefinition?.Name ?? string.Empty;

    /// <summary>
    /// Code of the catalog KPI group the node's first KPI belongs to, empty when none was loaded. Group nodes carry no
    /// code of their own; this keeps the Business / Service / Operations classification of the evaluation form working.
    /// </summary>
    public static string CatalogGroupCode(ProfileNode node) =>
        Leaves(node).Select(leaf => leaf.Kpi?.KpiGroup?.Code).FirstOrDefault(code => code is not null) ?? string.Empty;

    /// <summary>The KPI leaves beneath a node (the node itself when it is a leaf), in display order.</summary>
    public static IEnumerable<ProfileNode> Leaves(ProfileNode node) =>
        node.IsLeaf ? [node] : node.Children.SelectMany(Leaves);

    /// <summary>
    /// Share of the root <paramref name="root"/> each active KPI leaf carries, in percent. It is the share
    /// <see cref="ScoreNode"/> gives the leaf: at every level the weight is normalised over the siblings that still own
    /// an active leaf, so a KPI that is not active leaves the shares of the others in proportion and the active leaves of
    /// a root add up to 100. Computed from the configured weights only, whether or not a leaf has a score. A leaf that is
    /// not active, or whose siblings all weigh nothing, has no entry.
    /// </summary>
    /// <param name="root">The root group.</param>
    /// <param name="excluded">Active KPIs that leave their share to their siblings (valid N/A); null leaves none out.</param>
    public static IReadOnlyDictionary<Guid, decimal> LeafShares(ProfileNode root, IReadOnlySet<Guid>? excluded = null)
    {
        var shares = new Dictionary<Guid, decimal>();
        Collect(root, 100m);
        return shares;

        void Collect(ProfileNode node, decimal share)
        {
            if (node.IsLeaf)
            {
                if (Counts(node))
                {
                    shares[node.Item.KpiDefinitionId!.Value] = share;
                }

                return;
            }

            var active = node.Children.Where(child => Leaves(child).Any(Counts)).ToList();
            var totalWeight = active.Sum(child => child.Item.WeightPercent);
            if (totalWeight <= 0m)
            {
                return;
            }

            foreach (var child in active)
            {
                Collect(child, share * child.Item.WeightPercent / totalWeight);
            }
        }

        bool Counts(ProfileNode leaf) =>
            leaf.Counts && excluded?.Contains(leaf.Item.KpiDefinitionId!.Value) != true;
    }

    /// <summary>
    /// Weight of every active KPI in the whole profile, in percent: the root's weight times the share inside that root
    /// (<see cref="LeafShares"/>).
    /// </summary>
    public static Dictionary<Guid, decimal> ProfileWeights(
        IEnumerable<EvaluationProfileItem> items, DateOnly periodEnd, IReadOnlySet<Guid>? excluded = null)
    {
        var weights = new Dictionary<Guid, decimal>();
        foreach (var root in Build(items, periodEnd))
        {
            foreach (var (kpiId, share) in LeafShares(root, excluded))
            {
                weights.TryAdd(kpiId, root.Item.WeightPercent * share / 100m);
            }
        }

        return weights;
    }

    /// <summary>The leaves whose KPI takes part in the period.</summary>
    public static IEnumerable<ProfileNode> ActiveLeaves(ProfileNode node) =>
        Leaves(node).Where(leaf => leaf.Counts);

    /// <summary>
    /// Whether a root group is scored by the reviewer instead of by KPIs: it owns no active KPI leaf (it has no KPI at
    /// all, or every KPI under it is not active).
    /// </summary>
    public static bool IsQualitative(ProfileNode root) => !ActiveLeaves(root).Any();

    /// <summary>
    /// Mean of the scored parts weighted by their weight, normalised over the parts that have a score, so a part
    /// without a score leaves the others' share unchanged in proportion. Null when no part has a score.
    /// </summary>
    public static decimal? WeightedMean(IEnumerable<(decimal Weight, decimal? Score)> parts)
    {
        var scored = parts.Where(p => p.Score.HasValue).ToList();
        var totalWeight = scored.Sum(p => p.Weight);

        return totalWeight <= 0m
            ? null
            : scored.Sum(p => p.Score!.Value * p.Weight) / totalWeight;
    }

    /// <summary>
    /// What a KPI leaf contributes to its group when a screen rebuilds a group from the stored KPI rows, which do not say
    /// why a KPI has no row: an active KPI without one counts as 0, an inactive KPI leaves its share to the others. The
    /// official score comes from <see cref="PerformanceScoreCalculator"/>, which knows the reason and never uses this.
    /// </summary>
    public static decimal? ScoredLeaf(ProfileNode leaf, decimal? kpiScore) =>
        leaf.Counts ? kpiScore ?? 0m : null;

    /// <summary>
    /// Score of a node: a leaf takes <paramref name="leafScore"/> through <see cref="ScoredLeaf"/>, a group the weighted
    /// mean of its children. Only a group without any active KPI has no score.
    /// </summary>
    public static decimal? ScoreNode(ProfileNode node, Func<ProfileNode, decimal?> leafScore) =>
        node.IsLeaf
            ? ScoredLeaf(node, leafScore(node))
            : WeightedMean(node.Children.Select(child => (child.Item.WeightPercent, ScoreNode(child, leafScore))));

    private static ProfileNode BuildNode(EvaluationProfileItem item, ILookup<Guid, EvaluationProfileItem> childrenOf, DateOnly? periodEnd) =>
        new(
            item,
            childrenOf[item.Id]
                .OrderBy(child => child.DisplayOrder)
                .Select(child => BuildNode(child, childrenOf, periodEnd))
                .ToList(),
            periodEnd);
}
