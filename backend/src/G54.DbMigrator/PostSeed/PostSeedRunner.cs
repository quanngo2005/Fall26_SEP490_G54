using System.Diagnostics;
using G54.BLL.Common.Models;
using G54.BLL.Dtos.CustomerCifEvent;
using G54.BLL.Dtos.Submission;
using G54.BLL.Dtos.Verification;
using G54.BLL.Dtos.Work;
using G54.BLL.Services;
using G54.DAL;
using G54.DAL.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace G54.DbMigrator.PostSeed;

/// <summary>
/// Replays seed Work through the real business services after the SQL seed has committed: create, start, submit,
/// verify (ledger via VerifiedResultRecorder, QA sample) and complete, each at its own simulated moment. Each Work is
/// tagged with a stable key in its description, and each run continues every tagged Work from the status it reached up
/// to the last step of its plan, so a failed or killed run resumes without duplicating Work, submissions or ledger rows.
/// </summary>
public sealed class PostSeedRunner(IServiceProvider services, SeedClock clock)
{
    public const string KeyPrefix = "[MS-POST:";

    public sealed record Metric(string KpiCode, decimal Value);

    /// <summary>
    /// One Work and the moments of its steps. A null <see cref="CreateAt"/> means the SQL seed already created the Work
    /// (found by its key); the plan stops after the last step that has a moment.
    /// </summary>
    public sealed record Plan(
        string Key,
        string EmployeeCode,
        string WorkTypeCode,
        IReadOnlyList<Metric> Metrics,
        string Title,
        DateTimeOffset? CreateAt,
        DateTimeOffset? StartAt,
        DateTimeOffset? SubmitAt,
        DateTimeOffset? VerifyAt,
        DateTimeOffset? DoneAt)
    {
        public WorkStatus FinalStatus => DoneAt is not null ? WorkStatus.Done
            : VerifyAt is not null ? WorkStatus.Verified
            : SubmitAt is not null ? WorkStatus.Submitted
            : StartAt is not null ? WorkStatus.InProgress
            : WorkStatus.New;
    }

    private sealed record Actor(Guid EmployeeId, Guid AccountId, Guid DeptManagerAccountId, Guid ManagerAccountId);

    public sealed record RosterRow(string EmployeeCode, Guid EmployeeId, Guid AccountId, Guid DeptManagerAccountId, Guid ManagerAccountId);

    private static readonly WorkStatus[] Order =
        [WorkStatus.New, WorkStatus.InProgress, WorkStatus.Submitted, WorkStatus.Verified, WorkStatus.Done];

    public async Task<int> RunAsync(IReadOnlyList<Plan> plans, CancellationToken cancellationToken = default)
    {
        var watch = Stopwatch.StartNew();
        Dictionary<string, Actor> actors;
        Dictionary<string, Guid> workTypes;
        Dictionary<string, Guid> kpis;
        Dictionary<string, (Guid Id, WorkStatus Status)> existing;
        await using (var scope = services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            actors = (await db.Database.SqlQueryRaw<RosterRow>(RosterSql).ToListAsync(cancellationToken))
                .ToDictionary(r => r.EmployeeCode, r => new Actor(r.EmployeeId, r.AccountId, r.DeptManagerAccountId, r.ManagerAccountId));
            workTypes = await db.WorkTypes.AsNoTracking().ToDictionaryAsync(w => w.Code, w => w.Id, cancellationToken);
            kpis = await db.KpiDefinitions.AsNoTracking().ToDictionaryAsync(k => k.Code, k => k.Id, cancellationToken);
            existing = (await db.Works.AsNoTracking()
                    .Where(w => w.Description != null && w.Description.StartsWith(KeyPrefix))
                    .Select(w => new { w.Id, w.Status, w.Description })
                    .ToListAsync(cancellationToken))
                .ToDictionary(w => w.Description![..(w.Description!.IndexOf(']') + 1)], w => (w.Id, w.Status));
        }

        var steps = 0;
        foreach (var plan in plans.OrderBy(p => p.CreateAt ?? p.StartAt).ThenBy(p => p.Key, StringComparer.Ordinal))
        {
            var actor = actors.GetValueOrDefault(plan.EmployeeCode)
                ?? throw new InvalidOperationException($"Post-seed {plan.Key}: {plan.EmployeeCode} has no active account with a department manager and a direct manager.");
            var marker = $"{KeyPrefix}{plan.Key}]";
            var found = existing.TryGetValue(marker, out var current);
            if (!found && plan.CreateAt is null)
            {
                throw new InvalidOperationException($"Post-seed {plan.Key}: the SQL seed did not create this Work.");
            }

            var (workId, status) = found ? current : (Guid.Empty, WorkStatus.New);
            while (workId == Guid.Empty || Rank(status, plan.Key) < Rank(plan.FinalStatus, plan.Key))
            {
                (workId, status) = await StepAsync(plan, marker, actor, workId, status, workTypes, kpis, cancellationToken);
                steps++;
            }
        }

        Console.WriteLine($"Post-seed: {plans.Count} Work planned, {steps} service steps in {watch.Elapsed.TotalSeconds:0.0}s, peak memory {Environment.WorkingSet / 1048576} MB.");
        return steps;
    }

