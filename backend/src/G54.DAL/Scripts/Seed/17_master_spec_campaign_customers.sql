-- Master Spec seed, File 17 (BPMS-SEED-DATA-MASTER-SPEC v1.3, Spec 05, Spec 07 §7.1, Spec 08 §8.1, D05/D12/D14/D16):
-- CN-HN campaigns, campaign customers (CIF + pseudonymous name), one lead Work per customer and its Activity history,
-- plus CIF and Activity for the existing CN-HN seed Works of files 07/09.
--
-- Rules followed here:
-- * Dates come from bpms.business_date (DatabaseSeeder sets it, default 2027-01-18); nothing happens on or after it and
--   nothing happens before an RM's hire date. Values come from md5 of a stable business key and bpms.random_seed (D16).
-- * Only states the services produce without a ledger are written: NOT_CONTACTED/CALLED/APPOINTMENT_SET/MET with the lead
--   Work NEW/IN_PROGRESS, and lead Works CANCELLED when a campaign is completed (CampaignService.CompleteAsync).
--   CLOSED (conversion with transaction codes), submissions, verification and ledger go through
--   WorkTransactionService/RecordImportedAsync and are not inserted here (D11) - reported as BLOCKED.
-- * No phone, address or other PII is stored for customers (Spec 05).

CREATE TEMP TABLE ms17_cfg ON COMMIT DROP AS
SELECT COALESCE(NULLIF(current_setting('bpms.business_date', true), ''), '2027-01-18')::date AS business_date,
       COALESCE(NULLIF(current_setting('bpms.random_seed', true), ''), '49054') AS random_seed;

-- Spec 04 roster with the Spec 05 department base and the Spec 08 behaviour level (relative Work volume / 80).
CREATE TEMP TABLE ms17_rm ON COMMIT DROP AS
SELECT r.rm_code, r.rm_idx, r.dept_code, r.level, e.id AS employee_id, e.hire_date,
       CASE r.dept_code WHEN 'CN-HN-TS' THEN 20 WHEN 'CN-HN-PGD-CB' THEN 28 WHEN 'CN-HN-PGD-CL' THEN 16 ELSE 22 END AS lead_base,
       CASE r.level WHEN 'Top' THEN 95 WHEN 'High' THEN 90 WHEN 'Stable' THEN 82 WHEN 'Average' THEN 76 WHEN 'Risk' THEN 68 ELSE 55 END / 80.0 AS volume_factor
FROM (VALUES
 ('NV004', 1, 'CN-HN-TS', 'High'), ('NV002', 2, 'CN-HN-TS', 'Top'), ('NV005', 3, 'CN-HN-TS', 'Stable'),
 ('NV006', 4, 'CN-HN-TS', 'Average'), ('NV012', 5, 'CN-HN-TS', 'High'), ('NV046-SO', 6, 'CN-HN-TS', 'Risk'),
 ('NV047-SO', 7, 'CN-HN-TS', 'Average'), ('NV007', 8, 'CN-HN-TS', 'Top'), ('NV008', 9, 'CN-HN-TS', 'High'),
 ('NV009', 10, 'CN-HN-TS', 'Stable'), ('NV010', 11, 'CN-HN-TS', 'Stable'), ('NV016', 12, 'CN-HN-TS', 'Low'),
 ('NV019', 13, 'CN-HN-PGD-CB', 'High'), ('NV017', 14, 'CN-HN-PGD-CB', 'Stable'), ('NV024', 15, 'CN-HN-PGD-CB', 'Average'),
 ('NV025', 16, 'CN-HN-PGD-CB', 'Stable'), ('NV026', 17, 'CN-HN-PGD-CB', 'Top'), ('NV027', 18, 'CN-HN-PGD-CB', 'Average'),
 ('NV028', 19, 'CN-HN-PGD-CB', 'Risk'), ('NV029', 20, 'CN-HN-PGD-CB', 'Risk'),
 ('NV003', 21, 'CN-HN-PGD-CL', 'High'), ('NV020', 22, 'CN-HN-PGD-CL', 'Stable'), ('NV021', 23, 'CN-HN-PGD-CL', 'Average'),
 ('NV030', 24, 'CN-HN-PGD-CL', 'Low'),
 ('NV032', 25, 'CN-HN-PGD-HD', 'Stable'), ('NV033', 26, 'CN-HN-PGD-HD', 'Stable'), ('NV034', 27, 'CN-HN-PGD-HD', 'Average'),
 ('NV035', 28, 'CN-HN-PGD-HD', 'Risk')
) AS r(rm_code, rm_idx, dept_code, level)
JOIN employee e ON e.employee_code = r.rm_code AND e.status = 'ACTIVE';

