-- Acceptance data for the Sales dashboard (SCR-PRF-01, docs/api/MY_DASHBOARD_SALES_CONTRACT.md), cases SO01-SO07.
-- Two extra SALES employees in the same team as NV012: NV046-SO (so1@bpms.com) and NV047-SO (so2@bpms.com).
-- Dates are relative to CURRENT_DATE (the acceptance plan forbids fixed dates); re-running refreshes them.
-- "Today" is the UTC date, as MyDashboardService computes it; the seeder session runs in Asia/Ho_Chi_Minh.
-- Rows that depend on the current month are skipped when no MONTH period contains CURRENT_DATE.

INSERT INTO employee (id, employee_code, full_name, email, phone, department_id, job_position_id, manager_id)
SELECT e.id::uuid, e.code, e.full_name, e.email, e.phone, '5eed0000-0000-0000-0001-000000000004',
       p.id, '5eed0000-0000-0000-0007-000000000004'
FROM (VALUES
 ('5eed0000-0000-0000-0007-00000000002e', 'NV046-SO', 'Acceptance SO1', 'so1@bpms.com', '0901000046'),
 ('5eed0000-0000-0000-0007-00000000002f', 'NV047-SO', 'Acceptance SO2', 'so2@bpms.com', '0901000047')
) AS e(id, code, full_name, email, phone)
JOIN job_position p ON p.code = 'SALES'
ON CONFLICT DO NOTHING;

CREATE TEMP TABLE accept_month ON COMMIT DROP AS
SELECT id, start_date, end_date, start_date::timestamptz AS opened_at
FROM evaluation_period
WHERE period_type = 'MONTH' AND start_date <= (now() AT TIME ZONE 'UTC')::date AND end_date >= (now() AT TIME ZONE 'UTC')::date
LIMIT 1;

-- SO07: the five previous months; the third one (offset 2) stays without a target so the trend shows a gap.
CREATE TEMP TABLE accept_history ON COMMIT DROP AS
SELECT p.id, p.start_date, p.end_date, row_number() OVER (ORDER BY p.end_date DESC) AS n
FROM evaluation_period p, accept_month m
WHERE p.period_type = 'MONTH' AND p.end_date < m.start_date
ORDER BY p.end_date DESC
LIMIT 5;

-- Targets: SO1 deposit 100M, credit card 10, CSAT 4.5; SO2 deposit 100M; SO1 deposit 100M in 4 of the 5 past months.
INSERT INTO target_assignment (id, kpi_definition_id, employee_id, evaluation_period_id, target_value,
    status, assigned_at, approved_at, created_at, effective_from)
SELECT md5('accept-target:' || t.key || ':' || t.period_id)::uuid, t.kpi::uuid, t.employee::uuid, t.period_id,
       t.target_value, 'ACTIVE', t.opened_at, t.opened_at, t.opened_at, t.start_date
FROM (
    SELECT 'so1-dep' AS key, '5eed0000-0000-0000-0005-000000000108' AS kpi, '5eed0000-0000-0000-0007-00000000002e' AS employee,
           m.id AS period_id, 100000000::numeric AS target_value, m.opened_at, m.start_date FROM accept_month m
    UNION ALL SELECT 'so1-card', '5eed0000-0000-0000-0005-000000000110', '5eed0000-0000-0000-0007-00000000002e',
           m.id, 10, m.opened_at, m.start_date FROM accept_month m
    UNION ALL SELECT 'so1-csat', '5eed0000-0000-0000-0005-000000000114', '5eed0000-0000-0000-0007-00000000002e',
           m.id, 4.5, m.opened_at, m.start_date FROM accept_month m
    UNION ALL SELECT 'so2-dep', '5eed0000-0000-0000-0005-000000000108', '5eed0000-0000-0000-0007-00000000002f',
           m.id, 100000000, m.opened_at, m.start_date FROM accept_month m
    UNION ALL SELECT 'so1-dep-history', '5eed0000-0000-0000-0005-000000000108', '5eed0000-0000-0000-0007-00000000002e',
           h.id, 100000000, h.start_date::timestamptz, h.start_date FROM accept_history h WHERE h.n <> 3
) AS t
ON CONFLICT DO NOTHING;

