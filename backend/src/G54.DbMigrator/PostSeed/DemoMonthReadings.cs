using G54.BLL.Dtos.CampaignCustomer;
using G54.BLL.Services;
using G54.DAL;
using G54.DAL.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace G54.DbMigrator.PostSeed;

/// <summary>
/// The January 2027 readings that depend on the demo-month Work (P6Z-05): campaign customers closed by their RM with a
/// transaction code, the Core Banking file that matches those codes and confirms how far the branch is covered, the
/// openings of the new customers, then the readings counted from the stored rows: card activation, products per customer,
/// lead conversion and the loan balance of the last closed day. Nothing here sets a Risk, a forecast or a score, and a
/// rerun adds nothing.
/// </summary>
public sealed class DemoMonthReadings(IServiceProvider services, SeedClock clock, SeedDataOptions options, PostSeedRunner runner)
{
    private static readonly DateOnly MonthEnd = new(2027, 1, 31);

    public sealed record Lead(Guid CampaignId, Guid CustomerId, Guid AccountId, string CampaignCode, string Cif, DateTimeOffset MetAt);

    public async Task RunAsync(CancellationToken cancellationToken = default)
    {
        // The last day already over; the first working day of the month must be one of them.
        var closedDay = clock.BusinessDate.AddDays(-1);
        if (closedDay < new DateOnly(2027, 1, 4))
        {
            return;
        }

        // A month that ended before the business date is locked with its readings; only the running month is written.
        await using (var scope = services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            if (!await db.EvaluationPeriods.AnyAsync(
                    p => p.Code == "2027-01" && (p.Status == PeriodStatus.Open || p.Status == PeriodStatus.InReview), cancellationToken))
            {
                return;
            }
        }

        var closed = await CloseLeadsAsync(cancellationToken);
        var matched = await ImportTransactionsAsync(cancellationToken);
        var opened = await runner.RecordCifOpeningsAsync(JanuaryOpeningSql, cancellationToken);
        await using var readings = services.CreateAsyncScope();
        // sql-reviewed: compile-time constant SQL, the reading day is a parameter
        var rows = await readings.ServiceProvider.GetRequiredService<AppDbContext>().Database.ExecuteSqlRawAsync(
            ReadingSql, [closedDay < MonthEnd ? closedDay : MonthEnd, options.RandomSeed.ToString(System.Globalization.CultureInfo.InvariantCulture)], cancellationToken);
        Console.WriteLine($"Post-seed January 2027: {closed} leads closed, {matched} transactions matched, {opened} new customers, {rows} readings.");
    }

    /// <summary>Three of five customers met agree and are closed at 10:00 of the next working day by their RM.</summary>
    private async Task<int> CloseLeadsAsync(CancellationToken cancellationToken)
    {
        List<Lead> leads;
        await using (var scope = services.CreateAsyncScope())
        {
            leads = await scope.ServiceProvider.GetRequiredService<AppDbContext>().Database
                .SqlQueryRaw<Lead>(LeadSql).ToListAsync(cancellationToken);
        }

        var count = 0;
        foreach (var lead in leads.Where(l => DemoMonthPlanner.Hash($"{options.RandomSeed}:close:{l.CampaignCode}:{l.Cif}") % 100 < 60))
        {
            var metDay = DateOnly.FromDateTime(lead.MetAt.ToOffset(SeedClock.VietnamOffset).DateTime);
            var closeAt = DemoMonthPlanner.At(DemoMonthPlanner.NextWorkingDay(metDay, 1), 10, 0);
            if (closeAt >= ImportedAt)
            {
                continue;
            }

            clock.Set(closeAt);
            var transactionCode = $"TX-TSK-{lead.CampaignCode}-{closeAt:yyyyMMdd}-{lead.Cif}";
            await using var scope = services.CreateAsyncScope();
            await scope.ServiceProvider.GetRequiredService<IMyCampaignService>().UpdateContactAsync(
                lead.CampaignId, lead.CustomerId, lead.AccountId,
                new UpdateCampaignCustomerContactRequestDto("CLOSED", null, null, null, [transactionCode]), cancellationToken);
            count++;
        }

        return count;
    }

    /// <summary>16:00 of the last day before the business date, when the January file arrives.</summary>
    private DateTimeOffset ImportedAt => clock.Cutoff.AddHours(-8);

