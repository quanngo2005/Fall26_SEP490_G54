-- ===== Objectives, campaigns and work items (formerly 07_strategy_targets_work_items.sql) =====
-- Business objectives hierarchy by branch (Hà Nội CN-HN, Hoà Lạc CN-HL, and HQ shared) + KPI links.
INSERT INTO business_objective (id, parent_objective_id, branch_id, code, name, description, start_date, end_date, status) VALUES
 ('5eed0000-0000-0000-0010-000000000001', NULL, '5eed0000-0000-0000-0001-000000000001', 'OBJ-2026-TT', 'Tăng trưởng Chi nhánh Hà Nội 2026', 'Mở rộng nền khách hàng, huy động vốn và tăng thu nhập thuần từ dịch vụ (NFI) tại Chi nhánh Hà Nội', '2026-01-01', '2026-12-31', 'ACTIVE'),
 ('5eed0000-0000-0000-0010-000000000002', '5eed0000-0000-0000-0010-000000000001', '5eed0000-0000-0000-0001-000000000001', 'OBJ-2026-TT-HDV', 'Huy động vốn & CASA 2026', 'Tăng trưởng số dư CASA ròng, tiền gửi có kỳ hạn và dịch vụ sinh lời tự động', '2026-01-01', '2026-12-31', 'ACTIVE'),
 ('5eed0000-0000-0000-0010-000000000003', '5eed0000-0000-0000-0010-000000000001', '5eed0000-0000-0000-0001-000000000001', 'OBJ-2026-TT-THE', 'Phát triển thẻ & Ngân hàng số 2026', 'Đẩy mạnh phát hành thẻ tín dụng/ghi nợ có kích hoạt thật và kích hoạt eBanking', '2026-01-01', '2026-12-31', 'ACTIVE'),
 ('5eed0000-0000-0000-0010-000000000004', '5eed0000-0000-0000-0010-000000000001', '5eed0000-0000-0000-0001-000000000001', 'OBJ-2026-TT-CLDV', 'Chất lượng dịch vụ & Tuân thủ 2026', 'Duy trì điểm hài lòng CSAT cao, kiểm soát khiếu nại và hồ sơ đúng quy trình KYC', '2026-01-01', '2026-12-31', 'ACTIVE'),
 ('5eed0000-0000-0000-0010-000000000005', '5eed0000-0000-0000-0010-000000000002', '5eed0000-0000-0000-0001-000000000001', 'OBJ-2026-Q4-CASA', 'Tăng tốc CASA & Tài khoản mới Q4/2026', 'Mục tiêu con quý 4 tập trung mở tài khoản thanh toán phát sinh giao dịch và CASA cuối năm', '2026-10-01', '2026-12-31', 'ACTIVE'),
 ('5eed0000-0000-0000-0010-000000000006', NULL, NULL, 'OBJ-2027-PLAN', 'Kế hoạch mở rộng bán lẻ 2027 (Dự thảo)', 'Bản nháp mục tiêu cấp Hội sở năm 2027 chưa gắn KPI, chỉ tiêu hay chiến dịch (có thể sửa hoặc xóa thử)', '2027-01-01', '2027-12-31', 'DRAFT'),
 ('5eed0000-0000-0000-0010-000000000007', NULL, '5eed0000-0000-0000-0001-000000000001', 'OBJ-2025-TT', 'Tăng trưởng Chi nhánh Hà Nội 2025', 'Mục tiêu năm 2025 đã chốt sổ và khóa chỉnh sửa', '2025-01-01', '2025-12-31', 'CLOSED'),
 ('5eed0000-0000-0000-0010-000000000008', NULL, NULL, 'OBJ-2026-PILOT-FX', 'Thí điểm sản phẩm ngoại hối đặc thù 2026', 'Chương trình thí điểm đã hủy, ẩn khỏi danh sách mặc định (chọn lọc trạng thái Đã hủy để xem)', '2026-04-01', '2026-09-30', 'CANCELLED'),
 ('5eed0000-0000-0000-0010-000000000009', NULL, '5eed0000-0000-0000-0001-000000000020', 'OBJ-2026-HL', 'Tăng trưởng Chi nhánh Hoà Lạc 2026', 'Phát triển khách hàng doanh nghiệp công nghệ và cá nhân khu vực Hoà Lạc – Sơn Tây', '2026-01-01', '2026-12-31', 'ACTIVE'),
 ('5eed0000-0000-0000-0010-00000000000a', '5eed0000-0000-0000-0010-000000000009', '5eed0000-0000-0000-0001-000000000020', 'OBJ-2026-HL-HDV', 'Huy động vốn khu CNC Hoà Lạc 2026', 'Đẩy mạnh huy động CASA và tiền gửi có kỳ hạn tại khu Công nghệ cao Hoà Lạc', '2026-01-01', '2026-12-31', 'ACTIVE')
ON CONFLICT DO NOTHING;

UPDATE business_objective SET name = replace(name, 'Chi nhánh Phố Cổ', 'Chi nhánh Hà Nội'),
    description = replace(description, 'Chi nhánh Phố Cổ', 'Chi nhánh Hà Nội')
WHERE code IN ('OBJ-2026-TT', 'OBJ-2025-TT') AND name LIKE '%Chi nhánh Phố Cổ%';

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

