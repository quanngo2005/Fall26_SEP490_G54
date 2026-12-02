-- ---------------------------------------------------------------------------
-- Access control: six roles only (EMPLOYEE, DEPT_MANAGER, BRANCH_MANAGER, HR_OFFICER, VERIFIER, SYSTEM_ADMIN)
-- ---------------------------------------------------------------------------
INSERT INTO role (id, code, name, description) VALUES
 ('5eed0000-0000-0000-0008-000000000003', 'VERIFIER', 'Người duyệt',   'Thẩm định kết quả công việc'),
 ('5eed0000-0000-0000-0008-000000000004', 'EMPLOYEE', 'Nhân viên',     'Thực hiện và nộp kết quả công việc'),
 ('5eed0000-0000-0000-0008-000000000005', 'SYSTEM_ADMIN',   'System Administrator', 'Quản trị hệ thống'),
 ('5eed0000-0000-0000-0008-000000000006', 'BRANCH_MANAGER', 'Giám đốc chi nhánh',   'Quản lý chi nhánh và các phòng ban trực thuộc'),
 ('5eed0000-0000-0000-0008-000000000007', 'DEPT_MANAGER',   'Trưởng phòng',         'Quản lý phòng ban của mình'),
 ('5eed0000-0000-0000-0008-000000000009', 'HR_OFFICER',     'Chuyên viên nhân sự',  'Quản lý hồ sơ nhân sự và tổ chức')
ON CONFLICT DO NOTHING;

