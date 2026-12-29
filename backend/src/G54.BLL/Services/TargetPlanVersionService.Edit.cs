using G54.BLL.Common;
using G54.BLL.Common.Constants;
using G54.BLL.Common.Exceptions;
using G54.BLL.Dtos.TargetAllocation;
using G54.DAL.Entities;
using Microsoft.EntityFrameworkCore;

namespace G54.BLL.Services;

/// <summary>Editing a DRAFT version, its impact and applying it.</summary>
public sealed partial class TargetPlanVersionService
{
    // ---------------------------------------------------------------- edit

    public async Task<TargetPlanVersionDetailDto> SaveCellsAsync(
        Guid versionId, SaveTargetPlanVersionCellsRequest request, Guid userId, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        var version = await LoadVersionAsync(versionId, userId, true, cancellationToken);
        EnsureDraft(version);
        var plan = await LoadPlanAsync(version, false, cancellationToken);
        var periods = await LoadPeriodsAsync(plan.YearPeriod, cancellationToken);
        var kpis = await uow.KpiDefinitions.Query(false)
            .AsNoTracking()
            .Where(k => request.Cells.Select(c => c.KpiId).Contains(k.Id))
            .ToDictionaryAsync(k => k.Id, cancellationToken);

        foreach (var cell in request.Cells)
        {
            if (!kpis.TryGetValue(cell.KpiId, out var kpi) || version.Lines.All(l => l.KpiDefinitionId != cell.KpiId))
            {
                throw new NotFoundException($"KPI {cell.KpiId} không có trong phiên bản.");
            }

            if (cell.Value is { } number)
            {
                TargetValueRules.EnsureValid(kpi, number);
            }

            if (IsFixed(kpi, plan))
            {
                throw new ValidationException($"KPI {kpi.Code} có chỉ tiêu 0 cả năm: không điều chỉnh trong năm.");
            }

            var additive = kpi.AggregationType.IsSplit();
            var split = version.Lines.Any(l => l.KpiDefinitionId == kpi.Id && l.DepartmentId is not null);
            if (additive && split && cell.DepartmentId is null)
            {
                throw new ValidationException("KPI đã chia phòng: số chi nhánh là tổng các phòng, không sửa trực tiếp.");
            }

            var grid = new OwnerGrid(version.Lines, kpi.Id, cell.DepartmentId, periods);
            var period = periods.FirstOrDefault(p => p.Type == cell.PeriodType?.Trim().ToUpperInvariant() && p.Index == cell.Index)
                ?? throw new ValidationException("Kỳ không hợp lệ: YEAR 1, QUARTER 1-4 hoặc MONTH 1-12.");
            var starts = CanStart(version, plan, kpi, cell.DepartmentId, period);
            if (grid.Line(period) is null && !(starts && period.Open))
            {
                throw new NotFoundException($"Phòng hoặc kỳ này không có chỉ tiêu KPI {kpi.Code}.");
            }

            if (!period.Open)
            {
                throw new ConflictException($"Kỳ {period.Period.Code} đã khoá hoặc đã kết thúc.", ErrorCodes.PeriodLocked);
            }

            if (cell.Value is not { } value)
            {
                if (!starts || period.Type == "MONTH")
                {
                    throw new ValidationException($"KPI {kpi.Code} {period.Period.Code}: cần một số.");
                }

                Drop(version, grid.LinesOf(period));
                grid.SumYear(kpi.AggregationType);
            }
            else
            {
                var given = starts ? grid.Start(period, HasMonths(version, kpi.Id, periods)) : [];
                given.ForEach(line => Give(version, line));
                if (kpi.AggregationType == KpiAggregationType.Sum)
                {
                    grid.SetSum(period, value, kpi.Unit);
                }
                else if (kpi.AggregationType == KpiAggregationType.Balance && (given.Count == 0 || period.Type == "MONTH"))
                {
                    grid.SetBalance(period, value);
                }
                else
                {
                    grid.SetFlat(period, value);
                    if (starts)
                    {
                        grid.SumYear(kpi.AggregationType);
                    }
                }
            }

            if (additive && split)
            {
                SumBranch(version, plan, kpi.Id);
            }
        }

        version.UpdatedAt = DateTimeOffset.UtcNow;
        version.UpdatedBy = userId;
        await db.SaveChangesAsync(cancellationToken);
        return await ToDetailAsync(version, plan, cancellationToken);
    }

    /// <summary>
    /// A version cannot change a total whose quarters are a tree of their own (0 all year): its employees' months would have
    /// to add up to the department's month by month.
    /// </summary>
    private static bool IsFixed(KpiDefinition kpi, PlanRows plan) =>
        kpi.AggregationType == KpiAggregationType.Sum && plan.Rows.Any(r => r.KpiDefinitionId == kpi.Id
            && r.SplitDimension != TargetSplitDimension.Period && r.EvaluationPeriodId != plan.YearPeriod.Id);

