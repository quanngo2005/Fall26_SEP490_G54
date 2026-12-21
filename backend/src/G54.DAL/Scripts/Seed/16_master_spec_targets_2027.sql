-- Master Spec seed, File 16 (BPMS-SEED-DATA-MASTER-SPEC v1.3, Spec 01 §1.2-1.3, Spec 02, Spec 03, Spec 04, §14.B-C):
-- the approved 2027 plan of CN-HN. CN-HL and every other year are not touched.
--
-- * Four official Spec 01 KPIs down to each of the 28 RM (Spec 04 matrix): direct disbursement 504 tỷ (D20, SUM),
--   loan outstanding 966 tỷ (D20, BALANCE), new term deposits 336 tỷ and new customers 3.360.
--   Tree: branch YEAR -> department YEAR -> team YEAR (TS, CB) -> RM YEAR (ORG); SUM KPIs then go unit YEAR -> QUARTER
--   -> MONTH (PERIOD) by the Spec 03 seasonality, while each BALANCE quarter/month end is its own ORG tree.
-- * The other sales KPIs of profile B also reach each RM. Spec 02 gives their department totals but no per-RM figure, so
--   (stated assumption, Spec 01 §1.2) each department total is shared over its RM by the RM's Spec 04 weight: deposit
--   for the money / savings / insurance products, new customers for the account, card, eBanking and QR counts. Months
--   follow the Spec 03 term-deposit or new-customer season. Largest remainder rounding (whole units, triệu for money)
--   keeps each department year and each RM year exact.
-- * Rate KPIs (card activation, lead conversion, products per customer) carry the Spec 01 threshold on every unit and
--   period, each period its own ORG tree. NFI and card fees stay at branch and department YEAR (not in profile B).
-- * BALANCE months follow the Spec 03 branch path 846 ... 966 tỷ; each RM moves from its opening to its closing balance
--   in the same proportion, rounded to triệu with the largest remainder per month so the branch path is exact.
-- * New customers are whole people: RM x month cells are rounded so both each RM year and each branch month hold.
-- No Actual is written here. KPI_LOAN_DISB (referral) is not used.

CREATE TEMP TABLE ms16_rm (rm_code text PRIMARY KEY, unit_code text, disb int, open_bal int, close_bal int,
                           deposit int, new_cust int) ON COMMIT DROP;
INSERT INTO ms16_rm VALUES
 ('NV004', 'CN-HN-TS-T1', 18, 42, 46, 16, 92), ('NV002', 'CN-HN-TS-T1', 23, 37, 43, 12, 108),
 ('NV005', 'CN-HN-TS-T1', 16, 31, 35, 15, 124), ('NV006', 'CN-HN-TS-T1', 15, 28, 32, 11, 132),
 ('NV012', 'CN-HN-TS-T1', 20, 34, 39, 13, 110), ('NV046-SO', 'CN-HN-TS-T1', 13, 20, 24, 9, 130),
 ('NV047-SO', 'CN-HN-TS-T1', 14, 22, 26, 10, 128),
 ('NV007', 'CN-HN-TS-T2', 17, 41, 45, 17, 90), ('NV008', 'CN-HN-TS-T2', 22, 39, 44, 14, 100),
 ('NV009', 'CN-HN-TS-T2', 19, 36, 40, 15, 114), ('NV010', 'CN-HN-TS-T2', 18, 32, 36, 13, 122),
 ('NV016', 'CN-HN-TS-T2', 15, 28, 31, 11, 130),
 ('NV019', 'CN-HN-PGD-CB-T1', 21, 34, 39, 11, 120), ('NV017', 'CN-HN-PGD-CB-T1', 18, 30, 34, 10, 135),
 ('NV024', 'CN-HN-PGD-CB-T1', 15, 23, 27, 9, 150), ('NV025', 'CN-HN-PGD-CB-T1', 17, 25, 30, 10, 145),
 ('NV026', 'CN-HN-PGD-CB-T2', 22, 33, 39, 12, 115), ('NV027', 'CN-HN-PGD-CB-T2', 19, 28, 32, 11, 130),
 ('NV028', 'CN-HN-PGD-CB-T2', 18, 27, 31, 9, 135), ('NV029', 'CN-HN-PGD-CB-T2', 14, 22, 26, 8, 150),
 ('NV003', 'CN-HN-PGD-CL', 21, 40, 45, 19, 90), ('NV020', 'CN-HN-PGD-CL', 20, 36, 41, 16, 105),
 ('NV021', 'CN-HN-PGD-CL', 17, 31, 35, 15, 115), ('NV030', 'CN-HN-PGD-CL', 14, 25, 29, 12, 122),
 ('NV032', 'CN-HN-PGD-HD', 24, 31, 37, 11, 102), ('NV033', 'CN-HN-PGD-HD', 21, 26, 32, 10, 112),
 ('NV034', 'CN-HN-PGD-HD', 18, 21, 26, 9, 122), ('NV035', 'CN-HN-PGD-HD', 15, 18, 22, 8, 132);

