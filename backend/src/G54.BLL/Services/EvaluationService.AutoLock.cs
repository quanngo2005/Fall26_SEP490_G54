using System.Data;
using System.Text.Json.Nodes;
using G54.BLL.Common;
using G54.BLL.Common.Constants;
using G54.BLL.Common.Exceptions;
using G54.BLL.Common.Extensions;
using G54.BLL.Common.Validation;
using G54.BLL.Dtos.Evaluation;
using G54.BLL.Dtos.EvaluationPeriod;
using G54.DAL.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace G54.BLL.Services;

// KPI-CALC 5D: the system locks every period at its autoLockAt (P5Z-01). A branch manager may lock it earlier once every branch
// is done (decision of 25/12/2026); both go through ApplyPeriodLockAsync.
public sealed partial class EvaluationService
{
    private static readonly PeriodType[] AutoLockedPeriodTypes = [PeriodType.Month, PeriodType.Quarter, PeriodType.HalfYear, PeriodType.Year];

    private const string SystemLockActor = "SYSTEM";

    private static readonly Action<ILogger, Guid, string, int, Exception?> LogPeriodLocked =
        LoggerMessage.Define<Guid, string, int>(LogLevel.Information, new EventId(5401, "PeriodLocked"),
            "Period {PeriodId} locked by {LockedBy}; {Unpublished} result(s) were not published");

    private static readonly Action<ILogger, Guid, Exception?> LogPeriodAutoLockFailed =
        LoggerMessage.Define<Guid>(LogLevel.Error, new EventId(5402, "PeriodAutoLockFailed"), "Locking period {PeriodId} failed");

    public async Task<IReadOnlyList<Guid>> LockDuePeriodsAsync(CancellationToken cancellationToken = default)
    {
        var now = timeProvider.GetBusinessNow();
        var candidates = await db.EvaluationPeriods.AsNoTracking()
            .Where(p => (p.Status == PeriodStatus.Open || p.Status == PeriodStatus.InReview) && AutoLockedPeriodTypes.Contains(p.PeriodType))
            .ToListAsync(cancellationToken);
        // N17: periods ending on the same day lock month first, then quarter, half-year and year.
        candidates = candidates
            .OrderBy(p => p.EndDate)
            .ThenBy(p => Array.IndexOf(AutoLockedPeriodTypes, p.PeriodType))
            .ToList();

        var locked = new List<Guid>();
        foreach (var period in candidates.Where(p => AutoLockAt(p) <= now))
        {
            // One transaction per period: a failure leaves that period open for the next sweep and never blocks the others.
            try
            {
                if (await LockPeriodBySystemAsync(period.Id, cancellationToken))
                {
                    locked.Add(period.Id);
                }
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                db.ChangeTracker.Clear();
                LogPeriodAutoLockFailed(logger, period.Id, ex);
            }
        }

        return locked;
    }

    private async Task<bool> LockPeriodBySystemAsync(Guid periodId, CancellationToken cancellationToken)
    {
        await using var transaction = db.Database.IsRelational()
            ? await db.Database.BeginTransactionAsync(IsolationLevel.ReadCommitted, cancellationToken)
            : null;
        if (transaction is not null)
        {
            await db.Database.ExecuteSqlInterpolatedAsync($"SELECT 1 FROM evaluation_period WHERE id = {periodId} FOR UPDATE", cancellationToken);
        }

        // Read again under the row lock: another sweep or request may have locked it meanwhile.
        var period = await db.EvaluationPeriods.FirstAsync(p => p.Id == periodId, cancellationToken);
        var now = timeProvider.GetBusinessNow();
        if (period.Status is not (PeriodStatus.Open or PeriodStatus.InReview) || AutoLockAt(period) > now)
        {
            return false;
        }

        var applied = await ApplyPeriodLockAsync(period, now, SystemLockActor, cancellationToken);
        await db.SaveChangesAsync(cancellationToken);
        if (transaction is not null)
        {
            await transaction.CommitAsync(cancellationToken);
        }

        await AfterPeriodLockedAsync(period, SystemLockActor, applied, cancellationToken);
        return true;
    }

