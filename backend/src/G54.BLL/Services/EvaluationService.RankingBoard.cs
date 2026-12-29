using System.Globalization;
using G54.BLL.Common;
using G54.BLL.Common.Constants;
using G54.BLL.Common.Exceptions;
using G54.BLL.Common.Extensions;
using G54.BLL.Dtos.Evaluation;
using G54.BLL.Dtos.EvaluationPeriod;
using G54.BLL.Dtos.SystemParameter;
using G54.DAL.Entities;
using Microsoft.EntityFrameworkCore;

namespace G54.BLL.Services;

/// <summary>
/// Department ranking board (`/evaluations/department-ranking`): tier slots, system and final tiers, the send to the
/// Branch Director, its Excel export and the two-employee comparison (`docs/api/RANKING_BOARD_CONTRACT.md`).
/// </summary>
public sealed partial class EvaluationService
{
    private static readonly string[] RankingBoardTierCodes = ["A1", "A2", "A3", "B", "C"];

    private static readonly (string Key, string Label)[] CompareGroupKeys =
    [
        ("business", "Kinh doanh"),
        ("serviceQuality", "Chất lượng dịch vụ"),
        ("compliance", "Tuân thủ"),
    ];

    public async Task<RankingBoardOverviewDto> GetRankingBoardAsync(
        Guid periodId,
        Guid? departmentId,
        Guid? comparePeriodId,
        Guid currentUserId,
        CancellationToken cancellationToken = default)
    {
        var calibration = await GetDepartmentCalibrationAsync(periodId, departmentId, null, currentUserId, includeSubDepartments: true, cancellationToken: cancellationToken);
        var period = await db.EvaluationPeriods.AsNoTracking().FirstAsync(p => p.Id == periodId, cancellationToken);
        var deptId = calibration.Department.Id;
        var rows = calibration.RankedRoster;

        var hierarchy = await DepartmentHierarchy.LoadAsync(db.Departments.AsNoTracking(), cancellationToken);
        hierarchy.Nodes.TryGetValue(deptId, out var node);

        var tiers = RankingBoardTierCodes.Select(code =>
        {
            var actual = rows.Count(r => r.CalibratedTier == code);
            return new RankingBoardTierDto(code, null, actual, true);
        }).ToList();

        var comparePeriod = comparePeriodId is { } requestedCompare
            ? await db.EvaluationPeriods.AsNoTracking().FirstOrDefaultAsync(p => p.Id == requestedCompare, cancellationToken)
              ?? throw new NotFoundException("Kỳ so sánh", requestedCompare)
            : await ResolveRankingComparePeriodAsync(period, cancellationToken);
        var staffRows = await BuildRankingStaffRowsAsync(rows, period, comparePeriod, currentUserId, cancellationToken);

        var reviewer = await ResolveEmployeeAsync(currentUserId, cancellationToken);
        hierarchy.Nodes.TryGetValue(reviewer.DepartmentId, out var reviewerNode);
        var isTeam = node?.Level == DepartmentLevelType.Team || reviewerNode?.Level == DepartmentLevelType.Team;

        var isLocked = IsRankingLocked(period);
        var blockers = BuildRankingSendBlockers(tiers, staffRows, calibration.DisputedPendingCount, isLocked);
        if (isTeam)
        {
            blockers.Add("Cấp nhóm chỉ được phép lưu đề xuất xếp loại cho Trưởng phòng kiểm soát, không gửi trực tiếp lên Giám đốc chi nhánh.");
        }
        // M5 (P5D-01): an employee left out of the ranking never keeps the department from counting as sent.
        var subordinateRows = staffRows.Where(r => !r.IsDepartmentManager && r.RankExclusionReason is null).ToList();
        var isSent = subordinateRows.Count > 0 && subordinateRows.All(r => r.EvaluationStatus is "SUBMITTED" or "FINAL");
        var focusKpis = await ResolveDepartmentFocusKpisAsync(period, cancellationToken);
        var hasDrafts = rows.Any(r => r.EvaluationStatus is "DRAFT" or "NOT_STARTED");
        var publishedAt = staffRows.Select(r => r.NumbersPublishedAt).Where(d => d.HasValue).Max();

        var (configuredRatios, tolerancePercent, ratioPublishedAt) = DeserializePeriodRatioConfig(period, Params);
        var (defaultConfiguredRatios, defaultTolerance, _) = DeserializePeriodRatioConfig(new EvaluationPeriod(), Params);
        var effectiveTargetRatios = ratioPublishedAt.HasValue ? configuredRatios : defaultConfiguredRatios;
        var effectiveTolerance = ratioPublishedAt.HasValue ? tolerancePercent : defaultTolerance;
        var subordinateTiers = subordinateRows
            .Where(r => !r.IsOnPip)
            .Select(r => r.FinalTier ?? r.SystemTier)
            .ToList();
        var (actualRatios, _) = ComputeRatioSetFromTiers(subordinateTiers);
        var exceededRatioTiers = ComputeExceededTierATargets(actualRatios, effectiveTargetRatios, effectiveTolerance);
        var deptEmployeeIds = subordinateRows.Select(r => r.EmployeeId).ToList();
        var deptEvalNotes = deptEmployeeIds.Count == 0
            ? []
            : await db.PerformanceEvaluations
                .AsNoTracking()
                .Where(pe => pe.EvaluationPeriodId == periodId && deptEmployeeIds.Contains(pe.EmployeeId))
                .Select(pe => new { pe.DepartmentDeviationReason, pe.Comment })
                .ToListAsync(cancellationToken);
        var savedDeviationReason = deptEvalNotes
            .Select(x => x.DepartmentDeviationReason)
            .FirstOrDefault(r => !string.IsNullOrWhiteSpace(r));
        var bmRejectionReason = isSent
            ? null
            : deptEvalNotes
                .Select(x =>
                {
                    if (string.IsNullOrWhiteSpace(x.Comment))
                    {
                        return null;
                    }

                    var match = RecalibrationReasonMarkerRegex().Match(x.Comment);
                    return match.Success ? match.Groups[1].Value.Trim() : null;
                })
                .FirstOrDefault(r => !string.IsNullOrWhiteSpace(r));

        return new RankingBoardOverviewDto(
            deptId,
            calibration.Department.Name,
            period.Id,
            period.Code,
            period.Name,
            comparePeriod?.Id,
            comparePeriod?.Code,
            Params.RankingLockDay,
            RankingLockDate(period, Params.RankingLockDay),
            isLocked,
            !isTeam && blockers.Count == 0,
            isSent,
            blockers,
            tiers,
            staffRows,
            timeProvider.GetUtcNow(),
            isTeam,
            focusKpis,
            period.Status.ToEnumString(),
            period.Status is PeriodStatus.Locked or PeriodStatus.Closed,
            publishedAt,
            hasDrafts,
            effectiveTargetRatios,
            effectiveTolerance,
            actualRatios,
            exceededRatioTiers,
            savedDeviationReason,
            bmRejectionReason);
    }

