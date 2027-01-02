-- ===== Campaigns and campaign customers (formerly 17_master_spec_campaign_customers.sql) =====
-- Master Spec seed (BPMS-SEED-DATA-MASTER-SPEC v1.3, Spec 05, Spec 07 §7.1, Spec 08 §8.1, D05/D12/D14/D16):
-- CN-HN campaigns, campaign customers (CIF + pseudonymous name), one lead Work per customer of a 2025-2026 campaign and its
-- Activity history, the contacts of the 2027 customers (their Work starts when they agree, CUSTOMER_CARE_CONTRACT.md §1),
-- plus CIF and Activity for the existing CN-HN seed Works of files 02/03.
--
-- Rules followed here:
-- * Dates come from bpms.business_date (DatabaseSeeder sets it, default 2027-01-18); nothing happens on or after it and
--   nothing happens before an RM's hire date. Values come from md5 of a stable business key and bpms.random_seed (D16).
-- * Only states the services produce without a ledger are written: NOT_CONTACTED/CALLED/APPOINTMENT_SET/MET with the lead
--   Work NEW/IN_PROGRESS, LOST with a reason and the lead Work CANCELLED, and lead Works CANCELLED when a campaign is
--   completed (CampaignService.CompleteAsync). The only CLOSED customers written here are the ones of a Work file 03
--   already verified.
--   CLOSED of a lead (conversion with transaction codes), submissions, verification and ledger go through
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
        RAISE EXCEPTION 'File 07: the 28 Spec 04 RM are not all active';
    END IF;
    -- D15: a campaign code of this seed that belongs to another source stops the seed instead of being reused.
    IF EXISTS (SELECT 1 FROM business_campaign c
               WHERE c.code LIKE 'CMP-HN-%' AND c.id <> md5('ms-campaign:' || c.code)::uuid) THEN
        RAISE EXCEPTION 'File 07 stopped: a CMP-HN-* campaign exists outside this seed';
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
                 ('CN-HN-PGD-HD', 'HD', 'NV031', 'WT_NEW_CUSTOMER', 'Khách hàng mới khu vực Hàng Đậu')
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

-- The targets of the last two quarters, in the unit of each campaign's KPI (customers, accounts, VND).
UPDATE business_campaign bc SET target_value = t.target_value
FROM (VALUES ('CMP-HN-TS-2026Q4', 320), ('CMP-HN-CB-2026Q4', 320), ('CMP-HN-CL-2026Q4', 5200000000), ('CMP-HN-HD-2026Q4', 150),
             ('CMP-HN-TS-2027Q1', 60), ('CMP-HN-CB-2027Q1', 40), ('CMP-HN-CL-2027Q1', 600000000), ('CMP-HN-HD-2027Q1', 40)
     ) AS t(code, target_value)
WHERE bc.code = t.code AND bc.target_value IS NULL;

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

-- One plan of Trụ sở for the quarter after the business date, waiting for approval: no campaign target yet (blocking), and the
-- department manager takes part without a personal KPI target (warning). Its product and participants are written only with
-- the plan itself, so a reseed never undoes an edit made in the app.
WITH plan AS (
    INSERT INTO business_campaign (id, business_objective_id, code, name, description, start_date, end_date, status,
                                   created_by, owner_department_id)
    SELECT md5('ms-campaign:' || q.code)::uuid, o.id, q.code, 'Tiền gửi kỳ hạn Q' || to_char(q.quarter_start, 'Q/YYYY'),
           'Mời khách có tài khoản thanh toán gửi tiền kỳ hạn', q.quarter_start + 4,
           (q.quarter_start + interval '3 months' - interval '1 day')::date, 'PLANNED', m.id, d.id
    FROM (SELECT x.quarter_start, 'CMP-HN-TS-' || to_char(x.quarter_start, 'YYYY"Q"Q') || '-TG' AS code
          FROM (SELECT (date_trunc('quarter', business_date) + interval '3 months')::date AS quarter_start FROM ms17_cfg) x) q
    JOIN business_objective o ON o.code = 'OBJ-' || to_char(q.quarter_start, 'YYYY') || '-HN'
    JOIN department d ON d.code = 'CN-HN-TS'
    JOIN employee m ON m.employee_code = 'NV011'
    ON CONFLICT DO NOTHING
    RETURNING id, created_by
), product AS (
    INSERT INTO campaign_work_type (id, business_campaign_id, work_type_id)
    SELECT md5('ms-campaign-wt:' || p.id)::uuid, p.id, wt.id FROM plan p JOIN work_type wt ON wt.code = 'WT_TERM_DEPOSIT'
)
INSERT INTO participant (id, business_campaign_id, employee_id)
SELECT md5('ms-participant:' || p.id || ':' || e.employee_id)::uuid, p.id, e.employee_id
FROM plan p
CROSS JOIN LATERAL (SELECT p.created_by AS employee_id UNION ALL SELECT r.employee_id FROM ms17_rm r WHERE r.dept_code = 'CN-HN-TS') e;

-- Same repair as above after a migration rollback.
UPDATE business_campaign bc SET created_by = m.id
FROM employee m
WHERE m.employee_code = 'NV011' AND bc.code LIKE 'CMP-HN-TS-%-TG' AND bc.created_by IS NULL;

-- Lead slots: per campaign, RM and month, Spec 05 base × Spec 08 volume factor × share of the month the RM could work
-- (campaign window, hire date), ±10% deterministic variation. Assigned on a working day, 08:30-16:30.
-- Slots are laid out over the whole campaign window and only then cut at the business date (ms17_list below), so a
-- slot keeps its day, customer and Work code when the business date moves forward (N-01).
CREATE TEMP TABLE ms17_slot ON COMMIT DROP AS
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
FROM picked p;

-- A slot before the RM's hire date or before the campaign start is a seed bug.
DO $$
BEGIN
    IF EXISTS (SELECT 1 FROM ms17_slot s JOIN ms17_rm r ON r.rm_code = s.rm_code
               WHERE (s.assigned_at AT TIME ZONE 'Asia/Ho_Chi_Minh')::date < COALESCE(r.hire_date, s.campaign_start)
                  OR (s.assigned_at AT TIME ZONE 'Asia/Ho_Chi_Minh')::date < s.campaign_start) THEN
        RAISE EXCEPTION 'File 07: a lead slot falls outside hire date / campaign';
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