    private async Task<int> ImportTransactionsAsync(CancellationToken cancellationToken)
    {
        clock.Set(ImportedAt);
        await using var scope = services.CreateAsyncScope();
        // The import screen accepts no coverage of the current day, so the file confirms the day before it arrives.
        var completeThrough = clock.BusinessDate.AddDays(-2) < MonthEnd ? clock.BusinessDate.AddDays(-2) : MonthEnd;
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        // sql-reviewed: compile-time constant SQL, both dates are parameters
        await db.Database.ExecuteSqlRawAsync(ImportSql, [ImportedAt.ToUniversalTime(), completeThrough], cancellationToken);
        var batch = await db.ImportBatches.Where(b => b.FileName == BatchFile).Select(b => (Guid?)b.Id).SingleOrDefaultAsync(cancellationToken);
        if (batch is null)
        {
            return 0;
        }

        var summary = await scope.ServiceProvider.GetRequiredService<IWorkTransactionService>().ReconcileBatchAsync(batch.Value, cancellationToken);
        if (summary.NotMatched + summary.InReview > 0)
        {
            throw new InvalidOperationException($"Post-seed January file: {summary.NotMatched} codes not matched, {summary.InReview} still in review.");
        }

        return summary.Matched;
    }

    private const string BatchFile = "giao-dich-cn-hn-2027-01.xlsx";

    private const string LeadSql = """
        SELECT cc.business_campaign_id AS "CampaignId", cc.id AS "CustomerId", a.id AS "AccountId", c.code AS "CampaignCode",
               cc.customer_cif AS "Cif", cc.met_at AS "MetAt"
        FROM campaign_customer cc
        JOIN business_campaign c ON c.id = cc.business_campaign_id AND c.code LIKE 'CMP-HN-%-2027Q1' AND c.status = 'RUNNING'
        JOIN account a ON a.employee_id = cc.assignee_employee_id
        WHERE cc.contact_status = 'MET' AND cc.met_at IS NOT NULL AND cc.work_id IS NULL AND cc.customer_cif IS NOT NULL
          -- An earlier version of the seed already passed over this customer; the upgrade then closed the Work it had.
          AND NOT EXISTS (SELECT 1 FROM work w WHERE w.customer_id = cc.customer_id AND w.business_campaign_id = c.id
                          AND w.outcome = 'CREATED_BY_MISTAKE')
        ORDER BY cc.met_at, c.code, cc.customer_cif
        """;

    // One row per code the RM entered, dated the day it was entered. A deposit is 50-150 triệu, every other product counts 1.
    private const string ImportSql = """
        WITH code AS (
            SELECT t.transaction_code, w.assignee_employee_id, wt.product_code, w.customer_cif,
                   (t.created_at AT TIME ZONE 'Asia/Ho_Chi_Minh')::date AS day,
                   CASE WHEN wt.product_code = 'DEPOSIT' THEN (50 + abs(hashtext(t.transaction_code)) % 101) * 1000000 ELSE 1 END AS amount
            FROM work_transaction t JOIN work w ON w.id = t.work_id JOIN work_type wt ON wt.id = w.work_type_id
            WHERE t.transaction_code LIKE 'TX-TSK-CMP-HN-%-2027Q1-202701%'
        ), batch AS (
            INSERT INTO import_batch (id, file_type, file_name, total_rows, imported_rows, duplicate_rows, error_rows,
                                      imported_by, imported_at, covered_department_id, data_complete_through)
            SELECT md5('ms-transaction-batch:2027-01')::uuid, 'TRANSACTION', 'giao-dich-cn-hn-2027-01.xlsx', n, n, 0, 0, e.id, {0}, d.id, {1}
            FROM (SELECT count(*)::int AS n FROM code) c, employee e, department d
            WHERE c.n > 0 AND e.employee_code = 'NV001' AND d.code = 'CN-HN'
            ON CONFLICT (id) DO UPDATE SET total_rows = EXCLUDED.total_rows, imported_rows = EXCLUDED.imported_rows,
                imported_at = EXCLUDED.imported_at, data_complete_through = EXCLUDED.data_complete_through
            RETURNING id)
        INSERT INTO imported_transaction (id, import_batch_id, transaction_code, employee_id, product_code, transaction_date, amount, customer_code)
        SELECT md5('ms-transaction:' || c.transaction_code)::uuid, b.id, c.transaction_code, c.assignee_employee_id, c.product_code, c.day, c.amount, c.customer_cif
        FROM code c CROSS JOIN batch b
        ON CONFLICT DO NOTHING
        """;

