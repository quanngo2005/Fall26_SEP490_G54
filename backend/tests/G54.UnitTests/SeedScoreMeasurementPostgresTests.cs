#if SEED_MEASURE
// Opt-in measuring tool, not part of the default test set (2.7): it has no assertions, so it is built and run only
// with -p:DefineConstants=SEED_MEASURE.
//
// Command: dotnet test backend/tests/G54.UnitTests -p:DefineConstants=SEED_MEASURE --filter "FullyQualifiedName~SeedScoreMeasurementPostgresTests"
// Inputs: G54_TEST_POSTGRES (dedicated test PostgreSQL admin connection, via OperationalSeedDatabaseFixture) and
//         G54_SEED_MEASURE_OUT (output file path; the test is a no-op when this is not set).
// Output: the file at G54_SEED_MEASURE_OUT, a line-per-row table of the 2026 scoring run.
using G54.BLL.Common;
using G54.BLL.Common.Workflow;
using G54.BLL.Services;
using G54.DAL;
using G54.DAL.Entities;
using G54.DbMigrator.PostSeed;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace G54.UnitTests;

/// <summary>
/// 5E measurement tool (opt-in): scores the 17 periods of 2026 on a fresh demo seed with the real
/// <see cref="IPerformanceScoreCalculator"/>, reads only and stores nothing, and writes the table to the file named by
/// <c>G54_SEED_MEASURE_OUT</c>. Does nothing when that variable is not set.
/// </summary>
[Trait("CiPart", "Seed")]
public sealed class SeedScoreMeasurementPostgresTests(OperationalSeedDatabaseFixture fixture) : IClassFixture<OperationalSeedDatabaseFixture>
{
    private static readonly string[] WatchedCodes = ["NV046-SO", "NV047-SO"];