-- Every customer of every campaign, then only the ones already assigned stay leads. The later slots of a 2027 campaign are
-- the part of its imported list nobody has received yet (loaded below).
CREATE TEMP TABLE ms17_list ON COMMIT DROP AS SELECT * FROM ms17_lead;
DELETE FROM ms17_lead
WHERE (assigned_at AT TIME ZONE 'Asia/Ho_Chi_Minh')::date >= (SELECT business_date FROM ms17_cfg);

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

-- The deposit campaign of the last quarter of 2026 keeps pace: every customer assigned for more than a day was reached.
UPDATE ms17_lead l SET contact_status = 'CALLED'
FROM ms17_cfg cfg
WHERE l.campaign_code = 'CMP-HN-CL-2026Q4' AND l.contact_status IN ('NOT_CONTACTED', 'CALLED')
  AND l.assigned_at + interval '1 day' < cfg.business_date::timestamp AT TIME ZONE 'Asia/Ho_Chi_Minh';

UPDATE ms17_lead l
SET contacted_at = CASE WHEN l.contact_status <> 'NOT_CONTACTED'
                        THEN l.assigned_at + make_interval(hours => 3 + abs(hashtext('call' || l.slot_key)) % 21) END,
    call_answered = CASE WHEN l.contact_status = 'CALLED' THEN l.campaign_code = 'CMP-HN-CL-2026Q4' OR abs(hashtext('ans' || l.slot_key)) % 10 >= 4
                         WHEN l.contact_status <> 'NOT_CONTACTED' THEN TRUE END,
    missed_calls = CASE WHEN l.contact_status = 'NOT_CONTACTED' THEN 0 ELSE abs(hashtext('miss' || l.slot_key)) % 3 END;
-- The contacts of 2027 are on the customer's timeline, so they happen between 08:00 and 20:00.
UPDATE ms17_lead l
SET contacted_at = (date_trunc('day', x.local_at) + CASE WHEN x.local_at::time >= time '20:00' THEN interval '32 hours 30 minutes' ELSE interval '8 hours 30 minutes' END)
                   AT TIME ZONE 'Asia/Ho_Chi_Minh'
FROM (SELECT slot_key, contacted_at AT TIME ZONE 'Asia/Ho_Chi_Minh' AS local_at FROM ms17_lead) x
WHERE x.slot_key = l.slot_key AND l.campaign_start >= DATE '2027-01-01' AND (x.local_at::time < time '08:00' OR x.local_at::time >= time '20:00');
-- An unanswered call is a missed call.
UPDATE ms17_lead SET missed_calls = 1 WHERE NOT call_answered AND missed_calls = 0;
UPDATE ms17_lead l
SET appointment_at = CASE WHEN l.contact_status IN ('APPOINTMENT_SET', 'MET')
                          THEN date_trunc('hour', l.contacted_at) + make_interval(days => 1 + abs(hashtext('appt' || l.slot_key)) % 4) END;
UPDATE ms17_lead l
SET met_at = CASE WHEN l.contact_status = 'MET' THEN l.appointment_at END;
-- A meeting must have happened before the business date; otherwise it is still only an appointment.
UPDATE ms17_lead l SET contact_status = 'APPOINTMENT_SET', met_at = NULL
FROM ms17_cfg cfg
WHERE l.contact_status = 'MET' AND l.met_at >= cfg.business_date::timestamp AT TIME ZONE 'Asia/Ho_Chi_Minh';

-- About a quarter of the called customers of the last two quarters end as unsuccessful, two to six days after the first call
-- and inside the campaign: nobody ever answered, or the customer gave a reason.
ALTER TABLE ms17_lead ADD COLUMN lost_at timestamptz, ADD COLUMN lost_reason text, ADD COLUMN lost_note text;
UPDATE ms17_lead l
SET contact_status = 'LOST', lost_at = x.lost_at, lost_reason = x.reason,
    missed_calls = CASE WHEN x.reason = 'UNREACHABLE' THEN l.missed_calls + 3 ELSE l.missed_calls END,
    lost_note = CASE WHEN x.reason = 'OTHER' THEN 'Khách sắp chuyển nơi ở'
                     WHEN x.reason = 'REFUSED' AND x.pick % 3 = 0 THEN 'Khách đang dùng ngân hàng khác' END
FROM (SELECT c.slot_key, h.pick, c.contacted_at + make_interval(days => 2 + abs(hashtext('lostday' || c.slot_key)) % 5) AS lost_at,
             CASE WHEN NOT c.call_answered THEN 'UNREACHABLE' WHEN h.pick < 50 THEN 'REFUSED' WHEN h.pick < 72 THEN 'NOT_ELIGIBLE'
                  WHEN h.pick < 90 THEN 'ALREADY_HAS_PRODUCT' ELSE 'OTHER' END AS reason
      FROM ms17_lead c CROSS JOIN LATERAL (SELECT abs(hashtext('lostreason' || c.slot_key)) % 100 AS pick) h
      WHERE c.contact_status = 'CALLED' AND c.campaign_start >= DATE '2026-10-01'
        AND abs(hashtext('lost' || c.slot_key)) % 100 < 25) x
CROSS JOIN ms17_cfg cfg
WHERE x.slot_key = l.slot_key AND x.lost_at < cfg.business_date::timestamp AT TIME ZONE 'Asia/Ho_Chi_Minh'
  AND (x.lost_at AT TIME ZONE 'Asia/Ho_Chi_Minh')::date <= l.campaign_end;

-- Lead Works of the 2025-2026 campaigns, which still started a Work for every assigned customer, coded like CampaignWorkCode (TSK-<campaign>-<yyyyMMdd>-NNNN) and described like CampaignLeadWork.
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
       (CASE WHEN l.completed OR l.contact_status = 'LOST' THEN 'CANCELLED' WHEN l.contact_status = 'NOT_CONTACTED' THEN 'NEW' ELSE 'IN_PROGRESS' END)::work_status,
       l.assigned_at,
       CASE WHEN l.completed AND l.lost_at IS NULL THEN (l.campaign_end + 1)::timestamp AT TIME ZONE 'Asia/Ho_Chi_Minh' + interval '8 hours'
            ELSE COALESCE(l.lost_at, l.met_at, l.contacted_at, l.assigned_at) END,
       l.customer_cif, l.customer_name