DO $$
BEGIN
    IF (SELECT count(*) FROM ms17_rm) <> 28 THEN
        RAISE EXCEPTION 'File 17: the 28 Spec 04 RM are not all active';
    END IF;
    -- D15: a campaign code of this seed that belongs to another source stops the seed instead of being reused.
    IF EXISTS (SELECT 1 FROM business_campaign c
               WHERE c.code LIKE 'CMP-HN-%' AND c.id <> md5('ms-campaign:' || c.code)::uuid) THEN
        RAISE EXCEPTION 'File 17 stopped: a CMP-HN-* campaign exists outside this seed';
    END IF;
END $$;

-- One campaign per department and quarter, 2025-Q1 to 2027-Q1. The product of each department's campaign is an existing
-- WorkType whose KPI is linked to the objective of that year (no WorkType is invented).
CREATE TEMP TABLE ms17_campaign ON COMMIT DROP AS
SELECT md5('ms-campaign:' || c.code)::uuid AS id, c.*
FROM (
    SELECT 'CMP-HN-' || d.short || '-' || y || 'Q' || q AS code, d.dept_code, d.short, d.manager_code, d.work_type_code,
           d.theme, y AS year_no, q AS quarter_no,
           GREATEST(make_date(y, q * 3 - 2, 1), CASE WHEN y = 2027 THEN DATE '2027-01-04' END) AS start_date,
           (make_date(y, q * 3 - 2, 1) + interval '3 months' - interval '1 day')::date AS end_date
    FROM (VALUES ('CN-HN-TS', 'TS', 'NV011', 'WT_NEW_CUSTOMER', 'Phát triển khách hàng mới'),
                 ('CN-HN-PGD-CB', 'CB', 'NV018', 'WT_ACCOUNT_OPEN', 'Mở tài khoản thanh toán'),
                 ('CN-HN-PGD-CL', 'CL', 'NV015', 'WT_DEPOSIT', 'Tăng trưởng tiền gửi thanh toán'),
                 ('CN-HN-PGD-HD', 'HD', 'NV031', 'WT_NEW_CUSTOMER', 'Khách hàng mới khu vực Hoàng Diệu')
         ) AS d(dept_code, short, manager_code, work_type_code, theme)
    CROSS JOIN generate_series(2025, 2027) AS y
    CROSS JOIN generate_series(1, 4) AS q
    WHERE y < 2027 OR q = 1
) c;

INSERT INTO objective_kpi (id, business_objective_id, kpi_definition_id)
SELECT md5('ms-objective-kpi:' || o.code || ':' || k.code)::uuid, o.id, k.id
FROM business_objective o
JOIN kpi_definition k ON k.code IN ('KPI_NEW_CUST', 'KPI_CASA')
WHERE o.code IN ('OBJ-2025-TT', 'OBJ-2026-TT', 'OBJ-2027-HN')
  AND NOT EXISTS (SELECT 1 FROM objective_kpi x WHERE x.business_objective_id = o.id AND x.kpi_definition_id = k.id);

INSERT INTO business_campaign (id, business_objective_id, code, name, description, start_date, end_date, status,
                               created_by, owner_department_id)
SELECT c.id, o.id, c.code, c.theme || ' Q' || c.quarter_no || '/' || c.year_no,
       'Chiến dịch quý của ' || d.name || ' (Master Spec v1.3, Spec 05)', c.start_date, c.end_date,
       CASE WHEN c.end_date < cfg.business_date THEN 'COMPLETED' ELSE 'RUNNING' END::business_campaign_status,
       m.id, d.id
FROM ms17_campaign c
CROSS JOIN ms17_cfg cfg
JOIN department d ON d.code = c.dept_code
JOIN employee m ON m.employee_code = c.manager_code
JOIN business_objective o ON o.code = CASE c.year_no WHEN 2025 THEN 'OBJ-2025-TT' WHEN 2026 THEN 'OBJ-2026-TT' ELSE 'OBJ-2027-HN' END
WHERE c.start_date < cfg.business_date
-- A later business date completes a campaign this seed left running (N-01); nothing else is touched.
ON CONFLICT (id) DO UPDATE SET status = EXCLUDED.status
WHERE business_campaign.status = 'RUNNING' AND EXCLUDED.status = 'COMPLETED';

