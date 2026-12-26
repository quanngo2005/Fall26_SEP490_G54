using G54.BLL.Common.Constants;
using G54.BLL.Common.Exceptions;
using G54.BLL.Common.Extensions;
using G54.BLL.Common.Validation;
using G54.BLL.Dtos.Submission;
using G54.DAL;
using G54.DAL.Entities;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;

namespace G54.BLL.Services;

/// <summary>
/// Records the verified result and KPI contribution of an approved submission. Shared by the verification decision and
/// by an ACCEPT appeal decision. ADJUST requests revision and does not record a verified result.
/// Every metric the employee submitted contributes to its own KPI (a work type can map several KPIs).
/// A metric whose KPI has an in-effect mapping is rejected (409 <c>KPI_TARGET_NOT_ASSIGNED</c>) when the processor has no
/// active target; a handover referrer without one only loses their share (the processor keeps theirs).
/// </summary>
internal static class VerifiedResultRecorder
{
    /// <param name="work">The submission's work, with <c>WorkType.WorkTypeKpis.KpiDefinition</c> loaded.</param>
    /// <param name="metrics">The per-KPI values the employee submitted with the result.</param>
    public static async Task RecordAsync(
        AppDbContext db,
        TimeProvider time,
        Verification verification,
        Work work,
        Guid submitterEmployeeId,
        IReadOnlyList<SubmissionMetricInputDto> metrics,
        ResultSubmission submission,
        DateTimeOffset now,
        CancellationToken cancellationToken)
    {
        // A work item (Task ID) may contribute KPI to the system only once; a result QA sent back for rework no longer counts.
        var alreadyContributed = await db.WorkResultItems.AnyAsync(
            i => i.VerifiedWorkResult.Verification!.ResultSubmission.WorkId == work.Id
                && i.VerifiedWorkResult.Status == VerifiedResultStatus.Valid,
            cancellationToken);
        if (alreadyContributed)
        {
            throw new BusinessRuleException(ErrorCodes.KpiAlreadyContributed, statusCode: StatusCodes.Status409Conflict);
        }

        // KPI-CALC F2 (P3R-01): Actual belongs to the evidenced business date, never the approval date. Without it the
        // approval cannot record KPI values; the submission goes back for the date instead.
        var evidenceDate = submission.EvidenceDate;
        if (metrics.Count > 0 && evidenceDate is null)
        {
            throw new BusinessRuleException(ErrorCodes.EvidenceDateRequired, statusCode: StatusCodes.Status409Conflict);
        }

        var progressDate = evidenceDate ?? time.GetBusinessToday();
        if (progressDate > time.GetBusinessToday())
        {
            throw new BusinessRuleException(ErrorCodes.EvidenceDateInFuture, statusCode: StatusCodes.Status409Conflict);
        }

        var lines = new List<ContributionLine>();
        if (metrics.Count > 0)
        {
            var handover = await db.TaskHandovers
                .AsNoTracking()
                .Where(h => h.WorkId == work.Id && h.Status == HandoverStatus.Accepted)
                .OrderByDescending(h => h.AcceptedAt ?? h.HandoverAt)
                .FirstOrDefaultAsync(cancellationToken);

            foreach (var metric in metrics.DistinctBy(m => m.KpiDefinitionId))
            {
                var mapping = SelectInEffectMapping(work.WorkType, progressDate, metric.KpiDefinitionId);
                // KPI-CALC P3D-06: CIF openings have their own evidence and ledger.
                if (mapping is null || mapping.KpiDefinition.CreditedFromCifEvent)
                {
                    continue;
                }

                EnsureActualSign(mapping.KpiDefinition, metric.Value);
                var aggregation = mapping.KpiDefinition.AggregationType;
                var denominator = DenominatorOf(aggregation, metric.Denominator);
                if (aggregation == KpiAggregationType.NoAggregation)
                {
                    continue;
                }

                var processorId = submitterEmployeeId;
                var processorValue = metric.Value;
                if (handover is not null)
                {
                    var (referrerPoints, processorPoints) = ReferralPointSplit.Split(metric.Value, handover.ReferrerSharePercent);
                    processorId = handover.ToEmployeeId;
                    processorValue = processorPoints;

                    // Same rule as the import reconcile: a referrer without an active target for this KPI
                    // loses only their share; the processor is still credited.
                    var referrerTarget = await FindActiveTargetAsync(db, mapping.KpiDefinitionId, handover.FromEmployeeId, progressDate, cancellationToken);
                    if (referrerTarget is not null)
                    {
                        PeriodLockGuard.EnsureWritable(referrerTarget.EvaluationPeriod);
                        lines.Add(new ContributionLine(referrerTarget, handover.FromEmployeeId, referrerPoints, denominator, PointMath.Effective(mapping)));
                    }
                }

                // Resolved before anything is written, so a processor without a target rejects the whole approval.
                var target = await FindActiveTargetAsync(db, mapping.KpiDefinitionId, processorId, progressDate, cancellationToken)
                    ?? throw await TargetNotAssignedAsync(db, processorId, cancellationToken);

                // Progress is never added to a locked period. Reversal entries (BR-16) are not implemented yet.
                PeriodLockGuard.EnsureWritable(target.EvaluationPeriod);
                lines.Add(new ContributionLine(target, processorId, processorValue, denominator, PointMath.Effective(mapping)));
            }
        }

        if (lines.Count > 0)
        {
            await EnsureProgressDateWritableAsync(db, progressDate, time.GetBusinessNow(), cancellationToken);
        }

        var verifiedResult = new VerifiedWorkResult
        {
            Id = Guid.NewGuid(),
            VerificationId = verification.Id,
            VerifiedAt = now,
            UpdatedAt = now,
            Status = VerifiedResultStatus.Valid,
        };

        // KPI-CALC F4 (P3D-04/05): a manual result that names its source transaction shares the import code space. When the
        // same event was already recorded the approval adds nothing; different data is kept for reconciliation.
        if (lines.Count > 0 && submission.TransactionCode is { } code)
        {
            var claim = await ClaimTransactionAsync(
                db, code, submission.TransactionAmount ?? 0m, progressDate, submitterEmployeeId, verifiedResult.Id,
                TransactionChannel.Manual, submission.Id, null, now, cancellationToken);
            if (claim != TransactionClaim.Recorded)
            {
                lines.Clear();
            }
        }

        db.VerifiedWorkResults.Add(verifiedResult);

        foreach (var line in lines)
        {
            await AddResultItemAsync(db, verifiedResult.Id, line, progressDate, now, cancellationToken);
        }
    }