FROM ms17_lead l
JOIN business_campaign bc ON bc.id = l.campaign_id
JOIN campaign_work_type cwt ON cwt.business_campaign_id = bc.id
JOIN work_type wt ON wt.id = cwt.work_type_id
-- A customer loaded unassigned that someone has since allocated in the application already has its own Work.
WHERE l.campaign_start < DATE '2027-01-01'
  AND NOT EXISTS (SELECT 1 FROM campaign_customer cc WHERE cc.id = md5('ms-campaign-customer:' || l.slot_key)::uuid
                  AND cc.work_id <> md5('ms-lead-work:' || l.slot_key)::uuid)
-- A later business date moves a lead Work forward from the states this seed writes (NEW/IN_PROGRESS) only, so a Work the
-- services have since taken further is left alone. A clash on any other key (code) fails the seed instead of skipping.
ON CONFLICT (id) DO UPDATE SET status = EXCLUDED.status, updated_at = EXCLUDED.updated_at
WHERE work.status IN ('NEW', 'IN_PROGRESS') AND work.status <> EXCLUDED.status;

INSERT INTO campaign_customer (id, business_campaign_id, customer_cif, customer_name, assignee_employee_id, assigned_at,
                               contact_status, call_answered, missed_call_count, appointment_at, met_at, work_id,
                               lost_reason, lost_note, updated_at, updated_by)
SELECT md5('ms-campaign-customer:' || l.slot_key)::uuid, l.campaign_id, l.customer_cif, l.customer_name, l.employee_id,
       l.assigned_at, l.contact_status::campaign_contact_status, l.call_answered, l.missed_calls, l.appointment_at,
       l.met_at, w.id, l.lost_reason, l.lost_note, COALESCE(l.lost_at, l.met_at, l.contacted_at, l.assigned_at), a.id
FROM ms17_lead l
LEFT JOIN work w ON w.id = md5('ms-lead-work:' || l.slot_key)::uuid AND l.campaign_start < DATE '2027-01-01'
LEFT JOIN account a ON a.employee_id = l.employee_id
WHERE w.id IS NOT NULL OR l.campaign_start >= DATE '2027-01-01'
ON CONFLICT (id) DO UPDATE SET assignee_employee_id = EXCLUDED.assignee_employee_id, assigned_at = EXCLUDED.assigned_at,
    work_id = EXCLUDED.work_id, contact_status = EXCLUDED.contact_status, call_answered = EXCLUDED.call_answered,
    missed_call_count = EXCLUDED.missed_call_count, appointment_at = EXCLUDED.appointment_at, met_at = EXCLUDED.met_at,
    lost_reason = EXCLUDED.lost_reason, lost_note = EXCLUDED.lost_note, updated_at = EXCLUDED.updated_at
WHERE campaign_customer.contact_status IN ('NOT_CONTACTED', 'CALLED', 'APPOINTMENT_SET', 'MET')
  -- A 2027 customer someone has since allocated, contacted or kept a Work for in the application is left alone.
  AND (EXCLUDED.work_id IS NOT NULL OR (campaign_customer.work_id IS NULL
       AND (campaign_customer.assigned_at IS NULL OR campaign_customer.assigned_at = EXCLUDED.assigned_at)
       AND NOT EXISTS (SELECT 1 FROM customer_contact_result r WHERE r.campaign_customer_id = campaign_customer.id
                       AND r.contact_id NOT IN (md5('ms-contact:call:' || campaign_customer.id)::uuid,
                                                md5('ms-contact:meeting:' || campaign_customer.id)::uuid,
                                                md5('ms-contact:lost:' || campaign_customer.id)::uuid))))
  AND (campaign_customer.contact_status, campaign_customer.appointment_at, campaign_customer.met_at, campaign_customer.work_id)
      IS DISTINCT FROM (EXCLUDED.contact_status, EXCLUDED.appointment_at, EXCLUDED.met_at, EXCLUDED.work_id);

-- The imported customers not assigned yet: the whole quarter for the main transaction point and Cửa Bắc, January only for
-- the two smaller offices. No assignee, no Work; a later business date gives them both through the insert above.
INSERT INTO campaign_customer (id, business_campaign_id, customer_cif, customer_name, contact_status, updated_at)
SELECT md5('ms-campaign-customer:' || u.slot_key)::uuid, u.campaign_id, u.customer_cif,
       pg_temp.ms17_customer_name(u.customer_cif, u.random_seed), 'NOT_CONTACTED',
       u.campaign_start::timestamp AT TIME ZONE 'Asia/Ho_Chi_Minh' + interval '8 hours'
FROM ms17_list u CROSS JOIN ms17_cfg cfg
WHERE u.campaign_start >= DATE '2027-01-01' AND (u.assigned_at AT TIME ZONE 'Asia/Ho_Chi_Minh')::date >= cfg.business_date
  AND (u.dept_code IN ('CN-HN-TS', 'CN-HN-PGD-CB') OR u.assigned_at < TIMESTAMPTZ '2027-02-01 00:00+07')
ON CONFLICT (id) DO NOTHING;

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
        CASE WHEN l.completed AND NOT EXISTS (SELECT 1 FROM campaign_customer cc WHERE cc.work_id = w.id AND cc.contact_status = 'LOST')
             THEN (l.campaign_end + 1)::timestamp AT TIME ZONE 'Asia/Ho_Chi_Minh' + interval '8 hours' END),
    -- only when this seed wrote the result, not when someone recorded their own in the application
    ('lost', l.employee_id, 'STATUS_CHANGED', 'Hủy công việc do khách hàng không thành công.',
        (SELECT l.lost_at FROM campaign_customer cc WHERE cc.work_id = w.id AND cc.contact_status = 'LOST' AND cc.updated_at = l.lost_at))
) AS a(key, actor, action, message, at)
WHERE a.at IS NOT NULL
ON CONFLICT DO NOTHING;

