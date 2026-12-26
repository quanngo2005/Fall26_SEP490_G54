using System.Diagnostics;
using G54.BLL.Common;
using G54.BLL.Common.Exceptions;
using G54.BLL.Dtos.Evaluation;
using G54.BLL.Services;
using G54.DAL;
using G54.DAL.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace G54.DbMigrator.PostSeed;

/// <summary>
/// The 2026 evaluations through the real lifecycle (EVALUATION_LIFECYCLE_CONTRACT): for each period, after its ranking
/// lock day and before its autoLockAt, every department manager calculates and sends the ranking board, the branch manager
/// ranks the department managers, approves each department and publishes the branch; then the system locks the period
/// with <see cref="IEvaluationService.LockDuePeriodsAsync"/> at its autoLockAt. A refused step is logged with its reason
/// and only the remaining steps of that branch and period are skipped: the period still locks, unpublished results
/// included. A period already locked is skipped, so a rerun changes nothing; a period whose autoLockAt is not before the
/// business date stays open.
/// </summary>
public sealed class PostSeedEvaluationRunner(IServiceProvider services, SeedClock clock)
{
    private static readonly PeriodType[] LockedTypes = [PeriodType.Month, PeriodType.Quarter, PeriodType.HalfYear, PeriodType.Year];

    public sealed record UnitRow(string BranchCode, Guid BranchManagerAccountId, Guid DepartmentId, string DepartmentCode, Guid? DeptManagerAccountId);

    public sealed record PeriodOutcome(string PeriodCode, string BranchCode, int Published, IReadOnlyList<string> Stuck);

    public async Task<IReadOnlyList<PeriodOutcome>> EvaluateAndLock2026Async(CancellationToken cancellationToken = default)
    {
        var watch = Stopwatch.StartNew();
        List<EvaluationPeriod> periods;
        List<UnitRow> units;
        SystemParametersOptions parameters;
        await using (var scope = services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            periods = await db.EvaluationPeriods.AsNoTracking()
                .Where(p => p.StartDate >= new DateOnly(2026, 1, 1) && p.EndDate <= new DateOnly(2026, 12, 31)
                    && LockedTypes.Contains(p.PeriodType))
                .ToListAsync(cancellationToken);
            units = await db.Database.SqlQueryRaw<UnitRow>(UnitSql).ToListAsync(cancellationToken);
            parameters = scope.ServiceProvider.GetRequiredService<IOptions<SystemParametersOptions>>().Value;
        }

        DateTimeOffset LockAt(EvaluationPeriod p) => new(
            p.EndDate.AddDays(Math.Max(1, parameters.PreCloseDeadlineDays)).ToDateTime(new TimeOnly(Math.Clamp(parameters.PreCloseDeadlineHour, 0, 23), 0)),
            SeedClock.VietnamOffset);

        var outcomes = new List<PeriodOutcome>();
        var locked = 0;
        foreach (var group in periods
                     .Where(p => p.Status is PeriodStatus.Open or PeriodStatus.InReview)
                     .GroupBy(LockAt)
                     .OrderBy(g => g.Key))
        {
            if (group.Key >= clock.Cutoff)
            {
                continue;
            }

            // Periods locking together go month first, then quarter, half-year and year (N17). Each gets two days after the
            // ranking lock day: the department managers calculate from 08:00 and send from 16:00 on the first, the branch
            // manager acts from 08:00 on the second, every step five minutes after the previous one, all before the autoLockAt.
            var ordered = group.OrderBy(p => p.EndDate).ThenBy(p => Array.IndexOf(LockedTypes, p.PeriodType)).ToList();
            for (var i = 0; i < ordered.Count; i++)
            {
                var period = ordered[i];
                var tick = 0;
                var firstDay = period.EndDate.AddDays(2 + (2 * i));
                DateTimeOffset At(int day, int hour) =>
                    new DateTimeOffset(firstDay.AddDays(day).ToDateTime(new TimeOnly(hour, 0)), SeedClock.VietnamOffset)
                        .AddMinutes(5 * tick++);
                foreach (var branch in units.GroupBy(u => (u.BranchCode, u.BranchManagerAccountId)))
                {
                    var outcome = await EvaluateBranchAsync(period, branch.Key.BranchCode, branch.Key.BranchManagerAccountId, branch.ToList(), At, cancellationToken);
                    outcomes.Add(outcome);
                    Console.WriteLine(outcome.Stuck.Count == 0
                        ? $"Post-seed evaluation {outcome.PeriodCode} {outcome.BranchCode}: {outcome.Published} published ({watch.Elapsed.TotalSeconds:0}s)."
                        : $"Post-seed evaluation {outcome.PeriodCode} {outcome.BranchCode}: {outcome.Published} published; stuck: {string.Join(" | ", outcome.Stuck)} ({watch.Elapsed.TotalSeconds:0}s)");
                }
            }

            await using var lockScope = services.CreateAsyncScope();
            clock.Set(group.Key);
            locked += (await lockScope.ServiceProvider.GetRequiredService<IEvaluationService>().LockDuePeriodsAsync(cancellationToken)).Count;
        }

        Console.WriteLine($"Post-seed evaluations 2026: {outcomes.Count} period-branch runs, {locked} periods locked in {watch.Elapsed.TotalSeconds:0.0}s.");
        return outcomes;
    }

