-- Business objectives hierarchy by branch (Phố Cổ CN-HN, Hoà Lạc CN-HL, and HQ shared) + KPI links.
INSERT INTO business_objective (id, parent_objective_id, branch_id, code, name, description, start_date, end_date, status) VALUES
 ('5eed0000-0000-0000-0010-000000000001', NULL, '5eed0000-0000-0000-0001-000000000001', 'OBJ-2026-TT', 'Tăng trưởng Chi nhánh Phố Cổ 2026', 'Mở rộng nền khách hàng, huy động vốn và tăng thu nhập thuần từ dịch vụ (NFI) tại Chi nhánh Phố Cổ', '2026-01-01', '2026-12-31', 'ACTIVE'),
 ('5eed0000-0000-0000-0010-000000000002', '5eed0000-0000-0000-0010-000000000001', '5eed0000-0000-0000-0001-000000000001', 'OBJ-2026-TT-HDV', 'Huy động vốn & CASA 2026', 'Tăng trưởng số dư CASA ròng, tiền gửi có kỳ hạn và dịch vụ sinh lời tự động', '2026-01-01', '2026-12-31', 'ACTIVE'),
 ('5eed0000-0000-0000-0010-000000000003', '5eed0000-0000-0000-0010-000000000001', '5eed0000-0000-0000-0001-000000000001', 'OBJ-2026-TT-THE', 'Phát triển thẻ & Ngân hàng số 2026', 'Đẩy mạnh phát hành thẻ tín dụng/ghi nợ có kích hoạt thật và kích hoạt eBanking', '2026-01-01', '2026-12-31', 'ACTIVE'),
 ('5eed0000-0000-0000-0010-000000000004', '5eed0000-0000-0000-0010-000000000001', '5eed0000-0000-0000-0001-000000000001', 'OBJ-2026-TT-CLDV', 'Chất lượng dịch vụ & Tuân thủ 2026', 'Duy trì điểm hài lòng CSAT cao, kiểm soát khiếu nại và hồ sơ đúng quy trình KYC', '2026-01-01', '2026-12-31', 'ACTIVE'),
 ('5eed0000-0000-0000-0010-000000000005', '5eed0000-0000-0000-0010-000000000002', '5eed0000-0000-0000-0001-000000000001', 'OBJ-2026-Q4-CASA', 'Tăng tốc CASA & Tài khoản mới Q4/2026', 'Mục tiêu con quý 4 tập trung mở tài khoản thanh toán phát sinh giao dịch và CASA cuối năm', '2026-10-01', '2026-12-31', 'ACTIVE'),
 ('5eed0000-0000-0000-0010-000000000006', NULL, NULL, 'OBJ-2027-PLAN', 'Kế hoạch mở rộng bán lẻ 2027 (Dự thảo)', 'Bản nháp mục tiêu cấp Hội sở năm 2027 chưa gắn KPI, chỉ tiêu hay chiến dịch (có thể sửa hoặc xóa thử)', '2027-01-01', '2027-12-31', 'DRAFT'),
 ('5eed0000-0000-0000-0010-000000000007', NULL, '5eed0000-0000-0000-0001-000000000001', 'OBJ-2025-TT', 'Tăng trưởng Chi nhánh Phố Cổ 2025', 'Mục tiêu năm 2025 đã chốt sổ và khóa chỉnh sửa', '2025-01-01', '2025-12-31', 'CLOSED'),
 ('5eed0000-0000-0000-0010-000000000008', NULL, NULL, 'OBJ-2026-PILOT-FX', 'Thí điểm sản phẩm ngoại hối đặc thù 2026', 'Chương trình thí điểm đã hủy, ẩn khỏi danh sách mặc định (chọn lọc trạng thái Đã hủy để xem)', '2026-04-01', '2026-09-30', 'CANCELLED'),
 ('5eed0000-0000-0000-0010-000000000009', NULL, '5eed0000-0000-0000-0001-000000000020', 'OBJ-2026-HL', 'Tăng trưởng Chi nhánh Hoà Lạc 2026', 'Phát triển khách hàng doanh nghiệp công nghệ và cá nhân khu vực Hoà Lạc – Sơn Tây', '2026-01-01', '2026-12-31', 'ACTIVE'),
 ('5eed0000-0000-0000-0010-00000000000a', '5eed0000-0000-0000-0010-000000000009', '5eed0000-0000-0000-0001-000000000020', 'OBJ-2026-HL-HDV', 'Huy động vốn khu CNC Hoà Lạc 2026', 'Đẩy mạnh huy động CASA và tiền gửi có kỳ hạn tại khu Công nghệ cao Hoà Lạc', '2026-01-01', '2026-12-31', 'ACTIVE')
