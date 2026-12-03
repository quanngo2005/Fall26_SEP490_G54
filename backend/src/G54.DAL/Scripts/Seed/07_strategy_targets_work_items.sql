-- 2026 business objectives and campaign demos by branch.
INSERT INTO business_objective (id, code, name, description, start_date, end_date, status) VALUES
 ('5eed0000-0000-0000-0010-000000000001', 'OBJ-2026-TT', 'Tăng trưởng Chi nhánh Hà Nội 2026', 'Mở rộng nền khách hàng và huy động vốn', '2026-01-01', '2026-12-31', 'ACTIVE')
ON CONFLICT DO NOTHING;

INSERT INTO business_campaign (id, business_objective_id, code, name, description, start_date, end_date, status, owner_department_id) VALUES
 ('5eed0000-0000-0000-0012-000000000001', '5eed0000-0000-0000-0010-000000000001', 'CMP-2026-Q4-HDV', 'Chiến dịch huy động tiền gửi Q4/2026', 'Đẩy mạnh huy động và mở mới khách hàng cuối năm', '2026-10-01', '2026-12-31', 'RUNNING', '5eed0000-0000-0000-0001-000000000002'),
 ('5eed0000-0000-0000-0012-000000000002', '5eed0000-0000-0000-0010-000000000001', 'CMP-2026-Q4-HDV-CL', 'Chiến dịch huy động tiền gửi tại PGD Cổ Linh Q4/2026', 'Đẩy mạnh huy động và mở mới khách hàng cuối năm', '2026-10-01', '2026-12-31', 'RUNNING', '5eed0000-0000-0000-0001-000000000008')
ON CONFLICT DO NOTHING;

INSERT INTO campaign_work_type (id, business_campaign_id, work_type_id) VALUES
 ('5eed0000-0000-0000-0013-000000000001', '5eed0000-0000-0000-0012-000000000001', '5eed0000-0000-0000-000c-000000000005'),
 ('5eed0000-0000-0000-0013-000000000002', '5eed0000-0000-0000-0012-000000000002', '5eed0000-0000-0000-000c-000000000005')
ON CONFLICT DO NOTHING;

INSERT INTO participant (id, business_campaign_id, employee_id)
SELECT md5('seed-sales-campaign:' || c.code || ':' || e.employee_code)::uuid, c.id, e.id
FROM business_campaign c
JOIN department sales ON sales.id = c.owner_department_id
LEFT JOIN department team ON team.parent_department_id = sales.id AND team.level_type = 'TEAM'
JOIN employee e ON e.department_id = COALESCE(team.id, sales.id) AND e.status = 'ACTIVE'
JOIN job_position j ON j.id = e.job_position_id AND j.code = 'SALES'
WHERE c.code IN ('CMP-2026-Q4-HDV', 'CMP-2026-Q4-HDV-CL')
  AND e.employee_code ~ '^NV[0-9][0-9][0-9]$'
ON CONFLICT DO NOTHING;

-- ---------------------------------------------------------------------------
-- Work items (open, ready for submission / verification flows)
-- ---------------------------------------------------------------------------
WITH seed_work (id, work_type_id, business_campaign_id, assignee_employee_id, code, title, description, priority, estimated_hours, planned_start_date, planned_end_date, status) AS (VALUES
 ('5eed0000-0000-0000-0016-000000000001', '5eed0000-0000-0000-000c-000000000005', '5eed0000-0000-0000-0012-000000000001', '5eed0000-0000-0000-0007-000000000004', 'W-2026-0001', 'Mở thẻ Classic cho khách hàng tại Trụ sở', NULL, 'HIGH', 16, '2026-10-01', '2026-12-31', 'IN_PROGRESS'),
 ('5eed0000-0000-0000-0016-000000000002', '5eed0000-0000-0000-000c-000000000005', '5eed0000-0000-0000-0012-000000000001', '5eed0000-0000-0000-0007-000000000004', 'W-2026-0002', 'Mở thẻ Classic cho khách hàng hiện hữu', NULL, 'MEDIUM', 24, '2026-10-05', '2026-12-31', 'NEW'),
 ('5eed0000-0000-0000-0016-000000000003', '5eed0000-0000-0000-000c-000000000005', '5eed0000-0000-0000-0012-000000000002', '5eed0000-0000-0000-0007-000000000003', 'W-2026-0003', 'Mở thẻ Classic cho khách hàng tại PGD Cổ Linh', NULL, 'HIGH', 24, '2026-10-01', '2026-12-31', 'IN_PROGRESS'),
 ('5eed0000-0000-0000-0016-000000000004', '5eed0000-0000-0000-000c-000000000007', NULL, '5eed0000-0000-0000-0007-000000000007', 'W-2026-0004', 'Mở thẻ Platinum cho khách hàng ưu tiên', NULL, 'CRITICAL', 8, '2026-10-10', '2026-12-15', 'NEW'),
 ('5eed0000-0000-0000-0016-000000000006', '5eed0000-0000-0000-000c-000000000005', '5eed0000-0000-0000-0012-000000000002', '5eed0000-0000-0000-0007-000000000014', 'W-2026-0006', 'Mở thẻ Classic cho khách hàng mới tại PGD Cổ Linh', NULL, 'LOW', 40, '2026-10-01', '2026-12-31', 'IN_PROGRESS'),
 ('5eed0000-0000-0000-0016-000000000007', '5eed0000-0000-0000-000c-000000000006', NULL, '5eed0000-0000-0000-0007-00000000000c', 'W-2026-0007', 'Mở thẻ Gold cho khách hàng tại Trụ sở', NULL, 'HIGH', 16, '2026-11-01', '2026-12-31', 'NEW'),
 ('5eed0000-0000-0000-0016-000000000008', '5eed0000-0000-0000-000c-000000000005', '5eed0000-0000-0000-0012-000000000001', '5eed0000-0000-0000-0007-00000000000c', 'W-2026-0008', 'Mở thẻ Classic cho khách hàng mới tại Trụ sở', NULL, 'MEDIUM', 24, '2026-11-01', '2026-12-31', 'IN_PROGRESS')
)
INSERT INTO work (id, work_type_id, business_campaign_id, assignee_employee_id, created_by, code, title, description, priority, estimated_hours, planned_start_date, planned_end_date, status)
SELECT sw.id::uuid, sw.work_type_id::uuid, sw.business_campaign_id::uuid, sw.assignee_employee_id::uuid, COALESCE(e.manager_id, e.id),
       sw.code, sw.title, sw.description, sw.priority::work_priority, sw.estimated_hours,
       sw.planned_start_date::date, sw.planned_end_date::date, sw.status::work_status
FROM seed_work sw
JOIN employee e ON e.id = sw.assignee_employee_id::uuid
ON CONFLICT DO NOTHING;