-- Rolling migrations back past 20261124050823_CampaignLeadWorks drops business_campaign.created_by and the Up re-adds it
-- empty; restore the creator of this seed's own campaigns (same id and code) so lead Works keep a creator.
UPDATE business_campaign bc SET created_by = m.id
FROM ms17_campaign c JOIN employee m ON m.employee_code = c.manager_code
WHERE bc.id = c.id AND bc.code = c.code AND bc.created_by IS NULL;

INSERT INTO campaign_work_type (id, business_campaign_id, work_type_id)
SELECT md5('ms-campaign-wt:' || c.code)::uuid, c.id, wt.id
FROM ms17_campaign c
JOIN business_campaign bc ON bc.id = c.id
JOIN work_type wt ON wt.code = c.work_type_code
ON CONFLICT DO NOTHING;

-- Participants: the department's RM who had joined before the campaign ended (D12).
INSERT INTO participant (id, business_campaign_id, employee_id)
SELECT md5('ms-participant:' || c.code || ':' || r.rm_code)::uuid, c.id, r.employee_id
FROM ms17_campaign c
JOIN business_campaign bc ON bc.id = c.id
JOIN ms17_rm r ON r.dept_code = c.dept_code AND (r.hire_date IS NULL OR r.hire_date <= c.end_date)
ON CONFLICT DO NOTHING;

-- Lead slots: per campaign, RM and month, Spec 05 base × Spec 08 volume factor × share of the month the RM could work
-- (campaign window, hire date), ±10% deterministic variation. Assigned on a working day, 08:30-16:30.
-- Slots are laid out over the whole campaign window and only then cut at the business date, so a slot keeps its day,
-- customer and Work code when the business date moves forward (N-01).
CREATE TEMP TABLE ms17_slot ON COMMIT DROP AS
SELECT * FROM (
WITH month_window AS (
    SELECT c.id AS campaign_id, c.code, c.start_date AS campaign_start, r.*, m::date AS month_start,
           GREATEST(m::date, c.start_date, COALESCE(r.hire_date, c.start_date)) AS from_day,
           LEAST((m + interval '1 month' - interval '1 day')::date, c.end_date) AS to_day,
           (m + interval '1 month' - interval '1 day')::date - m::date + 1 AS month_days, cfg.random_seed
    FROM ms17_campaign c
    CROSS JOIN ms17_cfg cfg
    JOIN participant p ON p.business_campaign_id = c.id
    JOIN ms17_rm r ON r.employee_id = p.employee_id
    CROSS JOIN generate_series(date_trunc('month', c.start_date), c.end_date, interval '1 month') AS m
), sized AS (
    SELECT w.*, round(w.lead_base * w.volume_factor * (w.to_day - w.from_day + 1) / w.month_days
                * (90 + abs(hashtext(w.code || w.rm_code || w.month_start || w.random_seed)) % 21) / 100.0)::int AS n
    FROM month_window w
    WHERE w.to_day >= w.from_day
), picked AS (
    SELECT s.*, k, s.code || ':' || s.rm_code || ':' || to_char(s.month_start, 'YYYYMM') || ':' || k AS slot_key,
           s.from_day + abs(hashtext('day' || s.code || s.rm_code || s.month_start || k || s.random_seed)) % (s.to_day - s.from_day + 1) AS raw_day
    FROM sized s CROSS JOIN generate_series(1, s.n) AS k
)
SELECT p.campaign_id, p.code AS campaign_code, p.campaign_start, p.rm_code, p.rm_idx, p.employee_id, p.dept_code,
       p.slot_key, p.random_seed,
       -- Saturday/Sunday move to the next Monday unless that leaves the window, then to the previous Friday.
       (CASE WHEN extract(isodow FROM p.raw_day) < 6 THEN p.raw_day
             WHEN p.raw_day + (8 - extract(isodow FROM p.raw_day))::int <= p.to_day THEN p.raw_day + (8 - extract(isodow FROM p.raw_day))::int
             ELSE p.raw_day - (extract(isodow FROM p.raw_day)::int - 5) END
        + time '08:30' + make_interval(mins => abs(hashtext('min' || p.slot_key || p.random_seed)) % 480)) AT TIME ZONE 'Asia/Ho_Chi_Minh' AS assigned_at,
       abs(hashtext('kind' || p.slot_key || p.random_seed)) % 22 < 4 AS cross_sell,
       abs(hashtext('funnel' || p.slot_key || p.random_seed)) % 1000 AS funnel
FROM picked p
) slot
WHERE (slot.assigned_at AT TIME ZONE 'Asia/Ho_Chi_Minh')::date < (SELECT business_date FROM ms17_cfg);