    /// <summary>Profile B of the SALES position (EP-SALES v2, 2027), seeded DRAFT by 05_foundation_2027.sql.</summary>
    public static readonly Guid ProfileBId = Guid.Parse("5eed0000-0000-0000-0002-000000000006");

    /// <summary>Z02: the branch manager approves Profile B before 01/01/2027, on this simulated day.</summary>
    public static readonly DateTimeOffset ProfileBApprovedAt = new(2026, 12, 20, 9, 0, 0, SeedClock.VietnamOffset);

    /// <summary>
    /// Z02: Profile B goes through the real flow, submitted by the system administrator (NV013) and approved by the CN-HN
    /// branch manager on <see cref="ProfileBApprovedAt"/>; approving it ends Profile A 2026 as INACTIVE through the
    /// service. A profile already submitted or approved is not submitted again, so a rerun or a resumed run does nothing.
    /// Skipped when the business date is not after that day: the approval has not happened yet.
    /// </summary>
    public async Task<bool> ApproveProfileBAsync(CancellationToken cancellationToken = default)
    {
        if (clock.Cutoff <= ProfileBApprovedAt)
        {
            return false;
        }

        EvaluationProfileStatus status;
        Guid submitter;
        await using (var scope = services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            status = await db.EvaluationProfiles.Where(p => p.Id == ProfileBId).Select(p => p.Status).SingleAsync(cancellationToken);
            submitter = await db.Accounts.Where(a => a.Employee.EmployeeCode == "NV013").Select(a => a.Id).SingleAsync(cancellationToken);
        }

        if (status is not (EvaluationProfileStatus.Draft or EvaluationProfileStatus.PendingApproval))
        {
            return false;
        }

        if (status == EvaluationProfileStatus.Draft)
        {
            await using var scope = services.CreateAsyncScope();
            clock.Set(ProfileBApprovedAt.AddHours(-1));
            var result = await scope.ServiceProvider.GetRequiredService<IEvaluationProfileService>()
                .SubmitBatchAsync(new SubmitBatchRequestDto { Ids = [ProfileBId] }, submitter, cancellationToken);
            if (result.FailedCount > 0)
            {
                throw new InvalidOperationException($"Post-seed could not submit Profile B: {result.Failed[0].Message}");
            }
        }

        await using (var scope = services.CreateAsyncScope())
        {
            clock.Set(ProfileBApprovedAt);
            await scope.ServiceProvider.GetRequiredService<IEvaluationProfileService>().ApproveProfileAsync(ProfileBId, cancellationToken);
        }

        Console.WriteLine($"Post-seed: Profile B approved on {ProfileBApprovedAt:yyyy-MM-dd}.");
        return true;
    }

    public sealed record CifOpening(string Cif, string? FullName, DateOnly OpenedOn, Guid EmployeeId);

    public const string CifEvidenceSource = "SEED_CORE_CIF";

    /// <summary>
    /// D04 / CA: records the opening of every new 2026 CN-HN customer through <see cref="ICustomerKpiCreditService"/>, the
    /// only path that credits KPI_NEW_CUST. A new customer is a CIF whose first verified 2026 account opening is not for a
    /// customer met earlier in a campaign; it is opened on that day by that RM, with one stable evidence reference per CIF.
    /// Only the transactions of 03_performance_2025_2026.sql count, found by their seed id: a user's own data is never credited.
    /// An opening on or after the business date has not happened yet and waits for a later run.
    /// A CIF that already holds a credit is skipped, so a rerun or a resumed run adds nothing. Any pending result stops the
    /// seed: the 2026 evaluations are built only after every credit is recorded.
    /// </summary>
    public async Task<int> RecordCifOpeningsAsync(CancellationToken cancellationToken = default)
    {
        var recorded = await RecordCifOpeningsAsync(CifOpeningSql, cancellationToken);
        await using var scope = services.CreateAsyncScope();
        // sql-reviewed: compile-time constant SQL without parameters
        var listed = await scope.ServiceProvider.GetRequiredService<AppDbContext>().Database.ExecuteSqlRawAsync(CampaignOpeningSql, cancellationToken);
        Console.WriteLine($"Post-seed CIF events: {listed} new customers listed in the campaigns of their quarter.");
        return recorded;
    }

