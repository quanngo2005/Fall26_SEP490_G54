-- ===== Transaction reconciliation (formerly 10_work_transactions.sql) =====
-- Reconcile examples at the head office and PGD Cổ Linh: two matches, two mismatches and an unimported code.
CREATE TEMP TABLE seed_reconcile_unit ON COMMIT DROP AS
SELECT v.suffix, v.id_offset, assignee.id AS assignee_id, assignee.manager_id,
       assignee.employee_code, colleague.id AS colleague_id, verifier.id AS verifier_id
FROM (VALUES ('', 0, 'NV004', 'NV005', 'NV014'), ('-CL', 10, 'NV003', 'NV020', 'NV022'))
     v(suffix, id_offset, assignee_code, colleague_code, verifier_code)
JOIN employee assignee ON assignee.employee_code = v.assignee_code
JOIN employee colleague ON colleague.employee_code = v.colleague_code
JOIN employee verifier ON verifier.employee_code = v.verifier_code;

INSERT INTO import_batch (id, file_name, total_rows, imported_rows, duplicate_rows, error_rows, imported_by, imported_at)
SELECT ('5eed0000-0000-0000-0040-' || lpad(to_hex(id_offset + 1), 12, '0'))::uuid,
       'demo-transactions' || suffix || '.xlsx', 4, 4, 0, 0, verifier_id,
       TIMESTAMPTZ '2026-11-03 09:00:00+07'
FROM seed_reconcile_unit
ON CONFLICT DO NOTHING;

INSERT INTO imported_transaction (id, import_batch_id, transaction_code, employee_id, product_code, transaction_date, amount)
SELECT ('5eed0000-0000-0000-0041-' || lpad(to_hex(b.id_offset + t.row_no), 12, '0'))::uuid,
       ('5eed0000-0000-0000-0040-' || lpad(to_hex(b.id_offset + 1), 12, '0'))::uuid,
       t.code || b.suffix, CASE WHEN t.same_employee THEN b.assignee_id ELSE b.colleague_id END,
       t.product, DATE '2026-11-02', t.amount
FROM seed_reconcile_unit b
CROSS JOIN (VALUES
    (1, 'TX-DEMO-001', TRUE,  'TD_CLASSIC', 1500000),
    (2, 'TX-DEMO-002', TRUE,  'TD_GOLD',    2000000),
    (3, 'TX-DEMO-003', FALSE, 'TD_CLASSIC', 1000000),
    (4, 'TX-DEMO-004', TRUE,  'TD_CLASSIC', 3000000)
) t(row_no, code, same_employee, product, amount)
ON CONFLICT DO NOTHING;

-- Fixed assignment time (the transaction day) so two fresh databases are identical (N-02).
INSERT INTO work (id, work_type_id, assignee_employee_id, created_by, code, title, status, assigned_at)
SELECT ('5eed0000-0000-0000-0042-' || lpad(to_hex(b.id_offset + w.row_no), 12, '0'))::uuid,
       '5eed0000-0000-0000-000c-000000000005', b.assignee_id, b.manager_id,
       w.code || b.suffix, w.title, w.status::work_status, TIMESTAMPTZ '2026-11-02 08:30:00+07'
FROM seed_reconcile_unit b
CROSS JOIN (VALUES
    (1, 'W-DEMO-TX-MATCHED',    'Thẻ Classic đã khớp giao dịch',  'DONE'),
    (2, 'W-DEMO-TX-NOTMATCHED', 'Thẻ Classic có giao dịch lệch', 'SUBMITTED'),
    (3, 'W-DEMO-TX-INREVIEW',   'Thẻ Classic chờ nhập giao dịch', 'SUBMITTED')
) w(row_no, code, title, status)
ON CONFLICT DO NOTHING;

INSERT INTO work_transaction (id, work_id, transaction_code, status, reason, imported_transaction_id, created_at, updated_at)
SELECT ('5eed0000-0000-0000-0043-' || lpad(to_hex(b.id_offset + x.row_no), 12, '0'))::uuid,
       ('5eed0000-0000-0000-0042-' || lpad(to_hex(b.id_offset + x.work_no), 12, '0'))::uuid,
       x.code || b.suffix, x.status, x.reason, it.id, TIMESTAMPTZ '2026-11-03 09:00:00+07', TIMESTAMPTZ '2026-11-03 09:00:00+07'