-- The contacts behind the 2027 customers, on the shared customer, as CustomerContactService writes them: the first call (or
-- the last missed one), the meeting, and the refusal. An appointment still to keep is the next step of the invitation.
CREATE TEMP TABLE ms17_contact ON COMMIT DROP AS
SELECT cc.id AS lead_id, l.customer_cif, l.customer_name, l.employee_id, l.assigned_at, x.*
FROM ms17_lead l
JOIN campaign_customer cc ON cc.id = md5('ms-campaign-customer:' || l.slot_key)::uuid AND cc.assigned_at = l.assigned_at
    AND cc.contact_status = l.contact_status::campaign_contact_status AND cc.work_id IS NULL
CROSS JOIN LATERAL (VALUES
    ('call', 'CALL', CASE WHEN l.call_answered THEN 'TALKED' ELSE 'NO_ANSWER' END, NULL,
     CASE WHEN l.call_answered THEN 'Đã giới thiệu sản phẩm của chiến dịch' END, l.appointment_at, l.contacted_at),
    ('meeting', 'MEETING', 'TALKED', NULL, 'Gặp trực tiếp, khách xem điều kiện sản phẩm', NULL, l.met_at),
    ('lost', 'CALL', 'LOST', l.lost_reason, l.lost_note, NULL, l.lost_at)
) AS x(kind, channel, result, lost_reason, note, appointment_at, contacted_at)
WHERE l.campaign_start >= DATE '2027-01-01' AND x.contacted_at IS NOT NULL;

INSERT INTO customer (id, cif, full_name, event_status, owner_employee_id, created_at)
SELECT DISTINCT ON (customer_cif) md5('ms-customer:' || customer_cif)::uuid, customer_cif, customer_name, 'PENDING', employee_id, assigned_at
FROM ms17_contact ORDER BY customer_cif, assigned_at
ON CONFLICT DO NOTHING;

UPDATE campaign_customer cc SET customer_id = c.id
FROM ms17_contact x JOIN customer c ON c.cif = x.customer_cif
WHERE cc.id = x.lead_id AND cc.customer_id IS NULL;

INSERT INTO customer_contact (id, customer_id, employee_id, channel, note, next_step_type, next_step_at, contacted_at)
SELECT md5('ms-contact:' || x.kind || ':' || x.lead_id)::uuid, c.id, x.employee_id, x.channel, x.note,
       CASE WHEN x.appointment_at IS NOT NULL THEN 'APPOINTMENT' END, x.appointment_at, x.contacted_at
FROM ms17_contact x JOIN customer c ON c.cif = x.customer_cif
ON CONFLICT DO NOTHING;

INSERT INTO customer_contact_result (contact_id, campaign_customer_id, result, lost_reason)
SELECT md5('ms-contact:' || x.kind || ':' || x.lead_id)::uuid, x.lead_id, x.result, x.lost_reason
FROM ms17_contact x
ON CONFLICT DO NOTHING;

UPDATE campaign_customer cc
SET next_step_type = CASE WHEN cc.contact_status = 'APPOINTMENT_SET' THEN 'APPOINTMENT' END,
    next_step_at = CASE WHEN cc.contact_status = 'APPOINTMENT_SET' THEN cc.appointment_at END
FROM ms17_contact x
WHERE cc.id = x.lead_id AND x.kind = 'call'
  AND NOT EXISTS (SELECT 1 FROM customer_contact_result r WHERE r.campaign_customer_id = cc.id
                  AND r.contact_id NOT IN (SELECT md5('ms-contact:' || y.kind || ':' || y.lead_id)::uuid FROM ms17_contact y));

-- Existing CN-HN seed Works of files 02/03 (W-BULK-, W-SALES-, W-2026-) without one get a customer: account-opening and new-customer
-- Works open a new CIF, other products go to an earlier customer of the same RM (multi-product), else a new CIF.
-- File 02 inserts its W-2026-* Works without assigned_at, so they get the seed run time (after their own start). Set it to
-- the planned start, 08:00 local, for those seed rows only, so their history keeps assignment before work (D16).
UPDATE work w SET assigned_at = w.planned_start_date::timestamp AT TIME ZONE 'Asia/Ho_Chi_Minh' + interval '8 hours'
WHERE w.code LIKE 'W-2026-%' AND w.id::text LIKE '5eed0000-0000-0000-0016-%' AND w.planned_start_date IS NOT NULL
  AND w.assigned_at > w.planned_start_date::timestamp AT TIME ZONE 'Asia/Ho_Chi_Minh' + interval '8 hours';

-- File 02 leaves assigned_at of its W-2026-* Works at now() (seed run time), so they use their planned start instead (D16).
CREATE TEMP TABLE ms17_existing ON COMMIT DROP AS
SELECT w.id,
       CASE WHEN w.code LIKE 'W-2026-%' THEN w.planned_start_date::timestamp AT TIME ZONE 'Asia/Ho_Chi_Minh' + interval '8 hours'
            ELSE w.assigned_at END AS assigned_at,
       r.rm_code, r.rm_idx, wt.code AS work_type_code, w.customer_cif AS cif, NULL::text AS role,
       wt.code IN ('WT_ACCOUNT_OPEN', 'WT_NEW_CUSTOMER', 'MO_TAI_KHOAN') AS opens_customer,
       '01' || lpad(r.rm_idx::text, 2, '0') || lpad(row_number() OVER (PARTITION BY r.rm_code ORDER BY w.assigned_at, w.code)::text, 6, '0') AS new_cif
FROM work w
-- Phase 4 EX04/EX06: the sales manager NV011 also carries 2026 sales Work; give it its own CIF range ('0129…').
JOIN (SELECT rm_code, rm_idx, employee_id FROM ms17_rm
      UNION ALL
      SELECT e.employee_code, 29, e.id FROM employee e WHERE e.employee_code = 'NV011' AND e.status = 'ACTIVE'
        AND NOT current_setting('bpms.history_2026_exists')::boolean) r
  ON r.employee_id = w.assignee_employee_id
