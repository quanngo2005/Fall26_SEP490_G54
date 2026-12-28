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
public sealed class MyTargetsService(
    IUnitOfWork uow, IPermissionService permissions, ITargetChangeLogService changeLog, TimeProvider time,
    IWorkingDayCalendar workingCalendar,
    Microsoft.Extensions.Options.IOptions<G54.BLL.Common.SystemParametersOptions> systemParameters)
    : IMyTargetsService
{
    private const int ReasonMaxLength = 500;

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
        if (previousYearPeriod is not null)
        {
            var prevRows = await uow.TargetAssignments.Query(false)
                .AsNoTracking()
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
                var value = KpiDistinctCustomerReader.Applies(kpiById[group.Key])
                    ? KpiDistinctCustomerReader.Count(group.Select(a => new DistinctProgressRow(a.Id, employee.Id, a.Value)).ToList(),
                        cifs, previousYearPeriod.Status == PeriodStatus.Closed).Actual.Actual
                    : AggregateActual(kpiById[group.Key], group.Select(a => (a.ProgressDate, a.Value, a.Denominator)).ToList());
                if (value is { } v)
                {
                    prevActualByKpi[group.Key] = v;
                }
            }

            var closingDate = KpiBalanceSnapshotReader.ClosingDate(previousYearPeriod.EndDate, time.GetBusinessToday());
            var balanceIds = yearRows.Where(r => r.KpiDefinition.AggregationType == KpiAggregationType.Balance)
                .Select(r => r.KpiDefinitionId).ToArray();
            var balances = await KpiBalanceSnapshotReader.LatestRevisions(uow.Repository<KpiBalanceSnapshot>().Query(false)
                    .Where(s => s.EmployeeId == employee.Id && s.BusinessDate == closingDate && balanceIds.Contains(s.KpiDefinitionId)))
                .ToListAsync(cancellationToken);
            foreach (var balance in balances)
            {
                prevActualByKpi.Add(balance.KpiDefinitionId, balance.BalanceValue);
            }
        }

        var ack = await uow.EmployeeTargetAcks.Query(false).AsNoTracking()
            .FirstOrDefaultAsync(a => a.EmployeeId == employee.Id && a.Year == year, cancellationToken);

        var changeLogs = await changeLog.GetByEmployeeYearAsync(employee.Id, year, cancellationToken);
        var changesByKpi = changeLogs
            .Where(c => c.Action != TargetChangeLogAction.Publish && c.Period == "YEAR")
            .GroupBy(c => c.KpiDefinitionId)
            .ToDictionary(g => g.Key, g => g.OrderByDescending(c => c.OccurredAt).First());

        var feedbackKpiIds = (await uow.TargetAssignmentFeedbacks.Query(false)
                .AsNoTracking()
                .Where(f => f.EmployeeId == employee.Id
                    && (f.ProposedYear != null || f.ProposedQ1 != null || f.ProposedQ2 != null
                        || f.ProposedQ3 != null || f.ProposedQ4 != null))
                .Select(f => f.TargetAssignment.KpiDefinitionId)
                .ToListAsync(cancellationToken))
            .ToHashSet();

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
                    feedbackKpiIds.Contains(yr.KpiDefinitionId),
                    systemParameters.Value.TargetSuggestionCeilingPercent);
            })
            .ToList();

        return new MyTargetsDto(
            year, employee.Id, employee.FullName, employee.DepartmentId, employee.DepartmentName,
            ack?.Status ?? EmployeeTargetAckStatus.Pending, ack?.ConfirmedAt, rows);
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

    public async Task<TargetFeedbackDto> SubmitFeedbackAsync(
        Guid userId, int year, SubmitTargetFeedbackRequest request, CancellationToken cancellationToken = default)
    {
        var employee = await ResolveEmployeeAsync(userId, cancellationToken);

        if (string.IsNullOrWhiteSpace(request.Reason))
        {
            throw new ValidationException("Lý do góp ý là bắt buộc.");
        }

        if (request.Reason.Length > ReasonMaxLength)
        {
            throw new BusinessRuleException(
                ErrorCodes.MaxLengthExceeded,
                $"Lý do góp ý không được vượt quá {ReasonMaxLength} ký tự.");
        }

        var yearPeriod = await uow.EvaluationPeriods.GetYearAsync(year, cancellationToken)
            ?? throw new NotFoundException($"Kỳ đánh giá năm {year} không tồn tại.");

        var targetAssignment = await uow.TargetAssignments.Query(false)
            .Include(t => t.KpiDefinition)
            .FirstOrDefaultAsync(t => t.EmployeeId == employee.Id
                && t.KpiDefinitionId == request.KpiId
                && t.EvaluationPeriodId == yearPeriod.Id
                && t.SplitDimension == TargetSplitDimension.Org, cancellationToken)
            ?? throw new NotFoundException("Không tìm thấy chỉ tiêu KPI của bạn cho năm này.");

        if (request.ProposedYear.HasValue
            && targetAssignment.KpiDefinition.AggregationType.IsSplit())
        {
            var made = targetAssignment.KpiDefinition.AggregationType.Total(
                new[] { request.ProposedQ1, request.ProposedQ2, request.ProposedQ3, request.ProposedQ4 }.Select(q => q ?? 0));
            if (made != request.ProposedYear.Value)
            {
                throw new BusinessRuleException(
                    ErrorCodes.TargetFeedbackProposedSumMismatch, statusCode: 422);
            }
        }

        var now = time.GetUtcNow();
        var feedback = new TargetAssignmentFeedback
        {
            Id = Guid.NewGuid(),
            TargetAssignmentId = targetAssignment.Id,
            EmployeeId = employee.Id,
            Type = TargetAssignmentFeedbackType.Comment,
            Comment = request.Reason,
            ProposedYear = request.ProposedYear,
            ProposedQ1 = request.ProposedQ1,
            ProposedQ2 = request.ProposedQ2,
            ProposedQ3 = request.ProposedQ3,
            ProposedQ4 = request.ProposedQ4,
            CreatedAt = now
        };

        await uow.TargetAssignmentFeedbacks.AddAsync(feedback, cancellationToken);
        await uow.SaveChangesAsync(cancellationToken);

        await changeLog.LogAsync(
            userId, TargetChangeLogAction.Feedback, tier: 3, kpiId: request.KpiId,
            unit: targetAssignment.KpiDefinition.Unit, period: "YEAR",
            oldValue: targetAssignment.TargetValue, newValue: request.ProposedYear,
            basis: "FEEDBACK", employeeId: employee.Id, departmentId: employee.DepartmentId, year: year,
            cancellationToken: cancellationToken);

        return ToFeedbackDto(feedback, targetAssignment.KpiDefinitionId, targetAssignment.KpiDefinition.Name, employee.FullName, null);
    }

    public async Task<TargetFeedbackDto> ReplyFeedbackAsync(
        Guid userId, Guid feedbackId, ReplyTargetFeedbackRequest request, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(request.Reply))
        {
            throw new ValidationException("Nội dung phản hồi là bắt buộc.");
        }

        if (request.Reply.Length > ReasonMaxLength)
        {
            throw new BusinessRuleException(
                ErrorCodes.MaxLengthExceeded,
                $"Nội dung phản hồi không được vượt quá {ReasonMaxLength} ký tự.");
        }

        var feedback = await uow.TargetAssignmentFeedbacks.Query(false)
            .Include(f => f.TargetAssignment).ThenInclude(t => t.KpiDefinition)
            .Include(f => f.Employee)
            .FirstOrDefaultAsync(f => f.Id == feedbackId, cancellationToken)
            ?? throw new NotFoundException("Góp ý", feedbackId);

        // DM scope: own department only (reuses the Phase 2/3 target:manage department-access rule).
        await DepartmentAccessGuard.EnsureDepartmentAccessAsync(
            uow, permissions, userId, feedback.Employee.DepartmentId, cancellationToken);

        var now = time.GetUtcNow();
        feedback.Reply = request.Reply;
        feedback.RepliedBy = userId;
        feedback.RepliedAt = now;

        await uow.SaveChangesAsync(cancellationToken);

        await changeLog.LogAsync(
            userId, TargetChangeLogAction.Reply, tier: 3, kpiId: feedback.TargetAssignment.KpiDefinitionId,
            unit: feedback.TargetAssignment.KpiDefinition.Unit, period: "YEAR",
            oldValue: null, newValue: null, basis: "REPLY",
            employeeId: feedback.EmployeeId, departmentId: feedback.Employee.DepartmentId,
            cancellationToken: cancellationToken);

        return ToFeedbackDto(
            feedback, feedback.TargetAssignment.KpiDefinitionId, feedback.TargetAssignment.KpiDefinition.Name,
            feedback.Employee.FullName, null);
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

        var periodTargets = (await uow.TargetAssignments.Query(false).AsNoTracking()
                .Where(t => t.EmployeeId == employee.Id && t.EvaluationPeriodId == targetPeriod.Id && t.Status == TargetAssignmentStatus.Active)
                .Select(t => new { t.KpiDefinitionId, t.TargetValue }).ToListAsync(cancellationToken))
            .GroupBy(t => t.KpiDefinitionId).ToDictionary(g => g.Key, g => g.Sum(t => t.TargetValue));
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

    public async Task<IReadOnlyList<TargetFeedbackDto>> GetFeedbackAsync(
        Guid userId, int year, Guid departmentId, Guid? employeeId, CancellationToken cancellationToken = default)
    {
        await DepartmentAccessGuard.EnsureDepartmentAccessAsync(uow, permissions, userId, departmentId, cancellationToken);

        var query = uow.TargetAssignmentFeedbacks.Query(false)
            .AsNoTracking()
            .Include(f => f.TargetAssignment).ThenInclude(t => t.KpiDefinition)
            .Include(f => f.TargetAssignment).ThenInclude(t => t.EvaluationPeriod)
            .Include(f => f.Employee)
            .Where(f => f.Employee.DepartmentId == departmentId
                && f.TargetAssignment.EvaluationPeriod.StartDate.Year == year);

        if (employeeId.HasValue)
        {
            query = query.Where(f => f.EmployeeId == employeeId.Value);
        }

        var rows = await query.OrderByDescending(f => f.CreatedAt).ToListAsync(cancellationToken);

        var replierIds = rows.Where(f => f.RepliedBy.HasValue).Select(f => f.RepliedBy!.Value).Distinct().ToList();
        var replierNames = replierIds.Count == 0
            ? new Dictionary<Guid, string>()
            : await uow.Employees.Query(false).AsNoTracking().Where(e => replierIds.Contains(e.Id))
                .ToDictionaryAsync(e => e.Id, e => e.FullName, cancellationToken);

        return rows
            .Select(f => ToFeedbackDto(
                f, f.TargetAssignment.KpiDefinitionId, f.TargetAssignment.KpiDefinition.Name, f.Employee.FullName,
                f.RepliedBy.HasValue ? replierNames.GetValueOrDefault(f.RepliedBy.Value) : null))
            .ToList();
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

    public async Task<IReadOnlyList<TargetFeedbackDto>> GetMyFeedbackAsync(
        Guid userId, int year, Guid? kpiId, CancellationToken cancellationToken = default)
    {
        var employee = await ResolveEmployeeAsync(userId, cancellationToken);

        var query = uow.TargetAssignmentFeedbacks.Query(false)
            .AsNoTracking()
            .Include(f => f.TargetAssignment).ThenInclude(t => t.KpiDefinition)
            .Include(f => f.TargetAssignment).ThenInclude(t => t.EvaluationPeriod)
            .Where(f => f.EmployeeId == employee.Id && f.TargetAssignment.EvaluationPeriod.StartDate.Year == year);

        if (kpiId.HasValue)
        {
            query = query.Where(f => f.TargetAssignment.KpiDefinitionId == kpiId.Value);
        }

        var rows = await query.OrderByDescending(f => f.CreatedAt).ToListAsync(cancellationToken);

        var replierIds = rows.Where(f => f.RepliedBy.HasValue).Select(f => f.RepliedBy!.Value).Distinct().ToList();
        var replierNames = replierIds.Count == 0
            ? new Dictionary<Guid, string>()
            : await uow.Employees.Query(false).AsNoTracking().Where(e => replierIds.Contains(e.Id))
                .ToDictionaryAsync(e => e.Id, e => e.FullName, cancellationToken);

        return rows
            .Select(f => ToFeedbackDto(
                f, f.TargetAssignment.KpiDefinitionId, f.TargetAssignment.KpiDefinition.Name, employee.FullName,
                f.RepliedBy.HasValue ? replierNames.GetValueOrDefault(f.RepliedBy.Value) : null))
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

    private static TargetFeedbackDto ToFeedbackDto(
        TargetAssignmentFeedback feedback, Guid kpiId, string kpiName, string employeeName, string? repliedByName) => new(
        feedback.Id, feedback.TargetAssignmentId, kpiId, kpiName,
        feedback.EmployeeId, employeeName, feedback.Comment,
        feedback.ProposedYear, feedback.ProposedQ1, feedback.ProposedQ2, feedback.ProposedQ3, feedback.ProposedQ4,
        feedback.Reply, feedback.RepliedBy, repliedByName, feedback.RepliedAt, feedback.CreatedAt);

    private sealed record CallerInfo(Guid Id, string FullName, Guid DepartmentId, string DepartmentName);
}
