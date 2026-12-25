using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using G54.BLL.Common;
using G54.BLL.Common.Constants;
using G54.BLL.Common.Exceptions;
using G54.BLL.Common.Extensions;
using G54.BLL.Dtos.Evaluation;
using G54.DAL.Entities;
using Microsoft.EntityFrameworkCore;

namespace G54.BLL.Services;

// KPI-CALC 5D (EVALUATION_LIFECYCLE_CONTRACT): snapshot kinds, input fingerprint, calibration limits, blockers, lock time.
public sealed partial class EvaluationService
{
    internal const string SnapshotDraft = "DRAFT";
    internal const string SnapshotApproved = "APPROVED";
    internal const string SnapshotPublished = "PUBLISHED";
    internal const string SnapshotUnpublishedAtLock = "UNPUBLISHED_AT_LOCK";

    /// <summary>A snapshot without a kind predates 5D and was only ever written when results were frozen, so it is read as published.</summary>
    internal static bool IsPublishedSnapshot(EvaluationStaticSnapshot? snapshot) =>
        snapshot is not null && snapshot.Kind is null or SnapshotPublished;

    /// <summary>The automatic lock time: period end date + <paramref name="days"/> at <paramref name="hour"/>, Vietnam time (P5Z-01).</summary>
    internal static DateTimeOffset AutoLockAt(EvaluationPeriod period, int days, int hour) =>
        G54.BLL.Common.Validation.PeriodLockGuard.AutoLockAt(period, days, hour);

    /// <summary>
    /// 5D (N21): a period past its autoLockAt takes no evaluation write even before the sweep locks it (409 PERIOD_LOCKED).
    /// </summary>
    private void EnsureNotOverdue(EvaluationPeriod period)
    {
        if (G54.BLL.Common.Validation.PeriodLockGuard.IsOverdue(period, timeProvider.GetBusinessNow(), Params.PreCloseDeadlineDays, Params.PreCloseDeadlineHour))
        {
            throw new ConflictException(ErrorCodes.GetDefaultMessage(ErrorCodes.PeriodLocked), ErrorCodes.PeriodLocked);
        }
    }

    /// <summary>
    /// 5D item 5: a write on a period first takes its row (<c>SELECT ... FOR UPDATE</c>) in a transaction, reads its status
    /// again and checks the deadline on business time, so it cannot interleave with the system lock or another write. The
    /// caller commits after saving and notifies after the commit. Inside an open transaction, or without a relational
    /// database, only the checks run. When it fails, the transaction it opened is given back at once.
    /// </summary>
    private async Task<PeriodWriteLock> LockPeriodForWriteAsync(EvaluationPeriod period, CancellationToken cancellationToken)
    {
        var transaction = db.Database.IsRelational() && db.Database.CurrentTransaction is null
            ? await db.Database.BeginTransactionAsync(cancellationToken)
            : null;
        try
        {
            if (transaction is not null)
            {
                await db.Database.ExecuteSqlInterpolatedAsync($"SELECT 1 FROM evaluation_period WHERE id = {period.Id} FOR UPDATE", cancellationToken);
                var fresh = await db.EvaluationPeriods.AsNoTracking()
                    .Where(p => p.Id == period.Id)
                    .Select(p => new { p.Status, p.HardLockedThrough })
                    .SingleAsync(cancellationToken);
                period.Status = fresh.Status;
                period.HardLockedThrough = fresh.HardLockedThrough;
            }

            EnsureNotOverdue(period);
        }
        catch when (transaction is not null)
        {
            await transaction.DisposeAsync();
            throw;
        }

        return new PeriodWriteLock(transaction);
    }

    private sealed class PeriodWriteLock(Microsoft.EntityFrameworkCore.Storage.IDbContextTransaction? transaction) : IAsyncDisposable
    {
        public Task CommitAsync(CancellationToken cancellationToken) =>
            transaction?.CommitAsync(cancellationToken) ?? Task.CompletedTask;

        public ValueTask DisposeAsync() => transaction?.DisposeAsync() ?? ValueTask.CompletedTask;
    }