-- Actuals: SO1 deposit 70M and 1 card yesterday; CSAT 4, 5, 5 (AVG rows carry no denominator); SO2 deposit 30M;
-- SO1 history 80M at each past month end.
-- Park the three CSAT rows on distinct unused dates inside the current month first so shifting consecutive
-- dates across days never collides on uq_actual_progress_target_date, satisfies validate_actual_progress(),
-- and preserves any foreign keys.
WITH csat_rows AS (
    SELECT ap.id, ap.target_assignment_id,
           row_number() OVER (ORDER BY ap.id) AS rn
    FROM actual_progress ap
    JOIN accept_month m ON true
    WHERE ap.id IN (
        md5('accept-actual:so1-csat-1')::uuid,
        md5('accept-actual:so1-csat-2')::uuid,
        md5('accept-actual:so1-csat-3')::uuid
    )
      AND ap.target_assignment_id = md5('accept-target:so1-csat:' || m.id)::uuid
),
free_dates AS (
    SELECT d::date AS free_date,
           row_number() OVER (ORDER BY d) AS rn
    FROM accept_month m
    CROSS JOIN LATERAL generate_series(m.start_date, m.end_date, interval '1 day') AS d
    WHERE NOT EXISTS (
        SELECT 1
        FROM actual_progress ap
        WHERE ap.target_assignment_id = md5('accept-target:so1-csat:' || m.id)::uuid
          AND ap.progress_date = d::date
    )
)
UPDATE actual_progress AS ap
SET progress_date = fd.free_date
FROM csat_rows cr
JOIN free_dates fd ON fd.rn = cr.rn
WHERE ap.id = cr.id;

INSERT INTO actual_progress (id, target_assignment_id, progress_date, value, status)
SELECT md5('accept-actual:' || a.key)::uuid, md5('accept-target:' || a.target_key || ':' || a.period_id)::uuid,
       a.progress_date, a.value, 'VALID'
FROM (
    SELECT 'so1-dep' AS key, 'so1-dep' AS target_key, m.id AS period_id,
           GREATEST(m.start_date, (now() AT TIME ZONE 'UTC')::date - 1) AS progress_date, 70000000::numeric AS value FROM accept_month m
    UNION ALL SELECT 'so1-card', 'so1-card', m.id, GREATEST(m.start_date, (now() AT TIME ZONE 'UTC')::date - 1), 1 FROM accept_month m
    UNION ALL SELECT 'so1-csat-1', 'so1-csat', m.id, GREATEST(m.start_date, (now() AT TIME ZONE 'UTC')::date - 5), 4 FROM accept_month m
    UNION ALL SELECT 'so1-csat-2', 'so1-csat', m.id, GREATEST(m.start_date + 1, (now() AT TIME ZONE 'UTC')::date - 4), 5 FROM accept_month m
    UNION ALL SELECT 'so1-csat-3', 'so1-csat', m.id, GREATEST(m.start_date + 2, (now() AT TIME ZONE 'UTC')::date - 3), 5 FROM accept_month m
    UNION ALL SELECT 'so2-dep', 'so2-dep', m.id, GREATEST(m.start_date, (now() AT TIME ZONE 'UTC')::date - 1), 30000000 FROM accept_month m
    UNION ALL SELECT 'so1-dep-history-' || h.n, 'so1-dep-history', h.id, h.end_date, 80000000
    FROM accept_history h WHERE h.n <> 3
) AS a, accept_month m
WHERE a.progress_date >= m.start_date OR a.key LIKE 'so1-dep-history-%'
ON CONFLICT (id) DO UPDATE SET target_assignment_id = EXCLUDED.target_assignment_id,
    progress_date = EXCLUDED.progress_date, value = EXCLUDED.value;

-- SO01 works: SO1 1 overdue, 2 due today, 1 done today; SO2 1 due today. SO02/SO03 works carry the results.
INSERT INTO work (id, work_type_id, assignee_employee_id, created_by, code, title, priority,
    planned_start_date, planned_end_date, status, target_value, customer_cif)
SELECT md5('accept-work:' || w.code)::uuid, w.work_type_id::uuid, w.employee::uuid,
       '5eed0000-0000-0000-0007-000000000004', w.code, w.title, 'MEDIUM',
       (now() AT TIME ZONE 'UTC')::date + w.end_offset, (now() AT TIME ZONE 'UTC')::date + w.end_offset, w.status::work_status, w.target_value, w.cif
