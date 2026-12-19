namespace G54.BLL.Services;

/// <summary>Rounding direction for one suggested cell before the remainder pass closes the exact sum (D1/D8).</summary>
internal enum SuggestionRoundingMode
{
    Nearest,
    Up,
    Down,
}

/// <summary>How the rounding remainder is closed back onto the total (D1).</summary>
internal enum SuggestionRemainderMethod
{
    LargestRemainder,
    Buffer,
}

/// <summary>
/// Pure math for the suggestion engine: rounding to a step and closing the rounding remainder so a set of cells
/// always sums to exactly the parent total. No I/O, no DI — kept separate so it can be unit-tested directly
/// (docs/plans/TARGET_ALLOCATION_V3_DECISIONS.md, D1/D8). The no-history fallback weights are chosen by the caller.
/// </summary>
internal static class SuggestionMath
{
    /// <summary>No-history quarter shape for every tier: a progressive split Q1:Q2:Q3:Q4 = 1:2:3:4 (10/20/30/40%).</summary>
    public static readonly decimal[] ProgressiveQuarterWeights = [1m, 2m, 3m, 4m];

    /// <summary>The parent's own quarter shape when it has one, otherwise the progressive 1:2:3:4 shape.</summary>
    public static IReadOnlyList<decimal> QuarterShapeOrProgressive(IReadOnlyList<decimal> parentQuarters) =>
        parentQuarters.Any(v => v > 0) ? parentQuarters : ProgressiveQuarterWeights;

    /// <summary>Rounds <paramref name="value"/> to the nearest multiple of <paramref name="step"/> in the given direction. A non-positive step disables rounding (returns the value unchanged).</summary>
    public static decimal RoundToStep(decimal value, decimal step, SuggestionRoundingMode mode)
    {
        if (step <= 0)
        {
            return value;
        }

        var units = value / step;
        var roundedUnits = mode switch
        {
            SuggestionRoundingMode.Up => Math.Ceiling(units),
            SuggestionRoundingMode.Down => Math.Floor(units),
            _ => Math.Round(units, MidpointRounding.AwayFromZero),
        };

        return roundedUnits * step;
    }

