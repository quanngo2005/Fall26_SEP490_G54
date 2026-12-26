-- Master Spec seed, File 18 (BPMS-SEED-DATA-MASTER-SPEC v1.3, Spec 05, Spec 07 §7.1-7.2, D05/D11/D12/D14/D16):
-- non-campaign Work of the CN-HN RM in the demo month (01/01/2027 up to the day before bpms.business_date).
--
-- * Spec 05 groups with an existing SALES WorkType only: customers outside campaigns, deposits, direct credit (D20),
--   credit cards, insurance, digital/QR. Customer care, after-disbursement and internal Work have no WorkType and are
--   not invented (reported as missing).
-- * Slots are laid out over the whole month and then cut at the business date, so a slot keeps its day, code and
--   customer when the business date moves forward (N-01); states this file owns only move forward.
-- * Only states reached without a ledger are written here: NEW, IN_PROGRESS, OVERDUE (deadline passed, OverdueJob) and
--   CANCELLED with a reason. A slot that needs the submission / verification services (ledger, D11) is written as NEW
--   with the key [MS-POST:demo:<code>] in its description; the DbMigrator post-seed step takes it through the services.
-- * Same keys and deterministic values as File 17 (md5 of a business key and bpms.random_seed).

CREATE TEMP TABLE ms18_cfg ON COMMIT DROP AS
SELECT COALESCE(NULLIF(current_setting('bpms.business_date', true), ''), '2027-01-18')::date AS business_date,
       COALESCE(NULLIF(current_setting('bpms.random_seed', true), ''), '49054') AS random_seed;

-- Group mix per department (Spec 05 base per RM per month) and the reference deadline in working days (Spec 07).
CREATE TEMP TABLE ms18_group (grp text, ts int, cb int, cl int, hd int, deadline_days int, work_types text[]) ON COMMIT DROP;
INSERT INTO ms18_group VALUES
 ('NEW_CUSTOMER', 10, 14, 7, 10, 7, ARRAY['WT_NEW_CUSTOMER', 'WT_ACCOUNT_OPEN']),
 ('DEPOSIT', 12, 8, 16, 7, 7, ARRAY['WT_TERM_DEPOSIT', 'WT_TERM_DEPOSIT', 'WT_DEPOSIT']),
 ('CREDIT_CARD', 6, 5, 4, 5, 10, ARRAY['THE_TD_CLASSIC', 'THE_TD_CLASSIC', 'THE_TD_CLASSIC', 'THE_TD_GOLD', 'THE_TD_PLATINUM']),
 ('INSURANCE', 5, 3, 6, 3, 14, ARRAY['WT_INSURANCE']),
 ('DIRECT_LOAN', 9, 8, 8, 13, 15, ARRAY['WT_DIRECT_LOAN']),
 ('DIGITAL', 5, 10, 4, 6, 5, ARRAY['WT_EBANKING', 'WT_QR_MERCHANT', 'WT_AUTO_SAVING', 'WT_CARD_DEBIT_STD']);