ON CONFLICT DO NOTHING;

INSERT INTO objective_kpi (id, business_objective_id, kpi_definition_id) VALUES
 -- OBJ-2026-TT (KPI_CARD_CREDIT đang gắn với 2 chiến dịch RUNNING nên bị chặn gỡ)
 ('5eed0000-0000-0000-0011-000000000001', '5eed0000-0000-0000-0010-000000000001', '5eed0000-0000-0000-0005-000000000110'),
 ('5eed0000-0000-0000-0011-000000000002', '5eed0000-0000-0000-0010-000000000001', '5eed0000-0000-0000-0005-000000000106'),
 ('5eed0000-0000-0000-0011-000000000003', '5eed0000-0000-0000-0010-000000000001', '5eed0000-0000-0000-0005-00000000010a'),
 ('5eed0000-0000-0000-0011-000000000004', '5eed0000-0000-0000-0010-000000000001', '5eed0000-0000-0000-0005-000000000101'),
 -- OBJ-2026-TT-HDV (CASA, Tiền gửi có kỳ hạn, Sinh lời tự động)
 ('5eed0000-0000-0000-0011-000000000005', '5eed0000-0000-0000-0010-000000000002', '5eed0000-0000-0000-0005-000000000106'),
 ('5eed0000-0000-0000-0011-000000000006', '5eed0000-0000-0000-0010-000000000002', '5eed0000-0000-0000-0005-000000000108'),
 ('5eed0000-0000-0000-0011-000000000007', '5eed0000-0000-0000-0010-000000000002', '5eed0000-0000-0000-0005-000000000113'),
 -- OBJ-2026-TT-THE (Thẻ tín dụng, Thẻ ghi nợ, Tỷ lệ kích hoạt thẻ, eBanking)
 ('5eed0000-0000-0000-0011-000000000008', '5eed0000-0000-0000-0010-000000000003', '5eed0000-0000-0000-0005-000000000110'),
 ('5eed0000-0000-0000-0011-000000000009', '5eed0000-0000-0000-0010-000000000003', '5eed0000-0000-0000-0005-00000000010f'),
 ('5eed0000-0000-0000-0011-00000000000a', '5eed0000-0000-0000-0010-000000000003', '5eed0000-0000-0000-0005-000000000122'),
 ('5eed0000-0000-0000-0011-00000000000b', '5eed0000-0000-0000-0010-000000000003', '5eed0000-0000-0000-0005-000000000111'),
 -- OBJ-2026-TT-CLDV (CSAT, Tỷ lệ 1 sao, Hồ sơ đúng quy trình, Sự kiện rủi ro nghiêm trọng)
 ('5eed0000-0000-0000-0011-00000000000c', '5eed0000-0000-0000-0010-000000000004', '5eed0000-0000-0000-0005-000000000114'),
 ('5eed0000-0000-0000-0011-00000000000d', '5eed0000-0000-0000-0010-000000000004', '5eed0000-0000-0000-0005-000000000115'),
 ('5eed0000-0000-0000-0011-00000000000e', '5eed0000-0000-0000-0010-000000000004', '5eed0000-0000-0000-0005-000000000126'),
 ('5eed0000-0000-0000-0011-00000000000f', '5eed0000-0000-0000-0010-000000000004', '5eed0000-0000-0000-0005-00000000011b'),
 -- OBJ-2026-Q4-CASA (CASA, Mở tài khoản thanh toán)
 ('5eed0000-0000-0000-0011-000000000010', '5eed0000-0000-0000-0010-000000000005', '5eed0000-0000-0000-0005-000000000106'),
 ('5eed0000-0000-0000-0011-000000000011', '5eed0000-0000-0000-0010-000000000005', '5eed0000-0000-0000-0005-000000000109'),
 -- OBJ-2025-TT (CLOSED — NFI, CASA, KH mới)
 ('5eed0000-0000-0000-0011-000000000012', '5eed0000-0000-0000-0010-000000000007', '5eed0000-0000-0000-0005-000000000101'),
 ('5eed0000-0000-0000-0011-000000000013', '5eed0000-0000-0000-0010-000000000007', '5eed0000-0000-0000-0005-000000000106'),
 ('5eed0000-0000-0000-0011-000000000014', '5eed0000-0000-0000-0010-000000000007', '5eed0000-0000-0000-0005-00000000010a'),
 -- OBJ-2026-PILOT-FX (CANCELLED — Phí ngoại hối)
 ('5eed0000-0000-0000-0011-000000000015', '5eed0000-0000-0000-0010-000000000008', '5eed0000-0000-0000-0005-00000000011e'),
 -- OBJ-2026-HL (Hoà Lạc — NFI, CASA, KH mới, Thẻ tín dụng)
 ('5eed0000-0000-0000-0011-000000000016', '5eed0000-0000-0000-0010-000000000009', '5eed0000-0000-0000-0005-000000000101'),
 ('5eed0000-0000-0000-0011-000000000017', '5eed0000-0000-0000-0010-000000000009', '5eed0000-0000-0000-0005-000000000106'),
 ('5eed0000-0000-0000-0011-000000000018', '5eed0000-0000-0000-0010-000000000009', '5eed0000-0000-0000-0005-00000000010a'),
 ('5eed0000-0000-0000-0011-000000000019', '5eed0000-0000-0000-0010-000000000009', '5eed0000-0000-0000-0005-000000000110'),
 -- OBJ-2026-HL-HDV (Hoà Lạc — CASA, Tiền gửi có kỳ hạn)
 ('5eed0000-0000-0000-0011-00000000001a', '5eed0000-0000-0000-0010-00000000000a', '5eed0000-0000-0000-0005-000000000106'),
 ('5eed0000-0000-0000-0011-00000000001b', '5eed0000-0000-0000-0010-00000000000a', '5eed0000-0000-0000-0005-000000000108')
