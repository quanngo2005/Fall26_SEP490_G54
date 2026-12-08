-- ============================================================================
-- Phase 2: Seed data for 2025 (comparison year) and complete 2026 H1+Q1-Q3
-- ============================================================================

-- ---------------------------------------------------------------------------
-- 2025: Complete year (Status = CLOSED) for comparison
-- H1 -> Q1,Q2; H2 -> Q3,Q4; each quarter -> 3 months; each month -> all days
-- Note: WEEK rows use date range lookup; DAY rows point to MONTH (simpler approach)
-- ---------------------------------------------------------------------------
INSERT INTO evaluation_period (id, code, name, period_type, parent_period_id, start_date, end_date, status) VALUES
 ('5eed0000-0000-0000-002f-000000000001', '2025',    'Năm 2025',          'YEAR',      NULL,                                   '2025-01-01', '2025-12-31', 'CLOSED'),
 ('5eed0000-0000-0000-002f-000000000002', '2025-H1', '6 tháng đầu 2025',  'HALF_YEAR', '5eed0000-0000-0000-002f-000000000001', '2025-01-01', '2025-06-30', 'CLOSED'),
 ('5eed0000-0000-0000-002f-000000000003', '2025-H2', '6 tháng cuối 2025', 'HALF_YEAR', '5eed0000-0000-0000-002f-000000000001', '2025-07-01', '2025-12-31', 'CLOSED'),
 ('5eed0000-0000-0000-002f-000000000004', '2025-Q1', 'Quý 1/2025',        'QUARTER',   '5eed0000-0000-0000-002f-000000000002', '2025-01-01', '2025-03-31', 'CLOSED'),
 ('5eed0000-0000-0000-002f-000000000005', '2025-Q2', 'Quý 2/2025',        'QUARTER',   '5eed0000-0000-0000-002f-000000000002', '2025-04-01', '2025-06-30', 'CLOSED'),
 ('5eed0000-0000-0000-002f-000000000006', '2025-Q3', 'Quý 3/2025',        'QUARTER',   '5eed0000-0000-0000-002f-000000000003', '2025-07-01', '2025-09-30', 'CLOSED'),
 ('5eed0000-0000-0000-002f-000000000007', '2025-Q4', 'Quý 4/2025',        'QUARTER',   '5eed0000-0000-0000-002f-000000000003', '2025-10-01', '2025-12-31', 'CLOSED'),
 ('5eed0000-0000-0000-002f-000000000008', '2025-01', 'Tháng 01/2025',     'MONTH',     '5eed0000-0000-0000-002f-000000000004', '2025-01-01', '2025-01-31', 'CLOSED'),
 ('5eed0000-0000-0000-002f-000000000009', '2025-02', 'Tháng 02/2025',     'MONTH',     '5eed0000-0000-0000-002f-000000000004', '2025-02-01', '2025-02-28', 'CLOSED'),
 ('5eed0000-0000-0000-002f-00000000000a', '2025-03', 'Tháng 03/2025',     'MONTH',     '5eed0000-0000-0000-002f-000000000004', '2025-03-01', '2025-03-31', 'CLOSED'),
 ('5eed0000-0000-0000-002f-00000000000b', '2025-04', 'Tháng 04/2025',     'MONTH',     '5eed0000-0000-0000-002f-000000000005', '2025-04-01', '2025-04-30', 'CLOSED'),
 ('5eed0000-0000-0000-002f-00000000000c', '2025-05', 'Tháng 05/2025',     'MONTH',     '5eed0000-0000-0000-002f-000000000005', '2025-05-01', '2025-05-31', 'CLOSED'),
 ('5eed0000-0000-0000-002f-00000000000d', '2025-06', 'Tháng 06/2025',     'MONTH',     '5eed0000-0000-0000-002f-000000000005', '2025-06-01', '2025-06-30', 'CLOSED'),
 ('5eed0000-0000-0000-002f-00000000000e', '2025-07', 'Tháng 07/2025',     'MONTH',     '5eed0000-0000-0000-002f-000000000006', '2025-07-01', '2025-07-31', 'CLOSED'),
 ('5eed0000-0000-0000-002f-00000000000f', '2025-08', 'Tháng 08/2025',     'MONTH',     '5eed0000-0000-0000-002f-000000000006', '2025-08-01', '2025-08-31', 'CLOSED'),
 ('5eed0000-0000-0000-002f-000000000010', '2025-09', 'Tháng 09/2025',     'MONTH',     '5eed0000-0000-0000-002f-000000000006', '2025-09-01', '2025-09-30', 'CLOSED'),
 ('5eed0000-0000-0000-002f-000000000011', '2025-10', 'Tháng 10/2025',     'MONTH',     '5eed0000-0000-0000-002f-000000000007', '2025-10-01', '2025-10-31', 'CLOSED'),
 ('5eed0000-0000-0000-002f-000000000012', '2025-11', 'Tháng 11/2025',     'MONTH',     '5eed0000-0000-0000-002f-000000000007', '2025-11-01', '2025-11-30', 'CLOSED'),
 ('5eed0000-0000-0000-002f-000000000013', '2025-12', 'Tháng 12/2025',     'MONTH',     '5eed0000-0000-0000-002f-000000000007', '2025-12-01', '2025-12-31', 'CLOSED')