FROM (VALUES
 ('W-ACCEPT-SO-01', '5eed0000-0000-0000-000c-000000000009', '5eed0000-0000-0000-0007-00000000002e', 'Mở tiền gửi có kỳ hạn (quá hạn)', -2, 'IN_PROGRESS', NULL, '7001001'),
 ('W-ACCEPT-SO-02', '5eed0000-0000-0000-000c-000000000009', '5eed0000-0000-0000-0007-00000000002e', 'Mở tiền gửi có kỳ hạn (hôm nay 1)', 0, 'NEW', NULL, '7001002'),
 ('W-ACCEPT-SO-03', '5eed0000-0000-0000-000c-000000000009', '5eed0000-0000-0000-0007-00000000002e', 'Mở tiền gửi có kỳ hạn (hôm nay 2)', 0, 'IN_PROGRESS', NULL, '7001003'),
 ('W-ACCEPT-SO-04', '5eed0000-0000-0000-000c-000000000009', '5eed0000-0000-0000-0007-00000000002e', 'Mở tiền gửi có kỳ hạn (đã xong)', 0, 'DONE', NULL, '7001004'),
 ('W-ACCEPT-SO-05', '5eed0000-0000-0000-000c-000000000009', '5eed0000-0000-0000-0007-00000000002f', 'Mở tiền gửi có kỳ hạn (SO2 hôm nay)', 0, 'NEW', NULL, '7002001'),
 ('W-ACCEPT-SO-06', '5eed0000-0000-0000-000c-000000000009', '5eed0000-0000-0000-0007-00000000002e', 'Tiền gửi chờ đối soát', 5, 'SUBMITTED', 20000000, '7001006'),
 ('W-ACCEPT-SO-07', '5eed0000-0000-0000-000c-000000000009', '5eed0000-0000-0000-0007-00000000002e', 'Tiền gửi bị trả lại', 5, 'REJECTED', 5000000, '7001007'),
 ('W-ACCEPT-SO-08', '5eed0000-0000-0000-000c-000000000005', '5eed0000-0000-0000-0007-00000000002e', 'Thẻ tín dụng không khớp', 5, 'SUBMITTED', 1, '7001008')
) AS w(code, work_type_id, employee, title, end_offset, status, target_value, cif)
WHERE EXISTS (SELECT 1 FROM accept_month)
ON CONFLICT (id) DO UPDATE SET planned_start_date = EXCLUDED.planned_start_date,
    planned_end_date = EXCLUDED.planned_end_date, status = EXCLUDED.status;

-- SO02/SO03 results: 06 waits for reconciliation, 07 was rejected (rework), 08 does not match the imported file.
INSERT INTO result_submission (id, work_id, submitter_employee_id, submitted_at, status, comment, updated_at)
SELECT md5('accept-submission:' || s.code)::uuid, md5('accept-work:' || s.code)::uuid,
       '5eed0000-0000-0000-0007-00000000002e', s.submitted_at, s.status::submission_status, 'Kết quả nghiệm thu.', s.submitted_at
FROM (SELECT code, status, GREATEST(m.start_date, (now() AT TIME ZONE 'UTC')::date - 1)::timestamptz + interval '9 hours' AS submitted_at
      FROM (VALUES ('W-ACCEPT-SO-06', 'SUBMITTED'), ('W-ACCEPT-SO-07', 'REJECTED'), ('W-ACCEPT-SO-08', 'SUBMITTED'))
           AS v(code, status), accept_month m) AS s
ON CONFLICT (id) DO UPDATE SET submitted_at = EXCLUDED.submitted_at, updated_at = EXCLUDED.updated_at;

INSERT INTO verification (id, result_submission_id, verifier_employee_id, round_no, decision, verified_at, comment, updated_at)
SELECT md5('accept-verification:W-ACCEPT-SO-07')::uuid, s.id, '5eed0000-0000-0000-0007-000000000004', 1, 'REJECTED',
       s.submitted_at + interval '1 hour', 'Bằng chứng không đọc được.', s.submitted_at + interval '1 hour'
FROM result_submission s WHERE s.id = md5('accept-submission:W-ACCEPT-SO-07')::uuid
ON CONFLICT (id) DO UPDATE SET verified_at = EXCLUDED.verified_at, updated_at = EXCLUDED.updated_at;