    public async Task<LockPeriodResultDto> LockPeriodAsync(Guid periodId, Guid currentUserId, CancellationToken cancellationToken = default)
    {
        var manager = await ResolveEmployeeAsync(currentUserId, cancellationToken);
        var scope = await DepartmentsInFinalizeScopeAsync(currentUserId, manager, cancellationToken);
        if (scope is { Count: 0 })
        {
            throw new ForbiddenException("Bạn không có quyền khóa kỳ đánh giá.");
        }

        var period = await db.EvaluationPeriods.FirstOrDefaultAsync(p => p.Id == periodId, cancellationToken)
            ?? throw new NotFoundException("Kỳ đánh giá", periodId);

        // Of two requests, or a request and the sweep, the second one waits here and then sees the period locked.
        await using var periodLock = await LockPeriodForWriteAsync(period, cancellationToken);
        PeriodLockGuard.EnsureWritable(period);
        await EnsureLockableByHandAsync(period, manager, scope, cancellationToken);

        var now = timeProvider.GetBusinessNow();
        var applied = await ApplyPeriodLockAsync(period, now, manager.EmployeeCode, cancellationToken);
        await SaveEvaluationChangesAsync("Kỳ đánh giá vừa có thay đổi từ một yêu cầu khác. Hãy tải lại rồi thử lại.", cancellationToken);
        await periodLock.CommitAsync(cancellationToken);

        await AfterPeriodLockedAsync(period, manager.EmployeeCode, applied, cancellationToken);
        return new LockPeriodResultDto(period.Id, period.Status.ToEnumString(), now, manager.EmployeeCode);
    }

    /// <summary>
    /// What a lock by hand waits for (contract section 5.1): the period has ended, its child periods are locked, nothing is left
    /// open or unpublished in any branch, since they all share the period, and no employee can still appeal.
    /// </summary>
    private async Task EnsureLockableByHandAsync(
        EvaluationPeriod period, Employee manager, IReadOnlyCollection<Guid>? scope, CancellationToken cancellationToken)
    {
        if (!AutoLockedPeriodTypes.Contains(period.PeriodType))
        {
            throw NotLockable("Kỳ ngày và kỳ tuần không khóa riêng.");
        }

        if (timeProvider.GetBusinessToday() <= period.EndDate)
        {
            throw NotLockable($"Chỉ khóa được kỳ sau ngày cuối kỳ {period.EndDate:dd/MM/yyyy}.");
        }

        var openChildren = await db.EvaluationPeriods.AsNoTracking()
            .Where(p => p.ParentPeriodId == period.Id && AutoLockedPeriodTypes.Contains(p.PeriodType)
                && p.Status != PeriodStatus.Locked && p.Status != PeriodStatus.Closed)
            .OrderBy(p => p.StartDate)
            .Select(p => p.Code)
            .ToListAsync(cancellationToken);
        if (openChildren.Count > 0)
        {
            throw NotLockable($"Cần khóa các kỳ con trước: {string.Join(", ", openChildren)}.");
        }

        var evaluations = await db.PerformanceEvaluations.AsNoTracking()
            .Where(pe => pe.EvaluationPeriodId == period.Id)
            .ToDictionaryAsync(pe => pe.EmployeeId, cancellationToken);
        var own = new List<EvaluationBlockerDto>();
        var otherUnits = new List<string>();
        foreach (var department in await DepartmentsToPublishAsync(period, scope: null, cancellationToken))
        {
            var (rows, blockers) = await DepartmentReadinessAsync(manager, department, period, forPublish: true, cancellationToken, includeSubDepartments: false);
            blockers.AddRange(rows
                .Where(r => r.RankExclusionReason is null && AwaitsPublication(evaluations.GetValueOrDefault(r.EmployeeId)))
                .Select(r => new EvaluationBlockerDto(r.EmployeeId, r.EmployeeCode, r.FullName, r.DepartmentId, r.DepartmentName,
                    "NOT_PUBLISHED", "Đã duyệt nhưng chưa công bố")));
            if (scope is null || scope.Contains(department.Id))
            {
                own.AddRange(blockers);
            }
            else if (blockers.Count > 0)
            {
                otherUnits.Add(department.Name);
            }
        }

        if (own.Count > 0)
        {
            throw BlockedConflict(own, "khóa kỳ");
        }

        // The employees of another branch are not named to this manager, only their units.
        if (otherUnits.Count > 0)
        {
            throw new ConflictException(
                $"Chưa thể khóa kỳ: đơn vị ngoài phạm vi của bạn còn vướng mắc ({string.Join(", ", otherUnits)}).",
                ErrorCodes.PerformanceEvaluationInvalidState);
        }

        var appealable = evaluations.Values
            .Where(pe => !AppealWindow.IsExpired(pe, Params.AppealWindowDays, timeProvider.GetBusinessNow()))
            .ToList();
        if (appealable.Count > 0)
        {
            var until = appealable.Max(pe => AppealWindow.Deadline(pe, Params.AppealWindowDays)).ToOffset(TimeProviderExtensions.BusinessUtcOffset);
            throw NotLockable($"Còn hạn khiếu nại đến {until:HH:mm dd/MM/yyyy}.");
        }
    }

