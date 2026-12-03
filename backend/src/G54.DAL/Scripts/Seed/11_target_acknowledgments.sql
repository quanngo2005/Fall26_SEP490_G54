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
