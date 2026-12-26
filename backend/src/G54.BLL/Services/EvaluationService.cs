using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;
using G54.BLL.Common;
using G54.BLL.Common.Constants;
using G54.BLL.Common.Exceptions;
using G54.BLL.Common.Extensions;
using G54.BLL.Common.Validation;
using G54.BLL.Common.Workflow;
using G54.BLL.Dtos.Evaluation;
using G54.BLL.Dtos.SystemParameter;
using G54.DAL;
using G54.DAL.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace G54.BLL.Services;

public sealed partial class EvaluationService(
    AppDbContext db,
    ILogger<EvaluationService> logger,
    IPermissionService permissions,
    IPerformanceScoreCalculator calculator,
    INotifier notifier,
    TimeProvider? time = null,
    IOptions<SystemParametersOptions>? parameters = null,
    IRankingPolicyService? rankingPolicies = null) : IEvaluationService
{
    private readonly TimeProvider timeProvider = time ?? TimeProvider.System;
    private readonly SystemParametersOptions systemParameters = parameters?.Value ?? new SystemParametersOptions();
    private SystemParametersOptions Params => systemParameters;
    private const decimal DefaultTierACapPercent = 20m;

    private static readonly Action<ILogger, Guid, Guid, decimal?, string, Exception?> LogEvaluationSaved =
        LoggerMessage.Define<Guid, Guid, decimal?, string>(
            LogLevel.Information,
            new EventId(1, "EvaluationSaved"),
            "Performance evaluation saved for Employee {EmployeeId} in Period {PeriodId}: TotalScore={TotalScore}, Status={Status}");

    private static readonly Action<ILogger, Guid, Guid, int, Exception?> LogCalibrationSubmitted =
        LoggerMessage.Define<Guid, Guid, int>(
            LogLevel.Information,
            new EventId(2, "CalibrationSubmitted"),
            "Department calibration submitted for Dept {DepartmentId} in Period {PeriodId}: TotalAdjusted={TotalAdjusted}");

    private static readonly Action<ILogger, Guid, Guid, string, Exception?> LogCalibrationRejected =
        LoggerMessage.Define<Guid, Guid, string>(
            LogLevel.Information,
            new EventId(3, "CalibrationRejected"),
            "Department calibration rejected for Dept {DepartmentId} in Period {PeriodId}: Reason={Reason}");

    private static readonly Action<ILogger, Guid, Guid, int, Exception?> LogCalibrationApproved =
        LoggerMessage.Define<Guid, Guid, int>(
            LogLevel.Information,
            new EventId(5, "CalibrationApproved"),
            "Department calibration approved for Dept {DepartmentId} in Period {PeriodId}: TotalApproved={TotalApproved}");

    private static readonly Action<ILogger, Guid, int, Exception?> LogPeriodFinalized =
        LoggerMessage.Define<Guid, int>(
            LogLevel.Information,
            new EventId(4, "PeriodFinalized"),
            "Evaluation period {PeriodId} finalized and hard-locked: TotalFinalized={TotalFinalized}");

    private static readonly Action<ILogger, Guid, Exception?> LogCarryOverNotificationFailed =
        LoggerMessage.Define<Guid>(
            LogLevel.Warning,
            new EventId(7, "CarryOverNotificationFailed"),
            "Could not notify submitters of result carry-over for Period {PeriodId}");

    public async Task<EvaluationFormDto> GetEvaluationFormAsync(
        Guid employeeId,
        Guid periodId,
        Guid currentUserId,
        Guid? comparePeriodId = null,
        CancellationToken cancellationToken = default)
    {
        var reviewer = await ResolveEmployeeAsync(currentUserId, cancellationToken);
        var employee = await db.Employees
            .AsNoTracking()
            .Include(e => e.Department)
            .Include(e => e.JobPosition)
            .FirstOrDefaultAsync(e => e.Id == employeeId, cancellationToken)
            ?? throw new NotFoundException("Nhân viên", employeeId);

        // An employee reads only their own form; anyone else needs evaluation:read covering the employee's department.
        if (employee.Id != reviewer.Id)
        {
            await EnsureDepartmentInScopeAsync(currentUserId, "read", reviewer, employee.DepartmentId, cancellationToken);
        }

        var period = await db.EvaluationPeriods
            .AsNoTracking()
            .FirstOrDefaultAsync(p => p.Id == periodId, cancellationToken)
            ?? throw new NotFoundException("Kỳ đánh giá", periodId);

        var profile = await FindProfileAsync(employee.JobPositionId, period, cancellationToken)
            ?? throw new NotFoundException("Hồ sơ đánh giá của vị trí công việc", employee.JobPosition.Id);

        var existingEvaluation = await db.PerformanceEvaluations
            .AsNoTracking()
            .FirstOrDefaultAsync(pe => pe.EmployeeId == employeeId && pe.EvaluationPeriodId == periodId, cancellationToken);

        var stored = ParseStoredComment(existingEvaluation?.Comment, logger);
        var downgradeConfiguration = await LoadDowngradeConfigurationAsync(cancellationToken);
        var isStaticSnapshot = period.Status is PeriodStatus.Locked or PeriodStatus.Closed;
        var snapshot = isStaticSnapshot ? TryDeserializeSnapshot(existingEvaluation?.SnapshotJson) : null;

        List<EvaluationRiskEventDto> riskDtos;
        decimal totalRiskPenalty;
        List<EvaluationCriterionGroupDto> criteriaGroups;
        decimal? businessScore;
        decimal? serviceQualityScore;
        decimal? operationsScore;
        decimal? weightedKpiScore;
        decimal? totalScore;

        if (snapshot is not null)
        {
            riskDtos = snapshot.RiskEvents.ToList();
            totalRiskPenalty = snapshot.RiskPenalty;
            criteriaGroups = snapshot.CriteriaGroups.ToList();
            businessScore = snapshot.BusinessScore;
            serviceQualityScore = snapshot.ServiceQualityScore;
            operationsScore = snapshot.OperationsScore;
            weightedKpiScore = snapshot.WeightedKpiScore;
            totalScore = snapshot.TotalScore ?? existingEvaluation?.TotalScore;
        }
        else
        {
            // Qualitative groups are excluded from the evaluation form and do not take part in the KPI total.
            var scored = (await calculator.CalculateAsync(
                [new PerformanceScoreSubject(employee.Id, employee.DepartmentId, profile, new Dictionary<Guid, QualitativeScoreInputDto>())],
                period,
                cancellationToken))[employee.Id];

            riskDtos = scored.RiskEvents.Select(re => new EvaluationRiskEventDto(
                re.Id,
                re.Code,
                re.EventType,
                re.Description,
                re.Severity.ToString().ToUpperInvariant(),
                RiskPenalty(re, Params),
                re.OccurredAt)).ToList();

            totalRiskPenalty = scored.RiskPenalty;

            var quantitativeGroups = scored.Groups.Where(g => !g.IsQualitative).ToList();
            var totalQuantitativeWeight = quantitativeGroups.Sum(g => g.WeightPercent);
            criteriaGroups = new List<EvaluationCriterionGroupDto>();
            (businessScore, serviceQualityScore, operationsScore) = scored.ComponentScores();

            foreach (var group in quantitativeGroups)
            {
                // A KPI without a target or progress has no value to show (N/A, never a zero); it keeps its configured share.
                var kpiItemDtos = group.Kpis
                    .Select(kpi => new EvaluationKpiItemDto(
                        kpi.KpiDefinitionId,
                        kpi.Code,
                        kpi.Name,
                        kpi.Unit,
                        Math.Round(kpi.SharePercent, 2),
                        kpi.TargetValue is > 0m ? kpi.TargetValue : null,
                        kpi.ResolvedActualValue ?? kpi.ActualValue,
                        kpi.AchievementPercentCapped,
                        kpi.ComponentScore,
                        kpi.IsBaselineMet,
                        kpi.IsIncentiveEligible,
                        kpi.CapPoints,
                        kpi.BaselinePoints,
                        kpi.WeightedActualValue))
                    .ToList();

                var normalizedGroupWeight = totalQuantitativeWeight > 0m
                    ? Math.Round(group.WeightPercent * 100m / totalQuantitativeWeight, 2)
                    : group.WeightPercent;

                criteriaGroups.Add(new EvaluationCriterionGroupDto(
                    group.EvaluationProfileItemId,
                    group.CatalogGroupCode,
                    group.Name,
                    normalizedGroupWeight,
                    group.Score,
                    kpiItemDtos));
            }

            weightedKpiScore = scored.QuantitativeScore;
            var calculatedTotalScore = weightedKpiScore.HasValue
                ? Math.Round(Math.Max(0m, weightedKpiScore.Value - totalRiskPenalty), PerformanceScoreCalculator.ScoreDecimals)
                : (decimal?)null;

            // A draft or calculated evaluation shows the score just calculated, so every group adds up to the total. One that
            // was sent for review or went further keeps the score stored with it: a stored score is never replaced.
            var keepsStoredScore = existingEvaluation is not null
                && existingEvaluation.Status is not (PerformanceEvaluationStatus.Draft or PerformanceEvaluationStatus.Calculated);
            totalScore = keepsStoredScore ? existingEvaluation!.TotalScore : calculatedTotalScore;
        }

        var employeeDto = new EvaluationEmployeeDto(
            employee.Id,
            employee.EmployeeCode,
            employee.FullName,
            employee.Department?.Name ?? string.Empty,
            employee.DepartmentId,
            employee.JobPosition?.Title ?? string.Empty,
            employee.JobPositionId);

        var periodDto = new EvaluationPeriodDto(
            period.Id,
            period.Code,
            period.Name,
            period.StartDate,
            period.EndDate,
            period.PeriodType.ToString().ToUpperInvariant(),
            period.Status.ToString().ToUpperInvariant());

        var profileDto = new EvaluationProfileSummaryDto(
            profile.Id,
            profile.Code,
            profile.Name,
            profile.Version);

        var summaryDto = new EvaluationCalculationSummaryDto(
            businessScore,
            serviceQualityScore,
            operationsScore,
            totalRiskPenalty,
            totalScore,
            weightedKpiScore);

        var currentEvaluationDto = new PerformanceEvaluationStateDto(
            existingEvaluation?.Id,
            existingEvaluation?.TotalScore,
            (existingEvaluation?.Status ?? PerformanceEvaluationStatus.Draft).ToEnumString(),
            null,
            null,
            existingEvaluation?.CalculatedAt,
            existingEvaluation?.ApprovedAt,
            stored.Comment,
            stored.CoachingPlan,
            !string.IsNullOrWhiteSpace(stored.CoachingPlan),
            FinalTierCode: existingEvaluation?.Status == PerformanceEvaluationStatus.Final && existingEvaluation is not null
                ? ResolveFinalTierCode(existingEvaluation)
                : null);

        var pendingSubmissionCount = (await LoadPendingSubmissionCountsAsync([employeeId], period, cancellationToken))
            .GetValueOrDefault(employeeId);

        var openAppealCount = (await LoadOpenAppealEmployeesAsync([employeeId], period, cancellationToken))
            .Count(id => id == employeeId);
        var hasOpenDispute = existingEvaluation?.IsDisputedPending() == true || openAppealCount > 0;

        var selectablePeriods = await LoadDashboardPeriodsAsync(cancellationToken);
        var compareOptions = selectablePeriods
            .Where(p => p.PeriodType == period.PeriodType && p.StartDate < period.StartDate)
            .OrderByDescending(p => p.StartDate)
            .ToList();
        var comparePeriod = ResolveDashboardComparePeriod(comparePeriodId, period, compareOptions);

        var previousPeriod = await LoadPreviousPeriodSummaryAsync(
            employeeId, comparePeriod, totalScore, downgradeConfiguration, cancellationToken);

        var previousKpiScores = await LoadComparisonKpiScoresAsync(employee, comparePeriod, cancellationToken);
        if (previousKpiScores.Count > 0)
        {
            criteriaGroups = criteriaGroups
                .Select(g => g with
                {
                    KpiItems = g.KpiItems
                        .Select(k => k with { PreviousComponentScore = previousKpiScores.GetValueOrDefault(k.KpiDefinitionId) })
                        .ToList(),
                })
                .ToList();
        }
        var kpiMetThreshold = Params.EvalKpiMetThresholdPercent;
        var kpiNearThreshold = Params.EvalKpiNearThresholdPercent;
        var allKpis = criteriaGroups.SelectMany(g => g.KpiItems).ToList();
        var achievedCount = allKpis.Count(k => k.AchievementPercent.HasValue && k.AchievementPercent.Value >= kpiMetThreshold);
        var nearCount = allKpis.Count(k => k.AchievementPercent.HasValue && k.AchievementPercent.Value < kpiMetThreshold && k.AchievementPercent.Value >= kpiNearThreshold);
        var totalCriteriaCount = allKpis.Count;
        var belowCount = totalCriteriaCount - achievedCount - nearCount;
        decimal? achievedRatePercent = totalCriteriaCount > 0
            ? Math.Round((decimal)achievedCount * 100m / totalCriteriaCount, 1, MidpointRounding.AwayFromZero)
            : null;
        var criteriaSummary = new EvaluationCriteriaSummaryDto(
            achievedCount,
            nearCount,
            belowCount,
            totalCriteriaCount,
            achievedRatePercent);

        var slaSummary = await LoadEmployeeSlaSummaryAsync(employeeId, period, cancellationToken);
        var formSettings = new EvaluationFormSettingsDto(
            Params.EvalCommentMaxLength,
            kpiMetThreshold,
            kpiNearThreshold);

        // The reviewer needs evaluation:submit over the employee's department and cannot evaluate themselves or a disputed score.
        var canEdit = period.Status is PeriodStatus.Open or PeriodStatus.InReview
            && (existingEvaluation == null || existingEvaluation.Status is PerformanceEvaluationStatus.Draft or PerformanceEvaluationStatus.Calculated)
            && employee.Id != reviewer.Id
            && !hasOpenDispute
            && await IsDepartmentInScopeAsync(currentUserId, "submit", reviewer, employee.DepartmentId, cancellationToken);

        return new EvaluationFormDto(
            employeeDto,
            periodDto,
            profileDto,
            criteriaGroups,
            riskDtos,
            summaryDto,
            currentEvaluationDto,
            canEdit,
            canEdit && IsRankingLocked(period),
            pendingSubmissionCount,
            openAppealCount,
            hasOpenDispute,
            previousPeriod,
            criteriaSummary,
            slaSummary,
            formSettings,
            comparePeriod is null ? null : ToPeriodOptionDto(comparePeriod),
            compareOptions.Select(ToPeriodOptionDto).ToList());
    }

    /// <summary>
    /// The employee's score in the selected compare period, with the score gap to the current total. No compare period, or
    /// no non-draft score in it, means no comparison (null), never a zero. The stored score and the stored calibrated tier
    /// of the compare period are not recalculated (the tier is recalculated only when none was stored), so the gap may mix
    /// two scoring formulas.
    /// </summary>
    /// <summary>The KPI scores of the employee in the compared period, by KPI; empty when that period cannot be scored.</summary>
    private async Task<Dictionary<Guid, decimal?>> LoadComparisonKpiScoresAsync(
        Employee employee,
        EvaluationPeriod? comparePeriod,
        CancellationToken cancellationToken)
    {
        var scores = new Dictionary<Guid, decimal?>();
        if (comparePeriod is null)
        {
            return scores;
        }

        var profile = await FindProfileAsync(employee.JobPositionId, comparePeriod, cancellationToken);
        if (profile is null)
        {
            return scores;
        }

        var scored = await calculator.CalculateAsync(
            [new PerformanceScoreSubject(employee.Id, employee.DepartmentId, profile, new Dictionary<Guid, QualitativeScoreInputDto>())],
            comparePeriod,
            cancellationToken);
        if (scored.TryGetValue(employee.Id, out var result))
        {
            foreach (var kpi in result.Groups.SelectMany(g => g.Kpis))
            {
                scores[kpi.KpiDefinitionId] = kpi.ComponentScore;
            }
        }

        return scores;
    }

    private async Task<PreviousPeriodSummaryDto?> LoadPreviousPeriodSummaryAsync(
        Guid employeeId,
        EvaluationPeriod? comparePeriod,
        decimal? currentTotalScore,
        DowngradeConfiguration downgradeConfiguration,
        CancellationToken cancellationToken)
    {
        if (comparePeriod is null)
        {
            return null;
        }

        var previous = await db.PerformanceEvaluations
            .AsNoTracking()
            .Include(pe => pe.EvaluationPeriod)
            .Where(pe => pe.EmployeeId == employeeId
                && pe.EvaluationPeriodId == comparePeriod.Id
                && pe.TotalScore != null
                && pe.Status != PerformanceEvaluationStatus.Draft)
            .FirstOrDefaultAsync(cancellationToken);
        if (previous?.TotalScore is not { } previousScore)
        {
            return null;
        }

        // The tier stored by calibration is the final one; it is recalculated only when none was stored.
        var tier = ParseStoredComment(previous.Comment, logger).CalibrationData?.CalibratedTier;
        if (tier is null)
        {
            var previousRisks = await LoadRiskEventsByEmployeeAsync([employeeId], previous.EvaluationPeriod, cancellationToken);
            tier = TierDeterminer.DetermineTier(
                previousScore,
                previousRisks.GetValueOrDefault(employeeId),
                downgradeConfiguration);
        }

        return new PreviousPeriodSummaryDto(
            previous.EvaluationPeriod.Code,
            previousScore,
            tier,
            currentTotalScore.HasValue ? Math.Round(currentTotalScore.Value - previousScore, 2) : null);
    }

    public async Task<EvaluationResultDto> SubmitEvaluationAsync(
        SubmitEvaluationRequestDto request,
        Guid currentUserId,
        CancellationToken cancellationToken = default)
    {
        var reviewer = await ResolveEmployeeAsync(currentUserId, cancellationToken);

        // BR-02: Maker != Checker rule: Manager cannot evaluate self
        if (reviewer.Id == request.EmployeeId)
        {
            throw new BusinessRuleException(
                ErrorCodes.MakerCannotBeChecker,
                "Theo quy tắc BR-02 (Maker != Checker), cấp quản lý không được tự thực hiện đánh giá hiệu suất cho chính mình.");
        }

        var employee = await db.Employees
            .AsNoTracking()
            .Include(e => e.JobPosition)
            .FirstOrDefaultAsync(e => e.Id == request.EmployeeId, cancellationToken)
            ?? throw new NotFoundException("Nhân viên", request.EmployeeId);

        await EnsureDepartmentInScopeAsync(currentUserId, "submit", reviewer, employee.DepartmentId, cancellationToken);

        ValidateSubmitText(request, Params.EvalCommentMaxLength);

        var period = await db.EvaluationPeriods
            .AsNoTracking()
            .FirstOrDefaultAsync(p => p.Id == request.PeriodId, cancellationToken)
            ?? throw new NotFoundException("Kỳ đánh giá", request.PeriodId);

        if (period.Status is PeriodStatus.Locked or PeriodStatus.Closed)
        {
            throw new BusinessRuleException(
                ErrorCodes.Conflict,
                "Kỳ đánh giá đã khóa hoặc đóng, không thể lưu hoặc cập nhật đánh giá.", 409);
        }

        var profile = await FindProfileAsync(employee.JobPositionId, period, cancellationToken)
            ?? throw new NotFoundException("Hồ sơ đánh giá của vị trí công việc", employee.JobPosition.Id);

        var existingEvaluation = await db.PerformanceEvaluations
            .FirstOrDefaultAsync(pe => pe.EmployeeId == request.EmployeeId && pe.EvaluationPeriodId == request.PeriodId, cancellationToken);

        // BR-31: a score under dispute is frozen; re-submitting the form must not silently clear Disputed_Pending.
        if (existingEvaluation?.IsDisputedPending() == true)
        {
            throw PerformanceEvaluationExtensions.DisputePendingConflict(
                "Điểm đánh giá đang tranh chấp (Disputed_Pending) nên không thể cập nhật cho đến khi khiếu nại được xử lý hoặc rút lại.");
        }

        // Only a draft or a calculated evaluation can be saved again; one already sent for review, approved or
        // finalized is not overwritten (the form's CanEdit says the same, but a direct call bypasses it).
        if (existingEvaluation is not null
            && existingEvaluation.Status is not (PerformanceEvaluationStatus.Draft or PerformanceEvaluationStatus.Calculated))
        {
            throw new ConflictException(
                $"Đánh giá đang ở trạng thái {existingEvaluation.Status.ToEnumString()}, không thể lưu hoặc cập nhật.",
                ErrorCodes.PerformanceEvaluationInvalidState);
        }

        if (!request.IsDraft && string.IsNullOrWhiteSpace(request.Comment))
        {
            throw new ValidationException("Cần nhập nhận xét trước khi hoàn tất đánh giá.");
        }

        if (!request.IsDraft && !IsRankingLocked(period))
        {
            throw new ConflictException(
                "Chưa đến ngày chốt kỳ đánh giá nên chưa thể hoàn tất đánh giá. Hãy lưu nháp.",
                ErrorCodes.PeriodNotLockedYet);
        }

        // Qualitative groups are excluded from the evaluation form and do not affect the saved KPI total score.
        var rawScored = (await calculator.CalculateAsync(
            [new PerformanceScoreSubject(employee.Id, employee.DepartmentId, profile, new Dictionary<Guid, QualitativeScoreInputDto>())],
            period,
            cancellationToken))[employee.Id];

        var quantitativeWeighted = rawScored.QuantitativeScore;
        var quantitativeTotal = quantitativeWeighted.HasValue
            ? Math.Round(Math.Max(0m, quantitativeWeighted.Value - rawScored.RiskPenalty), PerformanceScoreCalculator.ScoreDecimals)
            : (decimal?)null;
        var scored = rawScored with
        {
            WeightedScore = quantitativeWeighted,
            TotalScore = quantitativeTotal,
        };

        if (!request.IsDraft && !scored.TotalScore.HasValue)
        {
            throw new ValidationException(
                "Hồ sơ đánh giá của vị trí chưa có nhóm tiêu chí KPI nào để chấm điểm. Hãy cấu hình hồ sơ đánh giá trước khi hoàn tất đánh giá.");
        }

        var stored = ParseStoredComment(existingEvaluation?.Comment, logger);
        var wasCalculated = existingEvaluation?.Status == PerformanceEvaluationStatus.Calculated;
        var storedComment = BuildStoredComment(
            request.Comment,
            request.CoachingPlan,
            null,
            stored.CalibrationData,
            stored.RecalibrationReason,
            stored.ApprovalComments,
            null);
        var now = DateTimeOffset.UtcNow;

        var evaluation = existingEvaluation;
        if (evaluation is null)
        {
            evaluation = new PerformanceEvaluation
            {
                Id = Guid.NewGuid(),
                EmployeeId = request.EmployeeId,
                EvaluationPeriodId = request.PeriodId,
                EvaluationProfileId = profile.Id,
            };
            await db.PerformanceEvaluations.AddAsync(evaluation, cancellationToken);
        }

        evaluation.Comment = storedComment;
        await PerformanceEvaluationService.StageAsync(db, evaluation, scored, request.IsDraft, now, cancellationToken);

        // Two reviewers saving the evaluation of the employee for this period at the same time.
        await SaveEvaluationChangesAsync(
            "Đánh giá của nhân viên trong kỳ này vừa được lưu bởi một yêu cầu khác. Hãy tải lại biểu mẫu rồi thử lại.",
            cancellationToken);

        LogEvaluationSaved(logger, request.EmployeeId, request.PeriodId, evaluation.TotalScore, evaluation.Status.ToString(), null);

        if (!request.IsDraft && !wasCalculated && evaluation.Status == PerformanceEvaluationStatus.Calculated && notifier is not null)
        {
            await notifier.TryPublishAsync(
                AutomaticNotifications.EvaluationCalculated(employee, period, reviewer),
                cancellationToken);
        }

        var calibratedTier = stored.CalibrationData?.CalibratedTier;

        var message = request.IsDraft
            ? "Bản nháp đánh giá hiệu suất đã được lưu thành công."
            : "Đánh giá hiệu suất đã được tính toán và lưu thành công.";

        return new EvaluationResultDto(
            evaluation.Id,
            request.EmployeeId,
            request.PeriodId,
            evaluation.TotalScore,
            evaluation.Status.ToEnumString(),
            calibratedTier,
            evaluation.CalculatedAt,
            message);
    }

    public async Task<IReadOnlyList<EvaluationPeriodOptionDto>> GetEvaluationPeriodsAsync(
        CancellationToken cancellationToken = default)
    {
        var periods = await db.EvaluationPeriods
            .AsNoTracking()
            .Where(p => p.PeriodType != PeriodType.Day)
            .OrderByDescending(p => p.StartDate)
            .ToListAsync(cancellationToken);

        return periods.Select(p => new EvaluationPeriodOptionDto(
            p.Id,
            p.Code,
            p.Name,
            p.StartDate,
            p.EndDate,
            p.PeriodType.ToString().ToUpperInvariant(),
            p.Status.ToString().ToUpperInvariant(),
            p.Status is PeriodStatus.Open or PeriodStatus.InReview)).ToList();
    }

    public async Task<IReadOnlyList<DepartmentEmployeeEvaluationSummaryDto>> GetDepartmentEmployeesForEvaluationAsync(
        Guid periodId,
        Guid? departmentId,
        Guid currentUserId,
        CancellationToken cancellationToken = default)
    {
        var reviewer = await ResolveEmployeeAsync(currentUserId, cancellationToken);
        var targetDeptId = departmentId ?? reviewer.DepartmentId;
        await EnsureDepartmentInScopeAsync(currentUserId, "read", reviewer, targetDeptId, cancellationToken);

        // The roster covers the target department and every department beneath it, like the employee list.
        var hierarchy = await DepartmentHierarchy.LoadAsync(db.Departments.AsNoTracking(), cancellationToken);
        var rosterDepartments = hierarchy.Nodes.ContainsKey(targetDeptId)
            ? hierarchy.Subtree(targetDeptId)
            : [targetDeptId];

        var employees = await db.Employees
            .AsNoTracking()
            .Include(e => e.Department)
            .Include(e => e.JobPosition)
            .Where(e => rosterDepartments.Contains(e.DepartmentId) && e.Status == EmployeeStatus.Active)
            .OrderBy(e => e.FullName)
            .ToListAsync(cancellationToken);

        var employeeIds = employees.Select(e => e.Id).ToList();

        var evaluations = await db.PerformanceEvaluations
            .AsNoTracking()
            .Where(pe => pe.EvaluationPeriodId == periodId && employeeIds.Contains(pe.EmployeeId))
            .ToListAsync(cancellationToken);

        var evalDict = evaluations.ToDictionary(pe => pe.EmployeeId, pe => pe);

        var period = await db.EvaluationPeriods
            .AsNoTracking()
            .FirstOrDefaultAsync(p => p.Id == periodId, cancellationToken)
            ?? throw new NotFoundException("Kỳ đánh giá", periodId);
        var risksByEmployee = await LoadRiskEventsByEmployeeAsync(employeeIds, period, cancellationToken);
        var downgradeConfiguration = await LoadDowngradeConfigurationAsync(cancellationToken);

        var employeesWithOpenAppeal = (await LoadOpenAppealEmployeesAsync(employeeIds, period, cancellationToken)).ToHashSet();

        var pendingSubmissions = await LoadPendingSubmissionCountsAsync(employeeIds, period, cancellationToken);
        var quantitativeScores = await LoadQuantitativeScoresAsync(employees, period, cancellationToken);
        var previousQuantitativeScores = await LoadPreviousQuantitativeScoresAsync(employees, period, cancellationToken);

        var periodAcceptsEvaluation = period?.Status is PeriodStatus.Open or PeriodStatus.InReview;
        var submitDepartments = periodAcceptsEvaluation
            ? await DepartmentsInSubmitScopeAsync(currentUserId, reviewer, hierarchy, cancellationToken)
            : null;

        return employees.Select(emp =>
        {
            evalDict.TryGetValue(emp.Id, out var pe);
            var status = pe != null ? pe.Status.ToEnumString() : "NOT_STARTED";
            risksByEmployee.TryGetValue(emp.Id, out var empRisks);
            var tier = pe?.TotalScore != null
                ? TierDeterminer.DetermineTier(pe.TotalScore.Value, empRisks, downgradeConfiguration)
                : null;

            decimal? qualitativeScore = null;
            if (pe is not null)
            {
                var (_, _, qualScores, _, _, _, generalQualitativeScore) = ParseStoredComment(pe.Comment, logger);
                if (generalQualitativeScore.HasValue)
                {
                    qualitativeScore = Math.Round(generalQualitativeScore.Value, 2);
                }
                else if (qualScores.Count > 0)
                {
                    qualitativeScore = Math.Round(qualScores.Values.Average(q => q.Score), 2);
                }
            }

            var quantitativeScoreChange = quantitativeScores.GetValueOrDefault(emp.Id) is { } currentQuantitative
                && previousQuantitativeScores.GetValueOrDefault(emp.Id) is { } previousQuantitative
                    ? Math.Round(currentQuantitative - previousQuantitative, 2)
                    : (decimal?)null;

            var hasOpenDispute = pe?.IsDisputedPending() == true || employeesWithOpenAppeal.Contains(emp.Id);
            var canEvaluate = periodAcceptsEvaluation
                && (submitDepartments is null || submitDepartments.Contains(emp.DepartmentId))
                && emp.Id != reviewer.Id
                && !hasOpenDispute
                && (pe is null || pe.Status is PerformanceEvaluationStatus.Draft or PerformanceEvaluationStatus.Calculated);

            return new DepartmentEmployeeEvaluationSummaryDto(
                emp.Id,
                emp.EmployeeCode,
                emp.FullName,
                emp.JobPosition?.Title ?? string.Empty,
                emp.JobPositionId,
                emp.DepartmentId,
                emp.Department?.Name ?? string.Empty,
                pe?.Id,
                pe?.TotalScore,
                status,
                tier,
                pe?.CalculatedAt,
                quantitativeScores.GetValueOrDefault(emp.Id),
                qualitativeScore,
                hasOpenDispute,
                pendingSubmissions.GetValueOrDefault(emp.Id),
                canEvaluate,
                pe?.UpdatedAt,
                quantitativeScoreChange);
        }).ToList();
    }

    /// <summary>
    /// Quantitative scores of the latest earlier period of the same type, scored by the same calculation as the current
    /// period so the two are comparable. No earlier period means no comparison (empty), never a zero.
    /// </summary>
    private async Task<Dictionary<Guid, decimal?>> LoadPreviousQuantitativeScoresAsync(
        List<Employee> employees,
        EvaluationPeriod? period,
        CancellationToken cancellationToken)
    {
        if (period is null)
        {
            return [];
        }

        var previousPeriod = await db.EvaluationPeriods
            .AsNoTracking()
            .Where(p => p.PeriodType == period.PeriodType && p.EndDate < period.StartDate)
            .OrderByDescending(p => p.EndDate)
            .FirstOrDefaultAsync(cancellationToken);

        return previousPeriod is null
            ? []
            : await LoadQuantitativeScoresAsync(employees, previousPeriod, cancellationToken);
    }

    /// <summary>The employee of every appeal still in progress against an evaluation in the period (one entry per appeal).</summary>
    private async Task<List<Guid>> LoadOpenAppealEmployeesAsync(
        List<Guid> employeeIds,
        EvaluationPeriod? period,
        CancellationToken cancellationToken)
    {
        if (period is null || employeeIds.Count == 0)
        {
            return [];
        }

        return await db.Appeals
            .AsNoTracking()
            .Where(a => employeeIds.Contains(a.EmployeeId)
                && (a.Status == AppealStatus.Open
                    || a.Status == AppealStatus.UnderReview
                    || a.Status == AppealStatus.ForwardedToBm
                    || a.Status == AppealStatus.ForwardedToQa)
                && a.PerformanceEvaluation.EvaluationPeriodId == period.Id)
            .Select(a => a.EmployeeId)
            .ToListAsync(cancellationToken);
    }

    /// <summary>Submitted or under-review result submissions of each employee that were submitted inside the period.</summary>
    private async Task<Dictionary<Guid, int>> LoadPendingSubmissionCountsAsync(
        List<Guid> employeeIds,
        EvaluationPeriod? period,
        CancellationToken cancellationToken)
    {
        if (period is null || employeeIds.Count == 0)
        {
            return [];
        }

        var inPeriod = ResultSubmissionPeriodScope.InPeriod(period.Id, period.StartDate, period.EndDate);

        var submitters = await db.ResultSubmissions
            .AsNoTracking()
            .Where(rs => employeeIds.Contains(rs.SubmitterEmployeeId)
                && (rs.Status == SubmissionStatus.Submitted || rs.Status == SubmissionStatus.UnderReview))
            .Where(inPeriod)
            .Select(rs => rs.SubmitterEmployeeId)
            .ToListAsync(cancellationToken);

        return submitters.GroupBy(id => id).ToDictionary(g => g.Key, g => g.Count());
    }

    private static DateTimeOffset StartOfBusinessDay(DateOnly date) =>
        new DateTimeOffset(date.ToDateTime(TimeOnly.MinValue), TimeProviderExtensions.BusinessUtcOffset).ToUniversalTime();

    /// <summary>
    /// Weighted mean (by profile weight) of the achievement-based score of the profile groups that own active KPIs.
    /// An employee without a profile or without a scorable KPI group has no value (N/A, never 0).
    /// </summary>
    private async Task<Dictionary<Guid, decimal?>> LoadQuantitativeScoresAsync(
        List<Employee> employees,
        EvaluationPeriod? period,
        CancellationToken cancellationToken)
    {
        var result = new Dictionary<Guid, decimal?>();
        if (period is null || employees.Count == 0)
        {
            return result;
        }

        var profilesByPosition = await LoadProfilesByPositionAsync(employees.Select(e => e.JobPositionId), period, cancellationToken);

        // Scored by the shared calculator; the qualitative scores do not take part in the quantitative score.
        var subjects = employees
            .Where(e => profilesByPosition.ContainsKey(e.JobPositionId))
            .Select(e => new PerformanceScoreSubject(
                e.Id,
                e.DepartmentId,
                profilesByPosition[e.JobPositionId],
                new Dictionary<Guid, QualitativeScoreInputDto>()))
            .ToList();

        var scored = await calculator.CalculateAsync(subjects, period, cancellationToken);
        foreach (var (employeeId, score) in scored.Where(s => s.Value.QuantitativeScore.HasValue))
        {
            result[employeeId] = score.QuantitativeScore;
        }

        return result;
    }

    private async Task<List<Guid>> RosterDepartmentIdsAsync(
        Guid departmentId,
        bool includeSubDepartments,
        CancellationToken cancellationToken)
    {
        if (!includeSubDepartments)
        {
            return [departmentId];
        }

        var hierarchy = await DepartmentHierarchy.LoadAsync(db.Departments.AsNoTracking(), cancellationToken);
        return hierarchy.Nodes.ContainsKey(departmentId)
            ? hierarchy.Subtree(departmentId)
            : [departmentId];
    }

    public async Task<CalibrationOverviewDto> GetDepartmentCalibrationAsync(
        Guid periodId,
        Guid? departmentId,
        Guid? positionId,
        Guid currentUserId,
        bool includeSubDepartments = false,
        CancellationToken cancellationToken = default)
    {
        var reviewer = await ResolveEmployeeAsync(currentUserId, cancellationToken);
        var targetDeptId = departmentId ?? reviewer.DepartmentId;
        await EnsureDepartmentInScopeAsync(currentUserId, "read", reviewer, targetDeptId, cancellationToken);

        var department = await db.Departments
            .AsNoTracking()
            .FirstOrDefaultAsync(d => d.Id == targetDeptId, cancellationToken)
            ?? throw new NotFoundException("Phòng ban", targetDeptId);

        var period = await db.EvaluationPeriods
            .AsNoTracking()
            .FirstOrDefaultAsync(p => p.Id == periodId, cancellationToken)
            ?? throw new NotFoundException("Kỳ đánh giá", periodId);

        var rosterDepartments = await RosterDepartmentIdsAsync(targetDeptId, includeSubDepartments, cancellationToken);
        var rosterDeptSet = rosterDepartments.ToHashSet();
        var dmEmployeeIds = await LoadDepartmentManagerEmployeeIdsAsync(cancellationToken);

        var periodEvaluations = await db.PerformanceEvaluations
            .AsNoTracking()
            .Where(pe => pe.EvaluationPeriodId == periodId)
            .ToListAsync(cancellationToken);
        var periodEvalEmpIds = periodEvaluations
            .Where(pe => pe.DepartmentId.HasValue && rosterDeptSet.Contains(pe.DepartmentId.Value))
            .Select(pe => pe.EmployeeId)
            .ToHashSet();

        var query = db.Employees
            .AsNoTracking()
            .Include(e => e.Department)
            .Include(e => e.JobPosition)
            .Where(e => (rosterDepartments.Contains(e.DepartmentId) && e.Status == EmployeeStatus.Active)
                || periodEvalEmpIds.Contains(e.Id));

        if (positionId.HasValue)
        {
            query = query.Where(e => e.JobPositionId == positionId.Value);
        }

        var employees = await query
            .OrderBy(e => e.FullName)
            .ToListAsync(cancellationToken);

        var employeeIds = employees.Select(e => e.Id).ToList();

        var evaluations = periodEvaluations
            .Where(pe => employeeIds.Contains(pe.EmployeeId))
            .ToList();
        var evalDict = evaluations.ToDictionary(pe => pe.EmployeeId, pe => pe);
        var profilesByPosition = await LoadProfilesByPositionAsync(employees.Select(e => e.JobPositionId), period, cancellationToken);
        var risksGroup = await LoadRiskEventsByEmployeeAsync(employeeIds, period, cancellationToken);

        var isPeriodStatic = period.Status is PeriodStatus.Locked or PeriodStatus.Closed;

        // An evaluation already sent for review or locked keeps its stored score/snapshot; every other employee is scored by the calculator.
        var disputed = evaluations.DisputedEmployeeIds();
        var toScore = isPeriodStatic
            ? []
            : employees
                .Where(e => !disputed.Contains(e.Id)
                    && profilesByPosition.ContainsKey(e.JobPositionId)
                    && !KeepsStoredScore(evalDict.GetValueOrDefault(e.Id)))
                .Select(e => new PerformanceScoreSubject(
                    e.Id,
                    e.DepartmentId,
                    profilesByPosition[e.JobPositionId],
                    ParseStoredComment(evalDict.GetValueOrDefault(e.Id)?.Comment, logger).QualitativeScores))
                .ToList();
        var scoredByEmployee = toScore.Count > 0
            ? await calculator.CalculateAsync(toScore, period, cancellationToken)
            : new Dictionary<Guid, PerformanceScoreResult>();

        var downgradeConfiguration = await LoadDowngradeConfigurationAsync(cancellationToken);
        var activePolicy = await TryLoadActiveRankingPolicyAsync(period, cancellationToken);
        var tierCriteria = await EvaluationSettingsService.LoadCriteriaAsync(db, cancellationToken);
        var focusKpiIds = EvaluationPeriodService.ParseFocusKpiIds(period.FocusKpiIds);
        var unrankedRows = new List<CalibrationEmployeeRowDto>();
        var disputedEmployeeIds = evaluations.DisputedEmployeeIds();
        var rankingInputs = new List<RankingSubjectInput>();

        foreach (var emp in employees.Where(e => !disputedEmployeeIds.Contains(e.Id)))
        {
            evalDict.TryGetValue(emp.Id, out var pe0);
            risksGroup.TryGetValue(emp.Id, out var r0);
            var (b0, s0, o0, q0, t0) = ComputeEmployeeScores(pe0, scoredByEmployee.GetValueOrDefault(emp.Id));
            rankingInputs.Add(new RankingSubjectInput(
                emp.Id,
                emp.EmployeeCode,
                emp.JobPosition?.Code ?? string.Empty,
                t0,
                t0,
                t0,
                q0,
                b0,
                s0,
                o0,
                r0?.Sum(x => RiskPenalty(x, parameters?.Value)) ?? 0m,
                RiskEvents: r0));
        }

        var dynamicMap = activePolicy is not null
            ? RankingRuleEngine.EvaluateRoster(rankingInputs, activePolicy, tierCriteria)
            : null;

        foreach (var emp in employees)
        {
            // BR-31: a score under dispute (Disputed_Pending) is hidden from the ranking, quota and bell curve.
            if (disputedEmployeeIds.Contains(emp.Id))
            {
                continue;
            }

            evalDict.TryGetValue(emp.Id, out var pe);

            risksGroup.TryGetValue(emp.Id, out var empRisks);

            var (_, coachingPlan, _, calibData, _, _, _) = ParseStoredComment(pe?.Comment, logger);

            var (businessScore, serviceQualityScore, operationsScore, qualitativeScore, totalScore) =
                ComputeEmployeeScores(pe, scoredByEmployee.GetValueOrDefault(emp.Id));

            var dynamicEval = dynamicMap?.GetValueOrDefault(emp.Id);
            // An employee whose score cannot be determined has no proposed tier (N/A), never a tier of a made-up score.
            var proposedTier = totalScore.HasValue
                ? (dynamicEval?.ProposedTier
                    ?? TierDeterminer.DetermineTier(
                        totalScore.Value,
                        empRisks,
                        downgradeConfiguration,
                        new TierMetrics(totalScore, businessScore, serviceQualityScore, operationsScore, empRisks?.Count ?? 0)))
                : null;
            var explanation = totalScore.HasValue
                ? (dynamicEval?.Explanation ?? BuildLegacyExplanation(totalScore.Value, proposedTier, empRisks, downgradeConfiguration))
                : null;
            if (focusKpiIds.Count > 0 && totalScore.HasValue)
            {
                var empScore = scoredByEmployee.GetValueOrDefault(emp.Id);
                if (empScore is null && profilesByPosition.TryGetValue(emp.JobPositionId, out var empProfile))
                {
                    var tempScores = await calculator.CalculateAsync(
                        [new PerformanceScoreSubject(emp.Id, emp.DepartmentId, empProfile, new Dictionary<Guid, QualitativeScoreInputDto>())],
                        period,
                        cancellationToken);
                    empScore = tempScores.GetValueOrDefault(emp.Id);
                }

                var focusGate = EvaluateFocusKpis(focusKpiIds, empScore, Params.EvalKpiMetThresholdPercent);
                if (IsTierAboveCap(proposedTier, focusGate.MaxAllowedTier))
                {
                    proposedTier = focusGate.MaxAllowedTier;
                    var focusNote = $"Hạ trần tối đa {focusGate.MaxAllowedTier} do chưa đạt đủ KPI trọng tâm kỳ ({focusGate.MetCount}/{focusGate.TotalCount})";
                    explanation = [.. (explanation ?? []), focusNote];
                }
            }
            var calibratedTier = calibData?.CalibratedTier ?? proposedTier;
            var isAdjusted = !string.Equals(calibratedTier, proposedTier, StringComparison.OrdinalIgnoreCase);
            var coachingFlag = calibData?.CoachingFlag
                ?? (dynamicEval?.CoachingFlag == true || !string.IsNullOrWhiteSpace(coachingPlan) || proposedTier is "C" or "D");

            string? disciplinaryFlag = dynamicEval?.WarningLabel;
            if (disciplinaryFlag is null && empRisks is { Count: > 0 })
            {
                if (empRisks.Any(r => r.Severity == RiskEventSeverity.Critical))
                {
                    disciplinaryFlag = "Vi phạm nghiêm trọng (hạ bậc)";
                }
                else if (empRisks.Any(r => r.Severity == RiskEventSeverity.High))
                {
                    var highPen = MapRiskPenalty(RiskEventSeverity.High, parameters?.Value);
                    disciplinaryFlag = $"Cảnh cáo mức cao (-{highPen:0.#}đ)";
                }
                else
                {
                    var penalty = empRisks.Sum(r => RiskPenalty(r, parameters?.Value));
                    disciplinaryFlag = $"Trừ điểm rủi ro (-{penalty:0.#}đ)";
                }
            }

            var evalStatus = pe != null ? pe.Status.ToEnumString() : "NOT_STARTED";

            var empRiskPenalty = empRisks is { Count: > 0 } ? empRisks.Sum(r => RiskPenalty(r, parameters?.Value)) : 0m;

            unrankedRows.Add(new CalibrationEmployeeRowDto(
                emp.Id,
                emp.EmployeeCode,
                emp.FullName,
                emp.JobPositionId,
                emp.JobPosition?.Title ?? string.Empty,
                emp.DepartmentId,
                emp.Department?.Name ?? string.Empty,
                businessScore,
                serviceQualityScore,
                operationsScore,
                qualitativeScore,
                totalScore,
                dynamicEval?.Rank ?? 0,
                proposedTier,
                calibratedTier,
                isAdjusted,
                calibData?.Reason,
                coachingFlag,
                disciplinaryFlag,
                evalStatus,
                pe?.Id,
                pe?.CalculatedAt,
                explanation,
                RiskPenalty: empRiskPenalty,
                IsOnPip: emp.IsOnPip,
                IsDepartmentManager: IsDepartmentManager(emp, dmEmployeeIds),
                NumbersPublishedAt: pe?.NumbersPublishedAt));
        }

        List<CalibrationEmployeeRowDto> rankedRoster;
        if (dynamicMap is not null)
        {
            rankedRoster = unrankedRows
                .OrderBy(r => r.TotalScore.HasValue ? 0 : 1)
                .ThenBy(r => r.Rank ?? int.MaxValue)
                .ThenBy(r => r.EmployeeCode, StringComparer.OrdinalIgnoreCase)
                .Select(r => r.TotalScore.HasValue ? r : r with { Rank = null })
                .ToList();
        }
        else
        {
            // BR-34: Default sort when no dynamic policy row is stored
            var sortedRows = unrankedRows
                .OrderByDescending(r => r.TotalScore)
                .ThenByDescending(r => r.BusinessScore)
                .ThenByDescending(r => r.ServiceQualityScore)
                .ThenBy(r => r.EmployeeCode)
                .ToList();

            var rank = 0;
            rankedRoster = sortedRows
                .Select(row => row with { Rank = row.TotalScore.HasValue ? ++rank : null })
                .ToList();
        }

        var quota = ComputeCalibrationQuota(rankedRoster, Params.TierAQuotaPercent);
        var bellCurve = ComputeGaussianBellCurve(rankedRoster, Params);

        var deptDto = new CalibrationDepartmentDto(
            department.Id,
            department.Code,
            department.Name,
            reviewer.FullName);

        var periodDto = new EvaluationPeriodDto(
            period.Id,
            period.Code,
            period.Name,
            period.StartDate,
            period.EndDate,
            period.PeriodType.ToString().ToUpperInvariant(),
            period.Status.ToString().ToUpperInvariant());

        string overallStatus = "NOT_STARTED";
        if (rankedRoster.Count > 0)
        {
            if (rankedRoster.All(r => r.EvaluationStatus == "FINAL"))
            {
                overallStatus = "FINAL";
            }
            else if (rankedRoster.Any(r => r.EvaluationStatus == "SUBMITTED"))
            {
                overallStatus = "SUBMITTED";
            }
            else if (rankedRoster.Any(r => r.EvaluationStatus == "CALCULATED"))
            {
                overallStatus = "CALCULATED";
            }
        }

        var canSubmit = period.Status is PeriodStatus.Open or PeriodStatus.InReview
            && overallStatus is not "FINAL";

        var departmentFocusKpis = await ResolveDepartmentFocusKpisAsync(
            period,
            deptDto.Id,
            rosterDepartments.ToList(),
            employeeIds,
            cancellationToken);

        return new CalibrationOverviewDto(
            deptDto,
            periodDto,
            quota,
            bellCurve,
            rankedRoster,
            canSubmit,
            overallStatus,
            disputedEmployeeIds.Count,
            departmentFocusKpis,
            isPeriodStatic);
    }

    public async Task<CalibrationSubmitResultDto> SubmitDepartmentCalibrationAsync(
        SubmitCalibrationRequestDto request,
        Guid currentUserId,
        CancellationToken cancellationToken = default)
        => await SubmitDepartmentCalibrationAsync(request, currentUserId, enforceTierAQuota: true, includeSubDepartments: false, cancellationToken: cancellationToken);

    public async Task<CalibrationSubmitResultDto> SaveBranchCalibrationAdjustmentsAsync(
        SubmitCalibrationRequestDto request,
        Guid currentUserId,
        CancellationToken cancellationToken = default)
        => await SubmitDepartmentCalibrationAsync(
            request with { IsDraft = false },
            currentUserId,
            enforceTierAQuota: false,
            includeSubDepartments: true,
            scopeAction: "finalize",
            isBranchAdjustment: true,
            cancellationToken: cancellationToken);

    /// <summary>
    /// The ranking board applies the branch-wide tier ratio policy instead of hard slot quotas,
    /// so it saves through this path with <paramref name="enforceTierAQuota"/> set to false. It also covers the
    /// sub-departments (teams) it displays, so <paramref name="includeSubDepartments"/> follows the same roster.
    /// </summary>
    internal async Task<CalibrationSubmitResultDto> SubmitDepartmentCalibrationAsync(
        SubmitCalibrationRequestDto request,
        Guid currentUserId,
        bool enforceTierAQuota,
        bool includeSubDepartments,
        CancellationToken cancellationToken,
        string scopeAction = "calibrate",
        bool isBranchAdjustment = false,
        bool excludeDepartmentManagers = false)
    {
        var reviewer = await ResolveEmployeeAsync(currentUserId, cancellationToken);
        await EnsureDepartmentInScopeAsync(currentUserId, scopeAction, reviewer, request.DepartmentId, cancellationToken);

        EnsureNoMarkerSyntax(request.Notes, "Notes");

        var period = await db.EvaluationPeriods
            .FirstOrDefaultAsync(p => p.Id == request.PeriodId, cancellationToken)
            ?? throw new NotFoundException("Kỳ đánh giá", request.PeriodId);

        if (period.Status is PeriodStatus.Locked or PeriodStatus.Closed)
        {
            throw new BusinessRuleException(
                ErrorCodes.Conflict,
                "Kỳ đánh giá đã khóa hoặc đóng, không thể lưu hoặc điều chỉnh hiệu chuẩn.", 409);
        }

        var department = await db.Departments
            .AsNoTracking()
            .FirstOrDefaultAsync(d => d.Id == request.DepartmentId, cancellationToken)
            ?? throw new NotFoundException("Phòng ban", request.DepartmentId);

        if (!request.IsDraft)
        {
            var hierarchy = await DepartmentHierarchy.LoadAsync(db.Departments.AsNoTracking(), cancellationToken);
            hierarchy.Nodes.TryGetValue(reviewer.DepartmentId, out var reviewerNode);
            if (department.LevelType == DepartmentLevelType.Team || reviewerNode?.Level == DepartmentLevelType.Team)
            {
                throw new BusinessRuleException(
                    ErrorCodes.Conflict,
                    "Cấp nhóm (Team Lead) chỉ được phép lưu bản ghi đề xuất hiệu chuẩn (nháp) cho Trưởng phòng xem xét, không được gửi trực tiếp lên Giám đốc chi nhánh.",
                    409);
            }
        }

        var dmEmployeeIds = excludeDepartmentManagers ? await LoadDepartmentManagerEmployeeIdsAsync(cancellationToken) : new HashSet<Guid>();
        var rosterDepartments = await RosterDepartmentIdsAsync(request.DepartmentId, includeSubDepartments, cancellationToken);
        var employees = await db.Employees
            .AsNoTracking()
            .Include(e => e.JobPosition)
            .Where(e => rosterDepartments.Contains(e.DepartmentId) && e.Status == EmployeeStatus.Active)
            .ToListAsync(cancellationToken);

        var employeeMap = employees.ToDictionary(e => e.Id, e => e);
        var profilesByPosition = await LoadProfilesByPositionAsync(employees.Select(e => e.JobPositionId), period, cancellationToken);
        var periodEmployeeIds = employees.Select(e => e.Id).ToList();
        var existingEvaluations = await db.PerformanceEvaluations
            .Where(pe => pe.EvaluationPeriodId == request.PeriodId && periodEmployeeIds.Contains(pe.EmployeeId))
            .ToListAsync(cancellationToken);

        if (isBranchAdjustment)
        {
            var branchDmIds = await LoadDepartmentManagerEmployeeIdsAsync(cancellationToken);
            var subordinateIds = employees
                .Where(e => !IsDepartmentManager(e, branchDmIds) && !e.IsOnPip)
                .Select(e => e.Id)
                .ToHashSet();
            var hasSubmittedSubordinates = subordinateIds.Count > 0
                && existingEvaluations.Any(pe =>
                    subordinateIds.Contains(pe.EmployeeId)
                    && pe.Status is PerformanceEvaluationStatus.Submitted or PerformanceEvaluationStatus.Final);
            if (subordinateIds.Count > 0 && !hasSubmittedSubordinates)
            {
                throw new BusinessRuleException(
                    ErrorCodes.Conflict,
                    "Phòng ban chưa được Trưởng phòng gửi đề xuất xếp hạng lên Giám đốc chi nhánh.",
                    409);
            }
        }

        // BR-31: a score under dispute (Disputed_Pending) is outside the ranking, so it neither counts toward the
        // quota base nor accepts calibration until the dispute ends.
        var disputedEmployeeIds = existingEvaluations.DisputedEmployeeIds();

        var tierAQuotaPct = Params.TierAQuotaPercent;
        var totalEmployees = employees.Count(e => !disputedEmployeeIds.Contains(e.Id) && !e.IsOnPip);
        var maxTierAQuota = totalEmployees > 0 ? Math.Max(1, (int)Math.Ceiling(totalEmployees * (tierAQuotaPct / 100m))) : 0;

        var adjustmentMap = (request.Adjustments ?? new())
            .Where(a => !disputedEmployeeIds.Contains(a.EmployeeId))
            .GroupBy(a => a.EmployeeId)
            .ToDictionary(g => g.Key, g => g.Last());

        // A tier outside the active scale would be stored as is and later read back as a ranking tier.
        var knownTiers = (await TryLoadActiveRankingPolicyAsync(period, cancellationToken))?.Tiers.Select(t => t.TierCode).ToList()
            ?? (await LoadDowngradeConfigurationAsync(cancellationToken)).Tiers.Select(t => t.TierCode).ToList();
        var unknownTiers = adjustmentMap.Values
            .Select(a => a.CalibratedTier)
            .Where(t => !knownTiers.Contains(t ?? string.Empty, StringComparer.OrdinalIgnoreCase))
            .Distinct()
            .ToList();
        if (unknownTiers.Count > 0)
        {
            throw new ValidationException(
                $"Tier không hợp lệ: {string.Join(", ", unknownTiers.Select(t => t ?? "(trống)"))}. Tier hợp lệ: {string.Join(", ", knownTiers)}.");
        }

        // Focus KPIs restrict the system suggestion only; DM may still manually override to A1/A2 with an adjustment reason.
        var tierACount = adjustmentMap.Values.Count(a => a.CalibratedTier is "A1" or "A2" or "A3");

        // BR-37: Quota validation when submitting to executive
        if (!request.IsDraft && enforceTierAQuota)
        {
            if (tierACount > maxTierAQuota)
            {
                var percent = totalEmployees > 0 ? Math.Round(tierACount * 100m / totalEmployees, 1) : 0m;
                throw new BusinessRuleException(
                    ErrorCodes.TierAQuotaExceeded,
                    $"Tỷ lệ xếp loại Tier A ({tierACount}/{totalEmployees} = {percent}%) vượt quá hạn ngạch cho phép tối đa ({maxTierAQuota} suất, tương đương {tierAQuotaPct:0.#}%). Vui lòng điều chỉnh lại trước khi trình duyệt.");
            }
        }

        var evalDict = existingEvaluations.ToDictionary(pe => pe.EmployeeId, pe => pe);
        var now = DateTimeOffset.UtcNow;
        var targetStatus = request.IsDraft
            ? PerformanceEvaluationStatus.Calculated
            : PerformanceEvaluationStatus.Submitted;

        // An employee without an evaluation gets one scored by the shared calculator, like a form save. Without a profile
        // there is nothing to score, so the request is refused before anything is changed.
        var withoutEvaluation = adjustmentMap.Keys
            .Where(id => employeeMap.ContainsKey(id) && !evalDict.ContainsKey(id))
            .Select(id => employeeMap[id])
            .ToList();
        var withoutProfile = withoutEvaluation.Where(e => !profilesByPosition.ContainsKey(e.JobPositionId)).ToList();
        if (withoutProfile.Count > 0)
        {
            throw new ValidationException(
                $"Không thể hiệu chuẩn cho nhân viên chưa có đánh giá và chưa có hồ sơ đánh giá của vị trí: {string.Join(", ", withoutProfile.Select(e => e.EmployeeCode))}.");
        }

        var scoredNew = await calculator.CalculateAsync(
            withoutEvaluation
                .Select(e => new PerformanceScoreSubject(
                    e.Id,
                    e.DepartmentId,
                    profilesByPosition[e.JobPositionId],
                    new Dictionary<Guid, QualitativeScoreInputDto>()))
                .ToList(),
            period,
            cancellationToken);
        var withoutScore = withoutEvaluation.Where(e => !scoredNew[e.Id].TotalScore.HasValue).ToList();
        if (withoutScore.Count > 0)
        {
            throw new ValidationException(
                $"Không xác định được điểm của nhân viên chưa có đánh giá: {string.Join(", ", withoutScore.Select(e => e.EmployeeCode))}.");
        }

        foreach (var (empId, adj) in adjustmentMap)
        {
            if (!employeeMap.TryGetValue(empId, out var emp))
            {
                continue;
            }

            var calibData = new InternalCalibrationData(
                adj.CalibratedTier,
                adj.Reason,
                adj.CoachingFlag);

            if (evalDict.TryGetValue(empId, out var existingPe))
            {
                if (!isBranchAdjustment && existingPe.Status == PerformanceEvaluationStatus.Final)
                {
                    throw new ConflictException(
                        "Đánh giá đã ở trạng thái Final, chỉ Giám đốc chi nhánh mới được chỉnh sửa trước khi đóng kỳ.",
                        ErrorCodes.PerformanceEvaluationInvalidState);
                }

                // Only the calibration marker is owned here; every other stored part is preserved as is.
                var (existingText, _, _, _, _, _, _) = ParseStoredComment(existingPe.Comment, logger);
                var baseComment = existingText is null && !string.IsNullOrWhiteSpace(request.Notes)
                    ? $"{request.Notes.Trim()}\n\n{existingPe.Comment}"
                    : existingPe.Comment;
                existingPe.Comment = SetStoredMarker(
                    baseComment,
                    CalibrationMarkerRegex(),
                    "CALIBRATION_JSON",
                    JsonSerializer.Serialize(calibData, JsonOptions));
                if (existingPe.Status != PerformanceEvaluationStatus.Final)
                {
                    existingPe.Status = targetStatus;
                }
                if (isBranchAdjustment || existingPe.Status == PerformanceEvaluationStatus.Final)
                {
                    existingPe.FinalTier = adj.CalibratedTier;
                }
                existingPe.DepartmentId ??= emp.DepartmentId;
                existingPe.UpdatedAt = now;
            }
            else
            {
                var newComment = BuildStoredComment(
                    request.Notes,
                    adj.CoachingFlag ? "Cần kèm cặp sau hiệu chuẩn xếp loại" : null,
                    null,
                    calibData,
                    null,
                    null);

                var newPe = new PerformanceEvaluation
                {
                    Id = Guid.NewGuid(),
                    EmployeeId = empId,
                    EvaluationPeriodId = request.PeriodId,
                    EvaluationProfileId = profilesByPosition[emp.JobPositionId].Id,
                    DepartmentId = emp.DepartmentId,
                    FinalTier = isBranchAdjustment ? adj.CalibratedTier : null,
                    Comment = newComment,
                };
                await db.PerformanceEvaluations.AddAsync(newPe, cancellationToken);

                // Stores the calculated score and its KPI rows; the calibration status replaces the one it picks.
                await PerformanceEvaluationService.StageAsync(db, newPe, scoredNew[empId], isDraft: true, now, cancellationToken);
                newPe.Status = targetStatus;
            }
        }

        // If submitting to executive, move subordinate calculated evaluations to Submitted (keep DM at Calculated if excluded)
        if (!request.IsDraft && !isBranchAdjustment)
        {
            foreach (var pe in existingEvaluations)
            {
                if (excludeDepartmentManagers && employeeMap.TryGetValue(pe.EmployeeId, out var emp) && IsDepartmentManager(emp, dmEmployeeIds))
                {
                    continue;
                }

                if (pe.Status is PerformanceEvaluationStatus.Calculated or PerformanceEvaluationStatus.Draft)
                {
                    pe.Status = PerformanceEvaluationStatus.Submitted;
                    pe.UpdatedAt = now;
                }
            }
        }

        await SaveEvaluationChangesAsync(
            "Bảng hiệu chuẩn của phòng ban vừa được lưu bởi một yêu cầu khác. Hãy tải lại bảng hiệu chuẩn rồi thử lại.",
            cancellationToken);

        LogCalibrationSubmitted(logger, request.DepartmentId, request.PeriodId, adjustmentMap.Count, null);
        if (!request.IsDraft && !isBranchAdjustment && notifier is not null)
        {
            var branchManagerIds = await NotificationRecipients.ActiveBranchManagersAsync(db, cancellationToken);
            if (reviewer.ManagerId is { } reviewerManagerId && !branchManagerIds.Contains(reviewerManagerId))
            {
                branchManagerIds.Add(reviewerManagerId);
            }

            await notifier.TryPublishAsync(
                AutomaticNotifications.CalibrationSubmitted(department, period, reviewer, branchManagerIds),
                cancellationToken);
        }

        var statusString = targetStatus.ToString().ToUpperInvariant();
        var message = request.IsDraft
            ? "Đã lưu bản nháp điều chỉnh hiệu chuẩn thứ hạng thành công."
            : "Đã lưu và trình duyệt bảng hiệu chuẩn thứ hạng phòng ban lên Ban Giám đốc thành công.";

        return new CalibrationSubmitResultDto(
            request.DepartmentId,
            request.PeriodId,
            statusString,
            adjustmentMap.Count,
            tierACount,
            tierACount <= maxTierAQuota,
            now,
            message);
    }

    public async Task<BranchApprovalOverviewDto> GetBranchApprovalOverviewAsync(
        Guid periodId,
        Guid currentUserId,
        CancellationToken cancellationToken = default)
    {
        var reviewer = await ResolveEmployeeAsync(currentUserId, cancellationToken);

        var period = await db.EvaluationPeriods
            .AsNoTracking()
            .FirstOrDefaultAsync(p => p.Id == periodId, cancellationToken)
            ?? throw new NotFoundException("Kỳ đánh giá", periodId);

        var hierarchy = await DepartmentHierarchy.LoadAsync(db.Departments.AsNoTracking(), cancellationToken);
        var branchDeptIds = hierarchy.Subtree(reviewer.DepartmentId);

        var departments = await db.Departments
            .AsNoTracking()
            .Where(d => d.Status == RecordStatus.Active && d.LevelType == DepartmentLevelType.Department && branchDeptIds.Contains(d.Id))
            .OrderBy(d => d.Name)
            .ToListAsync(cancellationToken);

        var deptSubtreeMap = departments.ToDictionary(
            d => d.Id,
            d => hierarchy.Nodes.ContainsKey(d.Id) ? hierarchy.Subtree(d.Id) : (IReadOnlyCollection<Guid>)[d.Id]);

        var allSubtreeDeptIds = deptSubtreeMap.Values.SelectMany(x => x).Distinct().ToList();

        var employees = await db.Employees
            .AsNoTracking()
            .Include(e => e.JobPosition)
            .Where(e => allSubtreeDeptIds.Contains(e.DepartmentId) && e.Status == EmployeeStatus.Active)
            .ToListAsync(cancellationToken);

        var dmRoleEmpIds = await LoadDepartmentManagerEmployeeIdsAsync(cancellationToken);
        var allEmpIds = employees.Select(e => e.Id).ToList();

        var evaluations = await db.PerformanceEvaluations
            .AsNoTracking()
            .Where(pe => pe.EvaluationPeriodId == periodId && allEmpIds.Contains(pe.EmployeeId))
            .ToListAsync(cancellationToken);

        var evalEmpMap = evaluations.GroupBy(pe => pe.EmployeeId)
            .ToDictionary(g => g.Key, g => g.First());
        var disputedEmployeeIds = evaluations.DisputedEmployeeIds();

        var risksByEmployee = await LoadRiskEventsByEmployeeAsync(allEmpIds, period, cancellationToken);
        var downgradeConfiguration = await LoadDowngradeConfigurationAsync(cancellationToken);

        var deptSummaries = new List<DepartmentApprovalSummaryDto>();

        foreach (var dept in departments)
        {
            var subtreeDeptIds = deptSubtreeMap[dept.Id];
            var deptEmps = employees.Where(e => subtreeDeptIds.Contains(e.DepartmentId)).ToList();

            // BR-31: scores under dispute (Disputed_Pending) are hidden from ranking, averages and tier counts.
            var activeDeptEmps = deptEmps.Where(e => !disputedEmployeeIds.Contains(e.Id)).ToList();
            var subordinateDeptEmps = activeDeptEmps.Where(e => !IsDepartmentManager(e, dmRoleEmpIds)).ToList();
            var rankingDeptEmps = subordinateDeptEmps.Count > 0 ? subordinateDeptEmps : activeDeptEmps;

            var totalDeptEmps = rankingDeptEmps.Count(e => !e.IsOnPip);
            var deptEvaluations = rankingDeptEmps
                .Where(e => evalEmpMap.ContainsKey(e.Id))
                .Select(e => evalEmpMap[e.Id])
                .ToList();

            var evaluatedCount = deptEvaluations.Count(pe => pe.Status != PerformanceEvaluationStatus.Draft);

            decimal avgScore = 0m;
            var scores = deptEvaluations
                .Where(pe => pe.TotalScore.HasValue)
                .Select(pe => pe.TotalScore!.Value)
                .ToList();

            if (scores.Count > 0)
            {
                avgScore = Math.Round(scores.Average(), 1);
            }

            int tierA = 0;
            int tierA1 = 0;
            int tierA2 = 0;
            int tierA3 = 0;
            int tierB = 0;
            int tierC = 0;
            int tierD = 0;
            string? reviewerComment = null;
            DateTimeOffset? latestSubmit = null;

            foreach (var pe in deptEvaluations)
            {
                var (_, _, _, calib, recalibReason, _, _) = ParseStoredComment(pe.Comment, logger);
                if (recalibReason != null)
                {
                    reviewerComment = recalibReason;
                }

                if (pe.UpdatedAt > (latestSubmit ?? DateTimeOffset.MinValue))
                {
                    latestSubmit = pe.UpdatedAt;
                }

                risksByEmployee.TryGetValue(pe.EmployeeId, out var empRisks);
                var tier = calib?.CalibratedTier
                    ?? (pe.TotalScore.HasValue
                        ? TierDeterminer.DetermineTier(pe.TotalScore.Value, empRisks, downgradeConfiguration)
                        : "B");
                if (tier == "A1") { tierA++; tierA1++; }
                else if (tier == "A2") { tierA++; tierA2++; }
                else if (tier == "A3") { tierA++; tierA3++; }
                else if (tier == "B") tierB++;
                else if (tier == "C") tierC++;
                else tierD++;
            }

            var tierAQuotaPct = Params.TierAQuotaPercent;
            var tierAPercent = totalDeptEmps > 0 ? Math.Round(tierA * 100m / totalDeptEmps, 1) : 0m;
            var maxDeptA = totalDeptEmps > 0 ? Math.Max(1, (int)Math.Ceiling(totalDeptEmps * (tierAQuotaPct / 100m))) : 0;
            var isCompliant = tierA <= maxDeptA;

            string status = "NOT_STARTED";
            if (deptEvaluations.Count > 0)
            {
                if (deptEvaluations.All(pe => pe.Status == PerformanceEvaluationStatus.Final))
                {
                    status = "FINAL";
                }
                else if (deptEvaluations.Any(pe => pe.Status == PerformanceEvaluationStatus.Submitted))
                {
                    status = "IN_REVIEW";
                }
                else if (deptEvaluations.Any(pe => pe.Status == PerformanceEvaluationStatus.Calculated))
                {
                    status = "IN_PROGRESS";
                }
            }

            deptSummaries.Add(new DepartmentApprovalSummaryDto(
                dept.Id,
                dept.Code,
                dept.Name,
                ResolveDepartmentManagerName(activeDeptEmps),
                totalDeptEmps,
                evaluatedCount,
                status,
                avgScore,
                tierA,
                tierAPercent,
                tierB,
                tierC,
                tierD,
                isCompliant,
                reviewerComment,
                latestSubmit,
                tierA1,
                tierA2,
                tierA3,
                deptEvaluations.Select(pe => pe.DepartmentDeviationReason).FirstOrDefault(r => !string.IsNullOrWhiteSpace(r)),
                null));
        }

        var ratioPolicy = DeserializePeriodRatioConfig(period, Params);
        if (ratioPolicy.PublishedAt.HasValue)
        {
            for (var i = 0; i < deptSummaries.Count; i++)
            {
                var d = deptSummaries[i];
                var dEmps = d.TotalEmployees > 0 ? d.TotalEmployees : d.EvaluatedEmployees;
                if (dEmps <= 0) continue;
                var deptActual = new PeriodTierRatioSetDto(
                    Math.Round(d.TierA1Count * 100m / dEmps, 1, MidpointRounding.AwayFromZero),
                    Math.Round(d.TierA2Count * 100m / dEmps, 1, MidpointRounding.AwayFromZero),
                    Math.Round(d.TierA3Count * 100m / dEmps, 1, MidpointRounding.AwayFromZero),
                    Math.Round(d.TierBCount * 100m / dEmps, 1, MidpointRounding.AwayFromZero),
                    Math.Round((d.TierCCount + d.TierDCount) * 100m / dEmps, 1, MidpointRounding.AwayFromZero));
                var exceeded = ComputeExceededTierATargets(deptActual, ratioPolicy.ConfiguredRatios, ratioPolicy.DeviationTolerancePercent);
                if (exceeded.Count > 0)
                {
                    deptSummaries[i] = d with { ExceededRatioTiers = exceeded };
                }
            }
        }

        var branchQuotaPct = Params.TierAQuotaPercent;
        var disputedPendingCount = disputedEmployeeIds.Count;
        var nonDisputedEmployees = employees.Where(e => !disputedEmployeeIds.Contains(e.Id)).ToList();
        var branchDms = nonDisputedEmployees.Where(e => IsDepartmentManager(e, dmRoleEmpIds)).ToList();
        var branchStaff = nonDisputedEmployees.Where(e => !IsDepartmentManager(e, dmRoleEmpIds)).ToList();

        var totalDmEmployees = branchDms.Count;
        var totalStaffEmployees = branchStaff.Count > 0
            ? branchStaff.Count(e => !e.IsOnPip)
            : nonDisputedEmployees.Count(e => !e.IsOnPip);
        var totalBranchEmployees = totalStaffEmployees;
        var totalBranchEvaluated = deptSummaries.Sum(d => d.EvaluatedEmployees);
        var totalTierACount = deptSummaries.Sum(d => d.TierACount);
        var totalA1 = deptSummaries.Sum(d => d.TierA1Count);
        var totalA2 = deptSummaries.Sum(d => d.TierA2Count);
        var totalA3 = deptSummaries.Sum(d => d.TierA3Count);
        var branchTierAPercent = totalBranchEmployees > 0 ? Math.Round(totalTierACount * 100m / totalBranchEmployees, 1) : 0m;
        var maxBranchA = totalBranchEmployees > 0 ? Math.Max(1, (int)Math.Ceiling(totalBranchEmployees * (branchQuotaPct / 100m))) : 0;
        var isBranchCompliant = totalTierACount <= maxBranchA;

        var rankedDmCount = branchDms.Count(dm =>
            evalEmpMap.TryGetValue(dm.Id, out var dpe)
            && dpe.Status != PerformanceEvaluationStatus.Draft
            && (!string.IsNullOrWhiteSpace(dpe.FinalTier)
                || !string.IsNullOrWhiteSpace(ParseStoredComment(dpe.Comment, logger).CalibrationData?.CalibratedTier)));

        var periodDto = new EvaluationPeriodDto(
            period.Id,
            period.Code,
            period.Name,
            period.StartDate,
            period.EndDate,
            period.PeriodType.ToString().ToUpperInvariant(),
            period.Status.ToString().ToUpperInvariant());

        var allPeriodEvaluations = await db.PerformanceEvaluations
            .AsNoTracking()
            .Where(pe => pe.EvaluationPeriodId == periodId)
            .ToListAsync(cancellationToken);

        var subordinateNotSubmittedCount = allPeriodEvaluations.Count(pe =>
            !dmRoleEmpIds.Contains(pe.EmployeeId)
            && pe.Status is PerformanceEvaluationStatus.Draft or PerformanceEvaluationStatus.Calculated);
        var notFinalCount = allPeriodEvaluations.Count(pe => pe.Status != PerformanceEvaluationStatus.Final);

        var publishBlockers = new List<string>();
        var closeBlockers = new List<string>();
        var isStaticSnapshot = period.Status is PeriodStatus.Locked or PeriodStatus.Closed;

        if (isStaticSnapshot)
        {
            publishBlockers.Add("Kỳ đánh giá đã khóa cứng hoặc đóng.");
            closeBlockers.Add("Kỳ đánh giá đã khóa cứng hoặc đóng.");
        }
        else
        {
            if (disputedPendingCount > 0)
            {
                var msg = $"Còn {disputedPendingCount} khiếu nại điểm đang chờ xử lý (Disputed_Pending).";
                publishBlockers.Add(msg);
                closeBlockers.Add(msg);
            }

            var unsubmittedDepts = deptSummaries.Where(d => d.Status is not ("IN_REVIEW" or "FINAL")).ToList();
            if (unsubmittedDepts.Count > 0)
            {
                var names = string.Join(", ", unsubmittedDepts.Select(d => d.DepartmentName));
                publishBlockers.Add($"Còn {unsubmittedDepts.Count} phòng ban chưa gửi đề xuất xếp hạng: {names}.");
            }

            if (subordinateNotSubmittedCount > 0)
            {
                publishBlockers.Add($"Còn {subordinateNotSubmittedCount} nhân viên chưa được Trưởng phòng gửi đề xuất.");
            }

            if (totalDmEmployees > 0 && rankedDmCount < totalDmEmployees)
            {
                publishBlockers.Add($"Còn {totalDmEmployees - rankedDmCount}/{totalDmEmployees} Trưởng phòng chưa được Giám đốc chi nhánh xếp hạng.");
            }

            if (maxBranchA > 0 && totalTierACount > maxBranchA)
            {
                publishBlockers.Add($"Tổng hạng A nhân viên ({totalTierACount}) vượt trần {branchQuotaPct}% chi nhánh (tối đa {maxBranchA} slot trên {totalStaffEmployees} NV).");
            }

            if (ratioPolicy.PublishedAt.HasValue && totalBranchEmployees > 0)
            {
                var actualBranchRatios = new PeriodTierRatioSetDto(
                    Math.Round(totalA1 * 100m / totalBranchEmployees, 1, MidpointRounding.AwayFromZero),
                    Math.Round(totalA2 * 100m / totalBranchEmployees, 1, MidpointRounding.AwayFromZero),
                    Math.Round(totalA3 * 100m / totalBranchEmployees, 1, MidpointRounding.AwayFromZero),
                    0m,
                    0m);
                var branchExceeded = ComputeExceededTierATargets(
                    actualBranchRatios,
                    ratioPolicy.ConfiguredRatios,
                    ratioPolicy.DeviationTolerancePercent);
                if (branchExceeded.Count > 0)
                {
                    publishBlockers.Add(
                        $"Tỉ lệ thực tế toàn chi nhánh ({string.Join(", ", branchExceeded)}) vượt quá tỷ lệ chuẩn + ngưỡng chênh lệch ({ratioPolicy.DeviationTolerancePercent}%). Hãy hiệu chuẩn hoặc cập nhật lại tỷ lệ.");
                }
            }

            if (allPeriodEvaluations.Count == 0)
            {
                publishBlockers.Add("Chưa có dữ liệu đánh giá nào trong kỳ.");
                closeBlockers.Add("Chưa có dữ liệu đánh giá nào trong kỳ.");
            }
            else if (notFinalCount > 0)
            {
                closeBlockers.Add($"Còn {notFinalCount} đánh giá chưa ở trạng thái FINAL. Cần bấm Publish toàn kỳ sang FINAL trước khi Đóng kỳ (Khóa cứng).");
            }
        }

        var isPublished = allPeriodEvaluations.Count > 0 && notFinalCount == 0;
        var canPublish = !isStaticSnapshot && publishBlockers.Count == 0 && deptSummaries.Count > 0;
        var canClosePeriod = !isStaticSnapshot && closeBlockers.Count == 0 && isPublished;

        return new BranchApprovalOverviewDto(
            periodDto,
            totalBranchEmployees,
            totalBranchEvaluated,
            totalTierACount,
            branchTierAPercent,
            branchQuotaPct,
            isBranchCompliant,
            canClosePeriod,
            deptSummaries,
            disputedPendingCount,
            Params.TierBTargetPercent,
            Params.TierCTargetPercent,
            isPublished,
            isStaticSnapshot,
            totalStaffEmployees,
            totalDmEmployees,
            rankedDmCount,
            canPublish,
            canClosePeriod,
            publishBlockers,
            closeBlockers);
    }

    public async Task<CalibrationDecisionResultDto> RejectDepartmentCalibrationAsync(
        Guid departmentId,
        RejectCalibrationRequestDto request,
        Guid currentUserId,
        CancellationToken cancellationToken = default)
    {
        var reviewer = await ResolveEmployeeAsync(currentUserId, cancellationToken);
        await EnsureDepartmentInScopeAsync(currentUserId, "finalize", reviewer, departmentId, cancellationToken);

        EnsureNoMarkerSyntax(request.Reason, "Reason");

        var period = await db.EvaluationPeriods
            .AsNoTracking()
            .FirstOrDefaultAsync(p => p.Id == request.PeriodId, cancellationToken)
            ?? throw new NotFoundException("Kỳ đánh giá", request.PeriodId);

        if (period.Status is PeriodStatus.Locked or PeriodStatus.Closed)
        {
            throw new BusinessRuleException(
                ErrorCodes.Conflict,
                "Kỳ đánh giá đã khóa hoặc đóng, không thể yêu cầu hiệu chuẩn lại.", 409);
        }

        var department = await db.Departments
            .AsNoTracking()
            .FirstOrDefaultAsync(d => d.Id == departmentId, cancellationToken)
            ?? throw new NotFoundException("Phòng ban", departmentId);

        var hierarchy = await DepartmentHierarchy.LoadAsync(db.Departments.AsNoTracking(), cancellationToken);
        var rosterDepts = hierarchy.Nodes.ContainsKey(departmentId) ? hierarchy.Subtree(departmentId) : [departmentId];

        var deptEmployeeIds = await db.Employees
            .AsNoTracking()
            .Where(e => rosterDepts.Contains(e.DepartmentId))
            .Select(e => e.Id)
            .ToListAsync(cancellationToken);

        var evaluations = await db.PerformanceEvaluations
            .Where(pe => pe.EvaluationPeriodId == request.PeriodId
                && deptEmployeeIds.Contains(pe.EmployeeId))
            .ToListAsync(cancellationToken);

        if (evaluations.Count == 0)
        {
            throw new NotFoundException("Hồ sơ hiệu chuẩn của phòng ban", departmentId);
        }

        var now = DateTimeOffset.UtcNow;
        var reasonTrimmed = request.Reason.Trim();

        // Only the evaluations under review go back to CALCULATED; a confirmed or final one is not reopened by a recalibration request.
        foreach (var pe in evaluations.Where(e => !e.IsDisputedPending() && e.Status is not PerformanceEvaluationStatus.Final))
        {
            if (pe.Status == PerformanceEvaluationStatus.Submitted)
            {
                pe.Status = PerformanceEvaluationStatus.Calculated;
            }

            pe.Comment = SetStoredMarker(pe.Comment, RecalibrationReasonMarkerRegex(), "RECALIBRATION_REASON", reasonTrimmed);
            pe.UpdatedAt = now;
        }

        await db.SaveChangesAsync(cancellationToken);

        LogCalibrationRejected(logger, departmentId, request.PeriodId, reasonTrimmed, null);
        if (notifier is not null)
        {
            var deptManagerIds = await NotificationRecipients.ActiveDepartmentManagersAsync(db, departmentId, cancellationToken);
            await notifier.TryPublishAsync(
                AutomaticNotifications.CalibrationDecided(department, period, reviewer, deptManagerIds, approved: false, reasonTrimmed),
                cancellationToken);
        }

        return new CalibrationDecisionResultDto(
            departmentId,
            request.PeriodId,
            "REVISION_REQUIRED",
            "Đã trả hồ sơ hiệu chuẩn về Trưởng phòng để yêu cầu hiệu chuẩn lại kèm ý kiến chỉ đạo.");
    }

    public async Task<DepartmentApprovalResultDto> ApproveDepartmentCalibrationAsync(
        Guid departmentId,
        ApproveDepartmentRankingRequestDto request,
        Guid currentUserId,
        CancellationToken cancellationToken = default)
    {
        await ResolveEmployeeAsync(currentUserId, cancellationToken);

        EnsureNoMarkerSyntax(request.Note, "Note");

        var period = await db.EvaluationPeriods
            .AsNoTracking()
            .FirstOrDefaultAsync(p => p.Id == request.PeriodId, cancellationToken)
            ?? throw new NotFoundException("Kỳ đánh giá", request.PeriodId);

        if (period.Status is PeriodStatus.Locked or PeriodStatus.Closed)
        {
            throw new BusinessRuleException(
                ErrorCodes.Conflict,
                "Kỳ đánh giá đã khóa hoặc đóng, không thể phê duyệt kết quả xếp hạng.", 409);
        }

        var reviewer = await ResolveEmployeeAsync(currentUserId, cancellationToken);
        await EnsureDepartmentInScopeAsync(currentUserId, "finalize", reviewer, departmentId, cancellationToken);

        var department = await db.Departments
            .AsNoTracking()
            .FirstOrDefaultAsync(d => d.Id == departmentId, cancellationToken)
            ?? throw new NotFoundException("Phòng ban", departmentId);

        var hierarchy = await DepartmentHierarchy.LoadAsync(db.Departments.AsNoTracking(), cancellationToken);
        var rosterDepts = hierarchy.Nodes.ContainsKey(departmentId) ? hierarchy.Subtree(departmentId) : [departmentId];

        var dmRoleEmpIds = await LoadDepartmentManagerEmployeeIdsAsync(cancellationToken);
        var deptEmployees = await db.Employees
            .AsNoTracking()
            .Include(e => e.JobPosition)
            .Where(e => rosterDepts.Contains(e.DepartmentId) && e.Status == EmployeeStatus.Active)
            .ToListAsync(cancellationToken);
        var deptEmployeeIds = deptEmployees.Select(e => e.Id).ToList();

        var evaluations = await db.PerformanceEvaluations
            .Where(pe => pe.EvaluationPeriodId == request.PeriodId
                && deptEmployeeIds.Contains(pe.EmployeeId))
            .ToListAsync(cancellationToken);

        if (evaluations.Count == 0)
        {
            throw new NotFoundException("Hồ sơ hiệu chuẩn của phòng ban", departmentId);
        }

        var disputedPending = evaluations.DisputedEmployeeIds().Count;
        if (disputedPending > 0)
        {
            throw PerformanceEvaluationExtensions.DisputePendingConflict(
                $"Còn {disputedPending} điểm đánh giá trong phòng ban đang tranh chấp (Disputed_Pending). Hãy xử lý khiếu nại trước khi phê duyệt.");
        }

        var evalByEmp = evaluations.ToDictionary(pe => pe.EmployeeId);
        var deptDms = deptEmployees.Where(e => IsDepartmentManager(e, dmRoleEmpIds)).ToList();
        var unrankedDeptDm = deptDms.FirstOrDefault(dm =>
            !evalByEmp.TryGetValue(dm.Id, out var dpe)
            || dpe.Status == PerformanceEvaluationStatus.Draft
            || (string.IsNullOrWhiteSpace(dpe.FinalTier)
                && string.IsNullOrWhiteSpace(ParseStoredComment(dpe.Comment, logger).CalibrationData?.CalibratedTier)));
        if (unrankedDeptDm is not null)
        {
            throw new ConflictException(
                $"Chưa xếp hạng Trưởng phòng {unrankedDeptDm.FullName} của phòng ban này. Vui lòng xếp hạng và bấm Lưu cho Trưởng phòng trước khi chốt phòng.",
                ErrorCodes.PerformanceEvaluationInvalidState);
        }

        var now = DateTimeOffset.UtcNow;
        var noteTrimmed = request.Note?.Trim();
        var approvedCount = 0;

        foreach (var pe in evaluations)
        {
            if (pe.Status is PerformanceEvaluationStatus.Submitted or PerformanceEvaluationStatus.Calculated)
            {
                pe.Status = PerformanceEvaluationStatus.Final;
                pe.FinalTier = ResolveFinalTierCode(pe);
                pe.ApprovedAt = now;
                if (!string.IsNullOrWhiteSpace(noteTrimmed))
                {
                    pe.Comment = SetStoredMarker(pe.Comment, ApprovalCommentsMarkerRegex(), "APPROVAL_COMMENTS", noteTrimmed);
                }
                pe.UpdatedAt = now;
                approvedCount++;
            }
        }

        await db.SaveChangesAsync(cancellationToken);

        LogCalibrationApproved(logger, departmentId, request.PeriodId, approvedCount, null);
        if (notifier is not null)
        {
            var deptManagerIds = await NotificationRecipients.ActiveDepartmentManagersAsync(db, departmentId, cancellationToken);
            await notifier.TryPublishAsync(
                AutomaticNotifications.CalibrationDecided(department, period, reviewer, deptManagerIds, approved: true, noteTrimmed),
                cancellationToken);
        }

        return new DepartmentApprovalResultDto(
            departmentId,
            request.PeriodId,
            "FINAL",
            approvedCount,
            "Đã phê duyệt kết quả xếp hạng phòng ban thành công.");
    }

    public async Task<PreCloseCheckOverviewDto> GetPreCloseCheckAsync(
        Guid periodId,
        Guid currentUserId,
        CancellationToken cancellationToken = default)
    {
        var reviewer = await ResolveEmployeeAsync(currentUserId, cancellationToken);

        var period = await db.EvaluationPeriods
            .AsNoTracking()
            .FirstOrDefaultAsync(p => p.Id == periodId, cancellationToken)
            ?? throw new NotFoundException("Kỳ đánh giá", periodId);

        var hierarchy = await DepartmentHierarchy.LoadAsync(db.Departments.AsNoTracking(), cancellationToken);
        var granted = await permissions.GetEffectivePermissionsAsync(currentUserId, cancellationToken);
        var inScope = AccessScope.DepartmentsInScope(
            AccessScope.LevelFor(granted, "evaluation", "read"), reviewer.DepartmentId, hierarchy);

        var departments = await db.Departments
            .AsNoTracking()
            .Where(d => d.Status == RecordStatus.Active && (d.LevelType == DepartmentLevelType.Department || d.LevelType == DepartmentLevelType.Team))
            .Where(d => inScope == null || inScope.Contains(d.Id))
            .ToListAsync(cancellationToken);

        // Employees of the in-scope units at any level (a department's teams included), so a result submitted by a
        // team member counts; the department list above stays the unit of the approval check.
        var employees = await db.Employees
            .AsNoTracking()
            .Where(e => (inScope == null || inScope.Contains(e.DepartmentId)) && e.Status == EmployeeStatus.Active)
            .ToListAsync(cancellationToken);
        var empIds = employees.Select(e => e.Id).ToList();

        var periodInPeriod = ResultSubmissionPeriodScope.InPeriod(period.Id, period.StartDate, period.EndDate);

        // 1. Result submissions in review / un-reconciled
        var inReviewCount = await db.ResultSubmissions
            .AsNoTracking()
            .Where(rs => empIds.Contains(rs.SubmitterEmployeeId)
                && (rs.Status == SubmissionStatus.Submitted || rs.Status == SubmissionStatus.UnderReview))
            .Where(periodInPeriod)
            .CountAsync(cancellationToken);

        // 2. Ad-hoc work without WorkType pending manual verification
        var manualWorkCount = await db.Works
            .AsNoTracking()
            .Where(w => empIds.Contains(w.AssigneeEmployeeId)
                && w.WorkTypeId == null
                && (w.Status == WorkStatus.Submitted || w.Status == WorkStatus.InProgress || w.Status == WorkStatus.New)
                && ((w.PlannedStartDate != null && w.PlannedStartDate <= period.EndDate && (w.PlannedEndDate == null || w.PlannedEndDate >= period.StartDate))
                    || (w.PlannedStartDate == null && w.PlannedEndDate == null)))
            .CountAsync(cancellationToken);

        // 3. Open disputes & appeals
        var openAppealsCount = await db.Appeals
            .AsNoTracking()
            .Where(a => empIds.Contains(a.EmployeeId)
                && (a.Status == AppealStatus.Open || a.Status == AppealStatus.UnderReview))
            .CountAsync(cancellationToken);

        var disputedEvaluationsCount = await db.PerformanceEvaluations
            .AsNoTracking()
            .Where(pe => pe.EvaluationPeriodId == periodId
                && empIds.Contains(pe.EmployeeId)
                && pe.Status == PerformanceEvaluationStatus.Disputed)
            .CountAsync(cancellationToken);

        var totalDisputesCount = Math.Max(openAppealsCount, disputedEvaluationsCount);

        // 4. Departments not yet approved
        var evaluations = await db.PerformanceEvaluations
            .AsNoTracking()
            .Where(pe => pe.EvaluationPeriodId == periodId && empIds.Contains(pe.EmployeeId))
            .ToListAsync(cancellationToken);

        var empDeptMap = employees.ToDictionary(e => e.Id, e => e.DepartmentId);
        var evalByDept = evaluations
            .GroupBy(pe => empDeptMap.GetValueOrDefault(pe.EmployeeId))
            .ToDictionary(g => g.Key, g => g.ToList());

        var unapprovedDepts = 0;
        foreach (var dept in departments)
        {
            if (!evalByDept.TryGetValue(dept.Id, out var deptEvals) || deptEvals.Count == 0)
            {
                unapprovedDepts++;
            }
            else if (!deptEvals.All(pe => pe.Status is PerformanceEvaluationStatus.Final))
            {
                unapprovedDepts++;
            }
        }

        // 5. Core Banking data import completeness up to period.EndDate
        var maxProgressDate = await db.ActualProgresses
            .AsNoTracking()
            .Where(ap => ap.TargetAssignment.EvaluationPeriodId == periodId)
            .MaxAsync(ap => (DateOnly?)ap.ProgressDate, cancellationToken);

        var missingImportDays = 0;
        if (maxProgressDate == null || maxProgressDate < period.EndDate)
        {
            missingImportDays = maxProgressDate == null
                ? (period.EndDate.DayNumber - period.StartDate.DayNumber + 1)
                : Math.Max(0, period.EndDate.DayNumber - maxProgressDate.Value.DayNumber);
        }

        var items = new List<PreCloseCheckItemDto>
        {
            new(
                "IN_REVIEW_SUBMISSIONS",
                "Kết quả In Review (chưa khớp giao dịch import)",
                inReviewCount,
                inReviewCount == 0,
                "SCR-REV-03",
                "/results/verify",
                IsBlocking: false),
            new(
                "MANUAL_WORK_ITEMS",
                "Việc ngoài WorkType chờ duyệt tay",
                manualWorkCount,
                manualWorkCount == 0,
                "SCR-REV-04",
                "/works/unclassified-approvals"),
            new(
                "OPEN_DISPUTES",
                "Dispute / kháng nghị còn mở",
                totalDisputesCount,
                totalDisputesCount == 0,
                "SCR-APL-03",
                "/appeals/resolution"),
            new(
                "UNAPPROVED_DEPARTMENTS",
                "Phòng chưa được duyệt xếp hạng",
                unapprovedDepts,
                unapprovedDepts == 0,
                "SCR-EVL-03-D1",
                null),
            new(
                "CORE_BANKING_IMPORT",
                $"File import Core Banking đã đủ tới {period.EndDate:dd/MM/yyyy}",
                missingImportDays,
                missingImportDays == 0,
                null,
                null)
        };

        var canPublish = items.Where(i => i.IsBlocking).All(i => i.IsPassed);
        var totalUnresolved = items.Count(i => !i.IsPassed);

        var deadlineDays = Math.Max(1, Params.PreCloseDeadlineDays);
        var deadlineHour = Math.Clamp(Params.PreCloseDeadlineHour, 0, 23);
        var deadline = period.EndDate.AddDays(deadlineDays).ToDateTime(new TimeOnly(deadlineHour, 0), DateTimeKind.Utc);

        return new PreCloseCheckOverviewDto(
            period.Id,
            period.Code,
            period.Name,
            period.StartDate,
            period.EndDate,
            deadline,
            canPublish,
            totalUnresolved,
            items);
    }

    public async Task<PublishPeriodResultDto> PublishPeriodResultsAsync(
        PublishPeriodRequestDto request,
        Guid currentUserId,
        CancellationToken cancellationToken = default)
    {
        var reviewer = await ResolveEmployeeAsync(currentUserId, cancellationToken);
        EnsureNoMarkerSyntax(request.ApprovalComments, "ApprovalComments");

        var period = await db.EvaluationPeriods
            .FirstOrDefaultAsync(p => p.Id == request.PeriodId, cancellationToken)
            ?? throw new NotFoundException("Kỳ đánh giá", request.PeriodId);

        if (period.Status is PeriodStatus.Locked or PeriodStatus.Closed)
        {
            throw new BusinessRuleException(
                ErrorCodes.Conflict,
                "Kỳ đánh giá đã khóa cứng hoặc đóng, không thể Publish lại.",
                409);
        }

        var departments = await DepartmentsInFinalizeScopeAsync(currentUserId, reviewer, cancellationToken);
        var evaluationQuery = db.PerformanceEvaluations.Where(pe => pe.EvaluationPeriodId == request.PeriodId);
        if (departments is not null)
        {
            evaluationQuery = evaluationQuery.Where(pe => departments.Contains(pe.DepartmentId ?? pe.Employee.DepartmentId));
        }

        var evaluations = await evaluationQuery.ToListAsync(cancellationToken);

        if (evaluations.Count == 0)
        {
            throw new ConflictException(
                "Chưa có dữ liệu đánh giá nào trong kỳ để Publish.",
                ErrorCodes.PerformanceEvaluationInvalidState);
        }

        var disputedPending = evaluations.DisputedEmployeeIds().Count;
        if (disputedPending > 0)
        {
            throw PerformanceEvaluationExtensions.DisputePendingConflict(
                $"Còn {disputedPending} điểm đánh giá đang tranh chấp (Disputed_Pending). Hãy xử lý khiếu nại trước khi Publish.");
        }

        var dmRoleEmpIds = await LoadDepartmentManagerEmployeeIdsAsync(cancellationToken);
        var evalEmpIds = evaluations.Select(e => e.EmployeeId).Distinct().ToList();
        var evalEmployees = await db.Employees.AsNoTracking()
            .Include(e => e.JobPosition)
            .Where(e => evalEmpIds.Contains(e.Id))
            .ToDictionaryAsync(e => e.Id, cancellationToken);

        var subordinateNotSubmitted = evaluations.Count(pe =>
            (!evalEmployees.TryGetValue(pe.EmployeeId, out var emp) || !IsDepartmentManager(emp, dmRoleEmpIds))
            && pe.Status is PerformanceEvaluationStatus.Draft or PerformanceEvaluationStatus.Calculated);
        if (subordinateNotSubmitted > 0)
        {
            throw new ConflictException(
                $"Còn {subordinateNotSubmitted} đánh giá nhân viên chưa được Trưởng phòng gửi đề xuất (Draft/Calculated). Hãy hoàn tất trước khi Publish.",
                ErrorCodes.PerformanceEvaluationInvalidState);
        }

        var unrankedDms = evaluations.Count(pe =>
            evalEmployees.TryGetValue(pe.EmployeeId, out var emp)
            && IsDepartmentManager(emp, dmRoleEmpIds)
            && (pe.Status == PerformanceEvaluationStatus.Draft
                || (string.IsNullOrWhiteSpace(pe.FinalTier)
                    && string.IsNullOrWhiteSpace(ParseStoredComment(pe.Comment, logger).CalibrationData?.CalibratedTier))));
        if (unrankedDms > 0)
        {
            throw new ConflictException(
                $"Còn {unrankedDms} Trưởng phòng chưa được Giám đốc chi nhánh xếp hạng. Hãy hoàn tất xếp hạng Trưởng phòng trước khi công bố.",
                ErrorCodes.PerformanceEvaluationInvalidState);
        }

        var now = timeProvider.GetUtcNow();
        var comments = request.ApprovalComments?.Trim();
        foreach (var pe in evaluations)
        {
            pe.Status = PerformanceEvaluationStatus.Final;
            pe.FinalTier ??= ResolveFinalTierCode(pe);
            pe.ApprovedAt ??= now;
            pe.UpdatedAt = now;

            if (!string.IsNullOrWhiteSpace(comments))
            {
                pe.Comment = SetStoredMarker(pe.Comment, ApprovalCommentsMarkerRegex(), "APPROVAL_COMMENTS", comments);
            }
        }

        await SaveEvaluationChangesAsync(
            "Publish kết quả kỳ đánh giá gặp xung đột đồng thời. Hãy tải lại và thử lại.",
            cancellationToken);

        if (evaluations.Count > 0 && notifier is not null)
        {
            var evaluatedIds = evaluations.Select(pe => pe.EmployeeId).Distinct().ToList();
            var activeEvaluatedIds = await db.Employees.AsNoTracking()
                .Where(e => evaluatedIds.Contains(e.Id) && e.Status == EmployeeStatus.Active)
                .Select(e => e.Id)
                .ToListAsync(cancellationToken);
            await notifier.TryPublishAsync(
                AutomaticNotifications.PeriodResultsPublished(period, reviewer, activeEvaluatedIds),
                cancellationToken);
        }

        return new PublishPeriodResultDto(
            period.Id,
            period.Status.ToEnumString(),
            now,
            evaluations.Count,
            "Đã Publish kết quả xếp hạng trong phạm vi được phép sang trạng thái Final. Giám đốc chi nhánh vẫn có thể điều chỉnh lại trước khi Đóng kỳ.");
    }

    private async Task<HashSet<Guid>?> DepartmentsInFinalizeScopeAsync(
        Guid actorAccountId,
        Employee reviewer,
        CancellationToken cancellationToken)
    {
        var granted = await permissions.GetEffectivePermissionsAsync(actorAccountId, cancellationToken);
        var level = AccessScope.LevelFor(granted, "evaluation", "finalize");
        if (level >= AccessScope.AllLevel)
        {
            return null;
        }

        var hierarchy = await DepartmentHierarchy.LoadAsync(db.Departments.AsNoTracking(), cancellationToken);
        return AccessScope.DepartmentsInScope(level, reviewer.DepartmentId, hierarchy);
    }

    internal sealed record StoredPeriodRankingRatioConfig(
        decimal A1Percent,
        decimal A2Percent,
        decimal A3Percent,
        decimal BPercent,
        decimal CPercent,
        decimal DeviationTolerancePercent,
        DateTimeOffset? PublishedAt);

    internal static (PeriodTierRatioSetDto ConfiguredRatios, decimal DeviationTolerancePercent, DateTimeOffset? PublishedAt)
        DeserializePeriodRatioConfig(EvaluationPeriod period, SystemParametersOptions options)
    {
        if (!string.IsNullOrWhiteSpace(period.RankingRatioConfigJson))
        {
            try
            {
                var parsed = JsonSerializer.Deserialize<StoredPeriodRankingRatioConfig>(period.RankingRatioConfigJson, JsonOptions);
                if (parsed is not null)
                {
                    return (
                        new PeriodTierRatioSetDto(
                            parsed.A1Percent,
                            parsed.A2Percent,
                            parsed.A3Percent,
                            parsed.BPercent,
                            parsed.CPercent),
                        parsed.DeviationTolerancePercent,
                        parsed.PublishedAt);
                }
            }
            catch (JsonException)
            {
                // Fall back to system parameters if legacy or malformed JSON
            }
        }

        var tierASubCount = Math.Max(1, RankingBoardTierCodes.Count(c => c.StartsWith('A')));
        var perA = Math.Round(options.TierAQuotaPercent / tierASubCount, 1, MidpointRounding.AwayFromZero);
        var a3 = Math.Max(0m, options.TierAQuotaPercent - perA * (tierASubCount - 1));
        return (
            new PeriodTierRatioSetDto(perA, perA, a3, options.TierBTargetPercent, options.TierCTargetPercent),
            options.RankingRatioTolerancePercent,
            null);
    }

    internal static (PeriodTierRatioSetDto Ratios, Dictionary<string, int> Counts) ComputeRatioSetFromTiers(
        IReadOnlyList<string?> tiers)
    {
        var counts = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase)
        {
            ["A1"] = 0,
            ["A2"] = 0,
            ["A3"] = 0,
            ["B"] = 0,
            ["C"] = 0,
        };

        var total = 0;
        foreach (var raw in tiers)
        {
            if (string.IsNullOrWhiteSpace(raw))
            {
                continue;
            }

            var code = raw.Trim().ToUpperInvariant();
            if (code == "D")
            {
                code = "C";
            }

            if (counts.TryGetValue(code, out var currentCount))
            {
                counts[code] = currentCount + 1;
                total++;
            }
        }

        if (total == 0)
        {
            return (new PeriodTierRatioSetDto(0m, 0m, 0m, 0m, 0m), counts);
        }

        decimal Pct(string key) => Math.Round(counts[key] * 100m / total, 1, MidpointRounding.AwayFromZero);
        return (new PeriodTierRatioSetDto(Pct("A1"), Pct("A2"), Pct("A3"), Pct("B"), Pct("C")), counts);
    }

    internal static List<string> ComputeExceededTierATargets(
        PeriodTierRatioSetDto actual,
        PeriodTierRatioSetDto target,
        decimal tolerancePercent)
    {
        var exceeded = new List<string>();
        if (actual.A1Percent > target.A1Percent + tolerancePercent)
        {
            exceeded.Add("A1");
        }
        if (actual.A2Percent > target.A2Percent + tolerancePercent)
        {
            exceeded.Add("A2");
        }
        if (actual.A3Percent > target.A3Percent + tolerancePercent)
        {
            exceeded.Add("A3");
        }
        return exceeded;
    }

    public async Task<PeriodRankingRatioConfigDto> GetPeriodRankingRatioConfigAsync(
        Guid periodId,
        Guid currentUserId,
        CancellationToken cancellationToken = default)
    {
        var reviewer = await ResolveEmployeeAsync(currentUserId, cancellationToken);
        var period = await db.EvaluationPeriods
            .AsNoTracking()
            .FirstOrDefaultAsync(p => p.Id == periodId, cancellationToken)
            ?? throw new NotFoundException("Kỳ đánh giá", periodId);

        var hierarchy = await DepartmentHierarchy.LoadAsync(db.Departments.AsNoTracking(), cancellationToken);
        var branchDeptIds = hierarchy.Subtree(reviewer.DepartmentId);
        var excludedRoleCodes = new[]
        {
            RoleCodes.BranchManager,
            RoleCodes.Verifier,
            RoleCodes.SystemAdmin,
        };
        var excludedRoleEmpIds = (await db.UserRoles
            .AsNoTracking()
            .Where(ur => excludedRoleCodes.Contains(ur.Role.Code)
                && ur.Role.Status == RecordStatus.Active
                && !ur.Account.IsLocked)
            .Select(ur => ur.Account.EmployeeId)
            .ToListAsync(cancellationToken))
            .ToHashSet();

        var branchEmployees = await db.Employees
            .AsNoTracking()
            .Include(e => e.JobPosition)
            .Where(e => branchDeptIds.Contains(e.DepartmentId) && e.Status == EmployeeStatus.Active)
            .ToListAsync(cancellationToken);

        var staff = branchEmployees
            .Where(e => !e.IsOnPip
                && e.Id != reviewer.Id
                && !excludedRoleEmpIds.Contains(e.Id)
                && !string.Equals(e.JobPosition?.Code, JobPositionCodes.BranchManager, StringComparison.OrdinalIgnoreCase))
            .ToList();
        var staffIds = staff.Select(s => s.Id).ToList();

        var existingEvals = await db.PerformanceEvaluations
            .AsNoTracking()
            .Where(pe => pe.EvaluationPeriodId == periodId && staffIds.Contains(pe.EmployeeId))
            .ToDictionaryAsync(pe => pe.EmployeeId, cancellationToken);

        var profilesByPosition = await LoadProfilesByPositionAsync(staff.Select(s => s.JobPositionId), period, cancellationToken);
        var risksByEmployee = await LoadRiskEventsByEmployeeAsync(staffIds, period, cancellationToken);
        var downgradeConfig = await LoadDowngradeConfigurationAsync(cancellationToken);
        var focusKpiIds = EvaluationPeriodService.ParseFocusKpiIds(period.FocusKpiIds);

        var subjectsToScore = staff
            .Where(e => profilesByPosition.ContainsKey(e.JobPositionId))
            .Select(e => new PerformanceScoreSubject(
                e.Id,
                e.DepartmentId,
                profilesByPosition[e.JobPositionId],
                ParseStoredComment(existingEvals.GetValueOrDefault(e.Id)?.Comment, logger).QualitativeScores))
            .ToList();

        var scoredMap = subjectsToScore.Count > 0
            ? await calculator.CalculateAsync(subjectsToScore, period, cancellationToken)
            : new Dictionary<Guid, PerformanceScoreResult>();

        var projectedTiers = new List<string?>(staff.Count);
        foreach (var emp in staff)
        {
            existingEvals.TryGetValue(emp.Id, out var pe);
            scoredMap.TryGetValue(emp.Id, out var scored);
            risksByEmployee.TryGetValue(emp.Id, out var empRisks);

            var (_, _, _, calibData, _, _, _) = ParseStoredComment(pe?.Comment, logger);
            var totalScore = KeepsStoredScore(pe) ? pe!.TotalScore : scored?.TotalScore;
            if (!totalScore.HasValue)
            {
                if (!string.IsNullOrWhiteSpace(pe?.FinalTier))
                {
                    projectedTiers.Add(pe.FinalTier);
                }
                else if (!string.IsNullOrWhiteSpace(calibData?.CalibratedTier))
                {
                    projectedTiers.Add(calibData.CalibratedTier);
                }
                continue;
            }

            var directTier = TierDeterminer.DetermineTier(totalScore.Value, empRisks, downgradeConfig);
            var focusGate = EvaluateFocusKpis(focusKpiIds, scored, Params.EvalKpiMetThresholdPercent);
            var effectiveTier = CapTier(directTier, focusGate.MaxAllowedTier);
            projectedTiers.Add(effectiveTier);
        }

        var (realtimeRatios, realtimeCounts) = ComputeRatioSetFromTiers(projectedTiers);
        var (configuredRatios, tolerance, publishedAt) = DeserializePeriodRatioConfig(period, Params);

        return new PeriodRankingRatioConfigDto(
            period.Id,
            configuredRatios,
            tolerance,
            publishedAt,
            realtimeRatios,
            projectedTiers.Count,
            realtimeCounts);
    }

    public async Task<PeriodRankingRatioConfigDto> UpdatePeriodRankingRatioConfigAsync(
        UpdatePeriodRankingRatioConfigRequestDto request,
        Guid currentUserId,
        CancellationToken cancellationToken = default)
    {
        var period = await db.EvaluationPeriods
            .FirstOrDefaultAsync(p => p.Id == request.PeriodId, cancellationToken)
            ?? throw new NotFoundException("Kỳ đánh giá", request.PeriodId);

        if (period.Status is PeriodStatus.Locked or PeriodStatus.Closed)
        {
            throw new BusinessRuleException(
                ErrorCodes.Conflict,
                "Kỳ đánh giá đã khóa cứng hoặc đóng, không thể cập nhật tỷ lệ xếp hạng.",
                409);
        }

        decimal[] pcts = [request.A1Percent, request.A2Percent, request.A3Percent, request.BPercent, request.CPercent];
        if (pcts.Any(p => p is < 0m or > 100m))
        {
            throw new ValidationException("Mỗi tỷ lệ hạng phải nằm trong khoảng 0% đến 100%.");
        }

        if (pcts.Sum() > 100m)
        {
            throw new ValidationException("Tổng tỷ lệ các hạng A1, A2, A3, B, C không được vượt quá 100%.");
        }

        if (request.DeviationTolerancePercent is < 0m or > 100m)
        {
            throw new ValidationException("Ngưỡng chênh lệch cho phép phải nằm trong khoảng 0% đến 100%.");
        }

        var now = timeProvider.GetUtcNow();
        var payload = new StoredPeriodRankingRatioConfig(
            request.A1Percent,
            request.A2Percent,
            request.A3Percent,
            request.BPercent,
            request.CPercent,
            request.DeviationTolerancePercent,
            request.PublishToDepartments ? now : null);
        period.RankingRatioConfigJson = JsonSerializer.Serialize(payload, JsonOptions);
        period.UpdatedAt = now;
        await db.SaveChangesAsync(cancellationToken);

        return await GetPeriodRankingRatioConfigAsync(request.PeriodId, currentUserId, cancellationToken);
    }

    public async Task<FinalizeResultDto> FinalizeAndLockPeriodAsync(
        FinalizeEvaluationPeriodRequestDto request,
        Guid currentUserId,
        CancellationToken cancellationToken = default)
    {
        var reviewer = await ResolveEmployeeAsync(currentUserId, cancellationToken);

        EnsureNoMarkerSyntax(request.ApprovalComments, "ApprovalComments");

        var period = await db.EvaluationPeriods
            .FirstOrDefaultAsync(p => p.Id == request.PeriodId, cancellationToken)
            ?? throw new NotFoundException("Kỳ đánh giá", request.PeriodId);

        if (period.Status is PeriodStatus.Locked or PeriodStatus.Closed)
        {
            throw new BusinessRuleException(
                ErrorCodes.Conflict,
                period.Status == PeriodStatus.Locked
                    ? "Kỳ đánh giá đã được khóa trước đó."
                    : "Kỳ đánh giá đã đóng, không thể khóa cứng.",
                409);
        }

        var departments = await DepartmentsInFinalizeScopeAsync(currentUserId, reviewer, cancellationToken);
        var evaluationQuery = db.PerformanceEvaluations.Where(pe => pe.EvaluationPeriodId == request.PeriodId);
        var pendingQuery = db.ResultSubmissions
            .Where(r => r.Status == SubmissionStatus.Submitted || r.Status == SubmissionStatus.UnderReview)
            .Where(ResultSubmissionPeriodScope.InPeriod(period.Id, period.StartDate, period.EndDate));

        var evaluations = await (departments is null ? evaluationQuery : evaluationQuery.Include(pe => pe.Employee))
            .ToListAsync(cancellationToken);
        var pendingSubmissions = await (departments is null ? pendingQuery : pendingQuery.Include(r => r.SubmitterEmployee))
            .ToListAsync(cancellationToken);

        // CP-D01: the period is shared by every branch, so locking it also locks units outside the caller's scope,
        // even those without an evaluation yet. Only a scope covering every department may lock it.
        if (departments is not null
            && await db.Departments.AsNoTracking().AnyAsync(d => !departments.Contains(d.Id), cancellationToken))
        {
            throw new ConflictException(
                "Kỳ đánh giá dùng chung cho mọi chi nhánh; khóa kỳ sẽ ảnh hưởng đơn vị ngoài phạm vi của bạn. Cần khóa kỳ bằng quyền toàn hệ thống (All).",
                ErrorCodes.PerformanceEvaluationInvalidState);
        }

        // BR-31: a score under dispute cannot be locked as FINAL before the appeal is resolved or withdrawn.
        var disputedPending = evaluations.DisputedEmployeeIds().Count;
        if (disputedPending > 0)
        {
            throw PerformanceEvaluationExtensions.DisputePendingConflict(
                $"Còn {disputedPending} điểm đánh giá đang tranh chấp (Disputed_Pending). Hãy xử lý hoặc chờ nhân viên rút khiếu nại trước khi khóa kỳ đánh giá.");
        }

        // Strict guard: every evaluation in the period MUST already be published to FINAL before Hard-Lock.
        var notFinal = evaluations.Count(pe => pe.Status != PerformanceEvaluationStatus.Final);
        if (notFinal > 0)
        {
            throw new ConflictException(
                $"Còn {notFinal} đánh giá chưa ở trạng thái FINAL. Giám đốc chi nhánh cần Publish toàn kỳ sang FINAL trước khi Đóng kỳ (Khóa cứng).",
                ErrorCodes.PerformanceEvaluationInvalidState);
        }

        var now = DateTimeOffset.UtcNow;
        if (rankingPolicies is not null && string.IsNullOrWhiteSpace(period.RankingPolicySnapshotJson))
        {
            period.RankingPolicySnapshotJson = await rankingPolicies.BuildSnapshotJsonAsync(period, cancellationToken);
        }

        var comments = request.ApprovalComments?.Trim();

        foreach (var pe in evaluations)
        {
            pe.ApprovedAt ??= now;
            pe.FinalTier ??= ResolveFinalTierCode(pe);
            pe.UpdatedAt = now;

            if (!string.IsNullOrWhiteSpace(comments))
            {
                pe.Comment = SetStoredMarker(pe.Comment, ApprovalCommentsMarkerRegex(), "APPROVAL_COMMENTS", comments);
            }
        }

        // Freeze static snapshots so locked periods never recalculate dynamically when reopened.
        await CapturePeriodSnapshotsAsync(period, evaluations, cancellationToken);

        period.Status = PeriodStatus.Locked;
        period.HardLockedThrough ??= period.EndDate;
        period.UpdatedAt = now;

        // Carry-over: a result still SUBMITTED/UNDER_REVIEW when the period locks has not been through QA/import
        // reconciliation yet; it is moved to the next open period of the same type so it is not silently stranded
        // in a locked period. No next period exists yet -> lock proceeds anyway, the results stay as-is.
        var nextPeriod = pendingSubmissions.Count == 0
            ? null
            : await db.EvaluationPeriods
                .AsNoTracking()
                .Where(p => p.PeriodType == period.PeriodType
                    && p.StartDate > period.EndDate
                    && p.Status == PeriodStatus.Open)
                .OrderBy(p => p.StartDate)
                .FirstOrDefaultAsync(cancellationToken);

        var carriedOverResults = 0;
        var pendingWithoutTargetPeriod = 0;
        if (nextPeriod is not null)
        {
            foreach (var submission in pendingSubmissions)
            {
                submission.CarriedOverToPeriodId = nextPeriod.Id;
                submission.UpdatedAt = now;
            }

            carriedOverResults = pendingSubmissions.Count;
        }
        else if (pendingSubmissions.Count > 0)
        {
            pendingWithoutTargetPeriod = pendingSubmissions.Count;
        }

        await db.SaveChangesAsync(cancellationToken);

        LogPeriodFinalized(logger, request.PeriodId, evaluations.Count, null);
        if (evaluations.Count > 0)
        {
            var evaluatedIds = evaluations.Select(pe => pe.EmployeeId).Distinct().ToList();
            var activeEvaluatedIds = await db.Employees.AsNoTracking()
                .Where(e => evaluatedIds.Contains(e.Id) && e.Status == EmployeeStatus.Active)
                .Select(e => e.Id)
                .ToListAsync(cancellationToken);
            await notifier.TryPublishAsync(
                AutomaticNotifications.PeriodResultsPublished(period, reviewer, activeEvaluatedIds),
                cancellationToken);
        }

        if (carriedOverResults > 0 && nextPeriod is not null)
        {
            var submitterIds = pendingSubmissions.Select(r => r.SubmitterEmployeeId).Distinct().ToList();
            try
            {
                await notifier.TryPublishAsync(
                    AutomaticNotifications.ResultSubmissionsCarriedOver(submitterIds, nextPeriod), cancellationToken);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                LogCarryOverNotificationFailed(logger, request.PeriodId, ex);
            }
        }

        return new FinalizeResultDto(
            request.PeriodId,
            "LOCKED",
            now,
            evaluations.Count,
            "Kỳ đánh giá đã được phê chuẩn chính thức và khóa dữ liệu (Hard-Lock) thành công.",
            carriedOverResults,
            nextPeriod?.Id,
            pendingWithoutTargetPeriod);
    }

    private static readonly string[] BranchPeriodDisplayStatuses =
        ["IN_PROGRESS", "EVALUATING", "IN_REVIEW", "PUBLISHED", "LOCKED"];

    public async Task<BranchEvaluationPeriodsOverviewDto> GetBranchEvaluationPeriodsOverviewAsync(
        int? year,
        string? periodType,
        string? status,
        Guid currentUserId,
        CancellationToken cancellationToken = default)
    {
        var reviewer = await ResolveEmployeeAsync(currentUserId, cancellationToken);

        var typeFilter = string.Equals(periodType?.Trim(), "ALL", StringComparison.OrdinalIgnoreCase)
            ? null
            : EnumApiFormat.ParseEnum<PeriodType>(periodType, "periodType");

        string? displayStatusFilter = null;
        if (!string.IsNullOrWhiteSpace(status) && !string.Equals(status.Trim(), "ALL", StringComparison.OrdinalIgnoreCase))
        {
            displayStatusFilter = BranchPeriodDisplayStatuses
                .FirstOrDefault(s => string.Equals(s, status.Trim(), StringComparison.OrdinalIgnoreCase))
                ?? throw new ValidationException($"Giá trị '{status}' không hợp lệ cho tham số 'status'.");
        }

        var hierarchy = await DepartmentHierarchy.LoadAsync(db.Departments.AsNoTracking(), cancellationToken);
        var granted = await permissions.GetEffectivePermissionsAsync(currentUserId, cancellationToken);
        var inScope = AccessScope.DepartmentsInScope(
            AccessScope.LevelFor(granted, "evaluation", "read"), reviewer.DepartmentId, hierarchy);

        DepartmentNode? branch = null;
        if (hierarchy.Nodes.ContainsKey(reviewer.DepartmentId)
            && hierarchy.Nodes[hierarchy.BranchRoot(reviewer.DepartmentId)] is { Level: DepartmentLevelType.Branch } ownBranch)
        {
            branch = ownBranch;
        }

        branch ??= hierarchy.Nodes.Values
            .Where(n => n.Level == DepartmentLevelType.Branch && n.Status == RecordStatus.Active)
            .OrderBy(n => n.Name)
            .FirstOrDefault()
            ?? throw new NotFoundException("Không tìm thấy chi nhánh đang hoạt động.");

        var branchDepartmentIds = hierarchy.Subtree(branch.Id).ToHashSet();
        var departments = hierarchy.Nodes.Values
            .Where(n => (n.Level == DepartmentLevelType.Department || n.Level == DepartmentLevelType.Team)
                && n.Status == RecordStatus.Active
                && branchDepartmentIds.Contains(n.Id)
                && (inScope is null || inScope.Contains(n.Id)))
            .OrderBy(n => n.Name)
            .ToList();

        var totalDepts = departments.Count;
        var deptIds = departments.Select(d => d.Id).ToList();

        var query = db.EvaluationPeriods
            .AsNoTracking()
            .Where(p => p.PeriodType != PeriodType.Day);

        var periodBounds = await query
            .Select(p => new { p.StartDate, p.EndDate })
            .ToListAsync(cancellationToken);
        var availableYears = periodBounds
            .SelectMany(p => new[] { p.StartDate.Year, p.EndDate.Year })
            .Distinct()
            .OrderByDescending(y => y)
            .ToList();

        if (year.HasValue)
        {
            query = query.Where(p => p.StartDate.Year == year.Value || p.EndDate.Year == year.Value);
        }

        if (typeFilter.HasValue)
        {
            query = query.Where(p => p.PeriodType == typeFilter.Value);
        }

        var periods = await query
            .OrderByDescending(p => p.StartDate)
            .ToListAsync(cancellationToken);

        var periodIds = periods.Select(p => p.Id).ToList();

        var deptEmployees = await db.Employees
            .AsNoTracking()
            .Where(e => deptIds.Contains(e.DepartmentId) && e.Status == EmployeeStatus.Active)
            .Select(e => new { e.Id, e.DepartmentId })
            .ToListAsync(cancellationToken);

        var empIds = deptEmployees.Select(e => e.Id).ToList();
        var empDeptMap = deptEmployees.ToDictionary(e => e.Id, e => e.DepartmentId);

        var evaluations = await db.PerformanceEvaluations
            .AsNoTracking()
            .Where(pe => periodIds.Contains(pe.EvaluationPeriodId) && empIds.Contains(pe.EmployeeId))
            .Select(pe => new { pe.EvaluationPeriodId, pe.EmployeeId, pe.Status })
            .ToListAsync(cancellationToken);

        var evalsByPeriod = evaluations
            .GroupBy(pe => pe.EvaluationPeriodId)
            .ToDictionary(g => g.Key, g => g.ToList());

        var resultList = new List<BranchEvaluationPeriodSummaryDto>();

        foreach (var p in periods)
        {
            evalsByPeriod.TryGetValue(p.Id, out var periodEvals);
            periodEvals ??= [];

            var evalsByDept = periodEvals
                .GroupBy(e => empDeptMap[e.EmployeeId])
                .ToDictionary(g => g.Key, g => g.ToList());

            var submittedDepts = 0;
            var approvedDepts = 0;
            foreach (var dept in departments)
            {
                if (!evalsByDept.TryGetValue(dept.Id, out var dEvals) || dEvals.Count == 0)
                {
                    continue;
                }

                if (dEvals.Any(e => e.Status is PerformanceEvaluationStatus.Submitted
                    or PerformanceEvaluationStatus.Final))
                {
                    submittedDepts++;
                }

                if (dEvals.All(e => e.Status is PerformanceEvaluationStatus.Final))
                {
                    approvedDepts++;
                }
            }

            var isLocked = p.Status is PeriodStatus.Locked or PeriodStatus.Closed;
            var hasDispute = periodEvals.Any(e => e.Status == PerformanceEvaluationStatus.Disputed);
            var readyToLock = !isLocked && !hasDispute && totalDepts > 0 && approvedDepts == totalDepts;

            string displayStatus;
            if (isLocked)
            {
                displayStatus = "LOCKED";
            }
            else if (readyToLock)
            {
                displayStatus = "PUBLISHED";
            }
            else if (submittedDepts > 0 || p.Status == PeriodStatus.InReview)
            {
                displayStatus = "IN_REVIEW";
            }
            else if (periodEvals.Count > 0)
            {
                displayStatus = "EVALUATING";
            }
            else
            {
                displayStatus = "IN_PROGRESS";
            }

            if (displayStatusFilter is not null && displayStatus != displayStatusFilter)
            {
                continue;
            }

            resultList.Add(new BranchEvaluationPeriodSummaryDto(
                p.Id,
                p.Code,
                p.Name,
                p.StartDate,
                p.EndDate,
                p.PeriodType.ToEnumString(),
                p.Status.ToEnumString(),
                displayStatus,
                QualityRatio: null,
                submittedDepts,
                approvedDepts,
                totalDepts,
                AppealWindow: null,
                CanOpen: displayStatus == "IN_REVIEW",
                CanLock: readyToLock,
                CanViewHistory: isLocked));
        }

        return new BranchEvaluationPeriodsOverviewDto(branch.Name, branch.Code, availableYears, resultList);
    }

    /// <summary>
    /// Saves evaluations together with their KPI detail rows. A request that lost a race with another one (the same
    /// evaluation or KPI row inserted twice, or a row changed or removed meanwhile) is a 409, not a server error.
    /// </summary>
    private async Task SaveEvaluationChangesAsync(string conflictMessage, CancellationToken cancellationToken)
    {
        try
        {
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateConcurrencyException)
        {
            throw new ConflictException(conflictMessage);
        }
        catch (DbUpdateException ex) when (PostgresConflict.IsUniqueViolation(ex))
        {
            throw new ConflictException(conflictMessage);
        }
    }

    /// <summary>
    /// The calibration roster shows the score stored with an evaluation that has one and is not a draft: a stored score is
    /// never replaced by a recalculation. A draft, or an employee without an evaluation, is scored by the calculator.
    /// </summary>
    private static bool KeepsStoredScore(PerformanceEvaluation? evaluation) =>
        evaluation?.TotalScore is not null && evaluation.Status != PerformanceEvaluationStatus.Draft;

    /// <summary>
    /// The scores shown in the calibration roster. A stored score is used as it is, for every column. Otherwise they come
    /// from the calculator; a score it cannot determine (no profile, or a profile without a root group) is null (N/A, never a default).
    /// </summary>
    private (decimal? BusinessScore, decimal? ServiceQualityScore, decimal? OperationsScore, decimal? QualitativeScore, decimal? TotalScore)
        ComputeEmployeeScores(PerformanceEvaluation? pe, PerformanceScoreResult? scored)
    {
        if (KeepsStoredScore(pe))
        {
            var qualScores = ParseStoredComment(pe!.Comment, logger).QualitativeScores;
            decimal? qualSum = qualScores.Count > 0 ? qualScores.Values.Average(q => q.Score) : null;
            decimal total = pe.TotalScore!.Value;
            return (total, total, total, qualSum, total);
        }

        if (scored is null)
        {
            return (null, null, null, null, null);
        }

        var (businessScore, serviceQualityScore, operationsScore) = scored.ComponentScores();
        var qualitativeScores = scored.Groups
            .Where(group => group.IsQualitative && group.Score.HasValue)
            .Select(group => group.Score!.Value)
            .ToList();
        decimal? qualitativeScore = qualitativeScores.Count > 0 ? qualitativeScores.Average() : null;

        return (businessScore, serviceQualityScore, operationsScore, qualitativeScore, scored.TotalScore);
    }

    private static GaussianDistributionDto ComputeGaussianBellCurve(
        List<CalibrationEmployeeRowDto> roster,
        SystemParametersOptions? options = null)
    {
        var opts = options ?? new SystemParametersOptions();
        // Only employees with a score take part in the distribution.
        var scores = roster.Where(r => r.TotalScore.HasValue).Select(r => r.TotalScore!.Value).ToList();
        var count = scores.Count;
        var mean = count > 0 ? Math.Round(scores.Average(), 2) : 50m;

        decimal stdDev = 15m;
        if (count > 1)
        {
            var variance = (double)scores.Average(s => (s - mean) * (s - mean));
            stdDev = variance > 0 ? Math.Max(1m, Math.Round((decimal)Math.Sqrt(variance), 2)) : 15m;
        }

        var points = new List<GaussianBellCurvePointDto>();
        var mu = (double)mean;
        var sigma = (double)stdDev;
        var sqrt2Pi = Math.Sqrt(2 * Math.PI);

        for (int x = 0; x <= 100; x += 5)
        {
            var diff = x - mu;
            var exponent = -0.5 * Math.Pow(diff / sigma, 2);
            var yVal = (1.0 / (sigma * sqrt2Pi)) * Math.Exp(exponent) * 1000.0;
            points.Add(new GaussianBellCurvePointDto(x, Math.Round((decimal)yVal, 2)));
        }

        return new GaussianDistributionDto(
            mean,
            stdDev,
            points,
            TargetTierAPercent: opts.TierAQuotaPercent,
            TargetTierBPercent: opts.TierBTargetPercent,
            TargetTierCPercent: opts.TierCTargetPercent,
            TargetTierDPercent: opts.TierDTargetPercent);
    }

    private static CalibrationQuotaDto ComputeCalibrationQuota(
        List<CalibrationEmployeeRowDto> roster,
        decimal tierAQuotaPercent = 20m)
    {
        // Only an employee with a tier (and not on PIP) counts toward the Tier A quota base.
        var count = roster.Count(r => r.CalibratedTier is not null && !r.IsOnPip);
        var maxTierA = count > 0 ? Math.Max(1, (int)Math.Ceiling(count * (tierAQuotaPercent / 100m))) : 0;
        var proposedA = roster.Count(r => r.ProposedTier is "A1" or "A2" or "A3");
        var calibA = roster.Count(r => r.CalibratedTier is "A1" or "A2" or "A3");
        var calibB = roster.Count(r => r.CalibratedTier == "B");
        var calibC = roster.Count(r => r.CalibratedTier == "C");
        var calibD = roster.Count(r => r.CalibratedTier == "D");

        var calibAPercent = count > 0 ? Math.Round(calibA * 100m / count, 1) : 0m;
        var calibBPercent = count > 0 ? Math.Round(calibB * 100m / count, 1) : 0m;
        var calibCPercent = count > 0 ? Math.Round(calibC * 100m / count, 1) : 0m;
        var calibDPercent = count > 0 ? Math.Round(calibD * 100m / count, 1) : 0m;

        var isCompliant = calibA <= maxTierA;
        var note = isCompliant
            ? (count > 0 && calibA == maxTierA ? $"Đạt trần định mức phân bổ Tier A (≤ {tierAQuotaPercent:0.#}%)" : $"Tuân thủ hạn ngạch phân bổ Tier A (≤ {tierAQuotaPercent:0.#}%)")
            : $"Vượt hạn ngạch Tier A: {calibA}/{maxTierA} suất ({calibAPercent}%)";

        return new CalibrationQuotaDto(
            TotalEmployees: count,
            MaxTierAQuota: maxTierA,
            ProposedTierACount: proposedA,
            CalibratedTierACount: calibA,
            CalibratedTierAPercent: calibAPercent,
            CalibratedTierBCount: calibB,
            CalibratedTierBPercent: calibBPercent,
            CalibratedTierCCount: calibC,
            CalibratedTierCPercent: calibCPercent,
            CalibratedTierDCount: calibD,
            CalibratedTierDPercent: calibDPercent,
            IsCompliant: isCompliant,
            ComplianceNote: note);
    }

    private async Task<EvaluationProfile?> FindProfileAsync(
        Guid jobPositionId,
        EvaluationPeriod period,
        CancellationToken cancellationToken)
    {
        var profiles = await LoadProfilesByPositionAsync([jobPositionId], period, cancellationToken);
        return profiles.GetValueOrDefault(jobPositionId);
    }

    /// <summary>
    /// Pick an approved profile (ACTIVE, or INACTIVE once superseded) for the period, preferring the version effective at the start.
    /// </summary>
    private async Task<Dictionary<Guid, EvaluationProfile>> LoadProfilesByPositionAsync(
        IEnumerable<Guid> jobPositionIds,
        EvaluationPeriod period,
        CancellationToken cancellationToken)
    {
        var ids = jobPositionIds.Distinct().ToList();
        var profiles = await db.EvaluationProfiles
            .AsNoTracking()
            .Include(ep => ep.EvaluationProfileItems)
                .ThenInclude(epi => epi.KpiDefinition)
                    .ThenInclude(kd => kd!.KpiGroup)
            .Where(ep => ids.Contains(ep.JobPositionId)
                && (ep.Status == EvaluationProfileStatus.Active
                    || (ep.Status == EvaluationProfileStatus.Inactive && ep.ApprovedAt != null))
                && ep.EffectiveFrom <= period.EndDate
                && (ep.EffectiveTo == null || ep.EffectiveTo >= period.StartDate))
            .ToListAsync(cancellationToken);

        return profiles
            .GroupBy(ep => ep.JobPositionId)
            .ToDictionary(
                g => g.Key,
                g => g
                    .OrderByDescending(ep => ep.EffectiveFrom <= period.StartDate)
                    .ThenByDescending(ep => ep.EffectiveFrom)
                    .ThenByDescending(ep => ep.Version)
                    .ThenBy(ep => ep.Id)
                    .First());
    }

    /// <summary>
    /// Throws unless the caller's evaluation:<paramref name="action"/> scope covers <paramref name="departmentId"/>.
    /// All bypasses the check; Dept/Branch cover the caller's department subtree (or branch subtree); Own and no grant cover nothing.
    /// </summary>
    private async Task EnsureDepartmentInScopeAsync(
        Guid actorAccountId,
        string action,
        Employee reviewer,
        Guid departmentId,
        CancellationToken cancellationToken)
    {
        if (!await IsDepartmentInScopeAsync(actorAccountId, action, reviewer, departmentId, cancellationToken))
        {
            throw new ForbiddenException("Bạn không có quyền thao tác đánh giá trên phòng ban/nhân sự này.");
        }
    }

    private async Task<bool> IsDepartmentInScopeAsync(
        Guid actorAccountId,
        string action,
        Employee reviewer,
        Guid departmentId,
        CancellationToken cancellationToken)
    {
        var granted = await permissions.GetEffectivePermissionsAsync(actorAccountId, cancellationToken);
        var level = AccessScope.LevelFor(granted, "evaluation", action);
        if (level >= AccessScope.AllLevel)
        {
            return true;
        }

        var hierarchy = await DepartmentHierarchy.LoadAsync(db.Departments.AsNoTracking(), cancellationToken);
        var covered = AccessScope.DepartmentsInScope(level, reviewer.DepartmentId, hierarchy);
        return covered is not null && covered.Contains(departmentId);
    }

    /// <summary>
    /// Departments the caller may submit evaluations for: null for every department (All), otherwise the Dept or
    /// Branch subtree, and an empty set when evaluation:submit is absent or only Own.
    /// </summary>
    private async Task<HashSet<Guid>?> DepartmentsInSubmitScopeAsync(
        Guid actorAccountId,
        Employee reviewer,
        DepartmentHierarchy hierarchy,
        CancellationToken cancellationToken)
    {
        var granted = await permissions.GetEffectivePermissionsAsync(actorAccountId, cancellationToken);
        var level = AccessScope.LevelFor(granted, "evaluation", "submit");
        return AccessScope.DepartmentsInScope(level, reviewer.DepartmentId, hierarchy);
    }

    private async Task<Employee> ResolveEmployeeAsync(Guid userId, CancellationToken cancellationToken)
    {
        var employee = await db.Employees
            .AsNoTracking()
            .Include(e => e.Account)
            .FirstOrDefaultAsync(e => e.Id == userId || e.Account!.Id == userId, cancellationToken);

        if (employee is null || employee.Status != EmployeeStatus.Active)
        {
            throw new UnauthorizedException("Không tìm thấy thông tin nhân viên hợp lệ hoặc tài khoản đã bị khóa.");
        }

        return employee;
    }

    /// <summary>The penalty of one risk event: the points QA entered, otherwise the amount of its severity.</summary>
    internal static decimal RiskPenalty(RiskEvent riskEvent, SystemParametersOptions? options = null)
        => riskEvent.PenaltyPoints ?? MapRiskPenalty(riskEvent.Severity, options);

    internal static decimal MapRiskPenalty(RiskEventSeverity severity, SystemParametersOptions? options = null) => severity switch
    {
        RiskEventSeverity.Critical => options?.RiskPenaltyCritical ?? 20m,
        RiskEventSeverity.High => options?.RiskPenaltyHigh ?? 10m,
        RiskEventSeverity.Medium => options?.RiskPenaltyMedium ?? 5m,
        RiskEventSeverity.Low => options?.RiskPenaltyLow ?? 2m,
        _ => 0m,
    };

    private async Task<(string? ProposedTier, IReadOnlyList<string>? Explanation)> EvaluateSingleRankingAsync(
        EvaluationPeriod? period,
        RankingSubjectInput subject,
        DowngradeConfiguration downgradeConfiguration,
        CancellationToken cancellationToken)
    {
        if (!subject.TotalScore.HasValue)
        {
            return (null, null);
        }

        var activePolicy = await TryLoadActiveRankingPolicyAsync(period, cancellationToken);
        if (activePolicy is not null)
        {
            var criteria = await EvaluationSettingsService.LoadCriteriaAsync(db, cancellationToken);
            var evaluated = RankingRuleEngine.EvaluateRoster([subject], activePolicy, criteria)[subject.EmployeeId];
            return (evaluated.ProposedTier, evaluated.Explanation);
        }

        var metrics = new TierMetrics(
            subject.TotalScore,
            subject.BusinessScore ?? subject.TotalScore,
            subject.ServiceQualityScore ?? subject.TotalScore,
            subject.OperationsScore ?? subject.TotalScore,
            subject.RiskEvents?.Count(r => r.Status != RiskEventStatus.Dismissed) ?? 0);
        var tier = TierDeterminer.DetermineTier(subject.TotalScore.Value, subject.RiskEvents, downgradeConfiguration, metrics);
        return (tier, BuildLegacyExplanation(subject.TotalScore.Value, tier, subject.RiskEvents, downgradeConfiguration));
    }

    private async Task<RankingPolicyDefinitionDto?> TryLoadActiveRankingPolicyAsync(
        EvaluationPeriod? period,
        CancellationToken cancellationToken)
    {
        if (period is not null
            && period.Status is PeriodStatus.Locked or PeriodStatus.Closed
            && !string.IsNullOrWhiteSpace(period.RankingPolicySnapshotJson))
        {
            return JsonSerializer.Deserialize<RankingPolicyDefinitionDto>(period.RankingPolicySnapshotJson, JsonOptions);
        }

        var hasStoredPolicy = await db.RankingPolicies.AsNoTracking()
            .AnyAsync(p => p.IsActive && !p.IsDeleted && (p.EvaluationPeriodId == null || (period != null && p.EvaluationPeriodId == period.Id)), cancellationToken);

        if (!hasStoredPolicy)
        {
            return null;
        }

        if (rankingPolicies is not null)
        {
            return await rankingPolicies.LoadEffectiveDefinitionAsync(period, cancellationToken);
        }

        var row = await db.RankingPolicies.AsNoTracking()
            .Where(p => p.IsActive && !p.IsDeleted && (period != null && p.EvaluationPeriodId == period.Id || p.EvaluationPeriodId == null))
            .OrderByDescending(p => p.EvaluationPeriodId != null)
            .ThenByDescending(p => p.Version)
            .FirstOrDefaultAsync(cancellationToken);

        return row is null ? null : JsonSerializer.Deserialize<RankingPolicyDefinitionDto>(row.PolicyJson, JsonOptions);
    }

    private static List<string> BuildLegacyExplanation(
        decimal score,
        string? proposedTier,
        IReadOnlyCollection<RiskEvent>? riskEvents,
        DowngradeConfiguration config)
    {
        var list = new List<string>
        {
            $"Điểm tổng hợp {score:0.##} đối chiếu thang điểm xếp hạng ({string.Join(", ", config.Tiers.Select(t => $"{t.TierCode} ≥ {t.MinScore:0.##}"))})",
        };
        if (riskEvents is not null && riskEvents.Any(r => r.Status != RiskEventStatus.Dismissed && r.Severity >= config.DowngradeTriggerSeverity))
        {
            list.Add($"Áp dụng hạ trần hạng tối đa {config.DowngradeCapTierCode} do có sự kiện rủi ro ≥ {config.DowngradeTriggerSeverity}");
        }

        if (proposedTier is not null)
        {
            list.Add($"Gợi ý cuối cùng: {proposedTier}");
        }

        return list;
    }

    /// <summary>Reads the tier thresholds (best first) and the downgrade setting. Missing configuration is an error, never a guess.</summary>
    private async Task<DowngradeConfiguration> LoadDowngradeConfigurationAsync(CancellationToken cancellationToken)
    {
        var tiers = await db.RankingTierThresholds
            .AsNoTracking()
            .OrderBy(t => t.RankOrder)
            .ToListAsync(cancellationToken);
        var downgrade = await db.Downgrades
            .AsNoTracking()
            .FirstOrDefaultAsync(cancellationToken);

        if (tiers.Count == 0 || downgrade is null)
        {
            throw new InvalidOperationException(
                "Chưa cấu hình xếp loại (ranking_tier_threshold, downgrade). Hãy chạy DbMigrator.");
        }

        var criteria = await EvaluationSettingsService.LoadCriteriaAsync(db, cancellationToken);
        return new DowngradeConfiguration(tiers, downgrade.TriggerSeverity, downgrade.CapTierCode, criteria);
    }

    /// <summary>Risk events of the given employees that happened inside the period and were not dismissed, grouped by employee.</summary>
    private async Task<Dictionary<Guid, List<RiskEvent>>> LoadRiskEventsByEmployeeAsync(
        List<Guid> employeeIds,
        EvaluationPeriod? period,
        CancellationToken cancellationToken)
    {
        if (period is null || employeeIds.Count == 0)
        {
            return [];
        }

        var periodStart = period.StartDate.ToDateTime(TimeOnly.MinValue, DateTimeKind.Utc);
        var periodEnd = period.EndDate.ToDateTime(TimeOnly.MaxValue, DateTimeKind.Utc);

        var riskEvents = await db.RiskEvents
            .AsNoTracking()
            .Where(re => employeeIds.Contains(re.EmployeeId)
                && re.OccurredAt >= periodStart
                && re.OccurredAt <= periodEnd
                && re.Status != RiskEventStatus.Dismissed)
            .ToListAsync(cancellationToken);

        return riskEvents.GroupBy(re => re.EmployeeId).ToDictionary(g => g.Key, g => g.ToList());
    }

    /// <summary>
    /// Content and configured-length check of the free-text fields of the evaluation form, run before anything is read or saved.
    /// </summary>
    private static void ValidateSubmitText(SubmitEvaluationRequestDto request, int maxCommentLength)
    {
        if (request.Comment is not null && request.Comment.Length > maxCommentLength)
        {
            throw new ValidationException($"Nhận xét không vượt quá {maxCommentLength} ký tự.");
        }

        if (request.CoachingPlan is not null && request.CoachingPlan.Length > maxCommentLength)
        {
            throw new ValidationException($"Kế hoạch kèm cặp không vượt quá {maxCommentLength} ký tự.");
        }

        EnsureNoMarkerSyntax(request.Comment, "Comment");
        EnsureNoMarkerSyntax(request.CoachingPlan, "CoachingPlan");
    }

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true,
    };

    [GeneratedRegex(@"<!--\s*COACHING_PLAN:\s*(.*?)\s*-->", RegexOptions.Singleline)]
    private static partial Regex CoachingPlanMarkerRegex();

    [GeneratedRegex(@"<!--\s*QUALITATIVE_JSON:\s*(.*?)\s*-->", RegexOptions.Singleline)]
    private static partial Regex QualitativeMarkerRegex();

    [GeneratedRegex(@"<!--\s*GENERAL_QUALITATIVE_SCORE:\s*(.*?)\s*-->", RegexOptions.Singleline)]
    private static partial Regex GeneralQualitativeScoreMarkerRegex();

    [GeneratedRegex(@"<!--\s*CALIBRATION_JSON:\s*(.*?)\s*-->", RegexOptions.Singleline)]
    private static partial Regex CalibrationMarkerRegex();

    [GeneratedRegex(@"<!--\s*RECALIBRATION_REASON:\s*(.*?)\s*-->", RegexOptions.Singleline)]
    private static partial Regex RecalibrationReasonMarkerRegex();

    [GeneratedRegex(@"<!--\s*APPROVAL_COMMENTS:\s*(.*?)\s*-->", RegexOptions.Singleline)]
    private static partial Regex ApprovalCommentsMarkerRegex();

    internal sealed record InternalCalibrationData(
        string CalibratedTier,
        string? Reason,
        bool CoachingFlag);

    internal sealed record StoredComment(
        string? Comment,
        string? CoachingPlan,
        Dictionary<Guid, QualitativeScoreInputDto> QualitativeScores,
        InternalCalibrationData? CalibrationData,
        string? RecalibrationReason,
        string? ApprovalComments,
        decimal? GeneralQualitativeScore = null);

    private static readonly Action<ILogger, Guid, Exception?> LogQualitativeEntryIgnored =
        LoggerMessage.Define<Guid>(
            LogLevel.Warning,
            new EventId(5, "QualitativeEntryIgnored"),
            "Stored qualitative score ignored (empty or duplicate evaluation profile item id {EvaluationProfileItemId})");

    private static readonly Action<ILogger, Exception?> LogQualitativeJsonUnreadable =
        LoggerMessage.Define(
            LogLevel.Warning,
            new EventId(6, "QualitativeJsonUnreadable"),
            "Stored qualitative scores could not be read and were ignored");

    internal static string? BuildStoredComment(
        string? comment,
        string? coachingPlan,
        List<QualitativeScoreInputDto>? qualitativeScores,
        InternalCalibrationData? calibrationData = null,
        string? recalibrationReason = null,
        string? approvalComments = null,
        decimal? generalQualitativeScore = null)
    {
        var trimmedComment = comment?.Trim();
        var markers = new List<string>();

        if (!string.IsNullOrWhiteSpace(coachingPlan))
        {
            markers.Add($"<!-- COACHING_PLAN: {coachingPlan.Trim()} -->");
        }

        if (generalQualitativeScore.HasValue)
        {
            markers.Add($"<!-- GENERAL_QUALITATIVE_SCORE: {generalQualitativeScore.Value.ToString(CultureInfo.InvariantCulture)} -->");
        }

        if (qualitativeScores is { Count: > 0 })
        {
            var json = JsonSerializer.Serialize(qualitativeScores, JsonOptions);
            markers.Add($"<!-- QUALITATIVE_JSON: {json} -->");
        }

        if (calibrationData is not null)
        {
            var json = JsonSerializer.Serialize(calibrationData, JsonOptions);
            markers.Add($"<!-- CALIBRATION_JSON: {json} -->");
        }

        if (!string.IsNullOrWhiteSpace(recalibrationReason))
        {
            markers.Add($"<!-- RECALIBRATION_REASON: {recalibrationReason.Trim()} -->");
        }

        if (!string.IsNullOrWhiteSpace(approvalComments))
        {
            markers.Add($"<!-- APPROVAL_COMMENTS: {approvalComments.Trim()} -->");
        }

        if (markers.Count == 0)
        {
            return trimmedComment;
        }

        var markerBlock = string.Join("\n", markers);
        return string.IsNullOrWhiteSpace(trimmedComment)
            ? markerBlock
            : $"{trimmedComment}\n\n{markerBlock}";
    }

    /// <summary>
    /// Replaces (or removes, when <paramref name="value"/> is blank) a single marker and returns every other part of
    /// the stored comment untouched. Unlike a parse/rebuild round trip, it keeps stored data the reader skips
    /// (legacy or malformed qualitative entries), so a write that does not own a marker never discards it.
    /// </summary>
    internal static string? SetStoredMarker(string? storedComment, Regex markerRegex, string markerName, string? value)
    {
        var working = storedComment ?? string.Empty;

        foreach (var match in markerRegex.Matches(working).Reverse())
        {
            var start = match.Index > 0 && working[match.Index - 1] == '\n' ? match.Index - 1 : match.Index;
            working = working.Remove(start, match.Index + match.Length - start);
        }

        working = working.Trim();

        if (string.IsNullOrWhiteSpace(value))
        {
            return working.Length == 0 ? null : working;
        }

        var marker = $"<!-- {markerName}: {value.Trim()} -->";
        if (working.Length == 0)
        {
            return marker;
        }

        return working.EndsWith("-->", StringComparison.Ordinal)
            ? $"{working}\n{marker}"
            : $"{working}\n\n{marker}";
    }

    /// <summary>
    /// Free text is stored in the same column as the system markers, so text that contains the marker delimiters is
    /// refused: a reviewer's words can never be read back as a calibration tier, reason or approval comment.
    /// </summary>
    internal static void EnsureNoMarkerSyntax(string? text, string fieldName)
    {
        if (text is not null && (text.Contains("<!--", StringComparison.Ordinal) || text.Contains("-->", StringComparison.Ordinal)))
        {
            throw new ValidationException($"{fieldName} không được chứa ký tự \"<!--\" hoặc \"-->\".");
        }
    }

    internal static StoredComment ParseStoredComment(string? storedComment, ILogger logger)
    {
        // Qualitative scores saved before the profile became a tree are keyed by the catalog group id, which the
        // tree no longer knows; they deserialize to an empty id and are skipped here (and logged), never scored.
        // Skipping is read-only: writers other than the form save must use SetStoredMarker, not a parse/rebuild.
        if (string.IsNullOrWhiteSpace(storedComment))
        {
            return new StoredComment(null, null, new(), null, null, null);
        }

        var working = storedComment;
        string? coachingPlan = null;
        var qualDict = new Dictionary<Guid, QualitativeScoreInputDto>();
        InternalCalibrationData? calibData = null;
        string? recalibrationReason = null;
        string? approvalComments = null;

        var coachMatch = CoachingPlanMarkerRegex().Match(working);
        if (coachMatch.Success)
        {
            coachingPlan = coachMatch.Groups[1].Value.Trim();
            working = working.Replace(coachMatch.Value, "");
        }

        var qualMatch = QualitativeMarkerRegex().Match(working);
        if (qualMatch.Success)
        {
            try
            {
                var json = qualMatch.Groups[1].Value.Trim();
                var items = JsonSerializer.Deserialize<List<QualitativeScoreInputDto>>(json, JsonOptions) ?? new();
                foreach (var item in items)
                {
                    if (item.EvaluationProfileItemId == Guid.Empty || !qualDict.TryAdd(item.EvaluationProfileItemId, item))
                    {
                        LogQualitativeEntryIgnored(logger, item.EvaluationProfileItemId, null);
                    }
                }
            }
            catch (JsonException ex)
            {
                LogQualitativeJsonUnreadable(logger, ex);
            }
            working = working.Replace(qualMatch.Value, "");
        }

        var calibMatch = CalibrationMarkerRegex().Match(working);
        if (calibMatch.Success)
        {
            try
            {
                var json = calibMatch.Groups[1].Value.Trim();
                calibData = JsonSerializer.Deserialize<InternalCalibrationData>(json, JsonOptions);
            }
            catch
            {
                // ignore malformed calibration JSON
            }
            working = working.Replace(calibMatch.Value, "");
        }

        var recalibMatch = RecalibrationReasonMarkerRegex().Match(working);
        if (recalibMatch.Success)
        {
            recalibrationReason = recalibMatch.Groups[1].Value.Trim();
            working = working.Replace(recalibMatch.Value, "");
        }

        var approvalMatch = ApprovalCommentsMarkerRegex().Match(working);
        if (approvalMatch.Success)
        {
            approvalComments = approvalMatch.Groups[1].Value.Trim();
            working = working.Replace(approvalMatch.Value, "");
        }

        decimal? generalQualitativeScore = null;
        var generalMatch = GeneralQualitativeScoreMarkerRegex().Match(working);
        if (generalMatch.Success)
        {
            if (decimal.TryParse(generalMatch.Groups[1].Value.Trim(), NumberStyles.Number, CultureInfo.InvariantCulture, out var parsed))
            {
                generalQualitativeScore = parsed;
            }

            working = working.Replace(generalMatch.Value, "");
        }

        var clean = working.Trim();
        return new StoredComment(
            string.IsNullOrEmpty(clean) ? null : clean,
            coachingPlan,
            qualDict,
            calibData,
            recalibrationReason,
            approvalComments,
            generalQualitativeScore);
    }

    public async Task<PersonalEvaluationViewDto> GetPersonalEvaluationAsync(
        Guid? periodId,
        Guid currentUserId,
        CancellationToken cancellationToken = default)
    {
        var userEmployee = await ResolveEmployeeAsync(currentUserId, cancellationToken);
        var employee = await db.Employees
            .AsNoTracking()
            .Include(e => e.Department)
            .Include(e => e.JobPosition)
            .FirstOrDefaultAsync(e => e.Id == userEmployee.Id, cancellationToken)
            ?? throw new NotFoundException("Nhân viên", userEmployee.Id);

        EvaluationPeriod? period = null;
        if (periodId.HasValue)
        {
            period = await db.EvaluationPeriods
                .AsNoTracking()
                .FirstOrDefaultAsync(p => p.Id == periodId.Value, cancellationToken)
                ?? throw new NotFoundException("Kỳ đánh giá", periodId.Value);
        }
        else
        {
            // Default to the latest evaluation of a period that has already started (UTC+7 business day),
            // so a future period with pre-created data is never opened by default.
            var today = DateOnly.FromDateTime(timeProvider.GetUtcNow().ToOffset(TimeSpan.FromHours(7)).DateTime);
            var latestEvalPeriodId = await db.PerformanceEvaluations
                .AsNoTracking()
                .Where(pe => pe.EmployeeId == employee.Id && pe.EvaluationPeriod.StartDate <= today)
                .OrderByDescending(pe => pe.EvaluationPeriod.StartDate)
                .Select(pe => (Guid?)pe.EvaluationPeriodId)
                .FirstOrDefaultAsync(cancellationToken);

            if (latestEvalPeriodId.HasValue)
            {
                period = await db.EvaluationPeriods
                    .AsNoTracking()
                    .FirstOrDefaultAsync(p => p.Id == latestEvalPeriodId.Value, cancellationToken);
            }

            period ??= await db.EvaluationPeriods
                .AsNoTracking()
                .Where(p => p.PeriodType != PeriodType.Day && p.StartDate <= today)
                .OrderByDescending(p => p.StartDate)
                .FirstOrDefaultAsync(cancellationToken);

            if (period is null)
            {
                throw new NotFoundException("Kỳ đánh giá", Guid.Empty);
            }
        }

        var profile = await FindProfileAsync(employee.JobPositionId, period, cancellationToken);

        var existingEvaluation = await db.PerformanceEvaluations
            .AsNoTracking()
            .FirstOrDefaultAsync(pe => pe.EmployeeId == employee.Id && pe.EvaluationPeriodId == period.Id, cancellationToken);

        var stored = ParseStoredComment(existingEvaluation?.Comment, logger);
        var isStaticSnapshot = period.Status is PeriodStatus.Locked or PeriodStatus.Closed;
        var snapshot = isStaticSnapshot ? TryDeserializeSnapshot(existingEvaluation?.SnapshotJson) : null;

        PerformanceScoreResult? scored = null;
        if (snapshot is null && profile is not null)
        {
            var subjects = new[]
            {
                new PerformanceScoreSubject(employee.Id, employee.DepartmentId, profile, stored.QualitativeScores)
            };
            var scoredMap = await calculator.CalculateAsync(subjects, period, cancellationToken);
            scoredMap.TryGetValue(employee.Id, out scored);
        }

        var keepsStoredScore = existingEvaluation is not null
            && existingEvaluation.Status is not (PerformanceEvaluationStatus.Draft or PerformanceEvaluationStatus.Calculated);
        var totalPeScore = snapshot?.TotalScore ?? (keepsStoredScore ? existingEvaluation!.TotalScore : scored?.TotalScore);

        var downgradeConfig = await LoadDowngradeConfigurationAsync(cancellationToken);
        var isFinal = existingEvaluation?.Status == PerformanceEvaluationStatus.Final && existingEvaluation is not null;
        var finalTier = isFinal ? (snapshot?.FinalTier ?? ResolveFinalTierCode(existingEvaluation!)) : null;
        var allTiers = downgradeConfig.Tiers.Select(t => t.TierCode).ToList();

        // Anonymous Peer Ranking (BR-36, NFR-07)
        var peerEmployees = await db.Employees
            .AsNoTracking()
            .Where(e => e.DepartmentId == employee.DepartmentId
                && e.JobPositionId == employee.JobPositionId
                && e.Status == EmployeeStatus.Active)
            .Select(e => e.Id)
            .ToListAsync(cancellationToken);

        var peerEvaluations = await db.PerformanceEvaluations
            .AsNoTracking()
            .Where(pe => pe.EvaluationPeriodId == period.Id && peerEmployees.Contains(pe.EmployeeId))
            .Select(pe => new { pe.EmployeeId, pe.TotalScore })
            .ToListAsync(cancellationToken);

        var peerScoreMap = new Dictionary<Guid, decimal>(peerEmployees.Count);
        foreach (var pe in peerEvaluations)
        {
            peerScoreMap[pe.EmployeeId] = pe.TotalScore ?? 0m;
        }
        if (totalPeScore.HasValue)
        {
            peerScoreMap[employee.Id] = totalPeScore.Value;
        }

        var totalPeers = Math.Max(1, peerEmployees.Count);
        var myScore = peerScoreMap.TryGetValue(employee.Id, out var resolvedScore) ? resolvedScore : 0m;
        var higherScoreCount = peerEmployees
            .Where(empId => empId != employee.Id)
            .Count(empId => (peerScoreMap.TryGetValue(empId, out var peerScore) ? peerScore : 0m) > myScore);
        var rank = higherScoreCount + 1;
        var percentile = (int)Math.Max(1, Math.Ceiling((decimal)rank / totalPeers * 100m));

        var rankingPercentile = $"Top {percentile}%";
        var rankingRoleTitle = employee.JobPosition?.Title ?? "Nhân viên";
        var finalRankingPercentile = isFinal ? rankingPercentile : null;
        var finalRankingPosition = isFinal ? (int?)rank : null;
        var finalRankingTotalEmployees = isFinal ? (int?)totalPeers : null;

        // Previous period comparison
        var previousPeriod = await db.EvaluationPeriods
            .AsNoTracking()
            .Where(p => p.PeriodType == period.PeriodType && p.StartDate < period.StartDate)
            .OrderByDescending(p => p.StartDate)
            .FirstOrDefaultAsync(cancellationToken);

        decimal? previousPeriodScore = null;
        string? previousPeriodName = null;
        decimal? scoreDelta = null;

        if (previousPeriod is not null)
        {
            var prevPe = await db.PerformanceEvaluations
                .AsNoTracking()
                .FirstOrDefaultAsync(pe => pe.EmployeeId == employee.Id && pe.EvaluationPeriodId == previousPeriod.Id, cancellationToken);
            if (prevPe?.TotalScore.HasValue == true)
            {
                previousPeriodScore = prevPe.TotalScore.Value;
                previousPeriodName = previousPeriod.Name;
                if (totalPeScore.HasValue)
                {
                    scoreDelta = Math.Round(totalPeScore.Value - previousPeriodScore.Value, 1);
                }
            }
        }

        // Criteria mapping
        var previousKpiScores = await LoadComparisonKpiScoresAsync(employee, previousPeriod, cancellationToken);
        var criteria = new List<PersonalEvaluationCriteriaItemDto>();
        var criteriaGroups = new List<PersonalEvaluationCriteriaGroupDto>();
        if (scored is not null)
        {
            foreach (var group in scored.Groups)
            {
                var groupCriteria = new List<PersonalEvaluationCriteriaItemDto>();
                if (group.Kpis.Count == 0)
                {
                    var item = new PersonalEvaluationCriteriaItemDto(
                        group.EvaluationProfileItemId,
                        group.Name,
                        group.WeightPercent,
                        "—",
                        group.QualitativeScore ?? group.Score,
                        group.Score.HasValue ? Math.Round(group.Score.Value * group.WeightPercent / 100m, 1) : null,
                        HasDrilldown: false,
                        KpiDefinitionId: null,
                        TargetDisplay: "—",
                        ActualDisplay: "—");
                    criteria.Add(item);
                    groupCriteria.Add(item);
                }
                else
                {
                    foreach (var kpi in group.Kpis)
                    {
                        var effectiveWeight = group.Kpis.Count == 1
                            ? group.WeightPercent
                            : Math.Round(group.WeightPercent * kpi.SharePercent / 100m, 1);

                        var displayedTarget = kpi.TargetValue is > 0m ? kpi.TargetValue : null;
                        var displayedActual = kpi.ResolvedActualValue ?? kpi.ActualValue;
                        var targetDisplay = displayedTarget.HasValue
                            ? FormatMetricDisplay(displayedTarget.Value, kpi.Unit)
                            : "—";
                        var actualDisplay = displayedActual.HasValue
                            ? FormatMetricDisplay(displayedActual.Value, kpi.Unit)
                            : "—";
                        var actualTargetStr = displayedTarget.HasValue || displayedActual.HasValue
                            ? $"{(displayedActual.HasValue ? FormatMetricValue(displayedActual.Value) : "—")} / {(displayedTarget.HasValue ? FormatMetricValue(displayedTarget.Value) : "—")} {kpi.Unit}".Trim()
                            : "—";

                        var kpiScore = kpi.ComponentScore;
                        var weightedScore = kpiScore.HasValue
                            ? Math.Round(kpiScore.Value * effectiveWeight / 100m, 1)
                            : (decimal?)null;

                        var item = new PersonalEvaluationCriteriaItemDto(
                            kpi.KpiDefinitionId,
                            kpi.Name,
                            effectiveWeight,
                            actualTargetStr,
                            kpiScore,
                            weightedScore,
                            HasDrilldown: kpi.ActualValue.HasValue,
                            KpiDefinitionId: kpi.KpiDefinitionId,
                            BaselinePoints: kpi.BaselinePoints,
                            WeightedActualPoints: kpi.WeightedActualValue,
                            IsBaselineMet: kpi.IsBaselineMet,
                            IsIncentiveEligible: kpi.IsIncentiveEligible,
                            TargetDisplay: targetDisplay,
                            ActualDisplay: actualDisplay,
                            CapPoints: kpi.CapPoints,
                            PreviousScore: previousKpiScores.GetValueOrDefault(kpi.KpiDefinitionId) is { } previousKpiScore
                                ? Math.Round(previousKpiScore * effectiveWeight / 100m, 1)
                                : null);
                        criteria.Add(item);
                        groupCriteria.Add(item);
                    }
                }

                criteriaGroups.Add(new PersonalEvaluationCriteriaGroupDto(
                    group.EvaluationProfileItemId,
                    group.CatalogGroupCode,
                    group.Name,
                    group.WeightPercent,
                    group.Score,
                    groupCriteria));
            }
        }

        // Appeal deadline & status (configured via SystemParametersOptions.AppealWindowDays)
        var appealWindowDays = Math.Max(1, Params.AppealWindowDays);
        var now = timeProvider.GetUtcNow();
        var lockDate = RankingLockDate(period, Params.RankingLockDay);
        var effectiveLockDate = lockDate;

        if (existingEvaluation?.NumbersPublishedAt.HasValue == true)
        {
            var pubDate = DateOnly.FromDateTime(existingEvaluation.NumbersPublishedAt.Value.UtcDateTime);
            if (pubDate > effectiveLockDate)
            {
                effectiveLockDate = pubDate;
            }
        }
        else if (existingEvaluation?.CalculatedAt.HasValue == true)
        {
            var calcDate = DateOnly.FromDateTime(existingEvaluation.CalculatedAt.Value.UtcDateTime);
            if (calcDate > effectiveLockDate)
            {
                effectiveLockDate = calcDate;
            }
        }
        else if (existingEvaluation != null && existingEvaluation.UpdatedAt != default)
        {
            var updateDate = DateOnly.FromDateTime(existingEvaluation.UpdatedAt.UtcDateTime);
            if (updateDate > effectiveLockDate)
            {
                effectiveLockDate = updateDate;
            }
        }

        var appealDeadline = effectiveLockDate.AddDays(appealWindowDays).ToDateTime(new TimeOnly(23, 59, 59), DateTimeKind.Utc);
        var remainingDays = Math.Max(0, (int)Math.Ceiling((appealDeadline - now.UtcDateTime).TotalDays));
        var evalStatus = (existingEvaluation?.Status ?? PerformanceEvaluationStatus.Draft).ToEnumString();
        var canAppealStatus = existingEvaluation?.Status is PerformanceEvaluationStatus.Draft or PerformanceEvaluationStatus.Calculated or PerformanceEvaluationStatus.Disputed;
        var isEarlyAppeal = existingEvaluation?.Status == PerformanceEvaluationStatus.Draft && existingEvaluation.NumbersPublishedAt is null;
        var isAppealOpen = canAppealStatus && !isStaticSnapshot && period.Status is not (PeriodStatus.Locked or PeriodStatus.Closed);
        var canAppeal = isAppealOpen && (isEarlyAppeal || remainingDays > 0);
        var appealDeadlineText = canAppeal
            ? $"23:59 {appealDeadline.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture)}"
            : "—";
        if (!isAppealOpen)
        {
            remainingDays = 0;
        }

        var managerFeedback = stored.Comment;
        var riskPenalty = snapshot?.RiskPenalty ?? scored?.RiskPenalty ?? 0m;

        // Summaries for header cards (matching /form)
        var kpiMetThreshold = Params.EvalKpiMetThresholdPercent;
        var kpiNearThreshold = Params.EvalKpiNearThresholdPercent;
        EvaluationCriteriaSummaryDto criteriaSummary;
        if (snapshot?.CriteriaGroups is { Count: > 0 } snapGroups)
        {
            foreach (var sg in snapGroups)
            {
                var groupCriteria = sg.KpiItems.Select(k => new PersonalEvaluationCriteriaItemDto(
                    k.KpiDefinitionId,
                    k.KpiName,
                    k.WeightPercent,
                    k.ActualValue.HasValue && k.TargetValue.HasValue ? $"{k.ActualValue.Value:0.#}/{k.TargetValue.Value:0.#}" : "—",
                    k.AchievementPercent,
                    k.ComponentScore,
                    HasDrilldown: k.ActualValue.HasValue,
                    KpiDefinitionId: k.KpiDefinitionId,
                    BaselinePoints: k.BaselinePoints,
                    WeightedActualPoints: k.WeightedActualPoints,
                    IsBaselineMet: k.IsBaselineMet,
                    IsIncentiveEligible: k.IsIncentiveEligible,
                    TargetDisplay: k.TargetValue?.ToString("0.#", CultureInfo.InvariantCulture) ?? "—",
                    ActualDisplay: k.ActualValue?.ToString("0.#", CultureInfo.InvariantCulture) ?? "—",
                    CapPoints: k.CapPoints)).ToList();
                criteria.AddRange(groupCriteria);
                criteriaGroups.Add(new PersonalEvaluationCriteriaGroupDto(
                    sg.EvaluationProfileItemId,
                    sg.GroupCode,
                    sg.GroupName,
                    sg.WeightPercent,
                    sg.GroupScore,
                    groupCriteria));
            }
            criteriaSummary = snapshot.CriteriaSummary ?? new EvaluationCriteriaSummaryDto(0, 0, 0, criteria.Count, null);
        }
        else
        {
            var allScoredKpis = scored?.Groups.SelectMany(g => g.Kpis).ToList() ?? [];
            var achievedCount = allScoredKpis.Count(k => k.AchievementPercentCapped.HasValue && k.AchievementPercentCapped.Value >= kpiMetThreshold);
            var nearCount = allScoredKpis.Count(k => k.AchievementPercentCapped.HasValue && k.AchievementPercentCapped.Value < kpiMetThreshold && k.AchievementPercentCapped.Value >= kpiNearThreshold);
            var totalCriteriaCount = allScoredKpis.Count;
            var belowCount = totalCriteriaCount - achievedCount - nearCount;
            decimal? achievedRatePercent = totalCriteriaCount > 0
                ? Math.Round((decimal)achievedCount * 100m / totalCriteriaCount, 1, MidpointRounding.AwayFromZero)
                : null;
            criteriaSummary = new EvaluationCriteriaSummaryDto(
                achievedCount,
                nearCount,
                belowCount,
                totalCriteriaCount,
                achievedRatePercent);
        }

        var slaSummary = snapshot?.SlaSummary ?? await LoadEmployeeSlaSummaryAsync(employee.Id, period, cancellationToken);
        var riskDtos = snapshot?.RiskEvents.ToList() ?? (scored?.RiskEvents ?? [])
            .Select(r => new EvaluationRiskEventDto(
                r.Id,
                r.Code,
                r.EventType,
                r.Description,
                r.Severity.ToString().ToUpperInvariant(),
                RiskPenalty(r, parameters?.Value),
                r.OccurredAt))
            .ToList();
        var riskCount = riskDtos.Count;

        return new PersonalEvaluationViewDto(
            PeriodId: period.Id,
            PeriodName: period.Name,
            PeriodCode: period.Code,
            Status: evalStatus,
            AppealDeadlineText: appealDeadlineText,
            AppealRemainingDays: remainingDays,
            CanAppeal: canAppeal,
            TotalPeScore: totalPeScore,
            ScoreDelta: scoreDelta,
            PreviousPeriodName: previousPeriodName,
            PreviousPeriodScore: previousPeriodScore,
            Tier: finalTier,
            AllTiers: allTiers,
            RankingPercentile: finalRankingPercentile,
            RankingPosition: finalRankingPosition,
            RankingTotalEmployees: finalRankingTotalEmployees,
            RankingRoleTitle: rankingRoleTitle,
            Criteria: criteria,
            QualityRatio: null,
            RiskPenalty: riskPenalty,
            ManagerFeedback: managerFeedback,
            CriteriaGroups: criteriaGroups,
            CriteriaSummary: criteriaSummary,
            SlaSummary: slaSummary,
            RiskCount: riskCount,
            RiskEvents: riskDtos,
            FocusKpis: await EvaluationPeriodService.ResolveFocusKpiSummariesAsync(db, period.FocusKpiIds, cancellationToken),
            EvaluationId: existingEvaluation?.Id,
            PeriodStatus: period.Status.ToEnumString(),
            IsStaticSnapshot: snapshot is not null || isStaticSnapshot,
            NumbersPublishedAt: existingEvaluation?.NumbersPublishedAt,
            AppealWindowDays: appealWindowDays);
    }

    private string ResolveFinalTierCode(PerformanceEvaluation pe)
    {
        return pe.FinalTier ?? ParseStoredComment(pe.Comment, logger).CalibrationData?.CalibratedTier ?? "B";
    }

    public async Task<IReadOnlyList<PersonalCriteriaLedgerItemDto>> GetPersonalCriteriaLedgerAsync(
        Guid periodId,
        Guid criteriaId,
        Guid currentUserId,
        CancellationToken cancellationToken = default)
    {
        var employee = await ResolveEmployeeAsync(currentUserId, cancellationToken);
        var period = await db.EvaluationPeriods
            .AsNoTracking()
            .FirstOrDefaultAsync(p => p.Id == periodId, cancellationToken)
            ?? throw new NotFoundException("Kỳ đánh giá", periodId);

        var actualProgresses = await db.ActualProgresses
            .AsNoTracking()
            .Where(a => a.TargetAssignment.EmployeeId == employee.Id
                && (a.TargetAssignment.KpiDefinitionId == criteriaId || a.TargetAssignmentId == criteriaId)
                && a.Status == ActualProgressStatus.Valid
                && a.ProgressDate >= period.StartDate
                && a.ProgressDate <= period.EndDate)
            .OrderByDescending(a => a.ProgressDate)
            .ThenBy(a => a.Id)
            .Include(a => a.WorkResultItems)
                .ThenInclude(wri => wri.VerifiedWorkResult)
                    .ThenInclude(vwr => vwr!.WorkTransaction)
                        .ThenInclude(wt => wt!.ImportedTransaction)
            .Include(a => a.WorkResultItems)
                .ThenInclude(wri => wri.VerifiedWorkResult)
                    .ThenInclude(vwr => vwr!.WorkTransaction)
                        .ThenInclude(wt => wt!.Work)
            .Include(a => a.WorkResultItems)
                .ThenInclude(wri => wri.VerifiedWorkResult)
                    .ThenInclude(vwr => vwr!.Verification)
                        .ThenInclude(v => v!.ResultSubmission)
                            .ThenInclude(rs => rs.Work)
            .ToListAsync(cancellationToken);

        var items = new List<PersonalCriteriaLedgerItemDto>();

        foreach (var ap in actualProgresses)
        {
            if (ap.WorkResultItems.Count > 0)
            {
                foreach (var wri in ap.WorkResultItems)
                {
                    var wt = wri.VerifiedWorkResult?.WorkTransaction;
                    var it = wt?.ImportedTransaction;
                    var work = wt?.Work ?? wri.VerifiedWorkResult?.Verification?.ResultSubmission.Work;

                    var txCode = wt?.TransactionCode
                        ?? $"VR-{wri.VerifiedWorkResultId.ToString()[..8].ToUpperInvariant()}";

                    var occurredOn = it?.TransactionDate
                        ?? (wri.VerifiedWorkResult is { } vwr ? DateOnly.FromDateTime(vwr.VerifiedAt.UtcDateTime) : ap.ProgressDate);

                    var amount = it is not null
                        ? $"{it.Amount.ToString("N0", CultureInfo.InvariantCulture)} VND"
                        : wri.Value.ToString("N0", CultureInfo.InvariantCulture);

                    items.Add(new PersonalCriteriaLedgerItemDto(
                        Id: wri.Id,
                        TxCode: txCode,
                        Date: occurredOn.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture),
                        Amount: amount,
                        KpiContribution: wri.Value,
                        Status: wt?.Status ?? "VALID",
                        OccurredOn: occurredOn.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
                        WorkId: work?.Id,
                        WorkCode: work?.Code,
                        WorkTitle: work?.Title));
                }
            }
            else
            {
                items.Add(new PersonalCriteriaLedgerItemDto(
                    Id: ap.Id,
                    TxCode: $"AP-{ap.Id.ToString()[..8].ToUpperInvariant()}",
                    Date: ap.ProgressDate.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture),
                    Amount: ap.Value.ToString("N0", CultureInfo.InvariantCulture),
                    KpiContribution: ap.Value,
                    Status: "VALID",
                    OccurredOn: ap.ProgressDate.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)));
            }
        }

        return items;
    }

    private static string FormatMetricValue(decimal value) =>
        Math.Round(value, 2, MidpointRounding.ToEven).ToString("#,##0.##", CultureInfo.InvariantCulture);

    private static string FormatMetricDisplay(decimal value, string? unit) =>
        string.IsNullOrWhiteSpace(unit)
            ? FormatMetricValue(value)
            : $"{FormatMetricValue(value)} {unit.Trim()}";
}