-- Spec 03 seasonality (% of the year) and the Spec 03 / §14.C branch outstanding path (tỷ).
CREATE TEMP TABLE ms16_season (kpi_code text, month_no int, pct int, PRIMARY KEY (kpi_code, month_no)) ON COMMIT DROP;
INSERT INTO ms16_season
SELECT s.kpi_code, m.month_no, (s.pcts)[m.month_no]
FROM (VALUES ('KPI_DIRECT_LOAN_DISB', ARRAY[7, 5, 8, 8, 8, 9, 8, 8, 9, 9, 10, 11]),
             ('KPI_TERM_DEP', ARRAY[9, 6, 9, 8, 8, 9, 7, 8, 9, 8, 9, 10]),
             ('KPI_NEW_CUST', ARRAY[7, 5, 9, 8, 8, 10, 8, 9, 9, 8, 9, 10])) AS s(kpi_code, pcts)
CROSS JOIN generate_series(1, 12) AS m(month_no);

CREATE TEMP TABLE ms16_balance_path (month_no int PRIMARY KEY, branch_close numeric) ON COMMIT DROP;
INSERT INTO ms16_balance_path
SELECT m, (ARRAY[846.00, 849.00, 858.90, 867.90, 877.90, 890.40, 899.40, 909.40, 921.90, 933.90, 947.90, 966.00])[m]
FROM generate_series(1, 12) AS m;

-- Input guards: the matrix must reproduce the Spec 02 department totals and the Spec 03 path before anything is written.
DO $$
DECLARE
    actual text;
BEGIN
    SELECT string_agg(unit || ':' || disb || '/' || open_bal || '/' || close_bal || '/' || deposit || '/' || new_cust, ',' ORDER BY unit)
    INTO actual
    FROM (SELECT CASE WHEN unit_code LIKE 'CN-HN-TS%' THEN 'TS' WHEN unit_code LIKE 'CN-HN-PGD-CB%' THEN 'CB'
                      WHEN unit_code = 'CN-HN-PGD-CL' THEN 'CL' ELSE 'HD' END AS unit,
                 sum(disb) disb, sum(open_bal) open_bal, sum(close_bal) close_bal, sum(deposit) deposit, sum(new_cust) new_cust
          FROM ms16_rm GROUP BY 1) d;
    IF actual IS DISTINCT FROM 'CB:144/222/258/80/1080,CL:72/132/150/62/432,HD:78/96/117/38/468,TS:210/390/441/156/1380' THEN
        RAISE EXCEPTION 'File 16 RM matrix does not match Spec 02: %', actual;
    END IF;
    IF (SELECT count(*) FROM ms16_season GROUP BY kpi_code HAVING sum(pct) <> 100 LIMIT 1) IS NOT NULL THEN
        RAISE EXCEPTION 'File 16 seasonality does not total 100%%';
    END IF;
    IF (SELECT count(*) FROM ms16_rm r JOIN employee e ON e.employee_code = r.rm_code AND e.status = 'ACTIVE'
        JOIN department d ON d.id = e.department_id AND d.code = r.unit_code) <> 28 THEN
        RAISE EXCEPTION 'File 16 roster: not every Spec 04 RM is active in the listed unit';
    END IF;
END $$;

-- RM x month cells, in KPI units (VND for money, people for customers).
CREATE TEMP TABLE ms16_cell (kpi_code text, rm_code text, month_no int, value numeric, PRIMARY KEY (kpi_code, rm_code, month_no)) ON COMMIT DROP;

-- Money SUM KPIs: whole tỷ × whole % is an exact multiple of 10 triệu, so no rounding and both margins hold.
INSERT INTO ms16_cell
SELECT s.kpi_code, r.rm_code, s.month_no,
       CASE s.kpi_code WHEN 'KPI_DIRECT_LOAN_DISB' THEN r.disb ELSE r.deposit END * s.pct * 10000000::numeric
FROM ms16_rm r
JOIN ms16_season s ON s.kpi_code IN ('KPI_DIRECT_LOAN_DISB', 'KPI_TERM_DEP');

-- New customers: controlled rounding. Branch month = largest remainder of 3.360 × season (235, 168, 303, ...), RM year =
-- Spec 04 value; cells start from floor and take +1 by descending fraction while both their row and column still miss.
DO $$
DECLARE
    c record;
    missing int;
