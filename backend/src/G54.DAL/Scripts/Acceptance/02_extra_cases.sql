-- ===== Account-creation demo (formerly 01_account_creation_demo.sql) =====
-- Manual account-creation demo (acceptance only). Reseeding must not modify an account created by an admin.
INSERT INTO employee (id, employee_code, full_name, email, department_id, job_position_id, manager_id)
VALUES ('5eed0000-0000-0000-0007-0000000000f1', 'DEMO-F1-NO-ACCOUNT', 'Demo F1 Account',
        'demo.f1.account@progest.local', '5eed0000-0000-0000-0001-000000000004',
        '5eed0000-0000-0000-0006-000000000001', '5eed0000-0000-0000-0007-000000000004')
ON CONFLICT DO NOTHING;

UPDATE employee SET status = 'ACTIVE', updated_at = now()
WHERE employee_code = 'DEMO-F1-NO-ACCOUNT' AND status <> 'ACTIVE';

-- ===== Risk event states (formerly 02_risk_event_states.sql) =====
-- Acceptance fixture S04 (5E): one risk event in each state that the demo data never has (OPEN, DISMISSED, RESOLVED),
-- on the acceptance RM NV046-SO, recorded by the inspector NV014. Seeded only with SeedData__AcceptanceFixtures=true;
-- 00_remove_acceptance_fixtures.sql removes them in both modes, so a demo database never holds them.
-- They fall in the month of the seed business date (bpms.business_date), an OPEN period, so the locked 2026 periods
-- are never touched. RESOLVED counts in the score like CONFIRMED (RiskEventRules.Counted); OPEN and DISMISSED do not.

WITH cfg AS (
    SELECT COALESCE(NULLIF(current_setting('bpms.business_date', true), ''), '2027-01-18')::date AS business_date
), fixture(state, severity, penalty, day_offset, description) AS (
    VALUES
        ('OPEN',      'HIGH',   NULL::numeric, 6, 'Hồ sơ mở tài khoản thiếu chữ ký khách hàng, đang chờ xác minh.'),
        ('DISMISSED', 'MEDIUM', NULL::numeric, 8, 'Báo cáo sai lệch giao dịch, đã kiểm tra và không có vi phạm.'),
        ('RESOLVED',  'LOW',    2::numeric,   10, 'Thiếu bước đối chiếu chứng từ, đã xác nhận và khắc phục.')
)
INSERT INTO risk_event (id, employee_id, recorded_by, code, event_type, severity, description, occurred_at, recorded_at,
    status, penalty_points, resolved_at, confirmed_at, confirmed_by, confirmed_penalty, penalty_source, updated_at)
SELECT md5('accept-risk:' || f.state)::uuid, e.id, qa.id, 'ACC-RISK-' || f.state, 'PROCEDURE_REVIEW',
       f.severity::risk_event_severity, f.description, d.occurred_at, d.occurred_at + interval '2 hours',
       f.state::risk_event_status, f.penalty,
       CASE WHEN f.state = 'RESOLVED' THEN d.occurred_at + interval '2 days' END,
       CASE WHEN f.state = 'RESOLVED' THEN d.occurred_at + interval '1 day' END,
       CASE WHEN f.state = 'RESOLVED' THEN qa.id END,
       f.penalty,
       CASE WHEN f.state = 'RESOLVED' THEN 'EVENT' END,
       d.occurred_at + interval '2 days'
FROM fixture f
CROSS JOIN cfg
CROSS JOIN LATERAL (
    SELECT (GREATEST(date_trunc('month', cfg.business_date)::date, cfg.business_date - f.day_offset) + time '10:00')
               AT TIME ZONE 'Asia/Ho_Chi_Minh' AS occurred_at
) d
JOIN employee e ON e.employee_code = 'NV046-SO'
JOIN employee qa ON qa.employee_code = 'NV014'
ON CONFLICT (id) DO NOTHING;
