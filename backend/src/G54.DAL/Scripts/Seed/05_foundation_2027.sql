-- ===== CN-HN roster and 2027 periods (formerly 14_master_spec_organization_periods.sql) =====
-- Master Spec seed, step 2 (BPMS-SEED-DATA-MASTER-SPEC v1.0, Spec 02/04, D02/D03): CN-HN roster and the 2027 period tree.
-- Runs after Acceptance/01_dashboard.sql and does not depend on it: the two Sales accounts are created here when it has not run, and reused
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
-- and the acceptance fixture (Acceptance/01_dashboard.sql) dates NV046-SO history before its HireDate, a known D12 / T20 case).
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

-- ===== Credit KPIs and Profile B (formerly 15_master_spec_kpi_profile_b.sql) =====
-- Master Spec seed (BPMS-SEED-DATA-MASTER-SPEC v1.3, D20, Spec 01 §1.1, §14.B): the two approved credit KPIs
-- and Profile B. File 01 and the acceptance dashboard are not touched; KPI_LOAN_DISB (Sales referral) stays in the catalog for history, ends
-- with 2026 (P6Z-06A below) and is not part of Profile B. LOAN_REFERRAL is not used for direct disbursement.

-- D20 codes. A code that already exists with the same definition is reused; one with a different meaning aborts the
-- seed (BLOCKED) instead of being overwritten.
INSERT INTO kpi_definition (id, kpi_group_id, code, name, description, unit, aggregation_type, direction,
                            conversion_basis, unit_size, allow_incentive, max_achievement_percent)
SELECT v.id::uuid, g.id, v.code, v.name, v.description, 'VND', v.aggregation::kpi_aggregation_type,
       'HIGHER_BETTER', 'AMOUNT', 1000000, v.allow_incentive, v.max_achievement
FROM (VALUES
 ('5eed0000-0000-0000-0005-000000000127', 'KPI_DIRECT_LOAN_DISB', 'Giải ngân trực tiếp',
  'Tổng giải ngân trực tiếp hợp lệ; mỗi giao dịch giải ngân ghi nhận đúng một lần (D20)', 'SUM', TRUE, 110::numeric),
 ('5eed0000-0000-0000-0005-000000000128', 'KPI_LOAN_OUTSTANDING', 'Dư nợ cuối kỳ',
  'Dư nợ cuối kỳ lấy từ snapshot Core Banking hợp lệ theo RM và ngày chốt (D20)', 'BALANCE', FALSE, NULL::numeric)
) AS v(id, code, name, description, aggregation, allow_incentive, max_achievement)
JOIN kpi_group g ON g.code = 'SALES'
ON CONFLICT DO NOTHING;

-- T06 (user decision 22/12/2026): non-performing loan ratio, RATIO in %, lower is better, never weighted in a profile.
INSERT INTO kpi_definition (id, kpi_group_id, code, name, description, unit, aggregation_type, direction)
SELECT '5eed0000-0000-0000-0005-000000000129', g.id, 'KPI_NPL_RATIO', 'Tỷ lệ nợ xấu',
       'Dư nợ xấu / dư nợ cho vay tại ngày chốt cuối kỳ (tử và mẫu theo RM, không cộng nhiều mốc)', '%', 'RATIO', 'LOWER_BETTER'
FROM kpi_group g WHERE g.code = 'SALES'
ON CONFLICT DO NOTHING;

-- P6Z-06A: the ratio is withdrawn from the running catalog. Its targets and readings stay for the history and no profile
-- holds it, so no score moves; a reseed keeps it withdrawn.
UPDATE kpi_definition SET status = 'INACTIVE'
WHERE id = '5eed0000-0000-0000-0005-000000000129' AND code = 'KPI_NPL_RATIO' AND status = 'ACTIVE';