BEGIN
    CREATE TEMP TABLE ms16_nc ON COMMIT DROP AS
    SELECT r.rm_code, s.month_no, r.new_cust * s.pct / 100.0 AS exact, floor(r.new_cust * s.pct / 100.0)::int AS v
    FROM ms16_rm r JOIN ms16_season s ON s.kpi_code = 'KPI_NEW_CUST';

    CREATE TEMP TABLE ms16_nc_col ON COMMIT DROP AS
    WITH b AS (SELECT month_no, 3360 * pct / 100.0 AS exact FROM ms16_season WHERE kpi_code = 'KPI_NEW_CUST'),
         f AS (SELECT month_no, exact, floor(exact)::int AS v,
                      row_number() OVER (ORDER BY exact - floor(exact) DESC, month_no) AS rk FROM b)
    SELECT month_no, v + (rk <= 3360 - (SELECT sum(v) FROM f))::int AS target FROM f;

    FOR pass IN 1..2 LOOP
        FOR c IN SELECT rm_code, month_no FROM ms16_nc
                 ORDER BY CASE WHEN pass = 1 THEN exact - v ELSE 0 END DESC, rm_code, month_no LOOP
            UPDATE ms16_nc n SET v = n.v + 1
            WHERE n.rm_code = c.rm_code AND n.month_no = c.month_no
              AND (SELECT r.new_cust FROM ms16_rm r WHERE r.rm_code = c.rm_code)
                  > (SELECT sum(x.v) FROM ms16_nc x WHERE x.rm_code = c.rm_code)
              AND (SELECT t.target FROM ms16_nc_col t WHERE t.month_no = c.month_no)
                  > (SELECT sum(x.v) FROM ms16_nc x WHERE x.month_no = c.month_no)
              AND (pass = 1 OR n.v < ceil(n.exact) + 1);
        END LOOP;
    END LOOP;

    SELECT 3360 - sum(v) INTO missing FROM ms16_nc;
    IF missing <> 0 THEN
        RAISE EXCEPTION 'File 16: new-customer matrix could not be rounded to both margins (% left)', missing;
    END IF;
    INSERT INTO ms16_cell SELECT 'KPI_NEW_CUST', rm_code, month_no, v FROM ms16_nc;
END $$;

-- BALANCE: RM month-end balance = opening + (closing - opening) × branch growth share, in VND rounded to triệu; the
-- rounding remainder of each month goes to the largest fractions so the RM sum equals the branch path exactly.
INSERT INTO ms16_cell
WITH exact AS (
    SELECT r.rm_code, p.month_no, p.branch_close,
           (r.open_bal + (r.close_bal - r.open_bal) * (p.branch_close - 840) / 126) * 1000 AS trieu
    FROM ms16_rm r CROSS JOIN ms16_balance_path p
), ranked AS (
    SELECT e.*, floor(e.trieu) AS base,
           row_number() OVER (PARTITION BY e.month_no ORDER BY e.trieu - floor(e.trieu) DESC, e.rm_code) AS rk,
           e.branch_close * 1000 - sum(floor(e.trieu)) OVER (PARTITION BY e.month_no) AS short
    FROM exact e
)
SELECT 'KPI_LOAN_OUTSTANDING', rm_code, month_no, (base + (rk <= short)::int) * 1000000
FROM ranked;

-- The other SUM sales KPIs: RM year = department total x RM weight (largest remainder in steps of one unit / one triệu),
-- RM month = RM year x season (largest remainder within the RM year).
CREATE TEMP TABLE ms16_share (kpi_code text PRIMARY KEY, ts numeric, cb numeric, cl numeric, hd numeric, step numeric,
                              weight text, season text) ON COMMIT DROP;
INSERT INTO ms16_share VALUES
 ('KPI_CASA', 42000, 34000, 13000, 11000, 1000000, 'deposit', 'KPI_TERM_DEP'),
 ('KPI_AUTO_SAVING', 600, 360, 240, 144, 1, 'deposit', 'KPI_TERM_DEP'),
 ('KPI_INSURANCE', 624, 336, 240, 144, 1000000, 'deposit', 'KPI_TERM_DEP'),
 ('KPI_INSURANCE_CNT', 78, 42, 30, 18, 1, 'deposit', 'KPI_TERM_DEP'),
 ('KPI_FX_FEE', 288, 96, 84, 36, 1000000, 'deposit', 'KPI_TERM_DEP'),
 ('KPI_ACC_OPEN', 1720, 1380, 520, 580, 1, 'new_cust', 'KPI_NEW_CUST'),
 ('KPI_CARD_DEBIT', 960, 768, 288, 336, 1, 'new_cust', 'KPI_NEW_CUST'),
 ('KPI_CARD_CREDIT', 300, 180, 96, 96, 1, 'new_cust', 'KPI_NEW_CUST'),
 ('KPI_EBANK_ACTIVE', 1224, 1008, 360, 432, 1, 'new_cust', 'KPI_NEW_CUST'),
 ('KPI_QR', 168, 204, 48, 84, 1, 'new_cust', 'KPI_NEW_CUST');