-- These three campaigns end with the year: once the business date is past it they are completed the way
-- CampaignService.CompleteAsync does it, with their open Works cancelled.
WITH done AS (
    UPDATE business_campaign SET status = 'COMPLETED'
    WHERE code IN ('CMP-2026-Q4-HDV', 'CMP-2026-Q4-HDV-CL', 'CMP-2026-Q4-HL') AND status = 'RUNNING'
      AND end_date < COALESCE(NULLIF(current_setting('bpms.business_date', true), ''), '2027-01-18')::date
    RETURNING id, end_date
), cancelled AS (
    UPDATE work w SET status = 'CANCELLED' FROM done
    WHERE w.business_campaign_id = done.id AND w.status IN ('NEW', 'IN_PROGRESS', 'HANDED_OVER', 'OVERDUE')
    RETURNING w.id, w.created_by, done.end_date
)
INSERT INTO work_activity (id, work_id, actor_employee_id, action, message, created_at)
SELECT md5('ms-activity:complete:' || id)::uuid, id, created_by, 'STATUS_CHANGED', 'Hủy công việc do chiến dịch đã hoàn tất.',
       (end_date + 1)::timestamp AT TIME ZONE 'Asia/Ho_Chi_Minh' + interval '8 hours'
FROM cancelled
ON CONFLICT DO NOTHING;

-- ===== Targets and Actual of 2025 and 2026 (formerly 08_comparison_year.sql) =====
-- ============================================================================
-- Phase 2: Seed data for 2025 (comparison year) and complete 2026 Q1-Q3
-- ============================================================================

-- ---------------------------------------------------------------------------
-- 2025: Complete year (Status = CLOSED) for comparison
-- year -> Q1..Q4; each quarter -> 3 months; each month -> all days
-- Note: WEEK rows use date range lookup; DAY rows point to MONTH (simpler approach)
-- ---------------------------------------------------------------------------
INSERT INTO evaluation_period (id, code, name, period_type, parent_period_id, start_date, end_date, status) VALUES
 ('5eed0000-0000-0000-002f-000000000001', '2025',    'Năm 2025',          'YEAR',      NULL,                                   '2025-01-01', '2025-12-31', 'CLOSED'),
 ('5eed0000-0000-0000-002f-000000000004', '2025-Q1', 'Quý 1/2025',        'QUARTER',   '5eed0000-0000-0000-002f-000000000001', '2025-01-01', '2025-03-31', 'CLOSED'),
 ('5eed0000-0000-0000-002f-000000000005', '2025-Q2', 'Quý 2/2025',        'QUARTER',   '5eed0000-0000-0000-002f-000000000001', '2025-04-01', '2025-06-30', 'CLOSED'),
 ('5eed0000-0000-0000-002f-000000000006', '2025-Q3', 'Quý 3/2025',        'QUARTER',   '5eed0000-0000-0000-002f-000000000001', '2025-07-01', '2025-09-30', 'CLOSED'),
 ('5eed0000-0000-0000-002f-000000000007', '2025-Q4', 'Quý 4/2025',        'QUARTER',   '5eed0000-0000-0000-002f-000000000001', '2025-10-01', '2025-12-31', 'CLOSED'),
 ('5eed0000-0000-0000-002f-000000000008', '2025-01', 'Tháng 01/2025',     'MONTH',     '5eed0000-0000-0000-002f-000000000004', '2025-01-01', '2025-01-31', 'CLOSED'),
 ('5eed0000-0000-0000-002f-000000000009', '2025-02', 'Tháng 02/2025',     'MONTH',     '5eed0000-0000-0000-002f-000000000004', '2025-02-01', '2025-02-28', 'CLOSED'),
 ('5eed0000-0000-0000-002f-00000000000a', '2025-03', 'Tháng 03/2025',     'MONTH',     '5eed0000-0000-0000-002f-000000000004', '2025-03-01', '2025-03-31', 'CLOSED'),
 ('5eed0000-0000-0000-002f-00000000000b', '2025-04', 'Tháng 04/2025',     'MONTH',     '5eed0000-0000-0000-002f-000000000005', '2025-04-01', '2025-04-30', 'CLOSED'),
 ('5eed0000-0000-0000-002f-00000000000c', '2025-05', 'Tháng 05/2025',     'MONTH',     '5eed0000-0000-0000-002f-000000000005', '2025-05-01', '2025-05-31', 'CLOSED'),
 ('5eed0000-0000-0000-002f-00000000000d', '2025-06', 'Tháng 06/2025',     'MONTH',     '5eed0000-0000-0000-002f-000000000005', '2025-06-01', '2025-06-30', 'CLOSED'),
 ('5eed0000-0000-0000-002f-00000000000e', '2025-07', 'Tháng 07/2025',     'MONTH',     '5eed0000-0000-0000-002f-000000000006', '2025-07-01', '2025-07-31', 'CLOSED'),
 ('5eed0000-0000-0000-002f-00000000000f', '2025-08', 'Tháng 08/2025',     'MONTH',     '5eed0000-0000-0000-002f-000000000006', '2025-08-01', '2025-08-31', 'CLOSED'),
 ('5eed0000-0000-0000-002f-000000000010', '2025-09', 'Tháng 09/2025',     'MONTH',     '5eed0000-0000-0000-002f-000000000006', '2025-09-01', '2025-09-30', 'CLOSED'),
 ('5eed0000-0000-0000-002f-000000000011', '2025-10', 'Tháng 10/2025',     'MONTH',     '5eed0000-0000-0000-002f-000000000007', '2025-10-01', '2025-10-31', 'CLOSED'),
 ('5eed0000-0000-0000-002f-000000000012', '2025-11', 'Tháng 11/2025',     'MONTH',     '5eed0000-0000-0000-002f-000000000007', '2025-11-01', '2025-11-30', 'CLOSED'),
 ('5eed0000-0000-0000-002f-000000000013', '2025-12', 'Tháng 12/2025',     'MONTH',     '5eed0000-0000-0000-002f-000000000007', '2025-12-01', '2025-12-31', 'CLOSED')