FROM seed_reconcile_unit b
CROSS JOIN (VALUES
    (1, 1, 'TX-DEMO-001',     'MATCHED',     NULL),
    (2, 1, 'TX-DEMO-004',     'MATCHED',     NULL),
    (3, 2, 'TX-DEMO-002',     'NOT_MATCHED', 'PRODUCT_MISMATCH'),
    (4, 2, 'TX-DEMO-003',     'NOT_MATCHED', 'EMPLOYEE_MISMATCH'),
    (5, 3, 'TX-DEMO-PENDING', 'IN_REVIEW',   NULL)
) x(row_no, work_no, code, status, reason)
LEFT JOIN imported_transaction it ON x.status = 'MATCHED' AND it.transaction_code = x.code || b.suffix
ON CONFLICT DO NOTHING;

-- ===== Target acknowledgments (formerly 11_target_acknowledgments.sql) =====
-- Head-office examples for employee acknowledgment and feedback.
INSERT INTO employee_target_ack (id, employee_id, year, status, confirmed_at)
SELECT md5('seed-2026-ack-' || e.employee_code)::uuid, e.id, 2026, v.status,
       CASE WHEN v.status IN ('CONFIRMED', 'RECONFIRM')
            THEN TIMESTAMPTZ '2026-01-12 09:00:00+07' END
FROM (VALUES ('NV008', 'PENDING'), ('NV009', 'CONFIRMED'), ('NV010', 'RECONFIRM')) v(employee_code, status)
JOIN employee e ON e.employee_code = v.employee_code
ON CONFLICT DO NOTHING;

INSERT INTO target_change_log (id, actor_id, action, tier, kpi_definition_id, unit, period, old_value, new_value,
    basis, employee_id, department_id, year, occurred_at)
SELECT md5('seed-2026-changelog-nv010-term-dep')::uuid, e.manager_id, 'ADJUST', 3, k.id, k.unit, 'YEAR',
       round(t.target_value * 0.95), t.target_value, 'MANUAL', e.id, team.parent_department_id, 2026,
       TIMESTAMPTZ '2026-06-15 10:30:00+07'
FROM employee e
JOIN department team ON team.id = e.department_id
JOIN target_assignment t ON t.id = md5('seed-sales-target:NV010:KPI_TERM_DEP:2026')::uuid
JOIN kpi_definition k ON k.id = t.kpi_definition_id
WHERE e.employee_code = 'NV010'
ON CONFLICT DO NOTHING;

-- Other employees' quarter targets have no feedback so they remain NOT_VIEWED.
INSERT INTO target_assignment_feedback (id, target_assignment_id, employee_id, type, comment, created_at)
SELECT md5('seed-sales-feedback:' || t.id)::uuid, t.id, t.employee_id,
       v.type::target_assignment_feedback_type, v.comment, v.created_at::timestamptz
FROM (VALUES
    ('NV004', '2026-Q4', 'CONFIRM', NULL, '2026-10-02 09:00:00+07'),
    ('NV005', '2026-Q4', 'COMMENT', 'Tháng 11 tôi nghỉ phép 5 ngày, xin xem lại chỉ tiêu quý 4.', '2026-10-02 10:00:00+07'),
    ('NV012', '2026', 'COMMENT', 'Đề nghị chia lại chỉ tiêu theo số ngày đi làm thực tế.', '2026-01-12 11:00:00+07')
) v(employee_code, period_code, type, comment, created_at)
JOIN target_assignment t ON t.id = md5('seed-sales-target:' || v.employee_code || ':KPI_TERM_DEP:' || v.period_code)::uuid
ON CONFLICT DO NOTHING;

INSERT INTO target_assignment_feedback (id, target_assignment_id, employee_id, type, comment, proposed_q4,
    reply, replied_by, replied_at, created_at)
SELECT md5('seed-2026-feedback-nv008')::uuid, t.id, t.employee_id, 'COMMENT',
       'Đề xuất tăng chỉ tiêu quý 4 do nhu cầu khách hàng tăng.', q4.target_value + 100000000,
       'Đã ghi nhận, sẽ xem xét ở kỳ điều chỉnh giữa năm.', e.manager_id,
       TIMESTAMPTZ '2026-01-13 14:00:00+07', TIMESTAMPTZ '2026-01-12 10:00:00+07'
FROM target_assignment t
JOIN employee e ON e.id = t.employee_id
JOIN target_assignment q4 ON q4.id = md5('seed-sales-target:NV008:KPI_TERM_DEP:2026-Q4')::uuid
WHERE t.id = md5('seed-sales-target:NV008:KPI_TERM_DEP:2026')::uuid
ON CONFLICT DO NOTHING;