    private static bool AwaitsPublication(PerformanceEvaluation? pe) =>
        pe is { Status: PerformanceEvaluationStatus.Final, FinalTier: not null } && !IsPublishedSnapshot(TryDeserializeSnapshot(pe.SnapshotJson));

    private static ConflictException NotLockable(string reason) =>
        new($"Chưa thể khóa kỳ. {reason}", ErrorCodes.EvaluationPeriodInvalidState);

    private sealed record AppliedPeriodLock(int Unpublished, List<Guid> CarriedSubmitters, EvaluationPeriod? NextPeriod);

    /// <summary>
    /// The one lock of a period, whoever asks for it: freezes the results, writes the <c>lock</c> block and carries pending results
    /// over. The caller holds the period row, has checked that it may lock, and saves.
    /// </summary>
    private async Task<AppliedPeriodLock> ApplyPeriodLockAsync(
        EvaluationPeriod period, DateTimeOffset now, string lockedBy, CancellationToken cancellationToken)
    {
        var evaluations = await db.PerformanceEvaluations
            .Include(pe => pe.Employee)
            .Where(pe => pe.EvaluationPeriodId == period.Id)
            .ToListAsync(cancellationToken);
        // N28: everyone in the evaluation without a published result, those who never got an evaluation row included
        // (no row is created for them).
        var evaluated = evaluations.Select(pe => pe.EmployeeId).ToHashSet();
        var roster = await db.Employees.AsNoTracking()
            .InEvaluationOf(period, db)
            .Where(e => !evaluated.Contains(e.Id))
            .Select(e => new { e.EmployeeCode, e.JobPositionId })
            .ToListAsync(cancellationToken);
        var profiled = await LoadProfilesByPositionAsync(roster.Select(e => e.JobPositionId), period, cancellationToken);
        var unpublished = evaluations
            .Where(pe => !IsPublishedEvaluation(pe, isPeriodStatic: false))
            .Select(pe => pe.Employee.EmployeeCode)
            .Concat(roster.Where(e => profiled.ContainsKey(e.JobPositionId)).Select(e => e.EmployeeCode))
            .OrderBy(code => code, StringComparer.Ordinal)
            .ToList();

        // Only a published result is official (contract section 5, N19): every other, approved or not, gets UNPUBLISHED_AT_LOCK.
        await CapturePeriodSnapshotsAsync(period, evaluations, SnapshotUnpublishedAtLock, cancellationToken);

        if (rankingPolicies is not null && string.IsNullOrWhiteSpace(period.RankingPolicySnapshotJson))
        {
            period.RankingPolicySnapshotJson = await rankingPolicies.BuildSnapshotJsonAsync(period, cancellationToken);
        }

        // lockedAt is business time in UTC, the clock of an appeal's DecidedAt (points 21, 24); UpdatedAt is technical time.
        period.RankingPolicySnapshotJson = WithLockBlock(period.RankingPolicySnapshotJson, now.ToUniversalTime(), lockedBy, unpublished);
        period.Status = PeriodStatus.Locked;
        period.HardLockedThrough ??= period.EndDate;
        period.UpdatedAt = timeProvider.GetUtcNow();

        var (carried, nextPeriod) = await CarryOverPendingResultsAsync(period, cancellationToken);
        return new AppliedPeriodLock(unpublished.Count, carried, nextPeriod);
    }

    private async Task AfterPeriodLockedAsync(
        EvaluationPeriod period, string lockedBy, AppliedPeriodLock applied, CancellationToken cancellationToken)
    {
        LogPeriodLocked(logger, period.Id, lockedBy, applied.Unpublished, null);
        if (applied.CarriedSubmitters.Count > 0 && applied.NextPeriod is not null && notifier is not null)
        {
            await notifier.TryPublishAsync(
                AutomaticNotifications.ResultSubmissionsCarriedOver(applied.CarriedSubmitters, applied.NextPeriod), cancellationToken);
        }
    }