    // A new customer of January: a CIF whose first business with the bank is a verified new-customer or account-opening
    // Work of the month (demo Work or closed lead), so a CIF met in an older Work or campaign is left out.
    private const string JanuaryOpeningSql = """
        WITH opened AS (
            SELECT w.id, upper(trim(w.customer_cif)) AS cif, w.customer_name, w.assignee_employee_id, COALESCE(
                       (SELECT max(s.evidence_date) FROM result_submission s WHERE s.work_id = w.id),
                       (SELECT max(i.transaction_date) FROM work_transaction t JOIN imported_transaction i ON i.id = t.imported_transaction_id
                        WHERE t.work_id = w.id AND t.status = 'MATCHED')) AS day
            FROM work w
            JOIN work_type wt ON wt.id = w.work_type_id AND wt.code IN ('WT_NEW_CUSTOMER', 'WT_ACCOUNT_OPEN')
            WHERE w.status IN ('VERIFIED', 'DONE') AND w.customer_cif IS NOT NULL
              AND (w.code LIKE 'W-MS-2027-01-%' OR w.code LIKE 'TSK-CMP-HN-%-2027Q1-202701%')
        ), first_opening AS (
            SELECT DISTINCT ON (cif) * FROM opened WHERE day BETWEEN DATE '2027-01-01' AND DATE '2027-01-31' ORDER BY cif, day, id
        )
        SELECT f.cif AS "Cif", f.customer_name AS "FullName", f.day AS "OpenedOn", f.assignee_employee_id AS "EmployeeId"
        FROM first_opening f
        WHERE NOT EXISTS (SELECT 1 FROM customer c JOIN customer_kpi_credit k ON k.customer_id = c.id AND k.status = 'RECORDED' WHERE c.cif = f.cif)
          AND NOT EXISTS (SELECT 1 FROM work o WHERE upper(trim(o.customer_cif)) = f.cif AND o.assigned_at < TIMESTAMPTZ '2027-01-01 00:00:00+07')
        ORDER BY f.day, f.cif
        """;

