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

        var foundPeriod = await db.EvaluationPeriods
            .AsNoTracking()
            .FirstOrDefaultAsync(p => p.Id == periodId, cancellationToken);

        // An employee reads only their own form; anyone else needs evaluation:read over the department owning the
        // evaluation of the period (review 5D M1). The scope is checked before an unknown period is reported.
        var ownerDepartmentId = foundPeriod is null
            ? employee.DepartmentId
            : await EvaluationRoster.OwningDepartmentIdAsync(db, employee.Id, foundPeriod, cancellationToken);
        if (employee.Id != reviewer.Id)
        {
            await EnsureDepartmentInScopeAsync(currentUserId, "read", reviewer, ownerDepartmentId, cancellationToken);
        }

        var period = foundPeriod ?? throw new NotFoundException("Kỳ đánh giá", periodId);

        var existingEvaluation = await db.PerformanceEvaluations
            .AsNoTracking()
            .FirstOrDefaultAsync(pe => pe.EmployeeId == employeeId && pe.EvaluationPeriodId == periodId, cancellationToken);

        var stored = ParseStoredComment(existingEvaluation?.Comment, logger);
        var isStaticSnapshot = period.Status is PeriodStatus.Locked or PeriodStatus.Closed;
        // M9/M10: a published or locked result reads its snapshot first, with the evaluation's own profile; the profile of
        // the current position is not needed and the department and position are the frozen ones.
        var frozen = TryDeserializeSnapshot(existingEvaluation?.SnapshotJson);
        var snapshot = frozen is not null && (isStaticSnapshot || IsPublishedSnapshot(frozen)) ? frozen : null;
        var profile = (snapshot is not null
                ? await db.EvaluationProfiles.AsNoTracking().FirstOrDefaultAsync(p => p.Id == existingEvaluation!.EvaluationProfileId, cancellationToken)
                : await FindProfileAsync(employee.JobPositionId, period, cancellationToken))
            ?? throw ProfileMissing(period, employee.JobPosition.Title);

        List<EvaluationRiskEventDto> riskDtos;
        decimal totalRiskPenalty;
        List<EvaluationCriterionGroupDto> criteriaGroups;
        decimal? businessScore;
        decimal? serviceQualityScore;
        decimal? operationsScore;
        decimal? weightedKpiScore;
        IReadOnlyList<ScoreBlockerDto> blockers = [];
        decimal? totalScore;

        if (snapshot is not null)
        {
            riskDtos = snapshot.RiskEvents?.ToList() ?? [];
            totalRiskPenalty = snapshot.RiskPenalty;
            criteriaGroups = snapshot.CriteriaGroups?.ToList() ?? [];
            businessScore = snapshot.BusinessScore;
            serviceQualityScore = snapshot.ServiceQualityScore;
            operationsScore = snapshot.OperationsScore;
            weightedKpiScore = snapshot.WeightedKpiScore;
            totalScore = snapshot.TotalScore ?? existingEvaluation?.TotalScore;
        }
        else
        {
            // The form collects no qualitative score: a profile that still has such a group cannot reach an official total.
            var scored = (await calculator.CalculateAsync(
                [new PerformanceScoreSubject(employee.Id, ownerDepartmentId, profile, new Dictionary<Guid, QualitativeScoreInputDto>())],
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
            criteriaGroups = new List<EvaluationCriterionGroupDto>();
            (businessScore, serviceQualityScore, operationsScore) = scored.ComponentScores();

            foreach (var group in quantitativeGroups)
            {
                // A KPI without a target or progress has no value to show (N/A, never a zero); it keeps its configured share.
                var kpiItemDtos = group.Kpis.Select(ToKpiItemDto).ToList();

                criteriaGroups.Add(new EvaluationCriterionGroupDto(
                    group.EvaluationProfileItemId,
                    group.CatalogGroupCode,
                    group.Name,
                    group.WeightPercent,
                    group.Score,
                    kpiItemDtos));
            }

            weightedKpiScore = scored.WeightedScore;
            blockers = scored.Blockers;

            // A draft or calculated evaluation shows the score just calculated, so every group adds up to the total. One that
            // was sent for review or went further keeps the score stored with it: a stored score is never replaced.
            var keepsStoredScore = existingEvaluation is not null
                && existingEvaluation.Status is not (PerformanceEvaluationStatus.Draft or PerformanceEvaluationStatus.Calculated);
            // Nobody without an evaluation gets a score once the period is locked (N28).
            totalScore = keepsStoredScore || isStaticSnapshot ? existingEvaluation?.TotalScore : scored.TotalScore;
        }

        var employeeDto = new EvaluationEmployeeDto(
            employee.Id,
            employee.EmployeeCode,
            employee.FullName,
            snapshot?.DepartmentName ?? employee.Department?.Name ?? string.Empty,
            snapshot?.DepartmentId ?? employee.DepartmentId,
            snapshot?.JobPositionTitle ?? employee.JobPosition?.Title ?? string.Empty,
            snapshot?.JobPositionId ?? employee.JobPositionId);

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
            weightedKpiScore,
            blockers);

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
            // H4 (P5D-06, N19): the employee sees their tier only once it is published; a manager reading the form sees the
            // approved one.
            FinalTierCode: existingEvaluation is not null
                && (IsPublishedEvaluation(existingEvaluation, isStaticSnapshot)
                    || (employee.Id != reviewer.Id && existingEvaluation.Status == PerformanceEvaluationStatus.Final))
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
            employeeId, comparePeriod, totalScore, cancellationToken);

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
            && await IsDepartmentInScopeAsync(currentUserId, "submit", reviewer, ownerDepartmentId, cancellationToken);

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

        // H4: the compare period shows a tier only once it is published; nothing is worked out in its place.
        var tier = IsPublishedEvaluation(previous, previous.EvaluationPeriod.Status is PeriodStatus.Locked or PeriodStatus.Closed)
            ? ResolveFinalTierCode(previous)
            : null;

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

        var foundPeriod = await db.EvaluationPeriods
            .AsNoTracking()
            .FirstOrDefaultAsync(p => p.Id == request.PeriodId, cancellationToken);

        // Review 5D M1: the department owning the evaluation of the period decides who may write it (checked before an
        // unknown period is reported).
        var ownerDepartmentId = foundPeriod is null
            ? employee.DepartmentId
            : await EvaluationRoster.OwningDepartmentIdAsync(db, employee.Id, foundPeriod, cancellationToken);
        await EnsureDepartmentInScopeAsync(currentUserId, "submit", reviewer, ownerDepartmentId, cancellationToken);

        ValidateSubmitText(request, Params.EvalCommentMaxLength);

        var period = foundPeriod ?? throw new NotFoundException("Kỳ đánh giá", request.PeriodId);

        await using var periodLock = await LockPeriodForWriteAsync(period, cancellationToken);
        if (period.Status is PeriodStatus.Locked or PeriodStatus.Closed)
        {
            throw new BusinessRuleException(
                ErrorCodes.Conflict,
                "Kỳ đánh giá đã khóa hoặc đóng, không thể lưu hoặc cập nhật đánh giá.", 409);
        }

        var profile = await FindProfileAsync(employee.JobPositionId, period, cancellationToken)
            ?? throw ProfileMissing(period, employee.JobPosition.Title);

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

        var scored = (await calculator.CalculateAsync(
            [new PerformanceScoreSubject(employee.Id, ownerDepartmentId, profile, new Dictionary<Guid, QualitativeScoreInputDto>())],
            period,
            cancellationToken))[employee.Id];

        if (!request.IsDraft && !scored.TotalScore.HasValue)
        {
            throw new ValidationException(scored.Blockers.Count == 0
                ? "Hồ sơ đánh giá của vị trí chưa có nhóm tiêu chí KPI nào để chấm điểm. Hãy cấu hình hồ sơ đánh giá trước khi hoàn tất đánh giá."
                : $"Chưa đủ căn cứ để chốt điểm: {string.Join("; ", scored.Blockers.Select(DescribeBlocker))}.");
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
        var now = timeProvider.GetUtcNow();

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

        // H1: the evaluation records its owning department, as the bulk paths do.
        evaluation.DepartmentId ??= ownerDepartmentId;
        evaluation.Comment = storedComment;
        await PerformanceEvaluationService.StageAsync(db, evaluation, scored, request.IsDraft, now, timeProvider.GetBusinessNow().ToUniversalTime(), cancellationToken);

        // Two reviewers saving the evaluation of the employee for this period at the same time.
        await SaveEvaluationChangesAsync(
            "Đánh giá của nhân viên trong kỳ này vừa được lưu bởi một yêu cầu khác. Hãy tải lại biểu mẫu rồi thử lại.",
            cancellationToken);
        await periodLock.CommitAsync(cancellationToken);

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

        var period = await db.EvaluationPeriods
            .AsNoTracking()
            .FirstOrDefaultAsync(p => p.Id == periodId, cancellationToken)
            ?? throw new NotFoundException("Kỳ đánh giá", periodId);

        // The roster covers the target department and every department beneath it, like the employee list.
        var hierarchy = await DepartmentHierarchy.LoadAsync(db.Departments.AsNoTracking(), cancellationToken);
        var rosterDepartments = hierarchy.Nodes.ContainsKey(targetDeptId)
            ? hierarchy.Subtree(targetDeptId)
            : [targetDeptId];

        var employees = await db.Employees
            .AsNoTracking()
            .Include(e => e.Department)
            .Include(e => e.JobPosition)
            .OwnedIn(rosterDepartments, period, db)
            .OrderBy(e => e.FullName)
            .ToListAsync(cancellationToken);

        var employeeIds = employees.Select(e => e.Id).ToList();

        var evaluations = await db.PerformanceEvaluations
            .AsNoTracking()
            .Where(pe => pe.EvaluationPeriodId == periodId && employeeIds.Contains(pe.EmployeeId))
            .ToListAsync(cancellationToken);

        var evalDict = evaluations.ToDictionary(pe => pe.EmployeeId, pe => pe);
        var tiers = await LoadFinalTiersAsync(reviewer, targetDeptId, period, cancellationToken);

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
            var tier = pe?.TotalScore != null ? tiers.GetValueOrDefault(emp.Id) : null;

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

        return await BuildCalibrationAsync(reviewer, department, period, positionId, includeSubDepartments, cancellationToken);
    }

    /// <summary>
    /// The one place a tier and an official rank are worked out: score, tier of the score, mandatory caps, focus KPIs,
    /// calibration, then the rank by final tier (P5A-03). The caller has already been checked against the department.
    /// </summary>
    private async Task<CalibrationOverviewDto> BuildCalibrationAsync(
        Employee reviewer,
        Department department,
        EvaluationPeriod period,
        Guid? positionId,
        bool includeSubDepartments,
        CancellationToken cancellationToken)
    {
        var rosterDepartments = await RosterDepartmentIdsAsync(department.Id, includeSubDepartments, cancellationToken);
        var dmEmployeeIds = await LoadDepartmentManagerEmployeeIdsAsync(cancellationToken);

        var rosterIds = await db.Employees
            .AsNoTracking()
            .OwnedIn(rosterDepartments, period, db)
            .Select(e => e.Id)
            .ToListAsync(cancellationToken);
        var periodEvaluations = await db.PerformanceEvaluations
            .AsNoTracking()
            .Where(pe => pe.EvaluationPeriodId == period.Id
                && (rosterIds.Contains(pe.EmployeeId) || (pe.DepartmentId != null && rosterDepartments.Contains(pe.DepartmentId.Value))))
            .ToListAsync(cancellationToken);
        var memberIds = rosterIds.Union(periodEvaluations.Select(pe => pe.EmployeeId)).ToList();
        var query = db.Employees
            .AsNoTracking()
            .Include(e => e.JobPosition)
            .Where(e => memberIds.Contains(e.Id));
        if (positionId.HasValue)
        {
            query = query.Where(e => e.JobPositionId == positionId.Value);
        }

        var employees = await query
            .OrderBy(e => e.FullName)
            .ToListAsync(cancellationToken);

        var employeeIds = employees.Select(e => e.Id).ToList();
        var owners = await EvaluationRoster.OwnerMapAsync(db, employeeIds, period, cancellationToken);
        var ownerIds = owners.Values.Distinct().ToList();
        var ownerNames = await db.Departments.AsNoTracking()
            .Where(d => ownerIds.Contains(d.Id))
            .ToDictionaryAsync(d => d.Id, d => d.Name, cancellationToken);

        var evaluations = periodEvaluations
            .Where(pe => employeeIds.Contains(pe.EmployeeId))
            .ToList();
        var evalDict = evaluations.ToDictionary(pe => pe.EmployeeId, pe => pe);
        var profilesByPosition = await LoadProfilesByPositionAsync(employees.Select(e => e.JobPositionId), period, cancellationToken);
        var risksGroup = await LoadRiskEventsByEmployeeAsync(employeeIds, period, cancellationToken);

        var isPeriodStatic = period.Status is PeriodStatus.Locked or PeriodStatus.Closed;
        var focusKpiIds = EvaluationPeriodService.ParseFocusKpiIds(period.FocusKpiIds);
        var leftBeforeEnd = await LoadLeaversBeforeEndAsync(employees, evalDict, period, cancellationToken);

        // An evaluation already sent for review or locked keeps its stored score/snapshot; every other employee is scored by the calculator.
        var disputed = evaluations.DisputedEmployeeIds();
        var toScore = isPeriodStatic && focusKpiIds.Count == 0
            ? []
            : employees
                .Where(e => !disputed.Contains(e.Id)
                    && profilesByPosition.ContainsKey(e.JobPositionId)
                    && (focusKpiIds.Count > 0
                        || !KeepsStoredScore(evalDict.GetValueOrDefault(e.Id))
                        || !IsPublishedEvaluation(evalDict[e.Id], isPeriodStatic)))
                .Select(e => new PerformanceScoreSubject(
                    e.Id,
                    owners.GetValueOrDefault(e.Id, e.DepartmentId),
                    profilesByPosition[e.JobPositionId],
                    ParseStoredComment(evalDict.GetValueOrDefault(e.Id)?.Comment, logger).QualitativeScores))
                .ToList();
        var scoredByEmployee = toScore.Count > 0
            ? await calculator.CalculateAsync(toScore, period, cancellationToken)
            : new Dictionary<Guid, PerformanceScoreResult>();
        var legacyStale = isPeriodStatic ? [] : await LoadLegacyStaleEmployeeIdsAsync(db, period, evaluations, cancellationToken);

        var downgradeConfiguration = await LoadDowngradeConfigurationAsync(cancellationToken);
        var activePolicy = await TryLoadActiveRankingPolicyAsync(period, cancellationToken);
        var tierCriteria = await EvaluationSettingsService.LoadCriteriaAsync(db, cancellationToken);
        var tierOrder = activePolicy?.Tiers.OrderBy(t => t.RankOrder).Select(t => t.TierCode).ToList()
            ?? downgradeConfiguration.Tiers.Select(t => t.TierCode).ToList();
        var unrankedRows = new List<CalibrationEmployeeRowDto>();
        var rankingInputs = new List<RankingSubjectInput>();

        foreach (var emp in employees.Where(e => !disputed.Contains(e.Id) && !leftBeforeEnd.ContainsKey(e.Id)))
        {
            evalDict.TryGetValue(emp.Id, out var pe0);
            risksGroup.TryGetValue(emp.Id, out var r0);
            var (b0, s0, o0, q0, t0) = ComputeEmployeeScores(pe0, isPeriodStatic ? null : scoredByEmployee.GetValueOrDefault(emp.Id));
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
            if (disputed.Contains(emp.Id))
            {
                continue;
            }

            evalDict.TryGetValue(emp.Id, out var pe);

            risksGroup.TryGetValue(emp.Id, out var empRisks);

            var (_, coachingPlan, _, calibData, _, _, _) = ParseStoredComment(pe?.Comment, logger);

            var (businessScore, serviceQualityScore, operationsScore, qualitativeScore, totalScore) =
                ComputeEmployeeScores(pe, isPeriodStatic ? null : scoredByEmployee.GetValueOrDefault(emp.Id));
            leftBeforeEnd.TryGetValue(emp.Id, out var exclusionReason);

            var dynamicEval = dynamicMap?.GetValueOrDefault(emp.Id);
            // An employee whose score cannot be determined has no proposed tier (N/A), never a tier of a made-up score.
            var isScored = totalScore.HasValue && exclusionReason is null;
            var proposedTier = isScored
                ? (dynamicEval?.ProposedTier
                    ?? TierDeterminer.DetermineTier(
                        totalScore!.Value,
                        empRisks,
                        downgradeConfiguration,
                        new TierMetrics(totalScore, businessScore, serviceQualityScore, operationsScore, empRisks?.Count ?? 0)))
                : null;
            var explanation = isScored
                ? (dynamicEval?.Explanation ?? BuildLegacyExplanation(totalScore!.Value, proposedTier, empRisks, downgradeConfiguration))
                : null;
            var scoreTier = isScored
                ? (dynamicEval is null ? TierDeterminer.DetermineTier(totalScore!.Value, null, downgradeConfiguration) : dynamicEval.BaseTier)
                : null;
            var tierCap = dynamicEval?.CapTier;
            if (isScored && dynamicEval is null && empRisks?.Any(r => r.Severity >= downgradeConfiguration.DowngradeTriggerSeverity) == true)
            {
                tierCap = downgradeConfiguration.DowngradeCapTierCode;
            }

            if (focusKpiIds.Count > 0 && isScored)
            {
                var focusGate = EvaluateFocusKpis(focusKpiIds, scoredByEmployee.GetValueOrDefault(emp.Id), Params.EvalKpiMetThresholdPercent);
                if (focusGate.PendingReason is not null)
                {
                    proposedTier = null;
                    explanation = [.. (explanation ?? []), focusGate.PendingReason];
                }
                else if (focusGate.MetCount < focusGate.TotalCount)
                {
                    tierCap = CapTier(tierCap ?? focusGate.MaxAllowedTier, focusGate.MaxAllowedTier);
                }

                if (IsTierAboveCap(proposedTier, focusGate.MaxAllowedTier))
                {
                    proposedTier = focusGate.MaxAllowedTier;
                    var focusNote = $"Hạ trần tối đa {focusGate.MaxAllowedTier} do chưa đạt đủ KPI trọng tâm kỳ ({focusGate.MetCount}/{focusGate.TotalCount})";
                    explanation = [.. (explanation ?? []), focusNote];
                }
            }
            var snapshot = TryDeserializeSnapshot(pe?.SnapshotJson);
            var isFinal = pe?.Status == PerformanceEvaluationStatus.Final;
            var isUnpublishedAtLock = snapshot?.Kind == SnapshotUnpublishedAtLock;
            var fresh = scoredByEmployee.GetValueOrDefault(emp.Id);
            var isPublished = IsPublishedEvaluation(pe, isPeriodStatic);
            // M9: a published result shows the system tier, cap and penalty frozen with it, not ones worked out today.
            if (isPublished && snapshot is not null)
            {
                proposedTier = snapshot.SystemTier ?? proposedTier;
                tierCap = snapshot.TierCap ?? tierCap;
            }
            // Until publication the score is checked against its sources, an approved one included (N12, R05).
            var isStale = pe is not null && !isPublished && !isPeriodStatic
                && (snapshot?.Fingerprint is { } stored
                    // A result that can no longer be scored (e.g. no profile covers the period) is not current either.
                    ? fresh is null || stored != Fingerprint(pe.EvaluationProfileId, fresh)
                    : legacyStale.Contains(emp.Id));
            // A calibration made on another system tier no longer applies (5D); one saved before 5D applies while it keeps the rules.
            var isCalibrationOutdated = !isFinal && proposedTier is not null && calibData is not null
                && (calibData.SystemTier is { } madeOn
                    ? !string.Equals(madeOn, proposedTier, StringComparison.OrdinalIgnoreCase)
                    : CalibrationRefusal(calibData.CalibratedTier, proposedTier, tierCap, calibData.Reason, true, tierOrder) is not null);
            if (isUnpublishedAtLock)
            {
                proposedTier = null;
            }

            // A published tier stands; before that, a tier still pending or an employee out of the ranking has none to calibrate.
            var calibratedTier = isFinal && !isUnpublishedAtLock && pe!.FinalTier is not null
                ? pe.FinalTier
                : proposedTier is null ? null : (isCalibrationOutdated ? null : calibData?.CalibratedTier) ?? proposedTier;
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

            var empRiskPenalty = isPublished && snapshot is not null
                ? snapshot.RiskPenalty
                : empRisks is { Count: > 0 } ? empRisks.Sum(r => RiskPenalty(r, parameters?.Value)) : 0m;

            unrankedRows.Add(new CalibrationEmployeeRowDto(
                emp.Id,
                emp.EmployeeCode,
                emp.FullName,
                isPublished && snapshot?.JobPositionId is { } frozenPosition ? frozenPosition : emp.JobPositionId,
                isPublished && snapshot?.JobPositionTitle is { } frozenTitle ? frozenTitle : emp.JobPosition?.Title ?? string.Empty,
                isPublished && snapshot?.DepartmentId is { } frozenDepartment ? frozenDepartment : owners[emp.Id],
                isPublished && snapshot?.DepartmentName is { } frozenName ? frozenName : ownerNames.GetValueOrDefault(owners[emp.Id], string.Empty),
                businessScore,
                serviceQualityScore,
                operationsScore,
                qualitativeScore,
                totalScore,
                null,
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
                NumbersPublishedAt: pe?.NumbersPublishedAt,
                ScoreTier: scoreTier,
                TierCap: tierCap,
                RankExclusionReason: exclusionReason,
                IsCalibrationOutdated: isCalibrationOutdated,
                IsStale: isStale,
                IsPublished: isPublished,
                IsUnpublishedAtLock: isUnpublishedAtLock));
        }

        // The rank comes last, over the final tiers; how a screen sorts its rows never changes it.
        var inputs = rankingInputs.ToDictionary(i => i.EmployeeId);
        var ranks = RankingRuleEngine.OfficialRanks(
            unrankedRows.Where(r => r.RankExclusionReason is null && !r.IsUnpublishedAtLock)
                .Select(r => new RankCandidate(
                    inputs[r.EmployeeId],
                    dynamicMap?.GetValueOrDefault(r.EmployeeId)?.EffectiveScore ?? r.TotalScore,
                    r.CalibratedTier)),
            tierOrder,
            activePolicy?.TieBreakers);
        var rankedRoster = unrankedRows
            // A published result keeps the rank frozen at approval (N27); the others take the live rank.
            .Select(r => r.IsPublished && TryDeserializeSnapshot(evalDict.GetValueOrDefault(r.EmployeeId)?.SnapshotJson)?.Rank is { } frozen
                ? r with { Rank = frozen }
                : ranks.TryGetValue(r.EmployeeId, out var rank) ? r with { Rank = rank } : r)
            .OrderBy(r => r.Rank ?? int.MaxValue)
            .ThenBy(r => r.EmployeeCode, StringComparer.OrdinalIgnoreCase)
            .ToList();

        var quota = ComputeCalibrationQuota(rankedRoster, Params.TierAQuotaPercent);
        var bellCurve = ComputeGaussianBellCurve(rankedRoster.Where(r => r.RankExclusionReason is null).ToList(), Params);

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

        var departmentFocusKpis = await ResolveDepartmentFocusKpisAsync(period, cancellationToken);

        return new CalibrationOverviewDto(
            deptDto,
            periodDto,
            quota,
            bellCurve,
            rankedRoster,
            canSubmit,
            overallStatus,
            disputed.Count,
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
        bool excludeDepartmentManagers = false,
        bool notify = true)
    {
        var reviewer = await ResolveEmployeeAsync(currentUserId, cancellationToken);
        await EnsureDepartmentInScopeAsync(currentUserId, scopeAction, reviewer, request.DepartmentId, cancellationToken);

        EnsureNoMarkerSyntax(request.Notes, "Notes");

        var period = await db.EvaluationPeriods
            .FirstOrDefaultAsync(p => p.Id == request.PeriodId, cancellationToken)
            ?? throw new NotFoundException("Kỳ đánh giá", request.PeriodId);

        await using var periodLock = await LockPeriodForWriteAsync(period, cancellationToken);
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
            // Point 23 (N27, X09): the owning department calibrates the evaluation, whatever a later transfer says.
            .OwnedIn(rosterDepartments, period, db)
            .ToListAsync(cancellationToken);

        var employeeMap = employees.ToDictionary(e => e.Id, e => e);
        var profilesByPosition = await LoadProfilesByPositionAsync(employees.Select(e => e.JobPositionId), period, cancellationToken);
        var periodEmployeeIds = employees.Select(e => e.Id).ToList();
        var owners = await EvaluationRoster.OwnerMapAsync(db, periodEmployeeIds, period, cancellationToken);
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

        var tierChanges = new Dictionary<Guid, (string? From, string? To, string? Reason)>();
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
        var now = timeProvider.GetUtcNow();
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
                    owners.GetValueOrDefault(e.Id, e.DepartmentId),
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

        // P5A-02: the score and the system tier never change; a calibrated tier stays within one step, under the cap and has
        // a reason. Checked here, the one write path of the draft, the submission, the ranking board and the branch adjustment.
        var board = (await BuildCalibrationAsync(reviewer, department, period, null, includeSubDepartments, cancellationToken))
            .RankedRoster.ToDictionary(r => r.EmployeeId);
        // Point 23: every adjusted employee must be on this department's board (a disputed one was dropped above).
        var outsideBoard = adjustmentMap.Keys.Where(id => !board.ContainsKey(id)).ToList();
        if (outsideBoard.Count > 0)
        {
            throw new ValidationException(
                $"Nhân viên không thuộc bảng hiệu chuẩn của phòng ban trong kỳ này: {outsideBoard.Count} người. Hãy tải lại bảng hiệu chuẩn rồi thử lại.");
        }

        var tierOrder = await TierOrderAsync(period, cancellationToken);
        var published = adjustmentMap.Keys.Where(id => board.TryGetValue(id, out var r) && r.IsPublished).ToList();
        if (published.Count > 0)
        {
            throw new ConflictException(
                $"Kết quả đã công bố, không thể hiệu chỉnh: {string.Join(", ", published.Select(id => board[id].EmployeeCode))}.",
                ErrorCodes.PerformanceEvaluationInvalidState);
        }

        var refusals = adjustmentMap.Values
            .Where(a => board.ContainsKey(a.EmployeeId))
            .Select(a => (Row: board[a.EmployeeId], Cause: CalibrationRefusal(
                a.CalibratedTier, board[a.EmployeeId].ProposedTier, board[a.EmployeeId].TierCap, a.Reason, request.IsDraft, tierOrder)))
            .Where(r => r.Cause is not null)
            .Select(r => $"{r.Row.EmployeeCode} {r.Row.FullName}: {r.Cause}")
            .ToList();
        if (!request.IsDraft)
        {
            // A calibration saved earlier as a draft is sent too, so it must keep the rules as well.
            refusals.AddRange(StoredCalibrationRefusals(board.Values.Where(r => !adjustmentMap.ContainsKey(r.EmployeeId)), tierOrder));
        }
        if (refusals.Count > 0)
        {
            throw CalibrationNotAllowed(refusals);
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
                adj.CoachingFlag,
                board.GetValueOrDefault(empId)?.ProposedTier);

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
                    // 14c: the board sends every row of the department; only a real change of an approved tier is history.
                    if (isBranchAdjustment && existingPe.Status == PerformanceEvaluationStatus.Final
                        && existingPe.FinalTier != adj.CalibratedTier)
                    {
                        tierChanges[empId] = (existingPe.FinalTier, adj.CalibratedTier, adj.Reason);
                    }

                    existingPe.FinalTier = adj.CalibratedTier;
                }
                existingPe.DepartmentId ??= owners.GetValueOrDefault(emp.Id, emp.DepartmentId);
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
                    DepartmentId = owners.GetValueOrDefault(emp.Id, emp.DepartmentId),
                    FinalTier = isBranchAdjustment ? adj.CalibratedTier : null,
                    Comment = newComment,
                };
                await db.PerformanceEvaluations.AddAsync(newPe, cancellationToken);

                // Stores the calculated score and its KPI rows; the calibration status replaces the one it picks.
                await PerformanceEvaluationService.StageAsync(db, newPe, scoredNew[empId], isDraft: true, now, timeProvider.GetBusinessNow().ToUniversalTime(), cancellationToken);
                newPe.Status = targetStatus;
            }
        }

        // Sending again without touching an outdated calibration accepts the system tier (5D).
        if (!request.IsDraft)
        {
            foreach (var pe in existingEvaluations.Where(pe => !adjustmentMap.ContainsKey(pe.EmployeeId)
                && board.TryGetValue(pe.EmployeeId, out var row) && row.IsCalibrationOutdated && row.ProposedTier is not null))
            {
                var systemTier = board[pe.EmployeeId].ProposedTier!;
                pe.Comment = SetStoredMarker(pe.Comment, CalibrationMarkerRegex(), "CALIBRATION_JSON",
                    JsonSerializer.Serialize(new InternalCalibrationData(systemTier, null, false, systemTier), JsonOptions));
                pe.UpdatedAt = now;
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

        // 14b: the adjusted tiers and the refrozen ranks are saved together or not at all, under the period lock.
        await SaveEvaluationChangesAsync(
            "Bảng hiệu chuẩn của phòng ban vừa được lưu bởi một yêu cầu khác. Hãy tải lại bảng hiệu chuẩn rồi thử lại.",
            cancellationToken);

        if (isBranchAdjustment)
        {
            await RefreezeApprovedDepartmentAsync(reviewer, department, period, includeSubDepartments, tierChanges, cancellationToken);
        }

        await periodLock.CommitAsync(cancellationToken);

        LogCalibrationSubmitted(logger, request.DepartmentId, request.PeriodId, adjustmentMap.Count, null);
        if (!request.IsDraft && !isBranchAdjustment && notify)
        {
            await NotifyCalibrationSubmittedAsync(department, period, reviewer, cancellationToken);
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

    private async Task NotifyCalibrationSubmittedAsync(
        Department department, EvaluationPeriod period, Employee reviewer, CancellationToken cancellationToken)
    {
        var branchManagerIds = await NotificationRecipients.ActiveBranchManagersInBranchAsync(db, department.Id, cancellationToken);
        if (reviewer.ManagerId is { } reviewerManagerId && !branchManagerIds.Contains(reviewerManagerId))
        {
            branchManagerIds.Add(reviewerManagerId);
        }

        await notifier.TryPublishAsync(
            AutomaticNotifications.CalibrationSubmitted(department, period, reviewer, branchManagerIds),
            cancellationToken);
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
            .OwnedIn(allSubtreeDeptIds, period, db)
            .ToListAsync(cancellationToken);

        var dmRoleEmpIds = await LoadDepartmentManagerEmployeeIdsAsync(cancellationToken);
        var allEmpIds = employees.Select(e => e.Id).ToList();

        var evaluations = await db.PerformanceEvaluations
            .AsNoTracking()
            .Where(pe => pe.EvaluationPeriodId == periodId && allEmpIds.Contains(pe.EmployeeId))
            .ToListAsync(cancellationToken);

        var owners = await EvaluationRoster.OwnerMapAsync(db, allEmpIds, period, cancellationToken);
        var evalEmpMap = evaluations.GroupBy(pe => pe.EmployeeId)
            .ToDictionary(g => g.Key, g => g.First());
        var disputedEmployeeIds = evaluations.DisputedEmployeeIds();

        var finalTiers = await LoadFinalTiersAsync(reviewer, reviewer.DepartmentId, period, cancellationToken);

        var deptSummaries = new List<DepartmentApprovalSummaryDto>();

        foreach (var dept in departments)
        {
            var subtreeDeptIds = deptSubtreeMap[dept.Id];
            var deptEmps = employees.Where(e => subtreeDeptIds.Contains(owners[e.Id])).ToList();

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
                var recalibReason = ParseStoredComment(pe.Comment, logger).RecalibrationReason;
                if (recalibReason != null)
                {
                    reviewerComment = recalibReason;
                }

                if (pe.UpdatedAt > (latestSubmit ?? DateTimeOffset.MinValue))
                {
                    latestSubmit = pe.UpdatedAt;
                }

                var tier = finalTiers.GetValueOrDefault(pe.EmployeeId);
                if (tier == "A1") { tierA++; tierA1++; }
                else if (tier == "A2") { tierA++; tierA2++; }
                else if (tier == "A3") { tierA++; tierA3++; }
                else if (tier == "B") tierB++;
                else if (tier == "C") tierC++;
                else if (tier is not null) tierD++;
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

        // A manager without an evaluation is never ranked, as in DepartmentReadinessAsync.
        var totalDmEmployees = branchDms.Count(dm => evalEmpMap.ContainsKey(dm.Id));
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

        // 5D: the counts cover the branch, never the evaluations of other branches in the same period.
        var allPeriodEvaluations = evaluations;
        // E5: the departments the publication checks; a reader who cannot publish still sees what blocks the branch.
        var publishScope = await DepartmentsInFinalizeScopeAsync(currentUserId, reviewer, cancellationToken);
        var mayPublish = publishScope is not { Count: 0 };
        var blockers = new List<EvaluationBlockerDto>();
        if (period.Status is not (PeriodStatus.Locked or PeriodStatus.Closed))
        {
            IReadOnlyCollection<Guid>? checkedScope = mayPublish ? publishScope : branchDeptIds;
            // A department is checked together with its teams; the rest (branch root, inactive or other units) one by one.
            var withTeams = departments.Where(d => checkedScope is null || checkedScope.Contains(d.Id)).ToList();
            var covered = withTeams.SelectMany(d => deptSubtreeMap[d.Id]).ToHashSet();
            var others = (await DepartmentsToPublishAsync(period, checkedScope, cancellationToken)).Where(d => !covered.Contains(d.Id));
            foreach (var dept in withTeams.Concat(others))
            {
                blockers.AddRange((await DepartmentReadinessAsync(
                    reviewer, dept, period, forPublish: true, cancellationToken, includeSubDepartments: covered.Contains(dept.Id))).Blockers);
            }
        }

        var subordinateNotSubmittedCount = allPeriodEvaluations.Count(pe =>
            !dmRoleEmpIds.Contains(pe.EmployeeId)
            && pe.Status is PerformanceEvaluationStatus.Draft or PerformanceEvaluationStatus.Calculated);

        var publishBlockers = new List<string>();
        var publishWarnings = new List<string>();
        var isStaticSnapshot = period.Status is PeriodStatus.Locked or PeriodStatus.Closed;

        if (isStaticSnapshot)
        {
            publishBlockers.Add("Kỳ đánh giá đã khóa cứng hoặc đóng.");
        }
        else
        {
            if (disputedPendingCount > 0)
            {
                publishBlockers.Add($"Còn {disputedPendingCount} khiếu nại điểm đang chờ xử lý (Disputed_Pending).");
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
                publishWarnings.Add($"Tổng hạng A nhân viên ({totalTierACount}) vượt trần {branchQuotaPct}% chi nhánh (tối đa {maxBranchA} slot trên {totalStaffEmployees} NV).");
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
            }
        }

        var isPublished = allPeriodEvaluations.Count > 0
            && allPeriodEvaluations.All(pe => IsPublishedEvaluation(pe, isStaticSnapshot));
        var canPublish = mayPublish && !isStaticSnapshot && publishBlockers.Count == 0 && blockers.Count == 0 && deptSummaries.Count > 0;
        // P5Z-01: only the system locks a period, so nobody can close it from here.
        const bool canClosePeriod = false;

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
            [],
            AutoLockAt(period),
            blockers,
            publishWarnings);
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

        await using var periodLock = await LockPeriodForWriteAsync(period, cancellationToken);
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

        // H2: only the evaluations this department owns are returned (review 5D group 1).
        var deptEmployeeIds = await db.Employees
            .AsNoTracking()
            .OwnedIn(rosterDepts, period, db)
            .Select(e => e.Id)
            .ToListAsync(cancellationToken);

        var evaluations = await db.PerformanceEvaluations
            .Where(pe => pe.EvaluationPeriodId == request.PeriodId
                && (pe.DepartmentId != null ? rosterDepts.Contains(pe.DepartmentId.Value) : deptEmployeeIds.Contains(pe.EmployeeId)))
            .ToListAsync(cancellationToken);

        if (evaluations.Count == 0)
        {
            throw new NotFoundException("Hồ sơ hiệu chuẩn của phòng ban", departmentId);
        }

        // A published result is official and never reopened (contract section 1).
        var published = evaluations.Where(e => IsPublishedEvaluation(e, isPeriodStatic: false)).ToList();
        if (published.Count > 0)
        {
            throw new ConflictException(
                "Kết quả của phòng đã công bố, không thể trả lại để hiệu chỉnh.", ErrorCodes.PerformanceEvaluationInvalidState);
        }

        var now = timeProvider.GetUtcNow();
        var reasonTrimmed = request.Reason.Trim();

        // Sent and approved evaluations go back to CALCULATED; an approved one loses its tier and its frozen snapshot.
        foreach (var pe in evaluations.Where(e => !e.IsDisputedPending()))
        {
            var from = pe.Status;
            if (pe.Status is PerformanceEvaluationStatus.Submitted or PerformanceEvaluationStatus.Final)
            {
                pe.Status = PerformanceEvaluationStatus.Calculated;
            }

            if (from == PerformanceEvaluationStatus.Final)
            {
                pe.FinalTier = null;
                pe.ApprovedAt = null;
                pe.SnapshotJson = TryDeserializeSnapshot(pe.SnapshotJson) is { } approved
                    ? SerializeSnapshot(approved with { Kind = SnapshotDraft })
                    : null;
                AddHistory(pe, PerformanceEvaluationHistoryAction.StatusChanged, from, reviewer.Id, reasonTrimmed, now);
            }

            pe.Comment = SetStoredMarker(pe.Comment, RecalibrationReasonMarkerRegex(), "RECALIBRATION_REASON", reasonTrimmed);
            pe.UpdatedAt = now;
        }

        await SaveEvaluationChangesAsync(
            "Phòng ban vừa được duyệt hoặc thay đổi bởi một yêu cầu khác. Hãy tải lại rồi thử lại.",
            cancellationToken);
        await periodLock.CommitAsync(cancellationToken);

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

        await using var periodLock = await LockPeriodForWriteAsync(period, cancellationToken);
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

        // P5D-06: every employee in the evaluation must be ready; the tier and rank come from the calibration board.
        var (rows, blockers) = await DepartmentReadinessAsync(reviewer, department, period, forPublish: false, cancellationToken);
        var rowIds = rows.Select(r => r.EmployeeId).ToList();
        var evaluations = await db.PerformanceEvaluations
            .Where(pe => pe.EvaluationPeriodId == request.PeriodId && rowIds.Contains(pe.EmployeeId))
            .ToListAsync(cancellationToken);
        if (evaluations.Count == 0 && blockers.Count == 0)
        {
            throw new NotFoundException("Hồ sơ hiệu chuẩn của phòng ban", departmentId);
        }

        if (blockers.Count > 0)
        {
            throw BlockedConflict(blockers, "phê duyệt phòng ban");
        }

        var refusals = StoredCalibrationRefusals(rows, await TierOrderAsync(period, cancellationToken));
        if (refusals.Count > 0)
        {
            throw CalibrationNotAllowed(refusals);
        }

        var now = timeProvider.GetBusinessNow().ToUniversalTime();
        var noteTrimmed = request.Note?.Trim();
        var approvedCount = 0;
        var rowById = rows.ToDictionary(r => r.EmployeeId);
        var rankTotal = rows.Count(r => r.Rank.HasValue);

        foreach (var pe in evaluations.Where(pe => pe.Status is PerformanceEvaluationStatus.Submitted or PerformanceEvaluationStatus.Calculated))
        {
            var row = rowById[pe.EmployeeId];
            var from = pe.Status;
            pe.Status = PerformanceEvaluationStatus.Final;
            pe.FinalTier = row.CalibratedTier;
            pe.DepartmentId ??= row.DepartmentId;
            pe.ApprovedAt = now;
            pe.SnapshotJson = ApprovedSnapshotJson(pe, row, rankTotal);
            if (!string.IsNullOrWhiteSpace(noteTrimmed))
            {
                pe.Comment = SetStoredMarker(pe.Comment, ApprovalCommentsMarkerRegex(), "APPROVAL_COMMENTS", noteTrimmed);
            }
            pe.UpdatedAt = timeProvider.GetUtcNow();
            AddHistory(pe, PerformanceEvaluationHistoryAction.Approved, from, reviewer.Id, noteTrimmed, pe.UpdatedAt);
            approvedCount++;
        }

        await SaveEvaluationChangesAsync(
            "Phòng ban vừa được duyệt hoặc thay đổi bởi một yêu cầu khác. Hãy tải lại rồi thử lại.",
            cancellationToken);
        await periodLock.CommitAsync(cancellationToken);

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
            .OwnedIn(inScope, period, db)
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

        var owners = await EvaluationRoster.OwnerMapAsync(db, empIds, period, cancellationToken);
        var evalByDept = evaluations
            .GroupBy(pe => owners[pe.EmployeeId])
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

        var totalUnresolved = items.Count(i => !i.IsPassed);

        var deadline = AutoLockAt(period);
        var blockers = new List<EvaluationBlockerDto>();
        if (period.Status is not (PeriodStatus.Locked or PeriodStatus.Closed))
        {
            foreach (var dept in departments.Where(d => d.LevelType == DepartmentLevelType.Department))
            {
                blockers.AddRange((await DepartmentReadinessAsync(reviewer, dept, period, forPublish: true, cancellationToken)).Blockers);
            }
        }

        // L2: a remaining blocker refuses the publication (409), so the screen must not offer it.
        var canPublish = items.Where(i => i.IsBlocking).All(i => i.IsPassed) && blockers.Count == 0;

        return new PreCloseCheckOverviewDto(
            period.Id,
            period.Code,
            period.Name,
            period.StartDate,
            period.EndDate,
            deadline,
            canPublish,
            totalUnresolved,
            items,
            deadline,
            blockers);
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

        await using var periodLock = await LockPeriodForWriteAsync(period, cancellationToken);
        if (period.Status is PeriodStatus.Locked or PeriodStatus.Closed)
        {
            throw new BusinessRuleException(
                ErrorCodes.Conflict,
                "Kỳ đánh giá đã khóa cứng hoặc đóng, không thể Publish lại.",
                409);
        }

        // P5D-06: every department of the caller's scope must be approved and have nothing left that blocks it.
        var scope = await DepartmentsInFinalizeScopeAsync(currentUserId, reviewer, cancellationToken);
        // N18: without evaluation:finalize over any department (SYSTEM_ADMIN after 5E) publishing is refused, not a no-op.
        if (scope is { Count: 0 })
        {
            throw new ForbiddenException("Bạn không có quyền công bố kết quả đánh giá.");
        }

        var departments = await DepartmentsToPublishAsync(period, scope, cancellationToken);
        var blockers = new List<EvaluationBlockerDto>();
        var employeeIds = new List<Guid>();
        var excludedIds = new HashSet<Guid>();
        foreach (var department in departments)
        {
            var (rows, deptBlockers) = await DepartmentReadinessAsync(reviewer, department, period, forPublish: true, cancellationToken, includeSubDepartments: false);
            blockers.AddRange(deptBlockers);
            employeeIds.AddRange(rows.Select(r => r.EmployeeId));
            excludedIds.UnionWith(rows.Where(r => r.RankExclusionReason is not null).Select(r => r.EmployeeId));
        }

        if (blockers.Count > 0)
        {
            throw BlockedConflict(blockers, "công bố kết quả");
        }

        var evaluations = await db.PerformanceEvaluations
            .Where(pe => pe.EvaluationPeriodId == request.PeriodId && employeeIds.Contains(pe.EmployeeId))
            .ToListAsync(cancellationToken);
        if (evaluations.Count == 0)
        {
            throw new ConflictException(
                "Chưa có dữ liệu đánh giá nào trong kỳ để Publish.",
                ErrorCodes.PerformanceEvaluationInvalidState);
        }

        // The approved numbers, tier, rank, head count, department and position are frozen now (P5A-06).
        // L3: only approved evaluations of employees still in the ranking are published; one left out gets no PUBLISHED.
        // Once approved a leaver has no exclusion reason any more, only the missing tier (D01) says they were left out.
        var toPublish = evaluations
            .Where(pe => pe.Status == PerformanceEvaluationStatus.Final && pe.FinalTier != null && !excludedIds.Contains(pe.EmployeeId)
                && !IsPublishedSnapshot(TryDeserializeSnapshot(pe.SnapshotJson)))
            .ToList();
        await CapturePeriodSnapshotsAsync(period, toPublish, SnapshotPublished, cancellationToken);
        var now = timeProvider.GetUtcNow();
        var comments = request.ApprovalComments?.Trim();
        foreach (var pe in toPublish)
        {
            pe.UpdatedAt = now;
            if (!string.IsNullOrWhiteSpace(comments))
            {
                pe.Comment = SetStoredMarker(pe.Comment, ApprovalCommentsMarkerRegex(), "APPROVAL_COMMENTS", comments);
            }
            AddHistory(pe, PerformanceEvaluationHistoryAction.StatusChanged, pe.Status, reviewer.Id, "PUBLISHED", now);
        }

        await SaveEvaluationChangesAsync(
            "Publish kết quả kỳ đánh giá gặp xung đột đồng thời. Hãy tải lại và thử lại.",
            cancellationToken);
        await periodLock.CommitAsync(cancellationToken);

        if (toPublish.Count > 0 && notifier is not null)
        {
            var publishedIds = toPublish.Select(pe => pe.EmployeeId).ToList();
            var activePublishedIds = await db.Employees.AsNoTracking()
                .Where(e => publishedIds.Contains(e.Id) && e.Status == EmployeeStatus.Active)
                .Select(e => e.Id)
                .ToListAsync(cancellationToken);
            await notifier.TryPublishAsync(
                AutomaticNotifications.PeriodResultsPublished(period, reviewer, activePublishedIds),
                cancellationToken);
        }

        return new PublishPeriodResultDto(
            period.Id,
            period.Status.ToEnumString(),
            now,
            toPublish.Count,
            "Đã công bố kết quả xếp hạng trong phạm vi được phép. Kết quả đã công bố không sửa được nữa.");
    }

    /// <summary>The departments of <paramref name="scope"/> (every one when null) that own an evaluation of the period.</summary>
    private async Task<List<Department>> DepartmentsToPublishAsync(
        EvaluationPeriod period, IReadOnlyCollection<Guid>? scope, CancellationToken cancellationToken)
    {
        var owningIds = await db.Employees.AsNoTracking()
            .OwningDepartmentIds(period, db)
            .Union(db.PerformanceEvaluations.AsNoTracking()
                .Where(pe => pe.EvaluationPeriodId == period.Id)
                .Select(pe => pe.DepartmentId ?? pe.Employee.DepartmentId))
            .ToListAsync(cancellationToken);
        return await db.Departments.AsNoTracking()
            .Where(d => owningIds.Contains(d.Id) && (scope == null || scope.Contains(d.Id)))
            .ToListAsync(cancellationToken);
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
            .OwnedIn(branchDeptIds, period, db)
            .ToListAsync(cancellationToken);

        var staff = branchEmployees
            .Where(e => !e.IsOnPip
                && e.Id != reviewer.Id
                && !excludedRoleEmpIds.Contains(e.Id)
                && !string.Equals(e.JobPosition?.Code, JobPositionCodes.BranchManager, StringComparison.OrdinalIgnoreCase))
            .ToList();
        var staffIds = staff.Select(s => s.Id).ToHashSet();

        var branch = await db.Departments.AsNoTracking().FirstAsync(d => d.Id == reviewer.DepartmentId, cancellationToken);
        var roster = (await BuildCalibrationAsync(reviewer, branch, period, null, includeSubDepartments: true, cancellationToken)).RankedRoster;
        var projectedTiers = roster
            .Where(r => staffIds.Contains(r.EmployeeId) && (r.ProposedTier ?? r.CalibratedTier) is not null)
            .Select(r => r.ProposedTier ?? r.CalibratedTier)
            .ToList();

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

        // L4: the ratio change holds the period row, so it cannot land after the system lock.
        await using var periodLock = await LockPeriodForWriteAsync(period, cancellationToken);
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
        await periodLock.CommitAsync(cancellationToken);

        return await GetPeriodRankingRatioConfigAsync(request.PeriodId, currentUserId, cancellationToken);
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

        var evaluations = await db.PerformanceEvaluations
            .AsNoTracking()
            // E4: as on the calibration board, only an unapproved evaluation of one who left before the last day is out.
            .Where(pe => periodIds.Contains(pe.EvaluationPeriodId)
                && (pe.Employee.Status != EmployeeStatus.Terminated || pe.Status == PerformanceEvaluationStatus.Final
                    || db.EmployeeDepartmentHistories.Any(h => h.EmployeeId == pe.EmployeeId
                        && h.EffectiveFrom <= pe.EvaluationPeriod.EndDate && h.EffectiveTo > pe.EvaluationPeriod.EndDate)))
            .WithOwner(db)
            .Where(x => deptIds.Contains(x.Owner))
            .Select(x => new { x.Item.EvaluationPeriodId, x.Owner, x.Item.Status, x.Item.SnapshotJson, x.Item.FinalTier })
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
                .GroupBy(e => e.Owner)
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
            // M6: PUBLISHED once at least one evaluation is published and every FINAL one with a tier is; an approval alone is
            // not. A FINAL evaluation outside the ranking (no tier, D01) is never published and does not count.
            var published = !isLocked
                && periodEvals.All(e => e.Status == PerformanceEvaluationStatus.Final)
                && periodEvals.Where(e => e.FinalTier != null).Select(e => IsPublishedSnapshot(TryDeserializeSnapshot(e.SnapshotJson))).ToList()
                    is { Count: > 0 } ranked && ranked.All(p => p);

            string displayStatus;
            if (isLocked)
            {
                displayStatus = "LOCKED";
            }
            else if (published)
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
                // P5Z-01: only the system locks a period.
                CanLock: false,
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
    /// The scores shown in the calibration roster. A stored score is used with the group scores kept beside it. Otherwise they come
    /// from the calculator; a score it cannot determine (no profile, or a profile without a root group) is null (N/A, never a default).
    /// </summary>
    private (decimal? BusinessScore, decimal? ServiceQualityScore, decimal? OperationsScore, decimal? QualitativeScore, decimal? TotalScore)
        ComputeEmployeeScores(PerformanceEvaluation? pe, PerformanceScoreResult? scored)
    {
        if (KeepsStoredScore(pe))
        {
            var qualScores = ParseStoredComment(pe!.Comment, logger).QualitativeScores;
            decimal? qualSum = qualScores.Count > 0 ? qualScores.Values.Average(q => q.Score) : null;
            // Group scores of the same version as the stored total; unknown when none was kept, never the total in their place.
            var kept = TryDeserializeSnapshot(pe.SnapshotJson);
            return (kept?.BusinessScore, kept?.ServiceQualityScore, kept?.OperationsScore, qualSum, pe.TotalScore);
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

    private static EvaluationKpiItemDto ToKpiItemDto(ScoredKpi kpi) => new(
        kpi.KpiDefinitionId,
        kpi.Code,
        kpi.Name,
        kpi.Unit,
        Math.Round(kpi.SharePercent, 2),
        kpi.TargetValue,
        kpi.ResolvedActualValue ?? kpi.ActualValue,
        kpi.AchievementPercentCapped,
        kpi.ComponentScore,
        kpi.IsBaselineMet,
        kpi.IsIncentiveEligible,
        kpi.CapPoints,
        kpi.BaselinePoints,
        kpi.WeightedActualValue,
        ScoreStatus: kpi.Status.ToEnumString(),
        AppliedWeightPercent: Math.Round(kpi.AppliedSharePercent, 2));

    private static string DescribeBlocker(ScoreBlockerDto blocker) => blocker.Code switch
    {
        ScoreBlockerDto.GroupNotApplicable => $"nhóm {blocker.GroupName} không có KPI nào áp dụng trong kỳ",
        ScoreBlockerDto.GroupNotScored => $"nhóm {blocker.GroupName} chưa được chấm",
        "MISSING_TARGET" => $"KPI {blocker.KpiName} chưa có chỉ tiêu",
        "PARTIAL" => $"KPI {blocker.KpiName} mới có một phần dữ liệu",
        _ => $"KPI {blocker.KpiName} chưa đủ nguồn dữ liệu",
    };

    private static NotFoundException ProfileMissing(EvaluationPeriod period, string position) =>
        new($"Chưa có hồ sơ đánh giá đã duyệt có hiệu lực trọn kỳ {period.Name} cho vị trí {position}.");

    private async Task<EvaluationProfile?> FindProfileAsync(
        Guid jobPositionId,
        EvaluationPeriod period,
        CancellationToken cancellationToken)
    {
        var profiles = await LoadProfilesByPositionAsync([jobPositionId], period, cancellationToken);
        return profiles.GetValueOrDefault(jobPositionId);
    }

    /// <summary>
    /// The approved profile of each position that covers the whole period; a position without one is left out.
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
            .Where(ep => ids.Contains(ep.JobPositionId))
            .UsableFor(period)
            .ToListAsync(cancellationToken);

        return profiles.LatestByPosition();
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

    /// <summary>The penalty of one risk event: the amount fixed at confirmation. Before that, the points QA entered or the amount of its severity.</summary>
    internal static decimal RiskPenalty(RiskEvent riskEvent, SystemParametersOptions? options = null)
        => riskEvent.ConfirmedPenalty ?? riskEvent.PenaltyPoints ?? MapRiskPenalty(riskEvent.Severity, options);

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
            subject.RiskEvents?.Count(RiskEventRules.IsCounted) ?? 0);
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
            $"Điểm tổng hợp {score:0.####} đối chiếu thang điểm xếp hạng ({string.Join(", ", config.Tiers.Select(t => $"{t.TierCode} ≥ {t.MinScore:0.##}"))})",
        };
        if (riskEvents is not null && riskEvents.Any(r => RiskEventRules.IsCounted(r) && r.Severity >= config.DowngradeTriggerSeverity))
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

    /// <summary>The risk events that count in the period (<see cref="RiskEventRules"/>), grouped by employee.</summary>
    private async Task<Dictionary<Guid, List<RiskEvent>>> LoadRiskEventsByEmployeeAsync(
        List<Guid> employeeIds,
        EvaluationPeriod? period,
        CancellationToken cancellationToken)
    {
        if (period is null || employeeIds.Count == 0)
        {
            return [];
        }

        var riskEvents = await db.RiskEvents
            .AsNoTracking()
            .Where(re => employeeIds.Contains(re.EmployeeId))
            .Counted()
            .OccurredIn(period)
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

    /// <summary>A calibration; <c>SystemTier</c> is the system tier it was made on (5D), null on one saved before.</summary>
    internal sealed record InternalCalibrationData(
        string CalibratedTier,
        string? Reason,
        bool CoachingFlag,
        string? SystemTier = null);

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
            var today = timeProvider.GetBusinessToday();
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
        // M9: a published result reads its snapshot as soon as it is published, not only once the period locks.
        var frozen = TryDeserializeSnapshot(existingEvaluation?.SnapshotJson);
        var snapshot = frozen is not null && (isStaticSnapshot || IsPublishedSnapshot(frozen)) ? frozen : null;

        PerformanceScoreResult? scored = null;
        if (snapshot is null && profile is not null)
        {
            var subjects = new[]
            {
                new PerformanceScoreSubject(employee.Id, existingEvaluation?.DepartmentId ?? employee.DepartmentId, profile, stored.QualitativeScores)
            };
            var scoredMap = await calculator.CalculateAsync(subjects, period, cancellationToken);
            scoredMap.TryGetValue(employee.Id, out scored);
        }

        var keepsStoredScore = existingEvaluation is not null
            && existingEvaluation.Status is not (PerformanceEvaluationStatus.Draft or PerformanceEvaluationStatus.Calculated);
        // Nobody without an evaluation gets a score once the period is locked (N28).
        var totalPeScore = snapshot?.TotalScore ?? (keepsStoredScore || isStaticSnapshot ? existingEvaluation?.TotalScore : scored?.TotalScore);

        var downgradeConfig = await LoadDowngradeConfigurationAsync(cancellationToken);
        // Approval is internal: the employee sees the tier and rank once published, or once the period is locked (P5D-06).
        var storedSnapshot = TryDeserializeSnapshot(existingEvaluation?.SnapshotJson);
        var isFinal = IsPublishedEvaluation(existingEvaluation, isStaticSnapshot);
        var finalTier = isFinal ? (snapshot?.FinalTier ?? ResolveFinalTierCode(existingEvaluation!)) : null;
        var allTiers = downgradeConfig.Tiers.Select(t => t.TierCode).ToList();

        // Anonymous rank (BR-36, NFR-07): the official one of the department board, never a second calculation (P5A-03).
        // A published result keeps the rank and head count frozen in its snapshot (N27).
        var (rank, totalRanked) = !isFinal ? (null, 0)
            : storedSnapshot is { Rank: { } frozenRank, RankTotal: { } frozenTotal } ? (frozenRank, frozenTotal)
            : await LoadOfficialRankAsync(employee, existingEvaluation!, period, cancellationToken);
        var finalRankingPercentile = rank is null ? null : $"Top {(int)Math.Ceiling(rank.Value * 100m / totalRanked)}%";
        var rankingRoleTitle = employee.JobPosition?.Title ?? "Nhân viên";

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

                        var displayedTarget = kpi.TargetValue;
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
                                : null,
                            ScoreStatus: kpi.Status.ToEnumString());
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
        // M12: the deadline the server enforces on filing, shown in business time (+07).
        var appealDeadline = existingEvaluation is null
            ? (DateTimeOffset?)null
            : AppealWindow.Deadline(existingEvaluation, appealWindowDays).ToOffset(TimeProviderExtensions.BusinessUtcOffset);
        var remainingDays = appealDeadline is { } deadline
            ? Math.Max(0, (int)Math.Ceiling((deadline - timeProvider.GetBusinessNow()).TotalDays))
            : 0;
        var evalStatus = (existingEvaluation?.Status ?? PerformanceEvaluationStatus.Draft).ToEnumString();
        var canAppealStatus = existingEvaluation?.Status is PerformanceEvaluationStatus.Draft or PerformanceEvaluationStatus.Calculated or PerformanceEvaluationStatus.Disputed;
        var isEarlyAppeal = existingEvaluation?.Status == PerformanceEvaluationStatus.Draft && existingEvaluation.NumbersPublishedAt is null;
        var isAppealOpen = canAppealStatus && !isStaticSnapshot && period.Status is not (PeriodStatus.Locked or PeriodStatus.Closed);
        var canAppeal = isAppealOpen && (isEarlyAppeal || remainingDays > 0);
        var appealDeadlineText = canAppeal && !isEarlyAppeal && appealDeadline is { } shownDeadline
            ? shownDeadline.ToString("HH:mm dd/MM/yyyy", CultureInfo.InvariantCulture)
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
                    CapPoints: k.CapPoints,
                    ScoreStatus: k.ScoreStatus)).ToList();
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
        var riskDtos = snapshot?.RiskEvents?.ToList() ?? (scored?.RiskEvents ?? [])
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
            RankingPosition: rank,
            RankingTotalEmployees: rank is null ? null : totalRanked,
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
            AppealWindowDays: appealWindowDays,
            IsPublished: isFinal,
            IsUnpublishedAtLock: storedSnapshot?.Kind == SnapshotUnpublishedAtLock,
            AutoLockAt: AutoLockAt(period));
    }

    /// <summary>The employee's rank on the board of the department that ranks them; a team is ranked within its department.</summary>
    private async Task<(int? Rank, int TotalRanked)> LoadOfficialRankAsync(
        Employee employee,
        PerformanceEvaluation evaluation,
        EvaluationPeriod period,
        CancellationToken cancellationToken)
    {
        var department = await db.Departments.AsNoTracking()
            .FirstOrDefaultAsync(d => d.Id == (evaluation.DepartmentId ?? employee.DepartmentId), cancellationToken);
        if (department is { LevelType: DepartmentLevelType.Team, ParentDepartmentId: { } parentId })
        {
            department = await db.Departments.AsNoTracking().FirstAsync(d => d.Id == parentId, cancellationToken);
        }

        if (department is null)
        {
            return (null, 0);
        }

        var roster = (await BuildCalibrationAsync(employee, department, period, null, includeSubDepartments: true, cancellationToken)).RankedRoster;
        return (roster.FirstOrDefault(r => r.EmployeeId == employee.Id)?.Rank, roster.Count(r => r.Rank is not null));
    }

    /// <summary>The final tier so far of everyone under a department, as the ranking board shows it.</summary>
    private async Task<Dictionary<Guid, string?>> LoadFinalTiersAsync(
        Employee reviewer,
        Guid departmentId,
        EvaluationPeriod period,
        CancellationToken cancellationToken)
    {
        var department = await db.Departments.AsNoTracking().FirstOrDefaultAsync(d => d.Id == departmentId, cancellationToken);
        return department is null
            ? []
            : (await BuildCalibrationAsync(reviewer, department, period, null, includeSubDepartments: true, cancellationToken))
                .RankedRoster.ToDictionary(r => r.EmployeeId, r => r.CalibratedTier);
    }

    /// <summary>
    /// Employees with an evaluation who stopped working before the last day of the period, with the reason shown for leaving
    /// them out of the ranking (P5D-01). A published result is history and stays.
    /// </summary>
    private async Task<Dictionary<Guid, string>> LoadLeaversBeforeEndAsync(
        List<Employee> employees,
        Dictionary<Guid, PerformanceEvaluation> evaluations,
        EvaluationPeriod period,
        CancellationToken cancellationToken)
    {
        var leaverIds = employees
            .Where(e => e.Status == EmployeeStatus.Terminated
                && evaluations.GetValueOrDefault(e.Id)?.Status != PerformanceEvaluationStatus.Final)
            .Select(e => e.Id)
            .ToList();
        if (leaverIds.Count == 0)
        {
            return [];
        }

        // L6: the rule of EvaluationRoster: a leaver is in only with an interval still open on the last day of the period;
        // one without any history (older data) is out too.
        var intervals = (await db.EmployeeDepartmentHistories.AsNoTracking()
            .Where(h => leaverIds.Contains(h.EmployeeId))
            .Select(h => new { h.EmployeeId, h.EffectiveFrom, h.EffectiveTo })
            .ToListAsync(cancellationToken))
            .ToLookup(h => h.EmployeeId);
        return leaverIds
            .Where(id => !intervals[id].Any(h => h.EffectiveFrom <= period.EndDate && h.EffectiveTo > period.EndDate))
            .ToDictionary(
                id => id,
                id => intervals[id].Max(h => h.EffectiveTo) is { } to
                    ? $"Đã nghỉ việc, ngày làm việc cuối {to.AddDays(-1):dd/MM/yyyy} trước ngày cuối kỳ"
                    : "Đã nghỉ việc, không có ngày làm việc cuối được ghi nhận");
    }

    /// <summary>The stored tier, else the calibrated one; null when neither exists. Never a default tier (P5D-06, N28).</summary>
    private string? ResolveFinalTierCode(PerformanceEvaluation pe)
    {
        return pe.FinalTier ?? ParseStoredComment(pe.Comment, logger).CalibrationData?.CalibratedTier;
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

        var actualProgresses = await ServiceRatingKpi.LedgerRows(db.ActualProgresses, db.ServiceRatings)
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

        // A rating KPI lists the ratings behind its Actual; for the 1-star rate only a 1-star rating contributes.
        var kpi = await db.KpiDefinitions.AsNoTracking().FirstOrDefaultAsync(k => k.Id == criteriaId
            || db.TargetAssignments.Any(t => t.Id == criteriaId && t.EmployeeId == employee.Id && t.KpiDefinitionId == k.Id), cancellationToken);
        if (kpi is not null && ServiceRatingKpi.ReadsRatings(kpi))
        {
            var ratings = await db.ServiceRatings.AsNoTracking()
                .Where(r => r.EmployeeId == employee.Id && r.RatingDate >= period.StartDate && r.RatingDate <= period.EndDate)
                .OrderByDescending(r => r.RatingDate)
                .ThenBy(r => r.TransactionCode)
                .Select(r => new { r.Id, r.TransactionCode, r.RatingDate, r.Score })
                .ToListAsync(cancellationToken);
            items.AddRange(ratings.Select(r => new PersonalCriteriaLedgerItemDto(
                Id: r.Id,
                TxCode: r.TransactionCode,
                Date: r.RatingDate.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture),
                Amount: $"{r.Score}/5",
                KpiContribution: !ServiceRatingKpi.IsOneStarRate(kpi) ? r.Score : r.Score == 1 ? 1m : 0m,
                Status: "VALID",
                OccurredOn: r.RatingDate.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture))));
        }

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