    public async Task<RankingBoardOverviewDto> SaveRankingBoardDraftAsync(
        SaveRankingBoardRequestDto request,
        Guid currentUserId,
        CancellationToken cancellationToken = default)
    {
        await SaveRankingAdjustmentsAsync(request, isDraft: true, currentUserId, cancellationToken);
        return await GetRankingBoardAsync(request.PeriodId, request.DepartmentId, null, currentUserId, cancellationToken);
    }

    /// <summary>
    /// Once the lock day is reached, places each employee with a quantitative score into the tiers A1 to C, in score order,
    /// up to the slot headcount of each tier, and saves it as the draft. Employees beyond the slots keep their system tier.
    /// </summary>
    public async Task<RankingBoardOverviewDto> AutoAssignRankingBoardAsync(
        AutoAssignRankingBoardRequestDto request,
        Guid currentUserId,
        CancellationToken cancellationToken = default)
    {
        var board = await GetRankingBoardAsync(request.PeriodId, request.DepartmentId, null, currentUserId, cancellationToken);
        if (!board.IsLocked)
        {
            throw new BusinessRuleException(ErrorCodes.Conflict, "Chưa đến ngày chốt, chưa thể tự xếp hạng.", 409);
        }

        // The system tier already carries the focus-KPI and risk caps (5C), so it is stored as is and never breaks A02.
        var adjustments = board.StaffRows
            .Where(r => r.QuantitativeScore.Value.HasValue && r.SystemTier is not null)
            .Select(r => new RankingBoardAdjustmentItemDto(r.EmployeeId, r.SystemTier!, null))
            .ToList();

        await SaveRankingAdjustmentsAsync(
            new SaveRankingBoardRequestDto(request.DepartmentId, request.PeriodId, adjustments),
            isDraft: true,
            currentUserId,
            cancellationToken);
        return await GetRankingBoardAsync(request.PeriodId, request.DepartmentId, null, currentUserId, cancellationToken);
    }

    public async Task<BulkCalculateResultDto> BulkCalculateDepartmentAsync(
        BulkCalculateRankingBoardRequestDto request,
        Guid currentUserId,
        CancellationToken cancellationToken = default)
    {
        var reviewer = await ResolveEmployeeAsync(currentUserId, cancellationToken);
        await EnsureDepartmentInScopeAsync(currentUserId, "calibrate", reviewer, request.DepartmentId, cancellationToken);

        var period = await db.EvaluationPeriods
            .AsNoTracking()
            .FirstOrDefaultAsync(p => p.Id == request.PeriodId, cancellationToken)
            ?? throw new NotFoundException("Kỳ đánh giá", request.PeriodId);

        await using var periodLock = await LockPeriodForWriteAsync(period, cancellationToken);
        if (period.Status is PeriodStatus.Locked or PeriodStatus.Closed)
        {
            throw new BusinessRuleException(
                ErrorCodes.Conflict,
                "Kỳ đánh giá đã khóa hoặc đóng, không thể chốt số đánh giá.",
                409);
        }

        if (!IsRankingLocked(period))
        {
            throw new ConflictException(
                "Chưa đến ngày chốt kỳ đánh giá nên chưa thể chốt số tự động.",
                ErrorCodes.PeriodNotLockedYet);
        }

        var rosterDepartments = await RosterDepartmentIdsAsync(request.DepartmentId, includeSubDepartments: true, cancellationToken);
        var employees = await db.Employees
            .AsNoTracking()
            .Include(e => e.JobPosition)
            .OwnedIn(rosterDepartments, period, db)
            .ToListAsync(cancellationToken);

        var empIds = employees.Select(e => e.Id).ToList();
        var existingEvaluations = await db.PerformanceEvaluations
            .Where(pe => pe.EvaluationPeriodId == request.PeriodId && empIds.Contains(pe.EmployeeId))
            .ToListAsync(cancellationToken);
        var evalByEmp = existingEvaluations.ToDictionary(pe => pe.EmployeeId, pe => pe);
        var owners = await EvaluationRoster.OwnerMapAsync(db, empIds, period, cancellationToken);

        var skippedDisputed = existingEvaluations.Count(pe => pe.IsDisputedPending());
        var skippedFinal = existingEvaluations.Count(pe => pe.Status == PerformanceEvaluationStatus.Final);

        var profilesByPosition = await LoadProfilesByPositionAsync(employees.Select(e => e.JobPositionId), period, cancellationToken);
        var toCalculate = new List<(Employee Employee, PerformanceEvaluation? Existing)>();
        foreach (var emp in employees)
        {
            evalByEmp.TryGetValue(emp.Id, out var existing);
            // M3: a CALCULATED evaluation is taken too; below it is restaged only when its sources changed (stale).
            if (existing is not null && existing.Status is not (PerformanceEvaluationStatus.Draft or PerformanceEvaluationStatus.Calculated))
            {
                continue;
            }

            if (!profilesByPosition.ContainsKey(emp.JobPositionId))
            {
                continue;
            }

            toCalculate.Add((emp, existing));
        }

        if (toCalculate.Count > 0)
        {
            var subjects = toCalculate.Select(x => new PerformanceScoreSubject(
                x.Employee.Id,
                owners.GetValueOrDefault(x.Employee.Id, x.Employee.DepartmentId),
                profilesByPosition[x.Employee.JobPositionId],
                ParseStoredComment(x.Existing?.Comment, logger).QualitativeScores)).ToList();

            var scoredMap = await calculator.CalculateAsync(subjects, period, cancellationToken);
            var now = timeProvider.GetUtcNow();
            var newlyCalculatedEmpIds = new List<Guid>();

            foreach (var (emp, existing) in toCalculate)
            {
                if (!scoredMap.TryGetValue(emp.Id, out var scored) || !scored.TotalScore.HasValue)
                {
                    continue;
                }

                // A current CALCULATED score is left as it is; NumbersPublishedAt is never touched by restaging.
                var profileId = profilesByPosition[emp.JobPositionId].Id;
                if (existing?.Status == PerformanceEvaluationStatus.Calculated
                    && existing.EvaluationProfileId == profileId
                    && TryDeserializeSnapshot(existing.SnapshotJson)?.Fingerprint == Fingerprint(profileId, scored))
                {
                    continue;
                }

                var evaluation = existing;
                if (evaluation is null)
                {
                    evaluation = new PerformanceEvaluation
                    {
                        Id = Guid.NewGuid(),
                        EmployeeId = emp.Id,
                        EvaluationPeriodId = period.Id,
                        EvaluationProfileId = profileId,
                        DepartmentId = owners.GetValueOrDefault(emp.Id, emp.DepartmentId),
                    };
                    await db.PerformanceEvaluations.AddAsync(evaluation, cancellationToken);
                }
                else
                {
                    // The score was taken with the profile in force now, so the evaluation records that profile.
                    evaluation.EvaluationProfileId = profileId;
                    evaluation.DepartmentId ??= owners.GetValueOrDefault(emp.Id, emp.DepartmentId);
                }

                await PerformanceEvaluationService.StageAsync(db, evaluation, scored, isDraft: false, now, timeProvider.GetBusinessNow().ToUniversalTime(), cancellationToken);
                if (evaluation.Status == PerformanceEvaluationStatus.Calculated)
                {
                    newlyCalculatedEmpIds.Add(emp.Id);
                }
            }

            await SaveEvaluationChangesAsync(
                "Dữ liệu chốt số vừa bị thay đổi bởi một yêu cầu khác. Hãy tải lại rồi thử lại.",
                cancellationToken);
            await periodLock.CommitAsync(cancellationToken);

            if (notifier is not null)
            {
                foreach (var empId in newlyCalculatedEmpIds)
                {
                    var emp = employees.First(e => e.Id == empId);
                    await notifier.TryPublishAsync(
                        AutomaticNotifications.EvaluationCalculated(emp, period, reviewer),
                        cancellationToken);
                }
            }

            return new BulkCalculateResultDto(
                request.DepartmentId,
                request.PeriodId,
                newlyCalculatedEmpIds.Count,
                skippedDisputed,
                skippedFinal,
                $"Đã chốt số tự động cho {newlyCalculatedEmpIds.Count} đánh giá (gồm bản Calculated đã cũ được tính lại).");
        }

        return new BulkCalculateResultDto(
            request.DepartmentId,
            request.PeriodId,
            0,
            skippedDisputed,
            skippedFinal,
            "Không có đánh giá Draft hoặc Calculated đã cũ cần chốt số.");
    }

