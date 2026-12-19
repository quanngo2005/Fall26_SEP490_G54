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

