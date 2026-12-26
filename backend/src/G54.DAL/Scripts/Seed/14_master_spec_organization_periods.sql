-- Master Spec seed, step 2 (BPMS-SEED-DATA-MASTER-SPEC v1.0, Spec 02/04, D02/D03): CN-HN roster and the 2027 period tree.
-- Runs after 13 and does not depend on it: the two Sales accounts are created here when 13 has not run, and reused
-- (same id, code and email) when it has. CN-HL (NV036-NV045) is left untouched.
-- HALF_YEAR is not created: the validate_evaluation_period trigger and EvaluationPeriodService reject it (BLOCKED).

-- D03: reuse NV046-SO / NV047-SO in TS team 1 under NV004; never create a second identity for them.
INSERT INTO employee (id, employee_code, full_name, email, phone, department_id, job_position_id, manager_id)
SELECT e.id::uuid, e.code, e.full_name, e.email, e.phone, '5eed0000-0000-0000-0001-000000000004',
       p.id, '5eed0000-0000-0000-0007-000000000004'
FROM (VALUES
 ('5eed0000-0000-0000-0007-00000000002e', 'NV046-SO', 'Acceptance SO1', 'so1@bpms.com', '0901000046'),
 ('5eed0000-0000-0000-0007-00000000002f', 'NV047-SO', 'Acceptance SO2', 'so2@bpms.com', '0901000047')
) AS e(id, code, full_name, email, phone)
JOIN job_position p ON p.code = 'SALES'
ON CONFLICT DO NOTHING;

-- Spec 04: NV046-SO joins on 01/09/2026, NV047-SO on 01/11/2026. The other 26 RM keep a NULL hire date: the Spec
-- gives them full history and forbids inferring a hire date from the experience band.
UPDATE employee e
SET hire_date = j.hire_date
FROM (VALUES ('NV046-SO', DATE '2026-09-01'), ('NV047-SO', DATE '2026-11-01')) AS j(code, hire_date)
WHERE e.employee_code = j.code AND e.hire_date IS DISTINCT FROM j.hire_date;

-- Spec 02/04 guard: the 28 RM of the Spec 04 list (selected by list, not by code pattern or position) are active SALES
-- in their units, TS 12 / CB 8 / CL 4 / HD 4, and the CN-HL managers keep their roles. A mismatch aborts the whole seed
-- transaction instead of seeding plans on a wrong roster.
DO $$
DECLARE
    actual text;
BEGIN
    SELECT string_agg(unit || '=' || n, ',' ORDER BY unit) INTO actual
    FROM (
        SELECT CASE WHEN d.level_type = 'TEAM' THEN parent.code ELSE d.code END AS unit, count(*) AS n
        FROM employee e
        JOIN job_position jp ON jp.id = e.job_position_id AND jp.code = 'SALES'
        JOIN department d ON d.id = e.department_id
        LEFT JOIN department parent ON parent.id = d.parent_department_id
        WHERE e.status = 'ACTIVE'
          AND e.employee_code IN ('NV002', 'NV003', 'NV004', 'NV005', 'NV006', 'NV007', 'NV008', 'NV009', 'NV010',
              'NV012', 'NV016', 'NV017', 'NV019', 'NV020', 'NV021', 'NV024', 'NV025', 'NV026', 'NV027', 'NV028',
              'NV029', 'NV030', 'NV032', 'NV033', 'NV034', 'NV035', 'NV046-SO', 'NV047-SO')
        GROUP BY 1
    ) units;
    IF actual IS DISTINCT FROM 'CN-HN-PGD-CB=8,CN-HN-PGD-CL=4,CN-HN-PGD-HD=4,CN-HN-TS=12' THEN
        RAISE EXCEPTION 'Master Spec roster mismatch for CN-HN: %', actual;
    END IF;

    SELECT string_agg(e.employee_code || '=' || jp.code || '@' || d.code, ',' ORDER BY e.employee_code) INTO actual
    FROM employee e
    JOIN job_position jp ON jp.id = e.job_position_id
    JOIN department d ON d.id = e.department_id
    WHERE e.employee_code IN ('NV036', 'NV037');
    IF actual IS DISTINCT FROM 'NV036=BRANCH_MANAGER@CN-HL,NV037=SALES_MANAGER@CN-HL-TS' THEN
        RAISE EXCEPTION 'CN-HL managers changed: %', actual;
    END IF;
END $$;

