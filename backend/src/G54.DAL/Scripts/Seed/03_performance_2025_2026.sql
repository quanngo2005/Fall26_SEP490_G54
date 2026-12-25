-- ===== Evaluation cases (formerly 08a_evaluation_cases.sql) =====
-- Sales evaluation cases and the dates for the named December work demos. Read by the two sections below (history: 2025 only:
-- the 2026 evaluations go through the evaluation services in the post-seed, PostSeedEvaluationRunner).
CREATE TEMP TABLE seed_evaluation_case ON COMMIT DROP AS
SELECT e.id AS employee_id, e.employee_code, right(e.employee_code, 3)::int AS employee_no,
       d.id AS department_id, unit.id AS unit_id, e.manager_id, profile.id AS profile_id,
       ep.id AS period_id, ep.code AS period_code, ep.period_type, ep.start_date, ep.end_date,
       (ep.end_date + 1)::timestamp
           AT TIME ZONE 'Asia/Ho_Chi_Minh' AS calculated_at,
       (CASE WHEN ep.code = '2026-11' THEN 'CALCULATED' ELSE 'FINAL' END)::performance_evaluation_status AS status,
       md5((CASE WHEN ep.code < '2026-09' THEN 'evaluation-chart-seed-' ELSE 'evaluation-demo-' END)
           || e.id::text || '-' || ep.id::text)::uuid AS evaluation_id
FROM employee e
JOIN job_position j ON j.id = e.job_position_id AND j.code IN ('SALES', 'SALES_MANAGER')
JOIN department unit ON unit.id = e.department_id
JOIN department d ON d.id = CASE WHEN unit.level_type = 'TEAM' THEN unit.parent_department_id ELSE unit.id END
CROSS JOIN evaluation_period ep
JOIN evaluation_profile profile ON profile.job_position_id = e.job_position_id
    AND profile.code = CASE WHEN j.code = 'SALES_MANAGER' THEN 'EP-SALES-MANAGER'
                            WHEN ep.code < '2026-01' THEN 'EP-SALES-YEARKPI' ELSE 'EP-SALES' END
    -- The version in effect for the period: Profile B (EP-SALES v2, File 05) starts in 2027.
    AND profile.effective_from <= ep.start_date AND (profile.effective_to IS NULL OR profile.effective_to >= ep.start_date)
WHERE e.status = 'ACTIVE' AND e.employee_code ~ '^NV[0-9][0-9][0-9]$' AND d.code IN ('CN-HN-TS', 'CN-HN-PGD-CB', 'CN-HN-PGD-CL', 'CN-HN-PGD-HD')
  AND ((ep.period_type = 'MONTH' AND ep.code BETWEEN '2025-01' AND '2026-12')
       OR (ep.period_type = 'QUARTER' AND ep.start_date >= DATE '2025-01-01' AND ep.end_date < DATE '2026-12-01')
       OR ep.code = '2025');

ANALYZE seed_evaluation_case;

-- ===== Works, results, Actual and risks (formerly 09_evaluation_performance.sql) =====
-- QA records the risks for the head office and PGDs. Critical cases exercise the tier cap.
-- Recording confirms at once, so the entered penalty is the confirmed one (P5Y-03).
INSERT INTO risk_event (id, employee_id, recorded_by, code, event_type, severity, description,
    occurred_at, recorded_at, status, penalty_points, confirmed_at, confirmed_by, confirmed_penalty, penalty_source)
SELECT md5('evaluation-demo-risk-' || c.evaluation_id)::uuid, c.employee_id, qa.id,
       'EVL-RISK-' || c.period_code || '-' || c.employee_code, 'PROCEDURE_REVIEW',
       r.severity::risk_event_severity, r.description, c.calculated_at - interval '12 hours',
       c.calculated_at, 'CONFIRMED', r.penalty, c.calculated_at, qa.id, r.penalty, 'EVENT'
FROM (VALUES
    ('NV008', 'NV014', 'CRITICAL', 20, 'Vi phạm nghiêm trọng quy trình tư vấn thẻ.'),
    ('NV007', 'NV014', 'HIGH', 10, 'Hồ sơ thiếu bước kiểm soát.'),
    ('NV026', 'NV022', 'CRITICAL', 20, 'Vi phạm nghiêm trọng quy trình xác minh khách hàng.'),
    ('NV020', 'NV022', 'LOW', 2, 'Sai sót tác nghiệp đã được ghi nhận.')
) r(employee_code, qa_code, severity, penalty, description)
JOIN seed_evaluation_case c ON c.employee_code = r.employee_code
    AND (c.period_code = '2026-11' OR (c.period_code = '2026-10' AND r.severity <> 'CRITICAL'))
JOIN employee qa ON qa.employee_code = r.qa_code ON CONFLICT DO NOTHING;

-- The existing named verification cases and the monthly series share the same
-- submission, verification, reconcile and result pipeline.
CREATE TEMP TABLE seed_work_verification ON COMMIT DROP AS
WITH named AS (
    SELECT c.employee_id, c.manager_id, v.verifier_code, c.period_code,
           md5('evaluation-demo-pending-work-' || c.evaluation_id)::uuid AS work_id,
           md5('evaluation-demo-pending-submission-' || c.evaluation_id)::uuid AS submission_id,
           md5('seed-sales-verification:' || c.evaluation_id)::uuid AS verification_id,
           'EVL-' || v.decision || '-' || c.period_code || '-' || c.employee_code AS work_code,
           'Kết quả phát hành thẻ Classic / ' || c.employee_code AS title,
           'THE_TD_CLASSIC' AS work_type_code, c.start_date + 14 AS work_date,
           v.decision, v.submission_status, NULL::text AS appeal_status
    FROM (
        SELECT v.employee_code, m.period_code, 'PENDING' AS decision, v.submission_status, 'NV014' AS verifier_code
        FROM (VALUES ('NV004', 'SUBMITTED'), ('NV005', 'UNDER_REVIEW')) v(employee_code, submission_status)
        CROSS JOIN (VALUES ('2026-10'), ('2026-11'), ('2026-12')) m(period_code)
        UNION ALL VALUES
            ('NV003', '2026-11', 'PENDING', 'SUBMITTED', 'NV022'),
            ('NV012', '2026-11', 'APPROVED', 'SUBMITTED', 'NV014'),
            ('NV020', '2026-11', 'APPROVED', 'SUBMITTED', 'NV022')
    ) v(employee_code, period_code, decision, submission_status, verifier_code)
    JOIN seed_evaluation_case c ON c.employee_code = v.employee_code AND c.period_code = v.period_code
), monthly AS (
    SELECT c.employee_id, c.manager_id, CASE WHEN c.department_id = office.id THEN 'NV014' ELSE 'NV022' END AS verifier_code,
           c.period_code, md5('seed-sales-work:' || key.code)::uuid AS work_id,
           md5('seed-sales-submission:' || key.code)::uuid AS submission_id,
           md5('seed-sales-verification:' || key.code)::uuid AS verification_id,
           key.code AS work_code, NULL::text AS title,
           CASE n WHEN 1 THEN 'THE_TD_CLASSIC' WHEN 2 THEN 'WT_QR_MERCHANT'
                -- The five other approved slots continue the rotation across months.
                ELSE (ARRAY['THE_TD_GOLD', 'THE_TD_PLATINUM', 'WT_DEPOSIT', 'WT_TERM_DEPOSIT',
                            'WT_ACCOUNT_OPEN', 'WT_AUTO_SAVING', 'WT_CARD_DEBIT_STD', 'WT_CARD_DEBIT_GOLD',
                            'WT_EBANKING', 'WT_INSURANCE', 'WT_FX', 'WT_NEW_CUSTOMER', 'GIAI_NGAN'])
                    [1 + ((n - 3 + c.employee_no + 5 * (extract(month FROM c.start_date)::int - 1)) % 13)]
           END AS work_type_code,
           c.start_date + n + 1 AS work_date, state.decision, 'SUBMITTED' AS submission_status, appeal.status AS appeal_status
    FROM seed_evaluation_case c
    JOIN employee e ON e.id = c.employee_id
    JOIN job_position j ON j.id = e.job_position_id AND j.code = 'SALES'
    JOIN department office ON office.code = 'CN-HN-TS'
    CROSS JOIN generate_series(1, 9) n
    CROSS JOIN LATERAL (SELECT 'W-SALES-' || c.period_code || '-' || c.employee_code || '-' || n AS code) key
    LEFT JOIN (VALUES ('NV004', 'OPEN'), ('NV005', 'UNDER_REVIEW'), ('NV012', 'ACCEPTED'),
                      ('NV003', 'REJECTED'), ('NV020', 'WITHDRAWN')) appeal(employee_code, status)
        ON appeal.employee_code = c.employee_code AND c.period_code = '2026-10' AND n = 9
    CROSS JOIN LATERAL (SELECT CASE
        WHEN appeal.status = 'ACCEPTED' THEN 'APPROVED'
        WHEN appeal.status IS NOT NULL THEN 'REJECTED'
        WHEN n <= 7 THEN 'APPROVED'
        WHEN c.period_code = '2026-11' AND n = 9 AND c.employee_no % 4 = 0 THEN 'OPEN'
        ELSE (ARRAY['PENDING', 'REJECTED', 'NEED_MORE_INFO'])[1 + ((c.employee_no + n) % 3)]
    END AS decision) state
    WHERE c.period_code BETWEEN '2026-01' AND '2026-11'
), cases AS (
    SELECT * FROM named
    UNION ALL SELECT * FROM monthly
)
-- A migration rollback can clear the catalog product codes without removing the work types.
SELECT c.*, wt.id AS work_type_id,
       COALESCE(wt.product_code, CASE wt.code
           WHEN 'GIAI_NGAN' THEN 'LOAN_REFERRAL'
           WHEN 'THE_TD_CLASSIC' THEN 'TD_CLASSIC'
           WHEN 'THE_TD_GOLD' THEN 'TD_GOLD'
           WHEN 'THE_TD_PLATINUM' THEN 'TD_PLATINUM'
           ELSE substr(wt.code, 4) END) AS product_code,
       verifier.id AS verifier_id,
       CASE WHEN c.title IS NOT NULL THEN 1 ELSE (CASE wt.code
           WHEN 'WT_DEPOSIT' THEN 25000000
           WHEN 'WT_TERM_DEPOSIT' THEN 100000000
           WHEN 'WT_INSURANCE' THEN 2000000
           WHEN 'WT_FX' THEN 300000
           WHEN 'GIAI_NGAN' THEN 200000000
           ELSE 1 END) * (1 + abs(hashtext(c.work_code)::bigint) % 3) END AS amount,
       (c.work_date + time '15:00') AT TIME ZONE 'Asia/Ho_Chi_Minh' AS verified_at,
       'TX-' || substr(c.work_code, 3) AS transaction_code