-- A slot before the RM's hire date, on/after the business date or before the campaign start is a seed bug.
DO $$
BEGIN
    IF EXISTS (SELECT 1 FROM ms17_slot s JOIN ms17_rm r ON r.rm_code = s.rm_code CROSS JOIN ms17_cfg cfg
               WHERE (s.assigned_at AT TIME ZONE 'Asia/Ho_Chi_Minh')::date < COALESCE(r.hire_date, s.campaign_start)
                  OR (s.assigned_at AT TIME ZONE 'Asia/Ho_Chi_Minh')::date >= cfg.business_date
                  OR (s.assigned_at AT TIME ZONE 'Asia/Ho_Chi_Minh')::date < s.campaign_start) THEN
        RAISE EXCEPTION 'File 17: a lead slot falls outside hire date / campaign / business date';
    END IF;
END $$;

-- Customers. New prospects get a new CIF (10 digits, leading zeros kept); about 4 in 22 leads are cross-sell to a customer
-- the same RM already had in an earlier campaign, so one CIF can hold several products.
CREATE TEMP TABLE ms17_lead ON COMMIT DROP AS
SELECT s.*,
       '00' || lpad(s.rm_idx::text, 2, '0') || lpad(row_number() OVER (PARTITION BY s.rm_code ORDER BY s.assigned_at, s.slot_key)::text, 6, '0') AS new_cif
FROM ms17_slot s;

ALTER TABLE ms17_lead ADD COLUMN customer_cif varchar(32);
UPDATE ms17_lead l SET customer_cif = COALESCE(
    (SELECT e.new_cif FROM ms17_lead e
     WHERE l.cross_sell AND e.rm_code = l.rm_code AND NOT e.cross_sell AND e.campaign_start < l.campaign_start
     ORDER BY md5(e.slot_key || l.slot_key) LIMIT 1),
    l.new_cif);
-- One customer once per campaign: a later cross-sell that drew a customer already in the campaign opens a new CIF.
UPDATE ms17_lead l SET customer_cif = l.new_cif
FROM (SELECT slot_key, row_number() OVER (PARTITION BY campaign_id, customer_cif ORDER BY assigned_at, slot_key) AS n
      FROM ms17_lead) d
WHERE d.slot_key = l.slot_key AND d.n > 1;

CREATE TEMP TABLE ms17_name ON COMMIT DROP AS
SELECT ARRAY['Nguyễn', 'Trần', 'Lê', 'Phạm', 'Hoàng', 'Huỳnh', 'Phan', 'Vũ', 'Võ', 'Đặng', 'Bùi', 'Đỗ', 'Hồ', 'Ngô', 'Dương', 'Lý', 'Đinh', 'Trịnh'] AS ho,
       ARRAY['Văn', 'Thị', 'Minh', 'Thu', 'Đức', 'Ngọc', 'Hoàng', 'Thanh', 'Quang', 'Hải', 'Thùy', 'Gia', 'Bảo', 'Phương'] AS dem,
       ARRAY['An', 'Bình', 'Chi', 'Dũng', 'Hà', 'Hạnh', 'Hùng', 'Hương', 'Khánh', 'Lan', 'Linh', 'Long', 'Mai', 'Nam', 'Ngân',
             'Phong', 'Phương', 'Quân', 'Sơn', 'Tâm', 'Thảo', 'Trang', 'Trung', 'Tuấn', 'Vy', 'Yến', 'Hiếu', 'Huy', 'Nhung', 'Đạt'] AS ten;

-- Same CIF -> same name everywhere.
CREATE OR REPLACE FUNCTION pg_temp.ms17_customer_name(cif text, seed text) RETURNS text LANGUAGE sql IMMUTABLE AS $$
    SELECT n.ho[1 + abs(hashtext('ho' || cif || seed)) % array_length(n.ho, 1)] || ' '
        || n.dem[1 + abs(hashtext('dem' || cif || seed)) % array_length(n.dem, 1)] || ' '
        || n.ten[1 + abs(hashtext('ten' || cif || seed)) % array_length(n.ten, 1)]
    FROM ms17_name n
