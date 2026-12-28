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
        if (version.Status != TargetPlanVersionStatuses.Draft)
        {
            throw new ConflictException("Chỉ sửa được phiên bản nháp.", ErrorCodes.TargetInvalidState);
        }

        var plan = await LoadPlanAsync(version.BranchId, version.Year, false, cancellationToken);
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

            TargetValueRules.EnsureValid(kpi, cell.Value);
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

            var grid = new OwnerGrid(version.Lines.Where(l => l.KpiDefinitionId == kpi.Id && l.DepartmentId == cell.DepartmentId).ToList(), periods);
            var period = periods.FirstOrDefault(p => p.Type == cell.PeriodType?.Trim().ToUpperInvariant() && p.Index == cell.Index)
                ?? throw new ValidationException("Kỳ không hợp lệ: YEAR 1, QUARTER 1-4 hoặc MONTH 1-12.");
            if (grid.Line(period) is null)
            {
                throw new NotFoundException($"Phòng hoặc kỳ này không có chỉ tiêu KPI {kpi.Code}.");
            }

            if (!period.Open)
            {
                throw new ConflictException($"Kỳ {period.Period.Code} đã khoá hoặc đã kết thúc.", ErrorCodes.PeriodLocked);
            }

            if (additive)
            {
                if (kpi.AggregationType == KpiAggregationType.Balance)
                {
                    grid.SetBalance(period, cell.Value);
                }
                else
                {
                    grid.SetSum(period, cell.Value, kpi.Unit);
                }

                if (split)
                {
                    SumBranch(version, kpi.Id);
                }
            }
            else
            {
                grid.SetFlat(period, cell.Value);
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

    /// <summary>The branch lines of a KPI split by department are the department totals, period by period.</summary>
    private static void SumBranch(TargetPlanVersion version, Guid kpiId)
    {
        var lines = version.Lines.Where(l => l.KpiDefinitionId == kpiId).ToList();
        foreach (var branch in lines.Where(l => l.DepartmentId is null))
        {
            branch.TargetValue = lines
                .Where(l => l.DepartmentId is not null && l.EvaluationPeriodId == branch.EvaluationPeriodId)
                .Sum(l => l.TargetValue);
        }
    }

    /// <summary>
    /// The year, quarter and month lines of one KPI for the branch or one department. A SUM total always equals its
    /// closed parts plus the open ones: editing a year or quarter spreads the open part over its open leaves (months,
    /// or the quarter when it has no months) by their current values, then the quarters and year are summed again.
    /// </summary>
    private sealed class OwnerGrid(List<TargetPlanVersionLine> lines, List<PeriodInfo> periods)
    {
        public TargetPlanVersionLine? Line(PeriodInfo period) => lines.FirstOrDefault(l => l.EvaluationPeriodId == period.Period.Id);

        private IEnumerable<PeriodInfo> Quarters => periods.Where(p => p.Type == "QUARTER");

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