INSERT INTO ms16_cell
WITH rm AS (
    SELECT r.rm_code,
           CASE WHEN r.unit_code LIKE 'CN-HN-TS%' THEN 1 WHEN r.unit_code LIKE 'CN-HN-PGD-CB%' THEN 2
                WHEN r.unit_code = 'CN-HN-PGD-CL' THEN 3 ELSE 4 END AS dept_no, r.deposit, r.new_cust
    FROM ms16_rm r
), year_exact AS (
    SELECT s.kpi_code, s.step, s.season, rm.rm_code, rm.dept_no,
           (ARRAY[s.ts, s.cb, s.cl, s.hd])[rm.dept_no]
               * CASE s.weight WHEN 'deposit' THEN rm.deposit ELSE rm.new_cust END
               / sum(CASE s.weight WHEN 'deposit' THEN rm.deposit ELSE rm.new_cust END) OVER (PARTITION BY s.kpi_code, rm.dept_no)
               AS units,
           (ARRAY[s.ts, s.cb, s.cl, s.hd])[rm.dept_no] AS dept_units
    FROM ms16_share s CROSS JOIN rm
), year_rounded AS (
    SELECT y.*, floor(y.units) + (row_number() OVER (PARTITION BY y.kpi_code, y.dept_no ORDER BY y.units - floor(y.units) DESC, y.rm_code)
               <= y.dept_units - sum(floor(y.units)) OVER (PARTITION BY y.kpi_code, y.dept_no))::int AS year_units
    FROM year_exact y
), month_exact AS (
    SELECT y.kpi_code, y.step, y.rm_code, y.year_units, se.month_no, y.year_units * se.pct / 100.0 AS units
    FROM year_rounded y JOIN ms16_season se ON se.kpi_code = y.season
)
SELECT m.kpi_code, m.rm_code, m.month_no,
       (floor(m.units) + (row_number() OVER (PARTITION BY m.kpi_code, m.rm_code ORDER BY m.units - floor(m.units) DESC, m.month_no)
           <= m.year_units - sum(floor(m.units)) OVER (PARTITION BY m.kpi_code, m.rm_code))::int) * m.step
FROM month_exact m;

-- Owners: every unit of the tree with its parent unit; RM rows also carry the employee.
CREATE TEMP TABLE ms16_unit ON COMMIT DROP AS
SELECT d.code AS unit_code, d.id AS department_id, NULL::uuid AS employee_id, parent.code AS parent_unit
FROM department d
LEFT JOIN department parent ON parent.id = d.parent_department_id
WHERE d.code IN ('CN-HN', 'CN-HN-TS', 'CN-HN-TS-T1', 'CN-HN-TS-T2', 'CN-HN-PGD-CB', 'CN-HN-PGD-CB-T1',
                 'CN-HN-PGD-CB-T2', 'CN-HN-PGD-CL', 'CN-HN-PGD-HD')
UNION ALL
SELECT r.rm_code, NULL, e.id, r.unit_code
FROM ms16_rm r JOIN employee e ON e.employee_code = r.rm_code;

-- Month values for every unit: the sum of its RM (BALANCE too: portfolios of different RM do not overlap).
CREATE TEMP TABLE ms16_unit_month ON COMMIT DROP AS
WITH RECURSIVE owner_of(unit_code, rm_code) AS (
    SELECT rm_code, rm_code FROM ms16_rm
    UNION ALL
    SELECT u.parent_unit, o.rm_code FROM owner_of o JOIN ms16_unit u ON u.unit_code = o.unit_code
    WHERE u.parent_unit IS NOT NULL
)
SELECT c.kpi_code, o.unit_code, c.month_no, sum(c.value) AS value
FROM owner_of o JOIN ms16_cell c ON c.rm_code = o.rm_code
GROUP BY c.kpi_code, o.unit_code, c.month_no;

-- The other Spec 02 rows, department totals (money in VND, counts as is). Branch = sum of departments.
CREATE TEMP TABLE ms16_dept_only (kpi_code text, unit_code text, value numeric) ON COMMIT DROP;
INSERT INTO ms16_dept_only
SELECT v.kpi_code, u.unit_code, (ARRAY[v.ts, v.cb, v.cl, v.hd])[u.n] * v.scale
FROM (VALUES ('KPI_NFI', 2400, 1260, 840, 540, 1000000::numeric), ('KPI_FEE_CARD', 468, 276, 144, 120, 1000000)
) AS v(kpi_code, ts, cb, cl, hd, scale)
CROSS JOIN (VALUES (1, 'CN-HN-TS'), (2, 'CN-HN-PGD-CB'), (3, 'CN-HN-PGD-CL'), (4, 'CN-HN-PGD-HD')) AS u(n, unit_code);

