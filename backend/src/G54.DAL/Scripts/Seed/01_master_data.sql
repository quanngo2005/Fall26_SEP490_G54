-- ===== Organization (formerly 01_organization.sql) =====
-- Multi-branch Sales seed: Chi nhánh Hà Nội (CN-HN) & Chi nhánh Hoà Lạc (CN-HL).
-- DatabaseSeeder runs all blocks in one transaction.
INSERT INTO department (id, code, name, description, parent_department_id, level_type) VALUES
 ('5eed0000-0000-0000-0001-000000000001', 'CN-HN', 'Chi nhánh Hà Nội', '15 Đào Duy Từ, P. Hoàn Kiếm', NULL, 'BRANCH'),
 ('5eed0000-0000-0000-0001-000000000002', 'CN-HN-TS', 'Điểm giao dịch Trụ sở', 'Bộ phận Kinh doanh tại trụ sở chi nhánh', '5eed0000-0000-0000-0001-000000000001', 'DEPARTMENT'),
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

-- A database seeded before 25/12/2026 still has the old branch name.
UPDATE department SET name = 'Chi nhánh Hà Nội' WHERE code = 'CN-HN' AND name = 'Chi nhánh Phố Cổ';
UPDATE department SET description = 'Bộ phận Kinh doanh tại trụ sở chi nhánh'
WHERE code = 'CN-HN-TS' AND description = 'Bộ phận Kinh doanh tại trụ sở Phố Cổ';

-- ===== KPI catalog (formerly 02_kpi_catalog.sql) =====
-- Sales KPI catalog (MULTI_BRANCH_SALES_RESEED_PLAN.md §2a).
INSERT INTO kpi_group (id, code, name, description) VALUES
 ('5eed0000-0000-0000-0003-00000000000a', 'SALES', 'Kinh doanh', 'Chỉ tiêu tài chính, khách hàng và sản phẩm'),
 ('5eed0000-0000-0000-0003-00000000000b', 'SERVICE_QUALITY', 'Chất lượng dịch vụ', 'Trải nghiệm và hài lòng khách hàng'),
 ('5eed0000-0000-0000-0003-00000000000c', 'COMPLIANCE', 'Tuân thủ', 'Tuân thủ quy trình, quy định')
ON CONFLICT DO NOTHING;

INSERT INTO kpi_definition (id, kpi_group_id, code, name, description, unit, aggregation_type, direction) VALUES
 ('5eed0000-0000-0000-0005-000000000101', '5eed0000-0000-0000-0003-00000000000a', 'KPI_NFI', 'Thu nhập thuần từ dịch vụ (NFI)', 'Tổng phí dịch vụ thu được trong kỳ (từ file giao dịch)', 'VND', 'SUM', 'HIGHER_BETTER'),
 ('5eed0000-0000-0000-0005-000000000102', '5eed0000-0000-0000-0003-00000000000a', 'KPI_FEE_CARD', 'Thu phí dịch vụ thẻ', 'Phí phát hành, thường niên, giao dịch thẻ', 'VND', 'SUM', 'HIGHER_BETTER'),
 ('5eed0000-0000-0000-0005-000000000104', '5eed0000-0000-0000-0003-00000000000a', 'KPI_INSURANCE', 'Thu phí bảo hiểm (bancassurance)', 'Hoa hồng hợp đồng bảo hiểm đã xác minh', 'VND', 'SUM', 'HIGHER_BETTER'),
 ('5eed0000-0000-0000-0005-000000000106', '5eed0000-0000-0000-0003-00000000000a', 'KPI_CASA', 'CASA tăng ròng', 'Số dư tiền gửi không kỳ hạn cuối kỳ - đầu kỳ', 'VND', 'SUM', 'HIGHER_BETTER'),
 ('5eed0000-0000-0000-0005-000000000108', '5eed0000-0000-0000-0003-00000000000a', 'KPI_TERM_DEP', 'Tiền gửi có kỳ hạn mở mới', 'Tổng giá trị sổ tiết kiệm/HĐTG mở mới', 'VND', 'SUM', 'HIGHER_BETTER'),
 ('5eed0000-0000-0000-0005-000000000109', '5eed0000-0000-0000-0003-00000000000a', 'KPI_ACC_OPEN', 'Số tài khoản thanh toán mở mới', 'Tài khoản mở mới có giao dịch phát sinh trong 30 ngày', 'TK', 'SUM', 'HIGHER_BETTER'),
 ('5eed0000-0000-0000-0005-00000000010a', '5eed0000-0000-0000-0003-00000000000a', 'KPI_NEW_CUST', 'Khách hàng mới', 'KH cá nhân mới có mã CIF mở trong kỳ', 'KH', 'SUM', 'HIGHER_BETTER'),
 ('5eed0000-0000-0000-0005-00000000010c', '5eed0000-0000-0000-0003-00000000000a', 'KPI_ACTIVE_CUST', 'Khách hàng hoạt động (active)', 'KH có >= 1 giao dịch trong 90 ngày, cuối kỳ', 'KH', 'NO_AGGREGATION', 'HIGHER_BETTER'),
 ('5eed0000-0000-0000-0005-00000000010d', '5eed0000-0000-0000-0003-00000000000a', 'KPI_CROSS_SELL', 'Số sản phẩm bình quân / KH', 'Tổng sản phẩm đang dùng / số KH active', 'SP/KH', 'AVG', 'HIGHER_BETTER'),
 ('5eed0000-0000-0000-0005-00000000010e', '5eed0000-0000-0000-0003-00000000000a', 'KPI_CHURN', 'Tỷ lệ KH rời bỏ', 'KH đóng toàn bộ tài khoản / KH đầu kỳ', '%', 'AVG', 'LOWER_BETTER'),
 ('5eed0000-0000-0000-0005-00000000010f', '5eed0000-0000-0000-0003-00000000000a', 'KPI_CARD_DEBIT', 'Thẻ ghi nợ phát hành', 'Thẻ debit đã kích hoạt', 'thẻ', 'SUM', 'HIGHER_BETTER'),
 ('5eed0000-0000-0000-0005-000000000110', '5eed0000-0000-0000-0003-00000000000a', 'KPI_CARD_CREDIT', 'Thẻ tín dụng phát hành', 'Thẻ tín dụng phát hành, quy đổi theo hệ số hạng thẻ', 'thẻ', 'SUM', 'HIGHER_BETTER'),
 ('5eed0000-0000-0000-0005-000000000111', '5eed0000-0000-0000-0003-00000000000a', 'KPI_EBANK_ACTIVE', 'Kích hoạt eBanking', 'KH đăng nhập eBanking lần đầu', 'KH', 'SUM', 'HIGHER_BETTER'),
 ('5eed0000-0000-0000-0005-000000000112', '5eed0000-0000-0000-0003-00000000000a', 'KPI_INSURANCE_CNT', 'Hợp đồng bảo hiểm bán mới', 'HĐ bảo hiểm đã phát hành', 'HĐ', 'SUM', 'HIGHER_BETTER'),
 ('5eed0000-0000-0000-0005-000000000113', '5eed0000-0000-0000-0003-00000000000a', 'KPI_AUTO_SAVING', 'Đăng ký dịch vụ sinh lời tự động', 'KH đăng ký tính năng sinh lời tự động', 'KH', 'SUM', 'HIGHER_BETTER'),
 ('5eed0000-0000-0000-0005-000000000114', '5eed0000-0000-0000-0003-00000000000b', 'KPI_CSAT', 'Điểm hài lòng bình quân', 'Bình quân điểm khảo sát sau giao dịch', 'điểm/5', 'AVG', 'HIGHER_BETTER'),
 ('5eed0000-0000-0000-0005-000000000115', '5eed0000-0000-0000-0003-00000000000b', 'KPI_1STAR_RATE', 'Tỷ lệ đánh giá 1 sao', 'Số đánh giá 1 sao / tổng đánh giá', '%', 'AVG', 'LOWER_BETTER'),
 ('5eed0000-0000-0000-0005-00000000011b', '5eed0000-0000-0000-0003-00000000000c', 'KPI_RISK_SEVERE', 'Sự kiện rủi ro nghiêm trọng', 'RiskEvent mức nghiêm trọng do QA ghi nhận', 'vụ', 'SUM', 'LOWER_BETTER'),
 ('5eed0000-0000-0000-0005-00000000011c', '5eed0000-0000-0000-0003-00000000000c', 'KPI_TRAINING', 'Hoàn thành đào tạo bắt buộc', 'Nhân viên hoàn thành khoá AML/tuân thủ', '%', 'AVG', 'HIGHER_BETTER'),
 ('5eed0000-0000-0000-0005-00000000011d', '5eed0000-0000-0000-0003-00000000000a', 'KPI_LOAN_DISB', 'Giải ngân từ khách hàng do Sales giới thiệu', 'Giải ngân từ KH do Sales giới thiệu (qua file đối soát)', 'VND', 'SUM', 'HIGHER_BETTER'),
 ('5eed0000-0000-0000-0005-00000000011e', '5eed0000-0000-0000-0003-00000000000a', 'KPI_FX_FEE', 'Thu phí kinh doanh ngoại hối', 'Phí mua bán và chuyển đổi ngoại tệ', 'VND', 'SUM', 'HIGHER_BETTER'),
 ('5eed0000-0000-0000-0005-000000000122', '5eed0000-0000-0000-0003-00000000000a', 'KPI_CARD_ACTIVE', 'Tỷ lệ thẻ kích hoạt', 'Kích hoạt thẻ trên app, chặn mở thẻ ảo', '%', 'RATIO', 'HIGHER_BETTER'),
 ('5eed0000-0000-0000-0005-000000000123', '5eed0000-0000-0000-0003-00000000000a', 'KPI_QR', 'Mở QR thanh toán', 'QR nhận tiền cho hộ kinh doanh', 'QR', 'SUM', 'HIGHER_BETTER'),
 ('5eed0000-0000-0000-0005-000000000124', '5eed0000-0000-0000-0003-00000000000a', 'KPI_LEAD_CONV', 'Tỷ lệ chuyển đổi lead', 'Lead chiến dịch (campaign customers)', '%', 'RATIO', 'HIGHER_BETTER'),
 ('5eed0000-0000-0000-0005-000000000125', '5eed0000-0000-0000-0003-00000000000b', 'KPI_COMPLAINT', 'Khiếu nại hợp lệ', 'Risk event do QA ghi nhận', 'vụ', 'SUM', 'LOWER_BETTER'),
 ('5eed0000-0000-0000-0005-000000000126', '5eed0000-0000-0000-0003-00000000000c', 'KPI_DOC_COMPLIANCE', 'Hồ sơ đúng quy trình', 'Hồ sơ mở TK / phát hành thẻ đủ KYC', '%', 'RATIO', 'HIGHER_BETTER')
