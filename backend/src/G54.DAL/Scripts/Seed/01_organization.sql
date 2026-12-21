-- Multi-branch Sales seed: Phố Cổ (CN-HN) & Hoà Lạc (CN-HL), one Sales department per branch.
-- DatabaseSeeder runs all blocks in one transaction.
INSERT INTO department (id, code, name, description, parent_department_id, level_type) VALUES
 ('5eed0000-0000-0000-0001-000000000001', 'CN-HN', 'Phố Cổ', '15 Đào Duy Từ, P. Hoàn Kiếm', NULL, 'BRANCH'),
 ('5eed0000-0000-0000-0001-000000000002', 'CN-HN-TS', 'Phòng Kinh doanh Phố Cổ', 'Bộ phận Kinh doanh tại Phố Cổ', '5eed0000-0000-0000-0001-000000000001', 'DEPARTMENT'),
 ('5eed0000-0000-0000-0001-000000000020', 'CN-HL', 'Hoà Lạc', 'Khu Công nghệ cao Hoà Lạc, Thạch Thất', NULL, 'BRANCH'),
 ('5eed0000-0000-0000-0001-000000000021', 'CN-HL-TS', 'Phòng Kinh doanh Hoà Lạc', 'Bộ phận Kinh doanh tại Hoà Lạc', '5eed0000-0000-0000-0001-000000000020', 'DEPARTMENT')
ON CONFLICT DO NOTHING;