    /// <summary>
    /// Splits <paramref name="total"/> across cells proportional to <paramref name="weights"/> (the basis shares,
    /// or the no-history fallback weights), rounds each cell to <paramref name="step"/>, and closes the rounding
    /// remainder by <paramref name="remainderMethod"/> so the returned amounts always sum to exactly
    /// <paramref name="total"/>. <paramref name="weights"/> must have a positive sum; the caller supplies the
    /// fallback weights when there is no history.
    /// </summary>
    public static IReadOnlyList<decimal> DistributeByShare(
        decimal total,
        IReadOnlyList<decimal> weights,
        decimal step,
        SuggestionRoundingMode mode,
        SuggestionRemainderMethod remainderMethod,
        int? bufferIndex = null)
    {
        if (weights.Count == 0)
        {
            return [];
        }

        var weightSum = weights.Sum();
        if (weightSum <= 0)
        {
            throw new ArgumentException("Weights must have a positive sum; an equal split is not supported here.", nameof(weights));
        }

        var ideal = weights.Select(w => total * w / weightSum).ToList();

        if (step <= 0)
        {
            // No rounding requested: the exact proportional split already sums to total up to decimal precision;
            // force the last cell to absorb any residual so the invariant (sum == total) always holds exactly.
            var exact = ideal.ToList();
            var residual = total - exact.Sum();
            if (residual != 0m)
            {
                exact[^1] += residual;
            }

            return exact;
        }

        var baseAmounts = ideal.Select(v => RoundToStep(v, step, mode)).ToList();
        var diff = total - baseAmounts.Sum();

        if (diff == 0m)
        {
            return baseAmounts;
        }

        if (remainderMethod == SuggestionRemainderMethod.Buffer)
        {
            var idx = bufferIndex is int b && b >= 0 && b < baseAmounts.Count ? b : baseAmounts.Count - 1;
            var candidate = baseAmounts[idx] + diff;
            if (candidate >= 0m)
            {
                baseAmounts[idx] = candidate;
                return baseAmounts;
            }

            // UP rounding can overshoot by more than the buffer cell holds; clamp the buffer cell at 0
            // and shed the remaining overshoot across other positive cells so no suggested target goes negative.
            baseAmounts[idx] = 0m;
            ShedOvershoot(baseAmounts, ideal, weights, step, -candidate, excludeIndex: idx);
            return baseAmounts;
        }

        // LARGEST_REMAINDER (default, D1). Distribute whole steps by largest remainder first so an off-grid total
        // only assigns its sub-step fraction to a single cell instead of dumping whole steps there.
        var wholeSteps = (long)Math.Truncate(diff / step);
        var subStepResidual = diff - wholeSteps * step;

        if (wholeSteps > 0)
        {
            var order = Enumerable.Range(0, weights.Count)
                .OrderByDescending(i => ideal[i] - baseAmounts[i])
                .ThenByDescending(i => weights[i])
                .ThenBy(i => i)
                .ToList();
            for (long k = 0; k < wholeSteps; k++)
            {
                baseAmounts[order[(int)(k % order.Count)]] += step;
            }
        }
        else if (wholeSteps < 0)
        {
            var stepsToRemove = -wholeSteps;
            var order = Enumerable.Range(0, weights.Count)
                .OrderBy(i => ideal[i] - baseAmounts[i])
                .ThenByDescending(i => weights[i])
                .ThenBy(i => i)
                .ToList();
            while (stepsToRemove > 0)
            {
                var removedAny = false;
                foreach (var i in order)
                {
                    if (baseAmounts[i] < step)
                    {
                        continue;
                    }

                    baseAmounts[i] -= step;
                    stepsToRemove--;
                    removedAny = true;
                    if (stepsToRemove == 0)
                    {
                        break;
                    }
                }

                if (!removedAny)
                {
                    subStepResidual -= stepsToRemove * step;
                    break;
                }
            }
        }

        if (subStepResidual > 0m)
        {
            var fallbackIndex = Enumerable.Range(0, weights.Count)
                .OrderByDescending(i => weights[i])
                .ThenBy(i => i)
                .First();
            baseAmounts[fallbackIndex] += subStepResidual;
        }
        else if (subStepResidual < 0m)
        {
            ShedOvershoot(baseAmounts, ideal, weights, step, -subStepResidual, excludeIndex: null);
        }

        return baseAmounts;
    }

    private static void ShedOvershoot(
        List<decimal> baseAmounts,
        List<decimal> ideal,
        IReadOnlyList<decimal> weights,
        decimal step,
        decimal overshoot,
        int? excludeIndex)
    {
        if (overshoot <= 0m)
        {
            return;
        }

        var candidates = Enumerable.Range(0, baseAmounts.Count)
            .Where(i => i != excludeIndex && baseAmounts[i] > 0m)
            .OrderBy(i => ideal[i] - baseAmounts[i])
            .ThenByDescending(i => baseAmounts[i])
            .ThenByDescending(i => weights[i])
            .ThenBy(i => i)
            .ToList();

        if (step > 0m && overshoot >= step)
        {
            while (overshoot >= step)
            {
                var tookStep = false;
                foreach (var i in candidates)
                {
                    if (baseAmounts[i] < step)
                    {
                        continue;
                    }

                    baseAmounts[i] -= step;
                    overshoot -= step;
                    tookStep = true;
                    if (overshoot < step)
                    {
                        break;
                    }
                }

                if (!tookStep)
                {
                    break;
                }
            }
        }

        foreach (var i in candidates)
        {
            if (overshoot <= 0m)
            {
                break;
            }

            if (baseAmounts[i] <= 0m)
            {
                continue;
            }

            var take = Math.Min(baseAmounts[i], overshoot);
            baseAmounts[i] -= take;
            overshoot -= take;
        }
    }