    // {0} is the reading day, {1} the random seed. One row per RM, KPI and month (kept in step by a later run); the
    // balance is append-only, one row per day.
    // * Card activation: cards of a Work verified 30 days before a day of the month up to {0} are due; 80-90% of an RM's
    //   cards are activated in time (demo assumption, whole cards).
    // * Products per customer: distinct products over the customers of the RM's verified Work; a customer without an
    //   account-opening Work still holds the payment account every product needs.
    // * Lead conversion: customers closed over the customers received from the January campaigns.
    // * Loan balance: 31/12 balance + disbursements recorded in the month - the repayments the plan implies
    //   (opening + planned disbursement - planned closing balance) up to {0}, 95-105% of them.
    private const string ReadingSql = """
        WITH rm AS (
            SELECT e.id, e.employee_code AS code, k.code AS kpi_code, k.id AS kpi_id, t.id AS target_id, t.target_value
            FROM target_assignment t
            JOIN evaluation_period p ON p.id = t.evaluation_period_id AND p.code = '2027-01'
            JOIN kpi_definition k ON k.id = t.kpi_definition_id
            JOIN employee e ON e.id = t.employee_id
            JOIN department d ON d.id = e.department_id AND d.code LIKE 'CN-HN%'
            WHERE t.status = 'ACTIVE' AND t.target_kind = 'PRIMARY'
              AND k.code IN ('KPI_CARD_ACTIVE', 'KPI_CROSS_SELL', 'KPI_LEAD_CONV', 'KPI_LOAN_OUTSTANDING', 'KPI_DIRECT_LOAN_DISB')
        ), card AS (
            SELECT a.employee_id, a.day, row_number() OVER (PARTITION BY a.employee_id ORDER BY a.id) AS n, count(*) OVER (PARTITION BY a.employee_id) AS due
            FROM (SELECT i.id, i.employee_id, ap.progress_date AS day
                  FROM work_result_item i
                  JOIN verified_work_result v ON v.id = i.verified_work_result_id AND v.status = 'VALID'
                  JOIN actual_progress ap ON ap.id = i.actual_progress_id AND ap.status = 'VALID'
                  JOIN target_assignment t ON t.id = ap.target_assignment_id
                  JOIN kpi_definition k ON k.id = t.kpi_definition_id AND k.code IN ('KPI_CARD_DEBIT', 'KPI_CARD_CREDIT')) a
            WHERE a.day + 30 BETWEEN DATE '2027-01-01' AND {0}
        ), product AS (
            SELECT w.assignee_employee_id AS employee_id, w.customer_cif,
                   count(DISTINCT w.work_type_id) + CASE WHEN bool_or(wt.code IN ('WT_ACCOUNT_OPEN', 'MO_TAI_KHOAN')) THEN 0 ELSE 1 END AS products
            FROM work w JOIN work_type wt ON wt.id = w.work_type_id
            WHERE w.status IN ('VERIFIED', 'DONE') AND w.customer_cif IS NOT NULL
            GROUP BY w.assignee_employee_id, w.customer_cif
        ), reading AS (
            SELECT 'KPI_CARD_ACTIVE' AS kpi_code, c.employee_id, round(max(c.due) * (80 + abs(hashtext('card' || c.employee_id || {1})) % 11) / 100.0) AS value, max(c.due)::numeric AS denominator
            FROM card c GROUP BY c.employee_id
            UNION ALL
            SELECT 'KPI_CROSS_SELL', p.employee_id, sum(p.products), count(*) FROM product p GROUP BY p.employee_id
            UNION ALL
            SELECT 'KPI_LEAD_CONV', cc.assignee_employee_id, count(*) FILTER (WHERE cc.contact_status = 'CLOSED'), count(*)
            FROM campaign_customer cc JOIN business_campaign c ON c.id = cc.business_campaign_id AND c.code LIKE 'CMP-HN-%-2027Q1'
            WHERE (cc.assigned_at AT TIME ZONE 'Asia/Ho_Chi_Minh')::date BETWEEN DATE '2027-01-01' AND {0}
            GROUP BY cc.assignee_employee_id
        ), progress AS (
            INSERT INTO actual_progress (id, target_assignment_id, progress_date, value, denominator, status)
            SELECT md5('ms-demo-reading:' || r.kpi_code || ':' || rm.code || ':2027-01')::uuid, rm.target_id, {0}, r.value, r.denominator, 'VALID'
            FROM reading r JOIN rm ON rm.id = r.employee_id AND rm.kpi_code = r.kpi_code
            WHERE r.denominator > 0
            ON CONFLICT (id) DO UPDATE SET progress_date = EXCLUDED.progress_date, value = EXCLUDED.value, denominator = EXCLUDED.denominator
            WHERE (actual_progress.progress_date, actual_progress.value, actual_progress.denominator)
                  IS DISTINCT FROM (EXCLUDED.progress_date, EXCLUDED.value, EXCLUDED.denominator)
            RETURNING id
        ), working AS (
            SELECT count(*) FILTER (WHERE d <= {0})::numeric / count(*) AS share
            FROM generate_series(DATE '2027-01-04', DATE '2027-01-31', interval '1 day') d WHERE extract(isodow FROM d) < 6
        ), opening AS (
            SELECT DISTINCT ON (s.employee_id) s.employee_id, s.balance_value
            FROM kpi_balance_snapshot s JOIN kpi_definition k ON k.id = s.kpi_definition_id AND k.code = 'KPI_LOAN_OUTSTANDING'
            WHERE s.business_date = DATE '2026-12-31' ORDER BY s.employee_id, s.revision DESC
        )
        INSERT INTO kpi_balance_snapshot (id, employee_id, kpi_definition_id, business_date, revision, balance_value, source_reference, created_at)
        SELECT md5('ms-balance-snapshot:' || rm.code || ':' || {0} || ':1')::uuid, rm.id, rm.kpi_id, {0}, 1,
               o.balance_value + COALESCE(done.value, 0)
                   - round(GREATEST(o.balance_value + COALESCE(plan.target_value, 0) - rm.target_value, 0) * w.share
                           * (95 + abs(hashtext('repay' || rm.code || {1})) % 11) / 100 / 1000000) * 1000000,
               'CORE-EOD:' || {0} || ':' || rm.code, ({0} + time '23:00') AT TIME ZONE 'Asia/Ho_Chi_Minh'
        FROM rm
        CROSS JOIN working w
        JOIN opening o ON o.employee_id = rm.id
        LEFT JOIN rm plan ON plan.id = rm.id AND plan.kpi_code = 'KPI_DIRECT_LOAN_DISB'
        LEFT JOIN LATERAL (SELECT sum(ap.value) AS value FROM actual_progress ap
                           WHERE ap.target_assignment_id = plan.target_id AND ap.status = 'VALID' AND ap.progress_date <= {0}) done ON TRUE
        WHERE rm.kpi_code = 'KPI_LOAN_OUTSTANDING'
          AND NOT EXISTS (SELECT 1 FROM kpi_balance_snapshot s WHERE s.employee_id = rm.id AND s.kpi_definition_id = rm.kpi_id AND s.business_date = {0})
        """;
}