FROM cases c
JOIN work_type wt ON wt.code = c.work_type_code
JOIN employee verifier ON verifier.employee_code = c.verifier_code
-- A previous seed can already own this stable work ID with a different product.
WHERE NOT EXISTS (SELECT 1 FROM work w WHERE w.id = c.work_id AND w.work_type_id <> wt.id);

ANALYZE seed_work_verification;

-- 2026 sales volume: approved work brings every work-measured KPI to the employee's monthly target
-- times a stable band (top fifth 105-130%, bottom fifth 55-80%, the rest 85-110%), less what the
-- cases above already credit. December is a full month, so 2026 is a complete year to suggest 2027
-- from. Counts round cumulatively so a year keeps its total; transactions is NULL for one work per unit, else the number of amount transactions.
CREATE TEMP TABLE seed_bulk_need ON COMMIT DROP AS
WITH kpi_work (kpi_code, work_type_code, transactions) AS (VALUES
    ('KPI_ACC_OPEN', 'WT_ACCOUNT_OPEN', NULL::int), ('KPI_AUTO_SAVING', 'WT_AUTO_SAVING', NULL),
    ('KPI_CARD_CREDIT', 'THE_TD_CLASSIC', NULL), ('KPI_CARD_DEBIT', 'WT_CARD_DEBIT_STD', NULL),
    ('KPI_EBANK_ACTIVE', 'WT_EBANKING', NULL),
    ('KPI_QR', 'WT_QR_MERCHANT', NULL), ('KPI_INSURANCE_CNT', 'WT_INSURANCE', NULL),
    -- Insurance premiums ride on the policy works above.
    ('KPI_INSURANCE', 'WT_INSURANCE', 0),
    ('KPI_CASA', 'WT_DEPOSIT', 3), ('KPI_TERM_DEP', 'WT_TERM_DEPOSIT', 2),
    ('KPI_LOAN_DISB', 'GIAI_NGAN', 2), ('KPI_FX_FEE', 'WT_FX', 2)
), band AS (
    SELECT employee_id, ntile(5) OVER (ORDER BY md5(employee_code)) AS tile
    FROM (SELECT DISTINCT employee_id, employee_code FROM seed_evaluation_case) e
), planned AS (
    SELECT c.employee_id, c.employee_code, c.manager_id, c.department_id, c.period_code, c.start_date,
           kw.kpi_code, kw.work_type_code, kw.transactions,
           t.target_value * (CASE band.tile WHEN 1 THEN 105 WHEN 5 THEN 55 ELSE 85 END
                + abs(hashtext('seed-bulk:' || c.employee_code || ':' || kw.kpi_code || ':' || c.period_code)) % 26) / 100.0
               AS planned_value
    FROM seed_evaluation_case c
    JOIN band ON band.employee_id = c.employee_id
    CROSS JOIN kpi_work kw
    JOIN target_assignment t
      ON t.id = md5('seed-sales-target:' || c.employee_code || ':' || kw.kpi_code || ':' || c.period_code)::uuid
    WHERE c.period_type = 'MONTH' AND c.period_code >= '2026-01'
), credited AS (
    SELECT v.employee_id, v.period_code, k.code AS kpi_code,
           sum(CASE WHEN k.conversion_basis = 'AMOUNT' THEN v.amount ELSE 1 END) AS value
    FROM seed_work_verification v
    JOIN work_type_kpi m ON m.work_type_id = v.work_type_id AND v.work_date >= m.effective_from
        AND (m.effective_to IS NULL OR v.work_date <= m.effective_to)
    JOIN kpi_definition k ON k.id = m.kpi_definition_id
    WHERE v.decision = 'APPROVED'
    GROUP BY 1, 2, 3
), quarter_load AS (
    -- Per employee, KPI and quarter: the band plan and what the cases above already credit.
    SELECT p.employee_id, p.kpi_code, date_trunc('quarter', p.start_date) AS quarter,
           sum(p.planned_value) AS planned, sum(COALESCE(x.value, 0)) AS credited
    FROM planned p
    LEFT JOIN credited x ON x.employee_id = p.employee_id AND x.period_code = p.period_code AND x.kpi_code = p.kpi_code
    GROUP BY 1, 2, 3
), factor AS (
    -- D04: scale the bands so the CN-HN year lands on its Spec 01 §1.2 Actual anchor (File 02 seed_hn_actual).
    -- A quarter whose cases already exceed the scaled plan keeps its cases and gets no bulk work, so the
    -- factor is solved on the other quarters: (anchor - those cases) / their plan.
    SELECT l.kpi_code,
           GREATEST(a.value - COALESCE(sum(l.credited) FILTER (WHERE l.credited >= l.planned * f0.f), 0), 0)
             / NULLIF(sum(l.planned) FILTER (WHERE l.credited < l.planned * f0.f), 0) AS f
    FROM quarter_load l
    JOIN seed_hn_actual a ON a.kpi_code = l.kpi_code AND a.year_no = 2026
    CROSS JOIN LATERAL (SELECT a.value / sum(x.planned) AS f FROM quarter_load x WHERE x.kpi_code = l.kpi_code) f0
    GROUP BY l.kpi_code, a.value
), anchored AS (
    SELECT p.employee_id, p.employee_code, p.manager_id, p.department_id, p.period_code, p.start_date,
           p.kpi_code, p.work_type_code, p.transactions,
           p.planned_value * COALESCE(f.f, 1) AS planned_value
    FROM planned p
    LEFT JOIN factor f ON f.kpi_code = p.kpi_code
), running AS (
    SELECT p.*, sum(p.planned_value) OVER w AS planned_to_date, sum(p.planned_value) OVER q AS planned_quarter,
           GREATEST(round(sum(p.planned_value) OVER q) - sum(COALESCE(x.value, 0)) OVER q, 0) AS quarter_need
    FROM anchored p
    LEFT JOIN credited x ON x.employee_id = p.employee_id AND x.period_code = p.period_code AND x.kpi_code = p.kpi_code
    WINDOW w AS (PARTITION BY p.employee_id, p.kpi_code, date_trunc('quarter', p.start_date) ORDER BY p.period_code),
           q AS (PARTITION BY p.employee_id, p.kpi_code, date_trunc('quarter', p.start_date))
), quarter_total AS (
    SELECT DISTINCT employee_id, kpi_code, date_trunc('quarter', start_date) AS quarter, quarter_need
    FROM running WHERE transactions IS NULL
), residual AS (
    -- Phase 4 D04: per-quarter rounding drifts a unit count off its CN-HN anchor (e.g. 3,820 accounts), so the
    -- difference goes one unit at a time to stable employee-quarters. INSURANCE_CNT (EX05, premiums ride on it) is left out.
    SELECT q.kpi_code, (a.value - sum(q.quarter_need)
               - COALESCE((SELECT sum(x.value) FROM credited x WHERE x.kpi_code = q.kpi_code AND x.period_code LIKE '2026-%'), 0))::int AS r
    FROM quarter_total q
    JOIN seed_hn_actual a ON a.kpi_code = q.kpi_code AND a.year_no = 2026
    WHERE q.kpi_code <> 'KPI_INSURANCE_CNT'
    GROUP BY q.kpi_code, a.value
), adjust AS (
    SELECT q.employee_id, q.kpi_code, q.quarter, sign(r.r)::int AS delta
    FROM residual r
    CROSS JOIN LATERAL (
        SELECT t.* FROM quarter_total t
        WHERE t.kpi_code = r.kpi_code AND (r.r > 0 OR t.quarter_need > 0)
        ORDER BY md5('seed-d04-residual:' || t.employee_id::text || t.kpi_code || t.quarter::text)
        LIMIT abs(r.r)) q
), topped AS (
    -- Work credited in any month of a quarter counts towards the whole quarter: the quarter needs its plan less
    -- those cases, spread over the months by the running plan, so each quarter keeps its own share of the year
    -- for the next year's suggestion and a late case never leaves extra work behind.
    SELECT r.*, round((r.quarter_need + COALESCE(a.delta, 0)) * r.planned_to_date / NULLIF(r.planned_quarter, 0)) AS bulk_to_date
    FROM running r
    LEFT JOIN adjust a ON a.employee_id = r.employee_id AND a.kpi_code = r.kpi_code
        AND a.quarter = date_trunc('quarter', r.start_date)
)
SELECT t.*, t.bulk_to_date - COALESCE(lag(t.bulk_to_date) OVER (
           PARTITION BY t.employee_id, t.kpi_code, date_trunc('quarter', t.start_date) ORDER BY t.period_code), 0) AS gap