ON CONFLICT DO NOTHING;

-- KPI Phase 2 contract §10: CASA is the signed net-movement SUM (T05). The migration sets this flag only on a
-- database that already had the KPI, so the catalog sets it too; every other KPI keeps the FALSE default.
UPDATE kpi_definition SET allows_negative_actual = TRUE
WHERE code = 'KPI_CASA' AND aggregation_type = 'SUM' AND NOT allows_negative_actual;

-- KPI Phase 3 seed contract §4 (P3D-01/02): referral disbursement needs an active credit dossier. The migration sets the
-- flag only where the KPI already existed, so the catalog sets it too; no other KPI gets it.
UPDATE kpi_definition SET requires_credit_approval = TRUE
WHERE code = 'KPI_LOAN_DISB' AND NOT requires_credit_approval;

-- Customer schema contract §5 (P3D-06/07): NEW_CUST is credited from verified CIF events only, not from Work,
-- transaction or appeal paths. Set here too because the migration runs before the catalog exists on a fresh database.
UPDATE kpi_definition SET credited_from_cif_event = TRUE
WHERE code = 'KPI_NEW_CUST' AND NOT credited_from_cif_event;

-- How each KPI is calculated, shown in the year-target template. A formula entered on the KPI screen is kept.
UPDATE kpi_definition k
SET formula = v.formula
FROM (VALUES
    ('KPI_DOC_COMPLIANCE', 'Hồ sơ đủ KYC ÷ Tổng hồ sơ × 100'),
    ('KPI_RISK_SEVERE', 'Tổng số sự kiện rủi ro nghiêm trọng trong năm'),
    ('KPI_TRAINING', 'NV hoàn thành khoá ÷ Tổng NV × 100, trung bình các tháng'),
    ('KPI_ACC_OPEN', 'Tổng TK mở mới có giao dịch trong 30 ngày'),
    ('KPI_ACTIVE_CUST', 'Số KH có ít nhất 1 giao dịch trong 90 ngày'),
    ('KPI_AUTO_SAVING', 'Tổng KH đăng ký trong năm'),
    ('KPI_CARD_ACTIVE', 'Thẻ đã kích hoạt ÷ Thẻ đã phát hành × 100'),
    ('KPI_CARD_CREDIT', 'Tổng (số thẻ × hệ số hạng thẻ)'),
    ('KPI_CARD_DEBIT', 'Tổng thẻ ghi nợ đã kích hoạt'),
    ('KPI_CASA', 'Số dư không kỳ hạn cuối kỳ − đầu kỳ'),
    ('KPI_CHURN', 'KH đóng hết TK ÷ KH đầu kỳ × 100, trung bình các tháng'),
    ('KPI_CROSS_SELL', 'Sản phẩm đang dùng ÷ KH hoạt động, trung bình các tháng'),
    ('KPI_EBANK_ACTIVE', 'Tổng KH đăng nhập eBanking lần đầu'),
    ('KPI_FEE_CARD', 'Phí phát hành + thường niên + giao dịch thẻ'),
    ('KPI_FX_FEE', 'Tổng phí mua bán và chuyển đổi ngoại tệ'),
    ('KPI_INSURANCE', 'Tổng hoa hồng hợp đồng đã xác minh'),
    ('KPI_INSURANCE_CNT', 'Tổng hợp đồng bảo hiểm đã phát hành'),
    ('KPI_LEAD_CONV', 'Lead thành khách hàng ÷ Tổng lead × 100'),
    ('KPI_LOAN_DISB', 'Tổng tiền giải ngân từ KH do Sales giới thiệu'),
    ('KPI_NEW_CUST', 'Tổng KH cá nhân mới mở mã CIF'),
    ('KPI_NFI', 'Tổng phí dịch vụ thu được'),
    ('KPI_QR', 'Tổng QR nhận tiền mở cho hộ kinh doanh'),
    ('KPI_TERM_DEP', 'Tổng giá trị sổ tiết kiệm mở mới'),
    ('KPI_1STAR_RATE', 'Đánh giá 1 sao ÷ Tổng đánh giá × 100, trung bình các tháng'),
    ('KPI_COMPLAINT', 'Tổng khiếu nại hợp lệ trong năm'),
    ('KPI_CSAT', 'Tổng điểm khảo sát ÷ Số lượt khảo sát, trung bình các tháng')) AS v(code, formula)
WHERE k.code = v.code AND k.formula IS NULL;

-- Internal notes that older seeds left in the descriptions.
UPDATE kpi_definition
SET description = regexp_replace(description, '( \((BR-[^)]*|thay TUAN_THU)\)|; bỏ HANDOVER khỏi định nghĩa)$', '')
WHERE description ~ '( \((BR-[^)]*|thay TUAN_THU)\)|; bỏ HANDOVER khỏi định nghĩa)$';

-- Point-based scoring: volume KPIs (SUM, higher is better) score transaction points against the baseline; points above
-- 110% of the baseline are cut and flag the incentive. Quality and ratio KPIs earn the standard points.
UPDATE kpi_definition
SET allow_incentive = TRUE,
    max_achievement_percent = COALESCE(max_achievement_percent, 110)
WHERE aggregation_type = 'SUM' AND direction = 'HIGHER_BETTER'
  AND code IN ('KPI_NFI', 'KPI_FEE_CARD', 'KPI_INSURANCE', 'KPI_CASA', 'KPI_TERM_DEP', 'KPI_ACC_OPEN', 'KPI_NEW_CUST',
               'KPI_CARD_DEBIT', 'KPI_CARD_CREDIT', 'KPI_EBANK_ACTIVE', 'KPI_INSURANCE_CNT', 'KPI_AUTO_SAVING',
               'KPI_LOAN_DISB', 'KPI_FX_FEE', 'KPI_QR');
-- Points per unit: a counted KPI earns the listed points per item (a work type multiplier then adjusts it, e.g. a VIP
-- account 1.2x); an amount KPI earns 1 point per million VND.
UPDATE kpi_definition k
SET points_per_unit = v.points
FROM (VALUES ('KPI_ACC_OPEN', 30), ('KPI_NEW_CUST', 40), ('KPI_CARD_DEBIT', 20), ('KPI_CARD_CREDIT', 50),
             ('KPI_EBANK_ACTIVE', 15), ('KPI_INSURANCE_CNT', 40), ('KPI_AUTO_SAVING', 15), ('KPI_QR', 10)) AS v(code, points)