ON CONFLICT DO NOTHING;

-- CN-HN target histories for 2025 and 2026, including employee months in every quarter.
CREATE TEMP TABLE seed_sales_targets ON COMMIT DROP AS
WITH branch_year AS (
    SELECT d.code AS branch_code, d.id AS branch_id, y.year_no, k.id AS kpi_id,
           k.code AS kpi_code, k.aggregation_type,
           CASE WHEN k.aggregation_type = 'SUM' OR k.code = 'KPI_ACTIVE_CUST'
                THEN round(v.base_value * b.scale * y.scale)
                ELSE v.base_value END AS target_value,
           CASE WHEN y.year_no = 2026 THEN o.id END AS objective_id
    FROM (VALUES
        ('KPI_NFI', 3200000000::numeric), ('KPI_FEE_CARD', 960000000),
        ('KPI_INSURANCE', 640000000), ('KPI_CASA', 64000000000),
        ('KPI_TERM_DEP', 133000000000), ('KPI_ACC_OPEN', 1275),
        ('KPI_NEW_CUST', 1060), ('KPI_ACTIVE_CUST', 18000),
        ('KPI_CROSS_SELL', 2.8), ('KPI_CHURN', 3.5),
        ('KPI_CARD_DEBIT', 640), ('KPI_CARD_CREDIT', 160),
        ('KPI_EBANK_ACTIVE', 660), ('KPI_INSURANCE_CNT', 80),
        ('KPI_AUTO_SAVING', 425), ('KPI_CSAT', 4.6), ('KPI_1STAR_RATE', 2),
        ('KPI_RISK_SEVERE', 0), ('KPI_TRAINING', 100),
        ('KPI_LOAN_DISB', 53000000000), ('KPI_FX_FEE', 480000000),
        ('KPI_CARD_ACTIVE', 85),
        ('KPI_QR', 150), ('KPI_LEAD_CONV', 25),
        ('KPI_COMPLAINT', 0), ('KPI_DOC_COMPLIANCE', 98)
    ) v(kpi_code, base_value)
    JOIN kpi_definition k ON k.code = v.kpi_code
    CROSS JOIN (VALUES ('CN-HN', 1.6, 'OBJ-2026-TT')) b(code, scale, objective_code)
    JOIN department d ON d.code = b.code
    JOIN business_objective o ON o.code = b.objective_code
    CROSS JOIN (VALUES (2025, 0.85), (2026, 1.0)) y(year_no, scale)
    -- A branch-year target and its descendants are seeded in one transaction.
    -- Keep the existing snapshot when the roster or allocations later change.
    WHERE NOT EXISTS (
        SELECT 1 FROM target_assignment existing
        WHERE existing.id = md5('seed-sales-target:' || b.code || ':' || k.code || ':' || y.year_no)::uuid
    )
), branch_quota AS (
    SELECT b.*, q.n,
           div(b.target_value * q.weight, 100) AS base,
           mod(b.target_value * q.weight, 100) AS remainder
    FROM branch_year b
    CROSS JOIN (VALUES (1, 22), (2, 24), (3, 25), (4, 29)) q(n, weight)
), branch_quarter AS (
    SELECT branch_code, branch_id, year_no, kpi_id, kpi_code, aggregation_type, objective_id, n,
           CASE WHEN aggregation_type <> 'SUM' THEN target_value ELSE base +
             (row_number() OVER (siblings ORDER BY remainder DESC, n)
                <= target_value - sum(base) OVER siblings)::int END AS target_value
    FROM branch_quota
    WINDOW siblings AS (PARTITION BY branch_id, year_no, kpi_id)
), department_quota AS (
    SELECT b.*, d.id AS dept_id, d.code AS dept_code,
           div(b.target_value * s.weight, 100) AS base,
           mod(b.target_value * s.weight, 100) AS remainder
    FROM branch_quarter b
    JOIN department d ON d.parent_department_id = b.branch_id
    JOIN (VALUES ('CN-HN-TS', 35), ('CN-HN-PGD-CB', 25), ('CN-HN-PGD-CL', 20), ('CN-HN-PGD-HD', 20)) s(code, weight)
      ON s.code = d.code
), department_quarter AS (
    SELECT dept_id, dept_code, branch_code, year_no, kpi_id, kpi_code, aggregation_type, objective_id, n,
           CASE WHEN aggregation_type <> 'SUM' THEN target_value ELSE base +
             (row_number() OVER (siblings ORDER BY remainder DESC, dept_code)
                <= target_value - sum(base) OVER siblings)::int END AS target_value
    FROM department_quota
    WINDOW siblings AS (PARTITION BY branch_id, year_no, kpi_id, n)
), sales_employees AS (
    SELECT e.id AS emp_id, e.employee_code, unit.code AS unit_code, j.id AS position_id,
           CASE WHEN unit.level_type = 'TEAM' THEN unit.id END AS team_id, shares.weight,
           CASE WHEN unit.level_type = 'TEAM' THEN unit.parent_department_id ELSE unit.id END AS dept_id
    FROM employee e
    JOIN department unit ON unit.id = e.department_id
    JOIN job_position j ON j.id = e.job_position_id
    JOIN (VALUES ('SALES', 1), ('SALES_MANAGER', 2)) shares(code, weight) ON shares.code = j.code
    WHERE e.status = 'ACTIVE' AND e.employee_code ~ '^NV[0-9][0-9][0-9]$'
), employee_quota AS (
    SELECT d.*, e.emp_id, e.employee_code, e.unit_code, e.team_id, e.weight,
           sum(e.weight) OVER (PARTITION BY d.dept_id, d.year_no, d.kpi_id, d.n) AS total_weight
    FROM department_quarter d
    JOIN sales_employees e ON e.dept_id = d.dept_id
    WHERE EXISTS (
        SELECT 1 FROM evaluation_profile_item i
        JOIN evaluation_profile p ON p.id = i.evaluation_profile_id
        WHERE p.code IN ('EP-SALES', 'EP-SALES-MANAGER') AND p.job_position_id = e.position_id
          AND p.status = 'ACTIVE' AND i.kpi_definition_id = d.kpi_id
    )
), employee_parts AS (
    SELECT e.*, div(target_value * weight, total_weight) AS base,
           mod(target_value * weight, total_weight) AS remainder
    FROM employee_quota e
), employee_quarter AS (
    SELECT emp_id, employee_code, unit_code, team_id, dept_code, year_no, kpi_id, kpi_code, aggregation_type, objective_id, n,
           CASE WHEN aggregation_type <> 'SUM' THEN target_value ELSE base +
             (row_number() OVER (siblings ORDER BY remainder DESC, employee_code)
                <= target_value - sum(base) OVER siblings)::int END AS target_value
    FROM employee_parts
    WINDOW siblings AS (PARTITION BY dept_id, year_no, kpi_id, n)
), team_quarter AS (
    SELECT team_id, unit_code, dept_code, year_no, n, kpi_id, kpi_code, aggregation_type, objective_id,
           CASE WHEN aggregation_type = 'SUM' THEN sum(target_value) ELSE max(target_value) END AS target_value
    FROM employee_quarter WHERE team_id IS NOT NULL
    GROUP BY team_id, unit_code, dept_code, year_no, n, kpi_id, kpi_code, aggregation_type, objective_id
), unit_quarter AS (
    SELECT 1 AS tier, branch_id AS department_id, NULL::uuid AS employee_id, branch_code AS unit_code,
           NULL::text AS parent_unit, NULL::text AS team_code, year_no, n, kpi_id, kpi_code, aggregation_type, objective_id, target_value
    FROM branch_quarter
    UNION ALL
    SELECT 2, dept_id, NULL, dept_code, branch_code, NULL, year_no, n, kpi_id, kpi_code, aggregation_type, objective_id, target_value
    FROM department_quarter
    UNION ALL
    SELECT 3, team_id, NULL, unit_code, dept_code, NULL, year_no, n, kpi_id, kpi_code, aggregation_type, objective_id, target_value
    FROM team_quarter
    UNION ALL
    SELECT 4, NULL, emp_id, employee_code, CASE WHEN team_id IS NULL THEN dept_code ELSE unit_code END,
           unit_code, year_no, n, kpi_id, kpi_code, aggregation_type, objective_id, target_value
    FROM employee_quarter
), targets AS (
    -- Allocate organization shares within each quarter, then roll up the annual
    -- values so quarter budgets and annual budgets reconcile in both dimensions.
    SELECT tier AS row_no, department_id, employee_id, unit_code, parent_unit,
           year_no, year_no::text AS period_code, year_no::text AS parent_period,
           'ORG' AS split, kpi_id, kpi_code, objective_id, 'ACTIVE' AS status,
           CASE WHEN aggregation_type = 'SUM' THEN sum(target_value) ELSE max(target_value) END AS target_value
    FROM unit_quarter
    GROUP BY tier, department_id, employee_id, unit_code, parent_unit, year_no, kpi_id, kpi_code, aggregation_type, objective_id
    UNION ALL
    SELECT 5, department_id, employee_id, unit_code, unit_code, year_no,
           year_no || '-Q' || n, year_no::text, 'PERIOD', kpi_id, kpi_code, objective_id, 'ACTIVE', target_value
    FROM unit_quarter
    UNION ALL
    SELECT 6, NULL, employee_id, unit_code, unit_code, year_no,
           to_char(make_date(year_no, 3 * (n - 1) + m.month_no, 1), 'YYYY-MM'), year_no || '-Q' || n,
           'PERIOD', kpi_id, kpi_code, objective_id,
           CASE WHEN year_no = 2026 AND n = 3 AND team_code LIKE '%-T2' THEN 'DRAFT' ELSE 'ACTIVE' END,
           CASE WHEN aggregation_type <> 'SUM' THEN target_value
                ELSE div(target_value, 3) + (m.month_no <= mod(target_value, 3))::int END
    FROM unit_quarter
    CROSS JOIN generate_series(1, 3) m(month_no)
    WHERE employee_id IS NOT NULL
)
SELECT md5('seed-sales-target:' || unit_code || ':' || kpi_code || ':' || period_code)::uuid AS id,
       targets.*