-- The 28 RM come from File 17 (ms17_rm is still alive in this transaction).
CREATE TEMP TABLE ms18_slot ON COMMIT DROP AS
WITH win AS (
    SELECT r.*, g.grp, g.deadline_days, g.work_types, cfg.business_date, cfg.random_seed,
           GREATEST(DATE '2027-01-04', COALESCE(r.hire_date, DATE '2027-01-04')) AS from_day,  -- 01/01 is a holiday
           DATE '2027-01-31' AS to_day,
           CASE r.dept_code WHEN 'CN-HN-TS' THEN g.ts WHEN 'CN-HN-PGD-CB' THEN g.cb WHEN 'CN-HN-PGD-CL' THEN g.cl ELSE g.hd END AS base
    FROM ms17_rm r CROSS JOIN ms18_group g CROSS JOIN ms18_cfg cfg
    WHERE cfg.business_date > DATE '2027-01-04'
), sized AS (
    SELECT w.*, round(w.base * w.volume_factor * (w.to_day - w.from_day + 1) / 31.0
                      * (90 + abs(hashtext(w.grp || w.rm_code || w.random_seed)) % 21) / 100.0)::int AS n
    FROM win w WHERE w.to_day >= w.from_day
), picked AS (
    SELECT s.*, k, '2027-01:' || s.rm_code || ':' || s.grp || ':' || k AS slot_key,
           s.from_day + abs(hashtext('day18' || s.rm_code || s.grp || k || s.random_seed)) % (s.to_day - s.from_day + 1) AS raw_day
    FROM sized s CROSS JOIN generate_series(1, s.n) AS k
), dated AS (
    SELECT p.*,
           CASE WHEN extract(isodow FROM p.raw_day) < 6 THEN p.raw_day
                WHEN p.raw_day - (extract(isodow FROM p.raw_day)::int - 5) >= p.from_day THEN p.raw_day - (extract(isodow FROM p.raw_day)::int - 5)
                ELSE p.raw_day + (8 - extract(isodow FROM p.raw_day))::int END AS work_day
    FROM picked p
)
SELECT d.slot_key, d.rm_code, d.rm_idx, d.employee_id, d.grp, d.business_date, d.random_seed,
       d.work_types[1 + abs(hashtext('wt' || d.slot_key || d.random_seed)) % array_length(d.work_types, 1)] AS work_type_code,
       (d.work_day + time '08:15' + make_interval(mins => abs(hashtext('min18' || d.slot_key || d.random_seed)) % 480))
           AT TIME ZONE 'Asia/Ho_Chi_Minh' AS assigned_at,
       d.work_day AS start_day,
       -- deadline in working days -> calendar days (5 working days per week)
       d.work_day + (d.deadline_days * 7 + 4) / 5 AS due_day,
       d.business_date - d.work_day AS age_days,
       abs(hashtext('state18' || d.slot_key || d.random_seed)) % 100 AS roll
FROM dated d
WHERE d.work_day < d.business_date;

-- Outcome by elapsed time (Spec 07 §7.2 demo-month mix: about 10% NEW, 24% IN_PROGRESS, 5% OVERDUE, 5% CANCELLED; the
-- remaining 56% are submitted/verified/done and need the services).
ALTER TABLE ms18_slot ADD COLUMN status text;
UPDATE ms18_slot s SET status = CASE
    WHEN s.roll < 5 AND s.age_days >= 2 THEN 'CANCELLED'
    WHEN s.due_day + 1 < s.business_date AND s.roll < 25 THEN 'OVERDUE'
    WHEN s.due_day < s.business_date AND s.roll >= 25 THEN 'NEEDS_SERVICE'
    WHEN s.age_days <= 1 OR s.roll < 30 THEN 'NEW'
    WHEN s.roll < 75 THEN 'IN_PROGRESS'
    ELSE 'NEEDS_SERVICE' END;

CREATE TEMP TABLE ms18_skipped ON COMMIT DROP AS
SELECT grp, count(*) AS n FROM ms18_slot WHERE status = 'NEEDS_SERVICE' GROUP BY grp;

-- Customers: a new-customer Work opens a new CIF ('02' + RM + sequence); other products go to an existing customer of the
-- same RM met before (multi-product), else open a new CIF.
CREATE TEMP TABLE ms18_work ON COMMIT DROP AS
SELECT s.*, '02' || lpad(s.rm_idx::text, 2, '0') || lpad(row_number() OVER (PARTITION BY s.rm_code ORDER BY s.assigned_at, s.slot_key)::text, 6, '0') AS new_cif,
       'W-MS-2027-01-' || s.rm_code || '-' || lpad(row_number() OVER (PARTITION BY s.rm_code ORDER BY s.assigned_at, s.slot_key)::text, 4, '0') AS code
FROM ms18_slot s;

ALTER TABLE ms18_work ADD COLUMN customer_cif text;
UPDATE ms18_work m SET customer_cif = COALESCE(
    CASE WHEN m.grp <> 'NEW_CUSTOMER' THEN
        (SELECT w.customer_cif FROM work w
         WHERE w.assignee_employee_id = m.employee_id AND w.customer_cif IS NOT NULL AND w.assigned_at < m.assigned_at
           AND w.code NOT LIKE 'W-MS-2027-01-%'  -- this file's own Works exist only on a rerun: same pick as a fresh DB
         ORDER BY md5(w.customer_cif || m.slot_key) LIMIT 1) END,
    m.new_cif);

