using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using G54.BLL.Common;
using G54.BLL.Common.Constants;
using G54.BLL.Common.Exceptions;
using G54.BLL.Common.Extensions;
using G54.BLL.Dtos.Dashboard;
using G54.DAL;
using G54.DAL.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace G54.BLL.Services;

public sealed partial class MyDashboardService(
    AppDbContext db,
    IWorkingDayCalendar workingCalendar,
    IPerformanceScoreFormula formula,
    TimeProvider time,
    IOptions<SystemParametersOptions> parameters) : IMyDashboardService
{
    private const string ActionUrl = "/my-targets";

    public async Task<MyProgressCardDto> GetMyProgressCardAsync(
        Guid accountId,
        MyProgressCardQueryDto query,
        CancellationToken cancellationToken = default)
    {
        var caller = await ResolveCallerAsync(accountId, cancellationToken);
        var period = await ResolvePeriodAsync(query, cancellationToken);

        var today = time.GetBusinessToday();
        var workingDays = await workingCalendar.GetWorkingDaysAsync(null, period.StartDate, period.EndDate, cancellationToken);
        var totalWorkingDays = workingDays.Count;
        var elapsedWorkingDays = workingDays.Count(d => d < today);

        decimal? expectedRateToday = totalWorkingDays > 0
            ? Math.Round((decimal)elapsedWorkingDays / totalWorkingDays * 100m, 0, MidpointRounding.AwayFromZero)
            : 0m;

        var role = caller.JobPositionCode switch
        {
            JobPositionCodes.Sales or JobPositionCodes.SalesManager or JobPositionCodes.PgdDirector => "SALES",
            _ => "OTHER"
        };

        var currentRate = await CalculateRateForPeriodAsync(caller, period, cancellationToken);

        var previousPeriod = await ResolvePreviousPeriodAsync(period, cancellationToken);
        PeriodComparisonDto? comparison = null;
        if (previousPeriod is not null)
        {
            var previousRate = await CalculateRateForPeriodAsync(caller, previousPeriod, cancellationToken);
            comparison = currentRate.HasValue && previousRate.HasValue
                ? BuildComparison(period, previousPeriod, currentRate.Value, previousRate.Value, role)
                : null;
        }

        var isSales = role == "SALES";
        var isQuarter = period.PeriodType == PeriodType.Quarter;

        var cardTitle = isQuarter
            ? (isSales ? $"Doanh số {period.Name}" : $"Hiệu suất {period.Name}")
            : (isSales ? $"Doanh số tháng {period.StartDate.Month}" : $"Hiệu suất tháng {period.StartDate.Month}");

        var (pacingStatus, pacingStatusLabel) = ResolvePacing(currentRate, expectedRateToday);

        string? policyNote = isSales ? "KPI Sales không trần" : null;
        string? expectedRateTodayText = isSales && currentRate >= 100m
            ? null
            : $"Kỳ vọng hôm nay {expectedRateToday:0}%";

        var periodDto = new DashboardPeriodInfoDto(
            period.Id,
            period.Code,
            period.Name,
            period.PeriodType.ToString().ToUpperInvariant(),
            period.StartDate,
            period.EndDate);

        var workingDaysDto = new ProgressWorkingDaysDto(totalWorkingDays, elapsedWorkingDays);

        return new MyProgressCardDto(
            Role: role,
            CardTitle: cardTitle,
            Period: periodDto,
            CurrentRate: currentRate.HasValue ? Math.Round(currentRate.Value, 0, MidpointRounding.AwayFromZero) : null,
            PacingStatus: pacingStatus,
            PacingStatusLabel: pacingStatusLabel,
            ExpectedRateToday: expectedRateToday,
            ExpectedRateTodayText: expectedRateTodayText,
            PolicyNote: policyNote,
            PreviousPeriodComparison: comparison,
            WorkingDays: workingDaysDto,
            ActionUrl: ActionUrl);
    }

    private async Task<CallerInfo> ResolveCallerAsync(Guid accountId, CancellationToken cancellationToken)
    {
        var account = await db.Accounts.AsNoTracking()
            .Where(a => a.Id == accountId && !a.IsLocked && a.Employee.Status == EmployeeStatus.Active)
            .Select(a => new CallerInfo(
                a.EmployeeId,
                a.Employee.FullName,
                a.Employee.DepartmentId,
                a.Employee.JobPositionId,
                a.Employee.JobPosition.Code))
            .SingleOrDefaultAsync(cancellationToken);

        if (account is null)
        {
            throw new ForbiddenException("Tài khoản chưa gắn với nhân viên hoặc đã bị khóa.");
        }

        return account;
    }

    private async Task<EvaluationPeriod> ResolvePeriodAsync(MyProgressCardQueryDto query, CancellationToken cancellationToken)
    {
        if (query.PeriodId.HasValue)
        {
            var period = await db.EvaluationPeriods.AsNoTracking()
                .SingleOrDefaultAsync(p => p.Id == query.PeriodId.Value, cancellationToken)
                ?? throw new NotFoundException("Kỳ đánh giá", query.PeriodId.Value);

            if (period.PeriodType is not (PeriodType.Month or PeriodType.Quarter))
            {
                throw new ValidationException("Thẻ tiến độ cá nhân chỉ hỗ trợ kỳ Tháng (MONTH) hoặc Quý (QUARTER).");
            }

            return period;
        }

        var isQuarter = string.Equals(query.PeriodType, "QUARTER", StringComparison.OrdinalIgnoreCase);
        var targetType = isQuarter ? PeriodType.Quarter : PeriodType.Month;
        var today = time.GetBusinessToday();

        var current = await db.EvaluationPeriods.AsNoTracking()
            .Where(p => p.PeriodType == targetType && p.StartDate <= today && p.EndDate >= today)
            .OrderByDescending(p => p.StartDate)
            .FirstOrDefaultAsync(cancellationToken);

        if (current is not null)
        {
            return current;
        }

        // Fallback to latest existing period of the requested type
        var fallback = await db.EvaluationPeriods.AsNoTracking()
            .Where(p => p.PeriodType == targetType)
            .OrderByDescending(p => p.EndDate)
            .FirstOrDefaultAsync(cancellationToken);

        return fallback ?? throw new NotFoundException("Không tìm thấy kỳ đánh giá phù hợp.");
    }

    private async Task<EvaluationPeriod?> ResolvePreviousPeriodAsync(EvaluationPeriod current, CancellationToken cancellationToken)
    {
        return await db.EvaluationPeriods.AsNoTracking()
            .Where(p => p.PeriodType == current.PeriodType && p.EndDate < current.StartDate)
            .OrderByDescending(p => p.EndDate)
            .FirstOrDefaultAsync(cancellationToken);
    }

    /// <summary>The mean achievement of the assigned KPIs; null when the actual of one of them cannot be determined (P5X-03).</summary>
    private async Task<decimal?> CalculateRateForPeriodAsync(
        CallerInfo caller,
        EvaluationPeriod period,
        CancellationToken cancellationToken)
    {
        // 1. Fetch active targets for this employee in this period
        var targets = EmployeeTargetRows.Together(await db.TargetAssignments.AsNoTracking()
            .Where(t => t.EmployeeId == caller.EmployeeId
                && t.EvaluationPeriodId == period.Id
                && t.Status == TargetAssignmentStatus.Active)
            .Include(t => t.KpiDefinition)
            .ToListAsync(cancellationToken));

        // If monthly period and no direct targets found, check if parent quarter has targets to prorate
        if (targets.Count == 0 && period.PeriodType == PeriodType.Month && period.ParentPeriodId.HasValue)
        {
            var quarterTargets = EmployeeTargetRows.Together(await db.TargetAssignments.AsNoTracking()
                .Where(t => t.EmployeeId == caller.EmployeeId
                    && t.EvaluationPeriodId == period.ParentPeriodId.Value
                    && t.Status == TargetAssignmentStatus.Active)
                .Include(t => t.KpiDefinition)
                .ToListAsync(cancellationToken));

            if (quarterTargets.Count > 0)
            {
                var quarterPeriod = await db.EvaluationPeriods.AsNoTracking()
                    .FirstOrDefaultAsync(p => p.Id == period.ParentPeriodId.Value, cancellationToken);

                if (quarterPeriod != null)
                {
                    var quarterDays = await workingCalendar.GetWorkingDaysAsync(null, quarterPeriod.StartDate, quarterPeriod.EndDate, cancellationToken);
                    var monthDays = await workingCalendar.GetWorkingDaysAsync(null, period.StartDate, period.EndDate, cancellationToken);

                    if (quarterDays.Count > 0)
                    {
                        var ratio = (decimal)monthDays.Count / quarterDays.Count;
                        targets = quarterTargets.Select(qt => new TargetAssignment
                        {
                            Id = qt.Id,
                            EmployeeId = qt.EmployeeId,
                            KpiDefinitionId = qt.KpiDefinitionId,
                            KpiDefinition = qt.KpiDefinition,
                            EvaluationPeriodId = period.Id,
                            TargetValue = Math.Round(qt.TargetValue * ratio, 4, MidpointRounding.AwayFromZero),
                            Status = qt.Status
                        }).ToList();
                    }
                }
            }
        }

        if (targets.Count == 0)
        {
            return 0m;
        }

        // 2. Fetch actual progress within period dates
        var actualProgresses = await ServiceRatingKpi.LedgerRows(db.ActualProgresses, db.ServiceRatings).AsNoTracking()
            .Where(ap => ap.Status == ActualProgressStatus.Valid
                && ap.TargetAssignment.EmployeeId == caller.EmployeeId
                && ap.ProgressDate >= period.StartDate
                && ap.ProgressDate <= period.EndDate)
            .Select(ap => new
            {
                ap.Id,
                ap.TargetAssignment.KpiDefinitionId,
                ap.Value,
                ap.Denominator
            })
            .ToListAsync(cancellationToken);
        var ratedKpis = targets.Select(t => t.KpiDefinition).DistinctBy(k => k.Id).Where(ServiceRatingKpi.ReadsRatings).ToList();
        var ratingDays = ratedKpis.Count == 0 ? [] : await ServiceRatingKpi.ReadDaysAsync(db.ServiceRatings.Where(r =>
            r.EmployeeId == caller.EmployeeId && r.RatingDate >= period.StartDate && r.RatingDate <= period.EndDate), cancellationToken);
        actualProgresses.AddRange(ratingDays.SelectMany(day => ratedKpis.Select(k => new
        {
            Id = Guid.Empty,
            KpiDefinitionId = k.Id,
            Value = day.ValueOf(k),
            Denominator = (decimal?)day.Count
        })));
        // EX06B: eBank / Auto Saving count the caller's distinct customers in the period.
        var distinctKpis = targets.Where(t => KpiDistinctCustomerReader.Applies(t.KpiDefinition)).Select(t => t.KpiDefinitionId).ToHashSet();
        var distinctRows = actualProgresses.Where(a => distinctKpis.Contains(a.KpiDefinitionId))
            .Select(a => (a.KpiDefinitionId, Row: new DistinctProgressRow(a.Id, caller.EmployeeId, a.Value))).ToList();
        var cifs = await KpiDistinctCustomerReader.LoadAsync(db.WorkResultItems, distinctRows.Select(r => r.Row).ToList(), cancellationToken);

        var actualByKpi = actualProgresses.GroupBy(a => a.KpiDefinitionId)
            .ToDictionary(
                g => g.Key,
                g => new
                {
                    SumValue = g.Sum(x => x.Value),
                    SumDenominator = g.Sum(x => x.Denominator ?? 0m),
                    Rows = g.Select(x => new KpiActualRow(x.Value, x.Denominator)).ToList(),
                });

        // A department head runs the KPIs of the sales staff they lead.
        var isSales = caller.JobPositionCode is JobPositionCodes.Sales or JobPositionCodes.SalesManager or JobPositionCodes.PgdDirector;

        if (isSales)
        {
            // Sales Officer: Uncapped sales volume performance
            var validTargets = targets.Where(t => t.TargetValue > 0).ToList();
            if (validTargets.Count == 0)
            {
                return 0m;
            }

            var sumAchievement = 0m;
            foreach (var t in validTargets)
            {
                var kpi = t.KpiDefinition;
                decimal? actual = !actualByKpi.TryGetValue(t.KpiDefinitionId, out var act) ? 0m
                    : distinctKpis.Contains(t.KpiDefinitionId)
                        ? KpiDistinctCustomerReader.Count(distinctRows.Where(r => r.KpiDefinitionId == t.KpiDefinitionId).Select(r => r.Row).ToList(),
                            cifs, period.Status == PeriodStatus.Closed).Actual.Actual
                    : kpi.AggregationType is KpiAggregationType.Avg or KpiAggregationType.Ratio
                        ? KpiActualCalculator.Aggregate(kpi.AggregationType, kpi.Unit, act.Rows).Actual
                        : act.SumValue;
                if (actual is null)
                {
                    return null;
                }

                var rawPercent = (actual.Value / t.TargetValue) * 100m;
                sumAchievement += rawPercent;
            }

            return Math.Round(sumAchievement / validTargets.Count, 2, MidpointRounding.AwayFromZero);
        }

        // Standard fallback for any other role
        var scoredTargets = targets.Where(t => t.TargetValue > 0).ToList();
        if (scoredTargets.Count == 0)
        {
            return 0m;
        }

        var totalScore = 0m;
        foreach (var t in scoredTargets)
        {
            actualByKpi.TryGetValue(t.KpiDefinitionId, out var act);
            // The formula divides a RATIO only, so an average goes in already divided by its observations.
            var averaged = act is not null && t.KpiDefinition.AggregationType == KpiAggregationType.Avg
                ? KpiActualCalculator.Aggregate(KpiAggregationType.Avg, t.KpiDefinition.Unit, act.Rows).Actual
                : null;
            var kpiInput = new KpiScoreInput(
                t.KpiDefinitionId,
                t.KpiDefinition.Code,
                t.KpiDefinition.Unit,
                t.KpiDefinition.Direction,
                t.KpiDefinition.AggregationType,
                t.KpiDefinition.MaxAchievementPercent,
                t.TargetValue,
                averaged ?? act?.SumValue ?? 0m,
                averaged is null && act?.SumDenominator > 0 ? act.SumDenominator : null);

            var result = formula.CalculateKpi(kpiInput);
            totalScore += result.AchievementPercentCapped ?? 0m;
        }

        return Math.Round(totalScore / scoredTargets.Count, 2, MidpointRounding.AwayFromZero);
    }

    private static (string PacingStatus, string PacingStatusLabel) ResolvePacing(decimal? currentRate, decimal? expectedRateToday)
    {
        if (currentRate is null)
        {
            return ("UNKNOWN", "Chưa đủ căn cứ");
        }

        if (currentRate >= 100m)
        {
            return ("AHEAD", "Vượt");
        }

        if (expectedRateToday.HasValue && currentRate >= expectedRateToday.Value)
        {
            return ("ON_PACE", "Đạt nhịp");
        }

        return ("BEHIND", "Chậm nhịp");
    }

    private static PeriodComparisonDto BuildComparison(
        EvaluationPeriod current,
        EvaluationPeriod previous,
        decimal currentRate,
        decimal previousRate,
        string role)
    {
        var delta = Math.Round(currentRate - previousRate, 0, MidpointRounding.AwayFromZero);
        var isQuarter = current.PeriodType == PeriodType.Quarter;
        var comparisonType = isQuarter ? "QoQ" : "MoM";

        var direction = delta > 0 ? "UP" : delta < 0 ? "DOWN" : "FLAT";
        var prefix = delta > 0 ? "▲" : delta < 0 ? "▼" : "=";
        var absDelta = Math.Abs(delta);

        var comparedPeriodName = isQuarter
            ? $"Q{(previous.StartDate.Month + 2) / 3}"
            : $"T{previous.StartDate.Month}";

        string text;
        if (role == "SALES")
        {
            text = delta == 0
                ? $"= 0% {comparisonType}"
                : $"{prefix} {absDelta:0}% {comparisonType}";
        }
        else
        {
            text = delta == 0
                ? $"= 0% so với {comparedPeriodName}"
                : $"{prefix} {absDelta:0}% so với {comparedPeriodName}";
        }

        return new PeriodComparisonDto(
            ComparisonType: comparisonType,
            Direction: direction,
            Delta: delta,
            ComparedPeriodName: comparedPeriodName,
            Text: text);
    }

    private sealed record CallerInfo(
        Guid EmployeeId,
        string FullName,
        Guid DepartmentId,
        Guid JobPositionId,
        string JobPositionCode);
}