    internal enum TransactionClaim
    {
        Recorded,
        AlreadyRecorded,
        Conflict,
    }

    /// <summary>
    /// KPI-CALC F4 (P3D-04/05): records <paramref name="code"/> once across channels. Holds a transaction-scoped lock on the
    /// normalized code so a concurrent writer of the same code waits and then sees this record. Same amount and date →
    /// <see cref="TransactionClaim.AlreadyRecorded"/>; other data → an OPEN <see cref="TransactionConflict"/> and
    /// <see cref="TransactionClaim.Conflict"/>. The unique index on the code is the last line of defence.
    /// </summary>
    internal static async Task<TransactionClaim> ClaimTransactionAsync(
        AppDbContext db,
        string code,
        decimal amount,
        DateOnly date,
        Guid employeeId,
        Guid verifiedWorkResultId,
        string channel,
        Guid? resultSubmissionId,
        Guid? importedTransactionId,
        DateTimeOffset now,
        CancellationToken ct)
    {
        var normalized = WorkTransactionService.NormalizeCode(code);
        await AdvisoryLockAsync(db, $"transaction_event:{normalized}", ct);
        var recorded = db.TransactionEvents.Local.FirstOrDefault(e => e.TransactionCode == normalized)
            ?? await db.TransactionEvents.AsNoTracking().FirstOrDefaultAsync(e => e.TransactionCode == normalized, ct);
        if (recorded is null)
        {
            db.TransactionEvents.Add(new TransactionEvent
            {
                Id = Guid.NewGuid(),
                TransactionCode = normalized,
                Amount = amount,
                TransactionDate = date,
                EmployeeId = employeeId,
                VerifiedWorkResultId = verifiedWorkResultId,
                FirstChannel = channel,
                CreatedAt = now,
            });
            return TransactionClaim.Recorded;
        }

        if (recorded.Amount == amount && recorded.TransactionDate == date)
        {
            return TransactionClaim.AlreadyRecorded;
        }

        db.TransactionConflicts.Add(new TransactionConflict
        {
            Id = Guid.NewGuid(),
            TransactionCode = normalized,
            Channel = channel,
            IncomingAmount = amount,
            IncomingDate = date,
            RecordedAmount = recorded.Amount,
            RecordedDate = recorded.TransactionDate,
            ResultSubmissionId = resultSubmissionId,
            ImportedTransactionId = importedTransactionId,
            Status = TransactionConflictStatus.Open,
            CreatedAt = now,
        });
        return TransactionClaim.Conflict;
    }