    /// <param name="openingSql">Constant query giving the CIFs to credit as <see cref="CifOpening"/> rows.</param>
    internal async Task<int> RecordCifOpeningsAsync(string openingSql, CancellationToken cancellationToken)
    {
        var watch = Stopwatch.StartNew();
        List<CifOpening> openings;
        Guid actor;
        await using (var scope = services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            openings = await db.Database.SqlQueryRaw<CifOpening>(openingSql).ToListAsync(cancellationToken);
            // The CN-HN branch manager decides verifications over the whole branch.
            actor = await db.Accounts.Where(a => a.Employee.EmployeeCode == "NV001").Select(a => a.Id).SingleAsync(cancellationToken);
        }

        var recorded = 0;
        var pending = new List<string>();
        foreach (var opening in openings.Where(o => o.OpenedOn < clock.BusinessDate))
        {
            await using var scope = services.CreateAsyncScope();
            clock.Set(new DateTimeOffset(opening.OpenedOn.ToDateTime(new TimeOnly(16, 0)), SeedClock.VietnamOffset));
            var result = await scope.ServiceProvider.GetRequiredService<ICustomerKpiCreditService>().RecordCifOpeningAsync(
                new RecordCifOpeningRequestDto(opening.Cif, opening.FullName, opening.OpenedOn, opening.EmployeeId,
                    CifEvidenceSource, $"CIF-OPEN-{opening.Cif}"),
                actor,
                cancellationToken);
            if (result.Status == CustomerKpiCreditStatus.Recorded)
            {
                recorded++;
            }
            else
            {
                pending.Add($"{opening.Cif}:{result.Status}:{result.Reason}");
            }
        }

        if (pending.Count > 0)
        {
            throw new InvalidOperationException(
                $"Post-seed CIF events: {pending.Count} not credited ({string.Join(", ", pending.Take(10))}); the seed stops here.");
        }

        Console.WriteLine($"Post-seed CIF events: {recorded} new customers credited in {watch.Elapsed.TotalSeconds:0.0}s.");
        return recorded;
    }

    public const string CifOpeningSql = """
        WITH account AS (
            SELECT upper(trim(it.customer_code)) AS cif, w.customer_name, ap.progress_date, i.employee_id, w.id AS work_id
            FROM work_result_item i
            JOIN verified_work_result v ON v.id = i.verified_work_result_id AND v.status = 'VALID'
            JOIN work_transaction wt ON wt.id = v.work_transaction_id
            JOIN imported_transaction it ON it.id = wt.imported_transaction_id
            JOIN work w ON w.id = wt.work_id AND it.id = md5('seed-sales-imported:' || w.id)::uuid
            JOIN actual_progress ap ON ap.id = i.actual_progress_id AND ap.status = 'VALID'
            JOIN target_assignment t ON t.id = ap.target_assignment_id
            JOIN kpi_definition k ON k.id = t.kpi_definition_id AND k.code = 'KPI_ACC_OPEN'
            JOIN employee e ON e.id = i.employee_id
            JOIN department d ON d.id = e.department_id AND d.code LIKE 'CN-HN%'
            WHERE ap.progress_date BETWEEN DATE '2026-01-01' AND DATE '2026-12-31'
              AND NULLIF(trim(it.customer_code), '') IS NOT NULL
        ), first_account AS (
            SELECT DISTINCT ON (cif) * FROM account ORDER BY cif, progress_date, work_id
        )
        SELECT f.cif AS "Cif", f.customer_name AS "FullName", f.progress_date AS "OpenedOn", f.employee_id AS "EmployeeId"
        FROM first_account f
        -- A CIF met as a campaign lead is not new. A result attached to a campaign (Work not coded TSK-) says nothing about it.
        WHERE NOT EXISTS (SELECT 1 FROM campaign_customer c LEFT JOIN work w ON w.id = c.work_id
                          WHERE upper(trim(c.customer_cif)) = f.cif AND COALESCE(w.code LIKE 'TSK-%', TRUE))
          AND NOT EXISTS (SELECT 1 FROM customer c JOIN customer_kpi_credit k ON k.customer_id = c.id AND k.status = 'RECORDED'
                          WHERE c.cif = f.cif)
        ORDER BY f.progress_date, f.cif
        """;