-- All rows to write, keyed by unit, KPI and period code; ids are stable so a rerun inserts nothing.
CREATE TEMP TABLE ms16_target ON COMMIT DROP AS
WITH full_tree AS (
    -- YEAR (ORG tree): SUM = sum of months, BALANCE = December balance
    SELECT 1 AS tier, m.kpi_code, m.unit_code, '2027' AS period_code, u.parent_unit, '2027' AS parent_period,
           'ORG' AS split,
           CASE WHEN m.kpi_code = 'KPI_LOAN_OUTSTANDING' THEN max(m.value) FILTER (WHERE m.month_no = 12) ELSE sum(m.value) END AS value
    FROM ms16_unit_month m JOIN ms16_unit u ON u.unit_code = m.unit_code
    GROUP BY m.kpi_code, m.unit_code, u.parent_unit
    UNION ALL
    -- QUARTER: SUM is a PERIOD split of the unit year. BALANCE is a closing balance, never split over time: each quarter
    -- end is its own ORG tree (branch -> department -> team -> RM on the same date), which also stays additive if a
    -- migration rollback turns BALANCE into SUM.
    SELECT 2, m.kpi_code, m.unit_code, '2027-Q' || ((m.month_no + 2) / 3),
           CASE WHEN m.kpi_code = 'KPI_LOAN_OUTSTANDING' THEN u.parent_unit ELSE m.unit_code END,
           CASE WHEN m.kpi_code = 'KPI_LOAN_OUTSTANDING' THEN '2027-Q' || ((m.month_no + 2) / 3) ELSE '2027' END,
           CASE WHEN m.kpi_code = 'KPI_LOAN_OUTSTANDING' THEN 'ORG' ELSE 'PERIOD' END,
           CASE WHEN m.kpi_code = 'KPI_LOAN_OUTSTANDING' THEN max(m.value) FILTER (WHERE m.month_no % 3 = 0) ELSE sum(m.value) END
    FROM ms16_unit_month m JOIN ms16_unit u ON u.unit_code = m.unit_code
    GROUP BY m.kpi_code, m.unit_code, u.parent_unit, (m.month_no + 2) / 3
    UNION ALL
    -- MONTH: SUM is a PERIOD split of the unit quarter, BALANCE an ORG tree per month end as above.
    SELECT 3, m.kpi_code, m.unit_code, '2027-' || lpad(m.month_no::text, 2, '0'),
           CASE WHEN m.kpi_code = 'KPI_LOAN_OUTSTANDING' THEN u.parent_unit ELSE m.unit_code END,
           CASE WHEN m.kpi_code = 'KPI_LOAN_OUTSTANDING' THEN '2027-' || lpad(m.month_no::text, 2, '0')
                ELSE '2027-Q' || ((m.month_no + 2) / 3) END,
           CASE WHEN m.kpi_code = 'KPI_LOAN_OUTSTANDING' THEN 'ORG' ELSE 'PERIOD' END, m.value
    FROM ms16_unit_month m JOIN ms16_unit u ON u.unit_code = m.unit_code
), rate_tree AS (
    -- Rate KPIs: the same Spec 01 threshold on every unit and period, each period its own ORG tree.
    SELECT 1 AS tier, r.kpi_code, u.unit_code, p.code AS period_code, u.parent_unit, p.code AS parent_period,
           'ORG' AS split, r.value
    FROM (VALUES ('KPI_CARD_ACTIVE', 85::numeric), ('KPI_LEAD_CONV', 25), ('KPI_CROSS_SELL', 2.8)) AS r(kpi_code, value)
    CROSS JOIN ms16_unit u
    CROSS JOIN evaluation_period p
    WHERE p.code = '2027' OR p.code ~ '^2027-Q[1-4]$' OR p.code ~ '^2027-(0[1-9]|1[0-2])$'
), dept_only AS (
    SELECT 1 AS tier, kpi_code, 'CN-HN' AS unit_code, '2027' AS period_code, NULL::text AS parent_unit,
           NULL::text AS parent_period, NULL::text AS split, sum(value) AS value
    FROM ms16_dept_only GROUP BY kpi_code
    UNION ALL
    SELECT 1, kpi_code, unit_code, '2027', 'CN-HN', '2027', 'ORG', value FROM ms16_dept_only
)
SELECT t.tier, t.kpi_code, t.unit_code, t.period_code, t.value,
       md5('ms-target-2027:' || t.unit_code || ':' || t.kpi_code || ':' || t.period_code)::uuid AS id,
       CASE WHEN t.parent_unit IS NOT NULL
            THEN md5('ms-target-2027:' || t.parent_unit || ':' || t.kpi_code || ':' || t.parent_period)::uuid END AS parent_id,
       CASE WHEN t.parent_unit IS NOT NULL THEN t.split END AS split
FROM (SELECT * FROM full_tree UNION ALL SELECT * FROM rate_tree UNION ALL SELECT * FROM dept_only) t;

-- D15: never overwrite or stack on a plan that someone else already issued for the same owner, KPI and 2027 period.
DO $$
DECLARE
    conflict text;