    /// <summary>
    /// A quarter without a line can be given one: of a KPI that is shared out, or of anything new to its owner. Which quarters
    /// someone new has is up to the version, so they can be emptied again.
    /// </summary>
    private static bool CanStart(TargetPlanVersion version, PlanRows plan, KpiDefinition kpi, Guid? owner, PeriodInfo period)
    {
        var isNew = plan.Find(kpi.Id, owner, plan.YearPeriod.Id) is { } year && plan.IsNew(year);
        var hasLine = version.Lines.Any(l => l.KpiDefinitionId == kpi.Id && l.DepartmentId == owner && l.EvaluationPeriodId == period.Period.Id);
        return isNew || (period.Type == "QUARTER" && kpi.AggregationType.IsSplit()
            && (!hasLine || (plan.Find(kpi.Id, owner, period.Period.Id) is { } row && plan.IsNew(row))));
    }

    /// <summary>The KPI, or for a new one the plan, is split by month.</summary>
    private static bool HasMonths(TargetPlanVersion version, Guid kpiId, List<PeriodInfo> periods)
    {
        var months = periods.Where(p => p.Type == "MONTH").Select(p => p.Period.Id).ToHashSet();
        var quarters = periods.Where(p => p.Type == "QUARTER").Select(p => p.Period.Id).ToHashSet();
        var own = version.Lines.Where(l => l.KpiDefinitionId == kpiId).ToList();
        return (own.Any(l => quarters.Contains(l.EvaluationPeriodId)) ? own : version.Lines.ToList()).Any(l => months.Contains(l.EvaluationPeriodId));
    }

    /// <summary>
    /// The branch lines of a KPI split by department are the department totals, period by period; a period no department has
    /// is none of the branch either, unless it is in effect.
    /// </summary>
    private void SumBranch(TargetPlanVersion version, PlanRows plan, Guid kpiId)
    {
        var departments = version.Lines.Where(l => l.KpiDefinitionId == kpiId && l.DepartmentId is not null).ToLookup(l => l.EvaluationPeriodId, l => l.TargetValue);
        var branch = version.Lines.Where(l => l.KpiDefinitionId == kpiId && l.DepartmentId is null).ToList();
        foreach (var periodId in departments.Select(g => g.Key).Except(branch.Select(l => l.EvaluationPeriodId)).ToList())
        {
            var line = NewLine(kpiId, null, periodId);
            Give(version, line);
            branch.Add(line);
        }

        foreach (var line in branch)
        {
            var inEffect = plan.Find(kpiId, null, line.EvaluationPeriodId) is { } row && !plan.IsNew(row);
            if (!inEffect && !departments.Contains(line.EvaluationPeriodId))
            {
                Drop(version, [line]);
                continue;
            }

            line.TargetValue = departments[line.EvaluationPeriodId].Sum();
        }
    }

    /// <summary>
    /// The year, quarter and month lines of one KPI for the branch or one department. A SUM total always equals its
    /// closed parts plus the open ones: editing a year or quarter spreads the open part over its open leaves (months,
    /// or the quarter when it has no months) by their current values, then the quarters and year are summed again.
    /// </summary>
    private sealed class OwnerGrid(IEnumerable<TargetPlanVersionLine> lines, Guid kpiId, Guid? owner, List<PeriodInfo> periods)
    {
        public TargetPlanVersionLine? Line(PeriodInfo period) =>
            lines.FirstOrDefault(l => l.KpiDefinitionId == kpiId && l.DepartmentId == owner && l.EvaluationPeriodId == period.Period.Id);

        private IEnumerable<PeriodInfo> Quarters => periods.Where(p => p.Type == "QUARTER");

        public bool HasQuarters => Quarters.Any(q => Line(q) is not null);

        /// <summary>
        /// Lines of 0 for the quarter of the period, or for every open one when a year is typed before any quarter; with their
        /// open months when the plan is split by month.
        /// </summary>
        public List<TargetPlanVersionLine> Start(PeriodInfo period, bool withMonths)
        {
            var quarters = (period.Type == "YEAR" ? HasQuarters ? [] : Quarters : Quarters.Where(q => q.Index == (period.Type == "MONTH" ? period.Quarter : period.Index)))
                .Where(q => q.Open && Line(q) is null).ToList();
            return quarters
                .SelectMany(q => periods.Where(p => p == q || (withMonths && p.Type == "MONTH" && p.Quarter == q.Index && p.Open)))
                .Select(p => NewLine(kpiId, owner, p.Period.Id))
                .ToList();
        }

        /// <summary>The line of a quarter and of its months; of a year those of all its quarters, the year itself stays.</summary>
        public List<TargetPlanVersionLine> LinesOf(PeriodInfo period) =>
            periods.Where(p => p.Type != "YEAR" && (period.Type == "YEAR" || p == period || (p.Type == "MONTH" && p.Quarter == period.Index)))
                .Select(Line).OfType<TargetPlanVersionLine>().ToList();