    /// <summary>The <c>lock</c> block of the ranking policy snapshot: when, by whom, the rule in force and who was not published.</summary>
    private string WithLockBlock(string? policyJson, DateTimeOffset lockedAt, string lockedBy, IReadOnlyList<string> unpublished)
    {
        var root = (string.IsNullOrWhiteSpace(policyJson) ? null : JsonNode.Parse(policyJson) as JsonObject) ?? [];
        root["lock"] = new JsonObject
        {
            ["lockedAt"] = lockedAt,
            ["lockedBy"] = lockedBy,
            ["preCloseDeadlineDays"] = Params.PreCloseDeadlineDays,
            ["preCloseDeadlineHour"] = Params.PreCloseDeadlineHour,
            ["unpublishedEmployeeCodes"] = new JsonArray([.. unpublished.Select(code => (JsonNode?)code)]),
        };
        return root.ToJsonString();
    }

    /// <summary>
    /// A result still SUBMITTED/UNDER_REVIEW at the lock has not been reconciled; it moves to the next open period of the same
    /// type so it is not stranded. With no such period the results stay as they are.
    /// </summary>
    private async Task<(List<Guid> Submitters, EvaluationPeriod? NextPeriod)> CarryOverPendingResultsAsync(
        EvaluationPeriod period, CancellationToken cancellationToken)
    {
        var pending = await db.ResultSubmissions
            .Where(r => r.Status == SubmissionStatus.Submitted || r.Status == SubmissionStatus.UnderReview)
            .Where(ResultSubmissionPeriodScope.InPeriod(period.Id, period.StartDate, period.EndDate))
            .ToListAsync(cancellationToken);
        if (pending.Count == 0)
        {
            return ([], null);
        }

        var nextPeriod = await db.EvaluationPeriods.AsNoTracking()
            .Where(p => p.PeriodType == period.PeriodType && p.StartDate > period.EndDate && p.Status == PeriodStatus.Open)
            .OrderBy(p => p.StartDate)
            .FirstOrDefaultAsync(cancellationToken);
        if (nextPeriod is null)
        {
            return ([], null);
        }

        var now = timeProvider.GetUtcNow();
        foreach (var submission in pending)
        {
            submission.CarriedOverToPeriodId = nextPeriod.Id;
            submission.UpdatedAt = now;
        }

        return (pending.Select(r => r.SubmitterEmployeeId).Distinct().ToList(), nextPeriod);
    }

    public async Task<IReadOnlyList<Guid>> SendPreCloseRemindersAsync(CancellationToken cancellationToken = default)
    {
        var now = timeProvider.GetBusinessNow();
        var open = await db.EvaluationPeriods.AsNoTracking()
            .Where(p => (p.Status == PeriodStatus.Open || p.Status == PeriodStatus.InReview) && AutoLockedPeriodTypes.Contains(p.PeriodType))
            .ToListAsync(cancellationToken);
        var due = open
            .Select(p => (Period: p, LockAt: AutoLockAt(p)))
            .Where(x => x.LockAt > now && x.LockAt.AddDays(-Params.PreCloseCheckDays) <= now)
            .ToList();
        if (due.Count == 0 || notifier is null)
        {
            return [];
        }

        // Once per period: only this reminder's own title marks it as sent (other SYSTEM_ALERTs on the period do not).
        var dueIds = due.Select(x => x.Period.Id).ToList();
        var reminded = await db.Notifications.AsNoTracking()
            .Where(n => n.Type == NotificationType.SystemAlert && n.RelatedType == NotificationRelatedType.EvaluationPeriod
                && n.RelatedId != null && dueIds.Contains(n.RelatedId.Value) && n.Title.StartsWith(PreCloseReminderTitle))
            .Select(n => n.RelatedId!.Value)
            .Distinct()
            .ToListAsync(cancellationToken);
        due = due.Where(x => !reminded.Contains(x.Period.Id)).ToList();
        if (due.Count == 0)
        {
            return [];
        }

        var hierarchy = await DepartmentHierarchy.LoadAsync(db.Departments.AsNoTracking(), cancellationToken);
        var branchManagers = await RecipientsWithDepartmentAsync(RoleCodes.BranchManager, cancellationToken);
        var deptManagers = await RecipientsWithDepartmentAsync(RoleCodes.DeptManager, cancellationToken);
        var verifiers = await NotificationRecipients.ActiveVerifiersAsync(db, cancellationToken);
        var drafts = new List<NotificationDraft>();
        foreach (var (period, lockAt) in due)
        {
            var blockers = await PeriodBlockersByDepartmentAsync(period, cancellationToken);
            var title = $"{PreCloseReminderTitle}{period.Code}";
            var head = $"Kỳ {period.Name} sẽ tự khóa lúc {lockAt:HH:mm dd/MM/yyyy}.";
            NotificationDraft Draft(Guid to, string body) => new(to, NotificationType.SystemAlert, title, AutomaticNotifications.ClampBody($"{head} {body}"),
                NotificationSeverity.Important, NotificationRelatedType.EvaluationPeriod, period.Id);

            // A DM approves their department with its teams, a BM every department of the branch: both see their subtree.
            foreach (var (id, departmentId) in deptManagers.Concat(branchManagers))
            {
                var scope = hierarchy.Subtree(departmentId).ToHashSet();
                drafts.Add(Draft(id, DescribeBlockers(blockers.Where(d => scope.Contains(d.Key.Id)))));
            }

            var all = blockers.SelectMany(d => d.Value).ToList();
            var disputes = all.Where(b => b.Code == "DISPUTED").Select(b => b.EmployeeId).Distinct().Count();
            var risks = all.Where(b => b.Code == "OPEN_RISK_EVENT").Select(b => b.EmployeeId).Distinct().Count();
            var qaBody = disputes + risks == 0
                ? "Không còn vướng mắc."
                : $"Còn {disputes} nhân viên có khiếu nại chưa xử lý xong, {risks} nhân viên còn vụ rủi ro đang mở.";
            drafts.AddRange(verifiers.Select(id => Draft(id, qaBody)));
        }

        if (drafts.Count > 0)
        {
            await notifier.TryPublishAsync(drafts, cancellationToken);
        }

        return due.Select(x => x.Period.Id).ToList();
    }

