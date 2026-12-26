using G54.DAL;
using Microsoft.EntityFrameworkCore;

namespace G54.DbMigrator.PostSeed;

/// <summary>
/// Plans the demo-month Work that File 07 hands to the services (key [MS-POST:demo:&lt;code&gt;]): start one hour after
/// assignment, submit 1-3 working days later, verify the next working day, complete 0-2 working days later. Only the
/// steps before 00:00 of the business date are planned, so the month ends with Work in progress, submitted, verified
/// and done. Values follow Spec 06 (deposit size bands, direct-credit products, insurance premium) and are drawn from a
/// stable hash of the Work code and the random seed.
/// </summary>
public static class DemoMonthPlanner
{
    public sealed record Row(string Code, string EmployeeCode, string WorkTypeCode, DateTimeOffset AssignedAt, string Title,
        string KpiCode, string Basis);

    public static async Task<IReadOnlyList<PostSeedRunner.Plan>> PlansAsync(AppDbContext db, SeedClock clock, SeedDataOptions options)
    {
        var rows = await db.Database.SqlQueryRaw<Row>("""
            SELECT w.code AS "Code", e.employee_code AS "EmployeeCode", wt.code AS "WorkTypeCode",
                   w.assigned_at AS "AssignedAt", w.title AS "Title", k.code AS "KpiCode", k.conversion_basis::text AS "Basis"
            FROM work w
            JOIN employee e ON e.id = w.assignee_employee_id
            JOIN work_type wt ON wt.id = w.work_type_id
            JOIN work_type_kpi m ON m.work_type_id = wt.id
                AND m.effective_from <= (w.assigned_at AT TIME ZONE 'Asia/Ho_Chi_Minh')::date
                AND (m.effective_to IS NULL OR m.effective_to >= (w.assigned_at AT TIME ZONE 'Asia/Ho_Chi_Minh')::date)
            JOIN kpi_definition k ON k.id = m.kpi_definition_id
            WHERE w.description LIKE '[MS-POST:demo:%'
            ORDER BY w.code, k.code
            """).ToListAsync();

        var plans = new List<PostSeedRunner.Plan>();
        foreach (var work in rows.GroupBy(r => r.Code))
        {
            var first = work.First();
            var hash = Hash($"{options.RandomSeed}:{first.Code}");
            var assigned = first.AssignedAt.ToOffset(SeedClock.VietnamOffset);

            var start = assigned.AddHours(1);
            var submit = At(NextWorkingDay(DateOnly.FromDateTime(start.DateTime), 1 + (int)(hash % 3)), 14, (int)(hash >> 8) % 150);
            var verify = At(NextWorkingDay(DateOnly.FromDateTime(submit.DateTime), 1), 9, 30 + ((int)(hash >> 12) % 180));
            // Completed the same day (40%), one working day later (40%) or two (20%).
            var doneAfter = ((hash >> 16) % 10) switch { < 4 => 0, < 8 => 1, _ => 2 };
            var done = doneAfter == 0
                ? verify.AddMinutes(20)
                : At(NextWorkingDay(DateOnly.FromDateTime(verify.DateTime), doneAfter), 9, (int)(hash >> 18) % 60);

            DateTimeOffset? Keep(DateTimeOffset moment, bool previousKept) => previousKept && moment < clock.Cutoff ? moment : null;
            var startAt = Keep(start, true);
            var submitAt = Keep(submit, startAt is not null);
            var verifyAt = Keep(verify, submitAt is not null);
            var doneAt = Keep(done, verifyAt is not null);

            var metrics = work
                .Select(r => new PostSeedRunner.Metric(r.KpiCode, r.Basis == "AMOUNT" ? Amount(r.KpiCode, hash) : 1m))
                .ToList();
            plans.Add(new PostSeedRunner.Plan(
                $"demo:{first.Code}", first.EmployeeCode, first.WorkTypeCode, metrics, first.Title,
                null, startAt, submitAt, verifyAt, doneAt));
        }

        return plans;
    }

    /// <summary>Recognised amount in VND for one Work, by KPI (Spec 06).</summary>
    private static decimal Amount(string kpiCode, uint hash)
    {
        var u = (hash >> 20) % 1000;
        var v = (hash * 31 % 1000) / 1000m;
        decimal Between(decimal lo, decimal hi, decimal step) => Math.Max(step, Math.Round((lo + ((hi - lo) * v)) / step) * step);
        const decimal Million = 1_000_000m;
        return kpiCode switch
        {
            // Spec 6.1 deposit bands (triệu): 20/35/25/12/6/2% of accounts, about 250 triệu on average.
            "KPI_TERM_DEP" or "KPI_CASA" => u switch
            {
                < 200 => Between(10, 50, 1),
                < 550 => Between(50, 150, 1),
                < 800 => Between(150, 300, 1),
                < 920 => Between(300, 700, 1),
                < 980 => Between(700, 1500, 1),
                _ => Between(1500, 3000, 1),
            } * Million,
            // Spec 6.2 direct credit by disbursement count (84/504/84/168/336), min + up to twice (avg - min).
            "KPI_DIRECT_LOAN_DISB" => (u * 1176 / 1000) switch
            {
                < 84 => Between(300, 2700, 10),
                < 588 => Between(50, 950, 10),
                < 672 => Between(100, 900, 10),
                < 840 => Between(50, 550, 10),
                _ => Between(10, 190, 10),
            } * Million,
            // 1,344 tỷ premium / 168 contracts = 8 triệu per contract.
            "KPI_INSURANCE" => Between(3, 13, 1) * Million,
            "KPI_FX_FEE" => Between(0.5m, 3, 0.1m) * Million,
            _ => throw new InvalidOperationException($"Post-seed has no amount rule for {kpiCode}."),
        };
    }

    internal static DateTimeOffset At(DateOnly day, int hour, int minutes) =>
        new DateTimeOffset(day.ToDateTime(new TimeOnly(hour, 0)), SeedClock.VietnamOffset).AddMinutes(minutes);

    internal static DateOnly NextWorkingDay(DateOnly day, int workingDays)
    {
        while (workingDays > 0)
        {
            day = day.AddDays(1);
            if (day.DayOfWeek is not DayOfWeek.Saturday and not DayOfWeek.Sunday)
            {
                workingDays--;
            }
        }

        return day;
    }

    /// <summary>FNV-1a over the UTF-16 code units.</summary>
    internal static uint Hash(string value)
    {
        var hash = 2166136261u;
        foreach (var c in value)
        {
            hash = (hash ^ c) * 16777619u;
        }

        return hash;
    }
}
