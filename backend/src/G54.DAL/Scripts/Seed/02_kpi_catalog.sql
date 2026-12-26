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