ON CONFLICT DO NOTHING;

-- D04 (Master Spec v1.3, Spec 01 §1.2): CN-HN branch years 2025/2026 in KPI units (VND or count).
-- Spec 1.2 gives deposits, CASA, new customers and NFI. Stated assumption for the other SUM sales KPIs:
-- the 2027 Spec 02 branch total scaled by the same growth as deposits and new customers
-- (2025 = 2027 x 5/6, 2026 = 2027 x 25/28). Referral disbursement and active customers keep the S08 formula.
-- CN-HL is unchanged. A database that already holds these years keeps them (NOT EXISTS below).
CREATE TEMP TABLE seed_hn_plan (kpi_code text PRIMARY KEY, y2025 numeric, y2026 numeric) ON COMMIT DROP;
INSERT INTO seed_hn_plan VALUES
    ('KPI_TERM_DEP', 280000000000, 300000000000), ('KPI_CASA', 80000000000, 90000000000),
    ('KPI_NEW_CUST', 2800, 3000), ('KPI_NFI', 4000000000, 4500000000),
    ('KPI_ACC_OPEN', 3500, 3750), ('KPI_AUTO_SAVING', 1120, 1200), ('KPI_CARD_CREDIT', 560, 600),
    ('KPI_CARD_DEBIT', 1960, 2100), ('KPI_EBANK_ACTIVE', 2520, 2700), ('KPI_QR', 420, 450),
    ('KPI_INSURANCE_CNT', 140, 150), ('KPI_INSURANCE', 1120000000, 1200000000),
    ('KPI_FX_FEE', 420000000, 450000000), ('KPI_FEE_CARD', 840000000, 900000000);

-- D04 Actual anchors for CN-HN (Spec 01 §1.2 "A 2025 / A 2026" and the supplementary Actual list).
-- 2025 and the NFI department readings are distributed exactly here; 2026 work volume is calibrated in File 03.
CREATE TEMP TABLE seed_hn_actual (kpi_code text, year_no int, value numeric, step numeric, PRIMARY KEY (kpi_code, year_no)) ON COMMIT DROP;
INSERT INTO seed_hn_actual
SELECT v.kpi_code, y.year_no, CASE y.year_no WHEN 2025 THEN v.a2025 ELSE v.a2026 END, v.step
FROM (VALUES ('KPI_TERM_DEP', 265000000000::numeric, 308000000000::numeric, 1000000::numeric),
             ('KPI_CASA', 76000000000, 91000000000, 1000000), ('KPI_NEW_CUST', 2650, 3080, 1),
             ('KPI_NFI', 3860000000, 4620000000, 1000000), ('KPI_ACC_OPEN', 3250, 3820, 1),
             ('KPI_CARD_DEBIT', 1810, 2175, 1), ('KPI_CARD_CREDIT', 490, 598, 1),
             ('KPI_EBANK_ACTIVE', 2320, 2760, 1), ('KPI_AUTO_SAVING', 940, 1185, 1),
             ('KPI_INSURANCE_CNT', 125, 151, 1), ('KPI_QR', 365, 450, 1)) AS v(kpi_code, a2025, a2026, step)
CROSS JOIN (VALUES (2025), (2026)) AS y(year_no);