INSERT INTO work_transaction (id, work_id, transaction_code, status, reason, created_at, updated_at)
SELECT md5('accept-transaction:W-ACCEPT-SO-08')::uuid, w.id, 'ACC-TX-8001', 'NOT_MATCHED', 'Sai giá trị', now(), now()
FROM work w WHERE w.id = md5('accept-work:W-ACCEPT-SO-08')::uuid
ON CONFLICT DO NOTHING;

-- From January 2027 the evaluation below is an official 2027 result, and the PostSeed approval of Profile B (v2) refuses a
-- range that has one. So the fixture leaves both versions as that approval does (PostSeedRunner.ApproveProfileBAsync).
UPDATE evaluation_profile a SET status = 'INACTIVE', updated_at = now()
FROM evaluation_profile b, accept_month m
WHERE a.id = '5eed0000-0000-0000-0002-000000000001' AND a.status = 'ACTIVE'
  AND b.id = '5eed0000-0000-0000-0002-000000000006' AND b.status = 'DRAFT' AND m.start_date >= b.effective_from;
UPDATE evaluation_profile b SET status = 'ACTIVE', approved_at = TIMESTAMPTZ '2026-12-20 09:00:00+07', updated_at = now()
FROM accept_month m
WHERE b.id = '5eed0000-0000-0000-0002-000000000006' AND b.status = 'DRAFT' AND m.start_date >= b.effective_from;

-- SO02: one open work appeal under the current performance evaluation.
INSERT INTO performance_evaluation (id, employee_id, evaluation_period_id, evaluation_profile_id, total_score,
    status, pre_dispute_status, calculated_at, numbers_published_at, disputed_at, department_id, updated_at)
SELECT md5('accept-evaluation:' || s.submitter_employee_id || ':' || m.id)::uuid, s.submitter_employee_id, m.id,
       p.id, 70, 'DISPUTED', 'CALCULATED', s.submitted_at, s.submitted_at, s.submitted_at + interval '2 hours',
       e.department_id, s.submitted_at + interval '2 hours'
FROM result_submission s
JOIN employee e ON e.id = s.submitter_employee_id
CROSS JOIN accept_month m
JOIN evaluation_profile p ON p.job_position_id = e.job_position_id AND p.code = 'EP-SALES'
    AND p.effective_from <= m.start_date AND (p.effective_to IS NULL OR p.effective_to >= m.end_date)
WHERE s.id = md5('accept-submission:W-ACCEPT-SO-07')::uuid
ON CONFLICT (employee_id, evaluation_period_id) DO NOTHING;

INSERT INTO appeal (id, employee_id, performance_evaluation_id, appeal_type, work_id, status, reason, filed_at, updated_at)
SELECT md5('accept-appeal:W-ACCEPT-SO-07')::uuid, s.submitter_employee_id, pe.id, 'WORK', s.work_id, 'OPEN',
       'Đề nghị kiểm tra lại bằng chứng đã nộp.', s.submitted_at + interval '2 hours', s.submitted_at + interval '2 hours'
FROM result_submission s
JOIN performance_evaluation pe ON pe.employee_id = s.submitter_employee_id
JOIN accept_month m ON m.id = pe.evaluation_period_id
WHERE s.id = md5('accept-submission:W-ACCEPT-SO-07')::uuid
ON CONFLICT (id) DO UPDATE SET performance_evaluation_id = EXCLUDED.performance_evaluation_id,
    filed_at = EXCLUDED.filed_at, updated_at = EXCLUDED.updated_at;

-- SO02: next year's targets are not yet confirmed.
INSERT INTO employee_target_ack (id, employee_id, year, status)
SELECT md5('accept-ack:NV046-SO:' || (extract(year FROM (now() AT TIME ZONE 'UTC')::date)::int + 1))::uuid,
       '5eed0000-0000-0000-0007-00000000002e', extract(year FROM (now() AT TIME ZONE 'UTC')::date)::int + 1, 'PENDING'
ON CONFLICT DO NOTHING;

-- SO06/C04: service ratings 4, 5, 5 in the month (latest CURRENT_DATE - 3, so the source is partial) and one
-- rating in the previous month that must not be counted.
-- Declared by this fixture for the unit of the sales officers: Core Banking is complete through yesterday, the ratings
-- only through the latest one.
INSERT INTO import_batch (id, file_type, file_name, total_rows, imported_rows, duplicate_rows, error_rows, imported_by, imported_at,
                          data_complete_through, covered_department_id)