        /// <summary>The year from its quarters: their total, or the last one of a balance or a level.</summary>
        public void SumYear(KpiAggregationType aggregation)
        {
            var values = Quarters.OrderBy(q => q.Index).Select(Line).OfType<TargetPlanVersionLine>().Select(l => l.TargetValue).ToList();
            Line(periods.First(p => p.Type == "YEAR"))!.TargetValue = aggregation == KpiAggregationType.Sum ? values.Sum() : values.LastOrDefault();
        }

        private List<PeriodInfo> MonthsOf(int quarter) =>
            periods.Where(p => p.Type == "MONTH" && p.Quarter == quarter && Line(p) is not null).ToList();

        /// <summary>The leaves below a period: its months, or the quarter itself when it has no month lines.</summary>
        private List<PeriodInfo> Leaves(PeriodInfo period) => period.Type switch
        {
            "MONTH" => [period],
            "QUARTER" => MonthsOf(period.Index) is { Count: > 0 } months ? months : [period],
            _ => Quarters.Where(q => Line(q) is not null).SelectMany(Leaves).ToList(),
        };

        public void SetSum(PeriodInfo period, decimal value, string unit)
        {
            var leaves = Leaves(period).Where(p => Line(p) is not null).ToList();
            var open = leaves.Where(p => p.Open).ToList();
            var closed = leaves.Except(open).Sum(p => Line(p)!.TargetValue);
            if (open.Count == 0)
            {
                throw new ConflictException($"Kỳ {period.Period.Code} không còn kỳ con nào mở để sửa.", ErrorCodes.PeriodLocked);
            }

            if (value < closed)
            {
                throw new ValidationException($"Số mới phải >= {closed:0.####}, phần của các kỳ đã khoá hoặc đã qua.");
            }

            var current = open.Select(p => Math.Max(Line(p)!.TargetValue, 0m)).ToList();
            var weights = current.Sum() > 0 ? current : open.Select(_ => 1m).ToList();
            var total = value - closed;
            var unitStep = SuggestionMath.StepFor(unit);
            var step = total >= unitStep * open.Count ? unitStep : total == Math.Floor(total) ? 1m : 0m;
            var parts = SuggestionMath.DistributeByShare(total, weights, step, SuggestionRoundingMode.Nearest, SuggestionRemainderMethod.LargestRemainder);
            for (var i = 0; i < open.Count; i++)
            {
                Line(open[i])!.TargetValue = parts[i];
            }

            // the quarters with months and the year are the sums of what is below them
            foreach (var quarter in Quarters.Where(q => Line(q) is not null))
            {
                var months = MonthsOf(quarter.Index);
                if (months.Count > 0)
                {
                    Line(quarter)!.TargetValue = months.Sum(m => Line(m)!.TargetValue);
                }
            }

            if (periods.FirstOrDefault(p => p.Type == "YEAR") is { } year && Line(year) is { } yearLine)
            {
                yearLine.TargetValue = Quarters.Where(q => Line(q) is not null).Sum(q => Line(q)!.TargetValue);
            }
        }

        /// <summary>
        /// A balance: the year is its last quarter and a quarter its last month, whichever of them is typed. A quarter that
        /// moves takes its open months along; the other quarters stay.
        /// </summary>
        public void SetBalance(PeriodInfo period, decimal value)
        {
            var number = period.Type switch { "YEAR" => 4, "QUARTER" => period.Index, _ => period.Quarter };
            var quarter = periods.First(p => p.Type == "QUARTER" && p.Index == number);
            var months = MonthsOf(number).OrderBy(p => p.Index).ToList();
            if (period.Type == "MONTH" && period != months[^1])
            {
                Line(period)!.TargetValue = value;
                return;
            }

            if (!quarter.Open)
            {
                throw new ConflictException($"Kỳ {quarter.Period.Code} đã khoá hoặc đã kết thúc.", ErrorCodes.PeriodLocked);
            }

            if (Line(quarter) is { } line)
            {
                var change = value - line.TargetValue;
                foreach (var month in months.Where(m => m.Open && (period.Type != "MONTH" || m == period)))
                {
                    var monthLine = Line(month)!;
                    monthLine.TargetValue = month == months[^1]
                        ? value
                        : Math.Max(monthLine.TargetValue + KpiSplit.PartOf(change, (month.Index - 1) % 3), 0m);
                }

                line.TargetValue = value;
            }

            if (number == 4 && periods.FirstOrDefault(p => p.Type == "YEAR") is { } year && Line(year) is { } yearLine)
            {
                yearLine.TargetValue = value;
            }
        }

        /// <summary>An average / ratio KPI: the value is set on the period and its open sub-periods.</summary>
        public void SetFlat(PeriodInfo period, decimal value)
        {
            Line(period)!.TargetValue = value;
            var below = period.Type switch
            {
                "YEAR" => periods.Where(p => p.Type != "YEAR"),
                "QUARTER" => periods.Where(p => p.Type == "MONTH" && p.Quarter == period.Index),
                _ => [],
            };
            foreach (var p in below.Where(p => p.Open && Line(p) is not null))
            {
                Line(p)!.TargetValue = value;
            }
        }
    }
}