-- CN-HN target histories for 2025 and 2026, including employee months in every quarter.
CREATE TEMP TABLE seed_sales_targets ON COMMIT DROP AS
WITH branch_year AS (
    SELECT d.code AS branch_code, d.id AS branch_id, y.year_no, k.id AS kpi_id,
           k.code AS kpi_code, k.aggregation_type,
           CASE WHEN h.kpi_code IS NOT NULL THEN CASE y.year_no WHEN 2025 THEN h.y2025 ELSE h.y2026 END
                WHEN k.aggregation_type = 'SUM' OR k.code = 'KPI_ACTIVE_CUST'
                THEN round(v.base_value * b.scale * y.scale)
                ELSE v.base_value END AS target_value,
           CASE WHEN y.year_no = 2026 THEN o.id END AS objective_id
    FROM (VALUES
        ('KPI_NFI', 3200000000::numeric), ('KPI_FEE_CARD', 960000000),
        ('KPI_INSURANCE', 640000000), ('KPI_CASA', 64000000000),
        ('KPI_TERM_DEP', 133000000000), ('KPI_ACC_OPEN', 1275),
        ('KPI_NEW_CUST', 1060), ('KPI_ACTIVE_CUST', 18000),
        ('KPI_CROSS_SELL', 2.8), ('KPI_CHURN', 3.5),
        ('KPI_CARD_DEBIT', 640), ('KPI_CARD_CREDIT', 160),
        ('KPI_EBANK_ACTIVE', 660), ('KPI_INSURANCE_CNT', 80),
        ('KPI_AUTO_SAVING', 425), ('KPI_CSAT', 4.6), ('KPI_1STAR_RATE', 2),
        ('KPI_RISK_SEVERE', 0), ('KPI_TRAINING', 100),
        ('KPI_LOAN_DISB', 53000000000), ('KPI_FX_FEE', 480000000),
        ('KPI_CARD_ACTIVE', 85),
        ('KPI_QR', 150), ('KPI_LEAD_CONV', 25),
        ('KPI_COMPLAINT', 0), ('KPI_DOC_COMPLIANCE', 98)
    ) v(kpi_code, base_value)
    JOIN kpi_definition k ON k.code = v.kpi_code
    CROSS JOIN (VALUES ('CN-HN', 1.6, 'OBJ-2026-TT'), ('CN-HL', 0.9, 'OBJ-2026-HL')) b(code, scale, objective_code)
    JOIN department d ON d.code = b.code
    JOIN business_objective o ON o.code = b.objective_code
    CROSS JOIN (VALUES (2025, 0.85), (2026, 1.0)) y(year_no, scale)
    LEFT JOIN seed_hn_plan h ON b.code = 'CN-HN' AND h.kpi_code = k.code
    -- A branch-year target and its descendants are seeded in one transaction.
    -- Keep the existing snapshot when the roster or allocations later change.
    WHERE NOT EXISTS (
        SELECT 1 FROM target_assignment existing
        WHERE existing.id = md5('seed-sales-target:' || b.code || ':' || k.code || ':' || y.year_no)::uuid
    )
), branch_quota AS (
    SELECT b.*, q.n,
           div(b.target_value * q.weight, 100) AS base,
           mod(b.target_value * q.weight, 100) AS remainder
    FROM branch_year b
    CROSS JOIN (VALUES (1, 22), (2, 24), (3, 25), (4, 29)) q(n, weight)
), branch_quarter AS (
    SELECT branch_code, branch_id, year_no, kpi_id, kpi_code, aggregation_type, objective_id, n,
           CASE WHEN aggregation_type <> 'SUM' THEN target_value ELSE base +
             (row_number() OVER (siblings ORDER BY remainder DESC, n)
                <= target_value - sum(base) OVER siblings)::int END AS target_value
    FROM branch_quota
    WINDOW siblings AS (PARTITION BY branch_id, year_no, kpi_id)
), department_quota AS (
    SELECT b.*, d.id AS dept_id, d.code AS dept_code,
           div(b.target_value * s.weight, 100) AS base,
           mod(b.target_value * s.weight, 100) AS remainder
    FROM branch_quarter b
    JOIN department d ON d.parent_department_id = b.branch_id
    JOIN (VALUES ('CN-HN-TS', 35), ('CN-HN-PGD-CB', 25), ('CN-HN-PGD-CL', 20), ('CN-HN-PGD-HD', 20), ('CN-HL-TS', 60), ('CN-HL-PGD-ST', 40)) s(code, weight)
      ON s.code = d.code
), department_quarter AS (
    SELECT dept_id, dept_code, branch_code, year_no, kpi_id, kpi_code, aggregation_type, objective_id, n,
           CASE WHEN aggregation_type <> 'SUM' THEN target_value ELSE base +
             (row_number() OVER (siblings ORDER BY remainder DESC, dept_code)
                <= target_value - sum(base) OVER siblings)::int END AS target_value
    FROM department_quota
    WINDOW siblings AS (PARTITION BY branch_id, year_no, kpi_id, n)
), sales_employees AS (
    SELECT e.id AS emp_id, e.employee_code, unit.code AS unit_code, j.id AS position_id,
           CASE WHEN unit.level_type = 'TEAM' THEN unit.id END AS team_id, shares.weight,
           CASE WHEN unit.level_type = 'TEAM' THEN unit.parent_department_id ELSE unit.id END AS dept_id
    FROM employee e
    JOIN department unit ON unit.id = e.department_id
    JOIN job_position j ON j.id = e.job_position_id
    JOIN (VALUES ('SALES', 1), ('SALES_MANAGER', 2)) shares(code, weight) ON shares.code = j.code
    WHERE e.status = 'ACTIVE' AND e.employee_code ~ '^NV[0-9][0-9][0-9]$'
), employee_quota AS (
    SELECT d.*, e.emp_id, e.employee_code, e.unit_code, e.team_id, e.weight,
           sum(e.weight) OVER (PARTITION BY d.dept_id, d.year_no, d.kpi_id, d.n) AS total_weight
    FROM department_quarter d
    JOIN sales_employees e ON e.dept_id = d.dept_id
    WHERE EXISTS (
        SELECT 1 FROM evaluation_profile_item i
        JOIN evaluation_profile p ON p.id = i.evaluation_profile_id
        WHERE p.code IN ('EP-SALES', 'EP-SALES-MANAGER') AND p.job_position_id = e.position_id
          AND p.status = 'ACTIVE' AND i.kpi_definition_id = d.kpi_id
    )
), employee_parts AS (
    SELECT e.*, div(target_value * weight, total_weight) AS base,
           mod(target_value * weight, total_weight) AS remainder
    FROM employee_quota e
), employee_quarter AS (
    SELECT emp_id, employee_code, unit_code, team_id, dept_code, year_no, kpi_id, kpi_code, aggregation_type, objective_id, n,
           CASE WHEN aggregation_type <> 'SUM' THEN target_value ELSE base +
             (row_number() OVER (siblings ORDER BY remainder DESC, employee_code)
                <= target_value - sum(base) OVER siblings)::int END AS target_value
    FROM employee_parts
    WINDOW siblings AS (PARTITION BY dept_id, year_no, kpi_id, n)
), team_quarter AS (
    SELECT team_id, unit_code, dept_code, year_no, n, kpi_id, kpi_code, aggregation_type, objective_id,
           CASE WHEN aggregation_type = 'SUM' THEN sum(target_value) ELSE max(target_value) END AS target_value
    FROM employee_quarter WHERE team_id IS NOT NULL
    GROUP BY team_id, unit_code, dept_code, year_no, n, kpi_id, kpi_code, aggregation_type, objective_id
), unit_quarter AS (
    SELECT 1 AS tier, branch_id AS department_id, NULL::uuid AS employee_id, branch_code AS unit_code,
           NULL::text AS parent_unit, NULL::text AS team_code, year_no, n, kpi_id, kpi_code, aggregation_type, objective_id, target_value
    FROM branch_quarter
    UNION ALL
    SELECT 2, dept_id, NULL, dept_code, branch_code, NULL, year_no, n, kpi_id, kpi_code, aggregation_type, objective_id, target_value
    FROM department_quarter
    UNION ALL
    SELECT 3, team_id, NULL, unit_code, dept_code, NULL, year_no, n, kpi_id, kpi_code, aggregation_type, objective_id, target_value
    FROM team_quarter
    UNION ALL
    SELECT 4, NULL, emp_id, employee_code, CASE WHEN team_id IS NULL THEN dept_code ELSE unit_code END,
           unit_code, year_no, n, kpi_id, kpi_code, aggregation_type, objective_id, target_value
    FROM employee_quarter
), targets AS (
    -- Allocate organization shares within each quarter, then roll up the annual
    -- values so quarter budgets and annual budgets reconcile in both dimensions.
    SELECT tier AS row_no, department_id, employee_id, unit_code, parent_unit,
           year_no, year_no::text AS period_code, year_no::text AS parent_period,
           'ORG' AS split, kpi_id, kpi_code, objective_id, 'ACTIVE' AS status,
           CASE WHEN aggregation_type = 'SUM' THEN sum(target_value) ELSE max(target_value) END AS target_value
    FROM unit_quarter
    GROUP BY tier, department_id, employee_id, unit_code, parent_unit, year_no, kpi_id, kpi_code, aggregation_type, objective_id
    UNION ALL
    SELECT 5, department_id, employee_id, unit_code, unit_code, year_no,
           year_no || '-Q' || n, year_no::text, 'PERIOD', kpi_id, kpi_code, objective_id, 'ACTIVE', target_value
    FROM unit_quarter
    UNION ALL
    SELECT 6, NULL, employee_id, unit_code, unit_code, year_no,
           to_char(make_date(year_no, 3 * (n - 1) + m.month_no, 1), 'YYYY-MM'), year_no || '-Q' || n,
           'PERIOD', kpi_id, kpi_code, objective_id,
           CASE WHEN year_no = 2026 AND n = 3 AND team_code LIKE '%-T2' THEN 'DRAFT' ELSE 'ACTIVE' END,
           CASE WHEN aggregation_type <> 'SUM' THEN target_value
                ELSE div(target_value, 3) + (m.month_no <= mod(target_value, 3))::int END
    FROM unit_quarter
    CROSS JOIN generate_series(1, 3) m(month_no)
    WHERE employee_id IS NOT NULL
)
SELECT md5('seed-sales-target:' || unit_code || ':' || kpi_code || ':' || period_code)::uuid AS id,
       targets.*