FROM topped t;

-- One approved work per unit or amount transaction, on its own day so each lands on a separate
-- quarter progress row: days 12-28 except 15 (the cases above use days 3-11 and 15).
INSERT INTO seed_work_verification (employee_id, manager_id, verifier_code, period_code, work_id, submission_id,
    verification_id, work_code, title, work_type_code, work_date, decision, submission_status, appeal_status,
    work_type_id, product_code, verifier_id, amount, verified_at, transaction_code)
SELECT n.employee_id, n.manager_id, verifier.employee_code, n.period_code, md5('seed-sales-work:' || key.code)::uuid,
       md5('seed-sales-submission:' || key.code)::uuid, md5('seed-sales-verification:' || key.code)::uuid,
       key.code, NULL, n.work_type_code, day.work_date, 'APPROVED', 'SUBMITTED', NULL, wt.id,
       COALESCE(wt.product_code, CASE wt.code
           WHEN 'GIAI_NGAN' THEN 'LOAN_REFERRAL'
           WHEN 'THE_TD_CLASSIC' THEN 'TD_CLASSIC'
           ELSE substr(wt.code, 4) END),
       verifier.id,
       CASE WHEN n.transactions IS NOT NULL THEN div(n.gap, units.count) + (unit.no <= mod(n.gap, units.count))::int
            WHEN n.kpi_code = 'KPI_INSURANCE_CNT' THEN COALESCE(premium.amount, 1)
            ELSE 1 END,
       (day.work_date + time '15:00') AT TIME ZONE 'Asia/Ho_Chi_Minh', 'TX-' || substr(key.code, 3)
FROM seed_bulk_need n
JOIN department office ON office.code = 'CN-HN-TS'
JOIN employee verifier ON verifier.employee_code = CASE WHEN n.department_id = office.id THEN 'NV014' ELSE 'NV022' END
JOIN work_type wt ON wt.code = n.work_type_code
-- Premiums ride on the policy works. Pool the premium need per department (SD-KPI-05): an RM whose policy count is
-- already covered by scenario works has no bulk policy to carry it, so a per-RM ratio would drop that premium.
LEFT JOIN (
    SELECT department_id, round(sum(gap) FILTER (WHERE kpi_code = 'KPI_INSURANCE')
               / NULLIF(sum(gap) FILTER (WHERE kpi_code = 'KPI_INSURANCE_CNT'), 0)) AS amount
    FROM seed_bulk_need GROUP BY department_id
) premium ON premium.department_id = n.department_id
-- Phase 4 D04: a unit KPI gets one Work per unit even beyond 16 in a month (days repeat), so the year reaches its anchor.
CROSS JOIN LATERAL (SELECT CASE WHEN n.transactions IS NOT NULL THEN LEAST(n.transactions, 16) ELSE n.gap::int END AS count) units
CROSS JOIN LATERAL generate_series(1, units.count) unit(no)
CROSS JOIN LATERAL (SELECT n.start_date
                        + (ARRAY[11, 12, 13, 15, 16, 17, 18, 19, 20, 21, 22, 23, 24, 25, 26, 27])[(unit.no - 1) % 16 + 1] AS work_date) day
CROSS JOIN LATERAL (SELECT 'W-BULK-' || n.period_code || '-' || n.employee_code || '-'
                        || substr(n.kpi_code, 5) || '-' || unit.no AS code) key
WHERE n.gap > 0;

-- Phase 4 milestone 1: each RM day carries at most one account opening, so a later CIF event never updates a day's
-- Actual that a 2026 evaluation already read (EVALUATION_STALE). A month's bulk openings take the bulk days first,
-- then the free days at the month's edges, then the case days on which this RM opens no account; the count per month
-- is unchanged. Work, transaction and CIF dates all follow this Work date.
UPDATE seed_work_verification v
SET work_date = d.work_date, verified_at = (d.work_date + time '15:00') AT TIME ZONE 'Asia/Ho_Chi_Minh'
FROM (
    SELECT b.work_id, f.work_date
    FROM (SELECT x.work_id, x.employee_id, date_trunc('month', x.work_date)::date AS month_start,
                 row_number() OVER (PARTITION BY x.employee_id, date_trunc('month', x.work_date) ORDER BY x.work_date, x.work_code) AS n
          FROM seed_work_verification x
          WHERE x.work_type_code = 'WT_ACCOUNT_OPEN' AND x.work_code LIKE 'W-BULK-2026-%') b
    CROSS JOIN LATERAL (
        SELECT b.month_start + o.offset_days AS work_date
        FROM unnest(ARRAY[11, 12, 13, 15, 16, 17, 18, 19, 20, 21, 22, 23, 24, 25, 26, 27,
                          0, 1, 28, 29, 30, 2, 3, 4, 5, 6, 7, 8, 9, 10, 14]) WITH ORDINALITY o(offset_days, rank)
        WHERE b.month_start + o.offset_days < (b.month_start + interval '1 month')::date
          AND NOT EXISTS (SELECT 1 FROM seed_work_verification c
                          WHERE c.employee_id = b.employee_id AND c.work_type_code = 'WT_ACCOUNT_OPEN'
                            AND c.work_code NOT LIKE 'W-BULK-%' AND c.work_date = b.month_start + o.offset_days)
        ORDER BY o.rank OFFSET b.n - 1 LIMIT 1) f
) d
WHERE v.work_id = d.work_id;