WHERE k.code = v.code;

-- Conversion basis: an amount KPI (reported in VND) credits the imported amount and earns points_per_unit for every
-- unit_size VND (1,000,000); a counted KPI credits 1 per transaction (unit_size 1).
UPDATE kpi_definition
SET conversion_basis = 'AMOUNT', unit_size = 1000000
WHERE trim(unit) = 'VND';

-- Both KPIs are measured from the imported customer service ratings, not from Core Banking transactions.
UPDATE kpi_definition SET data_source = 'SERVICE_RATING'
WHERE code IN ('KPI_CSAT', 'KPI_1STAR_RATE') AND data_source <> 'SERVICE_RATING';

-- ===== Positions, evaluation profiles and employees (formerly 03_positions_profiles_employees.sql) =====
-- Sales staff, department and branch heads, and support positions.
INSERT INTO job_position (id, code, title, description) VALUES
 ('5eed0000-0000-0000-0006-000000000001', 'SALES',  'RM Khách hàng cá nhân', 'Bán hàng, phát triển khách hàng'),
 ('5eed0000-0000-0000-0006-000000000004', 'BRANCH_MANAGER', 'Giám đốc chi nhánh',    'Quản lý chi nhánh'),
 ('5eed0000-0000-0000-0006-000000000005', 'QA',              'Kiểm soát chất lượng', 'Kiểm soát chất lượng dịch vụ'),
 ('5eed0000-0000-0000-0006-000000000007', 'SYS_ADMIN',       'Quản trị hệ thống',    'Quản trị hệ thống'),
 ('5eed0000-0000-0000-0006-000000000009', 'SALES_MANAGER',  'Trưởng bộ phận Kinh doanh', 'Quản lý phòng kinh doanh và chạy KPI cá nhân'),
 ('5eed0000-0000-0000-0006-00000000000a', 'PGD_DIRECTOR', 'Giám đốc PGD', 'Quản lý phòng giao dịch')
ON CONFLICT DO NOTHING;

-- Active profile sibling weights total 100. Ties in the largest remainder
-- allocation follow display order for the trees and KPI ID order for the flat profile.
INSERT INTO evaluation_profile (id, job_position_id, code, name, description, version, effective_from, status) VALUES
 ('5eed0000-0000-0000-0002-000000000001', '5eed0000-0000-0000-0006-000000000001', 'EP-SALES', 'Hồ sơ đánh giá Sales', 'Tỷ trọng tạm, chờ nhóm chốt', 1, '2026-01-01', 'ACTIVE'),
 ('5eed0000-0000-0000-0002-000000000005', '5eed0000-0000-0000-0006-000000000009', 'EP-SALES-MANAGER', 'Hồ sơ đánh giá Trưởng bộ phận Kinh doanh', 'Tỷ trọng tạm, chờ nhóm chốt', 1, '2026-01-01', 'ACTIVE'),
 ('5eed0000-0000-0000-0002-000000000003', '5eed0000-0000-0000-0006-000000000001', 'EP-SALES-YEARKPI', 'Hồ sơ KPI năm - Kinh doanh', 'Danh mục KPI Sales cho phân bổ chỉ tiêu năm', 1, '2025-01-01', 'ACTIVE')
ON CONFLICT DO NOTHING;

INSERT INTO evaluation_profile_item (id, evaluation_profile_id, parent_item_id, kpi_definition_id, name, weight_percent, display_order)
SELECT ('5eed0000-0000-0000-0004-000000000' || p.prefix || i.suffix)::uuid,
       p.profile_id::uuid,
       CASE WHEN i.parent_suffix IS NULL THEN NULL
            ELSE ('5eed0000-0000-0000-0004-000000000' || p.prefix || i.parent_suffix)::uuid END,
       i.kpi_id::uuid, i.name, i.weight, i.display_order
FROM (VALUES ('0', '5eed0000-0000-0000-0002-000000000001'), ('5', '5eed0000-0000-0000-0002-000000000005')) AS p(prefix, profile_id)
CROSS JOIN (VALUES
 ('01', NULL, NULL, 'Kinh doanh', 70, 1),
 ('02', NULL, NULL, 'Chất lượng dịch vụ', 20, 2),
 ('03', NULL, NULL, 'Tuân thủ', 10, 3),
 ('04', '01', '5eed0000-0000-0000-0005-000000000106', NULL, 7, 1),
 ('05', '01', '5eed0000-0000-0000-0005-000000000108', NULL, 7, 2),
 ('06', '01', '5eed0000-0000-0000-0005-000000000113', NULL, 7, 3),
 ('07', '01', '5eed0000-0000-0000-0005-000000000109', NULL, 7, 4),
 ('09', '01', '5eed0000-0000-0000-0005-000000000110', NULL, 6, 5),
 ('0a', '01', '5eed0000-0000-0000-0005-00000000010f', NULL, 6, 6),
 ('0b', '01', '5eed0000-0000-0000-0005-000000000122', NULL, 6, 7),
 ('0c', '01', '5eed0000-0000-0000-0005-000000000111', NULL, 6, 8),
 ('0d', '01', '5eed0000-0000-0000-0005-000000000123', NULL, 6, 9),
 ('0e', '01', '5eed0000-0000-0000-0005-000000000104', NULL, 6, 10),
 ('0f', '01', '5eed0000-0000-0000-0005-000000000112', NULL, 6, 11),
 ('10', '01', '5eed0000-0000-0000-0005-00000000011e', NULL, 6, 12),
 ('11', '01', '5eed0000-0000-0000-0005-00000000010a', NULL, 6, 13),
 ('12', '01', '5eed0000-0000-0000-0005-00000000010d', NULL, 6, 14),
 ('13', '01', '5eed0000-0000-0000-0005-000000000124', NULL, 6, 15),
 ('14', '01', '5eed0000-0000-0000-0005-00000000011d', NULL, 6, 16),
 ('15', '02', '5eed0000-0000-0000-0005-000000000114', NULL, 34, 1),
 ('16', '02', '5eed0000-0000-0000-0005-000000000115', NULL, 33, 2),
 ('17', '02', '5eed0000-0000-0000-0005-000000000125', NULL, 33, 3),
 ('18', '03', '5eed0000-0000-0000-0005-00000000011b', NULL, 34, 1),
 ('19', '03', '5eed0000-0000-0000-0005-00000000011c', NULL, 33, 2),
 ('1a', '03', '5eed0000-0000-0000-0005-000000000126', NULL, 33, 3)
) AS i(suffix, parent_suffix, kpi_id, name, weight, display_order)
ORDER BY i.parent_suffix NULLS FIRST, i.suffix
ON CONFLICT DO NOTHING;