    /// <summary>
    /// KPI-CALC F1 (P3D-01, AUDIT-D02): a tranche of a credit Work is credited only while its approval is in effect on the
    /// transaction date and total disbursement stays within the approved limit. Locks the Work for the caller's
    /// transaction so two concurrent tranches cannot both pass. Never trims the amount.
    /// </summary>
    internal static async Task EnsureCreditTrancheAllowedAsync(
        AppDbContext db, Work work, ImportedTransaction imported, CancellationToken ct)
    {
        await AdvisoryLockAsync(db, $"credit_approval:{work.Id:N}", ct);
        var approval = await db.CreditApprovals.AsNoTracking().FirstOrDefaultAsync(a => a.WorkId == work.Id, ct);
        if (approval is null || approval.ApprovedOn > imported.TransactionDate)
        {
            throw new BusinessRuleException(ErrorCodes.CreditApprovalMissing, statusCode: StatusCodes.Status409Conflict);
        }

        if (approval.Status == CreditApprovalStatus.Closed && approval.ClosedOn <= imported.TransactionDate)
        {
            throw new BusinessRuleException(ErrorCodes.CreditDossierClosed, statusCode: StatusCodes.Status409Conflict);
        }

        var disbursed = await db.WorkTransactions.AsNoTracking()
            .Where(t => t.WorkId == work.Id && t.Status == WorkTransactionStatus.Matched && t.ImportedTransactionId != null
                && t.ImportedTransactionId != imported.Id)
            .SumAsync(t => (decimal?)t.ImportedTransaction!.Amount, ct) ?? 0m;
        if (disbursed + imported.Amount > approval.ApprovedLimit)
        {
            throw new BusinessRuleException(ErrorCodes.CreditLimitExceeded, statusCode: StatusCodes.Status409Conflict);
        }
    }

    /// <summary>
    /// The period each work's latest carried-over result now belongs to, keyed by work id (works without one are
    /// absent). One query for a whole import instead of one per transaction.
    /// </summary>
    public static async Task<Dictionary<Guid, EvaluationPeriod>> CarriedOverPeriodsAsync(
        AppDbContext db, IReadOnlyCollection<Guid> workIds, CancellationToken cancellationToken)
    {
        var rows = await db.ResultSubmissions
            .AsNoTracking()
            .Where(r => workIds.Contains(r.WorkId) && r.CarriedOverToPeriodId != null)
            .Select(r => new { r.WorkId, r.SubmissionNo, Period = r.CarriedOverToPeriod! })
            .ToListAsync(cancellationToken);
        return rows.GroupBy(r => r.WorkId).ToDictionary(g => g.Key, g => g.MaxBy(r => r.SubmissionNo)!.Period);
    }