-- A database that already holds the 2026 history keeps it as it is: a changed plan never adds Work to it.
DELETE FROM seed_work_verification v
WHERE current_setting('bpms.history_2026_exists')::boolean AND v.work_code LIKE 'W-BULK-%'
  AND NOT EXISTS (SELECT 1 FROM work w WHERE w.id = v.work_id);

-- One submission and transaction may contribute to several KPIs (e.g. insurance).
CREATE TEMP TABLE seed_work_metrics ON COMMIT DROP AS
SELECT v.work_id, m.kpi_definition_id,
       dk.points_per_unit * m.multiplier / dk.unit_size AS multiplier,
       q.id AS target_id,
       CASE WHEN dk.conversion_basis = 'AMOUNT' THEN v.amount ELSE 1 END AS value,
       -- P3D-06: such a KPI (NEW_CUST) is reported on the submission but credited only by its CIF event (post-seed).
       dk.credited_from_cif_event,
       CASE WHEN (v.work_type_code = 'WT_INSURANCE' AND dk.conversion_basis = 'AMOUNT')
                 OR NOT m.is_required
            THEN ':' || m.kpi_definition_id::text ELSE '' END AS id_suffix
FROM seed_work_verification v
JOIN work_type_kpi m ON m.work_type_id = v.work_type_id AND v.work_date >= m.effective_from
    AND (m.effective_to IS NULL OR v.work_date <= m.effective_to)
JOIN kpi_definition dk ON dk.id = m.kpi_definition_id
JOIN evaluation_period mo ON mo.code = v.period_code
JOIN target_assignment q ON q.evaluation_period_id = mo.parent_period_id
    AND q.employee_id = v.employee_id AND q.kpi_definition_id = m.kpi_definition_id AND q.status = 'ACTIVE';

ANALYZE seed_work_metrics;

DELETE FROM seed_work_verification v
WHERE NOT EXISTS (SELECT 1 FROM seed_work_metrics m WHERE m.work_id = v.work_id);

-- Phase 4 D04 manifest (EX04B, illustrative split): every 2026 account opening carries its customer, so both seed modes
-- can record the CIF events through the service (and count eBanking / auto-saving customers below). Of the second-half openings, 500 are for a customer met earlier in a
-- campaign (left without CIF here; file 07 gives them the campaign customer) and 240 are a second account of a
-- customer the same RM opened in the first half; every other opening opens a new CIF. The split is stable by Work ID.
-- NV011 is the sales manager, outside the campaign RMs, so its openings are always new customers.
ALTER TABLE seed_work_verification ADD COLUMN customer_cif varchar(32);
CREATE TEMP TABLE seed_account_open ON COMMIT DROP AS
SELECT v.work_id, v.employee_id, v.work_date, v.decision = 'APPROVED' AS approved,
       v.decision = 'APPROVED' AND v.work_date >= DATE '2026-07-01' AND e.employee_code <> 'NV011' AS candidate,
       NULL::text AS role, NULL::varchar(32) AS cif
FROM seed_work_verification v
JOIN employee e ON e.id = v.employee_id
WHERE v.work_type_code = 'WT_ACCOUNT_OPEN' AND v.work_date >= DATE '2026-01-01' AND v.work_date < DATE '2027-01-01'
  AND NOT EXISTS (SELECT 1 FROM work w WHERE w.id = v.work_id);
UPDATE seed_account_open a SET role = 'EXISTING'
FROM (SELECT work_id FROM seed_account_open WHERE candidate ORDER BY md5('ms17-d04:' || work_id::text) LIMIT 500) x
WHERE a.work_id = x.work_id;
-- A second account is eligible only when its RM has at least as many first-half accounts as its rank among the RM's
-- candidates, so every pick below finds a distinct earlier customer.
UPDATE seed_account_open a SET role = 'SECOND'
FROM (SELECT c.work_id
      FROM (SELECT a.work_id, a.role,
                   row_number() OVER (PARTITION BY a.employee_id ORDER BY a.work_date, a.work_id) AS n,
                   (SELECT count(*) FROM seed_account_open h
                    WHERE h.employee_id = a.employee_id AND h.approved AND h.work_date < DATE '2026-07-01') AS first_half
            FROM seed_account_open a WHERE a.candidate) c
      WHERE c.role IS NULL AND c.first_half >= c.n
      ORDER BY md5('ms17-d04:' || c.work_id::text) LIMIT 240) x
WHERE a.work_id = x.work_id;
DO $$
BEGIN
    IF (SELECT count(*) FILTER (WHERE role = 'EXISTING') || '/' || count(*) FILTER (WHERE role = 'SECOND') FROM seed_account_open) <> '500/240'
       AND EXISTS (SELECT 1 FROM seed_account_open WHERE candidate) THEN
        -- A database rebuilt over older history may not fit the illustrative split; the fresh seed test checks it.
        RAISE WARNING 'File 03: the D04 account manifest cannot place 500 existing-customer and 240 second accounts';
    END IF;
END $$;
-- New CIFs continue after any '03' CIF an earlier run already gave out.
UPDATE seed_account_open a
SET cif = '03' || lpad((x.n + (SELECT count(DISTINCT w.customer_cif) FROM work w WHERE w.customer_cif LIKE '03%'))::text, 8, '0')
FROM (SELECT work_id, row_number() OVER (ORDER BY work_date, work_id) AS n FROM seed_account_open WHERE role IS NULL) x
WHERE a.work_id = x.work_id;
UPDATE seed_account_open a
SET cif = (SELECT h.cif FROM seed_account_open h
           WHERE h.employee_id = a.employee_id AND h.approved AND h.work_date < DATE '2026-07-01'
           ORDER BY h.work_date, h.work_id OFFSET x.pick - 1 LIMIT 1)
FROM (SELECT work_id, row_number() OVER (PARTITION BY employee_id ORDER BY work_date, work_id) AS pick
      FROM seed_account_open WHERE role = 'SECOND') x
WHERE a.work_id = x.work_id;
UPDATE seed_work_verification v SET customer_cif = a.cif FROM seed_account_open a WHERE a.work_id = v.work_id;
-- EX06: eBanking and auto-saving count distinct CIF per KPI, so each such Work takes the next customer of its RM not
-- yet used for that product, an account the RM opened before it, or a new CIF when the RM has none left.
CREATE TEMP TABLE seed_product_customer ON COMMIT DROP AS
SELECT v.work_id, v.employee_id, v.work_date,
       row_number() OVER (PARTITION BY v.employee_id, v.work_type_code ORDER BY v.work_date, v.work_id) AS pick,
       NULL::varchar(32) AS cif
FROM seed_work_verification v
WHERE v.work_type_code IN ('WT_EBANKING', 'WT_AUTO_SAVING') AND v.work_date >= DATE '2026-01-01' AND v.work_date < DATE '2027-01-01'
  AND NOT EXISTS (SELECT 1 FROM work w WHERE w.id = v.work_id);
UPDATE seed_product_customer p
SET cif = (SELECT c.cif FROM (SELECT cif, min(work_date) AS first_date FROM seed_account_open
                              WHERE employee_id = p.employee_id AND cif IS NOT NULL GROUP BY cif) c
           WHERE c.first_date < p.work_date ORDER BY c.first_date, c.cif OFFSET p.pick - 1 LIMIT 1);
UPDATE seed_product_customer p
SET cif = '04' || lpad((x.n + (SELECT count(DISTINCT w.customer_cif) FROM work w WHERE w.customer_cif LIKE '04%'))::text, 8, '0')
FROM (SELECT work_id, row_number() OVER (ORDER BY work_date, work_id) AS n FROM seed_product_customer WHERE cif IS NULL) x
WHERE p.work_id = x.work_id;
UPDATE seed_work_verification v SET customer_cif = p.cif FROM seed_product_customer p WHERE p.work_id = v.work_id;

ANALYZE seed_work_verification;

INSERT INTO work (id, work_type_id, assignee_employee_id, created_by, code, title,
    planned_start_date, planned_end_date, status, assigned_at, updated_at, customer_cif)