$$;

-- Contact funnel (Spec 07 §7.1: 1.000 -> 850 contacted -> 500 interested -> 320 agree). Completed campaigns end in the
-- service's completion state; the running campaign moves only as far as the days since assignment allow.
ALTER TABLE ms17_lead ADD COLUMN contact_status text, ADD COLUMN contacted_at timestamptz, ADD COLUMN met_at timestamptz,
    ADD COLUMN appointment_at timestamptz, ADD COLUMN call_answered boolean, ADD COLUMN missed_calls int,
    ADD COLUMN completed boolean, ADD COLUMN campaign_end date, ADD COLUMN customer_name text;
UPDATE ms17_lead l
SET completed = c.end_date < cfg.business_date,
    campaign_end = c.end_date,
    customer_name = pg_temp.ms17_customer_name(l.customer_cif, l.random_seed),
    contact_status = CASE
        WHEN l.funnel < 150 THEN 'NOT_CONTACTED'
        WHEN l.assigned_at + interval '1 day' >= cfg.business_date::timestamp AT TIME ZONE 'Asia/Ho_Chi_Minh' THEN 'NOT_CONTACTED'
        WHEN l.funnel < 500 THEN 'CALLED'
        WHEN l.funnel < 680 OR l.assigned_at + interval '4 days' >= cfg.business_date::timestamp AT TIME ZONE 'Asia/Ho_Chi_Minh' THEN 'APPOINTMENT_SET'
        ELSE 'MET' END
FROM ms17_campaign c CROSS JOIN ms17_cfg cfg
WHERE c.id = l.campaign_id;

UPDATE ms17_lead l
SET contacted_at = CASE WHEN l.contact_status <> 'NOT_CONTACTED'
                        THEN l.assigned_at + make_interval(hours => 3 + abs(hashtext('call' || l.slot_key)) % 21) END,
    call_answered = CASE WHEN l.contact_status = 'CALLED' THEN abs(hashtext('ans' || l.slot_key)) % 10 >= 4
                         WHEN l.contact_status <> 'NOT_CONTACTED' THEN TRUE END,
    missed_calls = CASE WHEN l.contact_status = 'NOT_CONTACTED' THEN 0 ELSE abs(hashtext('miss' || l.slot_key)) % 3 END;
UPDATE ms17_lead l
SET appointment_at = CASE WHEN l.contact_status IN ('APPOINTMENT_SET', 'MET')
                          THEN date_trunc('hour', l.contacted_at) + make_interval(days => 1 + abs(hashtext('appt' || l.slot_key)) % 4) END;
UPDATE ms17_lead l
SET met_at = CASE WHEN l.contact_status = 'MET' THEN l.appointment_at END;
-- A meeting must have happened before the business date; otherwise it is still only an appointment.
UPDATE ms17_lead l SET contact_status = 'APPOINTMENT_SET', met_at = NULL
FROM ms17_cfg cfg
WHERE l.contact_status = 'MET' AND l.met_at >= cfg.business_date::timestamp AT TIME ZONE 'Asia/Ho_Chi_Minh';

-- Lead Works, coded like CampaignWorkCode (TSK-<campaign>-<yyyyMMdd>-NNNN) and described like CampaignLeadWork.
INSERT INTO work (id, work_type_id, business_campaign_id, assignee_employee_id, created_by, code, title, description,
                  priority, planned_start_date, planned_end_date, status, assigned_at, updated_at, customer_cif, customer_name)
SELECT md5('ms-lead-work:' || l.slot_key)::uuid, wt.id, l.campaign_id, l.employee_id, bc.created_by,
       'TSK-' || l.campaign_code || '-' || to_char(l.assigned_at AT TIME ZONE 'Asia/Ho_Chi_Minh', 'YYYYMMDD') || '-'
           || lpad((row_number() OVER (PARTITION BY l.campaign_code, (l.assigned_at AT TIME ZONE 'Asia/Ho_Chi_Minh')::date
                                       ORDER BY l.assigned_at, l.slot_key) - 1)::text, 4, '0'),
       '[Chiến dịch ' || l.campaign_code || '] ' || l.customer_name,
       'Nguồn: chiến dịch ' || l.campaign_code || ' - ' || bc.name || '. Mã KH: ' || l.customer_cif || ', Tên KH: '
           || l.customer_name || '. Sản phẩm: ' || wt.name || '.',
       'MEDIUM', (l.assigned_at AT TIME ZONE 'Asia/Ho_Chi_Minh')::date, NULL,
       (CASE WHEN l.completed THEN 'CANCELLED' WHEN l.contact_status = 'NOT_CONTACTED' THEN 'NEW' ELSE 'IN_PROGRESS' END)::work_status,
       l.assigned_at,
       CASE WHEN l.completed THEN (l.campaign_end + 1)::timestamp AT TIME ZONE 'Asia/Ho_Chi_Minh' + interval '8 hours'
            ELSE COALESCE(l.met_at, l.contacted_at, l.assigned_at) END,
       l.customer_cif, l.customer_name