    public async Task<PublishDepartmentNumbersResultDto> PublishDepartmentNumbersAsync(
        PublishDepartmentNumbersRequestDto request,
        Guid currentUserId,
        CancellationToken cancellationToken = default)
    {
        var reviewer = await ResolveEmployeeAsync(currentUserId, cancellationToken);
        await EnsureDepartmentInScopeAsync(currentUserId, "calibrate", reviewer, request.DepartmentId, cancellationToken);

        var period = await db.EvaluationPeriods
            .AsNoTracking()
            .FirstOrDefaultAsync(p => p.Id == request.PeriodId, cancellationToken)
            ?? throw new NotFoundException("Kỳ đánh giá", request.PeriodId);

        await using var periodLock = await LockPeriodForWriteAsync(period, cancellationToken);
        if (period.Status is PeriodStatus.Locked or PeriodStatus.Closed)
        {
            throw new BusinessRuleException(
                ErrorCodes.Conflict,
                "Kỳ đánh giá đã khóa hoặc đóng, không thể công bố chốt số.",
                409);
        }

        var rosterDepartments = await RosterDepartmentIdsAsync(request.DepartmentId, includeSubDepartments: true, cancellationToken);
        var empIds = await db.Employees
            .AsNoTracking()
            .OwnedIn(rosterDepartments, period, db)
            .Select(e => e.Id)
            .ToListAsync(cancellationToken);

        var evaluations = await db.PerformanceEvaluations
            .Where(pe => pe.EvaluationPeriodId == request.PeriodId && empIds.Contains(pe.EmployeeId))
            .ToListAsync(cancellationToken);

        var calculated = evaluations
            .Where(pe => pe.Status == PerformanceEvaluationStatus.Calculated)
            .ToList();
        if (calculated.Count == 0)
        {
            throw new ConflictException(
                "Chưa có đánh giá ở trạng thái Calculated để Publish chốt số.",
                ErrorCodes.PerformanceEvaluationInvalidState);
        }

        // Publishing again keeps the appeal window of a result that has not been calculated again since.
        var toPublish = calculated.Where(pe => pe.NumbersPublishedAt is null || pe.CalculatedAt > pe.NumbersPublishedAt).ToList();
        var now = timeProvider.GetUtcNow();
        foreach (var pe in toPublish)
        {
            pe.NumbersPublishedAt = timeProvider.GetBusinessNow().ToUniversalTime();
            pe.UpdatedAt = now;
        }

        await SaveEvaluationChangesAsync(
            "Không thể Publish chốt số do xung đột dữ liệu đồng thời. Hãy tải lại và thử lại.",
            cancellationToken);
        await periodLock.CommitAsync(cancellationToken);

        var windowDays = Math.Max(1, Params.AppealWindowDays);
        if (notifier is not null && toPublish.Count > 0)
        {
            await notifier.TryPublishAsync(
                AutomaticNotifications.EvaluationNumbersPublished(period, reviewer, toPublish.Select(pe => pe.EmployeeId), windowDays),
                cancellationToken);
        }

        return new PublishDepartmentNumbersResultDto(
            request.DepartmentId,
            request.PeriodId,
            now,
            toPublish.Count,
            windowDays,
            toPublish.Count > 0
                ? $"Đã Publish chốt số cho {toPublish.Count} nhân sự, mở cửa sổ khiếu nại {windowDays} ngày."
                : "Không có kết quả mới cần công bố. Hạn khiếu nại giữ nguyên.");
    }