    /// <summary>
    /// The new customers Trụ sở and Hàng Đậu opened in the last quarter of 2026 are customers of that quarter's campaign,
    /// CLOSED by the RM who holds the credit. It runs after the credits, so it cannot change them. The account opening is
    /// linked as the customer's Work but does not join the campaign: its product is not the campaign's.
    /// </summary>
    private const string CampaignOpeningSql = """
        INSERT INTO campaign_customer (id, business_campaign_id, customer_cif, customer_name, assignee_employee_id, assigned_at,
                                       contact_status, call_answered, closed_work_type_id, work_id, updated_at, updated_by)
        SELECT DISTINCT ON (c.cif) md5('ms-campaign-customer:' || w.code)::uuid, b.id, c.cif, w.customer_name, k.employee_id, w.assigned_at,
               'CLOSED', TRUE, cwt.work_type_id, w.id,
               GREATEST(w.assigned_at, k.progress_date::timestamp AT TIME ZONE 'Asia/Ho_Chi_Minh' + interval '17 hours'), a.id
        FROM customer_kpi_credit k
        JOIN customer c ON c.id = k.customer_id
        JOIN business_campaign b ON b.code IN ('CMP-HN-TS-2026Q4', 'CMP-HN-HD-2026Q4') AND k.progress_date BETWEEN b.start_date AND b.end_date
        JOIN participant p ON p.business_campaign_id = b.id AND p.employee_id = k.employee_id
        JOIN campaign_work_type cwt ON cwt.business_campaign_id = b.id
        JOIN work w ON w.customer_cif = c.cif AND w.assignee_employee_id = k.employee_id AND w.status IN ('VERIFIED', 'DONE')
        JOIN work_type t ON t.id = w.work_type_id AND t.code = 'WT_ACCOUNT_OPEN'
        LEFT JOIN account a ON a.employee_id = k.employee_id
        WHERE k.status = 'RECORDED' AND c.creation_event_source = 'SEED_CORE_CIF'
          AND (w.assigned_at AT TIME ZONE 'Asia/Ho_Chi_Minh')::date BETWEEN b.start_date AND k.progress_date
        ORDER BY c.cif, w.assigned_at, w.id
        ON CONFLICT DO NOTHING
        """;

    private static int Rank(WorkStatus status, string key)
    {
        var rank = Array.IndexOf(Order, status);
        return rank >= 0 ? rank : throw new InvalidOperationException($"Post-seed {key}: Work stopped at {status}; it cannot be replayed.");
    }