FROM ms17_lead l
JOIN business_campaign bc ON bc.id = l.campaign_id
JOIN campaign_work_type cwt ON cwt.business_campaign_id = bc.id
JOIN work_type wt ON wt.id = cwt.work_type_id
-- A later business date moves a lead Work forward from the states this seed writes (NEW/IN_PROGRESS) only, so a Work the
-- services have since taken further is left alone. A clash on any other key (code) fails the seed instead of skipping.
ON CONFLICT (id) DO UPDATE SET status = EXCLUDED.status, updated_at = EXCLUDED.updated_at
WHERE work.status IN ('NEW', 'IN_PROGRESS') AND work.status <> EXCLUDED.status;

INSERT INTO campaign_customer (id, business_campaign_id, customer_cif, customer_name, assignee_employee_id, assigned_at,
                               contact_status, call_answered, missed_call_count, appointment_at, met_at, work_id,
                               updated_at, updated_by)
SELECT md5('ms-campaign-customer:' || l.slot_key)::uuid, l.campaign_id, l.customer_cif, l.customer_name, l.employee_id,
       l.assigned_at, l.contact_status::campaign_contact_status, l.call_answered, l.missed_calls, l.appointment_at,
       l.met_at, md5('ms-lead-work:' || l.slot_key)::uuid, COALESCE(l.met_at, l.contacted_at, l.assigned_at), a.id
FROM ms17_lead l
JOIN work w ON w.id = md5('ms-lead-work:' || l.slot_key)::uuid
LEFT JOIN account a ON a.employee_id = l.employee_id
ON CONFLICT (id) DO UPDATE SET contact_status = EXCLUDED.contact_status, call_answered = EXCLUDED.call_answered,
    missed_call_count = EXCLUDED.missed_call_count, appointment_at = EXCLUDED.appointment_at, met_at = EXCLUDED.met_at,
    updated_at = EXCLUDED.updated_at
WHERE campaign_customer.contact_status IN ('NOT_CONTACTED', 'CALLED', 'APPOINTMENT_SET', 'MET')
  AND (campaign_customer.contact_status, campaign_customer.appointment_at, campaign_customer.met_at)
      IS DISTINCT FROM (EXCLUDED.contact_status, EXCLUDED.appointment_at, EXCLUDED.met_at);

-- Activity history of the lead Works, as the services write it.
INSERT INTO work_activity (id, work_id, actor_employee_id, action, message, created_at)
SELECT md5('ms-activity:' || a.key || ':' || l.slot_key)::uuid, md5('ms-lead-work:' || l.slot_key)::uuid, a.actor, a.action,
       a.message, a.at
FROM ms17_lead l
JOIN business_campaign bc ON bc.id = l.campaign_id
JOIN work w ON w.id = md5('ms-lead-work:' || l.slot_key)::uuid
CROSS JOIN LATERAL (VALUES
    ('assigned', bc.created_by, 'ASSIGNED', 'Việc được giao', l.assigned_at),
    ('contact', l.employee_id, 'STATUS_CHANGED', 'Cập nhật theo trạng thái liên hệ khách hàng.', l.contacted_at),
    ('complete', bc.created_by, 'STATUS_CHANGED', 'Hủy công việc do chiến dịch đã hoàn tất.',
        CASE WHEN l.completed THEN (l.campaign_end + 1)::timestamp AT TIME ZONE 'Asia/Ho_Chi_Minh' + interval '8 hours' END)
) AS a(key, actor, action, message, at)
WHERE a.at IS NOT NULL
ON CONFLICT DO NOTHING;