-- 2027 period tree (YEAR -> QUARTER -> MONTH -> DAY), all OPEN: 2027 is the running year of the demo (Spec 08.2).
-- Parents are resolved by code so an existing 2027 row is reused rather than duplicated.
INSERT INTO evaluation_period (id, code, name, period_type, parent_period_id, start_date, end_date, status)
VALUES (md5('master-spec-period:2027')::uuid, '2027', 'Năm 2027', 'YEAR', NULL, '2027-01-01', '2027-12-31', 'OPEN')
ON CONFLICT DO NOTHING;

INSERT INTO evaluation_period (id, code, name, period_type, parent_period_id, start_date, end_date, status)
SELECT md5('master-spec-period:2027-Q' || q)::uuid, '2027-Q' || q, 'Quý ' || q || '/2027', 'QUARTER', y.id,
       make_date(2027, q * 3 - 2, 1), (make_date(2027, q * 3 - 2, 1) + interval '3 months' - interval '1 day')::date, 'OPEN'
FROM generate_series(1, 4) AS q
JOIN evaluation_period y ON y.code = '2027' AND y.period_type = 'YEAR'
ON CONFLICT DO NOTHING;

INSERT INTO evaluation_period (id, code, name, period_type, parent_period_id, start_date, end_date, status)
SELECT md5('master-spec-period:2027-' || lpad(m::text, 2, '0'))::uuid, '2027-' || lpad(m::text, 2, '0'),
       'Tháng ' || lpad(m::text, 2, '0') || '/2027', 'MONTH', q.id,
       make_date(2027, m, 1), (make_date(2027, m, 1) + interval '1 month' - interval '1 day')::date, 'OPEN'
FROM generate_series(1, 12) AS m
JOIN evaluation_period q ON q.code = '2027-Q' || ((m + 2) / 3) AND q.period_type = 'QUARTER'
ON CONFLICT DO NOTHING;

INSERT INTO evaluation_period (id, code, name, period_type, parent_period_id, start_date, end_date, status)
SELECT md5('progest-seed-day-' || d::date)::uuid, 'D' || to_char(d, 'YYYY-MM-DD'), 'Ngày ' || to_char(d, 'DD/MM/YYYY'),
       'DAY', m.id, d::date, d::date, 'OPEN'
FROM generate_series(DATE '2027-01-01', DATE '2027-12-31', interval '1 day') AS d
JOIN evaluation_period m ON m.code = to_char(d, 'YYYY-MM') AND m.period_type = 'MONTH'
ON CONFLICT DO NOTHING;

-- SD-KPI-04: simulate HireDate for the remaining CN-HN demo employees that still have hire_date NULL.
-- NV046-SO (2026-09-01) and NV047-SO (2026-11-01), set above, are untouched because the WHERE clause below only
-- ever matches rows where hire_date IS NULL. CN-HL (NV036-NV045, 10 employees) is intentionally left alone: its
-- missing HireDates are a separate dependency, not part of this change.
-- Deterministic 1st-of-month date per employee, derived from md5(employee_code) (no now()/random()) so a rerun is a
-- no-op: the 32-bit hash is reduced modulo a position-specific month window, then added to a position-specific base
-- month. Branch/dept/team managers and QA/sysadmin get an earlier, narrower window (2015-2020); RMs (SALES) get a
-- 60-month window (2020-01 .. 2024-12) so their simulated tenure spreads over several years instead of one shared
-- date. Every CN-HN employee with real 2025+ business data (Target/Work/Actual/Evaluation/Campaign/Activity) has its
-- earliest such date on 2025-01-01, so any window capped at 2024-12-01 is guaranteed to land on/before it; the guard
-- below re-derives and asserts that per employee rather than trusting the window choice alone.
-- The employees this section dates; the guard below checks only them (NV046-SO / NV047-SO keep their own dates,
-- and the acceptance fixture of file 13 dates NV046-SO history before its HireDate, a known D12 / T20 case).
CREATE TEMP TABLE ms14_simulated_hire ON COMMIT DROP AS
SELECT e.id FROM employee e JOIN department d ON d.id = e.department_id
WHERE d.code LIKE 'CN-HN%' AND e.hire_date IS NULL;