-- ===== Notifications (formerly 12_notifications_performance_history.sql) =====
-- GB-914 demo inbox: unread/read, severity filters, and links to seeded records across CN-HN.
INSERT INTO notification (id, recipient_employee_id, sender_employee_id, type, severity, title, body, related_type, related_id, created_at, read_at)
SELECT ('5eed0000-0000-0000-0050-' || lpad(to_hex(n.row_no), 12, '0'))::uuid,
       rec.id, snd.id, n.type, n.severity, n.title, n.body, n.related_type,
       COALESCE(w.id, ep.id, n.batch_id::uuid), now() - n.age, CASE WHEN n.is_read THEN now() - n.age / 2 END
FROM (VALUES
    (1, 'NV012', 'NV011', 'ANNOUNCEMENT', 'IMPORTANT', 'Họp triển khai chỉ tiêu Quý 4/2026', 'Điểm giao dịch Trụ sở họp lúc 08:30 sáng mai để rà soát tiến độ.', NULL, NULL, NULL, interval '15 minutes', FALSE),
    (3, 'NV012', 'NV011', 'WORK_ASSIGNED', 'NORMAL', 'Bạn được giao công việc mới', 'Mở thẻ Gold cho khách hàng tại Trụ sở trước ngày 31/12/2026.', 'WORK', 'W-2026-0007', NULL, interval '5 hours', FALSE),
    (5, 'NV004', NULL, 'TRANSACTION_MISMATCH', 'IMPORTANT', 'Mã giao dịch đối soát không khớp', 'TX-DEMO-002 lệch sản phẩm, TX-DEMO-003 lệch nhân viên.', 'WORK', 'W-DEMO-TX-NOTMATCHED', NULL, interval '30 minutes', FALSE),
    (6, 'NV003', 'NV015', 'ANNOUNCEMENT', 'NORMAL', 'Rà soát mã giao dịch thẻ tại PGD Cổ Linh', 'Kiểm tra các mã giao dịch Không khớp trước khi khóa sổ.', 'WORK', 'W-DEMO-TX-NOTMATCHED-CL', NULL, interval '4 hours', FALSE),
    (8, 'NV011', 'NV001', 'ANNOUNCEMENT', 'IMPORTANT', 'Rà soát hiệu chuẩn cấp phòng', 'Hoàn tất chấm điểm và gửi bảng hiệu chuẩn Trụ sở về chi nhánh.', NULL, NULL, NULL, interval '3 hours', FALSE),
    (9, 'NV011', 'NV004', 'SUBMISSION_SUBMITTED', 'NORMAL', 'Hồ sơ kết quả chờ thẩm định', 'Lê Minh Châu đã nộp kết quả phát hành thẻ Classic tháng 11.', 'WORK', 'EVL-PENDING-2026-11-NV004', NULL, interval '1 day', TRUE),
    (10, 'NV001', 'NV011', 'CALIBRATION_SUBMITTED', 'IMPORTANT', 'Bảng hiệu chuẩn chờ phê duyệt', 'Điểm giao dịch Trụ sở đã gửi bảng hiệu chuẩn tháng 10.', 'EVALUATION_PERIOD', '2026-10', NULL, interval '1 hour', FALSE),
    (11, 'NV001', NULL, 'WORK_OVERDUE', 'NORMAL', 'Cảnh báo công việc quá hạn', 'Một số công việc của Chi nhánh Hà Nội đã vượt hạn xử lý. Kiểm tra trên bảng điều hành.', NULL, NULL, NULL, interval '6 hours', TRUE),
    (12, 'NV022', NULL, 'IMPORT_COMPLETED_WITH_ERRORS', 'IMPORTANT', 'Cảnh báo đối soát Core Banking', 'Lô demo-transactions-CL.xlsx có giao dịch lệch sản phẩm hoặc nhân viên khi đối soát.', 'IMPORT_BATCH', NULL, '5eed0000-0000-0000-0040-00000000000b', interval '25 minutes', FALSE),
    (14, 'NV013', NULL, 'SYSTEM_ALERT', 'IMPORTANT', 'Cảnh báo đăng nhập sai nhiều lần', 'Hệ thống đã tạm khóa tài khoản vượt ngưỡng đăng nhập sai.', NULL, NULL, NULL, interval '2 days', TRUE)
) n(row_no, recipient_code, sender_code, type, severity, title, body, related_type, related_code, batch_id, age, is_read)
JOIN employee rec ON rec.employee_code = n.recipient_code
LEFT JOIN employee snd ON snd.employee_code = n.sender_code
LEFT JOIN work w ON n.related_type = 'WORK' AND w.code = n.related_code
LEFT JOIN evaluation_period ep ON n.related_type = 'EVALUATION_PERIOD' AND ep.code = n.related_code
ON CONFLICT DO NOTHING;