-- Existing CN-HN seed Works of files 07/09 (W-BULK-, W-SALES-, W-2026-) without one get a customer: account-opening and new-customer
-- Works open a new CIF, other products go to an earlier customer of the same RM (multi-product), else a new CIF.
-- File 07 inserts its W-2026-* Works without assigned_at, so they get the seed run time (after their own start). Set it to
-- the planned start, 08:00 local, for those seed rows only, so their history keeps assignment before work (D16).
UPDATE work w SET assigned_at = w.planned_start_date::timestamp AT TIME ZONE 'Asia/Ho_Chi_Minh' + interval '8 hours'
WHERE w.code LIKE 'W-2026-%' AND w.id::text LIKE '5eed0000-0000-0000-0016-%' AND w.planned_start_date IS NOT NULL
  AND w.assigned_at > w.planned_start_date::timestamp AT TIME ZONE 'Asia/Ho_Chi_Minh' + interval '8 hours';

-- File 07 leaves assigned_at of its W-2026-* Works at now() (seed run time), so they use their planned start instead (D16).
CREATE TEMP TABLE ms17_existing ON COMMIT DROP AS
SELECT w.id,
       CASE WHEN w.code LIKE 'W-2026-%' THEN w.planned_start_date::timestamp AT TIME ZONE 'Asia/Ho_Chi_Minh' + interval '8 hours'
            ELSE w.assigned_at END AS assigned_at,
       r.rm_code, r.rm_idx, wt.code AS work_type_code,
       wt.code IN ('WT_ACCOUNT_OPEN', 'WT_NEW_CUSTOMER', 'MO_TAI_KHOAN') AS opens_customer,
       '01' || lpad(r.rm_idx::text, 2, '0') || lpad(row_number() OVER (PARTITION BY r.rm_code ORDER BY w.assigned_at, w.code)::text, 6, '0') AS new_cif
FROM work w
JOIN ms17_rm r ON r.employee_id = w.assignee_employee_id
LEFT JOIN work_type wt ON wt.id = w.work_type_id
WHERE w.business_campaign_id IS NULL
  AND (w.code LIKE 'W-BULK-%' OR w.code LIKE 'W-SALES-%' OR w.code LIKE 'W-2026-%');

CREATE TEMP TABLE ms17_pool ON COMMIT DROP AS
SELECT rm_code, new_cif AS cif, assigned_at FROM ms17_existing WHERE opens_customer
UNION ALL
SELECT rm_code, customer_cif, assigned_at FROM ms17_lead WHERE NOT cross_sell;
CREATE INDEX ON ms17_pool (rm_code, assigned_at);

UPDATE work w
SET customer_cif = x.cif, customer_name = pg_temp.ms17_customer_name(x.cif, cfg.random_seed)
FROM (
    SELECT e.id, COALESCE(
        CASE WHEN NOT e.opens_customer THEN
            (SELECT p.cif FROM ms17_pool p WHERE p.rm_code = e.rm_code AND p.assigned_at < e.assigned_at
             ORDER BY md5(p.cif || e.id::text) LIMIT 1) END,
        e.new_cif) AS cif
    FROM ms17_existing e
) x
CROSS JOIN ms17_cfg cfg
WHERE w.id = x.id AND w.customer_cif IS NULL;

-- Activity for those Works: assignment, then start for every Work that left NEW.
INSERT INTO work_activity (id, work_id, actor_employee_id, action, message, created_at)
SELECT md5('ms-activity:' || a.key || ':' || w.id)::uuid, w.id, a.actor, a.action, a.message, a.at
FROM work w
JOIN ms17_existing e ON e.id = w.id
CROSS JOIN LATERAL (VALUES
    ('assigned', w.created_by, 'ASSIGNED', 'Việc được giao', e.assigned_at),
    ('start', w.assignee_employee_id, 'STATUS_CHANGED', 'Chuyển sang Đang thực hiện',
        -- started before the first submission (W-BULK Works were submitted two hours after assignment)
        CASE WHEN w.status <> 'NEW' THEN LEAST(e.assigned_at + make_interval(mins => 30 + abs(hashtext('start' || w.id::text)) % 240),
                                              (SELECT min(rs.submitted_at) FROM result_submission rs WHERE rs.work_id = w.id) - interval '5 minutes') END)
) AS a(key, actor, action, message, at)
WHERE a.at IS NOT NULL
  AND NOT EXISTS (SELECT 1 FROM work_activity x WHERE x.work_id = w.id AND x.action = a.action
                  AND x.id <> md5('ms-activity:' || a.key || ':' || w.id)::uuid)
ON CONFLICT DO NOTHING;
