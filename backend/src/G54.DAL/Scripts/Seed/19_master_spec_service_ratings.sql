-- Master Spec seed, File 19 (BPMS-SEED-DATA-MASTER-SPEC v1.3, Spec 08 §8.2, D10/D12/D14/D16): customer service ratings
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

CREATE TEMP TABLE ms19_level (level text PRIMARY KEY, p5 int, p4 int, p3 int, p2 int) ON COMMIT DROP;
-- cumulative per-mille thresholds for 5/4/3/2 stars; the rest is 1 star
INSERT INTO ms19_level VALUES
 ('EXCELLENT', 860, 970, 990, 995), ('GOOD', 780, 950, 980, 990), ('ON_PAR', 720, 920, 970, 980),
 ('IMPROVE', 600, 850, 930, 960), ('POOR', 450, 730, 880, 930);

CREATE TEMP TABLE ms19_rm ON COMMIT DROP AS
SELECT r.*, CASE
    WHEN r.rm_code IN ('NV007', 'NV003', 'NV020') THEN 'EXCELLENT'
    WHEN r.rm_code IN ('NV004', 'NV005', 'NV009', 'NV019', 'NV021', 'NV032', 'NV017') THEN 'GOOD'
    WHEN r.rm_code IN ('NV016', 'NV026', 'NV028', 'NV029', 'NV035', 'NV046-SO') THEN 'IMPROVE'
    WHEN r.rm_code = 'NV030' THEN 'POOR'
    ELSE 'ON_PAR' END AS quality
FROM ms17_rm r;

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
WITH sized AS (
    SELECT m.*, r.rm_code, r.employee_id, r.quality,
           GREATEST(m.start_date, COALESCE(r.hire_date, m.start_date)) AS first_day,
           abs(hashtext('n19' || r.rm_code || m.period_code || m.random_seed)) % 100 AS roll
    FROM ms19_month m CROSS JOIN ms19_rm r
), counted AS (
    -- Full-month count, scaled only by the hire-date share of the month (N-01); never by how much of it has elapsed.
    SELECT s.*, round(CASE WHEN s.roll < 3 THEN 0 WHEN s.roll < 10 THEN 1 + s.roll % 5 ELSE 12 + s.roll % 22 END
                      * (s.end_date - s.first_day + 1) / (s.end_date - s.start_date + 1)::numeric)::int AS n
    FROM sized s WHERE s.end_date >= s.first_day
), dated AS (
    SELECT c.period_code, c.imported_at, c.rm_code, c.employee_id, c.business_date, k,
           'RT-' || replace(c.rm_code, '-', '') || '-' || replace(c.period_code, '-', '') || '-' || lpad(k::text, 3, '0') AS code,
           c.first_day + abs(hashtext('d19' || c.rm_code || c.period_code || k || c.random_seed)) % (c.end_date - c.first_day + 1) AS rating_date,
           (SELECT CASE WHEN x < l.p5 THEN 5 WHEN x < l.p4 THEN 4 WHEN x < l.p3 THEN 3 WHEN x < l.p2 THEN 2 ELSE 1 END
            FROM ms19_level l, LATERAL (SELECT abs(hashtext('s19' || c.rm_code || c.period_code || k || c.random_seed)) % 1000 AS x) h
            WHERE l.level = c.quality)::smallint AS score
    FROM counted c CROSS JOIN generate_series(1, c.n) AS k
)
-- Cut at the business date last: code, rating_date and score above never depend on it, only which rows survive here.
SELECT period_code, imported_at, rm_code, employee_id, code, rating_date, score
FROM dated
WHERE rating_date < business_date;

-- Kept in step with a later business date: the running month's totals/imported_at grow as more days elapse, and a
-- month that finishes between reseeds switches from the running rule to the finished one (N-01).
INSERT INTO import_batch (id, file_type, file_name, total_rows, imported_rows, duplicate_rows, error_rows, imported_by, imported_at)
SELECT md5('ms-rating-batch:' || r.period_code)::uuid, 'SERVICE_RATING',
       'danh-gia-dich-vu-cn-hn-' || r.period_code || '.xlsx', count(*), count(*), 0, 0, i.id, min(r.imported_at)
FROM ms19_rating r JOIN employee i ON i.employee_code = 'NV001'
GROUP BY r.period_code, i.id
ON CONFLICT (id) DO UPDATE SET total_rows = EXCLUDED.total_rows, imported_rows = EXCLUDED.imported_rows,
    imported_at = EXCLUDED.imported_at;

INSERT INTO service_rating (id, import_batch_id, employee_id, transaction_code, rating_date, score, customer_comment, created_at)
SELECT md5('ms-rating:' || r.code)::uuid, md5('ms-rating-batch:' || r.period_code)::uuid, r.employee_id, r.code,
       r.rating_date, r.score,
       CASE r.score WHEN 1 THEN 'Chờ lâu, chưa được hướng dẫn đầy đủ.' WHEN 2 THEN 'Thủ tục còn phức tạp.' END,
       r.imported_at
FROM ms19_rating r
ON CONFLICT DO NOTHING;