FROM targets;

CREATE TEMP TABLE seed_sales_target_rows ON COMMIT DROP AS
SELECT t.row_no, t.id, t.objective_id AS business_objective_id, t.kpi_id AS kpi_definition_id,
       t.department_id, t.employee_id, p.id AS evaluation_period_id,
       md5('seed-sales-target:' || t.parent_unit || ':' || t.kpi_code || ':' || t.parent_period)::uuid AS parent_assignment_id,
       CASE WHEN t.parent_unit IS NOT NULL THEN t.split::target_split_dimension END AS split_dimension,
       t.target_value, t.status::target_assignment_status AS status,
       make_timestamptz(t.year_no, 1, 1, 8, 0, 0, 'Asia/Ho_Chi_Minh') AS assigned_at,
       CASE WHEN t.status = 'ACTIVE' THEN make_timestamptz(t.year_no, 1, 1, 9, 0, 0, 'Asia/Ho_Chi_Minh') END AS approved_at,
       p.start_date AS effective_from
FROM seed_sales_targets t
JOIN evaluation_period p ON p.code = t.period_code
WHERE NOT EXISTS (SELECT 1 FROM target_assignment existing WHERE existing.id = t.id);

INSERT INTO target_assignment (id, business_objective_id, kpi_definition_id, department_id,
    employee_id, evaluation_period_id, parent_assignment_id, split_dimension, target_value,
    status, assigned_at, approved_at, created_at, effective_from)
SELECT id, business_objective_id, kpi_definition_id, department_id, employee_id, evaluation_period_id,
       parent_assignment_id, split_dimension, target_value, status, assigned_at, approved_at, assigned_at, effective_from
FROM seed_sales_target_rows
WHERE row_no < 6
ORDER BY row_no
ON CONFLICT DO NOTHING;

-- Refresh statistics after inserting the parents so recursive trigger lookups
-- can use the target PK index when inserting the much larger batch of months.
ANALYZE target_assignment;

INSERT INTO target_assignment (id, business_objective_id, kpi_definition_id, department_id,
    employee_id, evaluation_period_id, parent_assignment_id, split_dimension, target_value,
    status, assigned_at, approved_at, created_at, effective_from)
SELECT id, business_objective_id, kpi_definition_id, department_id, employee_id, evaluation_period_id,
       parent_assignment_id, split_dimension, target_value, status, assigned_at, approved_at, assigned_at, effective_from
FROM seed_sales_target_rows
WHERE row_no = 6
ON CONFLICT DO NOTHING;