-- P6Z-06A: KPI_LOAN_DISB is withdrawn from 2027. The 2026 profiles score it, so its last period is 2026-Q4: every period
-- up to 31/12/2026 still counts it and no locked score moves. Without that quarter it is left as it is.
UPDATE kpi_definition k SET status = 'INACTIVE', effective_to_period_id = q.id
FROM evaluation_period q
WHERE q.period_type = 'QUARTER' AND q.start_date = DATE '2026-10-01' AND k.code = 'KPI_LOAN_DISB'
  AND (k.status = 'ACTIVE' OR (k.status = 'INACTIVE' AND k.effective_to_period_id IS NULL));

-- P6Z-05F: Focus KPIs of every 2027 year, quarter and month period: direct disbursement, loan outstanding, CASA, term
-- deposits and new customers. A choice already saved for a period is kept.
UPDATE evaluation_period SET focus_kpi_ids =
    '["5eed0000-0000-0000-0005-000000000127","5eed0000-0000-0000-0005-000000000128","5eed0000-0000-0000-0005-000000000106","5eed0000-0000-0000-0005-000000000108","5eed0000-0000-0000-0005-00000000010a"]'
WHERE focus_kpi_ids IS NULL AND period_type IN ('YEAR', 'QUARTER', 'MONTH')
  AND start_date >= DATE '2027-01-01' AND end_date <= DATE '2027-12-31';

-- Rolling migrations back past 20261118130133 remaps every BALANCE KPI to SUM. Restore only this seed's own row (same
-- id and code); a KPI_LOAN_OUTSTANDING created by anyone else is left to the guard below.
UPDATE kpi_definition SET aggregation_type = 'BALANCE'
WHERE id = '5eed0000-0000-0000-0005-000000000128' AND code = 'KPI_LOAN_OUTSTANDING' AND aggregation_type = 'SUM';

DO $$
DECLARE
    mismatch text;
BEGIN
    SELECT string_agg(k.code || '=' || k.aggregation_type || '/' || k.direction || '/' || k.unit || '/' || g.code, ', ')
    INTO mismatch
    FROM kpi_definition k
    JOIN kpi_group g ON g.id = k.kpi_group_id
    JOIN (VALUES ('KPI_DIRECT_LOAN_DISB', 'SUM'), ('KPI_LOAN_OUTSTANDING', 'BALANCE')) AS d(code, aggregation)
      ON d.code = k.code
    WHERE k.aggregation_type::text <> d.aggregation OR k.direction <> 'HIGHER_BETTER'
       OR trim(k.unit) <> 'VND' OR g.code <> 'SALES';
    IF mismatch IS NOT NULL THEN
        RAISE EXCEPTION 'BLOCKED: D20 KPI code exists with a different definition: %', mismatch;
    END IF;
END $$;

INSERT INTO kpi_definition_job_position (kpi_definition_id, job_position_id)
SELECT k.id, p.id
FROM kpi_definition k
JOIN job_position p ON p.code IN ('SALES', 'SALES_MANAGER', 'PGD_DIRECTOR')
WHERE k.code IN ('KPI_DIRECT_LOAN_DISB', 'KPI_LOAN_OUTSTANDING', 'KPI_NPL_RATIO')
ON CONFLICT DO NOTHING;

-- Profile B: a new version of EP-SALES from 01/01/2027; version 1 is left as it is. It stays DRAFT: the BALANCE Actual
-- source (Core Banking snapshot, BLOCK-01) has no data source or storage in the current schema, so it is not activated.
-- P3D-10: remember whether Profile B was already there before this run. A profile that exists belongs to its users
-- (DRAFT edits, approval); the seed never rewrites it and only warns when it no longer matches Master Spec B.
CREATE TEMP TABLE ms15_b_existed ON COMMIT DROP AS
SELECT EXISTS (SELECT 1 FROM evaluation_profile WHERE id = '5eed0000-0000-0000-0002-000000000006') AS existed;