    /// <summary>
    /// Credits every KPI mapped to the work type for one matched imported transaction (docs/api/WORK_TRANSACTION_CONTRACT.md).
    /// COUNT mappings credit 1, AMOUNT mappings credit the file's amount. With a <paramref name="referral"/> the value is
    /// split between the referrer and the assignee (the processor). Throws before writing anything when a KPI cannot be
    /// credited to the assignee; a referrer without an active target for a KPI only loses their share of that KPI.
    /// </summary>
    /// <param name="work">The work, with <c>WorkType.WorkTypeKpis.KpiDefinition</c> loaded.</param>
    /// <param name="carriedOverToPeriod">The work's entry from <see cref="CarriedOverPeriodsAsync"/>, or <c>null</c>.</param>
    /// <returns><c>false</c> when the referrer's share of at least one KPI was not credited (no active target).</returns>
    public static async Task<bool> RecordImportedAsync(
        AppDbContext db,
        WorkTransaction workTransaction,
        Work work,
        ImportedTransaction imported,
        EvaluationPeriod? carriedOverToPeriod,
        ImportedReferral? referral,
        DateTimeOffset now,
        TimeProvider time,
        CancellationToken cancellationToken)
    {
        var progressDate = imported.TransactionDate;

        // Check the original business date before looking up targets for a carried-over submission.
        var predatesCarryover = carriedOverToPeriod is not null && progressDate < carriedOverToPeriod.StartDate;
        if (predatesCarryover)
        {
            await EnsureProgressDateWritableAsync(db, progressDate, time.GetBusinessNow(), cancellationToken);
        }

        var inEffect = InEffectMappings(work.WorkType, progressDate)
            // KPI-CALC P3D-06: exclude before the source check, including accepted appeals.
            .Where(k => !k.KpiDefinition.CreditedFromCifEvent)
            .GroupBy(k => k.KpiDefinitionId)
            .Select(g => g.OrderByDescending(k => k.EffectiveFrom).ThenBy(k => k.Id).First())
            .ToList();

        // BR-09: an imported transaction is a quantitative measure. KPIs fed by another file (service ratings) are not
        // credited from it; when the work type maps only such KPIs the automatic mapping is blocked (MSG13) and left
        // to the manager.
        var mappings = inEffect.Where(k => k.KpiDefinition.DataSource == KpiDataSource.Transaction).ToList();
        if (inEffect.Count > 0 && mappings.Count == 0)
        {
            throw new BusinessRuleException(ErrorCodes.MetricTypeMismatch, statusCode: StatusCodes.Status409Conflict);
        }

        if (mappings.Any(m => m.KpiDefinition.RequiresCreditApproval))
        {
            await EnsureCreditTrancheAllowedAsync(db, work, imported, cancellationToken);
        }

        var lines = new List<ContributionLine>();
        var referrerCredited = true;
        foreach (var mapping in mappings)
        {
            var aggregation = mapping.KpiDefinition.AggregationType;
            if (aggregation == KpiAggregationType.NoAggregation)
            {
                throw new BusinessRuleException(ErrorCodes.KpiAggregationNotSupported, statusCode: StatusCodes.Status409Conflict);
            }

            EnsureActualSign(mapping.KpiDefinition, imported.Amount);
            var raw = mapping.KpiDefinition.ConversionBasis == KpiValueSource.Amount ? imported.Amount : 1m;
            var denominator = DenominatorOf(aggregation, imported.Denominator);
            var processorValue = raw;
            if (referral is not null)
            {
                var (referrerPoints, processorPoints) = ReferralPointSplit.Split(raw, referral.SharePercent);
                processorValue = processorPoints;
                var referrerTarget = await FindActiveTargetAsync(db, mapping.KpiDefinitionId, referral.ReferrerEmployeeId, progressDate, cancellationToken);
                if (referrerTarget is null)
                {
                    // The referrer may have no target for the product's KPI: the
                    // processor keeps their share and the referrer's share is not credited, instead of blocking both.
                    referrerCredited = false;
                }
                else
                {
                    PeriodLockGuard.EnsureWritable(referrerTarget.EvaluationPeriod);
                    lines.Add(new ContributionLine(referrerTarget, referral.ReferrerEmployeeId, referrerPoints, denominator, PointMath.Effective(mapping)));
                }
            }

            var target = await FindActiveTargetAsync(db, mapping.KpiDefinitionId, work.AssigneeEmployeeId, progressDate, cancellationToken);
            if (target is null)
            {
                if (mapping.IsRequired)
                {
                    throw await TargetNotAssignedAsync(db, work.AssigneeEmployeeId, cancellationToken);
                }
                continue;
            }

            PeriodLockGuard.EnsureWritable(target.EvaluationPeriod);
            lines.Add(new ContributionLine(target, work.AssigneeEmployeeId, processorValue, denominator, PointMath.Effective(mapping)));
        }

        if (mappings.Count > 0 && lines.Count == 0)
        {
            throw await TargetNotAssignedAsync(db, work.AssigneeEmployeeId, cancellationToken);
        }

        if (!predatesCarryover)
        {
            await EnsureProgressDateWritableAsync(db, progressDate, time.GetBusinessNow(), cancellationToken);
        }

        var verifiedResult = new VerifiedWorkResult
        {
            Id = Guid.NewGuid(),
            WorkTransactionId = workTransaction.Id,
            VerifiedAt = now,
            UpdatedAt = now,
            Status = VerifiedResultStatus.Valid,
        };

        // KPI-CALC F4: the same business transaction counts once across manual and import, in either order.
        var claim = await ClaimTransactionAsync(
            db, imported.TransactionCode, imported.Amount, progressDate, work.AssigneeEmployeeId, verifiedResult.Id,
            TransactionChannel.Import, null, imported.Id, now, cancellationToken);
        if (claim != TransactionClaim.Recorded)
        {
            throw new BusinessRuleException(
                claim == TransactionClaim.Conflict ? ErrorCodes.TransactionConflict : ErrorCodes.TransactionAlreadyRecorded,
                statusCode: StatusCodes.Status409Conflict);
        }

        db.VerifiedWorkResults.Add(verifiedResult);
        foreach (var line in lines)
        {
            await AddResultItemAsync(db, verifiedResult.Id, line, progressDate, now, cancellationToken);
        }

        return referrerCredited;
    }