    public async Task<RankingBoardSendResultDto> SendRankingBoardToDirectorAsync(
        SaveRankingBoardRequestDto request,
        Guid currentUserId,
        CancellationToken cancellationToken = default)
    {
        var reviewer = await ResolveEmployeeAsync(currentUserId, cancellationToken);
        await EnsureDepartmentInScopeAsync(currentUserId, "calibrate", reviewer, request.DepartmentId, cancellationToken);

        var hierarchy = await DepartmentHierarchy.LoadAsync(db.Departments.AsNoTracking(), cancellationToken);
        hierarchy.Nodes.TryGetValue(request.DepartmentId, out var deptNode);
        hierarchy.Nodes.TryGetValue(reviewer.DepartmentId, out var reviewerNode);
        if (deptNode?.Level == DepartmentLevelType.Team || reviewerNode?.Level == DepartmentLevelType.Team)
        {
            throw new BusinessRuleException(
                ErrorCodes.Conflict,
                "Cấp nhóm (Team Lead) chỉ được phép lưu đề xuất xếp loại cho Trưởng phòng kiểm soát, không gửi trực tiếp lên Giám đốc chi nhánh.",
                409);
        }

        var board = await GetRankingBoardAsync(request.PeriodId, request.DepartmentId, null, currentUserId, cancellationToken);
        var blockers = board.SendBlockers;
        if (blockers.Count > 0)
        {
            throw new BusinessRuleException(ErrorCodes.Conflict, string.Join(" ", blockers), 409);
        }

        // Check if submitted department tiers deviate beyond Target% + DeviationTolerancePercent on Tier A (A1/A2/A3)
        var adjMap = request.Adjustments.ToDictionary(a => a.EmployeeId);
        var subordinateRows = board.StaffRows.Where(r => !r.IsDepartmentManager).ToList();
        var missingReasonCount = subordinateRows.Count(r =>
        {
            adjMap.TryGetValue(r.EmployeeId, out var adj);
            var effectiveTier = adj?.FinalTier ?? r.FinalTier;
            var effectiveReason = adj is not null ? adj.Reason : r.AdjustmentReason;
            return !string.IsNullOrWhiteSpace(effectiveTier)
                && !string.Equals(effectiveTier, r.SystemTier, StringComparison.OrdinalIgnoreCase)
                && string.IsNullOrWhiteSpace(effectiveReason);
        });
        if (missingReasonCount > 0)
        {
            throw new BusinessRuleException(
                ErrorCodes.Conflict,
                $"Còn {missingReasonCount} nhân viên đổi hạng nhưng thiếu lý do điều chỉnh.",
                409);
        }

        if (board.TargetRatios is not null)
        {
            var projectedTiers = subordinateRows
                .Where(r => !r.IsOnPip)
                .Select(r => (adjMap.TryGetValue(r.EmployeeId, out var adj) ? adj.FinalTier : null) ?? r.FinalTier ?? r.SystemTier)
                .ToList();
            var (projectedRatios, _) = ComputeRatioSetFromTiers(projectedTiers);
            var exceeded = ComputeExceededTierATargets(projectedRatios, board.TargetRatios, board.DeviationTolerancePercent);
            if (exceeded.Count > 0)
            {
                var trimmedReason = request.DepartmentDeviationReason?.Trim() ?? string.Empty;
                var minLen = Params.MinReasonLength;
                if (trimmedReason.Length < minLen)
                {
                    throw new BusinessRuleException(
                        ErrorCodes.Conflict,
                        $"Tỉ lệ xếp hạng nhóm A ({string.Join(", ", exceeded)}) của phòng vượt quá tỷ lệ chuẩn + ngưỡng chênh lệch ({board.DeviationTolerancePercent}%). Vui lòng nhập lý do giải trình cấp phòng tối thiểu {minLen} ký tự.",
                        409);
                }
            }
        }

        var subordinateIds = subordinateRows
            .Select(r => r.EmployeeId)
            .ToHashSet();
        var filteredRequest = subordinateIds.Count > 0
            ? request with { Adjustments = request.Adjustments.Where(a => subordinateIds.Contains(a.EmployeeId)).ToList() }
            : request;

        // L1: the reason is checked before anything is sent, and saved in the same transaction under the period lock.
        if (!string.IsNullOrWhiteSpace(request.DepartmentDeviationReason))
        {
            EnsureNoMarkerSyntax(request.DepartmentDeviationReason, "DepartmentDeviationReason");
        }

        var period = await db.EvaluationPeriods.FirstOrDefaultAsync(p => p.Id == request.PeriodId, cancellationToken)
            ?? throw new NotFoundException("Kỳ đánh giá", request.PeriodId);
        await using var periodLock = await LockPeriodForWriteAsync(period, cancellationToken);
        await SaveRankingAdjustmentsAsync(filteredRequest, isDraft: false, currentUserId, cancellationToken, excludeDepartmentManagers: true);

        if (subordinateIds.Count > 0 && !string.IsNullOrWhiteSpace(request.DepartmentDeviationReason))
        {
            var reasonToSave = request.DepartmentDeviationReason.Trim();
            var evals = await db.PerformanceEvaluations
                .Where(pe => pe.EvaluationPeriodId == request.PeriodId && subordinateIds.Contains(pe.EmployeeId))
                .ToListAsync(cancellationToken);
            foreach (var pe in evals)
            {
                pe.DepartmentDeviationReason = reasonToSave;
            }
            await db.SaveChangesAsync(cancellationToken);
        }

        await periodLock.CommitAsync(cancellationToken);
        var department = await db.Departments.AsNoTracking().SingleAsync(d => d.Id == request.DepartmentId, cancellationToken);
        await NotifyCalibrationSubmittedAsync(department, period, reviewer, cancellationToken);

        return new RankingBoardSendResultDto(
            request.DepartmentId,
            request.PeriodId,
            "SUBMITTED",
            timeProvider.GetUtcNow(),
            "Đã gửi bảng xếp hạng nhân viên cho giám đốc chi nhánh.");
    }