WITH emp_hash AS (
    SELECT e2.id, jp.code AS position_code,
           ('x' || substr(md5(e2.employee_code), 1, 8))::bit(32)::bigint AS hash
    FROM employee e2
    JOIN job_position jp ON jp.id = e2.job_position_id
    JOIN department d ON d.id = e2.department_id
    WHERE d.code LIKE 'CN-HN%'
)
UPDATE employee e
SET hire_date = CASE eh.position_code
    WHEN 'BRANCH_MANAGER' THEN (DATE '2015-01-01' + ((eh.hash % 24) || ' months')::interval)::date
    WHEN 'SALES_MANAGER'  THEN (DATE '2017-01-01' + ((eh.hash % 24) || ' months')::interval)::date
    WHEN 'PGD_DIRECTOR'   THEN (DATE '2018-01-01' + ((eh.hash % 24) || ' months')::interval)::date
    WHEN 'SYS_ADMIN'      THEN (DATE '2019-01-01' + ((eh.hash % 12) || ' months')::interval)::date
    WHEN 'QA'             THEN (DATE '2019-06-01' + ((eh.hash % 12) || ' months')::interval)::date
    ELSE                       (DATE '2020-01-01' + ((eh.hash % 60) || ' months')::interval)::date
    END
FROM emp_hash eh
WHERE e.id = eh.id AND e.hire_date IS NULL;

-- Guard: every CN-HN employee who has real business data must end up with a hire_date on/before the earliest date of
-- that data. A non-null result aborts the whole seed transaction instead of silently seeding plans before HireDate.
DO $$
DECLARE
    bad text;
BEGIN
    WITH biz AS (
        SELECT ta.employee_id AS emp_id, LEAST(ep.start_date, ta.effective_from, ta.assigned_at::date) AS d
        FROM target_assignment ta
        JOIN evaluation_period ep ON ep.id = ta.evaluation_period_id
        WHERE ta.employee_id IS NOT NULL
        UNION ALL
        SELECT w.assignee_employee_id, LEAST(w.planned_start_date, w.assigned_at::date)
        FROM work w
        UNION ALL
        SELECT ta.employee_id, ap.progress_date
        FROM actual_progress ap
        JOIN target_assignment ta ON ta.id = ap.target_assignment_id
        WHERE ta.employee_id IS NOT NULL
        UNION ALL
        SELECT pe.employee_id, ep.start_date
        FROM performance_evaluation pe
        JOIN evaluation_period ep ON ep.id = pe.evaluation_period_id
        UNION ALL
        SELECT cc.assignee_employee_id, cc.assigned_at::date
        FROM campaign_customer cc
        WHERE cc.assignee_employee_id IS NOT NULL
        UNION ALL
        SELECT wa.actor_employee_id, wa.created_at::date
        FROM work_activity wa
        WHERE wa.actor_employee_id IS NOT NULL
    ),
    first_biz AS (
        SELECT emp_id, min(d) AS first_date FROM biz GROUP BY emp_id
    )
    SELECT string_agg(e.employee_code || ':hire=' || coalesce(e.hire_date::text, 'NULL')
               || ',first_biz=' || fb.first_date::text, ',' ORDER BY e.employee_code)
    INTO bad
    FROM employee e
    JOIN ms14_simulated_hire h ON h.id = e.id
    JOIN first_biz fb ON fb.emp_id = e.id
    WHERE TRUE
      AND (e.hire_date IS NULL OR e.hire_date > fb.first_date);

    IF bad IS NOT NULL THEN
        RAISE EXCEPTION 'SD-KPI-04: CN-HN employees with hire_date missing or after first business date: %', bad;
    END IF;
END $$;

-- KPI Phase 2 contract §7/§18 (AD-03, AD-04): CN-HN demo employees never changed department in the approved
-- scenario, so each gets one open interval [hire_date, NULL) at the current department. CN-HL has no HireDate and no
-- approved start, so it gets no rows (open owner decision). A rerun inserts nothing (stable id, NOT EXISTS).
INSERT INTO employee_department_history (id, employee_id, department_id, effective_from, effective_to, created_at)
SELECT md5('ms-dept-history:' || e.employee_code || ':' || e.hire_date)::uuid, e.id, e.department_id, e.hire_date, NULL,
       e.hire_date::timestamp AT TIME ZONE 'Asia/Ho_Chi_Minh'
FROM employee e
JOIN department d ON d.id = e.department_id
WHERE d.code LIKE 'CN-HN%' AND e.hire_date IS NOT NULL
  AND NOT EXISTS (SELECT 1 FROM employee_department_history h WHERE h.employee_id = e.id);