    internal static async Task EnsureProgressDateWritableAsync(AppDbContext db, DateOnly date, DateTimeOffset businessNow, CancellationToken ct)
    {
        await PeriodLockGuard.EnsureDateWritableAsync(db, date, businessNow, ct);
        var watermarkedPeriods = await db.EvaluationPeriods.AsNoTracking()
            .Where(p => p.HardLockedThrough != null && p.StartDate <= date && p.EndDate >= date)
            .ToListAsync(ct);
        foreach (var period in watermarkedPeriods)
        {
            PeriodLockGuard.EnsureMonthOpen(period, date);
        }
    }

    /// <summary>
    /// The WorkTypeKpi mapping in effect on <paramref name="date"/>
    /// (<c>EffectiveFrom &lt;= date &amp;&amp; (EffectiveTo == null || EffectiveTo &gt;= date)</c>): a required KPI first,
    /// then latest <c>EffectiveFrom</c>, then <c>Id</c> so the pick never depends on the order the database returns
    /// the mappings in. <c>null</c> when the work type has no mapping in effect (e.g. expired or not started), in
    /// which case the approval records no KPI contribution.
    /// </summary>
    internal static WorkTypeKpi? SelectInEffectMapping(WorkType? workType, DateOnly date) =>
        InEffectMappings(workType, date)
            .OrderByDescending(k => k.IsRequired)
            .ThenByDescending(k => k.EffectiveFrom)
            .ThenBy(k => k.Id)
            .FirstOrDefault();

    /// <summary>The mapping of one KPI in effect on <paramref name="date"/>: the latest <c>EffectiveFrom</c>, then <c>Id</c>.</summary>
    internal static WorkTypeKpi? SelectInEffectMapping(WorkType? workType, DateOnly date, Guid kpiDefinitionId) =>
        InEffectMappings(workType, date)
            .Where(k => k.KpiDefinitionId == kpiDefinitionId)
            .OrderByDescending(k => k.EffectiveFrom)
            .ThenBy(k => k.Id)
            .FirstOrDefault();

    private static IEnumerable<WorkTypeKpi> InEffectMappings(WorkType? workType, DateOnly date) =>
        workType?.WorkTypeKpis.Where(k => k.EffectiveFrom <= date && (k.EffectiveTo == null || k.EffectiveTo >= date))
        ?? [];

    internal static bool AllowsSignedActual(KpiDefinition kpi) =>
        kpi.AggregationType == KpiAggregationType.Sum && kpi.AllowsNegativeActual
            && kpi.ConversionBasis == KpiValueSource.Amount;

    private static void EnsureActualSign(KpiDefinition kpi, decimal value)
    {
        if (value < 0m && !AllowsSignedActual(kpi))
        {
            throw new ValidationException($"Giá trị KPI '{kpi.Code}' không được là số âm (giá trị hiện tại: {value}).");
        }
    }