    private async Task<PeriodOutcome> EvaluateBranchAsync(
        EvaluationPeriod period,
        string branchCode,
        Guid branchManager,
        List<UnitRow> departments,
        Func<int, int, DateTimeOffset> at,
        CancellationToken cancellationToken)
    {
        var stuck = new List<string>();

        async Task<T?> Step<T>(string name, DateTimeOffset moment, Func<IEvaluationService, Task<T>> action)
            where T : class
        {
            await using var scope = services.CreateAsyncScope();
            clock.Set(moment);
            try
            {
                return await action(scope.ServiceProvider.GetRequiredService<IEvaluationService>());
            }
            catch (AppException ex)
            {
                stuck.Add($"{name}: {ex.ErrorCode} {ex.Message}");
                return null;
            }
        }

        // Step 1: each department manager calculates; steps 2-4 are skipped for a department whose step fails.
        var calculated = new List<(UnitRow Unit, Guid Manager)>();
        foreach (var unit in departments)
        {
            if (unit.DeptManagerAccountId is not Guid manager)
            {
                stuck.Add($"{unit.DepartmentCode}: no department manager account");
                continue;
            }

            if (await Step($"{unit.DepartmentCode} calculate", at(0, 8), s => s.BulkCalculateDepartmentAsync(
                    new BulkCalculateRankingBoardRequestDto(unit.DepartmentId, period.Id), manager, cancellationToken)) is not null)
            {
                calculated.Add((unit, manager));
            }
        }

        if (period.Code == AppealPeriodCode)
        {
            await RecordDecidedAppealsAsync(cancellationToken);
        }

        var ready = new List<UnitRow>();
        foreach (var (unit, manager) in calculated)
        {
            var board = await Step($"{unit.DepartmentCode} board", at(0, 16), s => s.GetRankingBoardAsync(
                period.Id, unit.DepartmentId, null, manager, cancellationToken));
            if (board is null)
            {
                continue;
            }

            if (!board.StaffRows.Any(r => !r.IsDepartmentManager && r.EvaluationStatus == "CALCULATED"))
            {
                // Nothing left to send: already sent, or nobody could be scored (the board says why).
                if (!board.IsSentToDirector && board.SendBlockers.Count > 0)
                {
                    stuck.Add($"{unit.DepartmentCode} send: {string.Join(" ", board.SendBlockers)}");
                    continue;
                }
            }
            else
            {
                board = await Step($"{unit.DepartmentCode} auto-assign", at(0, 16), s => s.AutoAssignRankingBoardAsync(
                    new AutoAssignRankingBoardRequestDto(unit.DepartmentId, period.Id), manager, cancellationToken));
                // The system tiers are sent as they are; a Tier A ratio above target plus tolerance needs the department's reason.
                var reason = board?.ExceededRatioTiers is { Count: > 0 }
                    ? "Giữ nguyên xếp loại đề xuất của hệ thống theo điểm đã tính trong kỳ."
                    : null;
                if (board is null || await Step($"{unit.DepartmentCode} send", at(0, 16), s => s.SendRankingBoardToDirectorAsync(
                        new SaveRankingBoardRequestDto(unit.DepartmentId, period.Id, [], reason), manager, cancellationToken)) is null)
                {
                    continue;
                }
            }

            ready.Add(unit);
        }

        var toPublish = false;
        foreach (var unit in ready)
        {
            var calibration = await Step($"{unit.DepartmentCode} calibration", at(1, 8), s => s.GetDepartmentCalibrationAsync(
                period.Id, unit.DepartmentId, null, branchManager, includeSubDepartments: true, cancellationToken));
            if (calibration is null)
            {
                continue;
            }

            // A department manager is ranked by the branch manager, at the system tier.
            var managers = calibration.RankedRoster
                .Where(r => r.IsDepartmentManager && r.EvaluationStatus == "CALCULATED" && r.CalibratedTier is null && r.ProposedTier is not null)
                .Select(r => new CalibrationAdjustmentItemDto(r.EmployeeId, r.ProposedTier!))
                .ToList();
            if (managers.Count > 0 && await Step($"{unit.DepartmentCode} rank managers", at(1, 8), s => s.SaveBranchCalibrationAdjustmentsAsync(
                    new SubmitCalibrationRequestDto(unit.DepartmentId, period.Id, managers), branchManager, cancellationToken)) is null)
            {
                continue;
            }

            toPublish |= calibration.RankedRoster.Any(r => r.EvaluationStatus is "CALCULATED" or "SUBMITTED"
                || (r.EvaluationStatus == "FINAL" && !r.IsPublished));
            if (calibration.RankedRoster.Any(r => r.EvaluationStatus is "CALCULATED" or "SUBMITTED"))
            {
                await Step($"{unit.DepartmentCode} approve", at(1, 8), s => s.ApproveDepartmentCalibrationAsync(
                    unit.DepartmentId, new ApproveDepartmentRankingRequestDto(period.Id), branchManager, cancellationToken));
            }
        }

        // The service decides whether a stuck department keeps the branch from publishing; nothing left to publish is a rerun.
        var published = 0;
        if (toPublish)
        {
            var result = await Step("publish", at(1, 8), s => s.PublishPeriodResultsAsync(
                new PublishPeriodRequestDto(period.Id), branchManager, cancellationToken));
            published = result?.TotalPublishedEvaluations ?? 0;
        }

        return new PeriodOutcome(period.Code, branchCode, published, stuck);
    }