INSERT INTO evaluation_profile (id, job_position_id, code, name, description, version, effective_from, effective_to, status)
SELECT '5eed0000-0000-0000-0002-000000000006', p.id, 'EP-SALES', 'Hồ sơ đánh giá Sales - Profile B',
       'Master Spec v1.3 trọng số B: giải ngân trực tiếp 6%, dư nợ cuối kỳ 6% nhóm kinh doanh; chờ nguồn snapshot dư nợ',
       2, '2027-01-01', '2027-12-31', 'DRAFT'
FROM job_position p
WHERE p.code = 'SALES'
ON CONFLICT DO NOTHING;

-- SD-KPI-02 (21/12/2026): one SALES profile per year, effective_to inclusive as the services read it
-- (EffectiveTo >= period start). A 2025 ends 2025-12-31 and is INACTIVE today; A 2026 stays ACTIVE until
-- 2026-12-31; B 2027 stays DRAFT (SD-KPI-01). Only a profile still in its seed baseline is touched, so a
-- rerun never undoes what a user did in the application. EP-SALES-MANAGER is reconciled separately (open-ended).
UPDATE evaluation_profile SET effective_to = '2025-12-31', status = 'INACTIVE'
WHERE id = '5eed0000-0000-0000-0002-000000000003' AND effective_to IS NULL AND status = 'ACTIVE';
UPDATE evaluation_profile SET effective_to = '2026-12-31'
WHERE id = '5eed0000-0000-0000-0002-000000000001' AND effective_to IS NULL AND status = 'ACTIVE';
UPDATE evaluation_profile SET effective_to = '2027-12-31'
WHERE id = '5eed0000-0000-0000-0002-000000000006' AND effective_to IS NULL AND status = 'DRAFT';
-- SD-KPI-02 simulated approval dates (KPI Phase 2 contract §11): A 2025 approved 20/12/2024, A 2026 approved
-- 20/12/2025, EP-SALES-MANAGER 2026 approved 20/12/2025 (P5Z-03, simulated). B stays NULL while DRAFT.
UPDATE evaluation_profile SET approved_at = TIMESTAMPTZ '2024-12-20 09:00:00+07'
WHERE id = '5eed0000-0000-0000-0002-000000000003' AND approved_at IS NULL AND status = 'INACTIVE';
UPDATE evaluation_profile SET approved_at = TIMESTAMPTZ '2025-12-20 09:00:00+07'
WHERE id IN ('5eed0000-0000-0000-0002-000000000001', '5eed0000-0000-0000-0002-000000000005')
  AND approved_at IS NULL AND status = 'ACTIVE';

-- Groups 70/20/10, then 17 business KPIs (2×7 + 11×6 + 4×5 = 100) and 3 + 3 quality and compliance KPIs.
INSERT INTO evaluation_profile_item (id, evaluation_profile_id, parent_item_id, kpi_definition_id, name, weight_percent, display_order)
SELECT md5('master-spec-profile-b:' || i.item_key)::uuid,
       ep.id,
       CASE WHEN i.parent_key IS NULL THEN NULL ELSE md5('master-spec-profile-b:' || i.parent_key)::uuid END,
       k.id, i.name, i.weight, i.display_order