    private static decimal? DenominatorOf(KpiAggregationType aggregation, decimal? denominator) =>
        aggregation switch
        {
            KpiAggregationType.Ratio when denominator is null or <= 0m =>
                throw new ValidationException("KPI dạng tỷ lệ (RATIO) yêu cầu mẫu số (denominator) lớn hơn 0."),
            KpiAggregationType.Avg when denominator is <= 0m =>
                throw new ValidationException("Số quan sát của KPI dạng trung bình (AVG) phải lớn hơn 0."),
            KpiAggregationType.Avg => denominator ?? 1m,
            KpiAggregationType.Ratio => denominator,
            _ when denominator.HasValue =>
                throw new ValidationException("Chỉ KPI dạng tỷ lệ (RATIO) hoặc trung bình (AVG) được nhập mẫu số."),
            _ => null,
        };

    // A verified result item must feed an employee target's progress, so approval needs an active target for each
    // recipient. A late result (its transaction date before the newer version's effective date, BR-15) is attributed
    // to the version in effect on that date: the ACTIVE version if its EffectiveFrom is already past, otherwise the
    // SUPERSEDED version whose [EffectiveFrom, EffectiveTo] window contains the date. A SUPERSEDED row with
    // EffectiveTo == null was replaced before BR-15 existed and is never a candidate.
    internal static Task<TargetAssignment?> FindActiveTargetAsync(
        AppDbContext db,
        Guid kpiDefinitionId,
        Guid employeeId,
        DateOnly progressDate,
        CancellationToken cancellationToken) =>
        db.TargetAssignments
            .Include(t => t.EvaluationPeriod)
            .Where(t => t.KpiDefinitionId == kpiDefinitionId
                && t.EmployeeId == employeeId
                && t.EvaluationPeriod.StartDate <= progressDate
                && t.EvaluationPeriod.EndDate >= progressDate
                && ((t.Status == TargetAssignmentStatus.Active && t.EffectiveFrom <= progressDate)
                    || (t.Status == TargetAssignmentStatus.Superseded && t.EffectiveTo != null
                        && t.EffectiveFrom <= progressDate && t.EffectiveTo >= progressDate)))
            .OrderBy(t => t.EvaluationPeriod.EndDate)
            .ThenByDescending(t => t.Version)
            .FirstOrDefaultAsync(cancellationToken);

    private static async Task<BusinessRuleException> TargetNotAssignedAsync(
        AppDbContext db,
        Guid employeeId,
        CancellationToken cancellationToken)
    {
        var employee = await db.Employees
            .AsNoTracking()
            .Where(e => e.Id == employeeId)
            .Select(e => new { e.EmployeeCode, e.FullName })
            .FirstOrDefaultAsync(cancellationToken);
        var who = employee is null ? "Nhân sự nhận điểm" : $"Nhân sự {employee.FullName} ({employee.EmployeeCode})";
        return new BusinessRuleException(
            ErrorCodes.KpiTargetNotAssigned,
            $"{who} chưa có chỉ tiêu (target) đang hiệu lực cho KPI của công việc này trong kỳ hiện tại nên chưa thể phê duyệt kết quả.",
            StatusCodes.Status409Conflict);
    }

    // KPI-CALC F5: replay the original observation with its historical multiplier and date.
    internal static async Task AddAdjustmentItemAsync(AppDbContext db, Guid resultId, WorkResultItem item,
        decimal value, Guid? recipient, DateTimeOffset now, CancellationToken ct)
    {
        var date = item.ActualProgress.ProgressDate;
        var target = item.ActualProgress.TargetAssignment;
        if (recipient is Guid employeeId)
        {
            target = await FindActiveTargetAsync(db, target.KpiDefinitionId, employeeId, date, ct)
                ?? throw await TargetNotAssignedAsync(db, employeeId, ct);
            PeriodLockGuard.EnsureWritable(target.EvaluationPeriod);
        }
        var line = new ContributionLine(target, recipient ?? item.EmployeeId, value, item.Denominator, item.MultiplierApplied);
        await AddResultItemAsync(db, resultId, line, date, now, ct);
    }
    private static async Task AddResultItemAsync(
        AppDbContext db,
        Guid verifiedWorkResultId,
        ContributionLine line,
        DateOnly progressDate,
        DateTimeOffset now,
        CancellationToken cancellationToken)
    {
        // The ledger keeps the real amount; the multiplier only converts it to points when the KPI is scored.
        var weightedValue = Math.Round(line.RawValue * line.Multiplier, 4, MidpointRounding.ToEven);
        var progress = await AddToProgressAsync(
            db, line.Target, progressDate, line.RawValue, line.Denominator, now, cancellationToken);

        db.WorkResultItems.Add(new WorkResultItem
        {
            Id = Guid.NewGuid(),
            VerifiedWorkResultId = verifiedWorkResultId,
            ActualProgressId = progress.Id,
            EmployeeId = line.EmployeeId,
            RawValue = line.RawValue,
            MultiplierApplied = line.Multiplier,
            Value = weightedValue,
            Denominator = line.Denominator,
            UpdatedAt = now,
        });
    }