    private const string AppealPeriodCode = "2026-10";

    /// <summary>
    /// The two decided appeals of October 2026 the demo shows (formerly in the SQL seed), written in their final state between the
    /// calculation and the send: NV003's WORK appeal ACCEPTED on his latest October Work assigned before filing, and
    /// NV020's RISK_EVENT appeal REJECTED on EVL-RISK-2026-10-NV020. Not through AppealService: accepting a WORK appeal
    /// there syncs the Work to Core Banking (HO- transactions), which is an open question. Filed one hour after the
    /// calculation and decided within five hours, so neither is ever open (DISPUTED). A branch without their calculated
    /// evaluation writes nothing; a calculated one without its Work or risk event stops the seed. Their IDs hash the old stable
    /// evaluation key, so every fresh build gives the same IDs; an existing appeal is kept as it is.
    /// </summary>
    private async Task RecordDecidedAppealsAsync(CancellationToken cancellationToken)
    {
        await using var scope = services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var missing = await db.Database.SqlQueryRaw<string>(MissingAppealSourceSql).ToListAsync(cancellationToken);
        if (missing.Count > 0)
        {
            throw new InvalidOperationException($"Post-seed appeals 2026-10: no source for {string.Join(", ", missing)}.");
        }

        // sql-reviewed: executes compile-time constant SQL without any input value
        await db.Database.ExecuteSqlRawAsync(DecidedAppealsSql, cancellationToken);
    }

    private const string AppealCaseSql = """
        WITH appeal_case AS (
            SELECT e.employee_code, e.id AS employee_id, e.manager_id, pe.id AS evaluation_id, pe.calculated_at,
                   md5('evaluation-demo-' || e.id::text || '-' || p.id::text)::uuid AS stable_key
            FROM employee e
            JOIN evaluation_period p ON p.code = '2026-10'
            JOIN performance_evaluation pe ON pe.employee_id = e.id AND pe.evaluation_period_id = p.id AND pe.calculated_at IS NOT NULL
            WHERE e.employee_code IN ('NV003', 'NV020')
        ), work_source AS (
            SELECT c.*, w.id AS work_id
            FROM appeal_case c
            JOIN LATERAL (
                SELECT wk.id FROM work wk
                WHERE wk.assignee_employee_id = c.employee_id
                  AND (wk.assigned_at AT TIME ZONE 'Asia/Ho_Chi_Minh')::date BETWEEN DATE '2026-10-01' AND DATE '2026-10-31'
                  AND wk.assigned_at < c.calculated_at + interval '1 hour'
                ORDER BY wk.assigned_at DESC, wk.id LIMIT 1) w ON TRUE
            WHERE c.employee_code = 'NV003'
        ), risk_source AS (
            SELECT c.*, r.id AS risk_event_id
            FROM appeal_case c
            JOIN risk_event r ON r.code = 'EVL-RISK-2026-10-' || c.employee_code
            WHERE c.employee_code = 'NV020'
        )
        """;