INSERT INTO evaluation_profile_item (id, evaluation_profile_id, parent_item_id, kpi_definition_id, name, weight_percent, display_order) VALUES
 ('5eed0000-0000-0000-0004-000000000304', '5eed0000-0000-0000-0002-000000000003', NULL, '5eed0000-0000-0000-0005-000000000104', NULL, 4.5455, 1),
 ('5eed0000-0000-0000-0004-000000000306', '5eed0000-0000-0000-0002-000000000003', NULL, '5eed0000-0000-0000-0005-000000000106', NULL, 4.5455, 2),
 ('5eed0000-0000-0000-0004-000000000308', '5eed0000-0000-0000-0002-000000000003', NULL, '5eed0000-0000-0000-0005-000000000108', NULL, 4.5455, 3),
 ('5eed0000-0000-0000-0004-000000000309', '5eed0000-0000-0000-0002-000000000003', NULL, '5eed0000-0000-0000-0005-000000000109', NULL, 4.5455, 4),
 ('5eed0000-0000-0000-0004-00000000030a', '5eed0000-0000-0000-0002-000000000003', NULL, '5eed0000-0000-0000-0005-00000000010a', NULL, 4.5455, 5),
 ('5eed0000-0000-0000-0004-00000000030d', '5eed0000-0000-0000-0002-000000000003', NULL, '5eed0000-0000-0000-0005-00000000010d', NULL, 4.5455, 6),
 ('5eed0000-0000-0000-0004-00000000030f', '5eed0000-0000-0000-0002-000000000003', NULL, '5eed0000-0000-0000-0005-00000000010f', NULL, 4.5455, 7),
 ('5eed0000-0000-0000-0004-000000000310', '5eed0000-0000-0000-0002-000000000003', NULL, '5eed0000-0000-0000-0005-000000000110', NULL, 4.5455, 8),
 ('5eed0000-0000-0000-0004-000000000311', '5eed0000-0000-0000-0002-000000000003', NULL, '5eed0000-0000-0000-0005-000000000111', NULL, 4.5455, 9),
 ('5eed0000-0000-0000-0004-000000000312', '5eed0000-0000-0000-0002-000000000003', NULL, '5eed0000-0000-0000-0005-000000000112', NULL, 4.5455, 10),
 ('5eed0000-0000-0000-0004-000000000313', '5eed0000-0000-0000-0002-000000000003', NULL, '5eed0000-0000-0000-0005-000000000113', NULL, 4.5455, 11),
 ('5eed0000-0000-0000-0004-000000000314', '5eed0000-0000-0000-0002-000000000003', NULL, '5eed0000-0000-0000-0005-000000000114', NULL, 4.5455, 12),
 ('5eed0000-0000-0000-0004-000000000315', '5eed0000-0000-0000-0002-000000000003', NULL, '5eed0000-0000-0000-0005-000000000115', NULL, 4.5454, 13),
 ('5eed0000-0000-0000-0004-00000000031b', '5eed0000-0000-0000-0002-000000000003', NULL, '5eed0000-0000-0000-0005-00000000011b', NULL, 4.5454, 14),
 ('5eed0000-0000-0000-0004-00000000031c', '5eed0000-0000-0000-0002-000000000003', NULL, '5eed0000-0000-0000-0005-00000000011c', NULL, 4.5454, 15),
 ('5eed0000-0000-0000-0004-00000000031d', '5eed0000-0000-0000-0002-000000000003', NULL, '5eed0000-0000-0000-0005-00000000011d', NULL, 4.5454, 16),
 ('5eed0000-0000-0000-0004-00000000031e', '5eed0000-0000-0000-0002-000000000003', NULL, '5eed0000-0000-0000-0005-00000000011e', NULL, 4.5454, 17),
 ('5eed0000-0000-0000-0004-000000000322', '5eed0000-0000-0000-0002-000000000003', NULL, '5eed0000-0000-0000-0005-000000000122', NULL, 4.5454, 18),
 ('5eed0000-0000-0000-0004-000000000323', '5eed0000-0000-0000-0002-000000000003', NULL, '5eed0000-0000-0000-0005-000000000123', NULL, 4.5454, 19),
 ('5eed0000-0000-0000-0004-000000000324', '5eed0000-0000-0000-0002-000000000003', NULL, '5eed0000-0000-0000-0005-000000000124', NULL, 4.5454, 20),
 ('5eed0000-0000-0000-0004-000000000325', '5eed0000-0000-0000-0002-000000000003', NULL, '5eed0000-0000-0000-0005-000000000125', NULL, 4.5454, 21),
 ('5eed0000-0000-0000-0004-000000000326', '5eed0000-0000-0000-0002-000000000003', NULL, '5eed0000-0000-0000-0005-000000000126', NULL, 4.5454, 22)
ON CONFLICT DO NOTHING;

INSERT INTO kpi_definition_job_position (kpi_definition_id, job_position_id)
SELECT k.id, p.id
FROM kpi_definition k
JOIN job_position p ON p.code IN ('SALES_MANAGER', 'PGD_DIRECTOR',
    CASE WHEN k.code IN ('KPI_NFI', 'KPI_FEE_CARD', 'KPI_ACTIVE_CUST', 'KPI_CHURN')
         THEN 'BRANCH_MANAGER' ELSE 'SALES' END)
WHERE k.id::text LIKE '5eed0000-0000-0000-0005-0000000001%'
ON CONFLICT DO NOTHING;