    /// <summary>
    /// Splits every row's year amount into 4 quarters so each row sums to its year AND each quarter column sums to
    /// the parent's quarter (<paramref name="columnTotals"/>), whenever the rows add up to the parent year. A row in
    /// <paramref name="fixedRows"/> keeps its own quarters untouched. Each free row starts from the parent's quarter
    /// shape, then amounts move between quarters inside a row until every column is exact. When the rows do not add
    /// up to the parent (or the parent has no quarters yet) each row just follows the parent's shape.
    /// </summary>
    public static decimal[][] SplitIntoQuarters(
        IReadOnlyList<decimal> rowTotals,
        IReadOnlyList<decimal[]?> fixedRows,
        IReadOnlyList<decimal> columnTotals,
        decimal step,
        SuggestionRoundingMode mode)
    {
        var shape = QuarterShapeOrProgressive(columnTotals);
        var rows = new decimal[rowTotals.Count][];
        var free = new List<int>();
        var remainingColumns = columnTotals.ToArray();
        for (var i = 0; i < rowTotals.Count; i++)
        {
            if (fixedRows[i] is { } fixedQuarters)
            {
                rows[i] = fixedQuarters;
                for (var q = 0; q < 4; q++)
                {
                    remainingColumns[q] -= fixedQuarters[q];
                }

                continue;
            }

            rows[i] = rowTotals[i] > 0
                ? DistributeByShare(rowTotals[i], shape, step, mode, SuggestionRemainderMethod.LargestRemainder).ToArray()
                : [0m, 0m, 0m, 0m];
            free.Add(i);
        }

        var freeTotal = free.Sum(i => rowTotals[i]);
        if (!columnTotals.Any(v => v > 0) || remainingColumns.Any(v => v < 0) || remainingColumns.Sum() != freeTotal)
        {
            return rows;
        }

        // Repair: move amounts between quarters inside free rows until each column hits its target.
        // Moves rotate across the largest donors in step increments so no single row gets drained dry
        // and the rounding grid is preserved whenever the column gaps are multiples of step.
        for (var guard = 0; guard < 10_000; guard++)
        {
            var gap = new decimal[4];
            for (var q = 0; q < 4; q++)
            {
                gap[q] = remainingColumns[q] - free.Sum(i => rows[i][q]);
            }

            var over = Array.FindIndex(gap, g => g < 0);
            var under = Array.FindIndex(gap, g => g > 0);
            if (over < 0 || under < 0)
            {
                break;
            }

            var donor = free.OrderByDescending(i => rows[i][over]).ThenBy(i => i).First();
            var maxTransfer = Math.Min(Math.Min(-gap[over], gap[under]), rows[donor][over]);
            if (maxTransfer <= 0)
            {
                break;
            }

            decimal move;
            if (step > 0 && maxTransfer >= step)
            {
                var stepsAvailable = Math.Truncate(maxTransfer / step);
                var stepsPerMove = stepsAvailable > 1_000m
                    ? Math.Max(1m, Math.Truncate(stepsAvailable / Math.Max(1, free.Count)))
                    : 1m;
                move = stepsPerMove * step;
            }
            else
            {
                move = maxTransfer;
            }

            rows[donor][over] -= move;
            rows[donor][under] += move;
        }

        return rows;
    }

    private const decimal DefaultMoneyStep = 10_000_000m;
    private const decimal DefaultCountStep = 1m;

    /// <summary>
    /// The rounding step in the KPI's own unit: 10 triệu for money (a KPI measured in "tỷ" or "triệu" stores its
    /// values in billions or millions, so the step is scaled down to match), 1 for counts.
    /// </summary>
    public static decimal StepFor(string unit)
    {
        if (!IsMoneyUnit(unit))
        {
            return DefaultCountStep;
        }

        var vndPerUnit = unit.Contains("tỷ", StringComparison.OrdinalIgnoreCase) ? 1_000_000_000m
            : unit.Contains("triệu", StringComparison.OrdinalIgnoreCase) ? 1_000_000m
            : 1m;
        return DefaultMoneyStep / vndPerUnit;
    }

    private static bool IsMoneyUnit(string unit) =>
        unit.Contains("VND", StringComparison.OrdinalIgnoreCase)
        || unit.Contains("đồng", StringComparison.OrdinalIgnoreCase)
        || unit.Contains("triệu", StringComparison.OrdinalIgnoreCase)
        || unit.Contains("tỷ", StringComparison.OrdinalIgnoreCase);
}