FROM targets;

CREATE TEMP TABLE seed_sales_target_rows ON COMMIT DROP AS
SELECT t.row_no, t.id, t.objective_id AS business_objective_id, t.kpi_id AS kpi_definition_id,
       t.department_id, t.employee_id, p.id AS evaluation_period_id,
       md5('seed-sales-target:' || t.parent_unit || ':' || t.kpi_code || ':' || t.parent_period)::uuid AS parent_assignment_id,
       CASE WHEN t.parent_unit IS NOT NULL THEN t.split::target_split_dimension END AS split_dimension,
       t.target_value, t.status::target_assignment_status AS status,
       make_timestamptz(t.year_no, 1, 1, 8, 0, 0, 'Asia/Ho_Chi_Minh') AS assigned_at,
       CASE WHEN t.status = 'ACTIVE' THEN make_timestamptz(t.year_no, 1, 1, 9, 0, 0, 'Asia/Ho_Chi_Minh') END AS approved_at,
       p.start_date AS effective_from
FROM seed_sales_targets t
JOIN evaluation_period p ON p.code = t.period_code
WHERE NOT EXISTS (SELECT 1 FROM target_assignment existing WHERE existing.id = t.id);

INSERT INTO target_assignment (id, business_objective_id, kpi_definition_id, department_id,
    employee_id, evaluation_period_id, parent_assignment_id, split_dimension, target_value,
    status, assigned_at, approved_at, created_at, effective_from)