BEGIN
    SELECT string_agg(DISTINCT t.unit_code || '/' || t.kpi_code || '/' || t.period_code, ', ') INTO conflict
    FROM ms16_target t
    JOIN ms16_unit u ON u.unit_code = t.unit_code
    JOIN kpi_definition k ON k.code = t.kpi_code
    JOIN evaluation_period p ON p.code = t.period_code
    JOIN target_assignment existing
      ON existing.kpi_definition_id = k.id AND existing.evaluation_period_id = p.id
     AND existing.status = 'ACTIVE' AND existing.target_kind = 'PRIMARY'
     AND (existing.department_id = u.department_id OR existing.employee_id = u.employee_id)
    WHERE existing.id <> t.id;
    IF conflict IS NOT NULL THEN
        RAISE EXCEPTION 'File 16 stopped: 2027 targets already issued outside this seed for %', conflict;
    END IF;
END $$;

INSERT INTO business_objective (id, parent_objective_id, branch_id, code, name, description, start_date, end_date, status)
SELECT md5('ms-objective:OBJ-2027-HN')::uuid, NULL, d.id, 'OBJ-2027-HN', 'Kế hoạch kinh doanh Chi nhánh Hà Nội 2027',
       'Kế hoạch năm 2027 theo Master Spec v1.3: huy động, khách hàng mới, giải ngân trực tiếp và dư nợ cuối kỳ',
       '2027-01-01', '2027-12-31', 'ACTIVE'
FROM department d WHERE d.code = 'CN-HN'
ON CONFLICT DO NOTHING;

INSERT INTO objective_kpi (id, business_objective_id, kpi_definition_id)
SELECT md5('ms-objective-kpi:OBJ-2027-HN:' || k.code)::uuid, md5('ms-objective:OBJ-2027-HN')::uuid, k.id
FROM kpi_definition k
WHERE k.code IN (SELECT DISTINCT kpi_code FROM ms16_target)
ON CONFLICT DO NOTHING;

-- Plan issued 15/12/2026 and approved 22/12/2026 (before the year starts), effective from each period start.
INSERT INTO target_assignment (id, business_objective_id, kpi_definition_id, department_id, employee_id,
    evaluation_period_id, parent_assignment_id, split_dimension, target_value, status, assigned_at, approved_at,
    created_at, effective_from)
SELECT t.id, md5('ms-objective:OBJ-2027-HN')::uuid, k.id, u.department_id, u.employee_id, p.id, t.parent_id,
       t.split::target_split_dimension, t.value, 'ACTIVE',
       TIMESTAMPTZ '2026-12-15 08:00:00+07', TIMESTAMPTZ '2026-12-22 09:00:00+07', TIMESTAMPTZ '2026-12-15 08:00:00+07',
       p.start_date
FROM ms16_target t
JOIN ms16_unit u ON u.unit_code = t.unit_code
JOIN kpi_definition k ON k.code = t.kpi_code
JOIN evaluation_period p ON p.code = t.period_code
ORDER BY t.tier, CASE WHEN t.unit_code = 'CN-HN' THEN 0 WHEN t.unit_code LIKE 'CN-HN-%-T_' THEN 2 WHEN t.unit_code LIKE 'CN-HN-%' THEN 1 ELSE 3 END,
         t.unit_code, t.period_code
ON CONFLICT DO NOTHING;

-- D04: direct disbursement history 2025/2026 as its own dataset (Spec 01 §1.2: Target 420/440 tỷ, Actual 392/448 tỷ).
-- Profile B scores it only from 2027, so it stays at branch and department level: branch YEAR -> department YEAR (ORG,
-- Spec 02 2027 shares 210/144/72/78) -> QUARTER -> MONTH (PERIOD, Spec 03 disbursement season). Monthly Actual sits on
-- the department year (as NFI does): season x a stable 90-110% factor, rescaled so each year is exact. All money is
-- rounded to triệu by largest remainder. Never touches referral KPI_LOAN_DISB.
CREATE TEMP TABLE ms16_dl_month ON COMMIT DROP AS
WITH year_total (year_no, target, actual) AS (VALUES (2025, 420000::numeric, 392000::numeric), (2026, 440000, 448000)),
dept (unit_code, weight) AS (VALUES ('CN-HN-TS', 210), ('CN-HN-PGD-CB', 144), ('CN-HN-PGD-CL', 72), ('CN-HN-PGD-HD', 78)),
dept_exact AS (
    SELECT y.year_no, d.unit_code, y.target * d.weight / 504 AS exact FROM year_total y CROSS JOIN dept d
), dept_year AS (
    SELECT year_no, unit_code, floor(exact) + (row_number() OVER (PARTITION BY year_no ORDER BY exact - floor(exact) DESC, unit_code)
           <= (SELECT target FROM year_total t WHERE t.year_no = e.year_no) - sum(floor(exact)) OVER (PARTITION BY year_no))::int AS target
    FROM dept_exact e
), month_exact AS (
    SELECT d.year_no, d.unit_code, s.month_no, d.target * s.pct / 100.0 AS target_exact,
           s.pct * (90 + abs(hashtext('ms-dl-history:' || d.unit_code || ':' || d.year_no || ':' || s.month_no)) % 21) AS actual_weight
    FROM dept_year d JOIN ms16_season s ON s.kpi_code = 'KPI_DIRECT_LOAN_DISB'
), month_share AS (
    SELECT m.*, m.actual_weight * y.actual / sum(m.actual_weight) OVER (PARTITION BY m.year_no) AS actual_exact
    FROM month_exact m JOIN year_total y ON y.year_no = m.year_no
)
SELECT year_no, unit_code, month_no,
       (floor(target_exact) + (row_number() OVER (PARTITION BY year_no, unit_code ORDER BY target_exact - floor(target_exact) DESC, month_no)
           <= max(d_target) OVER (PARTITION BY year_no, unit_code) - sum(floor(target_exact)) OVER (PARTITION BY year_no, unit_code))::int) * 1000000 AS target,
       (floor(actual_exact) + (row_number() OVER (PARTITION BY year_no ORDER BY actual_exact - floor(actual_exact) DESC, unit_code, month_no)
           <= max(y_actual) OVER (PARTITION BY year_no) - sum(floor(actual_exact)) OVER (PARTITION BY year_no))::int) * 1000000 AS actual