INSERT INTO work (id, work_type_id, assignee_employee_id, created_by, code, title, description, priority, estimated_hours,
                  planned_start_date, planned_end_date, status, assigned_at, updated_at, customer_cif, customer_name)
SELECT md5('ms-demo-work:' || m.slot_key)::uuid, wt.id, m.employee_id, COALESCE(e.manager_id, e.id), m.code,
       wt.name || ' - ' || pg_temp.ms17_customer_name(m.customer_cif, m.random_seed),
       CASE WHEN m.status = 'NEEDS_SERVICE' THEN '[MS-POST:demo:' || m.code || '] ' ELSE '' END
           || 'Khách hàng ngoài chiến dịch. Mã KH: ' || m.customer_cif || '. Sản phẩm: ' || wt.name || '.',
       (CASE WHEN m.grp IN ('CREDIT_CARD', 'INSURANCE') THEN 'HIGH' ELSE 'MEDIUM' END)::work_priority, 2,
       m.start_day, m.due_day, (CASE WHEN m.status = 'NEEDS_SERVICE' THEN 'NEW' ELSE m.status END)::work_status, m.assigned_at,
       CASE m.status WHEN 'NEW' THEN m.assigned_at WHEN 'NEEDS_SERVICE' THEN m.assigned_at
                     WHEN 'OVERDUE' THEN (m.due_day + 1)::timestamp AT TIME ZONE 'Asia/Ho_Chi_Minh' + interval '7 hours'
                     ELSE m.assigned_at + interval '2 hours' END,
       m.customer_cif, pg_temp.ms17_customer_name(m.customer_cif, m.random_seed)
FROM ms18_work m
JOIN work_type wt ON wt.code = m.work_type_code
JOIN employee e ON e.id = m.employee_id
-- A later business date moves a Work of this file forward from NEW/IN_PROGRESS only, and hands a slot over to the
-- post-seed step (key in the description) once it needs the services; a Work the services already moved is left alone.
ON CONFLICT (id) DO UPDATE SET
    status = CASE WHEN EXCLUDED.description LIKE '[MS-POST:%' THEN work.status ELSE EXCLUDED.status END,
    description = EXCLUDED.description,
    updated_at = CASE WHEN EXCLUDED.description LIKE '[MS-POST:%' THEN work.updated_at ELSE EXCLUDED.updated_at END
WHERE work.status IN ('NEW', 'IN_PROGRESS')
  AND (work.description IS DISTINCT FROM EXCLUDED.description
       OR (EXCLUDED.description NOT LIKE '[MS-POST:%' AND work.status <> EXCLUDED.status));

-- Activity as WorkService writes it: assignment, start, cancel with reason, overdue by the job (no actor).
INSERT INTO work_activity (id, work_id, actor_employee_id, action, message, created_at)
SELECT md5('ms-activity:' || a.key || ':' || m.slot_key)::uuid, md5('ms-demo-work:' || m.slot_key)::uuid, a.actor, a.action, a.message, a.at
FROM ms18_work m
JOIN work w ON w.id = md5('ms-demo-work:' || m.slot_key)::uuid
CROSS JOIN LATERAL (VALUES
    ('assigned', w.created_by, 'ASSIGNED', 'Việc được giao', m.assigned_at),
    ('start', m.employee_id, 'STATUS_CHANGED', 'Chuyển sang Đang thực hiện',
        CASE WHEN m.status IN ('IN_PROGRESS', 'OVERDUE') THEN m.assigned_at + interval '1 hour' END),
    ('cancel', m.employee_id, 'STATUS_CHANGED', 'Hủy công việc: Khách hàng chưa có nhu cầu',
        CASE WHEN m.status = 'CANCELLED' THEN m.assigned_at + interval '2 hours' END),
    ('overdue', NULL::uuid, 'STATUS_CHANGED', 'Công việc quá hạn',
        CASE WHEN m.status = 'OVERDUE' THEN (m.due_day + 1)::timestamp AT TIME ZONE 'Asia/Ho_Chi_Minh' + interval '7 hours' END)
) AS a(key, actor, action, message, at)
WHERE a.at IS NOT NULL AND a.at < m.business_date::timestamp AT TIME ZONE 'Asia/Ho_Chi_Minh'
ON CONFLICT DO NOTHING;
