-- Manual account-creation demo (acceptance only). Reseeding must not modify an account created by an admin.
INSERT INTO employee (id, employee_code, full_name, email, department_id, job_position_id, manager_id)
VALUES ('5eed0000-0000-0000-0007-0000000000f1', 'DEMO-F1-NO-ACCOUNT', 'Demo F1 Account',
        'demo.f1.account@progest.local', '5eed0000-0000-0000-0001-000000000004',
        '5eed0000-0000-0000-0006-000000000001', '5eed0000-0000-0000-0007-000000000004')
ON CONFLICT DO NOTHING;

UPDATE employee SET status = 'ACTIVE', updated_at = now()
WHERE employee_code = 'DEMO-F1-NO-ACCOUNT' AND status <> 'ACTIVE';