    public async Task<RankingBoardExportDto> ExportRankingBoardAsync(
        Guid periodId,
        Guid? departmentId,
        Guid currentUserId,
        CancellationToken cancellationToken = default)
    {
        var board = await GetRankingBoardAsync(periodId, departmentId, null, currentUserId, cancellationToken);
        var generatedDate = timeProvider.GetUtcNow().ToOffset(TimeSpan.FromHours(7));
        var subtitle = $"Kỳ: {board.PeriodCode} · Xuất ngày {generatedDate:dd/MM/yyyy}";

        using var workbook = G54.BLL.Common.Export.ExcelExportHelper.CreateWorkbook();

        var staffSheet = workbook.AddWorksheet("Nhân viên");
        var staffRows = board.StaffRows
            .Select(row => new object?[]
            {
                row.Rank,
                row.FullName,
                row.OnTimeSla.Value,
                row.AchievedCriteria.HasValue
                    ? string.Create(CultureInfo.InvariantCulture, $"{row.AchievedCriteria}/{row.TotalCriteria}")
                    : "—",
                row.RiskEventCount.Value,
                row.RiskPenalty.Value,
                row.QuantitativeScore.Value,
                row.SystemTier ?? "—",
                row.FinalTier ?? "—",
                row.AdjustmentReason ?? string.Empty,
            })
            .ToArray();
        G54.BLL.Common.Export.ExcelExportHelper.WriteTable(
            staffSheet,
            "BẢNG XẾP HẠNG CHI TIẾT NHÂN VIÊN",
            subtitle,
            ["STT", "Nhân viên", "Trễ hạn (%)", "Đạt chỉ tiêu", "Sự kiện rủi ro", "Phạt", "Điểm đánh giá", "Hạng hệ thống", "Hạng chốt", "Lý do điều chỉnh"],
            staffRows,
            ["#,##0", null, "#,##0.##", null, "#,##0.##", "#,##0.##", "#,##0.##", null, null, null]);
        for (var i = 0; i < board.StaffRows.Count; i++)
        {
            var r = G54.BLL.Common.Export.ExcelExportHelper.HeaderRow + 1 + i;
            var staffRow = board.StaffRows[i];
            if (!string.IsNullOrEmpty(staffRow.SystemTier))
            {
                G54.BLL.Common.Export.ExcelExportHelper.StyleBadge(
                    staffSheet.Cell(r, 8),
                    G54.BLL.Common.Export.ExcelExportHelper.TierTone(staffRow.SystemTier));
            }

            if (!string.IsNullOrEmpty(staffRow.FinalTier))
            {
                G54.BLL.Common.Export.ExcelExportHelper.StyleBadge(
                    staffSheet.Cell(r, 9),
                    G54.BLL.Common.Export.ExcelExportHelper.TierTone(staffRow.FinalTier));
            }
        }

        using var stream = new MemoryStream();
        workbook.SaveAs(stream);
        return new RankingBoardExportDto(
            stream.ToArray(),
            $"xep-hang-phong-{board.PeriodCode}.xlsx");
    }

    public async Task<RankingCompareDto> GetRankingCompareAsync(
        Guid periodId,
        Guid employeeId1,
        Guid employeeId2,
        Guid currentUserId,
        CancellationToken cancellationToken = default)
    {
        var period = await db.EvaluationPeriods
            .AsNoTracking()
            .FirstOrDefaultAsync(p => p.Id == periodId, cancellationToken)
            ?? throw new NotFoundException("Kỳ đánh giá", periodId);

        var first = await LoadRankingCompareEmployeeAsync(employeeId1, period, currentUserId, cancellationToken);
        var second = await LoadRankingCompareEmployeeAsync(employeeId2, period, currentUserId, cancellationToken);

        var metrics = new List<RankingCompareMetricDto>
        {
            CompareRankingMetric("quantitative", "Điểm đánh giá", first.Quantitative, second.Quantitative, higherIsBetter: true),
            CompareRankingMetric("criteria", "Chỉ tiêu đạt", first.CriteriaRate, second.CriteriaRate, higherIsBetter: true),
            CompareRankingMetric("sla", "Trễ hạn", first.Sla, second.Sla, higherIsBetter: true),
            CompareRankingMetric("risk", "Sự kiện rủi ro", first.RiskCount, second.RiskCount, higherIsBetter: false),
        };

        foreach (var (key, label) in CompareGroupKeys)
        {
            metrics.Add(CompareRankingMetric(
                key,
                label,
                first.Groups.GetValueOrDefault(key),
                second.Groups.GetValueOrDefault(key),
                higherIsBetter: true));
        }

        return new RankingCompareDto(
            new RankingCompareEmployeeDto(first.Id, first.Code, first.Name),
            new RankingCompareEmployeeDto(second.Id, second.Code, second.Name),
            metrics);
    }

    private async Task<EvaluationPeriod?> ResolveRankingComparePeriodAsync(EvaluationPeriod period, CancellationToken cancellationToken)
    {
        return await db.EvaluationPeriods
            .AsNoTracking()
            .Where(p => p.PeriodType == period.PeriodType && p.StartDate < period.StartDate)
            .OrderByDescending(p => p.StartDate)
            .FirstOrDefaultAsync(cancellationToken);
    }