    [PostgresFact]
    public async Task Measure2026Scores()
    {
        if (Environment.GetEnvironmentVariable("G54_SEED_MEASURE_OUT") is not { Length: > 0 } outPath)
        {
            return;
        }

        await using var provider = PostSeedHost.Build(fixture.ConnectionString, new SeedDataOptions(false), services => services.UseFixtureEfServices());
        await using var scope = provider.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var calculator = scope.ServiceProvider.GetRequiredService<IPerformanceScoreCalculator>();
        var watch = System.Diagnostics.Stopwatch.StartNew();
        var lines = new List<string>();
        void Line(FormattableString text) => lines.Add(FormattableString.Invariant(text));

        var branch = await db.Departments.AsNoTracking().SingleAsync(d => d.Code == "CN-HN");
        var departments = await db.Departments.AsNoTracking().ToListAsync();
        var subtree = new HashSet<Guid> { branch.Id };
        for (var grew = true; grew;)
        {
            grew = false;
            foreach (var d in departments.Where(d => d.ParentDepartmentId is { } p && subtree.Contains(p) && !subtree.Contains(d.Id)))
            {
                grew = subtree.Add(d.Id);
            }
        }

        var tiers = await db.RankingTierThresholds.AsNoTracking().OrderBy(t => t.RankOrder).ToListAsync();
        var downgrade = await db.Downgrades.AsNoTracking().FirstAsync();
        var criteria = await EvaluationSettingsService.LoadCriteriaAsync(db, CancellationToken.None);
        var tierConfig = new DowngradeConfiguration(tiers, downgrade.TriggerSeverity, downgrade.CapTierCode, criteria);
        var policies = await db.RankingPolicies.AsNoTracking().OrderBy(p => p.Code)
            .Select(p => p.Code + " v" + p.Version + (p.IsActive ? " active" : " inactive") + (p.EvaluationPeriodId == null ? "" : " period-bound")).ToListAsync();
        Line($"ranking_policy: {(policies.Count == 0 ? "(none)" : string.Join(", ", policies))}");
        lines.Add("tier below = TierDeterminer (score thresholds + criteria + risk downgrade), the legacy path of EvaluationService when no ranking policy is active.");

        var watched = await db.Employees.AsNoTracking().Include(e => e.JobPosition).Include(e => e.Department)
            .Where(e => WatchedCodes.Contains(e.EmployeeCode)).ToListAsync();
        foreach (var e in watched)
        {
            Line($"{e.EmployeeCode}: hire {e.HireDate:yyyy-MM-dd}, status {e.Status}, position {e.JobPosition.Code}, dept {e.Department.Code}");
        }

        var periods = await db.EvaluationPeriods.AsNoTracking()
            .Where(p => p.StartDate.Year == 2026 && p.EndDate.Year == 2026 && (p.PeriodType == PeriodType.Month || p.PeriodType == PeriodType.Quarter || p.PeriodType == PeriodType.Year))
            .OrderBy(p => p.EndDate).ThenByDescending(p => p.StartDate).ToListAsync();

        foreach (var period in periods)
        {
            var employees = await db.Employees.AsNoTracking()
                .Where(e => subtree.Contains(e.DepartmentId))
                .InEvaluationOf(period, db)
                .ToListAsync();
            var profiles = (await db.EvaluationProfiles.AsNoTracking()
                    .Include(p => p.EvaluationProfileItems).ThenInclude(i => i.KpiDefinition).ThenInclude(k => k!.KpiGroup)
                    .UsableFor(period).ToListAsync())
                .LatestByPosition();
            var subjects = employees.Where(e => profiles.ContainsKey(e.JobPositionId))
                .Select(e => new PerformanceScoreSubject(e.Id, e.DepartmentId, profiles[e.JobPositionId], new Dictionary<Guid, G54.BLL.Dtos.Evaluation.QualitativeScoreInputDto>()))
                .ToList();
            var results = await calculator.CalculateAsync(subjects, period);
            var codes = employees.ToDictionary(e => e.Id, e => e.EmployeeCode);

            var scored = results.Values.Where(r => r.TotalScore.HasValue).ToList();
            var blocked = results.Values.Where(r => !r.TotalScore.HasValue).ToList();
            Line($"");
            Line($"## {period.Code} ({period.PeriodType}, {period.Status}) roster {employees.Count}, no usable profile {employees.Count - subjects.Count}, total {scored.Count}, blocked {blocked.Count}, publishable {(blocked.Count == 0 ? "yes" : "no")}, publishable by hire date {(blocked.All(r => employees.First(e => e.Id == r.EmployeeId).HireDate > period.EndDate) ? "yes" : "no")}");
            foreach (var group in employees.Where(e => !profiles.ContainsKey(e.JobPositionId)).GroupBy(e => e.JobPositionId))
            {
                Line($"  no profile: position {group.Key} -> {string.Join(",", group.Select(e => e.EmployeeCode).Order())}");
            }

            foreach (var g in subjects.GroupBy(s => $"{s.Profile.Code} v{s.Profile.Version}"))
            {
                Line($"  profile {g.Key}: {g.Count()} people");
            }

            var kpiStatuses = results.Values
                .SelectMany(r => r.Groups.SelectMany(g => g.Kpis.Select(k => (k.Code, k.Status))))
                .GroupBy(x => x.Code)
                .Select(g => $"{g.Key}[{string.Join(" ", g.GroupBy(x => x.Status).Select(s => $"{s.Key}={s.Count()}"))}]");
            Line($"  kpi status: {string.Join(" ", kpiStatuses)}");
            foreach (var g in blocked.GroupBy(r => string.Join(",", r.Blockers.Select(b => b.KpiCode ?? b.Code).Distinct().Order())))
            {
                Line($"  blocked [{g.Key}]: {string.Join(",", g.Select(r => codes[r.EmployeeId]).Order())}");
            }

            foreach (var r in results.Values.Where(r => codes[r.EmployeeId] is "NV032" or "NV046-SO"))
            {
                Line($"  detail {codes[r.EmployeeId]}: weighted {r.WeightedScore:0.####} penalty {r.RiskPenalty:0.####} total {r.TotalScore:0.####}");
                foreach (var g in r.Groups)
                {
                    Line($"    {g.Name} w{g.WeightPercent:0.##} score {g.Score:0.####} qual {g.IsQualitative}: {string.Join(" ", g.Kpis.Select(k => $"{k.Code}:{k.Status}:T{k.TargetValue:0.##}/A{k.ActualValue:0.##}/{k.ComponentScore:0.####}"))}");
                }
            }

            foreach (var g in results.Values.SelectMany(r => r.Blockers.Where(b => b.KpiCode is null).Select(b => $"{b.Code} {b.GroupName}")).GroupBy(x => x))
            {
                Line($"  {g.Key}: {g.Count()} people");
            }

            var tierCounts = scored
                .Select(r => TierDeterminer.DetermineTier(r.TotalScore!.Value, r.RiskEvents, tierConfig, Metrics(r)))
                .GroupBy(t => t).OrderBy(g => tiers.FindIndex(t => t.TierCode == g.Key))
                .Select(g => $"{g.Key}={g.Count()}");
            Line($"  tiers: {string.Join(" ", tierCounts)}");
            if (period.Code == "2026-10")
            {
                // 1STAR before/after (estimate): the calculator's KPI_1STAR_RATE against the matrix rate 100 * one-star /
                // ratings, scored with the same formula (lower is better, capped at 100) and carried into the group and the
                // total through the item and group weights.
                var star = await db.KpiDefinitions.AsNoTracking().SingleAsync(k => k.Code == "KPI_1STAR_RATE");
                var standard = new SystemParametersOptions().EvalStandardKpiPoints;
                foreach (var code in new[] { "NV003", "NV010", "NV020", "NV028", "NV032" })
                {
                    var employee = employees.FirstOrDefault(e => e.EmployeeCode == code);
                    if (employee is null || !results.TryGetValue(employee.Id, out var r))
                    {
                        Line($"  1STAR {code}: not scored");
                        continue;
                    }

                    var group = r.Groups.FirstOrDefault(g => g.Kpis.Any(k => k.KpiDefinitionId == star.Id));
                    var kpi = group?.Kpis.First(k => k.KpiDefinitionId == star.Id);
                    var ratings = await db.ServiceRatings.AsNoTracking()
                        .Where(s => s.EmployeeId == employee.Id && s.RatingDate >= period.StartDate && s.RatingDate <= period.EndDate)
                        .Select(s => s.Score).ToListAsync();
                    if (group is null || kpi is null || ratings.Count == 0 || kpi.TargetValue is not { } target)
                    {
                        Line($"  1STAR {code}: ratings {ratings.Count}, no scored KPI_1STAR_RATE");
                        continue;
                    }

                    var rate = Math.Round(100m * ratings.Count(s => s == 1) / ratings.Count, 4, MidpointRounding.ToEven);
                    var applied = Math.Clamp(PerformanceScoreFormula.AchievementPercent(star.Direction, rate, target), 0m, 100m);
                    var after = standard * applied / 100m;
                    var itemWeights = group.Kpis.Sum(k => k.ItemWeightPercent);
                    var delta = itemWeights == 0m ? 0m : (after - (kpi.ComponentScore ?? 0m)) * kpi.ItemWeightPercent / itemWeights * group.WeightPercent / 100m;
                    Line($"  1STAR {code}: ratings {ratings.Count} one-star {ratings.Count(s => s == 1)} target {target:0.####} | before actual {kpi.ActualValue:0.####} points {kpi.ComponentScore:0.####} total {r.TotalScore:0.####} | after actual {rate:0.####} points {after:0.####} total ~{r.TotalScore + delta:0.####} (estimate)");
                }
            }

            Line($"  totals: {string.Join(" ", scored.OrderBy(r => codes[r.EmployeeId]).Select(r => $"{codes[r.EmployeeId]}={r.TotalScore:0.##}"))}");

            foreach (var e in employees.Where(e => WatchedCodes.Contains(e.EmployeeCode)))
            {
                var line = results.TryGetValue(e.Id, out var r)
                    ? r.TotalScore is { } t ? $"total {t:0.##}" : $"blocked by {string.Join(", ", r.Blockers.Select(b => b.KpiCode ?? b.Code))}"
                    : "not scored (no profile)";
                var targets = await db.TargetAssignments.CountAsync(t => t.EmployeeId == e.Id && t.EvaluationPeriodId == period.Id && t.Status == TargetAssignmentStatus.Active);
                Line($"  {e.EmployeeCode}: {line}; active targets {targets}");
            }
        }

        lines.Add("");
        lines.Add("## Q1 2026-07..09: month targets of the CN-HN RMs that are not ACTIVE (employee, unit, status, count, effective_from)");
        await Sql("""
            SELECT e.employee_code || ' ' || d.code || ' ' || p.code || ' ' || t.status || ' x' || count(*) || ' from ' || min(t.effective_from)
            FROM target_assignment t JOIN employee e ON e.id = t.employee_id JOIN department d ON d.id = e.department_id
            JOIN evaluation_period p ON p.id = t.evaluation_period_id
            WHERE p.code IN ('2026-07', '2026-08', '2026-09') AND t.status <> 'ACTIVE' AND d.code LIKE 'CN-HN%'
            GROUP BY e.employee_code, d.code, p.code, t.status ORDER BY 1
            """);
        lines.Add("## Q1 status of the same RMs' quarter targets in 2026-Q3, and the evaluations 09a wrote for the months");
        await Sql("""
            SELECT p.code || ' ' || t.status || ' x' || count(*) || ' (' || count(DISTINCT t.employee_id) || ' RM)'
            FROM target_assignment t JOIN evaluation_period p ON p.id = t.evaluation_period_id
            WHERE p.code = '2026-Q3' AND t.employee_id IN (
                SELECT employee_id FROM target_assignment x JOIN evaluation_period xp ON xp.id = x.evaluation_period_id
                WHERE xp.code = '2026-07' AND x.status = 'DRAFT')
            GROUP BY p.code, t.status
            UNION ALL
            SELECT 'evaluation ' || p.code || ' ' || v.status || ' x' || count(*) || ', contributions on DRAFT targets ' ||
                   (SELECT count(*) FROM performance_contribution c JOIN actual_progress a ON a.id = c.actual_progress_id
                    JOIN target_assignment t ON t.id = a.target_assignment_id
                    WHERE c.performance_evaluation_id = ANY (array_agg(v.id)) AND t.status = 'DRAFT')
            FROM performance_evaluation v JOIN evaluation_period p ON p.id = v.evaluation_period_id
            WHERE p.code IN ('2026-07', '2026-08', '2026-09') AND v.employee_id IN (
                SELECT employee_id FROM target_assignment x JOIN evaluation_period xp ON xp.id = x.evaluation_period_id
                WHERE xp.code = '2026-07' AND x.status = 'DRAFT')
            GROUP BY p.code, v.status ORDER BY 1
            """);
        lines.Add("## Q2 COMPLAINT / RISK_SEVERE Actual rows per 2026 month (rows, sum, RMs)");
        await Sql("""
            SELECT k.code || ' ' || to_char(a.progress_date, 'YYYY-MM') || ' rows ' || count(*) || ' sum ' || sum(a.value) || ' rm ' || count(DISTINCT t.employee_id)
            FROM actual_progress a JOIN target_assignment t ON t.id = a.target_assignment_id JOIN kpi_definition k ON k.id = t.kpi_definition_id
            WHERE k.code IN ('KPI_COMPLAINT', 'KPI_RISK_SEVERE') AND a.progress_date BETWEEN DATE '2026-01-01' AND DATE '2026-12-31' AND a.status = 'VALID'
            GROUP BY k.code, to_char(a.progress_date, 'YYYY-MM') ORDER BY 1
            """);
        lines.Add("## Q3 NV046-SO / NV047-SO targets in 2026 (own), and the unit-level targets their unit falls back to");
        await Sql("""
            SELECT e.employee_code || ' own ' || p.period_type || ' ' || p.code || ' ' || t.status || ' ' || string_agg(k.code, ',' ORDER BY k.code)
            FROM target_assignment t JOIN employee e ON e.id = t.employee_id JOIN evaluation_period p ON p.id = t.evaluation_period_id
            JOIN kpi_definition k ON k.id = t.kpi_definition_id
            WHERE e.employee_code IN ('NV046-SO', 'NV047-SO') AND p.start_date >= DATE '2026-01-01' AND p.end_date <= DATE '2026-12-31'
            GROUP BY e.employee_code, p.period_type, p.code, t.status
            UNION ALL
            SELECT 'unit ' || d.code || ' ' || p.period_type || ' ' || t.status || ' x' || count(*) || ' periods ' || count(DISTINCT p.id)
            FROM target_assignment t JOIN department d ON d.id = t.department_id JOIN evaluation_period p ON p.id = t.evaluation_period_id
            WHERE t.employee_id IS NULL AND d.code = 'CN-HN-TS-T1' AND p.start_date >= DATE '2026-01-01' AND p.end_date <= DATE '2026-12-31'
              AND p.period_type IN ('MONTH', 'QUARTER', 'YEAR')
            GROUP BY d.code, p.period_type, t.status ORDER BY 1
            """);
        lines.Add("## Q2b 2026 HIGH/CRITICAL risk events and the RISK_SEVERE Actual of the same employee and month");
        await Sql("""
            SELECT e.employee_code || ' ' || p.code || ' ' || r.code || ' ' || r.severity || ' ' || r.status
                   || ' RISK_SEVERE ' || coalesce((SELECT sum(a.value)::text FROM actual_progress a
                       JOIN target_assignment t ON t.id = a.target_assignment_id JOIN kpi_definition k ON k.id = t.kpi_definition_id
                       WHERE k.code = 'KPI_RISK_SEVERE' AND t.employee_id = r.employee_id AND t.evaluation_period_id = p.id
                         AND a.status = 'VALID'), 'no row')
            FROM risk_event r JOIN employee e ON e.id = r.employee_id
            JOIN evaluation_period p ON p.period_type = 'MONTH'
             AND (r.occurred_at AT TIME ZONE 'Asia/Ho_Chi_Minh')::date BETWEEN p.start_date AND p.end_date
            WHERE r.severity IN ('HIGH', 'CRITICAL') AND p.code LIKE '2026-%'
            ORDER BY 1
            """);
        lines.Add("");
        lines.Add("## Stored 2026 evaluations after the post-seed lifecycle (period, lock state, evaluations, with total, tiers stored by the service, published, unpublished at lock, lock block size)");
        await Sql("""
            SELECT p.code || ' ' || p.status
                   || ' evaluations ' || count(pe.id) || ' with_total ' || count(pe.total_score)
                   || ' final ' || count(*) FILTER (WHERE pe.status = 'FINAL')
                   || ' tiers [' || COALESCE((SELECT string_agg(x.tier || '=' || x.n, ' ' ORDER BY x.tier) FROM (
                        SELECT COALESCE(v.final_tier, '-') AS tier, count(*) AS n FROM performance_evaluation v
                        WHERE v.evaluation_period_id = p.id GROUP BY 1) x), '') || ']'
                   || ' published ' || count(*) FILTER (WHERE pe.snapshot_json::jsonb ->> 'Kind' = 'PUBLISHED')
                   || ' unpublished_at_lock ' || count(*) FILTER (WHERE pe.snapshot_json::jsonb ->> 'Kind' = 'UNPUBLISHED_AT_LOCK')
                   || ' lock_names ' || COALESCE(jsonb_array_length(p.ranking_policy_snapshot_json::jsonb -> 'lock' -> 'unpublishedEmployeeCodes')::text, '-')
                   || ' locked_at ' || COALESCE(p.ranking_policy_snapshot_json::jsonb -> 'lock' ->> 'lockedAt', '-')
            FROM evaluation_period p
            LEFT JOIN performance_evaluation pe ON pe.evaluation_period_id = p.id
            WHERE p.period_type IN ('MONTH', 'QUARTER', 'YEAR')
              AND ((p.start_date >= DATE '2026-01-01' AND p.end_date <= DATE '2026-12-31') OR p.code = '2027-01')
            GROUP BY p.id
            ORDER BY p.end_date, p.start_date DESC
            """);
        lines.Add("## Stored system tier (the RankingRuleEngine tier the board proposed, frozen in the snapshot) per period");
        await Sql("""
            SELECT x.code || ' system [' || string_agg(x.tier || '=' || x.n, ' ' ORDER BY x.tier) || ']'
            FROM (SELECT p.code, p.end_date, p.start_date, COALESCE(v.snapshot_json::jsonb ->> 'SystemTier', '-') AS tier, count(*) AS n
                  FROM evaluation_period p JOIN performance_evaluation v ON v.evaluation_period_id = p.id
                  WHERE p.start_date >= DATE '2026-01-01' AND p.end_date <= DATE '2026-12-31' AND p.period_type IN ('MONTH', 'QUARTER', 'YEAR')
                  GROUP BY 1, 2, 3, 4) x
            GROUP BY x.code, x.end_date, x.start_date
            ORDER BY x.end_date, x.start_date DESC
            """);
        Line($"elapsed (scoring + queries, after the seed): {watch.Elapsed:mm\\:ss}");

        await File.WriteAllLinesAsync(outPath, lines);

        async Task Sql(string sql)
        {
            try
            {
                foreach (var row in await db.Database.SqlQueryRaw<string>("SELECT q.v AS \"Value\" FROM (" + sql + ") AS q(v)").ToListAsync())
                {
                    lines.Add("  " + row);
                }
            }
            catch (Npgsql.PostgresException error)
            {
                lines.Add("  query failed: " + error.MessageText);
            }
        }
    }

    private static TierMetrics Metrics(PerformanceScoreResult r)
    {
        var (business, service, operations) = r.ComponentScores();
        return new TierMetrics(r.TotalScore, business ?? r.TotalScore, service ?? r.TotalScore, operations ?? r.TotalScore,
            r.RiskEvents.Count(RiskEventRules.IsCounted));
    }
}
#endif