SELECT id, business_objective_id, kpi_definition_id, department_id, employee_id, evaluation_period_id,
       parent_assignment_id, split_dimension, target_value, status, assigned_at, approved_at, assigned_at, effective_from
FROM seed_sales_target_rows
WHERE row_no < 6
ORDER BY row_no
ON CONFLICT DO NOTHING;

-- Refresh statistics after inserting the parents so recursive trigger lookups
-- can use the target PK index when inserting the much larger batch of months.
ANALYZE target_assignment;

INSERT INTO target_assignment (id, business_objective_id, kpi_definition_id, department_id,
    employee_id, evaluation_period_id, parent_assignment_id, split_dimension, target_value,
    status, assigned_at, approved_at, created_at, effective_from)
SELECT id, business_objective_id, kpi_definition_id, department_id, employee_id, evaluation_period_id,
       parent_assignment_id, split_dimension, target_value, status, assigned_at, approved_at, assigned_at, effective_from
FROM seed_sales_target_rows
WHERE row_no = 6
ON CONFLICT DO NOTHING;

-- Suggestion history reads monthly actuals on employee years. The two
-- branch-only SUM KPIs use department years as the lowest available tier, all of 2026
-- included so it can shape the 2027 suggestion.
INSERT INTO actual_progress (id, target_assignment_id, progress_date, value, status)
SELECT md5('seed-sales-actual:' || annual.id || ':' || m.code)::uuid, annual.id, m.end_date,
       round(q.target_value * (85 + abs(hashtext(annual.id::text || m.code)::bigint) % 41) / 300),
       'VALID'::actual_progress_status