-- Suggestion history reads monthly actuals on employee years. The two
-- branch-only SUM KPIs use department years as the lowest available tier, all of 2026
-- included so it can shape the 2027 suggestion.
-- Each month reads 85-125% of a third of its quarter target. D04: where CN-HN has an Actual anchor for the
-- year, the readings are rescaled to it, largest remainder in its step, so the branch year is exact.
INSERT INTO actual_progress (id, target_assignment_id, progress_date, value, status)
WITH raw AS (
    SELECT md5('seed-sales-actual:' || annual.id || ':' || m.code)::uuid AS id, annual.id AS target_id, m.end_date,
           q.kpi_code, q.year_no, q.unit_code LIKE 'CN-HN%' OR owner.code LIKE 'CN-HN%' AS in_hn,
           q.target_value * (85 + abs(hashtext(annual.id::text || m.code)::bigint) % 41) / 300
               -- Signed CASA (KPI Phase 2, T05): about one CN-HN RM-month in eight is a net outflow of half the
               -- usual movement; the anchor rescaling below still lands the year exactly.
               * CASE WHEN q.kpi_code = 'KPI_CASA' AND (q.unit_code LIKE 'CN-HN%' OR owner.code LIKE 'CN-HN%')
                       AND abs(hashtext('casa-sign:' || annual.id::text || m.code)::bigint) % 8 = 0
                      THEN -0.5 ELSE 1 END AS value
    FROM seed_sales_targets q
    JOIN kpi_definition k ON k.id = q.kpi_id AND k.aggregation_type = 'SUM'
    JOIN target_assignment annual
      ON annual.id = md5('seed-sales-target:' || q.unit_code || ':' || q.kpi_code || ':' || q.year_no)::uuid
    JOIN evaluation_period qp ON qp.code = q.period_code
    JOIN evaluation_period m ON m.parent_period_id = qp.id AND m.period_type = 'MONTH'
    LEFT JOIN employee e ON e.id = q.employee_id
    LEFT JOIN department owner ON owner.id = e.department_id
    WHERE q.row_no = 5
      AND ((q.employee_id IS NOT NULL AND q.year_no = 2025) OR (q.unit_code IN ('CN-HN-TS', 'CN-HN-PGD-CB', 'CN-HN-PGD-CL', 'CN-HN-PGD-HD', 'CN-HL-TS', 'CN-HL-PGD-ST')
          AND q.kpi_code IN ('KPI_NFI', 'KPI_FEE_CARD')))
), anchored AS (
    SELECT r.*, a.step, a.value / a.step AS units,
           r.value * (a.value / a.step) / sum(r.value) OVER g AS share
    FROM raw r
    JOIN seed_hn_actual a ON a.kpi_code = r.kpi_code AND a.year_no = r.year_no AND r.in_hn
    WINDOW g AS (PARTITION BY r.kpi_code, r.year_no)
), rounded AS (
    SELECT id, (floor(share) + (row_number() OVER (PARTITION BY kpi_code, year_no ORDER BY share - floor(share) DESC, id)
               <= units - sum(floor(share)) OVER (PARTITION BY kpi_code, year_no))::int) * step AS value
    FROM anchored
)
SELECT r.id, r.target_id, r.end_date, COALESCE(x.value, round(r.value)), 'VALID'::actual_progress_status
FROM raw r
LEFT JOIN rounded x ON x.id = r.id
ON CONFLICT DO NOTHING;

-- The two department-only non-SUM KPIs get a monthly reading on each 2026 department year:
-- churn varies 70-130% of target, active customers grow from about 89% to 106% of target.
INSERT INTO actual_progress (id, target_assignment_id, progress_date, value, status)
SELECT md5('seed-sales-actual:' || t.id || ':' || m.code)::uuid, t.id, m.end_date,
       CASE WHEN k.code = 'KPI_CHURN'
            THEN round(t.target_value * (70 + abs(hashtext(t.id::text || m.code)::bigint) % 61) / 100, 4)
            ELSE round(t.target_value * (88 + extract(month FROM m.start_date)::int
                 + abs(hashtext(t.id::text || m.code)::bigint) % 7) / 100) END,
       'VALID'::actual_progress_status
FROM target_assignment t
JOIN kpi_definition k ON k.id = t.kpi_definition_id AND k.code IN ('KPI_CHURN', 'KPI_ACTIVE_CUST')
JOIN department d ON d.id = t.department_id AND d.code IN ('CN-HN-TS', 'CN-HN-PGD-CB', 'CN-HN-PGD-CL', 'CN-HN-PGD-HD', 'CN-HL-TS', 'CN-HL-PGD-ST')
JOIN evaluation_period y ON y.id = t.evaluation_period_id AND y.code = '2026'
JOIN evaluation_period m ON m.period_type = 'MONTH' AND m.start_date BETWEEN y.start_date AND y.end_date
ON CONFLICT DO NOTHING;

-- CN-HL has no Works of its own, so its RMs read every month of 2026 straight from their targets: the branch can plan 2027
-- against last year. A cumulative KPI lands on 75-120% of a third of its quarter (money in triệu), a rate on 94-103% of its
-- level. Read from the stored targets, so a database seeded before this statement gets the readings too. Five KPIs are left
-- out: they are counted from customers, CIF openings and ratings, never from a plain reading.
INSERT INTO actual_progress (id, target_assignment_id, progress_date, value, denominator, status)
SELECT md5('seed-sales-actual:' || t.id || ':' || m.code)::uuid, t.id, m.end_date,
       CASE WHEN k.aggregation_type = 'SUM' THEN round(q.target_value * f.total / 300 / f.step) * f.step
            WHEN k.direction = 'LOWER_BETTER' THEN round(t.target_value * 100 / f.level, 4)
            WHEN k.aggregation_type = 'RATIO' THEN round(LEAST(100, t.target_value * f.level / 100))
            ELSE round(LEAST(CASE k.unit WHEN '%' THEN 100 END, t.target_value * f.level / 100), 4) END,
       CASE WHEN k.aggregation_type = 'RATIO' THEN 100 END,
       'VALID'::actual_progress_status