INSERT INTO permission (id, code, name, resource, action) VALUES
 ('5eed0000-0000-0000-0009-000000000001', 'WORK_READ',           'Xem công việc',        'work',         'read'),
 ('5eed0000-0000-0000-0009-000000000002', 'WORK_CREATE',         'Tạo công việc',        'work',         'create'),
 ('5eed0000-0000-0000-0009-000000000003', 'WORK_UPDATE',         'Cập nhật công việc',   'work',         'update'),
 ('5eed0000-0000-0000-0009-000000000004', 'SUBMISSION_READ',     'Xem kết quả nộp',      'submission',   'read'),
 ('5eed0000-0000-0000-0009-000000000005', 'SUBMISSION_CREATE',   'Nộp kết quả',          'submission',   'create'),
 ('5eed0000-0000-0000-0009-000000000006', 'VERIFICATION_DECIDE', 'Duyệt kết quả',        'verification', 'decide'),
 ('5eed0000-0000-0000-0009-000000000007', 'KPI_READ',            'Xem KPI',              'kpi',          'read'),
 ('5eed0000-0000-0000-0009-000000000008', 'KPI_MANAGE',          'Quản lý KPI',          'kpi',          'manage'),
 ('5eed0000-0000-0000-0009-000000000009', 'TARGET_MANAGE',       'Giao chỉ tiêu',        'target',       'manage'),
 ('5eed0000-0000-0000-0009-00000000000a', 'EVALUATION_READ',     'Xem kết quả đánh giá', 'evaluation',   'read'),
 ('5eed0000-0000-0000-0009-00000000000b', 'EMPLOYEE_READ',       'Xem nhân viên',        'employee',     'read'),
 ('5eed0000-0000-0000-0009-00000000000c', 'EVALUATION_SUBMIT',   'Nộp đánh giá',         'evaluation',   'submit'),
 ('5eed0000-0000-0000-0009-00000000000d', 'EVALUATION_CALIBRATE','Hiệu chuẩn đánh giá',  'evaluation',   'calibrate'),
 ('5eed0000-0000-0000-0009-00000000000e', 'EVALUATION_FINALIZE', 'Phê duyệt và khóa kỳ đánh giá', 'evaluation', 'finalize'),
 ('5eed0000-0000-0000-0009-00000000002f', 'EVALUATION_CALCULATE', 'Tính điểm KPI', 'evaluation', 'calculate'),
 ('5eed0000-0000-0000-0009-00000000000f', 'CAMPAIGN_READ',       'Xem chiến dịch',       'campaign',     'read'),
 ('5eed0000-0000-0000-0009-000000000010', 'CAMPAIGN_MANAGE',     'Quản lý chiến dịch',   'campaign',     'manage'),
 ('5eed0000-0000-0000-0009-000000000011', 'HANDOVER_CREATE',     'Yêu cầu bàn giao',     'handover',     'create'),
 ('5eed0000-0000-0000-0009-000000000012', 'HANDOVER_SET_SHARE',  'Đặt tỷ lệ chia điểm khi bàn giao', 'handover', 'set_share'),
 ('5eed0000-0000-0000-0009-000000000013', 'HANDOVER_RESPOND',    'Chấp nhận hoặc từ chối bàn giao', 'handover', 'respond'),
 ('5eed0000-0000-0000-0009-000000000014', 'HANDOVER_MANAGE',     'Quản lý duyệt, đổi người nhận hoặc từ chối bàn giao', 'handover', 'manage'),
 ('5eed0000-0000-0000-0009-000000000015', 'ORGANIZATION_READ',    'Xem tổ chức (phòng ban, vị trí công việc)', 'organization', 'read'),
 ('5eed0000-0000-0000-0009-000000000016', 'JOB_POSITION_MANAGE', 'Quản lý loại công việc của vị trí công việc', 'job-position', 'manage'),
 ('5eed0000-0000-0000-0009-000000000017', 'EVALUATION_PROFILE_APPROVE', 'Duyệt hoặc từ chối hồ sơ đánh giá', 'evaluation-profile', 'approve'),
 ('5eed0000-0000-0000-0009-000000000018', 'AUDIT_LOG_VIEW',      'Xem nhật ký audit',    'audit_log',    'view'),
 ('5eed0000-0000-0000-0009-000000000019', 'OBJECTIVE_READ',      'Xem mục tiêu kinh doanh',     'objective', 'read'),
 ('5eed0000-0000-0000-0009-00000000001a', 'OBJECTIVE_MANAGE',    'Quản lý mục tiêu kinh doanh', 'objective', 'manage'),
 ('5eed0000-0000-0000-0009-00000000001b', 'KPI_REQUEST',         'Yêu cầu bổ sung KPI',         'kpi',       'request'),
 ('5eed0000-0000-0000-0009-00000000001c', 'KPI_APPROVE',         'Duyệt hoặc từ chối KPI',      'kpi',       'approve'),
 ('5eed0000-0000-0000-0009-00000000001d', 'NOTIFICATION_READ',   'Xem thông báo của mình',      'notification', 'read'),
 ('5eed0000-0000-0000-0009-00000000001e', 'NOTIFICATION_SEND',   'Gửi thông báo cho nhân viên', 'notification', 'send'),
 ('5eed0000-0000-0000-0009-00000000001f', 'TRANSACTION_IMPORT_MANAGE', 'Import giao dịch Core Banking', 'transaction-import', 'manage'),
 ('5eed0000-0000-0000-0009-000000000020', 'QUALITY_FLAG_CREATE', 'Gắn cờ chất lượng kết quả đã duyệt', 'quality_flag', 'create'),
 ('5eed0000-0000-0000-0009-000000000021', 'QUALITY_FLAG_READ', 'Xem cờ chất lượng', 'quality_flag', 'read'),
 ('5eed0000-0000-0000-0009-000000000022', 'QUALITY_FLAG_REWORK', 'Yêu cầu nhân viên làm lại', 'quality_flag', 'rework'),
 ('5eed0000-0000-0000-0009-000000000023', 'QUALITY_FLAG_DISMISS', 'Bỏ qua cờ chất lượng', 'quality_flag', 'dismiss'),
 ('5eed0000-0000-0000-0009-000000000024', 'QA_SAMPLE_READ', 'Xem mẫu kiểm tra QA 5%', 'qa_sample', 'read'),
 ('5eed0000-0000-0000-0009-000000000025', 'QA_SAMPLE_DECIDE', 'Quyết định kết quả kiểm tra mẫu QA', 'qa_sample', 'decide'),
 ('5eed0000-0000-0000-0009-000000000026', 'DATA_IMPORT',         'Import dữ liệu',       'data_import',  'import'),
 ('5eed0000-0000-0000-0009-000000000027', 'RISK_EVENT_CREATE', 'Ghi sự kiện rủi ro', 'risk_event', 'create'),
 ('5eed0000-0000-0000-0009-000000000028', 'RISK_EVENT_READ', 'Xem sự kiện rủi ro', 'risk_event', 'read'),
 ('5eed0000-0000-0000-0009-000000000029', 'RISK_EVENT_CONFIRM', 'Xác nhận sự kiện rủi ro', 'risk_event', 'confirm'),
 ('5eed0000-0000-0000-0009-00000000002a', 'RISK_EVENT_DISMISS', 'Bác bỏ sự kiện rủi ro', 'risk_event', 'dismiss'),
 ('5eed0000-0000-0000-0009-00000000002b', 'RISK_EVENT_RESOLVE', 'Giải quyết sự kiện rủi ro', 'risk_event', 'resolve'),
 ('5eed0000-0000-0000-0009-00000000002c', 'RISK_EVENT_REVERSE', 'Gỡ điểm phạt sự kiện rủi ro', 'risk_event', 'reverse'),
 ('5eed0000-0000-0000-0009-00000000002d', 'SYSTEM_PARAMETER_VIEW',   'Xem tham số hệ thống',      'system_parameter', 'view'),
 ('5eed0000-0000-0000-0009-00000000002e', 'SYSTEM_PARAMETER_UPDATE', 'Cập nhật tham số hệ thống', 'system_parameter', 'update'),
 ('5eed0000-0000-0000-0009-000000000030', 'RECONCILIATION_READ', 'Xem đối soát giao dịch', 'reconciliation', 'read'),
 ('5eed0000-0000-0000-0009-000000000031', 'ROLE_UPDATE', 'Quản lý tài khoản và vai trò', 'role', 'update'),
 ('5eed0000-0000-0000-0009-000000000032', 'WORK_TYPE_MANAGE', 'Quản lý loại công việc', 'work-type', 'manage'),
 ('5eed0000-0000-0000-0009-000000000033', 'AI_REVIEW_FLAG_READ', 'Xem đoạn ghi âm cần nghe lại', 'ai_review_flag', 'read'),
 ('5eed0000-0000-0000-0009-000000000034', 'AI_REVIEW_FLAG_REVIEW', 'Xác nhận hoặc bỏ qua đoạn ghi âm cần nghe lại', 'ai_review_flag', 'review'),
 ('5eed0000-0000-0000-0009-000000000035', 'CALL_RECORDING_PLAY', 'Nghe ghi âm cuộc gọi', 'call_recording', 'play'),
 ('5eed0000-0000-0000-0009-000000000036', 'SERVICE_RATING_IMPORT_MANAGE', 'Import đánh giá dịch vụ', 'service_rating_import', 'manage'),
 ('5eed0000-0000-0000-0009-000000000037', 'CAMPAIGN_CONTACT',    'Cập nhật liên hệ khách hàng chiến dịch', 'campaign_customer', 'update'),
 ('5eed0000-0000-0000-0009-000000000038', 'QUEUE_COUNTER_OPERATE',   'Điều hành quầy cá nhân', 'queue_counter', 'operate'),
 ('5eed0000-0000-0000-0009-000000000039', 'QUEUE_COUNTER_SUPERVISE', 'Điều phối sảnh',         'queue_counter', 'supervise')