-- Resolve positions by code because migrations can seed their own UUIDs.
-- Insert managers before their reports.
INSERT INTO employee (id, employee_code, full_name, email, phone, department_id, job_position_id, manager_id)
SELECT e.id::uuid, e.code, e.full_name, e.email, e.phone, e.department_id::uuid, p.id, e.manager_id::uuid
FROM (VALUES
 ('5eed0000-0000-0000-0007-000000000001', 'NV001', 'Nguyễn Văn An', 'bm.hanoi@bpms.com', '0901000001', '5eed0000-0000-0000-0001-000000000001', 'BRANCH_MANAGER', NULL),
 ('5eed0000-0000-0000-0007-00000000000d', 'NV013', 'Demo System Admin', 'sysadmin@bpms.com', '0901000013', '5eed0000-0000-0000-0001-000000000001', 'SYS_ADMIN', NULL),
 ('5eed0000-0000-0000-0007-00000000000e', 'NV014', 'Demo Verifier', 'verifier@bpms.com', '0901000014', '5eed0000-0000-0000-0001-000000000001', 'QA', '5eed0000-0000-0000-0007-000000000001'),
 ('5eed0000-0000-0000-0007-000000000016', 'NV022', 'Demo QA', 'qa@bpms.com', '0901000022', '5eed0000-0000-0000-0001-000000000001', 'QA', '5eed0000-0000-0000-0007-000000000001'),
 ('5eed0000-0000-0000-0007-00000000000b', 'NV011', 'Demo Manager', 'manager@bpms.com', '0901000011', '5eed0000-0000-0000-0001-000000000002', 'SALES_MANAGER', '5eed0000-0000-0000-0007-000000000001'),
 ('5eed0000-0000-0000-0007-000000000012', 'NV018', 'Mai Quang Huy', 'huy.mai@progest.local', '0901000018', '5eed0000-0000-0000-0001-000000000009', 'PGD_DIRECTOR', '5eed0000-0000-0000-0007-000000000001'),
 ('5eed0000-0000-0000-0007-00000000000f', 'NV015', 'Trịnh Hoài Nam', 'nam.trinh@progest.local', '0901000015', '5eed0000-0000-0000-0001-000000000008', 'PGD_DIRECTOR', '5eed0000-0000-0000-0007-000000000001'),
 ('5eed0000-0000-0000-0007-00000000001f', 'NV031', 'Trần Minh Đức', 'duc.tran@progest.local', '0901000031', '5eed0000-0000-0000-0001-00000000000d', 'PGD_DIRECTOR', '5eed0000-0000-0000-0007-000000000001'),
 ('5eed0000-0000-0000-0007-000000000004', 'NV004', 'Lê Minh Châu', 'chau.le@progest.local', '0901000004', '5eed0000-0000-0000-0001-000000000004', 'SALES', '5eed0000-0000-0000-0007-00000000000b'),
 ('5eed0000-0000-0000-0007-000000000002', 'NV002', 'Trần Thị Bình', 'binh.tran@progest.local', '0901000002', '5eed0000-0000-0000-0001-000000000004', 'SALES', '5eed0000-0000-0000-0007-000000000004'),
 ('5eed0000-0000-0000-0007-000000000005', 'NV005', 'Phạm Quốc Dũng', 'dung.pham@progest.local', '0901000005', '5eed0000-0000-0000-0001-000000000004', 'SALES', '5eed0000-0000-0000-0007-000000000004'),
 ('5eed0000-0000-0000-0007-000000000006', 'NV006', 'Vũ Đức Khang', 'khang.vu@progest.local', '0901000006', '5eed0000-0000-0000-0001-000000000004', 'SALES', '5eed0000-0000-0000-0007-000000000004'),
 ('5eed0000-0000-0000-0007-00000000000c', 'NV012', 'Demo Employee', 'employee@bpms.com', '0901000012', '5eed0000-0000-0000-0001-000000000004', 'SALES', '5eed0000-0000-0000-0007-000000000004'),
 ('5eed0000-0000-0000-0007-000000000007', 'NV007', 'Ngô Thanh Mai', 'mai.ngo@progest.local', '0901000007', '5eed0000-0000-0000-0001-000000000005', 'SALES', '5eed0000-0000-0000-0007-00000000000b'),
 ('5eed0000-0000-0000-0007-000000000008', 'NV008', 'Hoàng Thu Hà', 'ha.hoang@progest.local', '0901000008', '5eed0000-0000-0000-0001-000000000005', 'SALES', '5eed0000-0000-0000-0007-000000000007'),
 ('5eed0000-0000-0000-0007-000000000009', 'NV009', 'Bùi Văn Nam', 'nam.bui@progest.local', '0901000009', '5eed0000-0000-0000-0001-000000000005', 'SALES', '5eed0000-0000-0000-0007-000000000007'),
 ('5eed0000-0000-0000-0007-00000000000a', 'NV010', 'Đặng Ngọc Oanh', 'oanh.dang@progest.local', '0901000010', '5eed0000-0000-0000-0001-000000000005', 'SALES', '5eed0000-0000-0000-0007-000000000007'),
 ('5eed0000-0000-0000-0007-000000000010', 'NV016', 'Lương Thị Hạnh', 'hanh.luong@progest.local', '0901000016', '5eed0000-0000-0000-0001-000000000005', 'SALES', '5eed0000-0000-0000-0007-000000000007'),
 ('5eed0000-0000-0000-0007-000000000013', 'NV019', 'Đinh Thị Phương', 'phuong.dinh@progest.local', '0901000019', '5eed0000-0000-0000-0001-00000000000b', 'SALES', '5eed0000-0000-0000-0007-000000000012'),
 ('5eed0000-0000-0000-0007-000000000011', 'NV017', 'Cao Văn Long', 'long.cao@progest.local', '0901000017', '5eed0000-0000-0000-0001-00000000000b', 'SALES', '5eed0000-0000-0000-0007-000000000013'),
 ('5eed0000-0000-0000-0007-000000000018', 'NV024', 'Nguyễn Minh Quân', 'quan.nguyen@progest.local', '0901000024', '5eed0000-0000-0000-0001-00000000000b', 'SALES', '5eed0000-0000-0000-0007-000000000013'),
 ('5eed0000-0000-0000-0007-000000000019', 'NV025', 'Lê Thu Trang', 'trang.le@progest.local', '0901000025', '5eed0000-0000-0000-0001-00000000000b', 'SALES', '5eed0000-0000-0000-0007-000000000013'),
 ('5eed0000-0000-0000-0007-00000000001a', 'NV026', 'Phạm Đức Anh', 'anh.pham@progest.local', '0901000026', '5eed0000-0000-0000-0001-00000000000c', 'SALES', '5eed0000-0000-0000-0007-000000000012'),
 ('5eed0000-0000-0000-0007-00000000001b', 'NV027', 'Vũ Ngọc Linh', 'linh.vu@progest.local', '0901000027', '5eed0000-0000-0000-0001-00000000000c', 'SALES', '5eed0000-0000-0000-0007-00000000001a'),
 ('5eed0000-0000-0000-0007-00000000001c', 'NV028', 'Hoàng Gia Bảo', 'bao.hoang@progest.local', '0901000028', '5eed0000-0000-0000-0001-00000000000c', 'SALES', '5eed0000-0000-0000-0007-00000000001a'),
 ('5eed0000-0000-0000-0007-00000000001d', 'NV029', 'Bùi Thanh Tâm', 'tam.bui@progest.local', '0901000029', '5eed0000-0000-0000-0001-00000000000c', 'SALES', '5eed0000-0000-0000-0007-00000000001a'),
 ('5eed0000-0000-0000-0007-000000000003', 'NV003', 'Đỗ Thị Lan', 'lan.do@progest.local', '0901000003', '5eed0000-0000-0000-0001-000000000008', 'SALES', '5eed0000-0000-0000-0007-00000000000f'),
 ('5eed0000-0000-0000-0007-000000000014', 'NV020', 'Tạ Minh Tuấn', 'tuan.ta@progest.local', '0901000020', '5eed0000-0000-0000-0001-000000000008', 'SALES', '5eed0000-0000-0000-0007-00000000000f'),
 ('5eed0000-0000-0000-0007-000000000015', 'NV021', 'Phan Thùy Linh', 'linh.phan@progest.local', '0901000021', '5eed0000-0000-0000-0001-000000000008', 'SALES', '5eed0000-0000-0000-0007-00000000000f'),
 ('5eed0000-0000-0000-0007-00000000001e', 'NV030', 'Nguyễn Ngọc Ánh', 'anh.nguyen@progest.local', '0901000030', '5eed0000-0000-0000-0001-000000000008', 'SALES', '5eed0000-0000-0000-0007-00000000000f'),
 ('5eed0000-0000-0000-0007-000000000020', 'NV032', 'Phạm Thu Hương', 'huong.pham@progest.local', '0901000032', '5eed0000-0000-0000-0001-00000000000d', 'SALES', '5eed0000-0000-0000-0007-00000000001f'),
 ('5eed0000-0000-0000-0007-000000000021', 'NV033', 'Lê Hoàng Sơn', 'son.le@progest.local', '0901000033', '5eed0000-0000-0000-0001-00000000000d', 'SALES', '5eed0000-0000-0000-0007-00000000001f'),
 ('5eed0000-0000-0000-0007-000000000022', 'NV034', 'Vũ Thị Thảo', 'thao.vu@progest.local', '0901000034', '5eed0000-0000-0000-0001-00000000000d', 'SALES', '5eed0000-0000-0000-0007-00000000001f'),
 ('5eed0000-0000-0000-0007-000000000023', 'NV035', 'Đỗ Quang Vinh', 'vinh.do@progest.local', '0901000035', '5eed0000-0000-0000-0001-00000000000d', 'SALES', '5eed0000-0000-0000-0007-00000000001f'),
 ('5eed0000-0000-0000-0007-000000000024', 'NV036', 'Nguyễn Hoàng Minh', 'bm.hola@bpms.com', '0901000036', '5eed0000-0000-0000-0001-000000000020', 'BRANCH_MANAGER', NULL),
 ('5eed0000-0000-0000-0007-000000000025', 'NV037', 'Trần Thị Lan Anh', 'dm.hola@bpms.com', '0901000037', '5eed0000-0000-0000-0001-000000000021', 'SALES_MANAGER', '5eed0000-0000-0000-0007-000000000024'),
 ('5eed0000-0000-0000-0007-000000000026', 'NV038', 'Lê Quốc Bảo', 'pgd.sontay@progest.local', '0901000038', '5eed0000-0000-0000-0001-000000000022', 'PGD_DIRECTOR', '5eed0000-0000-0000-0007-000000000024'),
 ('5eed0000-0000-0000-0007-000000000027', 'NV039', 'Phạm Hải Yến', 'qa.hola@bpms.com', '0901000039', '5eed0000-0000-0000-0001-000000000020', 'QA', '5eed0000-0000-0000-0007-000000000024'),
 ('5eed0000-0000-0000-0007-000000000028', 'NV040', 'Vũ Đình Phong', 'phong.vu@progest.local', '0901000040', '5eed0000-0000-0000-0001-000000000021', 'SALES', '5eed0000-0000-0000-0007-000000000025'),
 ('5eed0000-0000-0000-0007-000000000029', 'NV041', 'Đặng Thu Thảo', 'thao.dang@progest.local', '0901000041', '5eed0000-0000-0000-0001-000000000021', 'SALES', '5eed0000-0000-0000-0007-000000000025'),
 ('5eed0000-0000-0000-0007-00000000002a', 'NV042', 'Bùi Minh Khôi', 'khoi.bui@progest.local', '0901000042', '5eed0000-0000-0000-0001-000000000021', 'SALES', '5eed0000-0000-0000-0007-000000000025'),
 ('5eed0000-0000-0000-0007-00000000002b', 'NV043', 'Hoàng Ngọc Mai', 'mai.hoang@progest.local', '0901000043', '5eed0000-0000-0000-0001-000000000022', 'SALES', '5eed0000-0000-0000-0007-000000000026'),
 ('5eed0000-0000-0000-0007-00000000002c', 'NV044', 'Ngô Văn Tùng', 'tung.ngo@progest.local', '0901000044', '5eed0000-0000-0000-0001-000000000022', 'SALES', '5eed0000-0000-0000-0007-000000000026'),
 ('5eed0000-0000-0000-0007-00000000002d', 'NV045', 'Đỗ Thanh Huyền', 'huyen.do@progest.local', '0901000045', '5eed0000-0000-0000-0001-000000000022', 'SALES', '5eed0000-0000-0000-0007-000000000026')
) AS e(id, code, full_name, email, phone, department_id, position_code, manager_id)
JOIN job_position p ON p.code = e.position_code
ON CONFLICT DO NOTHING;

-- Keep Hoà Lạc demo emails/usernames aligned with .hola@bpms.com on re-seed.
UPDATE employee
SET email = replace(email, '.hoalac@bpms.com', '.hola@bpms.com'), updated_at = NOW()
WHERE id IN (
    '5eed0000-0000-0000-0007-000000000024',
    '5eed0000-0000-0000-0007-000000000025',
    '5eed0000-0000-0000-0007-000000000027'
)
  AND email LIKE '%.hoalac@bpms.com';