FROM (SELECT s.*, d.target AS d_target, y.actual AS y_actual
      FROM month_share s JOIN dept_year d USING (year_no, unit_code) JOIN year_total y USING (year_no)) x;

CREATE TEMP TABLE ms16_dl_target ON COMMIT DROP AS
WITH rows AS (
    SELECT 1 AS tier, 'CN-HN' AS unit_code, year_no::text AS period_code, NULL::text AS parent_unit, NULL::text AS parent_period,
           NULL::text AS split, sum(target) AS value, year_no FROM ms16_dl_month GROUP BY year_no
    UNION ALL
    SELECT 2, unit_code, year_no::text, 'CN-HN', year_no::text, 'ORG', sum(target), year_no FROM ms16_dl_month GROUP BY year_no, unit_code
    UNION ALL
    SELECT 3, unit_code, year_no || '-Q' || ((month_no + 2) / 3), unit_code, year_no::text, 'PERIOD', sum(target), year_no
    FROM ms16_dl_month GROUP BY year_no, unit_code, (month_no + 2) / 3
    UNION ALL
    SELECT 4, unit_code, year_no || '-' || lpad(month_no::text, 2, '0'), unit_code, year_no || '-Q' || ((month_no + 2) / 3),
           'PERIOD', target, year_no FROM ms16_dl_month
)
SELECT r.*, md5('ms-dl-history:' || r.unit_code || ':' || r.period_code)::uuid AS id,
       CASE WHEN r.parent_unit IS NOT NULL THEN md5('ms-dl-history:' || r.parent_unit || ':' || r.parent_period)::uuid END AS parent_id
FROM rows r;

INSERT INTO target_assignment (id, business_objective_id, kpi_definition_id, department_id, employee_id,
    evaluation_period_id, parent_assignment_id, split_dimension, target_value, status, assigned_at, approved_at,
    created_at, effective_from)
SELECT t.id, CASE WHEN t.year_no = 2026 THEN o.id END, k.id, d.id, NULL, p.id, t.parent_id,
       t.split::target_split_dimension, t.value, 'ACTIVE',
       make_timestamptz(t.year_no, 1, 1, 8, 0, 0, 'Asia/Ho_Chi_Minh'), make_timestamptz(t.year_no, 1, 1, 9, 0, 0, 'Asia/Ho_Chi_Minh'),
       make_timestamptz(t.year_no, 1, 1, 8, 0, 0, 'Asia/Ho_Chi_Minh'), p.start_date
FROM ms16_dl_target t
JOIN kpi_definition k ON k.code = 'KPI_DIRECT_LOAN_DISB'
JOIN department d ON d.code = t.unit_code
JOIN evaluation_period p ON p.code = t.period_code
LEFT JOIN business_objective o ON o.code = 'OBJ-2026-TT'
ORDER BY t.tier, t.unit_code, t.period_code
ON CONFLICT DO NOTHING;

INSERT INTO actual_progress (id, target_assignment_id, progress_date, value, status)
SELECT md5('ms-dl-history-actual:' || m.unit_code || ':' || m.year_no || ':' || m.month_no)::uuid,
       md5('ms-dl-history:' || m.unit_code || ':' || m.year_no)::uuid,
       (make_date(m.year_no, m.month_no, 1) + interval '1 month - 1 day')::date, m.actual, 'VALID'
FROM ms16_dl_month m
ON CONFLICT DO NOTHING;

-- KPI Phase 2 contract §8/§9/§12: the year-end 2026 outstanding balance of each RM (Spec 02 / Spec 04 opening of 2027,
-- branch 840 tỷ = Spec 01 §1.3 2026 close) as snapshot revision 1. Written only once the business date is past
-- 31/12/2026, never a 2027 month end (those are T03 fixture values). Append-only table: NOT EXISTS, never an update.
INSERT INTO kpi_balance_snapshot (id, employee_id, kpi_definition_id, business_date, revision, balance_value,
    source_reference, created_at)