ON CONFLICT DO NOTHING;

-- ---------------------------------------------------------------------------
-- Standard permission matrix (docs/api/ROLE_PERMISSION_MATRIX_CONTRACT.md "Standard matrix").
-- One row per role and permission, scopes Own / Dept / Branch / All only. SYSTEM_ADMIN holds every permission at All
-- except the ones the business keeps out of its hands (DatabaseSeeder.SystemAdminExcludedPermissions).
-- Grants of the six roles that are not in this matrix, or have another scope, are removed, so every database ends up
-- with the same matrix. The migration StandardizeRolePermissionMatrix applies the same matrix to existing databases.
-- ---------------------------------------------------------------------------
CREATE TEMP TABLE standard_role_permission ON COMMIT DROP AS
SELECT m.role_code, m.permission_code, m.scope
FROM (VALUES
    -- Teller, Sales Officer: their own work, results, KPIs and evaluation.
    ('EMPLOYEE', 'WORK_READ', 'Own'), ('EMPLOYEE', 'WORK_UPDATE', 'Own'),
    ('EMPLOYEE', 'SUBMISSION_READ', 'Own'), ('EMPLOYEE', 'SUBMISSION_CREATE', 'Own'),
    ('EMPLOYEE', 'KPI_READ', 'All'), ('EMPLOYEE', 'EVALUATION_READ', 'Own'), ('EMPLOYEE', 'EMPLOYEE_READ', 'Own'),
    ('EMPLOYEE', 'HANDOVER_CREATE', 'Own'), ('EMPLOYEE', 'HANDOVER_RESPOND', 'Own'),
    ('EMPLOYEE', 'NOTIFICATION_READ', 'Own'), ('EMPLOYEE', 'CAMPAIGN_CONTACT', 'Own'), ('EMPLOYEE', 'QUEUE_COUNTER_OPERATE', 'Own'),

    -- Department head (Trưởng phòng Giao dịch / Kinh doanh): manages the department and runs a personal KPI (own work
    -- and results; a result they submit is verified by someone else, VerificationService rejects self-verification).
    ('DEPT_MANAGER', 'WORK_READ', 'Dept'), ('DEPT_MANAGER', 'WORK_CREATE', 'Dept'), ('DEPT_MANAGER', 'WORK_UPDATE', 'Dept'),
    ('DEPT_MANAGER', 'SUBMISSION_READ', 'Dept'), ('DEPT_MANAGER', 'SUBMISSION_CREATE', 'Own'), ('DEPT_MANAGER', 'VERIFICATION_DECIDE', 'Dept'),
    ('DEPT_MANAGER', 'KPI_READ', 'All'), ('DEPT_MANAGER', 'TARGET_MANAGE', 'Dept'), ('DEPT_MANAGER', 'OBJECTIVE_READ', 'Dept'),
    ('DEPT_MANAGER', 'EVALUATION_READ', 'Dept'), ('DEPT_MANAGER', 'EVALUATION_SUBMIT', 'Dept'),
    ('DEPT_MANAGER', 'EVALUATION_CALIBRATE', 'Dept'), ('DEPT_MANAGER', 'EVALUATION_CALCULATE', 'Dept'),
    ('DEPT_MANAGER', 'EMPLOYEE_READ', 'Dept'), ('DEPT_MANAGER', 'ORGANIZATION_READ', 'Dept'), ('DEPT_MANAGER', 'JOB_POSITION_MANAGE', 'Dept'),
    ('DEPT_MANAGER', 'CAMPAIGN_READ', 'Dept'), ('DEPT_MANAGER', 'CAMPAIGN_MANAGE', 'Dept'), ('DEPT_MANAGER', 'CAMPAIGN_CONTACT', 'Own'),
    ('DEPT_MANAGER', 'HANDOVER_CREATE', 'Own'), ('DEPT_MANAGER', 'HANDOVER_SET_SHARE', 'Own'),
    ('DEPT_MANAGER', 'HANDOVER_RESPOND', 'Own'), ('DEPT_MANAGER', 'HANDOVER_MANAGE', 'Own'),
    ('DEPT_MANAGER', 'NOTIFICATION_READ', 'Own'), ('DEPT_MANAGER', 'NOTIFICATION_SEND', 'Dept'),
    ('DEPT_MANAGER', 'QUALITY_FLAG_CREATE', 'Dept'), ('DEPT_MANAGER', 'QUALITY_FLAG_REWORK', 'Dept'),
    ('DEPT_MANAGER', 'RISK_EVENT_READ', 'Dept'), ('DEPT_MANAGER', 'RECONCILIATION_READ', 'Dept'),
    ('DEPT_MANAGER', 'QUEUE_COUNTER_SUPERVISE', 'Dept'),
    ('DEPT_MANAGER', 'TRANSACTION_IMPORT_MANAGE', 'All'), ('DEPT_MANAGER', 'SERVICE_RATING_IMPORT_MANAGE', 'All'),

    -- Branch Manager: the department head's management grants widened to Branch (no personal KPI), plus its own
    -- objectives, KPI requests / approvals, profile and multiplier approvals and period finalization.
    ('BRANCH_MANAGER', 'WORK_READ', 'Branch'), ('BRANCH_MANAGER', 'WORK_CREATE', 'Branch'), ('BRANCH_MANAGER', 'WORK_UPDATE', 'Branch'),
    ('BRANCH_MANAGER', 'SUBMISSION_READ', 'Branch'), ('BRANCH_MANAGER', 'VERIFICATION_DECIDE', 'Branch'),
    ('BRANCH_MANAGER', 'KPI_READ', 'All'), ('BRANCH_MANAGER', 'TARGET_MANAGE', 'Branch'), ('BRANCH_MANAGER', 'OBJECTIVE_READ', 'Branch'),
    ('BRANCH_MANAGER', 'EVALUATION_READ', 'Branch'), ('BRANCH_MANAGER', 'EVALUATION_SUBMIT', 'Branch'),
    ('BRANCH_MANAGER', 'EVALUATION_CALIBRATE', 'Branch'), ('BRANCH_MANAGER', 'EVALUATION_CALCULATE', 'Branch'),
    ('BRANCH_MANAGER', 'EMPLOYEE_READ', 'Branch'), ('BRANCH_MANAGER', 'ORGANIZATION_READ', 'Branch'), ('BRANCH_MANAGER', 'JOB_POSITION_MANAGE', 'Branch'),
    ('BRANCH_MANAGER', 'CAMPAIGN_READ', 'Branch'), ('BRANCH_MANAGER', 'CAMPAIGN_MANAGE', 'Branch'), ('BRANCH_MANAGER', 'CAMPAIGN_CONTACT', 'Own'),
    ('BRANCH_MANAGER', 'HANDOVER_CREATE', 'Own'), ('BRANCH_MANAGER', 'HANDOVER_SET_SHARE', 'Own'),
    ('BRANCH_MANAGER', 'HANDOVER_RESPOND', 'Own'), ('BRANCH_MANAGER', 'HANDOVER_MANAGE', 'Own'),
    ('BRANCH_MANAGER', 'NOTIFICATION_READ', 'Own'), ('BRANCH_MANAGER', 'NOTIFICATION_SEND', 'Branch'),
    ('BRANCH_MANAGER', 'QUALITY_FLAG_CREATE', 'Branch'), ('BRANCH_MANAGER', 'QUALITY_FLAG_REWORK', 'Branch'),
    ('BRANCH_MANAGER', 'RISK_EVENT_READ', 'Branch'), ('BRANCH_MANAGER', 'RECONCILIATION_READ', 'Branch'),
    ('BRANCH_MANAGER', 'QUEUE_COUNTER_SUPERVISE', 'Branch'),
    ('BRANCH_MANAGER', 'TRANSACTION_IMPORT_MANAGE', 'All'), ('BRANCH_MANAGER', 'SERVICE_RATING_IMPORT_MANAGE', 'All'),
    ('BRANCH_MANAGER', 'OBJECTIVE_MANAGE', 'All'), ('BRANCH_MANAGER', 'KPI_REQUEST', 'All'), ('BRANCH_MANAGER', 'KPI_APPROVE', 'All'),
    ('BRANCH_MANAGER', 'EVALUATION_PROFILE_APPROVE', 'All'), ('BRANCH_MANAGER', 'WORK_TYPE_APPROVE', 'All'),
    ('BRANCH_MANAGER', 'EVALUATION_FINALIZE', 'Branch'),

    -- HR Officer: read-only employees, organization and evaluation results.
    ('HR_OFFICER', 'EMPLOYEE_READ', 'All'), ('HR_OFFICER', 'ORGANIZATION_READ', 'All'), ('HR_OFFICER', 'EVALUATION_READ', 'All'),
    ('HR_OFFICER', 'NOTIFICATION_READ', 'Own'),

    -- QA / Inspector: quality control, risk events, reconciliation, AI call triage, imports.
    ('VERIFIER', 'SUBMISSION_READ', 'Dept'), ('VERIFIER', 'VERIFICATION_DECIDE', 'Dept'),
    ('VERIFIER', 'KPI_READ', 'All'), ('VERIFIER', 'EVALUATION_READ', 'Own'), ('VERIFIER', 'NOTIFICATION_READ', 'Own'),
    ('VERIFIER', 'QUALITY_FLAG_CREATE', 'All'), ('VERIFIER', 'QUALITY_FLAG_READ', 'All'),
    ('VERIFIER', 'QUALITY_FLAG_REWORK', 'All'), ('VERIFIER', 'QUALITY_FLAG_DISMISS', 'All'),
    ('VERIFIER', 'QA_SAMPLE_READ', 'All'), ('VERIFIER', 'QA_SAMPLE_DECIDE', 'All'),
    ('VERIFIER', 'RISK_EVENT_CREATE', 'All'), ('VERIFIER', 'RISK_EVENT_READ', 'All'), ('VERIFIER', 'RISK_EVENT_CONFIRM', 'All'),
    ('VERIFIER', 'RISK_EVENT_DISMISS', 'All'), ('VERIFIER', 'RISK_EVENT_RESOLVE', 'All'), ('VERIFIER', 'RISK_EVENT_REVERSE', 'All'),
    ('VERIFIER', 'RECONCILIATION_READ', 'All'),
    ('VERIFIER', 'AI_REVIEW_FLAG_READ', 'All'), ('VERIFIER', 'AI_REVIEW_FLAG_REVIEW', 'All'), ('VERIFIER', 'CALL_RECORDING_PLAY', 'All'),
    ('VERIFIER', 'TRANSACTION_IMPORT_MANAGE', 'All'), ('VERIFIER', 'SERVICE_RATING_IMPORT_MANAGE', 'All')
) AS m(role_code, permission_code, scope)
UNION ALL
SELECT 'SYSTEM_ADMIN', p.code, 'All'
FROM permission p
WHERE p.code NOT IN ('FULL_ACCESS', 'DEPARTMENT_MANAGE', 'EMPLOYEE_MANAGE', 'JOB_POSITION_MANAGE', 'WORK_TYPE_APPROVE');

DELETE FROM role_permission rp
USING role r, permission p
WHERE rp.role_id = r.id AND rp.permission_id = p.id
  AND r.code IN ('EMPLOYEE', 'DEPT_MANAGER', 'BRANCH_MANAGER', 'HR_OFFICER', 'VERIFIER', 'SYSTEM_ADMIN')
  AND NOT EXISTS (
      SELECT 1 FROM standard_role_permission s
      WHERE s.role_code = r.code AND s.permission_code = p.code AND s.scope = rp.scope);

INSERT INTO role_permission (role_id, permission_id, scope)
SELECT r.id, p.id, s.scope
FROM standard_role_permission s
JOIN role r ON r.code = s.role_code
JOIN permission p ON p.code = s.permission_code
ON CONFLICT DO NOTHING;