    private async Task<List<RankingBoardStaffRowDto>> BuildRankingStaffRowsAsync(
        List<CalibrationEmployeeRowDto> rows,
        EvaluationPeriod period,
        EvaluationPeriod? comparePeriod,
        Guid currentUserId,
        CancellationToken cancellationToken)
    {
        var employeeIds = rows.Select(r => r.EmployeeId).ToList();
        var compareRows = comparePeriod is null
            ? []
            : (await GetDepartmentCalibrationAsync(comparePeriod.Id, rows.Count > 0 ? rows[0].DepartmentId : null, null, currentUserId, includeSubDepartments: true, cancellationToken: cancellationToken))
                .RankedRoster;

        var risks = await LoadRiskEventsByEmployeeAsync(employeeIds, period, cancellationToken);
        var compareRisks = comparePeriod is null
            ? new Dictionary<Guid, List<RiskEvent>>()
            : await LoadRiskEventsByEmployeeAsync(employeeIds, comparePeriod, cancellationToken);

        // M9: a published or locked row reads its penalty, risk events and criteria from the frozen snapshot, never from
        // today's data. What an old snapshot does not hold (the focus KPI gate, older criteria) stays empty.
        var isLocked = period.Status is PeriodStatus.Locked or PeriodStatus.Closed;
        var frozenIds = rows.Where(r => r.IsPublished || isLocked).Select(r => r.EmployeeId).ToList();
        var snapshots = frozenIds.Count == 0 ? [] : (await db.PerformanceEvaluations.AsNoTracking()
                .Where(pe => pe.EvaluationPeriodId == period.Id && frozenIds.Contains(pe.EmployeeId))
                .Select(pe => new { pe.EmployeeId, pe.SnapshotJson })
                .ToListAsync(cancellationToken))
            .ToDictionary(pe => pe.EmployeeId, pe => TryDeserializeSnapshot(pe.SnapshotJson));

        var slaByEmployee = await LoadReportedSlaAsync(db, employeeIds, period, timeProvider.GetBusinessToday(), cancellationToken);
        var compareSla = comparePeriod is null ? [] : await LoadReportedSlaAsync(db, employeeIds, comparePeriod, timeProvider.GetBusinessToday(), cancellationToken);
        var staffRows = new List<RankingBoardStaffRowDto>(rows.Count);
        foreach (var row in rows)
        {
            var frozen = snapshots.GetValueOrDefault(row.EmployeeId);
            var previous = compareRows.FirstOrDefault(r => r.EmployeeId == row.EmployeeId);
            var sla = slaByEmployee[row.EmployeeId];
            var prevSla = compareSla.GetValueOrDefault(row.EmployeeId)?.OnTimeRatePercent;
            var employeeRisks = risks.GetValueOrDefault(row.EmployeeId) ?? [];
            var riskCount = frozen is null ? employeeRisks.Count : frozen.RiskEvents?.Count ?? 0;
            var prevRiskCount = compareRisks.GetValueOrDefault(row.EmployeeId)?.Count;
            var penalty = frozen?.RiskPenalty ?? employeeRisks.Sum(r => RiskPenalty(r, Params));
            var prevPenalty = comparePeriod is null
                ? (decimal?)null
                : (compareRisks.GetValueOrDefault(row.EmployeeId) ?? []).Sum(r => RiskPenalty(r, Params));
            var (achieved, total, criteria, focusGate) = frozen is null
                ? await LoadRankingCriteriaAsync(row.EmployeeId, period, cancellationToken)
                : FrozenRankingCriteria(frozen);
            var confirmedRisks = frozen is null
                ? employeeRisks.Select(r => new RankingBoardRiskEventDto(r.Code, r.Description, r.Severity.ToString())).ToList()
                : (frozen.RiskEvents ?? []).Select(r => new RankingBoardRiskEventDto(r.Code, r.Description,
                    Enum.TryParse<RiskEventSeverity>(r.Severity, true, out var severity) ? severity.ToString() : r.Severity)).ToList();

            staffRows.Add(new RankingBoardStaffRowDto(
                row.Rank,
                row.EmployeeId,
                row.EmployeeCode,
                row.FullName,
                DeltaOf(sla.OnTimeRatePercent, prevSla),
                sla.OnTimeCompletedCount,
                sla.CompletedWithDeadlineCount,
                achieved,
                total,
                criteria,
                DeltaOf(riskCount, prevRiskCount),
                confirmedRisks,
                DeltaOf(penalty, prevPenalty),
                DeltaOf(row.TotalScore, previous?.TotalScore),
                row.ProposedTier,
                row.CalibratedTier,
                row.AdjustmentReason,
                row.EvaluationStatus,
                focusGate.MetCount,
                focusGate.TotalCount,
                focusGate.MaxAllowedTier,
                focusGate.Details,
                criteria.Count(c => c.IsIncentiveEligible),
                row.IsOnPip,
                row.IsDepartmentManager,
                row.NumbersPublishedAt,
                row.ScoreTier,
                row.TierCap,
                row.RankExclusionReason,
                focusGate.PendingReason,
                row.IsCalibrationOutdated,
                row.IsStale,
                row.IsPublished,
                row.IsUnpublishedAtLock));
        }

        return staffRows;
    }

    private (int? Achieved, int? Total, IReadOnlyList<RankingBoardCriterionDto> Criteria, FocusKpiGateResult FocusGate) FrozenRankingCriteria(
        EvaluationStaticSnapshot frozen)
    {
        var kpis = (frozen.CriteriaGroups ?? []).SelectMany(g => g.KpiItems ?? []).ToList();
        if (kpis.Count == 0)
        {
            return (null, null, [], FocusKpiGateResult.Empty);
        }

        var criteria = kpis
            .Where(k => k.TargetValue.HasValue)
            .Select(k => new RankingBoardCriterionDto(
                k.KpiName,
                k.ActualValue,
                k.TargetValue!.Value,
                k.Unit,
                k.IsBaselineMet || (k.AchievementPercent.HasValue && k.AchievementPercent.Value >= Params.EvalKpiMetThresholdPercent),
                k.IsIncentiveEligible))
            .ToList();
        return (criteria.Count(c => c.IsAchieved), kpis.Count, criteria, FocusKpiGateResult.Empty);
    }

