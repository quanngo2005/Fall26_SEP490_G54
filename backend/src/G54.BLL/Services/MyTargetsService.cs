using G54.BLL.Common;
using G54.BLL.Common.Constants;
using G54.BLL.Common.Exceptions;
using G54.BLL.Common.Extensions;
using G54.BLL.Common.Validation;
using G54.BLL.Dtos.TargetAllocation;
using G54.DAL;
using G54.DAL.Entities;
using G54.DAL.Uow;
using Microsoft.EntityFrameworkCore;

namespace G54.BLL.Services;

/// <summary>
/// Implementation of the employee-facing "my-targets" flow (Target Allocation v3, BR-36).
/// Contract: docs/api/TARGET_ALLOCATION_CONTRACT.md "Employee side".
/// </summary>
public sealed partial class MyTargetsService(
    IUnitOfWork uow, IPermissionService permissions, ITargetChangeLogService changeLog, TimeProvider time,
    IWorkingDayCalendar workingCalendar,
    Microsoft.Extensions.Options.IOptions<G54.BLL.Common.SystemParametersOptions> systemParameters, INotifier notifier)
    : IMyTargetsService
{
    public async Task<MyTargetsDto> GetMyTargetsAsync(Guid userId, int year, CancellationToken cancellationToken = default)
    {
        var employee = await ResolveEmployeeAsync(userId, cancellationToken);
        var yearPeriod = await uow.EvaluationPeriods.GetYearAsync(year, cancellationToken)
            ?? throw new NotFoundException($"Kỳ đánh giá năm {year} không tồn tại.");

        var quarterPeriods = (await uow.EvaluationPeriods.GetInRangeAsync(
                PeriodType.Quarter, yearPeriod.StartDate, yearPeriod.EndDate, cancellationToken))
            .OrderBy(p => p.StartDate)
            .ToList();

        var yearRows = await uow.TargetAssignments.Query(false)
            .AsNoTracking()
            .Include(t => t.KpiDefinition)
            .Where(t => t.EmployeeId == employee.Id
                && t.EvaluationPeriodId == yearPeriod.Id
                && t.SplitDimension == TargetSplitDimension.Org
                && t.Status == TargetAssignmentStatus.Active)
            .ToListAsync(cancellationToken);

        // a quarter hangs from the employee's year, or from the row of the same quarter above it
        var quarterRows = await uow.TargetAssignments.Query(false)
            .AsNoTracking()
            .Include(t => t.KpiDefinition)
            .Where(t => t.EmployeeId == employee.Id
                && t.EvaluationPeriod.PeriodType == PeriodType.Quarter
                && t.EvaluationPeriod.StartDate >= yearPeriod.StartDate && t.EvaluationPeriod.EndDate <= yearPeriod.EndDate
                && t.Status == TargetAssignmentStatus.Active)
            .ToListAsync(cancellationToken);
        yearRows = EmployeeTargetRows.Together(yearRows);
        var quarterByKpi = EmployeeTargetRows.Together(quarterRows).ToLookup(q => q.KpiDefinitionId);

        var previousYearPeriod = await uow.EvaluationPeriods.GetYearAsync(year - 1, cancellationToken);
        var prevYearByKpi = new Dictionary<Guid, TargetAssignment>();
        var prevActualByKpi = new Dictionary<Guid, decimal>();
        var prevQuartersByKpi = new Dictionary<Guid, decimal?[]>();
        if (previousYearPeriod is not null)
        {
            var prevRows = await uow.TargetAssignments.Query(false)
                .AsNoTracking()
                .Include(t => t.KpiDefinition)
                .Where(t => t.EmployeeId == employee.Id
                    && t.EvaluationPeriodId == previousYearPeriod.Id
                    && t.SplitDimension == TargetSplitDimension.Org
                    && t.Status == TargetAssignmentStatus.Active)
                .ToListAsync(cancellationToken);
            prevYearByKpi = EmployeeTargetRows.Together(prevRows).ToDictionary(r => r.KpiDefinitionId);

            var kpiIds = yearRows.Where(r => r.KpiDefinition.AggregationType != KpiAggregationType.Balance)
                .Select(r => r.KpiDefinitionId).ToList();
            var ratings = uow.Repository<ServiceRating>().Query(false);
            var actuals = await ServiceRatingKpi.LedgerRows(uow.ActualProgresses.Query(false), ratings)
                .AsNoTracking()
                .Where(ap => ap.Status == ActualProgressStatus.Valid
                    && ap.TargetAssignment.EmployeeId == employee.Id
                    && kpiIds.Contains(ap.TargetAssignment.KpiDefinitionId)
                    && ap.ProgressDate >= previousYearPeriod.StartDate
                    && ap.ProgressDate <= previousYearPeriod.EndDate)
                .Select(ap => new { ap.Id, ap.TargetAssignment.KpiDefinitionId, ap.ProgressDate, ap.Value, ap.Denominator })
                .ToListAsync(cancellationToken);
            var ratedKpis = yearRows.Select(r => r.KpiDefinition).DistinctBy(k => k.Id).Where(ServiceRatingKpi.ReadsRatings).ToList();
            var ratingDays = ratedKpis.Count == 0 ? [] : await ServiceRatingKpi.ReadDaysAsync(ratings.Where(r => r.EmployeeId == employee.Id
                && r.RatingDate >= previousYearPeriod.StartDate && r.RatingDate <= previousYearPeriod.EndDate), cancellationToken);
            actuals.AddRange(ratingDays.SelectMany(day => ratedKpis.Select(k => new
            {
                Id = Guid.Empty,
                KpiDefinitionId = k.Id,
                ProgressDate = day.Date,
                Value = day.ValueOf(k),
                Denominator = (decimal?)day.Count,
            })));
            var kpiById = yearRows.GroupBy(r => r.KpiDefinitionId).ToDictionary(g => g.Key, g => g.First().KpiDefinition);
            var distinctRows = actuals.Where(a => KpiDistinctCustomerReader.Applies(kpiById[a.KpiDefinitionId]))
                .Select(a => new DistinctProgressRow(a.Id, employee.Id, a.Value)).ToList();
            var cifs = await KpiDistinctCustomerReader.LoadAsync(uow.Repository<WorkResultItem>().Query(false), distinctRows, cancellationToken);
            foreach (var group in actuals.GroupBy(a => a.KpiDefinitionId))
            {
                // EX06B: last year's distinct customers; an untraced closed year keeps its recorded sum.
                decimal? ActualOf(IReadOnlyList<(Guid Id, DateOnly Date, decimal Value, decimal? Denominator)> rows) =>
                    KpiDistinctCustomerReader.Applies(kpiById[group.Key])
                        ? KpiDistinctCustomerReader.Count(rows.Select(a => new DistinctProgressRow(a.Id, employee.Id, a.Value)).ToList(),
                            cifs, previousYearPeriod.Status == PeriodStatus.Closed).Actual.Actual
                        : AggregateActual(kpiById[group.Key], rows.Select(a => (a.Date, a.Value, a.Denominator)).ToList());
                var all = group.Select(a => (a.Id, a.ProgressDate, a.Value, a.Denominator)).ToList();
                if (ActualOf(all) is { } v)
                {
                    prevActualByKpi[group.Key] = v;
                }

                var byQuarter = all.ToLookup(a => (a.ProgressDate.Month - 1) / 3);
                prevQuartersByKpi[group.Key] = Enumerable.Range(0, 4).Select(q => byQuarter.Contains(q) ? ActualOf(byQuarter[q].ToList()) : null).ToArray();
            }

            // a balance is the one at the end of the year, or of each quarter
            DateOnly[] closingDates = [.. Enumerable.Range(1, 4).Select(q =>
                KpiBalanceSnapshotReader.ClosingDate(new DateOnly(previousYearPeriod.StartDate.Year, 1, 1).AddMonths(q * 3).AddDays(-1), time.GetBusinessToday()))];
            var balanceIds = yearRows.Where(r => r.KpiDefinition.AggregationType == KpiAggregationType.Balance)
                .Select(r => r.KpiDefinitionId).ToArray();
            var balances = await KpiBalanceSnapshotReader.LatestRevisions(uow.Repository<KpiBalanceSnapshot>().Query(false)
                    .Where(s => s.EmployeeId == employee.Id && closingDates.Contains(s.BusinessDate) && balanceIds.Contains(s.KpiDefinitionId)))
                .ToListAsync(cancellationToken);
            foreach (var kpiId in balances.Select(s => s.KpiDefinitionId).Distinct())
            {
                var ends = closingDates.Select(d => balances.FirstOrDefault(s => s.KpiDefinitionId == kpiId && s.BusinessDate == d)?.BalanceValue).ToArray();
                prevQuartersByKpi[kpiId] = ends;
                if (ends[3] is { } end)
                {
                    prevActualByKpi[kpiId] = end;
                }
            }
        }

        var ack = await uow.EmployeeTargetAcks.Query(false).AsNoTracking()
            .FirstOrDefaultAsync(a => a.EmployeeId == employee.Id && a.Year == year, cancellationToken);

        var changeLogs = await changeLog.GetByEmployeeYearAsync(employee.Id, year, cancellationToken);
        var changesByKpi = changeLogs
            // what an employee proposed, and its answer, change no target
            .Where(c => c.Action is not (TargetChangeLogAction.Publish or TargetChangeLogAction.Feedback or TargetChangeLogAction.Reply) && c.Period == "YEAR")
            .GroupBy(c => c.KpiDefinitionId)
            .ToDictionary(g => g.Key, g => g.OrderByDescending(c => c.OccurredAt).First());

        var feedback = (await uow.TargetAssignmentFeedbacks.Query(false)
                .AsNoTracking()
                .Where(f => f.EmployeeId == employee.Id && f.Type == TargetAssignmentFeedbackType.Comment
                    && f.TargetAssignment.EvaluationPeriod.StartDate.Year == year)
                .Select(f => new { f.TargetAssignment.KpiDefinitionId, f.CreatedAt, Answered = f.Reply != null })
                .ToListAsync(cancellationToken))
            .GroupBy(f => f.KpiDefinitionId)
            .ToDictionary(g => g.Key, g => g.MaxBy(f => f.CreatedAt)!.Answered);
        var secondary = await LoadSecondaryAsync(employee.Id, yearPeriod, quarterPeriods, cancellationToken);

        var rows = yearRows
            .OrderBy(r => r.KpiDefinition.Code)
            .Select(yr =>
            {
                var quarters = quarterByKpi[yr.KpiDefinitionId];
                decimal? GetQuarter(int index) => index < quarterPeriods.Count
                    ? quarters.FirstOrDefault(q => q.EvaluationPeriodId == quarterPeriods[index].Id)?.TargetValue
                    : null;

                prevYearByKpi.TryGetValue(yr.KpiDefinitionId, out var prevRow);
                var hasPrevActual = prevActualByKpi.TryGetValue(yr.KpiDefinitionId, out var prevActual);
                changesByKpi.TryGetValue(yr.KpiDefinitionId, out var change);

                return new MyTargetKpiRowDto(
                    yr.KpiDefinitionId, yr.KpiDefinition.Code, yr.KpiDefinition.Name, yr.KpiDefinition.Unit,
                    yr.KpiDefinition.AggregationType.ToEnumString(),
                    yr.TargetValue, GetQuarter(0), GetQuarter(1), GetQuarter(2), GetQuarter(3),
                    prevRow?.TargetValue, hasPrevActual ? prevActual : null,
                    change is not null, change?.OldValue, change?.NewValue,
                    feedback.ContainsKey(yr.KpiDefinitionId),
                    systemParameters.Value.TargetSuggestionCeilingPercent)
                {
                    PreviousYearQuarters = prevQuartersByKpi.GetValueOrDefault(yr.KpiDefinitionId) ?? new decimal?[4],
                    FeedbackAnswered = feedback.GetValueOrDefault(yr.KpiDefinitionId),
                    Secondary = secondary.GetValueOrDefault(yr.KpiDefinitionId),
                };
            })
            .ToList();

        return new MyTargetsDto(
            year, employee.Id, employee.FullName, employee.DepartmentId, employee.DepartmentName,
            ack?.Status ?? EmployeeTargetAckStatus.Pending, ack?.ConfirmedAt, rows);
    }

    /// <summary>What the manager gave on top of the targets, by KPI: the year and its quarters.</summary>
    private async Task<Dictionary<Guid, MyTargetSecondaryDto>> LoadSecondaryAsync(
        Guid employeeId, EvaluationPeriod yearPeriod, List<EvaluationPeriod> quarterPeriods, CancellationToken ct)
    {
        var rows = await uow.TargetAssignments.Query(false).IgnoreQueryFilters().AsNoTracking()
            .Where(t => t.EmployeeId == employeeId && t.TargetKind == TargetKinds.Secondary && t.Status == TargetAssignmentStatus.Active
                && t.EvaluationPeriod.StartDate >= yearPeriod.StartDate && t.EvaluationPeriod.EndDate <= yearPeriod.EndDate)
            .Select(t => new { t.KpiDefinitionId, t.EvaluationPeriodId, t.TargetValue })
            .ToListAsync(ct);
        return rows.GroupBy(r => r.KpiDefinitionId)
            .Select(g => (g.Key, Value: new MyTargetSecondaryDto(
                g.Where(r => r.EvaluationPeriodId == yearPeriod.Id).Sum(r => r.TargetValue),
                quarterPeriods.Select(q => g.Where(r => r.EvaluationPeriodId == q.Id).Sum(r => r.TargetValue)).ToList())))
            .Where(x => x.Value.Year > 0)
            .ToDictionary(x => x.Key, x => x.Value);
    }

    public async Task<ConfirmMyTargetsResultDto> ConfirmAsync(Guid userId, int year, CancellationToken cancellationToken = default)
    {
        var employee = await ResolveEmployeeAsync(userId, cancellationToken);

        var ack = await uow.EmployeeTargetAcks.Query(false)
            .FirstOrDefaultAsync(a => a.EmployeeId == employee.Id && a.Year == year, cancellationToken);

        var now = time.GetUtcNow();
        if (ack is null)
        {
            ack = new EmployeeTargetAck
            {
                Id = Guid.NewGuid(),
                EmployeeId = employee.Id,
                Year = year,
                Status = EmployeeTargetAckStatus.Confirmed,
                ConfirmedAt = now,
                CreatedAt = now,
                UpdatedAt = now
            };
            await uow.EmployeeTargetAcks.AddAsync(ack, cancellationToken);
        }
        else
        {
            if (ack.Status == EmployeeTargetAckStatus.Confirmed)
            {
                throw new ConflictException(
                    "Chỉ tiêu năm nay đã được xác nhận trước đó.", ErrorCodes.TargetAckInvalidState);
            }

            ack.Status = EmployeeTargetAckStatus.Confirmed;
            ack.ConfirmedAt = now;
            ack.UpdatedAt = now;
        }

        await uow.SaveChangesAsync(cancellationToken);

        return new ConfirmMyTargetsResultDto(year, ack.Status, now);
    }

    public async Task<MyTargetsProgressDto> GetProgressAsync(
        Guid userId, int year, string? period, CancellationToken cancellationToken = default)
    {
        var employee = await ResolveEmployeeAsync(userId, cancellationToken);
        var yearPeriod = await uow.EvaluationPeriods.GetYearAsync(year, cancellationToken)
            ?? throw new NotFoundException($"Kỳ đánh giá năm {year} không tồn tại.");

        var targetPeriod = await ResolvePeriodAsync(yearPeriod, period, cancellationToken);

        var yearRows = await uow.TargetAssignments.Query(false)
            .AsNoTracking()
            .Include(t => t.KpiDefinition)
            .Where(t => t.EmployeeId == employee.Id
                && t.EvaluationPeriodId == yearPeriod.Id
                && t.SplitDimension == TargetSplitDimension.Org
                && t.Status == TargetAssignmentStatus.Active)
            .ToListAsync(cancellationToken);

        var periodTargets = EmployeeTargetRows.Together(await uow.TargetAssignments.Query(false).AsNoTracking()
                .Include(t => t.KpiDefinition)
                .Where(t => t.EmployeeId == employee.Id && t.EvaluationPeriodId == targetPeriod.Id && t.Status == TargetAssignmentStatus.Active)
                .ToListAsync(cancellationToken))
            .ToDictionary(t => t.KpiDefinitionId, t => t.TargetValue);
        // a month of a balance without a number of its own has the one its quarter ends on
        foreach (var quarter in targetPeriod.PeriodType != PeriodType.Month ? [] : await uow.TargetAssignments.Query(false).AsNoTracking()
            .Where(t => t.EmployeeId == employee.Id && t.Status == TargetAssignmentStatus.Active
                && t.KpiDefinition.AggregationType == KpiAggregationType.Balance
                && t.EvaluationPeriod.PeriodType == PeriodType.Quarter
                && t.EvaluationPeriod.StartDate <= targetPeriod.StartDate && t.EvaluationPeriod.EndDate >= targetPeriod.EndDate)
            .Select(t => new { t.KpiDefinitionId, t.TargetValue }).ToListAsync(cancellationToken))
        {
            periodTargets.TryAdd(quarter.KpiDefinitionId, quarter.TargetValue);
        }

        yearRows = EmployeeTargetRows.Together(yearRows);
        var rows = new List<MyTargetsProgressRowDto>();
        var today = time.GetBusinessToday();
        var closingDate = KpiBalanceSnapshotReader.ClosingDate(targetPeriod.EndDate, today);
        var workingDays = await workingCalendar.GetWorkingDaysAsync(null, targetPeriod.StartDate, targetPeriod.EndDate, cancellationToken);
        var monthPlans = KpiMonthPlan.Build(await KpiMonthPlan.Query(uow.TargetAssignments.Query(false), targetPeriod.StartDate, targetPeriod.EndDate)
            .Where(t => t.EmployeeId == employee.Id).ToListAsync(cancellationToken));
        var marks = await KpiSourceMarks.LoadAsync(uow.ImportBatches.Query(false),
            await DepartmentHierarchy.LoadAsync(uow.Departments.Query(false), cancellationToken), [employee.DepartmentId], cancellationToken);
        var isFinal = await uow.EvaluationPeriods.AnyAsync(p => (p.Status == PeriodStatus.Locked || p.Status == PeriodStatus.Closed)
            && p.StartDate <= targetPeriod.StartDate && p.EndDate >= targetPeriod.EndDate, cancellationToken);
        var evaluator = new KpiProgressEvaluator(
            targetPeriod.StartDate, targetPeriod.EndDate, today, workingDays, isFinal, systemParameters.Value);

        var ratings = uow.Repository<ServiceRating>().Query(false);
        var ratingDays = !yearRows.Any(r => ServiceRatingKpi.ReadsRatings(r.KpiDefinition)) ? [] : await ServiceRatingKpi.ReadDaysAsync(
            ratings.Where(r => r.EmployeeId == employee.Id && r.RatingDate >= targetPeriod.StartDate && r.RatingDate <= targetPeriod.EndDate), cancellationToken);

        foreach (var yr in yearRows.OrderBy(r => r.KpiDefinition.Code))
        {
            var isBalance = yr.KpiDefinition.AggregationType == KpiAggregationType.Balance;
            var isSum = yr.KpiDefinition.AggregationType == KpiAggregationType.Sum;
            // A volume without a number for the period has no target; a threshold or balance falls back to the year.
            decimal? targetValue = periodTargets.TryGetValue(yr.KpiDefinitionId, out var own) ? own : isSum ? null : yr.TargetValue;

            Func<DateOnly, KpiReading> read;
            if (isBalance)
            {
                var balance = (await KpiBalanceSnapshotReader.EmployeeBalanceAsync(uow.Repository<KpiBalanceSnapshot>().Query(false),
                    employee.Id, yr.KpiDefinitionId, closingDate, cancellationToken)).Value;
                read = _ => new KpiReading(balance, balance.HasValue);
            }
            else
            {
                var progress = await ServiceRatingKpi.LedgerRows(uow.ActualProgresses.Query(false), ratings)
                    .AsNoTracking()
                    .Where(ap => ap.Status == ActualProgressStatus.Valid
                        && ap.TargetAssignment.EmployeeId == employee.Id
                        && ap.TargetAssignment.KpiDefinitionId == yr.KpiDefinitionId
                        && ap.ProgressDate >= targetPeriod.StartDate
                        && ap.ProgressDate <= targetPeriod.EndDate)
                    .Select(ap => new KpiProgressRow(ap.Id, employee.Id, ap.ProgressDate, ap.Value, ap.Denominator))
                    .ToListAsync(cancellationToken);
                if (ServiceRatingKpi.ReadsRatings(yr.KpiDefinition))
                {
                    progress.AddRange(ratingDays.Select(day =>
                        new KpiProgressRow(Guid.Empty, employee.Id, day.Date, day.ValueOf(yr.KpiDefinition), day.Count)));
                }

                // EX06B: distinct customers of the period, not the number of recorded results.
                var cifs = KpiDistinctCustomerReader.Applies(yr.KpiDefinition)
                    ? await KpiDistinctCustomerReader.LoadAsync(uow.Repository<WorkResultItem>().Query(false),
                        progress.Select(ap => ap.ToDistinct()).ToList(), cancellationToken)
                    : null;
                var periodClosed = targetPeriod.Status == PeriodStatus.Closed;
                read = lastDay => KpiProgressRow.Read(yr.KpiDefinition, progress.Where(ap => ap.Date <= lastDay).ToList(), cifs, periodClosed);
            }

            var result = evaluator.Evaluate(
                yr.KpiDefinition, targetValue, monthPlans[(employee.Id, yr.KpiDefinitionId)].ToList(), marks, read);
            var actual = isSum || result.Actual is null ? result.Actual : isBalance ? result.Actual
                : Math.Round(result.Actual.Value, 2, MidpointRounding.AwayFromZero);
            var risk = result.Risk;
            var (periodStart, periodEnd) = ResultSubmissionPeriodScope.Bounds(targetPeriod.StartDate, targetPeriod.EndDate);
            var inReviewCount = await uow.WorkTransactions.Query(false)
                .AsNoTracking()
                .Where(wt => wt.Status == WorkTransactionStatus.InReview
                    && wt.Work.AssigneeEmployeeId == employee.Id
                    && wt.Work.WorkTypeId != null
                    && uow.WorkTypeKpis.Query(false).Any(wk => wk.WorkTypeId == wt.Work.WorkTypeId && wk.KpiDefinitionId == yr.KpiDefinitionId)
                    && wt.CreatedAt >= periodStart
                    && wt.CreatedAt < periodEnd)
                .CountAsync(cancellationToken);

            rows.Add(new MyTargetsProgressRowDto(
                yr.KpiDefinitionId, yr.KpiDefinition.Code, yr.KpiDefinition.Name, yr.KpiDefinition.Unit,
                new MyTargetsProgressQuarterDto(targetValue ?? 0m, actual, inReviewCount,
                    PercentOfTarget(actual, targetValue), isSum ? PercentOfTarget(result.Expected, targetValue) : null, risk.Status)
                {
                    AdherenceRate = risk.Adherence is decimal adherence ? Math.Round(adherence, 2, MidpointRounding.AwayFromZero) : null,
                    StatusReason = risk.Reason,
                    SourceCompleteThrough = result.Source.CompleteThrough,
                    BalanceStatus = isBalance
                        ? actual.HasValue ? KpiBalanceSnapshotReader.Complete : KpiBalanceSnapshotReader.NoData
                        : null
                }));
        }

        return new MyTargetsProgressDto(year, targetPeriod.Code, rows);
    }

    private static decimal? PercentOfTarget(decimal? value, decimal? target) =>
        value.HasValue && target > 0m ? Math.Round(value.Value / target.Value * 100m, 2, MidpointRounding.AwayFromZero) : null;

    // KPI-CALC Phase 4D: the same Actual as the department and evaluation screens. A closing-date KPI (NO_AGGREGATION) shows
    // its latest reading, like the Sales dashboard; averages and ratios are never summed over days.
    private static decimal? AggregateActual(KpiDefinition kpi, List<(DateOnly Date, decimal Value, decimal? Denominator)> rows)
    {
        if (kpi.AggregationType == KpiAggregationType.NoAggregation)
        {
            return rows.Count == 0 ? null : rows.OrderByDescending(r => r.Date).First().Value;
        }

        var actual = KpiActualCalculator.Aggregate(
            kpi.AggregationType, kpi.Unit, rows.Select(r => new KpiActualRow(r.Value, r.Denominator)).ToList()).Actual;
        return kpi.AggregationType == KpiAggregationType.Sum || actual is null
            ? actual
            : Math.Round(actual.Value, 2, MidpointRounding.AwayFromZero);
    }

    private async Task<EvaluationPeriod> ResolvePeriodAsync(EvaluationPeriod yearPeriod, string? period, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(period) || string.Equals(period, "YEAR", StringComparison.OrdinalIgnoreCase))
        {
            return yearPeriod;
        }

        if (DateOnly.TryParseExact(period.Trim() + "-01", "yyyy-MM-dd",
                System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.None, out var month)
            && month >= yearPeriod.StartDate && month <= yearPeriod.EndDate)
        {
            var months = await uow.EvaluationPeriods.GetInRangeAsync(PeriodType.Month, month, month.AddMonths(1).AddDays(-1), ct);
            return months.FirstOrDefault(p => p.StartDate == month)
                ?? throw new NotFoundException("Không tìm thấy kỳ tháng tương ứng.");
        }

        var quarters = (await uow.EvaluationPeriods.GetInRangeAsync(
                PeriodType.Quarter, yearPeriod.StartDate, yearPeriod.EndDate, ct))
            .OrderBy(p => p.StartDate)
            .ToList();

        var index = period.Trim().ToUpperInvariant() switch
        {
            "Q1" => 0,
            "Q2" => 1,
            "Q3" => 2,
            "Q4" => 3,
            _ => throw new ValidationException("period phải là YEAR, Q1, Q2, Q3, Q4 hoặc mã tháng YYYY-MM.")
        };

        return index < quarters.Count
            ? quarters[index]
            : throw new NotFoundException("Không tìm thấy kỳ quý tương ứng.");
    }

    private async Task<CallerInfo> ResolveEmployeeAsync(Guid userId, CancellationToken cancellationToken)
    {
        var employee = await uow.Employees.Query(false)
            .AsNoTracking()
            .Include(e => e.Department)
            .Where(e => e.Id == userId || (e.Account != null && e.Account.Id == userId))
            .Select(e => new CallerInfo(e.Id, e.FullName, e.DepartmentId, e.Department!.Name))
            .FirstOrDefaultAsync(cancellationToken)
            ?? throw new ForbiddenException("Tài khoản chưa gắn với nhân viên.");

        return employee;
    }

    public async Task<IReadOnlyList<TargetChangeLogEntryDto>> GetChangeLogAsync(
        Guid userId, int year, Guid employeeId, Guid? kpiId, CancellationToken cancellationToken = default)
    {
        var caller = await ResolveEmployeeAsync(userId, cancellationToken);
        if (caller.Id != employeeId)
        {
            var target = await uow.Employees.Query(false).AsNoTracking().FirstOrDefaultAsync(e => e.Id == employeeId, cancellationToken)
                ?? throw new NotFoundException("Nhân viên", employeeId);
            if (!await permissions.HasPermissionAsync(userId, "target", "manage", PermissionScopes.Dept, cancellationToken))
            {
                throw new ForbiddenException(DepartmentAccessGuard.AccessDenied);
            }

            await DepartmentAccessGuard.EnsureDepartmentAccessAsync(uow, permissions, userId, target.DepartmentId, cancellationToken);
        }

        var entries = await changeLog.GetByEmployeeYearAsync(employeeId, year, cancellationToken);
        return entries
            .Where(e => kpiId is null || e.KpiDefinitionId == kpiId.Value)
            .Select(e => new TargetChangeLogEntryDto(
                e.Id, e.OccurredAt, e.Action, e.Tier, e.KpiDefinitionId, e.KpiDefinition.Name, e.Unit, e.Period,
                e.OldValue, e.NewValue, e.Basis))
            .ToList();
    }

    public async Task<IReadOnlyList<MyContributionDto>> GetMyContributionsAsync(
        Guid userId, int year, Guid kpiId, CancellationToken cancellationToken = default)
    {
        var employee = await ResolveEmployeeAsync(userId, cancellationToken);
        var yearPeriod = await uow.EvaluationPeriods.GetYearAsync(year, cancellationToken)
            ?? throw new NotFoundException($"Kỳ đánh giá năm {year} không tồn tại.");

        var employeeYearRow = await uow.TargetAssignments.Query(false)
            .AsNoTracking()
            .FirstOrDefaultAsync(t => t.EmployeeId == employee.Id && t.KpiDefinitionId == kpiId
                && t.EvaluationPeriodId == yearPeriod.Id && t.SplitDimension == TargetSplitDimension.Org, cancellationToken)
            ?? throw new NotFoundException("Không tìm thấy chỉ tiêu KPI của bạn cho năm này.");

        var quarterIds = await uow.TargetAssignments.Query(false)
            .AsNoTracking()
            .Where(t => t.ParentAssignmentId == employeeYearRow.Id && t.SplitDimension == TargetSplitDimension.Period)
            .Select(t => t.Id)
            .ToListAsync(cancellationToken);

        var assignmentIds = new List<Guid> { employeeYearRow.Id };
        assignmentIds.AddRange(quarterIds);

        var items = await uow.WorkResultItems.Query(false)
            .AsNoTracking()
            .Include(w => w.ActualProgress)
            .Include(w => w.VerifiedWorkResult).ThenInclude(v => v!.WorkTransaction).ThenInclude(t => t!.ImportedTransaction)
            .Where(w => w.EmployeeId == employee.Id && assignmentIds.Contains(w.ActualProgress.TargetAssignmentId))
            .OrderByDescending(w => w.UpdatedAt)
            .ToListAsync(cancellationToken);

        return items.Select(w =>
        {
            var workTransaction = w.VerifiedWorkResult?.WorkTransaction;
            var imported = workTransaction?.ImportedTransaction;
            var status = workTransaction?.Status switch
            {
                WorkTransactionStatus.Matched => "AUTO_RECONCILED",
                WorkTransactionStatus.NotMatched => "NOT_MATCHED",
                _ => "IN_REVIEW",
            };

            return new MyContributionDto(
                w.Id,
                imported?.TransactionDate ?? w.ActualProgress.ProgressDate,
                workTransaction?.TransactionCode ?? imported?.TransactionCode,
                imported?.CustomerCode,
                imported?.ReferEmployeeCode,
                w.Value,
                status);
        }).ToList();
    }

    private sealed record CallerInfo(Guid Id, string FullName, Guid DepartmentId, string DepartmentName);
}