SELECT v.work_id, v.work_type_id, v.employee_id, v.manager_id, v.work_code,
       COALESCE(v.title, wt.name || ' / ' || v.period_code), v.work_date, v.work_date + 3,
       (CASE v.decision WHEN 'APPROVED' THEN 'VERIFIED' WHEN 'REJECTED' THEN 'REJECTED'
            WHEN 'NEED_MORE_INFO' THEN 'IN_PROGRESS' WHEN 'OPEN' THEN 'NEW' ELSE 'SUBMITTED' END)::work_status,
       v.verified_at - interval '3 hours', v.verified_at, v.customer_cif
FROM seed_work_verification v JOIN work_type wt ON wt.id = v.work_type_id
ON CONFLICT DO NOTHING;

INSERT INTO result_submission (id, work_id, submitter_employee_id, submitted_at, status, comment, updated_at)
SELECT v.submission_id, v.work_id, v.employee_id, v.verified_at - interval '1 hour',
       v.submission_status::submission_status,
       E'Kết quả giao dịch mẫu.\n\n<!-- METRICS_JSON: '
           || metrics.payload || ' -->',
       v.verified_at - interval '1 hour'
FROM seed_work_verification v
JOIN (
    SELECT work_id, json_agg(json_build_object('KpiDefinitionId', kpi_definition_id,
               'Value', value, 'Denominator', NULL) ORDER BY kpi_definition_id)::text AS payload
    FROM seed_work_metrics GROUP BY work_id
) metrics ON metrics.work_id = v.work_id
WHERE v.decision <> 'OPEN'
ON CONFLICT DO NOTHING;

INSERT INTO verification (id, result_submission_id, verifier_employee_id, round_no, decision, verified_at, comment, updated_at)
SELECT md5('seed-sales-appeal-rejection:' || v.submission_id)::uuid, v.submission_id, v.verifier_id, 1,
       'REJECTED', v.verified_at - interval '30 minutes', 'Thiếu chứng từ đối chiếu.', v.verified_at - interval '30 minutes'
FROM seed_work_verification v
WHERE v.appeal_status = 'ACCEPTED'
  AND NOT EXISTS (SELECT 1 FROM verification x WHERE x.result_submission_id = v.submission_id AND x.round_no = 1)
ON CONFLICT DO NOTHING;

INSERT INTO verification (id, result_submission_id, verifier_employee_id, round_no, decision, verified_at, comment, updated_at)
SELECT v.verification_id, v.submission_id, COALESCE(bm.id, v.verifier_id), CASE WHEN bm.id IS NULL THEN 1 ELSE 2 END,
       v.decision::verification_decision, CASE WHEN v.decision <> 'PENDING' THEN v.verified_at END,
       CASE v.decision WHEN 'REJECTED' THEN 'Chứng từ không khớp với giao dịch.'
            WHEN 'NEED_MORE_INFO' THEN 'Bổ sung chứng từ có xác nhận của khách hàng.' END, v.verified_at
FROM seed_work_verification v
LEFT JOIN employee bm ON v.appeal_status = 'ACCEPTED' AND bm.employee_code = 'NV001'
WHERE v.decision <> 'OPEN'
  AND NOT EXISTS (SELECT 1 FROM verification x WHERE x.id = v.verification_id)
ON CONFLICT DO NOTHING;

UPDATE result_submission s
SET status = (CASE v.decision WHEN 'NEED_MORE_INFO' THEN 'UNDER_REVIEW' ELSE v.decision END)::submission_status,
    updated_at = v.verified_at
FROM seed_work_verification v
WHERE s.id = v.submission_id AND s.status = 'SUBMITTED'
  AND v.decision IN ('APPROVED', 'REJECTED', 'NEED_MORE_INFO');

CREATE TEMP TABLE seed_approved_work ON COMMIT DROP AS
SELECT v.*, md5('seed-sales-result:' || v.verification_id)::uuid AS result_id,
       md5('seed-sales-import:' || v.period_code || ':' || v.verifier_code)::uuid AS batch_id,
       md5('seed-sales-imported:' || v.work_id)::uuid AS imported_id,
       md5('seed-sales-transaction:' || v.work_id)::uuid AS transaction_id
FROM seed_work_verification v JOIN verification a ON a.id = v.verification_id AND a.decision = 'APPROVED';

ANALYZE seed_approved_work;

INSERT INTO import_batch (id, file_name, total_rows, imported_rows, duplicate_rows, error_rows, imported_by, imported_at)
SELECT batch_id, 'sales-' || period_code || '-' || verifier_code || '.xlsx',
       count(*), count(*), 0, 0, verifier_id, max(verified_at)
FROM seed_approved_work GROUP BY batch_id, period_code, verifier_code, verifier_id
ON CONFLICT DO NOTHING;

INSERT INTO imported_transaction (id, import_batch_id, transaction_code, employee_id, product_code,
    transaction_date, amount, customer_code)
SELECT a.imported_id, a.batch_id, a.transaction_code, a.employee_id, a.product_code, a.work_date, a.amount,
       w.customer_cif
FROM seed_approved_work a JOIN work w ON w.id = a.work_id ON CONFLICT DO NOTHING;
-- Phase 3: the transaction carries the CIF of its Work (NULL when the Work has none), so Work and import agree on the
-- customer. Rows already imported on an upgraded database are evidence and stay as they were.

INSERT INTO work_transaction (id, work_id, transaction_code, status, imported_transaction_id, created_at, updated_at)
SELECT transaction_id, work_id, transaction_code, 'MATCHED', imported_id, verified_at, verified_at
FROM seed_approved_work ON CONFLICT DO NOTHING;

INSERT INTO verified_work_result (id, verification_id, work_transaction_id, status, verified_at, updated_at)
SELECT result_id, verification_id, transaction_id, 'VALID', verified_at, verified_at
FROM seed_approved_work ON CONFLICT DO NOTHING;

-- Keep the raw actual on the employee quarter, as required by My Targets.
-- The result item retains the multiplier so scoring can also use weighted actuals.
INSERT INTO actual_progress (id, target_assignment_id, progress_date, value, status, updated_at)
SELECT min(md5('seed-sales-progress:' || v.verification_id || m.id_suffix)::text)::uuid,
       m.target_id, v.work_date, sum(m.value), 'VALID', max(v.verified_at)
FROM seed_approved_work v JOIN seed_work_metrics m ON m.work_id = v.work_id AND NOT m.credited_from_cif_event
GROUP BY m.target_id, v.work_date
ON CONFLICT DO NOTHING;

INSERT INTO work_result_item (id, verified_work_result_id, actual_progress_id, employee_id, value, raw_value, multiplier_applied, updated_at)
SELECT md5('seed-sales-result-item:' || v.result_id || m.id_suffix)::uuid, v.result_id,
       ap.id, v.employee_id,
       m.value * m.multiplier, m.value, m.multiplier, v.verified_at
FROM seed_approved_work v
JOIN seed_work_metrics m ON m.work_id = v.work_id AND NOT m.credited_from_cif_event
JOIN actual_progress ap ON ap.target_assignment_id = m.target_id AND ap.progress_date = v.work_date
ON CONFLICT DO NOTHING;

-- P3D-08: valid service ratings are the source of KPI_CSAT and KPI_1STAR_RATE. The ratings File 07 imports are laid out
-- here first, with the same deterministic rule (ms19_*), so the 2026 readings below are built from exactly those
-- ratings: value = sum of observations (score, or 100 per 1-star rating), denominator = number of valid ratings
-- (AVG: actual = sum(value) / sum(denominator)). A month with no rating has no reading; it is never 0.
-- Only MONTH periods that are not LOCKED/CLOSED take ratings (2025 is CLOSED and keeps its earlier readings).
CREATE TEMP TABLE ms19_level (level text PRIMARY KEY, p5 int, p4 int, p3 int, p2 int) ON COMMIT DROP;
-- cumulative per-mille thresholds for 5/4/3/2 stars; the rest is 1 star
INSERT INTO ms19_level VALUES
 ('EXCELLENT', 860, 970, 990, 995), ('GOOD', 780, 950, 980, 990), ('ON_PAR', 720, 920, 970, 980),
 ('IMPROVE', 600, 850, 930, 960), ('POOR', 450, 730, 880, 930);