    private async Task<(int? Achieved, int? Total, IReadOnlyList<RankingBoardCriterionDto> Criteria, FocusKpiGateResult FocusGate)> LoadRankingCriteriaAsync(
        Guid employeeId,
        EvaluationPeriod period,
        CancellationToken cancellationToken)
    {
        var profile = await FindProfileAsync(
            await db.Employees.AsNoTracking().Where(e => e.Id == employeeId).Select(e => e.JobPositionId).FirstAsync(cancellationToken),
            period,
            cancellationToken);
        if (profile is null)
        {
            return (null, null, [], FocusKpiGateResult.Empty);
        }

        var employee = await db.Employees.AsNoTracking().FirstAsync(e => e.Id == employeeId, cancellationToken);
        var scored = (await calculator.CalculateAsync(
            [new PerformanceScoreSubject(employee.Id, employee.DepartmentId, profile, new Dictionary<Guid, QualitativeScoreInputDto>())],
            period,
            cancellationToken))[employeeId];

        var kpis = scored.Groups.Where(g => !g.IsQualitative).SelectMany(g => g.Kpis).ToList();
        var criteria = kpis
            .Where(k => k.TargetValue.HasValue)
            .Select(k => new RankingBoardCriterionDto(
                k.Name,
                k.ActualValue,
                k.TargetValue!.Value,
                k.Unit,
                k.IsBaselineMet || (k.AchievementPercentCapped.HasValue && k.AchievementPercentCapped.Value >= Params.EvalKpiMetThresholdPercent),
                k.IsIncentiveEligible))
            .ToList();
        var achieved = criteria.Count(c => c.IsAchieved);
        var focusKpiIds = EvaluationPeriodService.ParseFocusKpiIds(period.FocusKpiIds);
        var focusGate = EvaluateFocusKpis(focusKpiIds, scored, Params.EvalKpiMetThresholdPercent);
        return (achieved, kpis.Count, criteria, focusGate);
    }

    private async Task<IReadOnlyList<FocusKpiSummaryDto>> ResolveDepartmentFocusKpisAsync(
        EvaluationPeriod period,
        CancellationToken cancellationToken)
    {
        return await EvaluationPeriodService.ResolveFocusKpiSummariesAsync(db, period.FocusKpiIds, cancellationToken);
    }

    private sealed record FocusKpiGateResult(
        int MetCount,
        int TotalCount,
        string? MaxAllowedTier,
        IReadOnlyList<RankingBoardCriterionDto> Details,
        string? PendingReason = null)
    {
        public static readonly FocusKpiGateResult Empty = new(0, 0, null, []);
    }

    /// <summary>
    /// Checks the focus KPIs the employee's profile carries (P5Y-06). A KPI that is not applicable leaves the set; one whose
    /// target or source is missing keeps the tier pending, and so does a set where nothing is applicable. A profile without
    /// any focus KPI has no requirement.
    /// </summary>
    private static FocusKpiGateResult EvaluateFocusKpis(
        IReadOnlyList<Guid> focusKpiIds,
        PerformanceScoreResult? scoreResult,
        decimal metThresholdPercent)
    {
        if (focusKpiIds.Count == 0 || scoreResult is null)
        {
            return FocusKpiGateResult.Empty;
        }

        var focusSet = focusKpiIds.ToHashSet();
        var focusKpis = scoreResult.Groups
            .Where(g => !g.IsQualitative)
            .SelectMany(g => g.Kpis)
            .Where(k => focusSet.Contains(k.KpiDefinitionId))
            .ToList();
        if (focusKpis.Count == 0)
        {
            return FocusKpiGateResult.Empty;
        }

        var details = focusKpis
            .Where(k => k.TargetValue.HasValue && k.Status is not (KpiScoreStatus.NotApplicable or KpiScoreStatus.NoSample))
            .Select(k => new RankingBoardCriterionDto(
                k.Name,
                k.ActualValue,
                k.TargetValue!.Value,
                k.Unit,
                k.IsBaselineMet || (k.AchievementPercentCapped.HasValue && k.AchievementPercentCapped.Value >= metThresholdPercent),
                k.IsIncentiveEligible))
            .ToList();

        var metCount = details.Count(d => d.IsAchieved);
        var missing = focusKpis
            .Where(k => k.Status is KpiScoreStatus.MissingTarget or KpiScoreStatus.MissingSource or KpiScoreStatus.Partial)
            .Select(k => k.Name)
            .ToList();
        if (missing.Count > 0)
        {
            return new FocusKpiGateResult(metCount, details.Count, null, details,
                $"Chưa đủ căn cứ xét KPI trọng tâm, thiếu Target hoặc nguồn: {string.Join(", ", missing)}");
        }

        if (details.Count == 0)
        {
            return new FocusKpiGateResult(0, 0, null, details, "Mọi KPI trọng tâm đều không áp dụng trong kỳ, chờ chính sách xếp loại");
        }

        // Benchmark A2: Must meet ALL applicable focus KPIs to unlock A2 and A1; otherwise capped at A3.
        var maxAllowedTier = metCount == details.Count ? "A1" : "A3";
        return new FocusKpiGateResult(metCount, details.Count, maxAllowedTier, details);
    }

    private static int TierRank(string? tier) => tier?.ToUpperInvariant() switch
    {
        "A1" => 1,
        "A2" => 2,
        "A3" => 3,
        "B" => 4,
        "C" => 5,
        "D" => 6,
        _ => 99,
    };

    private static bool IsTierAboveCap(string? tier, string? maxAllowedTier) =>
        maxAllowedTier is not null && tier is not null && TierRank(tier) < TierRank(maxAllowedTier);

    private static string? CapTier(string? tier, string? maxAllowedTier) =>
        IsTierAboveCap(tier, maxAllowedTier) ? maxAllowedTier : tier;

    private static RankingBoardDeltaDto DeltaOf(decimal? value, decimal? previous) =>
        new(value, previous, value.HasValue && previous.HasValue ? value.Value - previous.Value : null);

    private static RankingBoardDeltaDto DeltaOf(int value, int? previous) =>
        new(value, previous, previous.HasValue ? value - previous.Value : null);

    private bool IsRankingLocked(EvaluationPeriod period) =>
        timeProvider.GetBusinessToday() >= RankingLockDate(period, Params.RankingLockDay);