FROM seed_sales_targets q
JOIN kpi_definition k ON k.id = q.kpi_id AND k.aggregation_type = 'SUM'
JOIN target_assignment annual
  ON annual.id = md5('seed-sales-target:' || q.unit_code || ':' || q.kpi_code || ':' || q.year_no)::uuid
JOIN evaluation_period qp ON qp.code = q.period_code
JOIN evaluation_period m ON m.parent_period_id = qp.id AND m.period_type = 'MONTH'
WHERE q.row_no = 5
  AND ((q.employee_id IS NOT NULL AND q.year_no = 2025) OR (q.unit_code IN ('CN-HN-TS', 'CN-HN-PGD-CB', 'CN-HN-PGD-CL', 'CN-HN-PGD-HD')
      AND q.kpi_code IN ('KPI_NFI', 'KPI_FEE_CARD')))
ON CONFLICT DO NOTHING;

-- The two department-only non-SUM KPIs get a monthly reading on each 2026 department year:
-- churn varies 70-130% of target, active customers grow from about 89% to 106% of target.
INSERT INTO actual_progress (id, target_assignment_id, progress_date, value, status)
SELECT md5('seed-sales-actual:' || t.id || ':' || m.code)::uuid, t.id, m.end_date,
       CASE WHEN k.code = 'KPI_CHURN'
            THEN round(t.target_value * (70 + abs(hashtext(t.id::text || m.code)::bigint) % 61) / 100, 4)
            ELSE round(t.target_value * (88 + extract(month FROM m.start_date)::int
                 + abs(hashtext(t.id::text || m.code)::bigint) % 7) / 100) END,
       'VALID'::actual_progress_status
FROM target_assignment t
JOIN kpi_definition k ON k.id = t.kpi_definition_id AND k.code IN ('KPI_CHURN', 'KPI_ACTIVE_CUST')
JOIN department d ON d.id = t.department_id AND d.code IN ('CN-HN-TS', 'CN-HN-PGD-CB', 'CN-HN-PGD-CL', 'CN-HN-PGD-HD')
JOIN evaluation_period y ON y.id = t.evaluation_period_id AND y.code = '2026'
JOIN evaluation_period m ON m.period_type = 'MONTH' AND m.start_date BETWEEN y.start_date AND y.end_date
ON CONFLICT DO NOTHING;

-- Insert week/day leaves after the targets. The target trigger walks only the
-- year-to-month hierarchy, so the leaf rows can be deferred within the seed transaction.

-- Add all DAY rows for Oct-Dec 2026
INSERT INTO evaluation_period (id, code, name, period_type, parent_period_id, start_date, end_date, status)
SELECT md5('progest-seed-day-' || d::date)::uuid,
       'D' || to_char(d, 'YYYY-MM-DD'),
       'Ngày ' || to_char(d, 'DD/MM/YYYY'),
       'DAY',
       CASE EXTRACT(MONTH FROM d)
           WHEN 10 THEN '5eed0000-0000-0000-000f-000000000004'::uuid
           WHEN 11 THEN '5eed0000-0000-0000-000f-000000000005'::uuid
           ELSE '5eed0000-0000-0000-000f-000000000006'::uuid
       END,
       d::date, d::date, 'OPEN'
FROM generate_series('2026-10-01'::date, '2026-12-31'::date, interval '1 day') AS d
ON CONFLICT DO NOTHING;