FROM (VALUES
 ('SALES', NULL, NULL, 'Kinh doanh', 70, 1),
 ('SERVICE_QUALITY', NULL, NULL, 'Chất lượng dịch vụ', 20, 2),
 ('COMPLIANCE', NULL, NULL, 'Tuân thủ', 10, 3),
 ('KPI_CASA', 'SALES', 'KPI_CASA', NULL, 7, 1),
 ('KPI_TERM_DEP', 'SALES', 'KPI_TERM_DEP', NULL, 7, 2),
 ('KPI_AUTO_SAVING', 'SALES', 'KPI_AUTO_SAVING', NULL, 6, 3),
 ('KPI_ACC_OPEN', 'SALES', 'KPI_ACC_OPEN', NULL, 6, 4),
 ('KPI_CARD_CREDIT', 'SALES', 'KPI_CARD_CREDIT', NULL, 6, 5),
 ('KPI_CARD_DEBIT', 'SALES', 'KPI_CARD_DEBIT', NULL, 5, 6),
 ('KPI_CARD_ACTIVE', 'SALES', 'KPI_CARD_ACTIVE', NULL, 6, 7),
 ('KPI_EBANK_ACTIVE', 'SALES', 'KPI_EBANK_ACTIVE', NULL, 5, 8),
 ('KPI_QR', 'SALES', 'KPI_QR', NULL, 5, 9),
 ('KPI_INSURANCE', 'SALES', 'KPI_INSURANCE', NULL, 6, 10),
 ('KPI_INSURANCE_CNT', 'SALES', 'KPI_INSURANCE_CNT', NULL, 6, 11),
 ('KPI_FX_FEE', 'SALES', 'KPI_FX_FEE', NULL, 5, 12),
 ('KPI_NEW_CUST', 'SALES', 'KPI_NEW_CUST', NULL, 6, 13),
 ('KPI_CROSS_SELL', 'SALES', 'KPI_CROSS_SELL', NULL, 6, 14),
 ('KPI_LEAD_CONV', 'SALES', 'KPI_LEAD_CONV', NULL, 6, 15),
 ('KPI_DIRECT_LOAN_DISB', 'SALES', 'KPI_DIRECT_LOAN_DISB', NULL, 6, 16),
 ('KPI_LOAN_OUTSTANDING', 'SALES', 'KPI_LOAN_OUTSTANDING', NULL, 6, 17),
 ('KPI_CSAT', 'SERVICE_QUALITY', 'KPI_CSAT', NULL, 34, 1),
 ('KPI_1STAR_RATE', 'SERVICE_QUALITY', 'KPI_1STAR_RATE', NULL, 33, 2),
 ('KPI_COMPLAINT', 'SERVICE_QUALITY', 'KPI_COMPLAINT', NULL, 33, 3),
 ('KPI_RISK_SEVERE', 'COMPLIANCE', 'KPI_RISK_SEVERE', NULL, 34, 1),
 ('KPI_TRAINING', 'COMPLIANCE', 'KPI_TRAINING', NULL, 33, 2),
 ('KPI_DOC_COMPLIANCE', 'COMPLIANCE', 'KPI_DOC_COMPLIANCE', NULL, 33, 3)
) AS i(item_key, parent_key, kpi_code, name, weight, display_order)
JOIN evaluation_profile ep ON ep.code = 'EP-SALES' AND ep.version = 2
LEFT JOIN kpi_definition k ON k.code = i.kpi_code
ORDER BY i.parent_key NULLS FIRST, i.display_order
ON CONFLICT DO NOTHING;

-- §14.B guard: 23 scored KPIs (17 business), each sibling set totals 100, groups 70/20/10, each D20 code once and
-- KPI_LOAN_DISB absent. On the run that creates Profile B a violation aborts the seed. On a later run the profile is
-- the users' (P3D-10): a difference is reported as PRESERVED_USER_CHANGE and the seed goes on; nothing in the seed
-- depends on B's weights (no 2027 evaluation is generated), so no dependent part is blocked.
DO $$
DECLARE
    profile_id uuid;
    actual text;