    /// <summary>
    /// Month periods lock in their own month, quarter periods in the last month of the quarter and year periods in
    /// December. The lock day is capped at the last day of that month.
    /// </summary>
    private static DateOnly RankingLockDate(EvaluationPeriod period, int lockDay)
    {
        var lockMonthDate = period.PeriodType switch
        {
            PeriodType.Quarter => period.EndDate,
            PeriodType.Year => new DateOnly(period.EndDate.Year, 12, 1),
            _ => period.EndDate,
        };
        var day = Math.Min(lockDay, DateTime.DaysInMonth(lockMonthDate.Year, lockMonthDate.Month));
        return new DateOnly(lockMonthDate.Year, lockMonthDate.Month, day);
    }

    private static List<string> BuildRankingSendBlockers(
        IReadOnlyList<RankingBoardTierDto> tiers,
        IReadOnlyList<RankingBoardStaffRowDto> staffRows,
        int disputedCount,
        bool isLocked)
    {
        var blockers = new List<string>();
        _ = tiers;

        if (!isLocked)
        {
            blockers.Add("Chưa đến ngày chốt số liệu.");
        }

        if (disputedCount > 0)
        {
            blockers.Add($"Còn {disputedCount} nhân viên đang khiếu nại.");
        }

        // M5 (P5D-01): an employee left out of the ranking never keeps the department from counting as sent.
        var subordinateRows = staffRows.Where(r => !r.IsDepartmentManager && r.RankExclusionReason is null).ToList();
        var rowsToCheck = subordinateRows.Count > 0 ? subordinateRows : staffRows.ToList();
        var notCalculated = rowsToCheck.Count(r => r.EvaluationStatus is not "CALCULATED" && r.RankExclusionReason is null);
        if (notCalculated > 0)
        {
            blockers.Add($"Còn {notCalculated} nhân viên chưa hoàn tất tính điểm.");
        }

        var missingReason = rowsToCheck.Count(r => r.FinalTier is not null && r.FinalTier != r.SystemTier && string.IsNullOrWhiteSpace(r.AdjustmentReason));
        if (missingReason > 0)
        {
            blockers.Add($"Còn {missingReason} nhân viên đổi hạng nhưng thiếu lý do điều chỉnh.");
        }

        return blockers;
    }

    /// <summary>Saves only: a caller that sends the board notifies once its own transaction is committed.</summary>
    private async Task SaveRankingAdjustmentsAsync(
        SaveRankingBoardRequestDto request,
        bool isDraft,
        Guid currentUserId,
        CancellationToken cancellationToken,
        bool excludeDepartmentManagers = false)
    {
        var adjustments = request.Adjustments
            .Select(a => new CalibrationAdjustmentItemDto(a.EmployeeId, a.FinalTier, a.Reason))
            .ToList();
        await SubmitDepartmentCalibrationAsync(
            new SubmitCalibrationRequestDto(request.DepartmentId, request.PeriodId, adjustments, null, isDraft),
            currentUserId,
            enforceTierAQuota: false,
            includeSubDepartments: true,
            cancellationToken: cancellationToken,
            excludeDepartmentManagers: excludeDepartmentManagers,
            notify: false);
    }

    private async Task<RankingCompareSubject> LoadRankingCompareEmployeeAsync(
        Guid employeeId,
        EvaluationPeriod period,
        Guid currentUserId,
        CancellationToken cancellationToken)
    {
        var employee = await db.Employees
            .AsNoTracking()
            .FirstOrDefaultAsync(e => e.Id == employeeId, cancellationToken)
            ?? throw new NotFoundException("Nhân viên", employeeId);
        var reviewer = await ResolveEmployeeAsync(currentUserId, cancellationToken);
        await EnsureDepartmentInScopeAsync(currentUserId, "read", reviewer, employee.DepartmentId, cancellationToken);

        var profile = await FindProfileAsync(employee.JobPositionId, period, cancellationToken);
        var evaluation = await db.PerformanceEvaluations
            .AsNoTracking()
            .FirstOrDefaultAsync(pe => pe.EmployeeId == employeeId && pe.EvaluationPeriodId == period.Id, cancellationToken);
        var scored = profile is null
            ? null
            : (await calculator.CalculateAsync(
                [new PerformanceScoreSubject(employee.Id, employee.DepartmentId, profile, new Dictionary<Guid, QualitativeScoreInputDto>())],
                period,
                cancellationToken))[employeeId];

        var (business, serviceQuality, operations) = scored?.ComponentScores() ?? (null, null, null);
        var groups = new Dictionary<string, decimal?>
        {
            ["business"] = business,
            ["serviceQuality"] = serviceQuality,
            ["compliance"] = operations,
        };

        var sla = (await LoadReportedSlaAsync(db, [employeeId], period, timeProvider.GetBusinessToday(), cancellationToken))[employeeId].OnTimeRatePercent;
        var counts = await LoadRankingCriteriaAsync(employeeId, period, cancellationToken);
        var risks = (await LoadRiskEventsByEmployeeAsync([employeeId], period, cancellationToken)).GetValueOrDefault(employeeId) ?? [];

        decimal? criteriaRate = counts.Total is > 0
            ? Math.Round((decimal)counts.Achieved!.Value * 100m / counts.Total.Value, 1, MidpointRounding.AwayFromZero)
            : null;

        return new RankingCompareSubject(
            employee.Id,
            employee.EmployeeCode,
            employee.FullName,
            KeepsStoredScore(evaluation) ? evaluation!.TotalScore : scored?.TotalScore,
            criteriaRate,
            sla,
            risks.Count,
            groups);
    }

    private sealed record RankingCompareSubject(
        Guid Id,
        string Code,
        string Name,
        decimal? Quantitative,
        decimal? CriteriaRate,
        decimal? Sla,
        int RiskCount,
        Dictionary<string, decimal?> Groups);

    private static RankingCompareMetricDto CompareRankingMetric(
        string key,
        string label,
        decimal? value1,
        decimal? value2,
        bool higherIsBetter)
    {
        string? winner = null;
        decimal? difference = null;
        if (value1.HasValue && value2.HasValue && value1.Value != value2.Value)
        {
            var employee1Wins = (value1.Value > value2.Value) == higherIsBetter;
            winner = employee1Wins ? "EMPLOYEE_1" : "EMPLOYEE_2";
            difference = Math.Abs(value1.Value - value2.Value);
        }

        return new RankingCompareMetricDto(key, label, value1, value2, winner, difference, []);
    }
}
