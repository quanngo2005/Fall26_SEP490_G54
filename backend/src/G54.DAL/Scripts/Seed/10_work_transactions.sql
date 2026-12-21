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