-- Add all DAY rows for Jan-Sep 2026
INSERT INTO evaluation_period (id, code, name, period_type, parent_period_id, start_date, end_date, status)
SELECT md5('progest-seed-day-' || d::date)::uuid,
       'D' || to_char(d, 'YYYY-MM-DD'),
       'Ngày ' || to_char(d, 'DD/MM/YYYY'),
       'DAY',
       CASE EXTRACT(MONTH FROM d)
           WHEN 1 THEN '5eed0000-0000-0000-000f-00000000000b'::uuid
           WHEN 2 THEN '5eed0000-0000-0000-000f-00000000000c'::uuid
           WHEN 3 THEN '5eed0000-0000-0000-000f-00000000000d'::uuid
           WHEN 4 THEN '5eed0000-0000-0000-000f-00000000000e'::uuid
           WHEN 5 THEN '5eed0000-0000-0000-000f-00000000000f'::uuid
           WHEN 6 THEN '5eed0000-0000-0000-000f-000000000010'::uuid
           WHEN 7 THEN '5eed0000-0000-0000-000f-000000000011'::uuid
           WHEN 8 THEN '5eed0000-0000-0000-000f-000000000012'::uuid
           ELSE '5eed0000-0000-0000-000f-000000000013'::uuid
       END,
       d::date, d::date, 'OPEN'
FROM generate_series('2026-01-01'::date, '2026-09-30'::date, interval '1 day') AS d
ON CONFLICT DO NOTHING;


-- Add all DAY rows for 2025
INSERT INTO evaluation_period (id, code, name, period_type, parent_period_id, start_date, end_date, status)
SELECT md5('progest-seed-day-' || d::date)::uuid,
       'D' || to_char(d, 'YYYY-MM-DD'),
       'Ngày ' || to_char(d, 'DD/MM/YYYY'),
       'DAY',
       CASE EXTRACT(MONTH FROM d)
           WHEN 1 THEN '5eed0000-0000-0000-002f-000000000008'::uuid
           WHEN 2 THEN '5eed0000-0000-0000-002f-000000000009'::uuid
           WHEN 3 THEN '5eed0000-0000-0000-002f-00000000000a'::uuid
           WHEN 4 THEN '5eed0000-0000-0000-002f-00000000000b'::uuid
           WHEN 5 THEN '5eed0000-0000-0000-002f-00000000000c'::uuid
           WHEN 6 THEN '5eed0000-0000-0000-002f-00000000000d'::uuid
           WHEN 7 THEN '5eed0000-0000-0000-002f-00000000000e'::uuid
           WHEN 8 THEN '5eed0000-0000-0000-002f-00000000000f'::uuid
           WHEN 9 THEN '5eed0000-0000-0000-002f-000000000010'::uuid
           WHEN 10 THEN '5eed0000-0000-0000-002f-000000000011'::uuid
           WHEN 11 THEN '5eed0000-0000-0000-002f-000000000012'::uuid
           ELSE '5eed0000-0000-0000-002f-000000000013'::uuid
       END,
       d::date, d::date, 'CLOSED'
FROM generate_series('2025-01-01'::date, '2025-12-31'::date, interval '1 day') AS d
ON CONFLICT DO NOTHING;