BEGIN
    SELECT id INTO profile_id FROM evaluation_profile WHERE code = 'EP-SALES' AND version = 2;
    IF profile_id IS NULL THEN
        RAISE EXCEPTION 'BLOCKED: Profile B (EP-SALES v2) was not created';
    END IF;

    SELECT concat_ws(',',
        (SELECT string_agg(name || '=' || weight_percent::int, '/' ORDER BY display_order)
         FROM evaluation_profile_item WHERE evaluation_profile_id = profile_id AND parent_item_id IS NULL),
        'scored=' || (SELECT count(*) FROM evaluation_profile_item
                      WHERE evaluation_profile_id = profile_id AND kpi_definition_id IS NOT NULL),
        (SELECT string_agg(g.name || ':' || c.n || '/' || c.total, ',' ORDER BY g.display_order)
         FROM evaluation_profile_item g
         JOIN LATERAL (SELECT count(*) AS n, sum(weight_percent)::int AS total
                       FROM evaluation_profile_item c WHERE c.parent_item_id = g.id) c ON TRUE
         WHERE g.evaluation_profile_id = profile_id AND g.parent_item_id IS NULL),
        (SELECT string_agg(k.code || 'x' || n, ',' ORDER BY k.code)
         FROM kpi_definition k
         LEFT JOIN LATERAL (SELECT count(*) AS n FROM evaluation_profile_item i
                            WHERE i.evaluation_profile_id = profile_id AND i.kpi_definition_id = k.id) i ON TRUE
         WHERE k.code IN ('KPI_DIRECT_LOAN_DISB', 'KPI_LOAN_DISB', 'KPI_LOAN_OUTSTANDING')))
    INTO actual;
    IF actual IS DISTINCT FROM
        'Kinh doanh=70/Chất lượng dịch vụ=20/Tuân thủ=10,scored=23,Kinh doanh:17/100,Chất lượng dịch vụ:3/100,'
        || 'Tuân thủ:3/100,KPI_DIRECT_LOAN_DISBx1,KPI_LOAN_DISBx0,KPI_LOAN_OUTSTANDINGx1' THEN
        IF (SELECT existed FROM ms15_b_existed) THEN
            RAISE WARNING 'PRESERVED_USER_CHANGE: Profile B (EP-SALES v2, status %) differs from Master Spec B and is kept: %',
                (SELECT status FROM evaluation_profile WHERE id = profile_id), actual;
        ELSE
            RAISE EXCEPTION 'Profile B weights do not match Master Spec B: %', actual;
        END IF;
    END IF;
END $$;

-- D20 mapping (approved 20/12/2026): direct disbursement Work and its Core Banking product code. GIAI_NGAN /
-- LOAN_REFERRAL stay as they are for referral history. The mapping is in effect from 01/01/2025 so dated history
-- (D04) and the 29/12/2026 tranche of T04 find it; Profile B (scoring) still starts on 01/01/2027, so 2026 scores, built
-- on EP-SALES v1 which has no KPI_DIRECT_LOAN_DISB, do not change.
INSERT INTO work_type (id, code, name, description, product_code)
VALUES ('5eed0000-0000-0000-000c-000000000020', 'WT_DIRECT_LOAN', 'Giải ngân khoản vay trực tiếp',
        'Hồ sơ vay do RM trực tiếp xử lý; mỗi đợt giải ngân là một giao dịch riêng (D20)', 'DIRECT_LOAN_DISB')
ON CONFLICT DO NOTHING;

DO $$
BEGIN
    IF EXISTS (SELECT 1 FROM work_type WHERE (code = 'WT_DIRECT_LOAN' OR product_code = 'DIRECT_LOAN_DISB')
               AND id <> '5eed0000-0000-0000-000c-000000000020') THEN
        RAISE EXCEPTION 'BLOCKED: WT_DIRECT_LOAN / DIRECT_LOAN_DISB already exists outside File 05';
    END IF;
END $$;

INSERT INTO work_type_kpi (id, work_type_id, kpi_definition_id, is_required, multiplier, effective_from)
SELECT '5eed0000-0000-0000-000d-000000000020', '5eed0000-0000-0000-000c-000000000020', k.id, TRUE, 1.0, DATE '2025-01-01'
FROM kpi_definition k WHERE k.code = 'KPI_DIRECT_LOAN_DISB'
ON CONFLICT DO NOTHING;

INSERT INTO job_position_work_type (job_position_id, work_type_id)
SELECT p.id, '5eed0000-0000-0000-000c-000000000020' FROM job_position p WHERE p.code = 'SALES'
ON CONFLICT DO NOTHING;