UPDATE account
SET username = replace(username, '.hoalac@bpms.com', '.hola@bpms.com'), updated_at = NOW()
WHERE employee_id IN (
    '5eed0000-0000-0000-0007-000000000024',
    '5eed0000-0000-0000-0007-000000000025',
    '5eed0000-0000-0000-0007-000000000027'
)
  AND username LIKE '%.hoalac@bpms.com';

-- The manual account-creation demo employee (DEMO-F1-NO-ACCOUNT) is an acceptance fixture: Scripts/Acceptance.

-- ===== Access control (formerly 04_access_control.sql) =====
-- ---------------------------------------------------------------------------
-- Access control: five roles only (EMPLOYEE, DEPT_MANAGER, BRANCH_MANAGER, VERIFIER, SYSTEM_ADMIN)
-- ---------------------------------------------------------------------------
INSERT INTO role (id, code, name, description) VALUES
 ('5eed0000-0000-0000-0008-000000000003', 'VERIFIER', 'Người duyệt',   'Thẩm định kết quả công việc'),
 ('5eed0000-0000-0000-0008-000000000004', 'EMPLOYEE', 'Nhân viên',     'Thực hiện và nộp kết quả công việc'),
 ('5eed0000-0000-0000-0008-000000000005', 'SYSTEM_ADMIN',   'Quản trị hệ thống', 'Quản trị hệ thống'),
 ('5eed0000-0000-0000-0008-000000000006', 'BRANCH_MANAGER', 'Giám đốc chi nhánh',   'Quản lý chi nhánh và các phòng ban trực thuộc'),
 ('5eed0000-0000-0000-0008-000000000007', 'DEPT_MANAGER',   'Trưởng phòng',         'Quản lý phòng ban của mình')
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
 ('5eed0000-0000-0000-0009-000000000036', 'SERVICE_RATING_IMPORT_MANAGE', 'Import đánh giá dịch vụ', 'service_rating_import', 'manage'),
 ('5eed0000-0000-0000-0009-000000000037', 'CAMPAIGN_CONTACT',    'Cập nhật liên hệ khách hàng chiến dịch', 'campaign_customer', 'update')
ON CONFLICT DO NOTHING;