-- ---------------------------------------------------------------------------
-- WEEK periods for both 2025 and 2026
-- Code format: W2025-10-1 (year-month-weekIndex), one WEEK per (week ∩ month)
-- Parent: the MONTH period containing the Monday of that week
-- Simpler approach: DAY rows point to MONTH; service looks up weeks by date range in code
-- So we add WEEK rows here but DAYs remain pointing to MONTH
-- ---------------------------------------------------------------------------
-- 2025 WEEK rows with generate_series over Mondays
INSERT INTO evaluation_period (id, code, name, period_type, parent_period_id, start_date, end_date, status)
WITH mondays AS (
  SELECT d::date as monday,
         EXTRACT(YEAR FROM d)::int as year,
         EXTRACT(MONTH FROM d)::int as month,
         ROW_NUMBER() OVER (PARTITION BY EXTRACT(YEAR FROM d), EXTRACT(MONTH FROM d) ORDER BY d) as week_index
  FROM generate_series('2025-01-06'::date, '2025-12-29'::date, interval '1 week') AS d
),
week_dates AS (
  SELECT monday,
         year, month, week_index,
         LEAST((monday + interval '6 days')::date,
               (date_trunc('month', make_date(year, month, 1)) + interval '1 month' - interval '1 day')::date) as end_date,
         CASE WHEN month < 10 THEN '5eed0000-0000-0000-002f-0000000000'::text
              WHEN month = 10 THEN '5eed0000-0000-0000-002f-000000000011'::text
              WHEN month = 11 THEN '5eed0000-0000-0000-002f-000000000012'::text
              ELSE '5eed0000-0000-0000-002f-000000000013'::text
         END ||
         LPAD((CASE WHEN month < 10 THEN 8 + month ELSE month - 2 END)::text, 2, '0') as month_period_id_prefix
  FROM mondays
)
SELECT (md5('progest-seed-week-' || monday::text)::uuid),
       'W' || year || '-' || LPAD(month::text, 2, '0') || '-' || week_index,
       'Tuần ' || week_index || ' tháng ' || month || '/' || year,
       'WEEK',
       CASE WHEN month = 1 THEN '5eed0000-0000-0000-002f-000000000008'::uuid
            WHEN month = 2 THEN '5eed0000-0000-0000-002f-000000000009'::uuid
            WHEN month = 3 THEN '5eed0000-0000-0000-002f-00000000000a'::uuid
            WHEN month = 4 THEN '5eed0000-0000-0000-002f-00000000000b'::uuid
            WHEN month = 5 THEN '5eed0000-0000-0000-002f-00000000000c'::uuid
            WHEN month = 6 THEN '5eed0000-0000-0000-002f-00000000000d'::uuid
            WHEN month = 7 THEN '5eed0000-0000-0000-002f-00000000000e'::uuid
            WHEN month = 8 THEN '5eed0000-0000-0000-002f-00000000000f'::uuid
            WHEN month = 9 THEN '5eed0000-0000-0000-002f-000000000010'::uuid
            WHEN month = 10 THEN '5eed0000-0000-0000-002f-000000000011'::uuid
            WHEN month = 11 THEN '5eed0000-0000-0000-002f-000000000012'::uuid
            ELSE '5eed0000-0000-0000-002f-000000000013'::uuid
       END::uuid,
       monday, end_date, 'CLOSED'
FROM week_dates
ON CONFLICT DO NOTHING;

-- 2026 WEEK rows (Jan-Sep only as per plan)
INSERT INTO evaluation_period (id, code, name, period_type, parent_period_id, start_date, end_date, status)
WITH mondays AS (
  SELECT d::date as monday,
         EXTRACT(YEAR FROM d)::int as year,
         EXTRACT(MONTH FROM d)::int as month,
         ROW_NUMBER() OVER (PARTITION BY EXTRACT(YEAR FROM d), EXTRACT(MONTH FROM d) ORDER BY d) as week_index
  FROM generate_series('2026-01-05'::date, '2026-09-28'::date, interval '1 week') AS d
),
week_dates AS (
  SELECT monday,
         year, month, week_index,
         LEAST((monday + interval '6 days')::date,
               (date_trunc('month', make_date(year, month, 1)) + interval '1 month' - interval '1 day')::date) as end_date
  FROM mondays
)
SELECT (md5('progest-seed-week-' || monday::text)::uuid),
       'W' || year || '-' || LPAD(month::text, 2, '0') || '-' || week_index,
       'Tuần ' || week_index || ' tháng ' || month || '/' || year,
       'WEEK',
       CASE WHEN month = 1 THEN '5eed0000-0000-0000-000f-00000000000b'::uuid
            WHEN month = 2 THEN '5eed0000-0000-0000-000f-00000000000c'::uuid
            WHEN month = 3 THEN '5eed0000-0000-0000-000f-00000000000d'::uuid
            WHEN month = 4 THEN '5eed0000-0000-0000-000f-00000000000e'::uuid
            WHEN month = 5 THEN '5eed0000-0000-0000-000f-00000000000f'::uuid
            WHEN month = 6 THEN '5eed0000-0000-0000-000f-000000000010'::uuid
            WHEN month = 7 THEN '5eed0000-0000-0000-000f-000000000011'::uuid
            WHEN month = 8 THEN '5eed0000-0000-0000-000f-000000000012'::uuid
            ELSE '5eed0000-0000-0000-000f-000000000013'::uuid
       END::uuid,
       monday, end_date, 'OPEN'
FROM week_dates
ON CONFLICT DO NOTHING;