    private const string PreCloseReminderTitle = "Nhắc trước hạn khóa kỳ ";

    /// <summary>Blockers of each department holding employees in the period's evaluation (own employees only).</summary>
    private async Task<Dictionary<Department, List<EvaluationBlockerDto>>> PeriodBlockersByDepartmentAsync(
        EvaluationPeriod period, CancellationToken cancellationToken)
    {
        var departmentIds = await db.Employees.AsNoTracking().OwningDepartmentIds(period, db)
            .Distinct().ToListAsync(cancellationToken);
        var departments = await db.Departments.AsNoTracking()
            .Where(d => departmentIds.Contains(d.Id)).OrderBy(d => d.Name).ToListAsync(cancellationToken);
        // The reviewer only labels the board; the reminder is sent by the system.
        var system = new Employee { FullName = "Hệ thống" };
        var result = new Dictionary<Department, List<EvaluationBlockerDto>>();
        foreach (var department in departments)
        {
            result[department] = (await DepartmentReadinessAsync(system, department, period, forPublish: true, cancellationToken,
                includeSubDepartments: false)).Blockers;
        }

        return result;
    }

    private static string DescribeBlockers(IEnumerable<KeyValuePair<Department, List<EvaluationBlockerDto>>> departments)
    {
        var lines = departments
            .Where(d => d.Value.Count > 0)
            .Select(d => $"{d.Key.Name}: " + string.Join(", ", d.Value.GroupBy(b => b.Code)
                .Select(g => $"{g.Select(b => b.EmployeeId).Distinct().Count()} {BlockerLabel(g.Key)}")))
            .ToList();
        return lines.Count == 0 ? "Không còn vướng mắc." : "Việc còn vướng: " + string.Join("; ", lines) + ".";
    }

    private static string BlockerLabel(string code) => code switch
    {
        "NOT_EVALUATED" => "người chưa có đánh giá",
        "MISSING_DATA" => "người thiếu số liệu",
        "STALE" => "người có điểm cũ cần tính lại",
        "PENDING_TIER" => "người chưa có hạng hệ thống",
        "CALIBRATION_OUTDATED" => "người cần lưu lại hiệu chỉnh",
        "NOT_SUBMITTED" => "người chưa được gửi đề xuất",
        "NOT_APPROVED" => "người chờ giám đốc chi nhánh duyệt",
        "DISPUTED" => "khiếu nại đang mở",
        "OPEN_RISK_EVENT" => "người còn vụ rủi ro mở",
        _ => "việc khác chưa xong",
    };

    private async Task<List<(Guid Id, Guid DepartmentId)>> RecipientsWithDepartmentAsync(string roleCode, CancellationToken cancellationToken) =>
        (await db.UserRoles.AsNoTracking()
            .Where(ur => ur.Role.Code == roleCode && ur.Role.Status == RecordStatus.Active
                && !ur.Account.IsLocked && ur.Account.Employee.Status == EmployeeStatus.Active)
            .Select(ur => new { ur.Account.EmployeeId, ur.Account.Employee.DepartmentId })
            .Distinct()
            .ToListAsync(cancellationToken))
        .Select(r => (r.EmployeeId, r.DepartmentId))
        .ToList();
}