SELECT md5(b.key)::uuid, b.file_type, b.file_name, b.total, b.total, 0, 0, '5eed0000-0000-0000-0007-000000000004', now(),
       b.complete_through, e.department_id
FROM accept_month m
CROSS JOIN LATERAL (VALUES
    ('accept-rating-batch', 'SERVICE_RATING', 'acceptance-service-ratings.xlsx', 4,
     GREATEST(m.start_date, (now() AT TIME ZONE 'UTC')::date - 3)),
    ('accept-transaction-batch', 'TRANSACTION', 'acceptance-transactions.xlsx', 0, (now() AT TIME ZONE 'UTC')::date - 1)
) AS b(key, file_type, file_name, total, complete_through)
JOIN employee e ON e.id = '5eed0000-0000-0000-0007-00000000002e'
ON CONFLICT (id) DO UPDATE SET data_complete_through = EXCLUDED.data_complete_through,
    covered_department_id = EXCLUDED.covered_department_id;

INSERT INTO service_rating (id, import_batch_id, employee_id, transaction_code, rating_date, score, customer_comment, created_at)
SELECT md5('accept-rating:' || r.code)::uuid, md5('accept-rating-batch')::uuid, '5eed0000-0000-0000-0007-00000000002e',
       r.code, r.rating_date, r.score, r.comment, now()
FROM (SELECT 'ACC-RT-1' AS code, GREATEST(m.start_date, (now() AT TIME ZONE 'UTC')::date - 5) AS rating_date, 4::smallint AS score,
             'Được giải thích rõ, nhưng chờ hơi lâu.' AS comment FROM accept_month m
      UNION ALL SELECT 'ACC-RT-2', GREATEST(m.start_date, (now() AT TIME ZONE 'UTC')::date - 4), 5, NULL FROM accept_month m
      UNION ALL SELECT 'ACC-RT-3', GREATEST(m.start_date, (now() AT TIME ZONE 'UTC')::date - 3), 5, NULL FROM accept_month m
      UNION ALL SELECT 'ACC-RT-4', m.start_date - 3, 1, 'Ngoài kỳ, không được tính.' FROM accept_month m) AS r
WHERE EXISTS (SELECT 1 FROM accept_month)
ON CONFLICT (id) DO UPDATE SET rating_date = EXCLUDED.rating_date;


-- Lê Minh Châu (NV004, chau.le@progest.local): service ratings for 2026-12 that match her quality KPIs
-- (09 seeds CSAT 3,63 and a 1-star rate of 2,7%): 37 ratings, one 1-star (2,7%), average 3,62.
INSERT INTO import_batch (id, file_type, file_name, total_rows, imported_rows, duplicate_rows, error_rows, imported_by, imported_at)
VALUES (md5('chau-rating-batch')::uuid, 'SERVICE_RATING', 'service-ratings-2026-12-nv004.xlsx', 37, 37, 0, 0,
        '5eed0000-0000-0000-0007-000000000004', '2026-12-15 08:00:00+07')
ON CONFLICT DO NOTHING;

INSERT INTO service_rating (id, import_batch_id, employee_id, transaction_code, rating_date, score, customer_comment, created_at)
SELECT md5('chau-rating:' || n)::uuid, md5('chau-rating-batch')::uuid, '5eed0000-0000-0000-0007-000000000004',
       'NV004-RT-' || lpad(n::text, 2, '0'), DATE '2026-12-01' + (n % 14), s.score,
       CASE n WHEN 1 THEN 'Chờ quá lâu, nhân viên không giải thích phí.'
              WHEN 3 THEN 'Thủ tục mở thẻ còn rườm rà.'
              WHEN 20 THEN 'Tư vấn nhiệt tình, dễ hiểu.' END,
       '2026-12-15 08:00:00+07'
FROM generate_series(1, 37) AS n
CROSS JOIN LATERAL (SELECT (CASE WHEN n = 1 THEN 1 WHEN n <= 4 THEN 2 WHEN n <= 16 THEN 3
                                 WHEN n <= 30 THEN 4 ELSE 5 END)::smallint AS score) s
ON CONFLICT DO NOTHING;
