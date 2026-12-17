-- Multi-branch Sales seed: Chi nhánh Phố Cổ (CN-HN) & Chi nhánh Hoà Lạc (CN-HL).
-- DatabaseSeeder runs all blocks in one transaction.
INSERT INTO department (id, code, name, description, parent_department_id, level_type) VALUES
 ('5eed0000-0000-0000-0001-000000000001', 'CN-HN', 'Chi nhánh Phố Cổ', '15 Đào Duy Từ, P. Hoàn Kiếm', NULL, 'BRANCH'),
 ('5eed0000-0000-0000-0001-000000000002', 'CN-HN-TS', 'Điểm giao dịch Trụ sở', 'Bộ phận Kinh doanh tại trụ sở Phố Cổ', '5eed0000-0000-0000-0001-000000000001', 'DEPARTMENT'),
 ('5eed0000-0000-0000-0001-000000000004', 'CN-HN-TS-T1', 'Team 1', NULL, '5eed0000-0000-0000-0001-000000000002', 'TEAM'),
 ('5eed0000-0000-0000-0001-000000000005', 'CN-HN-TS-T2', 'Team 2', NULL, '5eed0000-0000-0000-0001-000000000002', 'TEAM'),
 ('5eed0000-0000-0000-0001-000000000009', 'CN-HN-PGD-CB', 'PGD Cửa Bắc', 'Số 8 Cửa Bắc, P. Ba Đình', '5eed0000-0000-0000-0001-000000000001', 'DEPARTMENT'),
 ('5eed0000-0000-0000-0001-00000000000b', 'CN-HN-PGD-CB-T1', 'Team 1', NULL, '5eed0000-0000-0000-0001-000000000009', 'TEAM'),
 ('5eed0000-0000-0000-0001-00000000000c', 'CN-HN-PGD-CB-T2', 'Team 2', NULL, '5eed0000-0000-0000-0001-000000000009', 'TEAM'),
 ('5eed0000-0000-0000-0001-000000000008', 'CN-HN-PGD-CL', 'PGD Cổ Linh', 'Tổ 7, P. Long Biên', '5eed0000-0000-0000-0001-000000000001', 'DEPARTMENT'),
 ('5eed0000-0000-0000-0001-00000000000d', 'CN-HN-PGD-HD', 'PGD Hàng Đậu', 'Số 25B Phan Đình Phùng, P. Ba Đình', '5eed0000-0000-0000-0001-000000000001', 'DEPARTMENT'),
 ('5eed0000-0000-0000-0001-000000000020', 'CN-HL', 'Chi nhánh Hoà Lạc', 'Khu Công nghệ cao Hoà Lạc, Thạch Thất', NULL, 'BRANCH'),
 ('5eed0000-0000-0000-0001-000000000021', 'CN-HL-TS', 'Phòng Kinh doanh Hoà Lạc', 'Bộ phận Kinh doanh tại Chi nhánh Hoà Lạc', '5eed0000-0000-0000-0001-000000000020', 'DEPARTMENT'),
 ('5eed0000-0000-0000-0001-000000000022', 'CN-HL-PGD-ST', 'PGD Sơn Tây', 'Số 12 Phùng Khắc Khoan, TX. Sơn Tây', '5eed0000-0000-0000-0001-000000000020', 'DEPARTMENT')
ON CONFLICT DO NOTHING;

-- Ranking ceilings sized to the numbered Sales roster in each department and team.
INSERT INTO ranking_slot_quota (id, department_id, tier_code, headcount, created_at, is_deleted)
SELECT md5('evaluation-demo-slot-' || d.slot_key || '-' || t.code)::uuid,
       d.id::uuid, t.code, t.headcount, now(), FALSE
FROM (VALUES
 ('5eed0000-0000-0000-0001-000000000002', 'KD', 1, 2, 2, 3, 3),
 ('5eed0000-0000-0000-0001-000000000004', 'KD-N1', 1, 1, 1, 1, 1),
 ('5eed0000-0000-0000-0001-000000000005', 'CN-HN-TS-T2', 1, 1, 1, 1, 1),
 ('5eed0000-0000-0000-0001-000000000009', 'CN-HN-PGD-CB', 1, 1, 1, 2, 3),
 ('5eed0000-0000-0000-0001-00000000000b', 'CN-HN-PGD-CB-T1', 1, 1, 1, 1, 0),
 ('5eed0000-0000-0000-0001-00000000000c', 'CN-HN-PGD-CB-T2', 1, 1, 1, 1, 0),
 ('5eed0000-0000-0000-0001-000000000008', 'CN-HN-PGD-CL', 1, 1, 1, 1, 0),
 ('5eed0000-0000-0000-0001-00000000000d', 'CN-HN-PGD-HD', 1, 1, 1, 1, 0),
 ('5eed0000-0000-0000-0001-000000000021', 'CN-HL-TS', 1, 1, 1, 1, 0),
 ('5eed0000-0000-0000-0001-000000000022', 'CN-HL-PGD-ST', 1, 1, 1, 1, 0)
) d(id, slot_key, a1, a2, a3, b, c)
CROSS JOIN LATERAL (VALUES ('A1', d.a1), ('A2', d.a2), ('A3', d.a3), ('B', d.b), ('C', d.c)) t(code, headcount)
ON CONFLICT DO NOTHING;
