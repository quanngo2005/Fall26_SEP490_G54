using System.Diagnostics;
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