-- Quality level by RM (Spec 08 §8.2); any other RM is ON_PAR. A fixed list, so an RM created after this file
-- (NV046-SO in Acceptance/01_dashboard.sql) gets the same level in File 07.
CREATE TEMP TABLE ms19_quality (rm_code text PRIMARY KEY, quality text) ON COMMIT DROP;
INSERT INTO ms19_quality VALUES
 ('NV007', 'EXCELLENT'), ('NV003', 'EXCELLENT'), ('NV020', 'EXCELLENT'),
 ('NV004', 'GOOD'), ('NV005', 'GOOD'), ('NV009', 'GOOD'), ('NV019', 'GOOD'), ('NV021', 'GOOD'), ('NV032', 'GOOD'), ('NV017', 'GOOD'),
 ('NV016', 'IMPROVE'), ('NV026', 'IMPROVE'), ('NV028', 'IMPROVE'), ('NV029', 'IMPROVE'), ('NV035', 'IMPROVE'), ('NV046-SO', 'IMPROVE'),
 ('NV030', 'POOR');

-- Ratings of one RM for one month, cut at the business date; first_day is the hire-date share of the month.
CREATE FUNCTION pg_temp.ms19_ratings(rm_code text, quality text, period_code text, start_date date, end_date date,
                                     first_day date, random_seed text, business_date date)
RETURNS TABLE (code text, rating_date date, score smallint) LANGUAGE sql STABLE AS $$
    WITH counted AS (
        SELECT round(CASE WHEN roll < 3 THEN 0 WHEN roll < 10 THEN 1 + roll % 5 ELSE 12 + roll % 22 END
                     * (end_date - first_day + 1) / (end_date - start_date + 1)::numeric)::int AS n
        FROM (SELECT abs(hashtext('n19' || rm_code || period_code || random_seed)) % 100 AS roll) r
        WHERE end_date >= first_day
    ), dated AS (
        SELECT 'RT-' || replace(rm_code, '-', '') || '-' || replace(period_code, '-', '') || '-' || lpad(k::text, 3, '0') AS code,
               first_day + abs(hashtext('d19' || rm_code || period_code || k || random_seed)) % (end_date - first_day + 1) AS rating_date,
               (SELECT CASE WHEN x < l.p5 THEN 5 WHEN x < l.p4 THEN 4 WHEN x < l.p3 THEN 3 WHEN x < l.p2 THEN 2 ELSE 1 END
                FROM ms19_level l, LATERAL (SELECT abs(hashtext('s19' || rm_code || period_code || k || random_seed)) % 1000 AS x) h
                WHERE l.level = quality)::smallint AS score
        FROM counted c CROSS JOIN generate_series(1, c.n) AS k
    )
    SELECT code, rating_date, score FROM dated WHERE rating_date < business_date;
$$;

CREATE TEMP TABLE seed_rating_reading ON COMMIT DROP AS
SELECT c.evaluation_id, c.employee_id, c.employee_code, c.period_code, count(r.*) AS observations,
       sum(r.score) AS score_sum, 100 * count(*) FILTER (WHERE r.score = 1) AS one_star_sum,
       array_agg(r.code || ':' || r.score ORDER BY r.code) AS ratings
FROM seed_evaluation_case c
JOIN evaluation_period p ON p.code = c.period_code AND p.period_type = 'MONTH' AND p.status NOT IN ('LOCKED', 'CLOSED')
LEFT JOIN ms19_quality q ON q.rm_code = c.employee_code
-- Only SALES RMs receive customer ratings; another position (the Sales manager) has no rating and so no reading.
JOIN employee re ON re.id = c.employee_id JOIN job_position rp ON rp.id = re.job_position_id AND rp.code = 'SALES'
CROSS JOIN LATERAL (SELECT COALESCE(NULLIF(current_setting('bpms.business_date', true), ''), '2027-01-18')::date AS business_date,
                           COALESCE(NULLIF(current_setting('bpms.random_seed', true), ''), '49054') AS random_seed) cfg
CROSS JOIN LATERAL pg_temp.ms19_ratings(c.employee_code, COALESCE(q.quality, 'ON_PAR'), c.period_code, p.start_date, p.end_date,
    GREATEST(p.start_date, COALESCE(re.hire_date, p.start_date)),
    cfg.random_seed, cfg.business_date) r
WHERE c.period_type = 'MONTH'
GROUP BY 1, 2, 3, 4;

INSERT INTO actual_progress (id, target_assignment_id, progress_date, value, denominator, status, updated_at)
SELECT md5('evaluation-demo-progress-' || c.evaluation_id || ':' || k.id)::uuid, t.id, c.end_date,
       CASE k.code WHEN 'KPI_CSAT' THEN r.score_sum ELSE r.one_star_sum END, r.observations, 'VALID', c.calculated_at
FROM seed_evaluation_case c
JOIN seed_rating_reading r ON r.evaluation_id = c.evaluation_id
JOIN evaluation_profile_item leaf ON leaf.evaluation_profile_id = c.profile_id
JOIN kpi_definition k ON k.id = leaf.kpi_definition_id AND k.code IN ('KPI_CSAT', 'KPI_1STAR_RATE')
JOIN target_assignment t ON t.id = md5('seed-sales-target:' || c.employee_code || ':' || k.code || ':' || c.period_code)::uuid
-- A month still running at an earlier business date had fewer ratings; its reading follows the ratings on a later run
-- (only OPEN months are read here), so a progressed database matches a fresh one.
ON CONFLICT (id) DO UPDATE SET value = EXCLUDED.value, denominator = EXCLUDED.denominator
WHERE (actual_progress.value, actual_progress.denominator) IS DISTINCT FROM (EXCLUDED.value, EXCLUDED.denominator);

-- Preserve the 2025 SUM history. Non-SUM KPIs (AVG, RATIO) get monthly readings
-- with the same fixed factors as the comparison demo in every month of 2025 and 2026,
-- except the rating KPIs of a month that takes ratings (above).
-- 2026 SUM KPIs come only from the verified work above; a month without work reads 0.
INSERT INTO actual_progress (id, target_assignment_id, progress_date, value, denominator, status, updated_at)
SELECT md5('evaluation-demo-progress-' || c.evaluation_id || ':' || k.id)::uuid,
       t.id, c.end_date,
       CASE WHEN k.aggregation_type = 'SUM' THEN 0
            WHEN k.aggregation_type = 'RATIO' THEN round(LEAST(100, t.target_value * f.factor))
            WHEN k.code = 'KPI_CSAT' THEN round(LEAST(5, t.target_value * f.factor), 4)
            WHEN k.code = 'KPI_TRAINING' THEN round(LEAST(100, t.target_value * f.factor), 4)
            WHEN k.direction = 'LOWER_BETTER' THEN round(t.target_value / f.factor, 4)
            ELSE round(t.target_value * f.factor, 4) END,
       CASE WHEN k.aggregation_type = 'RATIO' THEN 100 END,
       'VALID', c.calculated_at
FROM seed_evaluation_case c
JOIN evaluation_profile_item leaf ON leaf.evaluation_profile_id = c.profile_id
JOIN kpi_definition k ON k.id = leaf.kpi_definition_id
JOIN target_assignment t ON t.id = md5('seed-sales-target:' || c.employee_code || ':' || k.code || ':' || c.period_code)::uuid
CROSS JOIN LATERAL (SELECT (ARRAY[0.74, 1.18, 0.91, 1.27, 0.84, 1.04, 0.96, 1.12, 0.79, 1.31, 1.00])
    [1 + ((c.employee_no + 3 * leaf.display_order + extract(month FROM c.start_date)::int) % 11)] AS factor) f
WHERE c.period_type = 'MONTH'
  AND (k.aggregation_type <> 'SUM' OR c.period_code BETWEEN '2026-01' AND '2026-11')
  -- A month that took ratings keeps only them, also once the post-seed has locked it (only CLOSED 2025 has none).
  AND NOT (k.code IN ('KPI_CSAT', 'KPI_1STAR_RATE') AND EXISTS (
      SELECT 1 FROM evaluation_period p
      WHERE p.code = c.period_code AND p.period_type = 'MONTH' AND p.status <> 'CLOSED'))
  AND NOT EXISTS (
      SELECT 1 FROM seed_approved_work w JOIN seed_work_metrics m ON m.work_id = w.work_id
      WHERE w.employee_id = c.employee_id AND w.period_code = c.period_code AND m.kpi_definition_id = k.id
  )
ON CONFLICT DO NOTHING;

ANALYZE actual_progress;
ANALYZE work_result_item;