    internal static async Task<ActualProgress> AddToProgressAsync(
        AppDbContext db,
        TargetAssignment target,
        DateOnly progressDate,
        decimal value,
        decimal? denominator,
        DateTimeOffset now,
        CancellationToken cancellationToken)
    {
        var progress = db.ActualProgresses.Local
                .FirstOrDefault(p => p.TargetAssignmentId == target.Id && p.ProgressDate == progressDate);
        if (progress is null)
        {
            await LockProgressRowAsync(db, target.Id, progressDate, cancellationToken);
        }

        progress ??= await db.ActualProgresses.FirstOrDefaultAsync(
                p => p.TargetAssignmentId == target.Id && p.ProgressDate == progressDate,
                cancellationToken);
        var existingObservation = progress is { Status: ActualProgressStatus.Valid, Denominator: null };
        if (progress is null)
        {
            progress = new ActualProgress
            {
                Id = Guid.NewGuid(),
                TargetAssignmentId = target.Id,
                ProgressDate = progressDate,
                Value = 0,
                Status = ActualProgressStatus.Valid,
                UpdatedAt = now,
            };
            db.ActualProgresses.Add(progress);
        }

        // A day's row that QA rework emptied was marked INVALID by the database (invalidate_source_actual_progress);
        // a new verified contribution makes it live again, starting from nothing.
        if (progress.Status == ActualProgressStatus.Invalid)
        {
            progress.Status = ActualProgressStatus.Valid;
            progress.Value = 0;
            progress.Denominator = null;
        }

        progress.Value += value;
        if (denominator.HasValue)
        {
            // An existing undenominated row represents one legacy AVG observation.
            progress.Denominator = (progress.Denominator ?? (existingObservation ? 1m : 0m)) + denominator.Value;
        }

        progress.UpdatedAt = now;
        return progress;
    }

    /// <summary>
    /// KPI-CALC F7: serializes writers of one (target, day) ledger row until the caller's transaction ends, so a
    /// concurrent writer reads the committed value instead of overwriting it. The row may not exist yet, so the lock is
    /// an advisory lock on the key rather than a row lock. Without a transaction there is nothing to hold it.
    /// </summary>
    private static async Task LockProgressRowAsync(AppDbContext db, Guid targetId, DateOnly progressDate, CancellationToken ct)
    {
        await AdvisoryLockAsync(db, $"actual_progress:{targetId:N}:{progressDate.DayNumber}", ct);
    }

    // A PostgreSQL lock released when the caller's transaction ends; a no-op without a transaction or off PostgreSQL.
    internal static async Task AdvisoryLockAsync(AppDbContext db, string key, CancellationToken ct)
    {
        if (db.Database.ProviderName != "Npgsql.EntityFrameworkCore.PostgreSQL" || db.Database.CurrentTransaction is null)
        {
            return;
        }

        await db.Database.ExecuteSqlInterpolatedAsync($"SELECT pg_advisory_xact_lock(hashtextextended({key}, 0))", ct);
    }

    /// <summary>Who referred the customer of an imported transaction and their share (percent) of every KPI value.</summary>
    internal sealed record ImportedReferral(Guid ReferrerEmployeeId, decimal SharePercent);

    private sealed record ContributionLine(
        TargetAssignment Target,
        Guid EmployeeId,
        decimal RawValue,
        decimal? Denominator,
        decimal Multiplier);
}