LEFT JOIN work_type wt ON wt.id = w.work_type_id
-- (including the ones a former run attached to a campaign at the end of this section)
WHERE (w.business_campaign_id IS NULL OR EXISTS (SELECT 1 FROM campaign_customer cc WHERE cc.work_id = w.id))
  AND (w.code LIKE 'W-BULK-%' OR w.code LIKE 'W-SALES-%' OR w.code LIKE 'W-2026-%');

-- Phase 4 D04 manifest (EX04B): file 03 left the 500 second-half openings for a campaign customer without CIF; each
-- takes the next earlier campaign customer of its RM. Every other opening without CIF (an earlier file's Work) opens
-- a new CIF.
UPDATE ms17_existing e SET role = 'EXISTING'
WHERE e.work_type_code = 'WT_ACCOUNT_OPEN' AND e.cif IS NULL AND e.rm_code IN (SELECT rm_code FROM ms17_rm)
  AND e.assigned_at >= TIMESTAMPTZ '2026-07-01 00:00+07' AND e.assigned_at < TIMESTAMPTZ '2027-01-01 00:00+07'
  AND (SELECT code FROM work w WHERE w.id = e.id) !~ '^W-2026-';
UPDATE ms17_existing SET role = 'NEW' WHERE role IS NULL AND opens_customer AND cif IS NULL;
ALTER TABLE ms17_existing ADD COLUMN pick bigint;
UPDATE ms17_existing e SET pick = x.n
FROM (SELECT id, row_number() OVER (PARTITION BY rm_code, COALESCE(role, work_type_code) ORDER BY assigned_at, id) AS n
      FROM ms17_existing) x
WHERE e.id = x.id;

-- Customers of the RM so far: accounts already opened (a second account repeats its customer), new CIFs opened here
-- and campaign customers.
CREATE TEMP TABLE ms17_pool ON COMMIT DROP AS
SELECT rm_code, cif, min(assigned_at) AS assigned_at
FROM (SELECT rm_code, cif, assigned_at FROM ms17_existing WHERE opens_customer AND cif IS NOT NULL
      UNION ALL
      SELECT rm_code, new_cif, assigned_at FROM ms17_existing WHERE role = 'NEW'
      UNION ALL
      SELECT rm_code, customer_cif, assigned_at FROM ms17_lead WHERE NOT cross_sell) p
GROUP BY rm_code, cif;
CREATE INDEX ON ms17_pool (rm_code, assigned_at);

-- EX06: eBanking and auto-saving count distinct CIF per KPI, so each such Work takes the next customer of its RM not
-- yet used for that product (a fresh CIF when the RM has none left). EXISTING takes the next earlier campaign customer
-- of the RM the same way, so no customer is drawn twice.
UPDATE work w
SET customer_cif = x.cif, customer_name = pg_temp.ms17_customer_name(x.cif, cfg.random_seed)
FROM (
    SELECT e.id, COALESCE(
        CASE WHEN e.role = 'EXISTING' THEN
                (SELECT l.customer_cif FROM ms17_lead l WHERE l.rm_code = e.rm_code AND NOT l.cross_sell AND l.assigned_at < e.assigned_at
                 ORDER BY l.assigned_at, l.customer_cif OFFSET e.pick - 1 LIMIT 1)
             WHEN e.work_type_code IN ('WT_EBANKING', 'WT_AUTO_SAVING') THEN
                (SELECT p.cif FROM ms17_pool p WHERE p.rm_code = e.rm_code AND p.assigned_at < e.assigned_at
                 ORDER BY p.assigned_at, p.cif OFFSET e.pick - 1 LIMIT 1)
             WHEN NOT e.opens_customer THEN
                (SELECT p.cif FROM ms17_pool p WHERE p.rm_code = e.rm_code AND p.assigned_at < e.assigned_at
                 ORDER BY md5(p.cif || e.id::text) LIMIT 1) END,
        e.new_cif) AS cif
    FROM ms17_existing e
) x
CROSS JOIN ms17_cfg cfg
WHERE w.id = x.id AND w.customer_cif IS NULL;

-- File 03 gives its account openings a CIF but no name.
UPDATE work w SET customer_name = pg_temp.ms17_customer_name(w.customer_cif, cfg.random_seed)
FROM ms17_existing e CROSS JOIN ms17_cfg cfg
WHERE w.id = e.id AND w.customer_cif IS NOT NULL AND w.customer_name IS NULL;

-- Phase 3 inventory: the imported transaction of such a Work carries the same CIF. File 03 writes it before the Work
-- has its CIF, so it is filled here; a code already on an imported row (an upgraded database) is never changed.
UPDATE imported_transaction t
SET customer_code = w.customer_cif
FROM work_transaction wt
JOIN work w ON w.id = wt.work_id
WHERE wt.imported_transaction_id = t.id AND t.customer_code IS NULL AND w.customer_cif IS NOT NULL;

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

-- The account openings of Cửa Bắc and the deposits of Cổ Linh verified in the last quarter of 2026 are results of that
-- quarter's campaign: the Work joins the campaign and its customer the list, CLOSED. No result is added. One Work per CIF
-- and never a CIF the campaign has (or will have) as a lead.
WITH result AS (
    SELECT DISTINCT ON (c.id, w.customer_cif) c.id AS campaign_id, w.id AS work_id, w.code, w.customer_cif, w.customer_name,
           w.assignee_employee_id, w.assigned_at, w.work_type_id, p.progress_date
    FROM ms17_campaign c
    JOIN campaign_work_type cwt ON cwt.business_campaign_id = c.id
    JOIN participant pa ON pa.business_campaign_id = c.id
    JOIN work w ON w.assignee_employee_id = pa.employee_id AND w.work_type_id = cwt.work_type_id
    JOIN ms17_existing e ON e.id = w.id
    JOIN work_transaction wt ON wt.work_id = w.id
    JOIN verified_work_result v ON v.work_transaction_id = wt.id AND v.status = 'VALID'
    JOIN work_result_item i ON i.verified_work_result_id = v.id
    JOIN actual_progress p ON p.id = i.actual_progress_id AND p.status = 'VALID'
    WHERE c.code IN ('CMP-HN-CB-2026Q4', 'CMP-HN-CL-2026Q4') AND w.status IN ('VERIFIED', 'DONE') AND w.business_campaign_id IS NULL
      AND p.progress_date BETWEEN c.start_date AND c.end_date
      AND (w.assigned_at AT TIME ZONE 'Asia/Ho_Chi_Minh')::date >= c.start_date
      AND NOT EXISTS (SELECT 1 FROM ms17_list u WHERE u.campaign_id = c.id AND u.customer_cif = w.customer_cif)
      AND NOT EXISTS (SELECT 1 FROM campaign_customer cc WHERE cc.business_campaign_id = c.id AND cc.customer_cif = w.customer_cif)
    ORDER BY c.id, w.customer_cif, p.progress_date, w.id
), attached AS (
    UPDATE work w SET business_campaign_id = r.campaign_id FROM result r WHERE w.id = r.work_id
)
INSERT INTO campaign_customer (id, business_campaign_id, customer_cif, customer_name, assignee_employee_id, assigned_at,
                               contact_status, call_answered, closed_work_type_id, work_id, updated_at, updated_by)
SELECT md5('ms-campaign-customer:' || r.code)::uuid, r.campaign_id, r.customer_cif, r.customer_name, r.assignee_employee_id,
       r.assigned_at, 'CLOSED', TRUE, r.work_type_id, r.work_id,
       GREATEST(r.assigned_at, r.progress_date::timestamp AT TIME ZONE 'Asia/Ho_Chi_Minh' + interval '17 hours'), a.id
FROM result r
LEFT JOIN account a ON a.employee_id = r.assignee_employee_id;

-- ===== Demo-month work (formerly 18_master_spec_demo_month_work.sql) =====
-- Master Spec seed (BPMS-SEED-DATA-MASTER-SPEC v1.3, Spec 05, Spec 07 §7.1-7.2, D05/D11/D12/D14/D16):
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
-- * Same keys and deterministic values as the campaign section above (md5 of a business key and bpms.random_seed).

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

-- The 28 RM come from the campaign section above (ms17_rm is still alive in this transaction).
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

-- P6Z-05: foreign exchange of the demo month. Spec 01 plans 504 triệu of fees for 2027; at about 1,75 triệu a deal
-- (DemoMonthPlanner) and the Spec 03 fee season (January 7%) that is 20 deals for 28 RM, so 72% of the RM get one. The
-- post-seed step takes each through the services and the recognised amount is the fee, never the notional. The code keeps
-- the prefix of this file so the customer pick above stays the same on a rerun.
INSERT INTO work (id, work_type_id, assignee_employee_id, created_by, code, title, description, priority, estimated_hours,
                  planned_start_date, planned_end_date, status, assigned_at, updated_at, customer_cif, customer_name)
SELECT md5('ms-demo-fx:' || f.rm_code)::uuid, wt.id, f.employee_id, COALESCE(e.manager_id, e.id), 'W-MS-2027-01-' || f.rm_code || '-FX01',
       wt.name || ' - ' || pg_temp.ms17_customer_name(f.cif, f.random_seed),
       '[MS-POST:demo:W-MS-2027-01-' || f.rm_code || '-FX01] Khách hàng ngoài chiến dịch. Mã KH: ' || f.cif || '. Sản phẩm: ' || wt.name || '.',
       'MEDIUM', 2, f.work_day, f.work_day + 7, 'NEW', f.assigned_at, f.assigned_at, f.cif, pg_temp.ms17_customer_name(f.cif, f.random_seed)
FROM (
    SELECT s.*, (s.work_day + time '08:30' + make_interval(mins => abs(hashtext('fxmin' || s.rm_code || s.random_seed)) % 420)) AT TIME ZONE 'Asia/Ho_Chi_Minh' AS assigned_at,
           (SELECT w.customer_cif FROM work w
            WHERE w.assignee_employee_id = s.employee_id AND w.customer_cif IS NOT NULL AND w.assigned_at < DATE '2027-01-01'
            ORDER BY md5(w.customer_cif || 'fx') LIMIT 1) AS cif
    FROM (
        SELECT r.rm_code, r.employee_id, c.business_date, c.random_seed,
               (SELECT array_agg(d::date ORDER BY d) FROM generate_series(DATE '2027-01-04', DATE '2027-01-29', interval '1 day') d WHERE extract(isodow FROM d) < 6)
                   [1 + abs(hashtext('fxday' || r.rm_code || c.random_seed)) % 20] AS work_day
        FROM ms17_rm r CROSS JOIN ms18_cfg c
        WHERE abs(hashtext('fx' || r.rm_code || c.random_seed)) % 100 < 72
    ) s
) f
JOIN work_type wt ON wt.code = 'WT_FX'
JOIN employee e ON e.id = f.employee_id
WHERE f.work_day < f.business_date AND f.cif IS NOT NULL
ON CONFLICT DO NOTHING;

INSERT INTO work_activity (id, work_id, actor_employee_id, action, message, created_at)
SELECT md5('ms-activity:assigned:' || w.code)::uuid, w.id, w.created_by, 'ASSIGNED', 'Việc được giao', w.assigned_at
FROM work w WHERE w.code LIKE 'W-MS-2027-01-%-FX01'
ON CONFLICT DO NOTHING;

-- P3D-09 (D05): unconverted consultations of 2026. The 2026 history has about 65.6 Work per RM per month against the
-- D05 reference of 80; the groups furthest below their weight are direct credit, credit cards and insurance. Each RM
-- gets CANCELLED consultations of those groups (customer not interested), with no submission, transaction or ledger,
-- so no Actual and no D04 anchor moves. Volume = department weight (ms18_group) x unconverted share x behaviour level
-- (ms17_rm) x season x the part of the month after the hire date; never a flat 80 and nothing on or after the
-- business date. No customer CIF is invented for them.
CREATE TEMP TABLE ms18_unconverted ON COMMIT DROP AS
WITH month AS (
    SELECT p.code AS period_code, p.start_date, p.end_date, extract(month FROM p.start_date)::int AS month_no
    FROM evaluation_period p WHERE p.period_type = 'MONTH' AND p.start_date BETWEEN DATE '2026-01-01' AND DATE '2026-12-01'
), share (grp, unconverted) AS (VALUES ('DIRECT_LOAN', 0.55), ('CREDIT_CARD', 0.45), ('INSURANCE', 0.60)),
sized AS (
    SELECT r.rm_code, r.employee_id, e.manager_id, m.period_code, m.start_date, m.end_date, g.grp, g.work_types,
           GREATEST(m.start_date, COALESCE(r.hire_date, m.start_date)) AS first_day,
           round(CASE r.dept_code WHEN 'CN-HN-TS' THEN g.ts WHEN 'CN-HN-PGD-CB' THEN g.cb WHEN 'CN-HN-PGD-CL' THEN g.cl ELSE g.hd END
                 * s.unconverted * r.volume_factor
                 * (ARRAY[0.85, 0.80, 1.00, 1.00, 1.00, 0.95, 0.95, 1.00, 1.00, 1.05, 1.10, 1.20])[m.month_no]
                 * (m.end_date - GREATEST(m.start_date, COALESCE(r.hire_date, m.start_date)) + 1)
                 / (m.end_date - m.start_date + 1)::numeric)::int AS n
    FROM ms17_rm r
    JOIN employee e ON e.id = r.employee_id
    CROSS JOIN month m
    JOIN ms18_group g ON g.grp IN (SELECT grp FROM share)
    JOIN share s ON s.grp = g.grp
    WHERE m.end_date >= COALESCE(r.hire_date, m.start_date)
)
SELECT s.*, k, 'W-LOST-' || replace(s.period_code, '-', '') || '-' || replace(s.rm_code, '-', '') || '-' || s.grp || '-' || k AS code,
       s.work_types[1 + abs(hashtext('u18t' || s.rm_code || s.period_code || s.grp || k || c.random_seed)) % array_length(s.work_types, 1)] AS work_type_code,
       s.first_day + abs(hashtext('u18d' || s.rm_code || s.period_code || s.grp || k || c.random_seed)) % (s.end_date - s.first_day + 1) AS work_day,
       c.business_date
FROM sized s CROSS JOIN ms18_cfg c CROSS JOIN generate_series(1, s.n) AS k;

INSERT INTO work (id, work_type_id, assignee_employee_id, created_by, code, title, description,
    planned_start_date, planned_end_date, status, assigned_at, updated_at)
SELECT md5('ms-lost-work:' || u.code)::uuid, wt.id, u.employee_id, COALESCE(u.manager_id, u.employee_id), u.code,
       'Tư vấn ' || lower(wt.name) || ' / ' || u.period_code, 'Khách hàng chưa có nhu cầu sau buổi tư vấn.',
       u.work_day, u.work_day + 3, 'CANCELLED',
       (u.work_day + time '09:00') AT TIME ZONE 'Asia/Ho_Chi_Minh', (u.work_day + time '16:00') AT TIME ZONE 'Asia/Ho_Chi_Minh'
FROM ms18_unconverted u JOIN work_type wt ON wt.code = u.work_type_code
WHERE u.work_day < u.business_date
ON CONFLICT DO NOTHING;

INSERT INTO work_activity (id, work_id, actor_employee_id, action, message, created_at)
SELECT md5('ms-lost-activity:' || a.key || ':' || u.code)::uuid, md5('ms-lost-work:' || u.code)::uuid, a.actor, a.action, a.message, a.at
FROM ms18_unconverted u
CROSS JOIN LATERAL (VALUES
    ('assigned', COALESCE(u.manager_id, u.employee_id), 'ASSIGNED', 'Việc được giao', (u.work_day + time '09:00') AT TIME ZONE 'Asia/Ho_Chi_Minh'),
    ('cancel', u.employee_id, 'STATUS_CHANGED', 'Hủy công việc: Khách hàng chưa có nhu cầu', (u.work_day + time '16:00') AT TIME ZONE 'Asia/Ho_Chi_Minh')
) AS a(key, actor, action, message, at)
WHERE u.work_day < u.business_date
ON CONFLICT DO NOTHING;

-- ===== Service ratings (formerly 19_master_spec_service_ratings.sql) =====
-- Master Spec seed (BPMS-SEED-DATA-MASTER-SPEC v1.3, Spec 08 §8.2, D10/D12/D14/D16): customer service ratings
-- of the 28 CN-HN RM, as ServiceRatingImportService stores them (one SERVICE_RATING import batch per month, one rating
-- per Core Banking interaction code, score 1-5). Ratings feed no ledger and no score directly.
--
-- * Months whose MONTH period is LOCKED or CLOSED are skipped: the import rejects them (PeriodLockGuard), so 2025 is
--   not rebuilt here (reported as BLOCKED by the closed periods, D10).
-- * 12-33 ratings per RM per month, with some empty or small months; the star mix follows the RM's quality level
--   (Spec 08 §8.2 table), independent of sales results. Nothing on or after bpms.business_date or before a hire date.
-- * Ratings are laid out over the whole month (hire-date share only, N-01) and only then cut at bpms.business_date, so
--   a rating keeps its code/date/score when the DB is reseeded with a later business date; the running month naturally
--   has fewer ratings as fewer days have elapsed. import_batch totals/imported_at are kept in step the same way via
--   ON CONFLICT DO UPDATE, so a progressed DB ends up with the same batch values as a fresh one at the same date.

-- ms19_level, ms19_quality and pg_temp.ms19_ratings are created by File 03, which builds the 2026 CSAT and 1-star
-- readings from the same ratings (P3D-08).
CREATE TEMP TABLE ms19_rm ON COMMIT DROP AS
SELECT r.*, COALESCE(q.quality, 'ON_PAR') AS quality FROM ms17_rm r LEFT JOIN ms19_quality q ON q.rm_code = r.rm_code;

CREATE TEMP TABLE ms19_month ON COMMIT DROP AS
SELECT p.code AS period_code, p.start_date, p.end_date,
       -- imported on the 3rd of the next month for a finished month, or the day before the business date for the
       -- running one; "finished" is end_date itself, not a value cut by business_date (N-01).
       CASE WHEN p.end_date < cfg.business_date
            THEN (p.end_date + 3)::timestamp AT TIME ZONE 'Asia/Ho_Chi_Minh' + interval '9 hours'
            ELSE (cfg.business_date - 1)::timestamp AT TIME ZONE 'Asia/Ho_Chi_Minh' + interval '16 hours' END AS imported_at,
       cfg.random_seed, cfg.business_date
FROM evaluation_period p
CROSS JOIN ms17_cfg cfg
WHERE p.period_type = 'MONTH' AND p.status NOT IN ('LOCKED', 'CLOSED')
  AND p.start_date >= DATE '2025-01-01' AND p.start_date < cfg.business_date;

CREATE TEMP TABLE ms19_rating ON COMMIT DROP AS
SELECT m.period_code, m.imported_at, r.rm_code, r.employee_id, x.code, x.rating_date, x.score
FROM ms19_month m
CROSS JOIN ms19_rm r
CROSS JOIN LATERAL pg_temp.ms19_ratings(r.rm_code, r.quality, m.period_code, m.start_date, m.end_date,
    GREATEST(m.start_date, COALESCE(r.hire_date, m.start_date)), m.random_seed, m.business_date) x;

-- Kept in step with a later business date: the running month's totals/imported_at grow as more days elapse, and a
-- month that finishes between reseeds switches from the running rule to the finished one (N-01).
-- From 2027 the importer also confirms how far the file covers the branch (P6Z-01 S2): the whole finished month, else
-- the day before the import, as the import screen accepts no later day. Older files carry no such confirmation.
INSERT INTO import_batch (id, file_type, file_name, total_rows, imported_rows, duplicate_rows, error_rows, imported_by, imported_at,
    covered_department_id, data_complete_through)
SELECT md5('ms-rating-batch:' || r.period_code)::uuid, 'SERVICE_RATING',
       'danh-gia-dich-vu-cn-hn-' || r.period_code || '.xlsx', count(*), count(*), 0, 0, i.id, min(r.imported_at),
       CASE WHEN m.start_date >= DATE '2027-01-01' THEN d.id END,
       CASE WHEN m.start_date >= DATE '2027-01-01' THEN LEAST(m.end_date, m.business_date - 2) END
FROM ms19_rating r JOIN ms19_month m ON m.period_code = r.period_code
JOIN employee i ON i.employee_code = 'NV001' JOIN department d ON d.code = 'CN-HN'
GROUP BY r.period_code, i.id, d.id, m.start_date, m.end_date, m.business_date
ON CONFLICT (id) DO UPDATE SET total_rows = EXCLUDED.total_rows, imported_rows = EXCLUDED.imported_rows,
    imported_at = EXCLUDED.imported_at, covered_department_id = EXCLUDED.covered_department_id,
    data_complete_through = EXCLUDED.data_complete_through;

INSERT INTO service_rating (id, import_batch_id, employee_id, transaction_code, rating_date, score, customer_comment, created_at)
SELECT md5('ms-rating:' || r.code)::uuid, md5('ms-rating-batch:' || r.period_code)::uuid, r.employee_id, r.code,
       r.rating_date, r.score,
       CASE r.score WHEN 1 THEN 'Chờ lâu, chưa được hướng dẫn đầy đủ.' WHEN 2 THEN 'Thủ tục còn phức tạp.' END,
       r.imported_at
FROM ms19_rating r
ON CONFLICT DO NOTHING;

-- P3D-08 guard: every rating behind a 2026 CSAT / 1-star reading of File 03 is one of the ratings imported above,
-- with the same score, so the readings stay equal to sum(score) / count over service_rating.
DO $$
DECLARE missing text;
BEGIN
    SELECT string_agg(x.rating, ',') INTO missing
    FROM (SELECT unnest(r.ratings) AS rating FROM seed_rating_reading r) x
    WHERE NOT EXISTS (SELECT 1 FROM service_rating s
                      WHERE s.transaction_code || ':' || s.score = x.rating);
    IF missing IS NOT NULL THEN
        RAISE EXCEPTION 'BLOCKED: CSAT readings use ratings that were not imported: %', left(missing, 300);
    END IF;
END $$;

-- ===== Close stale 2026 works (formerly 20_close_stale_2026_works.sql) =====
-- File 03 leaves two W-SALES works per RM and month (01-11/2026) waiting, returned or asked for more documents, and no later
-- step finishes them, so on the 2027 business date they were 65 to 370 days late. They are closed one week after their
-- deadline: the result is rejected and the work cancelled. No result was ever approved, so no actual, credit or score moves.
-- The not-started works of 11/2026 and the EVL-PENDING-* cases stay open as the long-overdue examples.
-- Skipped in acceptance mode, whose tests use these states. Safe to rerun: a cancelled work is not picked again.
CREATE TEMP TABLE stale_2026_work ON COMMIT DROP AS
SELECT w.id AS work_id, w.assignee_employee_id, r.id AS submission_id,
       (w.planned_end_date + 7 + time '09:00') AT TIME ZONE 'Asia/Ho_Chi_Minh' AS closed_at
FROM work w
JOIN result_submission r ON r.work_id = w.id
WHERE w.code ~ '^W-SALES-2026-(0[1-9]|1[01])-'
  AND w.status IN ('SUBMITTED', 'REJECTED', 'IN_PROGRESS', 'OVERDUE')
  -- A work somebody resubmitted or appealed is no longer seed backlog.
  AND NOT EXISTS (SELECT 1 FROM result_submission x WHERE x.work_id = w.id AND x.id <> r.id)
  AND NOT EXISTS (SELECT 1 FROM appeal a WHERE a.work_id = w.id);

-- trg_close_submission_on_approval turns the submission REJECTED.
UPDATE verification v
SET decision = 'REJECTED', verified_at = s.closed_at, comment = 'Khách hàng không bổ sung hồ sơ đúng hạn.'
FROM stale_2026_work s
WHERE v.result_submission_id = s.submission_id AND v.decision IN ('PENDING', 'NEED_MORE_INFO');

UPDATE work w SET status = 'CANCELLED' FROM stale_2026_work s WHERE w.id = s.work_id;

INSERT INTO work_activity (id, work_id, actor_employee_id, action, message, created_at)
SELECT md5('seed-stale-close:' || s.work_id)::uuid, s.work_id, s.assignee_employee_id, 'STATUS_CHANGED',
       'Hủy công việc: Khách hàng không bổ sung hồ sơ đúng hạn', s.closed_at
FROM stale_2026_work s
ON CONFLICT DO NOTHING;