-- ===== Evaluation history (formerly 09a_evaluation_history.sql) =====
-- Evaluation history built from the Actual already stored, for the year bpms.evaluation_scope names: '2025' with the
-- SQL seed. The 2026 evaluations go through the evaluation services in the post-seed (PostSeedEvaluationRunner).
CREATE TEMP TABLE seed_evaluation_scope ON COMMIT DROP AS
SELECT * FROM seed_evaluation_case
WHERE current_setting('bpms.evaluation_scope') = left(period_code, 4);

ANALYZE seed_evaluation_scope;

CREATE TEMP TABLE seed_evaluation_metric ON COMMIT DROP AS
WITH points_by_progress AS (
    SELECT item.actual_progress_id, sum(item.value) AS weighted_value
    FROM work_result_item item
    JOIN verified_work_result v ON v.id = item.verified_work_result_id AND v.status = 'VALID'
    GROUP BY item.actual_progress_id
), readings AS (
    SELECT t.employee_id, t.kpi_definition_id, ap.id, ap.progress_date, ap.value, ap.denominator,
           COALESCE(points.weighted_value, ap.value * kd.points_per_unit / kd.unit_size) AS weighted_value
    FROM actual_progress ap
    JOIN target_assignment t ON t.id = ap.target_assignment_id AND t.employee_id IS NOT NULL
    JOIN kpi_definition kd ON kd.id = t.kpi_definition_id
    LEFT JOIN points_by_progress points ON points.actual_progress_id = ap.id
    WHERE ap.status = 'VALID'
)
SELECT c.evaluation_id, c.employee_id, c.period_id, k.id AS kpi_id, k.aggregation_type, k.direction, k.unit,
       k.max_achievement_percent, t.target_value, t.version, leaf.weight_percent AS leaf_weight,
       root.id AS root_id, COALESCE(root.weight_percent, 100) AS root_weight,
       (array_agg(r.id ORDER BY r.progress_date, r.id))[1] AS progress_id,
       -- AVG: sum of observations over their count; a reading without a denominator is one observation.
       CASE WHEN k.aggregation_type = 'AVG' THEN sum(r.value) / sum(COALESCE(r.denominator, 1)) ELSE sum(r.value) END AS actual_value,
       CASE WHEN k.aggregation_type = 'AVG' THEN sum(r.weighted_value) / sum(COALESCE(r.denominator, 1)) ELSE sum(r.weighted_value) END AS weighted_actual_value,
       sum(r.denominator) AS actual_denominator
FROM seed_evaluation_scope c
JOIN evaluation_profile_item leaf ON leaf.evaluation_profile_id = c.profile_id
JOIN kpi_definition k ON k.id = leaf.kpi_definition_id
LEFT JOIN evaluation_profile_item root ON root.id = leaf.parent_item_id
JOIN target_assignment t ON t.id = md5('seed-sales-target:' || c.employee_code || ':' || k.code || ':' || c.period_code)::uuid
JOIN readings r ON r.employee_id = c.employee_id AND r.kpi_definition_id = k.id
    AND r.progress_date BETWEEN c.start_date AND c.end_date
WHERE c.period_code <> '2026-12'
GROUP BY c.evaluation_id, c.employee_id, c.period_id, k.id, t.id, leaf.id, root.id;

-- Mirrors PerformanceScoreFormula: the target is only the baseline (met / not met); a volume KPI scores its
-- transaction points against baseline points (target x smallest multiplier), cut at the cap, scaled so the baseline
-- earns the standard points (85 = the A3 threshold); a quality KPI that meets its baseline earns the standard points.
CREATE TEMP TABLE seed_evaluation_score ON COMMIT DROP AS
WITH kpi_metric AS (
    SELECT m.*, k.allow_incentive, COALESCE(k.standard_points, 85) AS standard_points,
           COALESCE((SELECT min(k.points_per_unit * wtk.multiplier / k.unit_size) FROM work_type_kpi wtk
                     WHERE wtk.kpi_definition_id = m.kpi_id AND wtk.multiplier > 0
                       AND wtk.effective_from <= p.end_date
                       AND (wtk.effective_to IS NULL OR wtk.effective_to >= p.start_date)), k.points_per_unit / k.unit_size) AS base_multiplier,
           -- A % ratio compares in percentage points, as PerformanceScoreFormula does.
           CASE WHEN m.aggregation_type = 'RATIO'
                THEN m.actual_value / NULLIF(m.actual_denominator, 0) * CASE WHEN trim(m.unit) = '%' THEN 100 ELSE 1 END
                ELSE m.actual_value END AS raw_actual
    FROM seed_evaluation_metric m
    JOIN kpi_definition k ON k.id = m.kpi_id
    JOIN evaluation_period p ON p.id = m.period_id
), achievements AS (
    SELECT m.*, round(GREATEST(0, CASE
        WHEN m.direction = 'LOWER_BETTER' THEN
            COALESCE(m.max_achievement_percent, 100) - GREATEST(m.raw_actual - m.target_value, 0)
        WHEN m.target_value > 0 THEN m.raw_actual * 100 / m.target_value END), 4) AS raw_score
    FROM kpi_metric m
), graded AS (
    SELECT a.*, LEAST(a.raw_score, COALESCE(a.max_achievement_percent, a.raw_score)) AS capped_score,
           COALESCE(CASE a.direction WHEN 'HIGHER_BETTER' THEN a.raw_actual >= a.target_value
                                     WHEN 'LOWER_BETTER' THEN a.raw_actual <= a.target_value
                                     ELSE a.raw_score >= 100 END, FALSE) AS baseline_met,
           a.target_value * a.base_multiplier AS baseline_points,
           a.target_value * a.base_multiplier * a.max_achievement_percent / 100 AS cap_points,
           GREATEST(a.weighted_actual_value, 0) AS points
    FROM achievements a
), scored AS (
    SELECT g.*,
           g.allow_incentive AND g.baseline_met AND g.cap_points IS NOT NULL AND g.points >= g.cap_points AS incentive_eligible,
           CASE WHEN g.allow_incentive
                THEN CASE WHEN g.baseline_points > 0
                          THEN LEAST(g.points, COALESCE(g.cap_points, g.points)) / g.baseline_points * g.standard_points
                          ELSE 0 END
                WHEN g.baseline_met THEN g.standard_points
                ELSE LEAST(g.standard_points, g.raw_score / 100 * g.standard_points) END AS score
    FROM graded g
)
SELECT c.*, COALESCE(c.score * c.leaf_weight * c.root_weight / 100
       / NULLIF(sum(c.leaf_weight) OVER (PARTITION BY c.evaluation_id, c.root_id), 0), 0) AS component_score
FROM scored c;

ANALYZE seed_evaluation_score;

-- Only newly inserted evaluations receive snapshots and history.
CREATE TEMP TABLE seed_evaluation_inserted (id uuid PRIMARY KEY) ON COMMIT DROP;
WITH totals AS (
    SELECT evaluation_id, sum(component_score) AS score FROM seed_evaluation_score GROUP BY evaluation_id
), candidates AS (
    SELECT c.*, round(GREATEST(t.score - COALESCE(r.penalty_points, 0), 0), 2) AS score
    FROM seed_evaluation_scope c JOIN totals t ON t.evaluation_id = c.evaluation_id
    LEFT JOIN risk_event r ON r.code = 'EVL-RISK-' || c.period_code || '-' || c.employee_code AND r.status = 'CONFIRMED'
), ranked AS (
    SELECT c.*, row_number() OVER (PARTITION BY c.department_id, c.period_id ORDER BY c.score DESC, c.employee_code) AS rank
    FROM candidates c
), assigned AS (
    SELECT c.*,
           COALESCE(
               (SELECT t.tier_code FROM ranking_tier_threshold t
                WHERE c.score >= t.min_score
                ORDER BY t.min_score DESC LIMIT 1),
               CASE WHEN c.score >= 95 THEN 'A1'
                    WHEN c.score >= 88 THEN 'A2'
                    WHEN c.score >= 80 THEN 'A3'
                    WHEN c.score >= 65 THEN 'B'
                    ELSE 'C' END) AS tier_code
    FROM ranked c
), inserted AS (
    INSERT INTO performance_evaluation (id, employee_id, evaluation_period_id, evaluation_profile_id,
        total_score, status, calculated_at, approved_at, comment, updated_at)
    SELECT c.evaluation_id, c.employee_id, c.period_id, c.profile_id, c.score, c.status, c.calculated_at,
           CASE WHEN c.status = 'FINAL' THEN c.calculated_at + interval '1 day' END,
           'Đánh giá Sales mẫu / ' || c.period_code ||
           CASE WHEN c.tier_code IS NOT NULL
                THEN E'\n<!-- CALIBRATION_JSON: ' || json_build_object('CalibratedTier', c.tier_code,
                     'Reason', 'Xếp hạng mẫu theo điểm và ma trận ngưỡng của kỳ.', 'CoachingFlag', false)::text || ' -->'
                ELSE '' END ||
           CASE WHEN c.period_code = '2026-11'
                     AND c.department_id = (SELECT id FROM department WHERE code = 'CN-HN-TS' LIMIT 1)
                THEN E'\n<!-- RECALIBRATION_REASON: Tỷ lệ hạng A của phòng vượt ngưỡng cho phép, đề nghị Trưởng phòng rà soát lại tiêu chí KPI trọng tâm và giải trình rõ trước khi gửi lại. -->'
                ELSE '' END,
           c.calculated_at
    FROM assigned c
    ON CONFLICT DO NOTHING RETURNING id
) INSERT INTO seed_evaluation_inserted SELECT id FROM inserted;