    private DateTimeOffset AutoLockAt(EvaluationPeriod period) =>
        AutoLockAt(period, Params.PreCloseDeadlineDays, Params.PreCloseDeadlineHour);

    /// <summary>
    /// The fingerprint of what the calculator read for one employee: profile, weights, target and its version, actual,
    /// denominator, KPI status and the risk events with their penalty. Decimals are normalised (10 = 10.0000) and every list
    /// is ordered, so only a change of the inputs changes it. Qualitative scores are left out: they are typed on the form
    /// and saved with the score they produce, so they are not a source that can change behind the score.
    /// </summary>
    internal static string Fingerprint(Guid? profileId, PerformanceScoreResult result)
    {
        var text = new StringBuilder();
        text.Append(profileId).Append('|');
        foreach (var group in result.Groups.Where(g => !g.IsQualitative).OrderBy(g => g.EvaluationProfileItemId))
        {
            text.Append('G').Append(group.EvaluationProfileItemId).Append(':').Append(Normal(group.WeightPercent)).Append('|');
            foreach (var kpi in group.Kpis.OrderBy(k => k.KpiDefinitionId).ThenBy(k => k.TargetAssignmentId))
            {
                text.Append('K').Append(kpi.KpiDefinitionId).Append(':')
                    .Append(Normal(kpi.ItemWeightPercent)).Append(':').Append(Normal(kpi.SharePercent)).Append(':')
                    .Append(kpi.TargetAssignmentId).Append(':').Append(kpi.TargetVersion).Append(':')
                    .Append(Normal(kpi.TargetValue)).Append(':').Append(Normal(kpi.ActualValue)).Append(':')
                    .Append(Normal(kpi.ActualDenominator)).Append(':').Append(kpi.Status).Append(':')
                    // Coefficients, baseline points, the cap and the KPI direction show in these (TC-D05).
                    .Append(Normal(kpi.WeightedActualValue)).Append(':').Append(Normal(kpi.BaselinePoints)).Append(':')
                    .Append(Normal(kpi.CapPoints)).Append(':').Append(Normal(kpi.AchievementPercentCapped)).Append(':')
                    .Append(Normal(kpi.ComponentScore)).Append(':').Append(Normal(kpi.AppliedSharePercent)).Append('|');
            }
        }

        foreach (var risk in result.RiskEvents.OrderBy(r => r.Id))
        {
            text.Append('R').Append(risk.Id).Append(':').Append(risk.Status).Append(':').Append(risk.Severity).Append(':')
                .Append(Normal(risk.ConfirmedPenalty ?? risk.PenaltyPoints)).Append('|');
        }

        text.Append("P:").Append(Normal(result.RiskPenalty));
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(text.ToString())));
    }

    private static string Normal(decimal? value) => value?.ToString("G29", CultureInfo.InvariantCulture) ?? "-";

    /// <summary>The draft snapshot written with each calculation: the group scores of the stored total and its fingerprint.</summary>
    internal static string DraftSnapshotJson(Guid? profileId, PerformanceScoreResult result)
    {
        var (business, service, operations) = result.ComponentScores();
        return SerializeSnapshot(new EvaluationStaticSnapshot(
            null, null, result.TotalScore, business, service, operations, result.WeightedScore, result.RiskPenalty, [], [], null, null,
            Kind: SnapshotDraft,
            Fingerprint: Fingerprint(profileId, result)));
    }

    /// <summary>Whether <paramref name="json"/> may be replaced by a new draft snapshot: never once the result is frozen.</summary>
    internal static bool AcceptsDraftSnapshot(string? json) =>
        string.IsNullOrWhiteSpace(json) || TryDeserializeSnapshot(json)?.Kind is SnapshotDraft;

    /// <summary>
    /// Why <paramref name="tier"/> cannot be stored for an employee whose system tier is <paramref name="systemTier"/> (P5A-02),
    /// or null when it can: at most one step from the system tier, not above the cap, and with a reason unless it is the
    /// system tier itself or the save is a draft.
    /// </summary>
    internal static string? CalibrationRefusal(
        string tier, string? systemTier, string? tierCap, string? reason, bool isDraft, IReadOnlyList<string> tierOrder)
    {
        if (systemTier is null)
        {
            return "chưa có hạng hệ thống";
        }

        if (string.Equals(tier, systemTier, StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        var from = IndexOfTier(tierOrder, systemTier);
        var to = IndexOfTier(tierOrder, tier);
        if (from < 0 || to < 0 || Math.Abs(from - to) > 1)
        {
            return $"lệch quá một bậc so với hạng hệ thống {systemTier}";
        }

        if (tierCap is not null && IndexOfTier(tierOrder, tierCap) is var cap and >= 0 && to < cap)
        {
            return $"vượt trần {tierCap}";
        }

        return !isDraft && string.IsNullOrWhiteSpace(reason) ? "thiếu lý do hiệu chỉnh" : null;
    }

    private static int IndexOfTier(IReadOnlyList<string> tierOrder, string tier)
    {
        for (var i = 0; i < tierOrder.Count; i++)
        {
            if (string.Equals(tierOrder[i], tier, StringComparison.OrdinalIgnoreCase))
            {
                return i;
            }
        }

        return -1;
    }

    /// <summary>
    /// Published, so official (contract section 5): FINAL with a published snapshot, or one saved before 5D (no kind). In a
    /// locked period a FINAL result with no snapshot predates 5D and is official too; UNPUBLISHED_AT_LOCK never is.
    /// </summary>
    private static bool IsPublishedEvaluation(PerformanceEvaluation? pe, bool isPeriodStatic)
    {
        if (pe?.Status != PerformanceEvaluationStatus.Final)
        {
            return false;
        }

        var snapshot = TryDeserializeSnapshot(pe.SnapshotJson);
        return snapshot is null ? isPeriodStatic : IsPublishedSnapshot(snapshot);
    }

    private async Task<List<string>> TierOrderAsync(EvaluationPeriod period, CancellationToken cancellationToken) =>
        (await TryLoadActiveRankingPolicyAsync(period, cancellationToken))?.Tiers.OrderBy(t => t.RankOrder).Select(t => t.TierCode).ToList()
            ?? (await LoadDowngradeConfigurationAsync(cancellationToken)).Tiers.Select(t => t.TierCode).ToList();

    /// <summary>Stored calibrations still in force that would be refused on sending (A02): not yet approved, not outdated.</summary>
    private static List<string> StoredCalibrationRefusals(IEnumerable<CalibrationEmployeeRowDto> rows, IReadOnlyList<string> tierOrder) =>
        rows.Where(r => r.IsAdjusted && r.EvaluationStatus != "FINAL" && !r.IsCalibrationOutdated && r.CalibratedTier is not null)
            .Select(r => (Row: r, Cause: CalibrationRefusal(r.CalibratedTier!, r.ProposedTier, r.TierCap, r.AdjustmentReason, false, tierOrder)))
            .Where(r => r.Cause is not null)
            .Select(r => $"{r.Row.EmployeeCode} {r.Row.FullName}: {r.Cause}")
            .ToList();

    private static BusinessRuleException CalibrationNotAllowed(IEnumerable<string> causes) =>
        new(ErrorCodes.CalibrationNotAllowed, $"Không thể lưu hiệu chỉnh: {string.Join("; ", causes)}.", 422);

    /// <summary>The blockers of one calibration roster (contract section 4). Excluded employees (P5D-01) never block.</summary>
    private static List<EvaluationBlockerDto> BlockersOf(
        IEnumerable<CalibrationEmployeeRowDto> rows,
        IEnumerable<(Employee Employee, string Code, string Message)> extra,
        bool forPublish)
    {
        var blockers = new List<EvaluationBlockerDto>();
        foreach (var row in rows.Where(r => r.RankExclusionReason is null && !r.IsPublished))
        {
            var (code, message) = row switch
            {
                { EvaluationStatus: "FINAL", IsStale: false } => (null, null),
                { EvaluationStatus: "FINAL" } => ("STALE", "Điểm đã duyệt nhưng dữ liệu nguồn thay đổi sau đó; trả lại phòng để tính lại"),
                { EvaluationId: null } => ("NOT_EVALUATED", "Chưa có đánh giá trong kỳ"),
                { TotalScore: null } => ("MISSING_DATA", "Chưa có tổng điểm chính thức: thiếu chỉ tiêu, nguồn dữ liệu hoặc hồ sơ đánh giá"),
                { IsStale: true } => ("STALE", "Điểm đã cũ vì dữ liệu nguồn thay đổi sau lần tính gần nhất"),
                { ProposedTier: null } => ("PENDING_TIER", "Đã có điểm nhưng chưa xác định được hạng hệ thống"),
                { IsCalibrationOutdated: true } => ("CALIBRATION_OUTDATED", "Hạng hiệu chỉnh lập trên hạng hệ thống cũ, cần lưu lại"),
                { EvaluationStatus: "DRAFT" or "CALCULATED" or "NOT_STARTED" } => ("NOT_SUBMITTED", "Trưởng phòng chưa gửi đề xuất"),
                { EvaluationStatus: not "FINAL" } when forPublish => ("NOT_APPROVED", "Giám đốc chi nhánh chưa duyệt phòng"),
                _ => (null, null),
            };
            if (code is not null)
            {
                blockers.Add(new EvaluationBlockerDto(
                    row.EmployeeId, row.EmployeeCode, row.FullName, row.DepartmentId, row.DepartmentName, code, message!));
            }
        }

        blockers.AddRange(extra.Select(e => new EvaluationBlockerDto(
            e.Employee.Id, e.Employee.EmployeeCode, e.Employee.FullName, e.Employee.DepartmentId,
            e.Employee.Department?.Name ?? string.Empty, e.Code, e.Message)));
        return blockers;
    }

    private void AddHistory(
        PerformanceEvaluation pe, PerformanceEvaluationHistoryAction action, PerformanceEvaluationStatus? from,
        Guid? changedBy, string? comment, DateTimeOffset at) =>
        db.PerformanceEvaluationHistories.Add(new PerformanceEvaluationHistory
        {
            Id = Guid.NewGuid(),
            PerformanceEvaluationId = pe.Id,
            Action = action,
            FromStatus = from,
            ToStatus = pe.Status,
            OldTotalScore = pe.TotalScore,
            NewTotalScore = pe.TotalScore,
            ChangedBy = changedBy,
            Comment = comment,
            CreatedAt = at,
        });

    /// <summary>
    /// The roster of a department (its sub-departments included) and what blocks approving or publishing it: the calibration
    /// board, open disputes, risk events still OPEN in the period, and department managers the branch manager has not ranked.
    /// </summary>
    private async Task<(List<CalibrationEmployeeRowDto> Rows, List<EvaluationBlockerDto> Blockers)> DepartmentReadinessAsync(
        Employee reviewer, Department department, EvaluationPeriod period, bool forPublish, CancellationToken cancellationToken,
        bool includeSubDepartments = true)
    {
        var rows = (await BuildCalibrationAsync(reviewer, department, period, null, includeSubDepartments, cancellationToken)).RankedRoster;
        var rosterDepartments = await RosterDepartmentIdsAsync(department.Id, includeSubDepartments, cancellationToken);
        var employees = await db.Employees.AsNoTracking()
            .Include(e => e.Department)
            .Include(e => e.JobPosition)
            .OwnedIn(rosterDepartments, period, db)
            .ToListAsync(cancellationToken);
        var ids = employees.Select(e => e.Id).ToList();
        var evaluations = await db.PerformanceEvaluations.AsNoTracking()
            .Where(pe => pe.EvaluationPeriodId == period.Id && ids.Contains(pe.EmployeeId))
            .ToListAsync(cancellationToken);
        var byId = employees.ToDictionary(e => e.Id);
        var extra = new List<(Employee Employee, string Code, string Message)>();
        extra.AddRange(evaluations.DisputedEmployeeIds().Where(byId.ContainsKey)
            .Select(id => (Employee: byId[id], Code: "DISPUTED", Message: "Đang có khiếu nại chưa xử lý xong")));

        var openRisk = await db.RiskEvents.AsNoTracking()
            .OccurredIn(period)
            .Where(r => ids.Contains(r.EmployeeId) && r.Status == RiskEventStatus.Open)
            .Select(r => r.EmployeeId)
            .Distinct()
            .ToListAsync(cancellationToken);
        extra.AddRange(openRisk.Select(id => (Employee: byId[id], Code: "OPEN_RISK_EVENT", Message: "Còn vụ rủi ro trong kỳ đang ở trạng thái mở")));

        // A department manager is ranked by the branch manager: kept Calculated, it counts as sent once it holds a calibration.
        var dmIds = await LoadDepartmentManagerEmployeeIdsAsync(cancellationToken);
        var evalById = evaluations.ToDictionary(pe => pe.EmployeeId);
        foreach (var dm in employees.Where(e => IsDepartmentManager(e, dmIds) && evalById.ContainsKey(e.Id)))
        {
            var pe = evalById[dm.Id];
            if (pe.Status == PerformanceEvaluationStatus.Calculated
                && ParseStoredComment(pe.Comment, logger).CalibrationData is null && pe.FinalTier is null)
            {
                extra.Add((dm, "NOT_SUBMITTED", "Giám đốc chi nhánh chưa xếp hạng Trưởng phòng"));
            }
        }

        // In the evaluation (P5D-06): an employee with an evaluation, or whose position has a profile for the period.
        var profiled = await LoadProfilesByPositionAsync(rows.Select(r => r.JobPositionId), period, cancellationToken);
        // The board already holds only the owning department's employees (X09, review 5D group 1).
        rows = rows.Where(r => r.EvaluationId is not null || profiled.ContainsKey(r.JobPositionId)).ToList();
        // MISSING_DATA and NOT_EVALUATED name what is missing (contract section 4): the scorer's blockers of those few employees.
        var missing = rows.Where(r => (r.EvaluationId is null || r.TotalScore is null) && r.RankExclusionReason is null
                && profiled.ContainsKey(r.JobPositionId) && byId.ContainsKey(r.EmployeeId))
            .Select(r => byId[r.EmployeeId])
            .ToList();
        var missingDetail = new Dictionary<Guid, string>();
        if (missing.Count > 0)
        {
            var scored = await calculator.CalculateAsync(
                missing.Select(e => new PerformanceScoreSubject(e.Id, evalById.GetValueOrDefault(e.Id)?.DepartmentId ?? department.Id, profiled[e.JobPositionId],
                    ParseStoredComment(evalById.GetValueOrDefault(e.Id)?.Comment, logger).QualitativeScores)).ToList(),
                period,
                cancellationToken);
            foreach (var (id, result) in scored.Where(x => x.Value.Blockers.Count > 0))
            {
                missingDetail[id] = $"Thiếu căn cứ tính điểm: {string.Join("; ", result.Blockers.Select(DescribeBlocker))}";
            }
        }

        var dmRows = rows.Where(r => !forPublish && r.IsDepartmentManager && r.EvaluationStatus == "CALCULATED").Select(r => r.EmployeeId).ToHashSet();
        var blockers = BlockersOf(rows.Where(r => !(dmRows.Contains(r.EmployeeId) && r.ProposedTier is not null && !r.IsStale && !r.IsCalibrationOutdated)), extra, forPublish);
        blockers = blockers
            .Select(b => missingDetail.TryGetValue(b.EmployeeId, out var detail)
                ? b.Code switch
                {
                    "MISSING_DATA" => b with { Message = detail },
                    "NOT_EVALUATED" => b with { Message = $"{b.Message}. {detail}" },
                    _ => b,
                }
                : b)
            .ToList();
        return (rows, blockers);
    }

    /// <summary>The frozen result written at approval: tier, rank, head count, department and position (P5A-06).</summary>
    private static string ApprovedSnapshotJson(PerformanceEvaluation pe, CalibrationEmployeeRowDto row, int rankTotal)
    {
        var draft = TryDeserializeSnapshot(pe.SnapshotJson);
        return SerializeSnapshot(new EvaluationStaticSnapshot(
            row.DepartmentId, row.CalibratedTier, row.TotalScore, row.BusinessScore, row.ServiceQualityScore, row.OperationsScore,
            draft?.WeightedKpiScore, row.RiskPenalty ?? 0m, [], [], null, null,
            Kind: SnapshotApproved,
            Fingerprint: draft?.Fingerprint,
            Rank: row.Rank,
            RankTotal: rankTotal,
            DepartmentName: row.DepartmentName,
            JobPositionId: row.JobPositionId,
            JobPositionTitle: row.JobPositionTitle,
            SystemTier: row.ProposedTier,
            TierCap: row.TierCap));
    }

    /// <summary>
    /// Review 5D point 14 (A03): a branch adjustment of an approved tier moves the ranks of the whole department, so every
    /// approved, unpublished result is frozen again with its tier, rank and head count; the adjusted ones get a history row.
    /// </summary>
    private async Task RefreezeApprovedDepartmentAsync(
        Employee reviewer, Department department, EvaluationPeriod period, bool includeSubDepartments,
        Dictionary<Guid, (string? From, string? To, string? Reason)> tierChanges, CancellationToken cancellationToken)
    {
        var rows = (await BuildCalibrationAsync(reviewer, department, period, null, includeSubDepartments, cancellationToken)).RankedRoster;
        var rowIds = rows.Select(r => r.EmployeeId).ToList();
        var approved = await db.PerformanceEvaluations
            .Where(pe => pe.EvaluationPeriodId == period.Id && rowIds.Contains(pe.EmployeeId)
                && pe.Status == PerformanceEvaluationStatus.Final)
            .ToListAsync(cancellationToken);
        approved = approved.Where(pe => !IsPublishedEvaluation(pe, isPeriodStatic: false)).ToList();
        if (approved.Count == 0)
        {
            return;
        }

        var rowById = rows.ToDictionary(r => r.EmployeeId);
        var rankTotal = rows.Count(r => r.Rank.HasValue);
        var now = timeProvider.GetUtcNow();
        foreach (var pe in approved)
        {
            pe.SnapshotJson = ApprovedSnapshotJson(pe, rowById[pe.EmployeeId], rankTotal);
            pe.UpdatedAt = now;
            if (tierChanges.TryGetValue(pe.EmployeeId, out var change))
            {
                AddHistory(pe, PerformanceEvaluationHistoryAction.StatusChanged, pe.Status, reviewer.Id,
                    $"Giám đốc chi nhánh chỉnh loại sau duyệt: {change.From ?? "-"} → {change.To ?? "-"}. Lý do: {change.Reason ?? "-"}", now);
            }
        }

        await SaveEvaluationChangesAsync(
            "Bảng hiệu chuẩn của phòng ban vừa được lưu bởi một yêu cầu khác. Hãy tải lại bảng hiệu chuẩn rồi thử lại.",
            cancellationToken);
    }

    /// <summary>The 409 of a refused approval or publication, by the contract's precedence: dispute, then stale, then any other.</summary>
    private static ConflictException BlockedConflict(List<EvaluationBlockerDto> blockers, string action)
    {
        var names = string.Join(", ", blockers.Select(b => b.EmployeeCode).Distinct());
        var code = blockers.Any(b => b.Code == "DISPUTED") ? ErrorCodes.EvaluationDisputePending
            : blockers.Any(b => b.Code == "STALE") ? ErrorCodes.EvaluationStale
            : ErrorCodes.PerformanceEvaluationInvalidState;
        return new ConflictException($"Chưa thể {action}: còn {blockers.Count} vướng mắc ({names}). Tải lại danh sách vướng mắc để xem chi tiết.", code);
    }
}