ON CONFLICT DO NOTHING;

INSERT INTO business_campaign (id, business_objective_id, code, name, description, start_date, end_date, status, owner_department_id) VALUES
 ('5eed0000-0000-0000-0012-000000000001', '5eed0000-0000-0000-0010-000000000001', 'CMP-2026-Q4-HDV', 'Chiến dịch huy động tiền gửi Q4/2026', 'Đẩy mạnh huy động và mở mới khách hàng cuối năm', '2026-10-01', '2026-12-31', 'RUNNING', '5eed0000-0000-0000-0001-000000000002'),
 ('5eed0000-0000-0000-0012-000000000002', '5eed0000-0000-0000-0010-000000000001', 'CMP-2026-Q4-HDV-CL', 'Chiến dịch huy động tiền gửi tại PGD Cổ Linh Q4/2026', 'Đẩy mạnh huy động và mở mới khách hàng cuối năm', '2026-10-01', '2026-12-31', 'RUNNING', '5eed0000-0000-0000-0001-000000000008'),
 ('5eed0000-0000-0000-0012-000000000003', '5eed0000-0000-0000-0010-000000000009', 'CMP-2026-Q4-HL', 'Chiến dịch phát triển khách hàng CNC Hoà Lạc Q4/2026', 'Mở mới tài khoản và thẻ tín dụng tại khu Công nghệ cao Hoà Lạc', '2026-10-01', '2026-12-31', 'RUNNING', '5eed0000-0000-0000-0001-000000000021')
ON CONFLICT DO NOTHING;

INSERT INTO campaign_work_type (id, business_campaign_id, work_type_id) VALUES
 ('5eed0000-0000-0000-0013-000000000001', '5eed0000-0000-0000-0012-000000000001', '5eed0000-0000-0000-000c-000000000005'),
 ('5eed0000-0000-0000-0013-000000000002', '5eed0000-0000-0000-0012-000000000002', '5eed0000-0000-0000-000c-000000000005'),
 ('5eed0000-0000-0000-0013-000000000003', '5eed0000-0000-0000-0012-000000000003', '5eed0000-0000-0000-000c-000000000005')
ON CONFLICT DO NOTHING;

INSERT INTO participant (id, business_campaign_id, employee_id)
SELECT md5('seed-sales-campaign:' || c.code || ':' || e.employee_code)::uuid, c.id, e.id
FROM business_campaign c
JOIN department sales ON sales.id = c.owner_department_id
LEFT JOIN department team ON team.parent_department_id = sales.id AND team.level_type = 'TEAM'
JOIN employee e ON e.department_id = COALESCE(team.id, sales.id) AND e.status = 'ACTIVE'
JOIN job_position j ON j.id = e.job_position_id AND j.code = 'SALES'
WHERE c.code IN ('CMP-2026-Q4-HDV', 'CMP-2026-Q4-HDV-CL', 'CMP-2026-Q4-HL')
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