SELECT md5('ms-balance-snapshot:' || r.rm_code || ':2026-12-31:1')::uuid, e.id, k.id, DATE '2026-12-31', 1,
       r.open_bal * 1000000000::numeric, 'CORE-EOD:2026-12-31:' || r.rm_code, TIMESTAMPTZ '2027-01-01 06:00:00+07'
FROM ms16_rm r
JOIN employee e ON e.employee_code = r.rm_code
JOIN kpi_definition k ON k.code = 'KPI_LOAN_OUTSTANDING' AND k.aggregation_type = 'BALANCE'
WHERE DATE '2026-12-31' < COALESCE(NULLIF(current_setting('bpms.business_date', true), ''), '2027-01-18')::date
  AND NOT EXISTS (SELECT 1 FROM kpi_balance_snapshot s
                  WHERE s.employee_id = e.id AND s.kpi_definition_id = k.id AND s.business_date = DATE '2026-12-31'
                    AND s.revision = 1);

-- Output guard: §14.C / Spec 03 / §14.E checkpoints on what is now stored.
DO $$
DECLARE
    actual text;
BEGIN
    SELECT string_agg(k.code || '@' || p.code || '=' || (t.target_value / CASE WHEN k.unit = 'VND' THEN 1e9 ELSE 1 END)::numeric(12, 2), ',' ORDER BY k.code, p.code)
    INTO actual
    FROM target_assignment t
    JOIN kpi_definition k ON k.id = t.kpi_definition_id
    JOIN evaluation_period p ON p.id = t.evaluation_period_id
    JOIN department d ON d.id = t.department_id AND d.code = 'CN-HN'
    WHERE t.status = 'ACTIVE'
      AND ((k.code = 'KPI_LOAN_OUTSTANDING' AND p.code IN ('2027-01', '2027-02', '2027-Q1', '2027-Q2', '2027-Q3', '2027'))
        OR (k.code IN ('KPI_DIRECT_LOAN_DISB', 'KPI_TERM_DEP', 'KPI_NEW_CUST') AND p.code IN ('2027', '2027-01')));
    IF actual IS DISTINCT FROM 'KPI_DIRECT_LOAN_DISB@2027=504.00,KPI_DIRECT_LOAN_DISB@2027-01=35.28,'
        || 'KPI_LOAN_OUTSTANDING@2027=966.00,KPI_LOAN_OUTSTANDING@2027-01=846.00,KPI_LOAN_OUTSTANDING@2027-02=849.00,'
        || 'KPI_LOAN_OUTSTANDING@2027-Q1=858.90,KPI_LOAN_OUTSTANDING@2027-Q2=890.40,KPI_LOAN_OUTSTANDING@2027-Q3=921.90,'
        || 'KPI_NEW_CUST@2027=3360.00,KPI_NEW_CUST@2027-01=235.00,KPI_TERM_DEP@2027=336.00,KPI_TERM_DEP@2027-01=30.24' THEN
        RAISE EXCEPTION 'File 16 checkpoints do not match the Master Spec: %', actual;
    END IF;
END $$;

-- Output guard: every shared sales KPI keeps its Spec 02 department year, and every RM holds a year target for all
-- profile-B sales KPIs (17 with the four official ones; NFI and card fees stay at department level).
DO $$
DECLARE
    bad text;
BEGIN
    SELECT string_agg(s.kpi_code || '/' || d.code, ', ') INTO bad
    FROM ms16_share s
    CROSS JOIN (VALUES (1, 'CN-HN-TS'), (2, 'CN-HN-PGD-CB'), (3, 'CN-HN-PGD-CL'), (4, 'CN-HN-PGD-HD')) AS d(n, code)
    LEFT JOIN target_assignment t ON t.id = md5('ms-target-2027:' || d.code || ':' || s.kpi_code || ':2027')::uuid
    WHERE t.target_value IS DISTINCT FROM (ARRAY[s.ts, s.cb, s.cl, s.hd])[d.n] * s.step;
    IF bad IS NOT NULL THEN
        RAISE EXCEPTION 'File 16: department year differs from Spec 02 for %', bad;
    END IF;

    SELECT string_agg(r.rm_code || ':' || n, ', ') INTO bad
    FROM (SELECT r.rm_code, count(DISTINCT t.kpi_definition_id) AS n
          FROM ms16_rm r JOIN employee e ON e.employee_code = r.rm_code
          LEFT JOIN target_assignment t ON t.employee_id = e.id AND t.status = 'ACTIVE'
               AND t.evaluation_period_id = (SELECT id FROM evaluation_period WHERE code = '2027')
          GROUP BY r.rm_code) r
    WHERE n <> 17;
    IF bad IS NOT NULL THEN
        RAISE EXCEPTION 'File 16: RM without all 17 sales KPI year targets: %', bad;
    END IF;
END $$;