    /// <summary>Moves one Work one status forward, in its own scope, at the simulated time of that action.</summary>
    private async Task<(Guid, WorkStatus)> StepAsync(
        Plan plan,
        string marker,
        Actor actor,
        Guid workId,
        WorkStatus status,
        Dictionary<string, Guid> workTypes,
        Dictionary<string, Guid> kpis,
        CancellationToken cancellationToken)
    {
        await using var scope = services.CreateAsyncScope();
        var provider = scope.ServiceProvider;
        var work = provider.GetRequiredService<IWorkService>();
        switch (workId == Guid.Empty ? (WorkStatus?)null : status)
        {
            case null:
                clock.Set(plan.CreateAt!.Value);
                var day = DateOnly.FromDateTime(plan.CreateAt.Value.ToOffset(SeedClock.VietnamOffset).DateTime);
                var created = await work.CreateWorkAsync(
                    new CreateWorkRequestDto(
                        plan.Title,
                        workTypes[plan.WorkTypeCode],
                        actor.EmployeeId,
                        PlannedStartDate: day,
                        PlannedEndDate: day,
                        Description: $"{marker} {plan.Title}"),
                    actor.DeptManagerAccountId,
                    cancellationToken);
                return (created.Id, WorkStatus.New);
            case WorkStatus.New:
                clock.Set(plan.StartAt!.Value);
                await work.ChangeStatusAsync(workId, actor.AccountId, new WorkStatusDto { Status = "IN_PROGRESS" }, cancellationToken);
                return (workId, WorkStatus.InProgress);
            case WorkStatus.InProgress:
                clock.Set(plan.SubmitAt!.Value);
                var submitted = await provider.GetRequiredService<IResultSubmissionService>().CreateSubmissionAsync(
                    workId,
                    actor.AccountId,
                    new CreateWorkSubmissionRequestDto
                    {
                        MetricItems = plan.Metrics.Select(m => new SubmissionMetricInputDto(kpis[m.KpiCode], m.Value, null)).ToList(),
                        // P3R-01: the evidenced event is the day the RM reports it, never the approval day.
                        EvidenceDate = EvidenceDay(plan),
                        // A result needs a code or a file; the code is only shown on the dossier.
                        TransactionCode = $"SEED-{workId:N}",
                        TransactionAmount = plan.Metrics[0].Value,
                    },
                    cancellationToken);

                // ResultSubmissionService stamps SubmittedAt with DateTimeOffset.UtcNow instead of its TimeProvider; put
                // the submission at its simulated moment (repeated before verification in case a run stopped in between).
                await SetSubmittedAtAsync(provider, submitted.SubmissionId, plan.SubmitAt.Value, cancellationToken);
                return (workId, WorkStatus.Submitted);
            case WorkStatus.Submitted:
                var submissionId = await provider.GetRequiredService<AppDbContext>().ResultSubmissions
                    .Where(s => s.WorkId == workId && s.Status == SubmissionStatus.Submitted)
                    .Select(s => s.Id)
                    .SingleAsync(cancellationToken);
                await SetSubmittedAtAsync(provider, submissionId, plan.SubmitAt!.Value, cancellationToken);
                // A submission saved before evidence dates existed gets its evidence day before approval.
                await provider.GetRequiredService<AppDbContext>().ResultSubmissions
                    .Where(x => x.Id == submissionId && x.EvidenceDate == null)
                    .ExecuteUpdateAsync(x => x.SetProperty(r => r.EvidenceDate, EvidenceDay(plan)), cancellationToken);

                clock.Set(plan.VerifyAt!.Value);
                await provider.GetRequiredService<IVerificationService>().SubmitDecisionAsync(
                    submissionId,
                    actor.DeptManagerAccountId,
                    new SubmitVerificationDecisionDto { Decision = "APPROVED" },
                    cancellationToken);
                return (workId, WorkStatus.Verified);
            case WorkStatus.Verified:
                clock.Set(plan.DoneAt!.Value);
                await work.ChangeStatusAsync(workId, actor.ManagerAccountId, new WorkStatusDto { Status = "DONE" }, cancellationToken);
                return (workId, WorkStatus.Done);
            default:
                throw new InvalidOperationException($"Post-seed {plan.Key}: Work stopped at {status}; it cannot be replayed.");
        }
    }

    private static DateOnly EvidenceDay(Plan plan) =>
        DateOnly.FromDateTime(plan.SubmitAt!.Value.ToOffset(SeedClock.VietnamOffset).DateTime);

    private static Task<int> SetSubmittedAtAsync(IServiceProvider provider, Guid submissionId, DateTimeOffset at, CancellationToken cancellationToken)
    {
        var utc = at.ToUniversalTime();
        return provider.GetRequiredService<AppDbContext>().ResultSubmissions
            .Where(s => s.Id == submissionId)
            .ExecuteUpdateAsync(s => s.SetProperty(x => x.SubmittedAt, utc), cancellationToken);
    }

    /// <summary>
    /// Active employees with an account, the account of their direct manager (completes Work) and of the nearest
    /// DEPT_MANAGER in their department or above (creates and verifies Work).
    /// </summary>
    private const string RosterSql = """
        SELECT e.employee_code AS "EmployeeCode", e.id AS "EmployeeId", a.id AS "AccountId",
               dm.account_id AS "DeptManagerAccountId", ma.id AS "ManagerAccountId"
        FROM employee e
        JOIN account a ON a.employee_id = e.id
        JOIN account ma ON ma.employee_id = e.manager_id
        CROSS JOIN LATERAL (
            WITH RECURSIVE up AS (
                SELECT d.id, d.parent_department_id, 0 AS depth FROM department d WHERE d.id = e.department_id
                UNION ALL
                SELECT p.id, p.parent_department_id, up.depth + 1 FROM department p JOIN up ON p.id = up.parent_department_id)
            SELECT ma2.id AS account_id
            FROM up
            JOIN employee m ON m.department_id = up.id AND m.status = 'ACTIVE' AND m.id <> e.id
            JOIN account ma2 ON ma2.employee_id = m.id
            JOIN user_role ur ON ur.account_id = ma2.id
            JOIN role r ON r.id = ur.role_id AND r.code = 'DEPT_MANAGER'
            ORDER BY up.depth, m.employee_code
            LIMIT 1) dm
        WHERE e.status = 'ACTIVE'
        """;
}