    private const string MissingAppealSourceSql = AppealCaseSql + """
        SELECT x.what AS "Value" FROM (VALUES ('NV003 October Work'), ('NV020 EVL-RISK-2026-10-NV020')) x(what)
        WHERE (x.what LIKE 'NV003%' AND EXISTS (SELECT 1 FROM appeal_case WHERE employee_code = 'NV003') AND NOT EXISTS (SELECT 1 FROM work_source))
           OR (x.what LIKE 'NV020%' AND EXISTS (SELECT 1 FROM appeal_case WHERE employee_code = 'NV020') AND NOT EXISTS (SELECT 1 FROM risk_source))
        """;

    private const string DecidedAppealsSql = AppealCaseSql + """
        , inserted_work AS (
            INSERT INTO appeal (
                id, employee_id, performance_evaluation_id, appeal_type, work_id, risk_event_id,
                status, reason, filed_at, forwarded_by, forwarded_at, dm_note,
                resolved_by, decided_at, submitted_to_ho_at, note, updated_at)
            SELECT md5('seed-eval-work-appeal:' || c.stable_key)::uuid,
                   c.employee_id, c.evaluation_id, 'WORK', c.work_id, NULL,
                   'ACCEPTED'::appeal_status,
                   'Đối chiếu mã CIF và kết quả giao dịch Core Banking bị lệch với chứng từ thực tế.',
                   c.calculated_at + interval '1 hour',
                   c.manager_id, c.calculated_at + interval '2 hours', 'Đã kiểm tra chứng từ, đề nghị BM gửi Hội sở đồng bộ.',
                   bm.id, c.calculated_at + interval '4 hours', c.calculated_at + interval '4 hours',
                   'Đã gửi Hội sở đồng bộ lại kết quả Core Banking.', c.calculated_at + interval '4 hours'
            FROM work_source c
            JOIN employee bm ON bm.employee_code = 'NV001'
            ON CONFLICT DO NOTHING
            RETURNING id)
        INSERT INTO appeal (
            id, employee_id, performance_evaluation_id, appeal_type, work_id, risk_event_id,
            status, reason, filed_at, forwarded_by, forwarded_at, dm_note,
            resolved_by, decided_at, submitted_to_ho_at, note, updated_at)
        SELECT md5('seed-eval-risk-appeal:' || c.stable_key)::uuid,
               c.employee_id, c.evaluation_id, 'RISK_EVENT', NULL, c.risk_event_id,
               'REJECTED'::appeal_status,
               'Đề nghị QA rà soát lại sự kiện rủi ro vì đã bổ sung hồ sơ khách hàng đúng hạn.',
               c.calculated_at + interval '1 hour',
               c.manager_id, c.calculated_at + interval '2 hours', 'Chuyển QA kiểm tra lại chứng từ khắc phục.',
               qa.id, c.calculated_at + interval '5 hours', NULL,
               'Hồ sơ bổ sung sau thời điểm chốt kiểm tra, giữ nguyên sự kiện rủi ro.', c.calculated_at + interval '5 hours'
        FROM risk_source c
        JOIN employee qa ON qa.employee_code = 'NV002'
        ON CONFLICT DO NOTHING
        """;

    /// <summary>
    /// Each branch with an active branch manager account, and each of its departments with the account of the active
    /// department manager working in it (none when the department has no such account).
    /// </summary>
    private const string UnitSql = """
        SELECT b.code AS "BranchCode", bm.account_id AS "BranchManagerAccountId", d.id AS "DepartmentId",
               d.code AS "DepartmentCode", dm.account_id AS "DeptManagerAccountId"
        FROM department b
        CROSS JOIN LATERAL (
            SELECT a.id AS account_id FROM employee e
            JOIN account a ON a.employee_id = e.id
            JOIN user_role ur ON ur.account_id = a.id
            JOIN role r ON r.id = ur.role_id AND r.code = 'BRANCH_MANAGER'
            WHERE e.department_id = b.id AND e.status = 'ACTIVE'
            ORDER BY e.employee_code LIMIT 1) bm
        JOIN department d ON d.parent_department_id = b.id AND d.level_type = 'DEPARTMENT'
        LEFT JOIN LATERAL (
            SELECT a.id AS account_id FROM employee e
            JOIN account a ON a.employee_id = e.id
            JOIN user_role ur ON ur.account_id = a.id
            JOIN role r ON r.id = ur.role_id AND r.code = 'DEPT_MANAGER'
            WHERE e.department_id = d.id AND e.status = 'ACTIVE'
            ORDER BY e.employee_code LIMIT 1) dm ON TRUE
        WHERE b.level_type = 'BRANCH'
        ORDER BY b.code, d.code
        """;
}