-- ---------------------------------------------------------------------------
-- Standard permission matrix (docs/api/ROLE_PERMISSION_MATRIX_CONTRACT.md "Standard matrix").
-- One row per role and permission, scopes Own / Dept / Branch / All only. SYSTEM_ADMIN holds every permission at All
-- except the ones the business keeps out of its hands (DatabaseSeeder.SystemAdminExcludedPermissions): it reads and
-- configures evaluations but never submits, calibrates, calculates or finalizes them, never decides work results, and only
-- reads risk events, quality flags and QA samples. The DELETE below takes those grants back from a database seeded before.
-- Grants of the five roles that are not in this matrix, or have another scope, are removed, so every database ends up
-- with the same matrix. The migration StandardizeRolePermissionMatrix applies the same matrix to existing databases.
-- ---------------------------------------------------------------------------
CREATE TEMP TABLE standard_role_permission ON COMMIT DROP AS
SELECT m.role_code, m.permission_code, m.scope
FROM (VALUES
    -- Sales Officer: their own work, results, KPIs and evaluation.
    ('EMPLOYEE', 'WORK_READ', 'Own'), ('EMPLOYEE', 'WORK_UPDATE', 'Own'),
    ('EMPLOYEE', 'SUBMISSION_READ', 'Own'), ('EMPLOYEE', 'SUBMISSION_CREATE', 'Own'),
    ('EMPLOYEE', 'KPI_READ', 'All'), ('EMPLOYEE', 'EVALUATION_READ', 'Own'), ('EMPLOYEE', 'EMPLOYEE_READ', 'Own'),
    ('EMPLOYEE', 'HANDOVER_CREATE', 'Own'), ('EMPLOYEE', 'HANDOVER_RESPOND', 'Own'),
    ('EMPLOYEE', 'NOTIFICATION_READ', 'Own'), ('EMPLOYEE', 'CAMPAIGN_CONTACT', 'Own'),

    -- Department head (Trưởng bộ phận Kinh doanh / Giám đốc PGD): manages the department and runs a personal KPI (own work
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
    ('BRANCH_MANAGER', 'TRANSACTION_IMPORT_MANAGE', 'All'), ('BRANCH_MANAGER', 'SERVICE_RATING_IMPORT_MANAGE', 'All'),
    ('BRANCH_MANAGER', 'OBJECTIVE_MANAGE', 'All'), ('BRANCH_MANAGER', 'KPI_REQUEST', 'All'), ('BRANCH_MANAGER', 'KPI_APPROVE', 'All'),
    ('BRANCH_MANAGER', 'EVALUATION_PROFILE_APPROVE', 'All'), ('BRANCH_MANAGER', 'WORK_TYPE_APPROVE', 'All'),
    ('BRANCH_MANAGER', 'EVALUATION_FINALIZE', 'Branch'),

    -- QA / Inspector: quality control, risk events, reconciliation, imports.
    ('VERIFIER', 'SUBMISSION_READ', 'Dept'), ('VERIFIER', 'VERIFICATION_DECIDE', 'Dept'),
    ('VERIFIER', 'KPI_READ', 'All'), ('VERIFIER', 'EVALUATION_READ', 'Own'), ('VERIFIER', 'NOTIFICATION_READ', 'Own'),
    ('VERIFIER', 'QUALITY_FLAG_CREATE', 'All'), ('VERIFIER', 'QUALITY_FLAG_READ', 'All'),
    ('VERIFIER', 'QUALITY_FLAG_REWORK', 'All'), ('VERIFIER', 'QUALITY_FLAG_DISMISS', 'All'),
    ('VERIFIER', 'QA_SAMPLE_READ', 'All'), ('VERIFIER', 'QA_SAMPLE_DECIDE', 'All'),
    ('VERIFIER', 'RISK_EVENT_CREATE', 'All'), ('VERIFIER', 'RISK_EVENT_READ', 'All'), ('VERIFIER', 'RISK_EVENT_CONFIRM', 'All'),
    ('VERIFIER', 'RISK_EVENT_DISMISS', 'All'), ('VERIFIER', 'RISK_EVENT_RESOLVE', 'All'), ('VERIFIER', 'RISK_EVENT_REVERSE', 'All'),
    ('VERIFIER', 'RECONCILIATION_READ', 'All'),
    ('VERIFIER', 'TRANSACTION_IMPORT_MANAGE', 'All'), ('VERIFIER', 'SERVICE_RATING_IMPORT_MANAGE', 'All')
) AS m(role_code, permission_code, scope)
UNION ALL
SELECT 'SYSTEM_ADMIN', p.code, 'All'
FROM permission p
WHERE p.code NOT IN ('FULL_ACCESS', 'DEPARTMENT_MANAGE', 'EMPLOYEE_MANAGE', 'JOB_POSITION_MANAGE', 'WORK_TYPE_APPROVE',
                     'EVALUATION_SUBMIT', 'EVALUATION_CALIBRATE', 'EVALUATION_CALCULATE', 'EVALUATION_FINALIZE',
                     'VERIFICATION_DECIDE',
                     'RISK_EVENT_CREATE', 'RISK_EVENT_CONFIRM', 'RISK_EVENT_DISMISS', 'RISK_EVENT_RESOLVE', 'RISK_EVENT_REVERSE',
                     'QUALITY_FLAG_CREATE', 'QUALITY_FLAG_REWORK', 'QUALITY_FLAG_DISMISS', 'QA_SAMPLE_DECIDE');

DELETE FROM role_permission rp
USING role r, permission p
WHERE rp.role_id = r.id AND rp.permission_id = p.id
  AND r.code IN ('EMPLOYEE', 'DEPT_MANAGER', 'BRANCH_MANAGER', 'VERIFIER', 'SYSTEM_ADMIN')
  AND NOT EXISTS (
      SELECT 1 FROM standard_role_permission s
      WHERE s.role_code = r.code AND s.permission_code = p.code AND s.scope = rp.scope);

INSERT INTO role_permission (role_id, permission_id, scope)
SELECT r.id, p.id, s.scope
FROM standard_role_permission s
JOIN role r ON r.code = s.role_code
JOIN permission p ON p.code = s.permission_code
ON CONFLICT DO NOTHING;

-- ===== Work types (formerly 05_work_types.sql) =====
-- ---------------------------------------------------------------------------
-- Work type catalog
-- ---------------------------------------------------------------------------
INSERT INTO work_type (id, code, name, description, product_code) VALUES
 ('5eed0000-0000-0000-000c-000000000001', 'MO_TAI_KHOAN',    'Mở tài khoản khách hàng', NULL, NULL),
 ('5eed0000-0000-0000-000c-000000000002', 'HUY_DONG',        'Huy động tiền gửi',       NULL, NULL),
 ('5eed0000-0000-0000-000c-000000000003', 'GIAI_NGAN',       'Giải ngân khoản vay',     NULL, 'LOAN_REFERRAL'),
 -- BR-48 Task Multiplier: one work type per card tier, each carrying the product code the future
 -- transaction matcher (BR-09) will require to match, and its own multiplier on the KPI mapping below.
 ('5eed0000-0000-0000-000c-000000000005', 'THE_TD_CLASSIC',  'Mở thẻ tín dụng Classic',  'Thẻ tín dụng hạng Classic',  'TD_CLASSIC'),
 ('5eed0000-0000-0000-000c-000000000006', 'THE_TD_GOLD',     'Mở thẻ tín dụng Gold',     'Thẻ tín dụng hạng Gold',     'TD_GOLD'),
 ('5eed0000-0000-0000-000c-000000000007', 'THE_TD_PLATINUM', 'Mở thẻ tín dụng Platinum', 'Thẻ tín dụng hạng Platinum', 'TD_PLATINUM'),
 -- Core Banking product catalog (01_Danh_muc_ma.xlsx / 06_Giao_dich.xlsx):
 ('5eed0000-0000-0000-000c-000000000008', 'WT_DEPOSIT',          'Nộp tiền mặt/chuyển khoản vào TK thanh toán', NULL, 'DEPOSIT'),
 ('5eed0000-0000-0000-000c-000000000009', 'WT_TERM_DEPOSIT',     'Mở sổ tiết kiệm / tiền gửi có kỳ hạn',        NULL, 'TERM_DEPOSIT'),
 ('5eed0000-0000-0000-000c-00000000000b', 'WT_TRANSFER',         'Chuyển tiền trong/ngoài hệ thống',            NULL, 'TRANSFER'),
 ('5eed0000-0000-0000-000c-00000000000c', 'WT_ACCOUNT_OPEN',     'Mở tài khoản thanh toán mới',                 NULL, 'ACCOUNT_OPEN'),
 ('5eed0000-0000-0000-000c-00000000000d', 'WT_CARD_DEBIT_STD',   'Phát hành thẻ ghi nợ Chuẩn',                  NULL, 'CARD_DEBIT_STD'),
 ('5eed0000-0000-0000-000c-00000000000e', 'WT_CARD_DEBIT_GOLD',  'Phát hành thẻ ghi nợ Vàng',                   NULL, 'CARD_DEBIT_GOLD'),
 ('5eed0000-0000-0000-000c-00000000000f', 'WT_CARD_CREDIT_STD',  'Phát hành thẻ tín dụng Chuẩn',                NULL, 'CARD_CREDIT_STD'),
 ('5eed0000-0000-0000-000c-000000000010', 'WT_CARD_CREDIT_PLAT', 'Phát hành thẻ tín dụng Platinum',             NULL, 'CARD_CREDIT_PLAT'),
 ('5eed0000-0000-0000-000c-000000000011', 'WT_EBANKING',         'Đăng ký và kích hoạt eBanking',               NULL, 'EBANKING'),
 ('5eed0000-0000-0000-000c-000000000012', 'WT_SMS_BANKING',      'Đăng ký SMS biến động số dư',                 NULL, 'SMS_BANKING'),
 ('5eed0000-0000-0000-000c-000000000013', 'WT_QR_MERCHANT',      'Mở điểm chấp nhận thanh toán QR',             NULL, 'QR_MERCHANT'),
 ('5eed0000-0000-0000-000c-000000000014', 'WT_INSURANCE',        'Hợp đồng bảo hiểm liên kết ngân hàng',        NULL, 'INSURANCE'),
 ('5eed0000-0000-0000-000c-000000000015', 'WT_AUTO_SAVING',      'Đăng ký dịch vụ sinh lời tự động',           NULL, 'AUTO_SAVING'),
 ('5eed0000-0000-0000-000c-000000000016', 'WT_FX',               'Giao dịch mua bán ngoại tệ',                 NULL, 'FX'),
 ('5eed0000-0000-0000-000c-000000000017', 'WT_NEW_CUSTOMER',     'Mở mã CIF cho khách hàng mới',               NULL, 'NEW_CUSTOMER')
ON CONFLICT DO NOTHING;

UPDATE work_type SET product_code = 'LOAN_REFERRAL'
WHERE id = '5eed0000-0000-0000-000c-000000000003' AND product_code IS NULL;

-- Older seeds used random ids; skip existing overlapping mappings before the insert trigger runs.
INSERT INTO work_type_kpi (id, work_type_id, kpi_definition_id, is_required, multiplier, effective_from)
SELECT seed.id::uuid, seed.work_type_id::uuid, seed.kpi_definition_id::uuid, seed.is_required, seed.multiplier, seed.effective_from::date
FROM (VALUES
 -- Classic / Gold / Platinum: multiplier 1.0 / 1.2 / 1.5 on the same KPI (KPI_CARD_CREDIT).
 ('5eed0000-0000-0000-000d-000000000008', '5eed0000-0000-0000-000c-000000000005', '5eed0000-0000-0000-0005-000000000110', TRUE, 1.0, '2026-01-01'),
 ('5eed0000-0000-0000-000d-000000000009', '5eed0000-0000-0000-000c-000000000006', '5eed0000-0000-0000-0005-000000000110', TRUE, 1.2, '2026-01-01'),
 ('5eed0000-0000-0000-000d-00000000000a', '5eed0000-0000-0000-000c-000000000007', '5eed0000-0000-0000-0005-000000000110', TRUE, 1.5, '2026-01-01'),
 ('5eed0000-0000-0000-000d-00000000000b', '5eed0000-0000-0000-000c-000000000013', '5eed0000-0000-0000-0005-000000000123', TRUE, 1.0, '2026-01-01'),
 ('5eed0000-0000-0000-000d-00000000000c', '5eed0000-0000-0000-000c-000000000008', '5eed0000-0000-0000-0005-000000000106', TRUE, 1.0, '2026-01-01'),
 ('5eed0000-0000-0000-000d-00000000000d', '5eed0000-0000-0000-000c-000000000009', '5eed0000-0000-0000-0005-000000000108', TRUE, 1.0, '2026-01-01'),
 ('5eed0000-0000-0000-000d-00000000000e', '5eed0000-0000-0000-000c-00000000000c', '5eed0000-0000-0000-0005-000000000109', TRUE, 1.0, '2026-01-01'),
 ('5eed0000-0000-0000-000d-000000000018', '5eed0000-0000-0000-000c-00000000000c', '5eed0000-0000-0000-0005-00000000010a', FALSE, 1.0, '2026-01-01'),
 ('5eed0000-0000-0000-000d-00000000000f', '5eed0000-0000-0000-000c-000000000015', '5eed0000-0000-0000-0005-000000000113', TRUE, 1.0, '2026-01-01'),
 ('5eed0000-0000-0000-000d-000000000010', '5eed0000-0000-0000-000c-00000000000d', '5eed0000-0000-0000-0005-00000000010f', TRUE, 1.0, '2026-01-01'),
 ('5eed0000-0000-0000-000d-000000000011', '5eed0000-0000-0000-000c-00000000000e', '5eed0000-0000-0000-0005-00000000010f', TRUE, 1.0, '2026-01-01'),
 ('5eed0000-0000-0000-000d-000000000012', '5eed0000-0000-0000-000c-000000000011', '5eed0000-0000-0000-0005-000000000111', TRUE, 1.0, '2026-01-01'),
 ('5eed0000-0000-0000-000d-000000000013', '5eed0000-0000-0000-000c-000000000014', '5eed0000-0000-0000-0005-000000000112', TRUE, 1.0, '2026-01-01'),
 ('5eed0000-0000-0000-000d-000000000014', '5eed0000-0000-0000-000c-000000000014', '5eed0000-0000-0000-0005-000000000104', TRUE, 1.0, '2026-01-01'),
 ('5eed0000-0000-0000-000d-000000000015', '5eed0000-0000-0000-000c-000000000016', '5eed0000-0000-0000-0005-00000000011e', TRUE, 1.0, '2026-01-01'),
 ('5eed0000-0000-0000-000d-000000000016', '5eed0000-0000-0000-000c-000000000017', '5eed0000-0000-0000-0005-00000000010a', TRUE, 1.0, '2026-01-01'),
 ('5eed0000-0000-0000-000d-000000000017', '5eed0000-0000-0000-000c-000000000003', '5eed0000-0000-0000-0005-00000000011d', TRUE, 1.0, '2026-01-01')
) AS seed(id, work_type_id, kpi_definition_id, is_required, multiplier, effective_from)
WHERE NOT EXISTS (
    SELECT 1 FROM work_type_kpi existing
    WHERE existing.work_type_id = seed.work_type_id::uuid
      AND existing.kpi_definition_id = seed.kpi_definition_id::uuid
      AND (existing.effective_to IS NULL OR existing.effective_to >= seed.effective_from::date)
)
ON CONFLICT DO NOTHING;

INSERT INTO job_position_work_type (job_position_id, work_type_id)
SELECT jp.id, wt.id
FROM (VALUES
    ('SALES', 'MO_TAI_KHOAN'), ('SALES', 'HUY_DONG'), ('SALES', 'GIAI_NGAN'),
    ('SALES', 'THE_TD_CLASSIC'), ('SALES', 'THE_TD_GOLD'), ('SALES', 'THE_TD_PLATINUM'),
    ('SALES', 'WT_QR_MERCHANT'), ('SALES', 'WT_DEPOSIT'), ('SALES', 'WT_TERM_DEPOSIT'),
    ('SALES', 'WT_ACCOUNT_OPEN'), ('SALES', 'WT_AUTO_SAVING'), ('SALES', 'WT_CARD_DEBIT_STD'),
    ('SALES', 'WT_CARD_DEBIT_GOLD'), ('SALES', 'WT_EBANKING'), ('SALES', 'WT_INSURANCE'),
    ('SALES', 'WT_FX'), ('SALES', 'WT_NEW_CUSTOMER')
) AS m(position_code, work_type_code)
JOIN job_position jp ON jp.code IN (m.position_code, 'SALES_MANAGER', 'PGD_DIRECTOR')
JOIN work_type wt ON wt.code = m.work_type_code
ON CONFLICT DO NOTHING;

-- ===== Evaluation periods 2026 (formerly 06_periods.sql) =====
-- ---------------------------------------------------------------------------
-- Evaluation periods: 2026 -> Q1..Q4 -> Oct/Nov/Dec
-- ---------------------------------------------------------------------------
INSERT INTO evaluation_period (id, code, name, period_type, parent_period_id, start_date, end_date, status) VALUES
 ('5eed0000-0000-0000-000f-000000000001', '2026',    'Năm 2026',          'YEAR',      NULL,                                   '2026-01-01', '2026-12-31', 'OPEN'),
 ('5eed0000-0000-0000-000f-000000000008', '2026-Q1', 'Quý 1/2026',        'QUARTER',   '5eed0000-0000-0000-000f-000000000001', '2026-01-01', '2026-03-31', 'OPEN'),
 ('5eed0000-0000-0000-000f-000000000009', '2026-Q2', 'Quý 2/2026',        'QUARTER',   '5eed0000-0000-0000-000f-000000000001', '2026-04-01', '2026-06-30', 'OPEN'),
 ('5eed0000-0000-0000-000f-00000000000a', '2026-Q3', 'Quý 3/2026',        'QUARTER',   '5eed0000-0000-0000-000f-000000000001', '2026-07-01', '2026-09-30', 'OPEN'),
 ('5eed0000-0000-0000-000f-000000000003', '2026-Q4', 'Quý 4/2026',        'QUARTER',   '5eed0000-0000-0000-000f-000000000001', '2026-10-01', '2026-12-31', 'OPEN'),
 ('5eed0000-0000-0000-000f-000000000004', '2026-10', 'Tháng 10/2026',     'MONTH',     '5eed0000-0000-0000-000f-000000000003', '2026-10-01', '2026-10-31', 'OPEN'),
 ('5eed0000-0000-0000-000f-000000000005', '2026-11', 'Tháng 11/2026',     'MONTH',     '5eed0000-0000-0000-000f-000000000003', '2026-11-01', '2026-11-30', 'OPEN'),
 ('5eed0000-0000-0000-000f-000000000006', '2026-12', 'Tháng 12/2026',     'MONTH',     '5eed0000-0000-0000-000f-000000000003', '2026-12-01', '2026-12-31', 'OPEN')
ON CONFLICT DO NOTHING;

-- ---------------------------------------------------------------------------
-- 2026: Add Q1-Q3 periods (months 01-09)
-- ---------------------------------------------------------------------------
INSERT INTO evaluation_period (id, code, name, period_type, parent_period_id, start_date, end_date, status) VALUES
 ('5eed0000-0000-0000-000f-000000000008', '2026-Q1', 'Quý 1/2026',       'QUARTER',   '5eed0000-0000-0000-000f-000000000001', '2026-01-01', '2026-03-31', 'OPEN'),
 ('5eed0000-0000-0000-000f-000000000009', '2026-Q2', 'Quý 2/2026',       'QUARTER',   '5eed0000-0000-0000-000f-000000000001', '2026-04-01', '2026-06-30', 'OPEN'),
 ('5eed0000-0000-0000-000f-00000000000a', '2026-Q3', 'Quý 3/2026',       'QUARTER',   '5eed0000-0000-0000-000f-000000000001', '2026-07-01', '2026-09-30', 'OPEN'),
 ('5eed0000-0000-0000-000f-00000000000b', '2026-01', 'Tháng 01/2026',    'MONTH',     '5eed0000-0000-0000-000f-000000000008', '2026-01-01', '2026-01-31', 'OPEN'),
 ('5eed0000-0000-0000-000f-00000000000c', '2026-02', 'Tháng 02/2026',    'MONTH',     '5eed0000-0000-0000-000f-000000000008', '2026-02-01', '2026-02-28', 'OPEN'),
 ('5eed0000-0000-0000-000f-00000000000d', '2026-03', 'Tháng 03/2026',    'MONTH',     '5eed0000-0000-0000-000f-000000000008', '2026-03-01', '2026-03-31', 'OPEN'),
 ('5eed0000-0000-0000-000f-00000000000e', '2026-04', 'Tháng 04/2026',    'MONTH',     '5eed0000-0000-0000-000f-000000000009', '2026-04-01', '2026-04-30', 'OPEN'),
 ('5eed0000-0000-0000-000f-00000000000f', '2026-05', 'Tháng 05/2026',    'MONTH',     '5eed0000-0000-0000-000f-000000000009', '2026-05-01', '2026-05-31', 'OPEN'),
 ('5eed0000-0000-0000-000f-000000000010', '2026-06', 'Tháng 06/2026',    'MONTH',     '5eed0000-0000-0000-000f-000000000009', '2026-06-01', '2026-06-30', 'OPEN'),
 ('5eed0000-0000-0000-000f-000000000011', '2026-07', 'Tháng 07/2026',    'MONTH',     '5eed0000-0000-0000-000f-00000000000a', '2026-07-01', '2026-07-31', 'OPEN'),
 ('5eed0000-0000-0000-000f-000000000012', '2026-08', 'Tháng 08/2026',    'MONTH',     '5eed0000-0000-0000-000f-00000000000a', '2026-08-01', '2026-08-31', 'OPEN'),
 ('5eed0000-0000-0000-000f-000000000013', '2026-09', 'Tháng 09/2026',    'MONTH',     '5eed0000-0000-0000-000f-00000000000a', '2026-09-01', '2026-09-30', 'OPEN')
ON CONFLICT DO NOTHING;

-- Focus KPIs (KPI trọng tâm kỳ): the quarters carry five headline KPIs, ranked and counted on the ranking board.
UPDATE evaluation_period
SET focus_kpi_ids = '["5eed0000-0000-0000-0005-000000000101","5eed0000-0000-0000-0005-000000000106","5eed0000-0000-0000-0005-00000000010a","5eed0000-0000-0000-0005-000000000108","5eed0000-0000-0000-0005-000000000110"]'::json
WHERE code IN ('2026-Q1', '2026-Q2', '2026-Q3') AND focus_kpi_ids IS NULL;