ANALYZE seed_evaluation_inserted;
ANALYZE performance_evaluation;

WITH rounded AS (
    SELECT s.*, round(s.component_score, 4) AS component,
           row_number() OVER (PARTITION BY s.evaluation_id ORDER BY s.component_score DESC, s.kpi_id) AS residual_row
    FROM seed_evaluation_score s JOIN seed_evaluation_inserted fresh ON fresh.id = s.evaluation_id
), reconciled AS (
    SELECT s.*, s.component + CASE WHEN s.residual_row = 1
        THEN pe.total_score + COALESCE(r.penalty_points, 0)
             - sum(s.component) OVER (PARTITION BY s.evaluation_id)
        ELSE 0 END AS stored_component
    FROM rounded s
    JOIN performance_evaluation pe ON pe.id = s.evaluation_id
    JOIN seed_evaluation_scope c ON c.evaluation_id = s.evaluation_id
    LEFT JOIN risk_event r ON r.code = 'EVL-RISK-' || c.period_code || '-' || c.employee_code AND r.status = 'CONFIRMED'
)
INSERT INTO performance_contribution (id, performance_evaluation_id, employee_id, evaluation_period_id,
    actual_progress_id, target_value_snapshot, target_version_snapshot, actual_value, weighted_actual_value,
    actual_denominator, achievement_percent_raw, achievement_percent_capped, weight_snapshot, component_score,
    is_baseline_met, is_incentive_eligible, cap_points, updated_at)
SELECT md5('evaluation-demo-contribution-' || s.evaluation_id || ':' || s.kpi_id)::uuid,
       s.evaluation_id, s.employee_id, s.period_id, s.progress_id, s.target_value, s.version,
       s.actual_value, s.weighted_actual_value, s.actual_denominator, s.raw_score, s.capped_score,
       s.leaf_weight, s.stored_component, s.baseline_met, s.incentive_eligible,
       CASE WHEN s.allow_incentive THEN s.cap_points ELSE s.standard_points END, c.calculated_at
FROM reconciled s JOIN seed_evaluation_scope c ON c.evaluation_id = s.evaluation_id
ON CONFLICT DO NOTHING;

INSERT INTO performance_contribution (id, performance_evaluation_id, employee_id, evaluation_period_id, risk_event_id, component_score, updated_at)
SELECT md5('evaluation-demo-risk-contribution-' || r.id)::uuid, c.evaluation_id, c.employee_id, c.period_id, r.id,
       -r.penalty_points, c.calculated_at
FROM seed_evaluation_scope c JOIN seed_evaluation_inserted fresh ON fresh.id = c.evaluation_id
JOIN risk_event r ON r.code = 'EVL-RISK-' || c.period_code || '-' || c.employee_code
WHERE r.status = 'CONFIRMED' ON CONFLICT DO NOTHING;

INSERT INTO performance_evaluation_history (id, performance_evaluation_id, action, from_status, to_status,
    old_total_score, new_total_score, changed_by, comment, created_at)
SELECT md5('evaluation-demo-history-' || c.evaluation_id || ':' || h.action)::uuid, c.evaluation_id,
       h.action::performance_evaluation_history_action, h.from_status::performance_evaluation_status,
       h.to_status::performance_evaluation_status, CASE WHEN h.action = 'STATUS_CHANGED' THEN pe.total_score END,
       pe.total_score, c.manager_id, 'Đánh giá Sales mẫu', c.calculated_at + h.offset_time
FROM seed_evaluation_scope c JOIN seed_evaluation_inserted fresh ON fresh.id = c.evaluation_id
JOIN performance_evaluation pe ON pe.id = c.evaluation_id
CROSS JOIN (VALUES ('CALCULATED', 'DRAFT', 'CALCULATED', interval '0 days'),
                   ('STATUS_CHANGED', 'CALCULATED', 'FINAL', interval '1 day')) h(action, from_status, to_status, offset_time)
WHERE h.action = 'CALCULATED' OR c.status = 'FINAL'
ON CONFLICT DO NOTHING;

-- Seed sample 2-level evaluation appeals (WORK & RISK_EVENT) for demo period 2026-10
INSERT INTO appeal (
    id, employee_id, performance_evaluation_id, appeal_type, work_id, risk_event_id,
    status, reason, filed_at, forwarded_by, forwarded_at, dm_note,
    resolved_by, decided_at, submitted_to_ho_at, note, updated_at)
SELECT md5('seed-eval-work-appeal:' || c.evaluation_id)::uuid,
       c.employee_id, c.evaluation_id, 'WORK', w.id, NULL,
       'ACCEPTED'::appeal_status,
       'Đối chiếu mã CIF và kết quả giao dịch Core Banking bị lệch với chứng từ thực tế.',
       c.calculated_at + interval '1 hour',
       c.manager_id, c.calculated_at + interval '2 hours', 'Đã kiểm tra chứng từ, đề nghị BM gửi Hội sở đồng bộ.',
       bm.id, c.calculated_at + interval '4 hours', c.calculated_at + interval '4 hours',
       'Đã gửi Hội sở đồng bộ lại kết quả Core Banking.', c.calculated_at + interval '4 hours'
FROM seed_evaluation_scope c
JOIN employee bm ON bm.employee_code = 'NV001'
JOIN LATERAL (
    SELECT wk.id FROM work wk
    WHERE wk.assignee_employee_id = c.employee_id
    ORDER BY wk.assigned_at DESC LIMIT 1
) w ON TRUE
WHERE c.period_code = '2026-10' AND c.employee_code = 'NV003'
ON CONFLICT DO NOTHING;

INSERT INTO appeal (
    id, employee_id, performance_evaluation_id, appeal_type, work_id, risk_event_id,
    status, reason, filed_at, forwarded_by, forwarded_at, dm_note,
    resolved_by, decided_at, submitted_to_ho_at, note, updated_at)
SELECT md5('seed-eval-risk-appeal:' || c.evaluation_id)::uuid,
       c.employee_id, c.evaluation_id, 'RISK_EVENT', NULL, r.id,
       'REJECTED'::appeal_status,
       'Đề nghị QA rà soát lại sự kiện rủi ro vì đã bổ sung hồ sơ khách hàng đúng hạn.',
       c.calculated_at + interval '1 hour',
       c.manager_id, c.calculated_at + interval '2 hours', 'Chuyển QA kiểm tra lại chứng từ khắc phục.',
       qa.id, c.calculated_at + interval '5 hours', NULL,
       'Hồ sơ bổ sung sau thời điểm chốt kiểm tra, giữ nguyên sự kiện rủi ro.', c.calculated_at + interval '5 hours'
FROM seed_evaluation_scope c
JOIN risk_event r ON r.code = 'EVL-RISK-' || c.period_code || '-' || c.employee_code
JOIN employee qa ON qa.employee_code = 'NV002'
WHERE c.period_code = '2026-10' AND c.employee_code = 'NV020'
ON CONFLICT DO NOTHING;
