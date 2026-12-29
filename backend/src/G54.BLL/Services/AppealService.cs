using System.Data;
using System.Linq.Expressions;
using G54.BLL.Common;
using G54.BLL.Common.Constants;
using G54.BLL.Common.Exceptions;
using G54.BLL.Common.Extensions;
using G54.BLL.Common.Models;
using G54.BLL.Common.Validation;
using G54.BLL.Dtos.Appeal;
using G54.BLL.Dtos.Evaluation;
using G54.DAL;
using G54.DAL.Entities;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace G54.BLL.Services;

public sealed partial class AppealService(
    AppDbContext db,
    IPermissionService permissions,
    IStorageService storage,
    ILogger<AppealService> logger,
    TimeProvider time,
    IOptions<SystemParametersOptions> parameters,
    INotifier? notifier = null,
    IPerformanceScoreCalculator? scoreCalculator = null) : IAppealService
{
    private const int MaxReasonLength = 2000;
    private int MinReasonLength => Math.Max(1, parameters.Value.MinReasonLength);
    private int MaxFileCount => Math.Max(1, parameters.Value.MaxEvidenceFiles);
    private static readonly int DepartmentScopeLevel = PermissionScopes.GetScopeLevel(PermissionScopes.Dept);
    private static readonly int BranchScopeLevel = PermissionScopes.GetScopeLevel(PermissionScopes.Branch);
    private static readonly int AllScopeLevel = PermissionScopes.GetScopeLevel(PermissionScopes.All);

    /// <summary>Appeals still awaiting action across both levels (DM / BM / QA); terminal ones are RETURNED, ACCEPTED, REJECTED, WITHDRAWN.</summary>
    private static readonly Expression<Func<Appeal, bool>> InProgress =
        a => a.Status == AppealStatus.Open
            || a.Status == AppealStatus.UnderReview
            || a.Status == AppealStatus.ForwardedToBm
            || a.Status == AppealStatus.ForwardedToQa;

    private static bool IsInProgressStatus(AppealStatus status) =>
        status is AppealStatus.Open or AppealStatus.UnderReview or AppealStatus.ForwardedToBm or AppealStatus.ForwardedToQa;

    private static readonly Action<ILogger, string, Guid, Guid, Exception?> LogAppealAction =
        LoggerMessage.Define<string, Guid, Guid>(
            LogLevel.Information,
            new EventId(1, "AppealAction"),
            "Appeal audit: Action={Action}, AppealId={AppealId}, ActorId={ActorId}");

    [System.Diagnostics.CodeAnalysis.SuppressMessage("Globalization", "CA1311:Specify a culture or use an invariant version", Justification = "Translated to PostgreSQL upper().")]
    [System.Diagnostics.CodeAnalysis.SuppressMessage("Globalization", "CA1304:Specify CultureInfo", Justification = "Npgsql translates parameterless ToUpper() to SQL upper().")]
    [System.Diagnostics.CodeAnalysis.SuppressMessage("Performance", "CA1862:Use the 'StringComparison' method overloads to perform case-insensitive string comparisons", Justification = "EF Core translates ToUpper().Contains() to SQL.")]
    public async Task<IReadOnlyList<EligibleAppealWorkDto>> GetEligibleWorksAsync(
        Guid evaluationId,
        Guid userId,
        string? search = null,
        CancellationToken cancellationToken = default)
    {
        var caller = await ResolveCallerAsync(userId, cancellationToken);
        var evaluation = await LoadOwnedEvaluationAsync(evaluationId, caller.Employee.Id, cancellationToken);
        var period = evaluation.EvaluationPeriod;
        var (periodStart, periodEndExclusive) = ResultSubmissionPeriodScope.Bounds(period.StartDate, period.EndDate);

        var query = db.Works.AsNoTracking()
            .Include(w => w.WorkType)
                .ThenInclude(wt => wt!.WorkTypeKpis)
                    .ThenInclude(wtk => wtk.KpiDefinition)
            .Include(w => w.AssigneeEmployee)
            .Where(w => w.AssigneeEmployeeId == caller.Employee.Id
                && (w.Status == WorkStatus.Submitted
                    || w.Status == WorkStatus.Verified
                    || w.Status == WorkStatus.Done
                    || w.Status == WorkStatus.Rejected)
                && ((w.AssignedAt >= periodStart && w.AssignedAt < periodEndExclusive)
                    || db.ResultSubmissions.Any(s => s.WorkId == w.Id && s.SubmittedAt >= periodStart && s.SubmittedAt < periodEndExclusive)));

        var trimmed = search?.Trim();
        if (!string.IsNullOrEmpty(trimmed))
        {
            var term = trimmed.ToUpperInvariant();
            query = query.Where(w =>
                w.Code.ToUpper().Contains(term)
                || w.Title.ToUpper().Contains(term)
                || (w.CustomerCif != null && w.CustomerCif.ToUpper().Contains(term))
                || (w.CustomerName != null && w.CustomerName.ToUpper().Contains(term)));
        }

        var works = await query
            .OrderByDescending(w => w.UpdatedAt)
            .ThenBy(w => w.Code)
            .Take(50)
            .ToListAsync(cancellationToken);

        if (works.Count == 0)
        {
            return [];
        }

        var workIds = works.Select(w => w.Id).ToList();
        var openAppealWorkIds = (await db.Appeals.AsNoTracking()
            .Where(InProgress)
            .Where(a => a.PerformanceEvaluationId == evaluationId && a.WorkId != null && workIds.Contains(a.WorkId.Value))
            .Select(a => a.WorkId!.Value)
            .ToListAsync(cancellationToken)).ToHashSet();

        var latestSubmissions = await db.ResultSubmissions.AsNoTracking()
            .Where(s => workIds.Contains(s.WorkId) && s.Status != SubmissionStatus.Draft)
            .OrderByDescending(s => s.SubmissionNo)
            .ToListAsync(cancellationToken);
        var submissionByWork = latestSubmissions
            .GroupBy(s => s.WorkId)
            .ToDictionary(g => g.Key, g => g.First());

        var txRows = await db.WorkTransactions.AsNoTracking()
            .Include(t => t.ImportedTransaction)
                .ThenInclude(i => i!.ImportBatch)
            .Include(t => t.ImportedTransaction)
                .ThenInclude(i => i!.Employee)
            .Where(t => workIds.Contains(t.WorkId))
            .OrderBy(t => t.TransactionCode)
            .ToListAsync(cancellationToken);
        var unlinkedCodes = txRows
            .Where(t => t.ImportedTransaction is null)
            .Select(t => t.TransactionCode.Trim().ToUpperInvariant())
            .Distinct()
            .ToList();
        var importedByCode = unlinkedCodes.Count == 0
            ? new Dictionary<string, ImportedTransaction>(StringComparer.OrdinalIgnoreCase)
            : (await db.ImportedTransactions.AsNoTracking()
                .Include(i => i.ImportBatch)
                .Include(i => i.Employee)
                .Where(i => unlinkedCodes.Contains(i.TransactionCode.ToUpper()))
                .ToListAsync(cancellationToken))
                .GroupBy(i => i.TransactionCode.Trim().ToUpperInvariant())
                .ToDictionary(g => g.Key, g => g.First(), StringComparer.OrdinalIgnoreCase);

        var txByWork = txRows.GroupBy(t => t.WorkId).ToDictionary(g => g.Key, g => (IReadOnlyList<WorkTransaction>)g.ToList());

        var result = new List<EligibleAppealWorkDto>(works.Count);
        foreach (var work in works)
        {
            var workTxs = txByWork.GetValueOrDefault(work.Id) ?? [];
            var (txDtos, discrepancies) = AnalyzeWorkDiscrepancies(work, workTxs, importedByCode);
            decimal? latestSubmissionValue = null;
            if (submissionByWork.TryGetValue(work.Id, out var latestSub))
            {
                var parsed = ResultSubmissionService.ParseStoredComment(latestSub.Comment).Metrics;
                if (parsed is { Count: > 0 })
                {
                    latestSubmissionValue = parsed.Sum(m => m.Value);
                }
            }

            result.Add(new EligibleAppealWorkDto(
                work.Id,
                work.Code,
                work.Title,
                work.Status.ToEnumString(),
                work.WorkType?.Name,
                work.WorkType?.ProductCode,
                work.CustomerName,
                work.CustomerCif,
                work.TargetValue,
                latestSubmissionValue,
                discrepancies.Count > 0,
                discrepancies,
                openAppealWorkIds.Contains(work.Id),
                txDtos,
                MapWorkKpis(work)));
        }

        return result
            .OrderByDescending(w => w.HasDiscrepancy)
            .ThenByDescending(w => w.Transactions.Count > 0)
            .ThenBy(w => w.WorkCode, StringComparer.Ordinal)
            .ToList();
    }

    public async Task<IReadOnlyList<AppealRiskEventDto>> GetEligibleRiskEventsAsync(
        Guid evaluationId,
        Guid userId,
        CancellationToken cancellationToken = default)
    {
        var caller = await ResolveCallerAsync(userId, cancellationToken);
        var evaluation = await LoadOwnedEvaluationAsync(evaluationId, caller.Employee.Id, cancellationToken);
        var period = evaluation.EvaluationPeriod;

        var risks = await db.RiskEvents.AsNoTracking()
            .Include(r => r.RecordedByNavigation)
            .Include(r => r.Work)
            .Include(r => r.Evidences)
            .Where(r => r.EmployeeId == caller.Employee.Id)
            .Counted()
            .OccurredIn(period)
            .OrderByDescending(r => r.OccurredAt)
            .ThenBy(r => r.Code)
            .ToListAsync(cancellationToken);

        if (risks.Count == 0)
        {
            return [];
        }

        var riskIds = risks.Select(r => r.Id).ToList();
        var openAppealRiskIds = (await db.Appeals.AsNoTracking()
            .Where(InProgress)
            .Where(a => a.PerformanceEvaluationId == evaluationId && a.RiskEventId != null && riskIds.Contains(a.RiskEventId.Value))
            .Select(a => a.RiskEventId!.Value)
            .ToListAsync(cancellationToken)).ToHashSet();

        return risks.Select(r => MapRiskEvent(r, openAppealRiskIds.Contains(r.Id))).ToList();
    }

    public async Task<AppealDetailDto> CreateEvaluationAppealAsync(
        Guid evaluationId,
        Guid userId,
        CreateEvaluationAppealRequestDto request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        var caller = await ResolveCallerAsync(userId, cancellationToken);
        var reason = ValidateReasonAndFiles(request.Reason, request.Files);
        var appealType = request.AppealType?.Trim().ToUpperInvariant();
        if (appealType is not (AppealTypes.Work or AppealTypes.RiskEvent))
        {
            throw new ValidationException($"Loại khiếu nại chỉ được là {AppealTypes.Work} hoặc {AppealTypes.RiskEvent}.");
        }

        var evaluation = await db.PerformanceEvaluations
            .Include(e => e.EvaluationPeriod)
            .FirstOrDefaultAsync(e => e.Id == evaluationId, cancellationToken)
            ?? throw new NotFoundException("Đánh giá hiệu suất", evaluationId);

        if (evaluation.EmployeeId != caller.Employee.Id)
        {
            throw new ForbiddenException("Chỉ nhân viên được đánh giá mới có quyền khiếu nại đánh giá này.");
        }

        if (evaluation.EvaluationPeriod.Status is PeriodStatus.Locked or PeriodStatus.Closed)
        {
            throw new ConflictException(
                ErrorCodes.GetDefaultMessage(ErrorCodes.PeriodLocked),
                ErrorCodes.PeriodLocked);
        }

        if (evaluation.Status is not (PerformanceEvaluationStatus.Draft or PerformanceEvaluationStatus.Calculated or PerformanceEvaluationStatus.Disputed))
        {
            throw new ConflictException(
                $"Chỉ có thể khiếu nại đánh giá chưa khóa (DRAFT / CALCULATED / DISPUTED). Trạng thái hiện tại: {evaluation.Status.ToEnumString()}.",
                ErrorCodes.AppealInvalidState);
        }

        var now = time.GetUtcNow();
        var businessNow = time.GetBusinessNow();
        var isEarlyAppeal = evaluation.Status == PerformanceEvaluationStatus.Draft && evaluation.NumbersPublishedAt is null;
        if (!isEarlyAppeal && AppealWindow.IsExpired(evaluation, parameters.Value.AppealWindowDays, businessNow))
        {
            throw new BusinessRuleException(
                ErrorCodes.AppealWindowExpired,
                statusCode: StatusCodes.Status422UnprocessableEntity);
        }

        Guid? workId = null;
        Guid? riskEventId = null;
        if (appealType == AppealTypes.Work)
        {
            if (request.WorkId is not { } wid || wid == Guid.Empty)
            {
                throw new ValidationException("Vui lòng chọn công việc cần khiếu nại.");
            }

            var work = await db.Works.AsNoTracking()
                .Include(w => w.WorkType)
                .Include(w => w.AssigneeEmployee)
                .FirstOrDefaultAsync(w => w.Id == wid, cancellationToken)
                ?? throw new NotFoundException("Công việc", wid);

            if (work.AssigneeEmployeeId != caller.Employee.Id)
            {
                throw new ForbiddenException("Bạn chỉ có thể khiếu nại công việc do chính mình thực hiện.");
            }

            var (_, discrepancies) = await LoadAndAnalyzeWorkAsync(work, cancellationToken);
            if (discrepancies.Count == 0)
            {
                throw new ConflictException(
                    "Công việc đã khớp hoàn toàn với dữ liệu Core Banking và mã CIF, không có chênh lệch để khiếu nại.",
                    ErrorCodes.AppealInvalidState);
            }

            if (await db.Appeals.Where(InProgress).AnyAsync(
                a => a.PerformanceEvaluationId == evaluationId && a.WorkId == wid, cancellationToken))
            {
                throw AlreadyOpen();
            }

            workId = wid;
        }
        else
        {
            if (request.RiskEventId is not { } rid || rid == Guid.Empty)
            {
                throw new ValidationException("Vui lòng chọn sự kiện rủi ro cần khiếu nại.");
            }

            var riskEvent = await db.RiskEvents.AsNoTracking()
                .FirstOrDefaultAsync(r => r.Id == rid, cancellationToken)
                ?? throw new NotFoundException("Sự kiện rủi ro", rid);

            if (riskEvent.EmployeeId != caller.Employee.Id)
            {
                throw new ForbiddenException("Bạn chỉ có thể khiếu nại sự kiện rủi ro của chính mình.");
            }

            if (!RiskEventRules.IsCounted(riskEvent))
            {
                throw new ConflictException(
                    "Sự kiện rủi ro này đã được gỡ hoặc không ở trạng thái cho phép khiếu nại.",
                    ErrorCodes.AppealInvalidState);
            }

            if (await db.Appeals.Where(InProgress).AnyAsync(
                a => a.PerformanceEvaluationId == evaluationId && a.RiskEventId == rid, cancellationToken))
            {
                throw AlreadyOpen();
            }

            riskEventId = rid;
        }

        IReadOnlyList<StoredFileMetadata> uploadedFiles = [];
        if (request.Files is { Count: > 0 })
        {
            uploadedFiles = await storage.UploadEvidenceFilesAsync(request.Files, cancellationToken);
        }

        var appeal = new Appeal
        {
            Id = Guid.NewGuid(),
            EmployeeId = caller.Employee.Id,
            PerformanceEvaluationId = evaluationId,
            AppealType = appealType,
            WorkId = workId,
            RiskEventId = riskEventId,
            Reason = reason,
            Status = AppealStatus.Open,
            FiledAt = now,
            UpdatedAt = now,
        };

        try
        {
            // M4 (point 5): the files are stored first; then the period row is held and the period and the evaluation are
            // read again, so an approval or the lock that landed meanwhile is not overwritten.
            await using var transaction = db.Database.IsRelational() && db.Database.CurrentTransaction is null
                ? await db.Database.BeginTransactionAsync(cancellationToken)
                : null;
            if (transaction is not null)
            {
                await db.Database.ExecuteSqlInterpolatedAsync(
                    $"SELECT 1 FROM evaluation_period WHERE id = {evaluation.EvaluationPeriodId} FOR UPDATE", cancellationToken);
                await db.Entry(evaluation.EvaluationPeriod).ReloadAsync(cancellationToken);
                await db.Entry(evaluation).ReloadAsync(cancellationToken);
            }

            if (evaluation.EvaluationPeriod.Status is PeriodStatus.Locked or PeriodStatus.Closed)
            {
                throw new ConflictException(ErrorCodes.GetDefaultMessage(ErrorCodes.PeriodLocked), ErrorCodes.PeriodLocked);
            }

            if (evaluation.Status is not (PerformanceEvaluationStatus.Draft or PerformanceEvaluationStatus.Calculated or PerformanceEvaluationStatus.Disputed))
            {
                throw new ConflictException(
                    $"Chỉ có thể khiếu nại đánh giá chưa khóa (DRAFT / CALCULATED / DISPUTED). Trạng thái hiện tại: {evaluation.Status.ToEnumString()}.",
                    ErrorCodes.AppealInvalidState);
            }

            // Checked again under the period row lock: a parallel filing of the same item may have committed meanwhile.
            if (await db.Appeals.Where(InProgress).AnyAsync(
                a => a.PerformanceEvaluationId == evaluationId
                    && (workId != null ? a.WorkId == workId : a.RiskEventId == riskEventId),
                cancellationToken))
            {
                throw AlreadyOpen();
            }

            db.Appeals.Add(appeal);
            if (evaluation.Status != PerformanceEvaluationStatus.Disputed)
            {
                evaluation.PreDisputeStatus = evaluation.Status;
                evaluation.Status = PerformanceEvaluationStatus.Disputed;
                evaluation.DisputedAt = now;
                evaluation.UpdatedAt = now;
            }

            AddEvidences(appeal.Id, uploadedFiles, isResponse: false, now);
            await db.SaveChangesAsync(cancellationToken);
            if (transaction is not null)
            {
                await transaction.CommitAsync(cancellationToken);
            }
        }
        catch
        {
            await storage.DeleteEvidenceFilesAsync(uploadedFiles, CancellationToken.None);
            throw;
        }

        LogAppealAction(logger, $"FILE_{appealType}", appeal.Id, caller.Employee.Id, null);
        if (notifier is not null)
        {
            var managerIds = await NotificationRecipients.ActiveDirectManagersOrDeptManagersAsync(db, caller.Employee, cancellationToken);
            var drafts = AutomaticNotifications.EvaluationAppealFiledToManagers(
                appeal, evaluation.EvaluationPeriod, caller.Employee, managerIds);
            if (drafts.Count > 0)
            {
                await notifier.TryPublishAsync(drafts, cancellationToken);
            }
        }

        return await ReloadDetailAsync(appeal.Id, caller, cancellationToken);
    }

    public async Task<AppealDetailDto> WithdrawAppealAsync(
        Guid appealId,
        Guid userId,
        CancellationToken cancellationToken = default)
    {
        var caller = await ResolveCallerAsync(userId, cancellationToken);

        await using var transaction = db.Database.IsRelational()
            ? await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, cancellationToken)
            : null;
        var appeal = await db.Appeals
            .Include(a => a.PerformanceEvaluation)
                .ThenInclude(pe => pe.EvaluationPeriod)
            .FirstOrDefaultAsync(a => a.Id == appealId, cancellationToken)
            ?? throw new NotFoundException("Khiếu nại", appealId);

        if (appeal.EmployeeId != caller.Employee.Id)
        {
            throw new ForbiddenException("Chỉ người đã gửi khiếu nại mới có quyền rút khiếu nại.");
        }

        if (appeal.Status != AppealStatus.Open)
        {
            throw new ConflictException(
                $"Chỉ có thể rút khiếu nại đang mở (OPEN). Trạng thái hiện tại: {appeal.Status.ToEnumString()}.",
                ErrorCodes.AppealInvalidState);
        }

        var now = time.GetUtcNow();
        appeal.Status = AppealStatus.Withdrawn;
        appeal.UpdatedAt = now;

        await ReleaseEvaluationDisputedPendingAsync(appeal.Id, appeal.PerformanceEvaluation, now, cancellationToken);

        try
        {
            await db.SaveChangesAsync(cancellationToken);
            if (transaction is not null)
            {
                await transaction.CommitAsync(cancellationToken);
            }
        }
        catch (Exception ex) when (PostgresConflict.IsSerializationFailure(ex))
        {
            throw InvalidDecisionState();
        }

        LogAppealAction(logger, "WITHDRAW", appeal.Id, caller.Employee.Id, null);
        return await ReloadDetailAsync(appeal.Id, caller, cancellationToken);
    }

    public async Task<AppealDetailDto> DmReviewAppealAsync(
        Guid appealId,
        Guid userId,
        DmReviewAppealRequestDto request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (!await db.Appeals.AsNoTracking().AnyAsync(a => a.Id == appealId, cancellationToken))
        {
            throw new NotFoundException("Khiếu nại", appealId);
        }

        var action = request.Action?.Trim().ToUpperInvariant();
        var note = request.Note?.Trim();
        if (action is not (DmAppealActions.Return or DmAppealActions.Forward))
        {
            throw new ValidationException($"Hành động của DM chỉ được là {DmAppealActions.Return} hoặc {DmAppealActions.Forward}.");
        }

        if (note?.Length > MaxReasonLength
            || (action == DmAppealActions.Return && (string.IsNullOrEmpty(note) || note.Length < MinReasonLength)))
        {
            throw new ValidationException(
                $"Ghi chú tối đa {MaxReasonLength} ký tự; trả về nhân viên bắt buộc có lý do tối thiểu {MinReasonLength} ký tự.");
        }

        var caller = await ResolveCallerAsync(userId, cancellationToken);
        var access = await ResolveAccessAsync(caller, cancellationToken);
        if (!access.CanDm)
        {
            throw new ForbiddenException("Bạn không có quyền kiểm tra khiếu nại ở cấp Trưởng phòng.");
        }

        await using var transaction = db.Database.IsRelational()
            ? await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, cancellationToken)
            : null;
        var appeal = await db.Appeals
            .Include(a => a.Employee)
            .Include(a => a.PerformanceEvaluation)
                .ThenInclude(pe => pe.EvaluationPeriod)
            .FirstOrDefaultAsync(a => a.Id == appealId, cancellationToken)
            ?? throw new NotFoundException("Khiếu nại", appealId);

        if (!access.SeesAll && !access.DecisionDepartmentIds.Contains(await OwnerDepartmentIdAsync(appeal, cancellationToken)))
        {
            throw new ForbiddenException("Bạn không có quyền xử lý khiếu nại ngoài phòng ban quản lý.");
        }

        if (appeal.EmployeeId == caller.Employee.Id)
        {
            throw new BusinessRuleException(ErrorCodes.MakerCannotBeChecker, statusCode: StatusCodes.Status422UnprocessableEntity);
        }

        // After the lock an open appeal can still be decided, as an exception that changes no locked data (P5A-06).
        if (appeal.Status != AppealStatus.Open)
        {
            throw InvalidDecisionState();
        }

        var now = time.GetUtcNow();
        string notificationCode;
        if (action == DmAppealActions.Return)
        {
            appeal.Status = AppealStatus.Returned;
            appeal.DmNote = note;
            appeal.Note = note;
            appeal.ResolvedBy = caller.Employee.Id;
            appeal.DecidedAt = time.GetBusinessNow().ToUniversalTime();
            appeal.UpdatedAt = now;
            await ReleaseEvaluationDisputedPendingAsync(appeal.Id, appeal.PerformanceEvaluation, now, cancellationToken);
            notificationCode = "RETURN";
        }
        else
        {
            appeal.Status = appeal.AppealType == AppealTargetTypes.Work
                ? AppealStatus.ForwardedToBm
                : AppealStatus.ForwardedToQa;
            appeal.ForwardedBy = caller.Employee.Id;
            appeal.ForwardedAt = now;
            appeal.DmNote = string.IsNullOrEmpty(note) ? null : note;
            appeal.UpdatedAt = now;
            notificationCode = appeal.AppealType == AppealTargetTypes.Work ? "FORWARD_BM" : "FORWARD_QA";
        }

        try
        {
            await db.SaveChangesAsync(cancellationToken);
            if (transaction is not null)
            {
                await transaction.CommitAsync(cancellationToken);
            }
        }
        catch (Exception ex) when (PostgresConflict.IsSerializationFailure(ex))
        {
            throw InvalidDecisionState();
        }

        LogAppealAction(logger, $"DM_{action}", appeal.Id, caller.Employee.Id, null);
        if (notifier is not null)
        {
            var drafts = new List<NotificationDraft>
            {
                AutomaticNotifications.EvaluationAppealDecided(appeal, appeal.PerformanceEvaluation.EvaluationPeriod, caller.Employee, notificationCode, note),
            };
            if (action != DmAppealActions.Return)
            {
                var toBm = appeal.AppealType == AppealTargetTypes.Work;
                var queueRecipients = toBm
                    ? await NotificationRecipients.ActiveBranchManagersInBranchAsync(db, appeal.Employee.DepartmentId, cancellationToken)
                    : await NotificationRecipients.ActiveVerifiersAsync(db, cancellationToken);
                drafts.AddRange(AutomaticNotifications.AppealForwarded(
                    appeal,
                    appeal.PerformanceEvaluation.EvaluationPeriod,
                    caller.Employee,
                    appeal.Employee,
                    queueRecipients,
                    toBranchManager: toBm,
                    note));
            }

            await notifier.TryPublishAsync(drafts, cancellationToken);
        }

        return await ReloadDetailAsync(appeal.Id, caller, cancellationToken);
    }

    public async Task<AppealDetailDto> QaDecideAppealAsync(
        Guid appealId,
        Guid userId,
        QaDecideAppealRequestDto request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (!await db.Appeals.AsNoTracking().AnyAsync(a => a.Id == appealId, cancellationToken))
        {
            throw new NotFoundException("Khiếu nại", appealId);
        }

        var decision = request.Decision?.Trim().ToUpperInvariant();
        var note = request.Note?.Trim();
        if (decision is not (QaAppealDecisions.Accept or QaAppealDecisions.Reject))
        {
            throw new ValidationException($"Quyết định của QA chỉ được là {QaAppealDecisions.Accept} hoặc {QaAppealDecisions.Reject}.");
        }

        if (note?.Length > MaxReasonLength
            || (decision == QaAppealDecisions.Reject && (string.IsNullOrEmpty(note) || note.Length < MinReasonLength)))
        {
            throw new ValidationException(
                $"Ghi chú tối đa {MaxReasonLength} ký tự; từ chối bắt buộc có lý do tối thiểu {MinReasonLength} ký tự.");
        }

        if (request.Files is not null && request.Files.Count > MaxFileCount)
        {
            throw new ValidationException($"Số lượng tệp đính kèm tối đa là {MaxFileCount} tệp.");
        }

        var caller = await ResolveCallerAsync(userId, cancellationToken);
        var access = await ResolveAccessAsync(caller, cancellationToken);
        if (!access.CanQa)
        {
            throw new ForbiddenException("Bạn không có quyền xử lý khiếu nại sự kiện rủi ro ở cấp QA.");
        }

        IReadOnlyList<StoredFileMetadata> uploadedFiles = [];
        if (request.Files is { Count: > 0 })
        {
            uploadedFiles = await storage.UploadEvidenceFilesAsync(request.Files, cancellationToken);
        }

        try
        {
            await using var transaction = db.Database.IsRelational()
                ? await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, cancellationToken)
                : null;
            var appeal = await db.Appeals
                .Include(a => a.Employee)
                .Include(a => a.RiskEvent)
                .Include(a => a.PerformanceEvaluation)
                    .ThenInclude(pe => pe.EvaluationPeriod)
                .FirstOrDefaultAsync(a => a.Id == appealId, cancellationToken)
                ?? throw new NotFoundException("Khiếu nại", appealId);

            if (appeal.EmployeeId == caller.Employee.Id)
            {
                throw new BusinessRuleException(ErrorCodes.MakerCannotBeChecker, statusCode: StatusCodes.Status422UnprocessableEntity);
            }

            if (appeal.AppealType != AppealTargetTypes.RiskEvent
                || appeal.RiskEvent is null
                || appeal.Status != AppealStatus.ForwardedToQa)
            {
                throw InvalidDecisionState();
            }

            var now = time.GetUtcNow();
            if (decision == QaAppealDecisions.Accept)
            {
                var riskEvent = appeal.RiskEvent;
                // A locked period keeps its risk events and score: the acceptance is recorded as an exception only.
                var periodLocked = IsLocked(appeal.PerformanceEvaluation.EvaluationPeriod);
                if (!periodLocked && riskEvent.ReversedAt is null && riskEvent.Status != RiskEventStatus.Dismissed)
                {
                    riskEvent.Status = RiskEventStatus.Dismissed;
                    riskEvent.ReversedAt = now;
                    riskEvent.ReversedBy = caller.Employee.Id;
                    riskEvent.ReversalReason = string.IsNullOrEmpty(note)
                        ? "Chấp nhận khiếu nại sự kiện rủi ro."
                        : note;
                    riskEvent.UpdatedAt = now;
                }

                var riskContributions = await db.PerformanceContributions
                    .Where(c => c.RiskEventId == riskEvent.Id)
                    .ToListAsync(cancellationToken);
                if (!periodLocked && riskContributions.Count > 0)
                {
                    db.PerformanceContributions.RemoveRange(riskContributions);
                }

                appeal.Status = AppealStatus.Accepted;
            }
            else
            {
                appeal.Status = AppealStatus.Rejected;
            }

            appeal.Note = string.IsNullOrEmpty(note) ? null : note;
            appeal.ResolvedBy = caller.Employee.Id;
            appeal.DecidedAt = time.GetBusinessNow().ToUniversalTime();
            appeal.UpdatedAt = now;

            AddEvidences(appeal.Id, uploadedFiles, isResponse: true, now);
            await ReleaseEvaluationDisputedPendingAsync(appeal.Id, appeal.PerformanceEvaluation, now, cancellationToken);
            await db.SaveChangesAsync(cancellationToken);

            if (decision == QaAppealDecisions.Accept)
            {
                await RecalculateEvaluationAsync(appeal.PerformanceEvaluation, now, cancellationToken);
                await db.SaveChangesAsync(cancellationToken);
            }

            if (transaction is not null)
            {
                await transaction.CommitAsync(cancellationToken);
            }

            LogAppealAction(logger, $"QA_{decision}", appeal.Id, caller.Employee.Id, null);
            if (notifier is not null)
            {
                await notifier.TryPublishAsync(
                    [AutomaticNotifications.EvaluationAppealDecided(appeal, appeal.PerformanceEvaluation.EvaluationPeriod, caller.Employee, decision, note)],
                    cancellationToken);
            }

            return await ReloadDetailAsync(appeal.Id, caller, cancellationToken);
        }
        catch (Exception ex) when (PostgresConflict.IsSerializationFailure(ex))
        {
            await storage.DeleteEvidenceFilesAsync(uploadedFiles, CancellationToken.None);
            throw InvalidDecisionState();
        }
        catch
        {
            await storage.DeleteEvidenceFilesAsync(uploadedFiles, CancellationToken.None);
            throw;
        }
    }

    public async Task<AppealDetailDto> BmRejectAppealAsync(
        Guid appealId,
        Guid userId,
        BmRejectAppealRequestDto request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (!await db.Appeals.AsNoTracking().AnyAsync(a => a.Id == appealId, cancellationToken))
        {
            throw new NotFoundException("Khiếu nại", appealId);
        }

        var note = request.Note?.Trim();
        if (string.IsNullOrEmpty(note) || note.Length < MinReasonLength || note.Length > MaxReasonLength)
        {
            throw new ValidationException($"Từ chối khiếu nại bắt buộc có lý do từ {MinReasonLength} đến {MaxReasonLength} ký tự.");
        }

        if (request.Files is not null && request.Files.Count > MaxFileCount)
        {
            throw new ValidationException($"Số lượng tệp đính kèm tối đa là {MaxFileCount} tệp.");
        }

        var caller = await ResolveCallerAsync(userId, cancellationToken);
        var access = await ResolveAccessAsync(caller, cancellationToken);
        if (!access.CanBm)
        {
            throw new ForbiddenException("Bạn không có quyền từ chối khiếu nại công việc ở cấp Giám đốc chi nhánh.");
        }

        IReadOnlyList<StoredFileMetadata> uploadedFiles = [];
        if (request.Files is { Count: > 0 })
        {
            uploadedFiles = await storage.UploadEvidenceFilesAsync(request.Files, cancellationToken);
        }

        try
        {
            await using var transaction = db.Database.IsRelational()
                ? await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, cancellationToken)
                : null;
            var appeal = await db.Appeals
                .Include(a => a.Employee)
                .Include(a => a.PerformanceEvaluation)
                    .ThenInclude(pe => pe.EvaluationPeriod)
                .FirstOrDefaultAsync(a => a.Id == appealId, cancellationToken)
                ?? throw new NotFoundException("Khiếu nại", appealId);

            if (!access.SeesAll && !access.DecisionDepartmentIds.Contains(await OwnerDepartmentIdAsync(appeal, cancellationToken)))
            {
                throw new ForbiddenException("Bạn không có quyền xử lý khiếu nại ngoài chi nhánh quản lý.");
            }

            if (appeal.EmployeeId == caller.Employee.Id)
            {
                throw new BusinessRuleException(ErrorCodes.MakerCannotBeChecker, statusCode: StatusCodes.Status422UnprocessableEntity);
            }

            if (appeal.AppealType != AppealTargetTypes.Work
                || appeal.Status != AppealStatus.ForwardedToBm)
            {
                throw InvalidDecisionState();
            }

            var now = time.GetUtcNow();
            appeal.Status = AppealStatus.Rejected;
            appeal.Note = note;
            appeal.ResolvedBy = caller.Employee.Id;
            appeal.DecidedAt = time.GetBusinessNow().ToUniversalTime();
            appeal.UpdatedAt = now;

            AddEvidences(appeal.Id, uploadedFiles, isResponse: true, now);
            await ReleaseEvaluationDisputedPendingAsync(appeal.Id, appeal.PerformanceEvaluation, now, cancellationToken);
            await db.SaveChangesAsync(cancellationToken);

            if (transaction is not null)
            {
                await transaction.CommitAsync(cancellationToken);
            }

            LogAppealAction(logger, "BM_REJECT", appeal.Id, caller.Employee.Id, null);
            if (notifier is not null)
            {
                await notifier.TryPublishAsync(
                    [AutomaticNotifications.EvaluationAppealDecided(appeal, appeal.PerformanceEvaluation.EvaluationPeriod, caller.Employee, "REJECT", note)],
                    cancellationToken);
            }

            return await ReloadDetailAsync(appeal.Id, caller, cancellationToken);
        }
        catch (Exception ex) when (PostgresConflict.IsSerializationFailure(ex))
        {
            await storage.DeleteEvidenceFilesAsync(uploadedFiles, CancellationToken.None);
            throw InvalidDecisionState();
        }
        catch
        {
            await storage.DeleteEvidenceFilesAsync(uploadedFiles, CancellationToken.None);
            throw;
        }
    }

    public async Task<HeadOfficeSyncResultDto> SubmitWorkAppealsToHeadOfficeAsync(
        Guid userId,
        SubmitWorkAppealsToHeadOfficeRequestDto request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        var note = request.Note?.Trim();
        if (note?.Length > MaxReasonLength)
        {
            throw new ValidationException($"Ghi chú tối đa {MaxReasonLength} ký tự.");
        }

        var caller = await ResolveCallerAsync(userId, cancellationToken);
        var access = await ResolveAccessAsync(caller, cancellationToken);
        if (!access.CanBm)
        {
            throw new ForbiddenException("Bạn không có quyền gửi khiếu nại công việc lên Hội sở.");
        }

        var query = db.Appeals
            .Include(a => a.Employee)
            .Include(a => a.PerformanceEvaluation)
                .ThenInclude(pe => pe.EvaluationPeriod)
            .Include(a => a.Work!)
                .ThenInclude(w => w.WorkType!)
                    .ThenInclude(wt => wt.WorkTypeKpis)
                        .ThenInclude(k => k.KpiDefinition)
            .Where(a => a.AppealType == AppealTargetTypes.Work
                && a.Status == AppealStatus.ForwardedToBm
                && a.WorkId != null
                && a.EmployeeId != caller.Employee.Id);

        if (!access.SeesAll)
        {
            var deptIds = access.DecisionDepartmentIds;
            query = query.Where(a => deptIds.Contains(a.PerformanceEvaluation.DepartmentId
                ?? db.EmployeeDepartmentHistories
                    .Where(h => h.EmployeeId == a.EmployeeId && h.EffectiveFrom <= a.PerformanceEvaluation.EvaluationPeriod.EndDate
                        && (h.EffectiveTo == null || h.EffectiveTo > a.PerformanceEvaluation.EvaluationPeriod.EndDate))
                    .Select(h => (Guid?)h.DepartmentId)
                    .FirstOrDefault()
                ?? a.Employee.DepartmentId));
        }

        if (request.PeriodId is { } periodId)
        {
            query = query.Where(a => a.PerformanceEvaluation.EvaluationPeriodId == periodId);
        }

        if (request.AppealIds is { Count: > 0 })
        {
            var ids = request.AppealIds.Distinct().ToList();
            query = query.Where(a => ids.Contains(a.Id));
        }

        var appeals = await query
            .OrderBy(a => a.FiledAt)
            .ToListAsync(cancellationToken);

        if (appeals.Count == 0)
        {
            throw new ConflictException(
                "Không có khiếu nại công việc nào ở trạng thái chờ Giám đốc chi nhánh gửi lên Hội sở.",
                ErrorCodes.AppealInvalidState);
        }

        var now = time.GetUtcNow();
        var updatedWorkCodes = new List<string>();
        var affectedEvaluations = new Dictionary<Guid, PerformanceEvaluation>();
        var processedAppealIds = new List<Guid>(appeals.Count);

        await using var transaction = db.Database.IsRelational()
            ? await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, cancellationToken)
            : null;

        ImportBatch? syntheticBatch = null;
        foreach (var appeal in appeals)
        {
            var work = appeal.Work!;
            var period = appeal.PerformanceEvaluation.EvaluationPeriod;
            // After the lock the acceptance is an exception only: nothing is synced into the locked period (contract section 6).
            var periodLocked = IsLocked(period);
            if (!periodLocked)
            {
                syntheticBatch ??= CreateHeadOfficeSyncBatch(caller.Employee.Id, appeals.Count, now);
                await SyncWorkToCoreBankingAsync(work, period, syntheticBatch, now, cancellationToken);

                if (work.Status is not (WorkStatus.Verified or WorkStatus.Done))
                {
                    work.Status = WorkStatus.Verified;
                    work.UpdatedAt = now;
                }
            }

            appeal.Status = AppealStatus.Accepted;
            appeal.ResolvedBy = caller.Employee.Id;
            appeal.DecidedAt = time.GetBusinessNow().ToUniversalTime();
            appeal.SubmittedToHoAt = periodLocked ? null : now;
            appeal.Note = string.IsNullOrEmpty(note)
                ? periodLocked
                    ? "Chấp nhận sau khi kỳ đã khóa: ghi nhận ngoại lệ, không đồng bộ vào kỳ đã khóa."
                    : "Đã gửi lên Hội sở và đồng bộ kết quả trên Core Banking."
                : note;
            appeal.UpdatedAt = now;

            await ReleaseEvaluationDisputedPendingAsync(appeal.Id, appeal.PerformanceEvaluation, now, cancellationToken);
            if (periodLocked)
            {
                processedAppealIds.Add(appeal.Id);
                continue;
            }

            updatedWorkCodes.Add(work.Code);
            affectedEvaluations[appeal.PerformanceEvaluationId] = appeal.PerformanceEvaluation;
            processedAppealIds.Add(appeal.Id);
        }

        await db.SaveChangesAsync(cancellationToken);

        var recalculatedIds = new List<Guid>();
        foreach (var eval in affectedEvaluations.Values)
        {
            await RecalculateEvaluationAsync(eval, now, cancellationToken);
            recalculatedIds.Add(eval.Id);
        }

        await db.SaveChangesAsync(cancellationToken);
        if (transaction is not null)
        {
            await transaction.CommitAsync(cancellationToken);
        }

        foreach (var appeal in appeals)
        {
            LogAppealAction(logger, "BM_SUBMIT_HO", appeal.Id, caller.Employee.Id, null);
        }

        if (notifier is not null)
        {
            var drafts = appeals
                .Select(a => AutomaticNotifications.EvaluationAppealDecided(
                    a,
                    a.PerformanceEvaluation.EvaluationPeriod,
                    caller.Employee,
                    "HEAD_OFFICE_SYNCED",
                    a.Note))
                .ToList();
            await notifier.TryPublishAsync(drafts, cancellationToken);
        }

        var reloaded = new List<AppealDetailDto>(processedAppealIds.Count);
        foreach (var id in processedAppealIds)
        {
            reloaded.Add(await ReloadDetailAsync(id, caller, cancellationToken));
        }

        return new HeadOfficeSyncResultDto(
            appeals.Count,
            updatedWorkCodes.Distinct(StringComparer.OrdinalIgnoreCase).ToList(),
            recalculatedIds,
            reloaded);
    }

    public async Task<PagedResult<AppealListItemDto>> GetAppealsAsync(
        Guid userId,
        AppealFilterDto filter,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(filter);

        var caller = await ResolveCallerAsync(userId, cancellationToken);
        var statuses = (filter.Status ?? string.Empty)
            .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(value => EnumApiFormat.ParseEnum<AppealStatus>(value, "status")!.Value)
            .Distinct()
            .ToList();

        var appealType = filter.AppealType?.Trim().ToUpperInvariant();
        if (!string.IsNullOrEmpty(appealType) && appealType is not (AppealTypes.Work or AppealTypes.RiskEvent))
        {
            throw new ValidationException($"appealType chỉ được là {AppealTypes.Work} hoặc {AppealTypes.RiskEvent}.");
        }

        var scope = filter.Scope?.Trim().ToUpperInvariant();
        if (!string.IsNullOrEmpty(scope) && scope is not (AppealScopes.Mine or AppealScopes.Team))
        {
            throw new ValidationException($"scope chỉ được là {AppealScopes.Mine} hoặc {AppealScopes.Team}.");
        }

        var page = Math.Max(filter.Page, 1);
        var pageSize = Math.Clamp(filter.PageSize, 1, 100);

        var access = await ResolveAccessAsync(caller, cancellationToken);
        var ownId = caller.Employee.Id;

        var query = db.Appeals.AsNoTracking();
        if (statuses.Count > 0)
        {
            query = query.Where(a => statuses.Contains(a.Status));
        }

        if (!string.IsNullOrEmpty(appealType))
        {
            query = query.Where(a => a.AppealType == appealType);
        }

        if (filter.JobPositionId is { } jobPositionId)
        {
            query = query.Where(a => a.Employee.JobPositionId == jobPositionId);
        }

        if (filter.PeriodId is { } periodId)
        {
            if (!await db.EvaluationPeriods.AsNoTracking().AnyAsync(p => p.Id == periodId, cancellationToken))
            {
                throw new NotFoundException("Kỳ đánh giá", periodId);
            }

            query = query.Where(a => a.PerformanceEvaluation.EvaluationPeriodId == periodId);
        }

        if (scope == AppealScopes.Mine)
        {
            query = query.Where(a => a.EmployeeId == ownId);
        }
        else if (scope == AppealScopes.Team)
        {
            query = query.Where(a => a.EmployeeId != ownId);
        }

        if (!access.SeesAll)
        {
            var deptIds = access.DecisionDepartmentIds;
            var canBm = access.CanBm;
            var canQa = access.CanQa;
            query = query.Where(a =>
                a.EmployeeId == ownId
                || (deptIds.Contains(a.PerformanceEvaluation.DepartmentId
                ?? db.EmployeeDepartmentHistories
                    .Where(h => h.EmployeeId == a.EmployeeId && h.EffectiveFrom <= a.PerformanceEvaluation.EvaluationPeriod.EndDate
                        && (h.EffectiveTo == null || h.EffectiveTo > a.PerformanceEvaluation.EvaluationPeriod.EndDate))
                    .Select(h => (Guid?)h.DepartmentId)
                    .FirstOrDefault()
                ?? a.Employee.DepartmentId)
                    && (!canBm || (a.AppealType == AppealTargetTypes.Work
                        && (a.Status == AppealStatus.ForwardedToBm || a.Status == AppealStatus.Accepted || a.Status == AppealStatus.Rejected || a.SubmittedToHoAt != null))))
                || (canQa && a.AppealType == AppealTargetTypes.RiskEvent
                    && (a.Status == AppealStatus.ForwardedToQa || a.Status == AppealStatus.Accepted || a.Status == AppealStatus.Rejected)));
        }

        var totalCount = await query.CountAsync(cancellationToken);
        var rows = await query
            .OrderByDescending(a => a.FiledAt)
            .ThenBy(a => a.Id)
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .Select(a => new AppealListItemDto(
                a.Id,
                a.PerformanceEvaluationId,
                a.PerformanceEvaluation.EvaluationPeriodId,
                a.PerformanceEvaluation.EvaluationPeriod.Name,
                a.AppealType,
                a.WorkId,
                a.Work != null ? a.Work.Code : null,
                a.Work != null ? a.Work.Title : null,
                a.RiskEventId,
                a.RiskEvent != null ? a.RiskEvent.Code : null,
                a.RiskEvent != null ? a.RiskEvent.EventType : null,
                a.RiskEvent != null ? a.RiskEvent.Severity.ToEnumString() : null,
                a.EmployeeId,
                a.Employee.EmployeeCode,
                a.Employee.FullName,
                a.Status.ToEnumString(),
                a.FiledAt,
                a.ForwardedAt,
                a.DecidedAt,
                a.SubmittedToHoAt,
                a.UpdatedAt,
                a.Employee.JobPosition.Title,
                a.ForwardedByNavigation != null ? a.ForwardedByNavigation.FullName : null,
                a.DmNote,
                a.ResolvedByNavigation != null ? a.ResolvedByNavigation.FullName : null,
                a.Note,
                false))
            .ToListAsync(cancellationToken);
        var periodIds = rows.Where(r => r.DecidedAt.HasValue).Select(r => r.EvaluationPeriodId).Distinct().ToList();
        var lockedAt = (await db.EvaluationPeriods.AsNoTracking()
                .Where(p => periodIds.Contains(p.Id))
                .Select(p => new { p.Id, p.RankingPolicySnapshotJson })
                .ToListAsync(cancellationToken))
            .ToDictionary(p => p.Id, p => LockedAt(p.RankingPolicySnapshotJson));
        rows = rows
            .Select(r => IsPostLockException(r.DecidedAt, lockedAt.GetValueOrDefault(r.EvaluationPeriodId)) ? r with { IsPostLockException = true } : r)
            .ToList();

        return new PagedResult<AppealListItemDto>(rows, totalCount, page, pageSize);
    }

    public async Task<AppealDetailDto> GetAppealByIdAsync(
        Guid appealId,
        Guid userId,
        CancellationToken cancellationToken = default)
    {
        var caller = await ResolveCallerAsync(userId, cancellationToken);
        var appeal = await LoadAppealAsync(appealId, cancellationToken)
            ?? throw new NotFoundException("Khiếu nại", appealId);

        var access = await ResolveAccessAsync(caller, cancellationToken);
        if (!CanSeeAppeal(caller.Employee.Id, appeal, await OwnerDepartmentIdAsync(appeal, cancellationToken), access))
        {
            throw new ForbiddenException("Bạn không có quyền xem khiếu nại này.");
        }

        return await BuildDetailDtoAsync(appeal, caller.Employee.Id, access, cancellationToken);
    }

    private async Task<PerformanceEvaluation> LoadOwnedEvaluationAsync(
        Guid evaluationId,
        Guid employeeId,
        CancellationToken cancellationToken)
    {
        var evaluation = await db.PerformanceEvaluations.AsNoTracking()
            .Include(e => e.EvaluationPeriod)
            .FirstOrDefaultAsync(e => e.Id == evaluationId, cancellationToken)
            ?? throw new NotFoundException("Đánh giá hiệu suất", evaluationId);

        if (evaluation.EmployeeId != employeeId)
        {
            throw new ForbiddenException("Bạn chỉ có thể xem dữ liệu đánh giá của chính mình.");
        }

        return evaluation;
    }

    private string ValidateReasonAndFiles(string? rawReason, List<IFormFile>? files)
    {
        var reason = rawReason?.Trim();
        if (string.IsNullOrEmpty(reason))
        {
            throw new ValidationException("Lý do khiếu nại là bắt buộc.");
        }

        if (reason.Length > MaxReasonLength)
        {
            throw new ValidationException($"Lý do khiếu nại tối đa {MaxReasonLength} ký tự.");
        }

        if (files is not null && files.Count > MaxFileCount)
        {
            throw new ValidationException($"Số lượng tệp đính kèm tối đa là {MaxFileCount} tệp.");
        }

        return reason;
    }

    private void AddEvidences(Guid appealId, IReadOnlyList<StoredFileMetadata> files, bool isResponse, DateTimeOffset now)
    {
        foreach (var file in files)
        {
            db.Evidences.Add(new Evidence
            {
                Id = Guid.NewGuid(),
                AppealId = appealId,
                FileName = file.FileName,
                FilePath = file.FilePath,
                MimeType = file.MimeType,
                FileSize = file.FileSize,
                IsResponseEvidence = isResponse,
                UploadedAt = now,
                UpdatedAt = now,
            });
        }
    }

    private ImportBatch CreateHeadOfficeSyncBatch(Guid actorId, int count, DateTimeOffset now)
    {
        var batch = new ImportBatch
        {
            Id = Guid.NewGuid(),
            FileName = $"ho-appeal-sync-{now:yyyyMMddHHmmss}.xlsx",
            TotalRows = count,
            ImportedRows = count,
            DuplicateRows = 0,
            ErrorRows = 0,
            ImportedBy = actorId,
            ImportedAt = now,
        };
        db.ImportBatches.Add(batch);
        return batch;
    }

    [System.Diagnostics.CodeAnalysis.SuppressMessage("Globalization", "CA1311:Specify a culture or use an invariant version", Justification = "Translated to PostgreSQL upper().")]
    [System.Diagnostics.CodeAnalysis.SuppressMessage("Globalization", "CA1304:Specify CultureInfo", Justification = "Npgsql translates parameterless ToUpper() to SQL upper().")]
    [System.Diagnostics.CodeAnalysis.SuppressMessage("Performance", "CA1862:Use the 'StringComparison' method overloads to perform case-insensitive string comparisons", Justification = "EF Core translates ToUpper() to SQL.")]
    private async Task SyncWorkToCoreBankingAsync(
        Work work,
        EvaluationPeriod period,
        ImportBatch batch,
        DateTimeOffset now,
        CancellationToken cancellationToken)
    {
        var workTxs = await db.WorkTransactions
            .Include(t => t.ImportedTransaction)
            .Where(t => t.WorkId == work.Id)
            .OrderBy(t => t.CreatedAt)
            .ToListAsync(cancellationToken);

        var latestSub = await db.ResultSubmissions.AsNoTracking()
            .Where(s => s.WorkId == work.Id && s.Status != SubmissionStatus.Draft)
            .OrderByDescending(s => s.SubmissionNo)
            .FirstOrDefaultAsync(cancellationToken);
        decimal? submissionMetric = null;
        if (latestSub is not null)
        {
            var parsed = ResultSubmissionService.ParseStoredComment(latestSub.Comment).Metrics;
            if (parsed is { Count: > 0 })
            {
                submissionMetric = parsed.Sum(m => m.Value);
            }
        }

        var expectedProduct = work.WorkType?.ProductCode;
        var expectedAmount = work.TargetValue is > 0 ? work.TargetValue.Value
            : submissionMetric is > 0 ? submissionMetric.Value
            : 1m;
        var txDate = period.EndDate;

        if (workTxs.Count == 0)
        {
            var txCode = $"HO-{work.Code}-{Guid.NewGuid():N}"[..Math.Min(40, $"HO-{work.Code}-".Length + 8)].ToUpperInvariant();
            var imported = new ImportedTransaction
            {
                Id = Guid.NewGuid(),
                ImportBatchId = batch.Id,
                TransactionCode = txCode,
                CustomerCode = work.CustomerCif,
                EmployeeId = work.AssigneeEmployeeId,
                ProductCode = expectedProduct ?? "GENERAL",
                TransactionDate = txDate,
                Amount = expectedAmount,
            };
            db.ImportedTransactions.Add(imported);

            var wt = new WorkTransaction
            {
                Id = Guid.NewGuid(),
                WorkId = work.Id,
                TransactionCode = txCode,
                Status = WorkTransactionStatus.Matched,
                Reason = null,
                ImportedTransactionId = imported.Id,
                CreatedAt = now,
                UpdatedAt = now,
            };
            db.WorkTransactions.Add(wt);
            await TryRecordImportedKpiAsync(wt, work, imported, now, cancellationToken);
            return;
        }

        foreach (var wt in workTxs)
        {
            var imported = wt.ImportedTransaction;
            if (imported is null)
            {
                var normalized = wt.TransactionCode.Trim().ToUpperInvariant();
                imported = await db.ImportedTransactions
                    .FirstOrDefaultAsync(i => i.TransactionCode.ToUpper() == normalized, cancellationToken);
            }

            if (imported is null)
            {
                imported = new ImportedTransaction
                {
                    Id = Guid.NewGuid(),
                    ImportBatchId = batch.Id,
                    TransactionCode = wt.TransactionCode.Trim().ToUpperInvariant(),
                    CustomerCode = work.CustomerCif,
                    EmployeeId = work.AssigneeEmployeeId,
                    ProductCode = expectedProduct ?? "GENERAL",
                    TransactionDate = txDate,
                    Amount = expectedAmount,
                };
                db.ImportedTransactions.Add(imported);
            }
            else
            {
                imported.EmployeeId = work.AssigneeEmployeeId;
                if (!string.IsNullOrWhiteSpace(work.CustomerCif))
                {
                    imported.CustomerCode = work.CustomerCif.Trim();
                }

                if (!string.IsNullOrWhiteSpace(expectedProduct))
                {
                    imported.ProductCode = expectedProduct;
                }

                if (imported.Amount <= 0)
                {
                    imported.Amount = expectedAmount;
                }
            }

            var wasMatched = wt.Status == WorkTransactionStatus.Matched;
            wt.ImportedTransactionId = imported.Id;
            wt.Status = WorkTransactionStatus.Matched;
            wt.Reason = null;
            wt.UpdatedAt = now;

            if (!wasMatched)
            {
                await TryRecordImportedKpiAsync(wt, work, imported, now, cancellationToken);
            }
        }
    }

    private async Task TryRecordImportedKpiAsync(
        WorkTransaction wt,
        Work work,
        ImportedTransaction imported,
        DateTimeOffset now,
        CancellationToken cancellationToken)
    {
        if (work.WorkType is null)
        {
            return;
        }

        try
        {
            await VerifiedResultRecorder.RecordImportedAsync(db, wt, work, imported, null, null, now, time, cancellationToken);
        }
        catch (AppException ex) when (ex.ErrorCode is ErrorCodes.KpiAlreadyContributed or ErrorCodes.KpiTargetNotAssigned or ErrorCodes.MetricTypeMismatch)
        {
            // Keep Core Banking sync idempotent when KPI was already credited or work has no active target.
        }
    }

    private async Task RecalculateEvaluationAsync(
        PerformanceEvaluation evaluation,
        DateTimeOffset now,
        CancellationToken cancellationToken)
    {
        // A locked period keeps its score (P5A-06): a decision after the lock never recalculates it.
        if (scoreCalculator is null || IsLocked(evaluation.EvaluationPeriod))
        {
            return;
        }

        var employee = await db.Employees.AsNoTracking()
            .FirstOrDefaultAsync(e => e.Id == evaluation.EmployeeId, cancellationToken);
        var profile = await db.EvaluationProfiles.AsNoTracking()
            .Include(p => p.EvaluationProfileItems)
                .ThenInclude(epi => epi.KpiDefinition)
                    .ThenInclude(kd => kd!.KpiGroup)
            .FirstOrDefaultAsync(p => p.Id == evaluation.EvaluationProfileId, cancellationToken);
        if (employee is null || profile is null)
        {
            return;
        }

        var subject = new PerformanceScoreSubject(
            employee.Id,
            evaluation.DepartmentId ?? employee.DepartmentId,
            profile,
            EvaluationService.ParseStoredComment(evaluation.Comment, logger).QualitativeScores);
        var scoredMap = await scoreCalculator.CalculateAsync([subject], evaluation.EvaluationPeriod, cancellationToken);
        if (!scoredMap.TryGetValue(employee.Id, out var scored) || !scored.TotalScore.HasValue)
        {
            return;
        }

        var preservedStatus = evaluation.Status;
        var preservedPreDispute = evaluation.PreDisputeStatus;
        var preservedDisputedAt = evaluation.DisputedAt;
        await PerformanceEvaluationService.StageAsync(db, evaluation, scored, isDraft: false, now, time.GetBusinessNow().ToUniversalTime(), cancellationToken);
        evaluation.Status = preservedStatus;
        evaluation.PreDisputeStatus = preservedPreDispute;
        evaluation.DisputedAt = preservedDisputedAt;
        evaluation.UpdatedAt = now;
    }

    private async Task ReleaseEvaluationDisputedPendingAsync(
        Guid resolvedAppealId,
        PerformanceEvaluation evaluation,
        DateTimeOffset now,
        CancellationToken cancellationToken)
    {
        // A locked period keeps the evaluation as it was locked (P5A-06).
        if (evaluation.Status != PerformanceEvaluationStatus.Disputed || IsLocked(evaluation.EvaluationPeriod))
        {
            return;
        }

        var hasOtherOpen = await db.Appeals
            .Where(InProgress)
            .AnyAsync(a => a.Id != resolvedAppealId && a.PerformanceEvaluationId == evaluation.Id, cancellationToken);
        if (hasOtherOpen)
        {
            return;
        }

        evaluation.Status = evaluation.PreDisputeStatus ?? PerformanceEvaluationStatus.Calculated;
        evaluation.PreDisputeStatus = null;
        evaluation.DisputedAt = null;
        evaluation.UpdatedAt = now;
    }

    [System.Diagnostics.CodeAnalysis.SuppressMessage("Globalization", "CA1311:Specify a culture or use an invariant version", Justification = "Translated to PostgreSQL upper().")]
    [System.Diagnostics.CodeAnalysis.SuppressMessage("Globalization", "CA1304:Specify CultureInfo", Justification = "Npgsql translates parameterless ToUpper() to SQL upper().")]
    private async Task<(IReadOnlyList<AppealTransactionDto> Transactions, IReadOnlyList<string> Discrepancies)> LoadAndAnalyzeWorkAsync(
        Work work,
        CancellationToken cancellationToken)
    {
        var workTxs = await db.WorkTransactions.AsNoTracking()
            .Include(t => t.ImportedTransaction)
                .ThenInclude(i => i!.ImportBatch)
            .Include(t => t.ImportedTransaction)
                .ThenInclude(i => i!.Employee)
            .Where(t => t.WorkId == work.Id)
            .OrderBy(t => t.TransactionCode)
            .ToListAsync(cancellationToken);

        var unlinkedCodes = workTxs
            .Where(t => t.ImportedTransaction is null)
            .Select(t => t.TransactionCode.Trim().ToUpperInvariant())
            .Distinct()
            .ToList();
        var importedByCode = unlinkedCodes.Count == 0
            ? new Dictionary<string, ImportedTransaction>(StringComparer.OrdinalIgnoreCase)
            : (await db.ImportedTransactions.AsNoTracking()
                .Include(i => i.ImportBatch)
                .Include(i => i.Employee)
                .Where(i => unlinkedCodes.Contains(i.TransactionCode.ToUpper()))
                .ToListAsync(cancellationToken))
                .GroupBy(i => i.TransactionCode.Trim().ToUpperInvariant())
                .ToDictionary(g => g.Key, g => g.First(), StringComparer.OrdinalIgnoreCase);

        return AnalyzeWorkDiscrepancies(work, workTxs, importedByCode);
    }

    private static (IReadOnlyList<AppealTransactionDto> Transactions, IReadOnlyList<string> Discrepancies) AnalyzeWorkDiscrepancies(
        Work work,
        IReadOnlyList<WorkTransaction> workTxs,
        IReadOnlyDictionary<string, ImportedTransaction> importedByCode)
    {
        var discrepancies = new HashSet<string>(StringComparer.Ordinal);
        if (workTxs.Count == 0)
        {
            discrepancies.Add(WorkDiscrepancyCodes.NoCoreTransaction);
            return ([], discrepancies.ToList());
        }

        var dtos = new List<AppealTransactionDto>(workTxs.Count);
        foreach (var tx in workTxs)
        {
            var imported = tx.ImportedTransaction
                ?? importedByCode.GetValueOrDefault(tx.TransactionCode.Trim().ToUpperInvariant());

            if (imported is null)
            {
                discrepancies.Add(WorkDiscrepancyCodes.NoCoreTransaction);
            }
            else
            {
                if (imported.EmployeeId != work.AssigneeEmployeeId)
                {
                    discrepancies.Add(WorkDiscrepancyCodes.EmployeeMismatch);
                }

                if (!string.IsNullOrWhiteSpace(work.WorkType?.ProductCode)
                    && !string.Equals(work.WorkType.ProductCode.Trim(), imported.ProductCode.Trim(), StringComparison.OrdinalIgnoreCase))
                {
                    discrepancies.Add(WorkDiscrepancyCodes.ProductMismatch);
                }

                if (!string.IsNullOrWhiteSpace(work.CustomerCif)
                    && !string.IsNullOrWhiteSpace(imported.CustomerCode)
                    && !string.Equals(work.CustomerCif.Trim(), imported.CustomerCode.Trim(), StringComparison.OrdinalIgnoreCase))
                {
                    discrepancies.Add(WorkDiscrepancyCodes.CustomerCifMismatch);
                }
            }

            if (tx.Status == WorkTransactionStatus.NotMatched)
            {
                discrepancies.Add(WorkDiscrepancyCodes.NotMatched);
            }
            else if (tx.Status == WorkTransactionStatus.InReview)
            {
                discrepancies.Add(WorkDiscrepancyCodes.InReview);
            }

            dtos.Add(new AppealTransactionDto(
                tx.TransactionCode,
                tx.Status,
                tx.Reason,
                imported?.ImportBatch?.FileName,
                imported?.ProductCode,
                imported?.Amount,
                imported?.TransactionDate,
                imported?.CustomerCode,
                imported?.Employee?.EmployeeCode));
        }

        return (dtos, discrepancies.ToList());
    }

    private static List<AppealWorkKpiDto> MapWorkKpis(Work work) =>
        work.WorkType?.WorkTypeKpis?
            .Where(wtk => wtk.KpiDefinition is not null)
            .OrderByDescending(wtk => wtk.IsRequired)
            .ThenBy(wtk => wtk.KpiDefinition.Code, StringComparer.Ordinal)
            .Select(wtk => new AppealWorkKpiDto(
                wtk.KpiDefinitionId,
                wtk.KpiDefinition.Code,
                wtk.KpiDefinition.Name,
                wtk.KpiDefinition.Unit,
                wtk.IsRequired,
                wtk.Multiplier))
            .ToList() ?? [];

    private AppealRiskEventDto MapRiskEvent(RiskEvent r, bool hasOpenAppeal) => new(
        r.Id,
        r.Code,
        r.EventType,
        r.Severity.ToEnumString(),
        r.Status.ToEnumString(),
        r.Description,
        EvaluationService.RiskPenalty(r, parameters.Value),
        r.OccurredAt,
        r.RecordedAt,
        r.RecordedByNavigation?.FullName ?? string.Empty,
        r.Work?.Code,
        hasOpenAppeal,
        r.ReversedAt,
        r.ReversalReason,
        r.Work?.Title,
        r.Evidences
            .OrderBy(e => e.UploadedAt)
            .ThenBy(e => e.FileName, StringComparer.Ordinal)
            .Select(e => new AppealEvidenceDto(
                e.Id,
                e.FileName,
                e.FileSize,
                e.MimeType,
                $"/evidence/{e.Id}/preview",
                $"/evidence/{e.Id}/download",
                e.IsResponseEvidence))
            .ToList());

    private static ConflictException AlreadyOpen()
        => new(ErrorCodes.GetDefaultMessage(ErrorCodes.AppealAlreadyOpen), ErrorCodes.AppealAlreadyOpen);

    private static bool IsLocked(EvaluationPeriod? period) => period?.Status is PeriodStatus.Locked or PeriodStatus.Closed;

    /// <summary>The time the system locked a period, from the <c>lock</c> block of its policy snapshot; null before 5D.</summary>
    private static DateTimeOffset? LockedAt(string? policySnapshotJson)
    {
        if (string.IsNullOrWhiteSpace(policySnapshotJson))
        {
            return null;
        }

        try
        {
            return System.Text.Json.Nodes.JsonNode.Parse(policySnapshotJson)?["lock"]?["lockedAt"]?.GetValue<DateTimeOffset>();
        }
        catch (Exception ex) when (ex is System.Text.Json.JsonException or InvalidOperationException or FormatException)
        {
            return null;
        }
    }

    // Both instants are business time in UTC (points 21, 24): a seed clock and a Fixed business date simulate it, while
    // GetUtcNow stays the machine time. A decision cannot precede the lock in the same instant, hence >=.
    private static bool IsPostLockException(DateTimeOffset? decidedAt, DateTimeOffset? lockedAt) =>
        decidedAt is { } decided && lockedAt is { } locked && decided >= locked;

    private static ConflictException InvalidDecisionState()
        => new("Khiếu nại hoặc hồ sơ không còn ở trạng thái cho phép xử lý.", ErrorCodes.AppealInvalidState);

    private Task<Appeal?> LoadAppealAsync(Guid appealId, CancellationToken cancellationToken)
        => db.Appeals.AsNoTracking()
            .Include(a => a.Employee)
            .Include(a => a.ForwardedByNavigation)
            .Include(a => a.ResolvedByNavigation)
            .Include(a => a.PerformanceEvaluation)
                .ThenInclude(pe => pe.EvaluationPeriod)
            .Include(a => a.Work)
                .ThenInclude(w => w!.WorkType)
                    .ThenInclude(wt => wt!.WorkTypeKpis)
                        .ThenInclude(wtk => wtk.KpiDefinition)
            .Include(a => a.Work)
                .ThenInclude(w => w!.AssigneeEmployee)
            .Include(a => a.RiskEvent)
                .ThenInclude(r => r!.RecordedByNavigation)
            .Include(a => a.RiskEvent)
                .ThenInclude(r => r!.Work)
            .Include(a => a.RiskEvent)
                .ThenInclude(r => r!.Evidences)
            .Include(a => a.Evidences)
            .FirstOrDefaultAsync(a => a.Id == appealId, cancellationToken);

    private async Task<AppealDetailDto> ReloadDetailAsync(Guid appealId, Caller caller, CancellationToken cancellationToken)
    {
        var appeal = (await LoadAppealAsync(appealId, cancellationToken))!;
        var access = await ResolveAccessAsync(caller, cancellationToken);
        return await BuildDetailDtoAsync(appeal, caller.Employee.Id, access, cancellationToken);
    }

    private async Task<AppealDetailDto> BuildDetailDtoAsync(
        Appeal appeal,
        Guid callerEmployeeId,
        CallerAccess access,
        CancellationToken cancellationToken)
    {
        IReadOnlyList<AppealTransactionDto> transactions = [];
        IReadOnlyList<string> discrepancies = [];
        if (appeal.Work is not null)
        {
            (transactions, discrepancies) = await LoadAndAnalyzeWorkAsync(appeal.Work, cancellationToken);
        }

        var allEvidences = appeal.Evidences
            .OrderBy(e => e.UploadedAt)
            .ThenBy(e => e.FileName, StringComparer.Ordinal)
            .Select(e => new AppealEvidenceDto(
                e.Id,
                e.FileName,
                e.FileSize,
                e.MimeType,
                $"/evidence/{e.Id}/preview",
                $"/evidence/{e.Id}/download",
                e.IsResponseEvidence))
            .ToList();

        var isOther = appeal.EmployeeId != callerEmployeeId;
        var inDecisionScope = access.SeesAll || access.DecisionDepartmentIds.Contains(await OwnerDepartmentIdAsync(appeal, cancellationToken));

        // After the lock DM, QA and BM can still decide (an exception, contract section 6); a BM acceptance then syncs nothing.
        var canDmReview = isOther && access.CanDm && inDecisionScope && appeal.Status == AppealStatus.Open;
        var canQaDecide = isOther && access.CanQa
            && appeal.AppealType == AppealTargetTypes.RiskEvent
            && appeal.Status == AppealStatus.ForwardedToQa;
        var canBmAct = isOther && access.CanBm && inDecisionScope
            && appeal.AppealType == AppealTargetTypes.Work
            && appeal.Status == AppealStatus.ForwardedToBm;

        return new AppealDetailDto(
            appeal.Id,
            appeal.PerformanceEvaluationId,
            appeal.PerformanceEvaluation.EvaluationPeriodId,
            appeal.PerformanceEvaluation.EvaluationPeriod.Name,
            appeal.AppealType,
            appeal.WorkId,
            appeal.Work?.Code,
            appeal.Work?.Title,
            appeal.Work?.Status.ToEnumString(),
            appeal.Work?.WorkType?.Name,
            appeal.Work?.WorkType?.ProductCode,
            appeal.Work?.CustomerName,
            appeal.Work?.CustomerCif,
            appeal.Work?.TargetValue,
            appeal.RiskEventId,
            appeal.RiskEvent is not null ? MapRiskEvent(appeal.RiskEvent, IsInProgressStatus(appeal.Status)) : null,
            appeal.EmployeeId,
            appeal.Employee.EmployeeCode,
            appeal.Employee.FullName,
            appeal.Status.ToEnumString(),
            appeal.FiledAt,
            appeal.ForwardedBy,
            appeal.ForwardedByNavigation?.FullName,
            appeal.ForwardedAt,
            appeal.DmNote,
            appeal.DecidedAt,
            appeal.SubmittedToHoAt,
            appeal.UpdatedAt,
            appeal.Reason,
            appeal.Note,
            appeal.ResolvedBy,
            appeal.ResolvedByNavigation?.FullName,
            allEvidences.Where(e => !e.IsResponseEvidence).ToList(),
            allEvidences.Where(e => e.IsResponseEvidence).ToList(),
            transactions,
            discrepancies,
            canDmReview,
            canQaDecide,
            canBmAct,
            appeal.Work is not null ? MapWorkKpis(appeal.Work) : [],
            IsPostLockException: IsPostLockException(appeal.DecidedAt, LockedAt(appeal.PerformanceEvaluation.EvaluationPeriod.RankingPolicySnapshotJson)));
    }

    // Suspicion 8 (N27, X09): the manager of the department owning the evaluation decides the appeal, not the employee's
    // current department after a transfer.
    // The department that owns the appealed evaluation (EvaluationRoster): its own department, else the history on the last day
    // of the period, else the current department. The same department handles the appeal and is blocked from publishing.
    private async Task<Guid> OwnerDepartmentIdAsync(Appeal appeal, CancellationToken cancellationToken) =>
        appeal.PerformanceEvaluation?.DepartmentId
        ?? (appeal.PerformanceEvaluation?.EvaluationPeriod is { } period
            ? await EvaluationRoster.OwningDepartmentIdAsync(db, appeal.EmployeeId, period, cancellationToken)
            : appeal.Employee.DepartmentId);

    private static bool CanSeeAppeal(Guid callerEmployeeId, Appeal appeal, Guid ownerDepartmentId, CallerAccess access)
    {
        if (access.SeesAll || appeal.EmployeeId == callerEmployeeId)
        {
            return true;
        }

        if (access.CanBm && access.DecisionDepartmentIds.Contains(ownerDepartmentId))
        {
            return appeal.AppealType == AppealTargetTypes.Work
                && (appeal.Status is AppealStatus.ForwardedToBm or AppealStatus.Accepted or AppealStatus.Rejected
                    || appeal.SubmittedToHoAt.HasValue);
        }

        if (!access.CanBm && access.DecisionDepartmentIds.Contains(ownerDepartmentId))
        {
            return true;
        }

        return access.CanQa
            && appeal.AppealType == AppealTargetTypes.RiskEvent
            && appeal.Status is AppealStatus.ForwardedToQa or AppealStatus.Accepted or AppealStatus.Rejected;
    }

    private async Task<Caller> ResolveCallerAsync(Guid userId, CancellationToken cancellationToken)
    {
        var employee = await db.Employees.AsNoTracking()
            .Include(e => e.Account)
            .FirstOrDefaultAsync(e => e.Id == userId || (e.Account != null && e.Account.Id == userId), cancellationToken);

        if (employee is null || employee.Status != EmployeeStatus.Active || employee.Account is { IsLocked: true })
        {
            throw new UnauthorizedException("Không tìm thấy thông tin nhân viên hợp lệ hoặc tài khoản đã bị khóa.");
        }

        return new Caller(employee);
    }

    private async Task<CallerAccess> ResolveAccessAsync(Caller caller, CancellationToken cancellationToken)
    {
        var employee = caller.Employee;
        if (employee.Account is null)
        {
            return CallerAccess.OwnOnly;
        }

        var granted = await permissions.GetEffectivePermissionsAsync(employee.Account.Id, cancellationToken);
        var isAdmin = granted.Any(p => p.Resource == "*" && p.Action == "*");
        var decideLevel = granted
            .Where(p => (p.Resource == "*" && p.Action == "*")
                || (string.Equals(p.Resource, "verification", StringComparison.OrdinalIgnoreCase)
                    && string.Equals(p.Action, "decide", StringComparison.OrdinalIgnoreCase)))
            .Select(p => PermissionScopes.GetScopeLevel(p.Scope))
            .DefaultIfEmpty(0)
            .Max();
        var qaLevel = granted
            .Where(p => (p.Resource == "*" && p.Action == "*")
                || (string.Equals(p.Resource, "risk_event", StringComparison.OrdinalIgnoreCase)
                    && string.Equals(p.Action, "reverse", StringComparison.OrdinalIgnoreCase)))
            .Select(p => PermissionScopes.GetScopeLevel(p.Scope))
            .DefaultIfEmpty(0)
            .Max();

        var seesAll = isAdmin || decideLevel >= AllScopeLevel;
        var canDm = decideLevel >= DepartmentScopeLevel;
        var canBm = decideLevel >= BranchScopeLevel;
        var canQa = qaLevel >= AllScopeLevel;
        var hasEvalManage = isAdmin || granted.Any(p =>
            string.Equals(p.Resource, "evaluation", StringComparison.OrdinalIgnoreCase)
            && (string.Equals(p.Action, "calibrate", StringComparison.OrdinalIgnoreCase)
                || string.Equals(p.Action, "finalize", StringComparison.OrdinalIgnoreCase)));
        if (canQa && !hasEvalManage)
        {
            return new CallerAccess(false, [], false, false, true);
        }

        if (seesAll)
        {
            return new CallerAccess(true, [], canDm, canBm, canQa);
        }

        if (decideLevel < DepartmentScopeLevel)
        {
            return new CallerAccess(false, [], false, false, canQa);
        }

        var departments = await db.Departments.AsNoTracking()
            .ToDictionaryAsync(d => d.Id, d => new DepartmentLink(d.ParentDepartmentId, d.LevelType), cancellationToken);
        if (!departments.ContainsKey(employee.DepartmentId))
        {
            return new CallerAccess(false, [], false, false, canQa);
        }

        var rootId = decideLevel >= BranchScopeLevel ? BranchRoot(departments, employee.DepartmentId) : employee.DepartmentId;
        var inScope = departments.Keys
            .Where(departmentId => IsSelfOrDescendant(departments, departmentId, rootId))
            .ToList();
        return new CallerAccess(false, inScope, canDm, canBm, canQa);
    }

    private static Guid BranchRoot(Dictionary<Guid, DepartmentLink> departments, Guid departmentId)
    {
        var current = departmentId;
        var seen = new HashSet<Guid>();
        while (seen.Add(current))
        {
            var link = departments[current];
            if (link.Level == DepartmentLevelType.Branch
                || link.ParentId is not { } parent
                || !departments.ContainsKey(parent))
            {
                return current;
            }

            current = parent;
        }

        return current;
    }

    private static bool IsSelfOrDescendant(Dictionary<Guid, DepartmentLink> departments, Guid departmentId, Guid rootId)
    {
        var current = departmentId;
        var seen = new HashSet<Guid>();
        while (seen.Add(current))
        {
            if (current == rootId)
            {
                return true;
            }

            if (!departments.TryGetValue(current, out var link) || link.ParentId is not { } parent)
            {
                return false;
            }

            current = parent;
        }

        return false;
    }

    private sealed record Caller(Employee Employee);

    private sealed record CallerAccess(
        bool SeesAll,
        IReadOnlyList<Guid> DecisionDepartmentIds,
        bool CanDm,
        bool CanBm,
        bool CanQa)
    {
        public static CallerAccess OwnOnly { get; } = new(false, [], false, false, false);
    }

    private readonly record struct DepartmentLink(Guid? ParentId, DepartmentLevelType Level);
}