FROM target_assignment t
JOIN employee e ON e.id = t.employee_id
JOIN kpi_definition k ON k.id = t.kpi_definition_id
JOIN target_assignment unit ON unit.id = t.parent_assignment_id
JOIN department d ON d.id = unit.department_id AND d.code IN ('CN-HL-TS', 'CN-HL-PGD-ST')
JOIN target_assignment q ON q.parent_assignment_id = t.id AND q.split_dimension = 'PERIOD' AND q.status = 'ACTIVE'
JOIN evaluation_period m ON m.parent_period_id = q.evaluation_period_id AND m.period_type = 'MONTH'
CROSS JOIN LATERAL (SELECT 85 + abs(hashtext('hl-2026:' || k.code)::bigint) % 26
                               + abs(hashtext(t.id::text || m.code)::bigint) % 21 - 10 AS total,
                           94 + abs(hashtext(t.id::text || m.code)::bigint) % 10 AS level,
                           CASE WHEN k.unit = 'VND' THEN 1000000 ELSE 1 END AS step) f
WHERE t.id = md5('seed-sales-target:' || e.employee_code || ':' || k.code || ':2026')::uuid
  AND k.code NOT IN ('KPI_NEW_CUST', 'KPI_EBANK_ACTIVE', 'KPI_AUTO_SAVING', 'KPI_CSAT', 'KPI_1STAR_RATE')
  AND m.end_date < current_setting('bpms.business_date')::date
ON CONFLICT DO NOTHING;

-- Insert week/day leaves after the targets. The target trigger walks only the
-- year-to-month hierarchy, so the leaf rows can be deferred within the seed transaction.

-- Add all DAY rows for Oct-Dec 2026
INSERT INTO evaluation_period (id, code, name, period_type, parent_period_id, start_date, end_date, status)
SELECT md5('progest-seed-day-' || d::date)::uuid,
       'D' || to_char(d, 'YYYY-MM-DD'),
       'Ngày ' || to_char(d, 'DD/MM/YYYY'),
       'DAY',
       CASE EXTRACT(MONTH FROM d)
           WHEN 10 THEN '5eed0000-0000-0000-000f-000000000004'::uuid
           WHEN 11 THEN '5eed0000-0000-0000-000f-000000000005'::uuid
           ELSE '5eed0000-0000-0000-000f-000000000006'::uuid
       END,
       d::date, d::date, 'OPEN'
FROM generate_series('2026-10-01'::date, '2026-12-31'::date, interval '1 day') AS d
ON CONFLICT DO NOTHING;

-- Add all DAY rows for Jan-Sep 2026
INSERT INTO evaluation_period (id, code, name, period_type, parent_period_id, start_date, end_date, status)
SELECT md5('progest-seed-day-' || d::date)::uuid,
       'D' || to_char(d, 'YYYY-MM-DD'),
       'Ngày ' || to_char(d, 'DD/MM/YYYY'),
       'DAY',
       CASE EXTRACT(MONTH FROM d)
           WHEN 1 THEN '5eed0000-0000-0000-000f-00000000000b'::uuid
           WHEN 2 THEN '5eed0000-0000-0000-000f-00000000000c'::uuid
           WHEN 3 THEN '5eed0000-0000-0000-000f-00000000000d'::uuid
           WHEN 4 THEN '5eed0000-0000-0000-000f-00000000000e'::uuid
           WHEN 5 THEN '5eed0000-0000-0000-000f-00000000000f'::uuid
           WHEN 6 THEN '5eed0000-0000-0000-000f-000000000010'::uuid
           WHEN 7 THEN '5eed0000-0000-0000-000f-000000000011'::uuid
           WHEN 8 THEN '5eed0000-0000-0000-000f-000000000012'::uuid
           ELSE '5eed0000-0000-0000-000f-000000000013'::uuid
       END,
       d::date, d::date, 'OPEN'
FROM generate_series('2026-01-01'::date, '2026-09-30'::date, interval '1 day') AS d
ON CONFLICT DO NOTHING;


-- Add all DAY rows for 2025
INSERT INTO evaluation_period (id, code, name, period_type, parent_period_id, start_date, end_date, status)
SELECT md5('progest-seed-day-' || d::date)::uuid,
       'D' || to_char(d, 'YYYY-MM-DD'),
       'Ngày ' || to_char(d, 'DD/MM/YYYY'),
       'DAY',
       CASE EXTRACT(MONTH FROM d)
           WHEN 1 THEN '5eed0000-0000-0000-002f-000000000008'::uuid
           WHEN 2 THEN '5eed0000-0000-0000-002f-000000000009'::uuid
           WHEN 3 THEN '5eed0000-0000-0000-002f-00000000000a'::uuid
           WHEN 4 THEN '5eed0000-0000-0000-002f-00000000000b'::uuid
           WHEN 5 THEN '5eed0000-0000-0000-002f-00000000000c'::uuid
           WHEN 6 THEN '5eed0000-0000-0000-002f-00000000000d'::uuid
           WHEN 7 THEN '5eed0000-0000-0000-002f-00000000000e'::uuid
           WHEN 8 THEN '5eed0000-0000-0000-002f-00000000000f'::uuid
           WHEN 9 THEN '5eed0000-0000-0000-002f-000000000010'::uuid
           WHEN 10 THEN '5eed0000-0000-0000-002f-000000000011'::uuid
           WHEN 11 THEN '5eed0000-0000-0000-002f-000000000012'::uuid
           ELSE '5eed0000-0000-0000-002f-000000000013'::uuid
       END,
       d::date, d::date, 'CLOSED'
FROM generate_series('2025-01-01'::date, '2025-12-31'::date, interval '1 day') AS d
ON CONFLICT DO NOTHING;

-- ---------------------------------------------------------------------------
-- WEEK periods for both 2025 and 2026
-- Code format: W2025-10-1 (year-month-weekIndex), one WEEK per (week ∩ month)
-- Parent: the MONTH period containing the Monday of that week
-- Simpler approach: DAY rows point to MONTH; service looks up weeks by date range in code
-- So we add WEEK rows here but DAYs remain pointing to MONTH
-- ---------------------------------------------------------------------------
-- 2025 WEEK rows with generate_series over Mondays
INSERT INTO evaluation_period (id, code, name, period_type, parent_period_id, start_date, end_date, status)
WITH mondays AS (
  SELECT d::date as monday,
         EXTRACT(YEAR FROM d)::int as year,
         EXTRACT(MONTH FROM d)::int as month,
         ROW_NUMBER() OVER (PARTITION BY EXTRACT(YEAR FROM d), EXTRACT(MONTH FROM d) ORDER BY d) as week_index
  FROM generate_series('2025-01-06'::date, '2025-12-29'::date, interval '1 week') AS d
),
week_dates AS (
  SELECT monday,
         year, month, week_index,
         LEAST((monday + interval '6 days')::date,
               (date_trunc('month', make_date(year, month, 1)) + interval '1 month' - interval '1 day')::date) as end_date,
         CASE WHEN month < 10 THEN '5eed0000-0000-0000-002f-0000000000'::text
              WHEN month = 10 THEN '5eed0000-0000-0000-002f-000000000011'::text
              WHEN month = 11 THEN '5eed0000-0000-0000-002f-000000000012'::text
              ELSE '5eed0000-0000-0000-002f-000000000013'::text
         END ||
         LPAD((CASE WHEN month < 10 THEN 8 + month ELSE month - 2 END)::text, 2, '0') as month_period_id_prefix
  FROM mondays
)
SELECT (md5('progest-seed-week-' || monday::text)::uuid),
       'W' || year || '-' || LPAD(month::text, 2, '0') || '-' || week_index,
       'Tuần ' || week_index || ' tháng ' || month || '/' || year,
       'WEEK',
       CASE WHEN month = 1 THEN '5eed0000-0000-0000-002f-000000000008'::uuid
            WHEN month = 2 THEN '5eed0000-0000-0000-002f-000000000009'::uuid
            WHEN month = 3 THEN '5eed0000-0000-0000-002f-00000000000a'::uuid
            WHEN month = 4 THEN '5eed0000-0000-0000-002f-00000000000b'::uuid
            WHEN month = 5 THEN '5eed0000-0000-0000-002f-00000000000c'::uuid
            WHEN month = 6 THEN '5eed0000-0000-0000-002f-00000000000d'::uuid
            WHEN month = 7 THEN '5eed0000-0000-0000-002f-00000000000e'::uuid
            WHEN month = 8 THEN '5eed0000-0000-0000-002f-00000000000f'::uuid
            WHEN month = 9 THEN '5eed0000-0000-0000-002f-000000000010'::uuid
            WHEN month = 10 THEN '5eed0000-0000-0000-002f-000000000011'::uuid
            WHEN month = 11 THEN '5eed0000-0000-0000-002f-000000000012'::uuid
            ELSE '5eed0000-0000-0000-002f-000000000013'::uuid
       END::uuid,
       monday, end_date, 'CLOSED'
FROM week_dates
ON CONFLICT DO NOTHING;

-- 2026 WEEK rows (Jan-Sep only as per plan)
INSERT INTO evaluation_period (id, code, name, period_type, parent_period_id, start_date, end_date, status)
WITH mondays AS (
  SELECT d::date as monday,
         EXTRACT(YEAR FROM d)::int as year,
         EXTRACT(MONTH FROM d)::int as month,
         ROW_NUMBER() OVER (PARTITION BY EXTRACT(YEAR FROM d), EXTRACT(MONTH FROM d) ORDER BY d) as week_index
  FROM generate_series('2026-01-05'::date, '2026-09-28'::date, interval '1 week') AS d
),
week_dates AS (
  SELECT monday,
         year, month, week_index,
         LEAST((monday + interval '6 days')::date,
               (date_trunc('month', make_date(year, month, 1)) + interval '1 month' - interval '1 day')::date) as end_date
  FROM mondays
)
SELECT (md5('progest-seed-week-' || monday::text)::uuid),
       'W' || year || '-' || LPAD(month::text, 2, '0') || '-' || week_index,
       'Tuần ' || week_index || ' tháng ' || month || '/' || year,
       'WEEK',
       CASE WHEN month = 1 THEN '5eed0000-0000-0000-000f-00000000000b'::uuid
            WHEN month = 2 THEN '5eed0000-0000-0000-000f-00000000000c'::uuid
            WHEN month = 3 THEN '5eed0000-0000-0000-000f-00000000000d'::uuid
            WHEN month = 4 THEN '5eed0000-0000-0000-000f-00000000000e'::uuid
            WHEN month = 5 THEN '5eed0000-0000-0000-000f-00000000000f'::uuid
            WHEN month = 6 THEN '5eed0000-0000-0000-000f-000000000010'::uuid
            WHEN month = 7 THEN '5eed0000-0000-0000-000f-000000000011'::uuid
            WHEN month = 8 THEN '5eed0000-0000-0000-000f-000000000012'::uuid
            ELSE '5eed0000-0000-0000-000f-000000000013'::uuid
       END::uuid,
       monday, end_date, 'OPEN'
FROM week_dates
ON CONFLICT DO NOTHING;
