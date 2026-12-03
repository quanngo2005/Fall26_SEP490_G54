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
INSERT INTO work_type_kpi (id, work_type_id, kpi_definition_id, is_required, multiplier, effective_from, value_source)
SELECT seed.id::uuid, seed.work_type_id::uuid, seed.kpi_definition_id::uuid, seed.is_required, seed.multiplier, seed.effective_from::date, seed.value_source
FROM (VALUES
 -- Classic / Gold / Platinum: multiplier 1.0 / 1.2 / 1.5 on the same KPI (KPI_CARD_CREDIT).
 ('5eed0000-0000-0000-000d-000000000008', '5eed0000-0000-0000-000c-000000000005', '5eed0000-0000-0000-0005-000000000110', TRUE, 1.0, '2026-01-01', 'COUNT'),
 ('5eed0000-0000-0000-000d-000000000009', '5eed0000-0000-0000-000c-000000000006', '5eed0000-0000-0000-0005-000000000110', TRUE, 1.2, '2026-01-01', 'COUNT'),
 ('5eed0000-0000-0000-000d-00000000000a', '5eed0000-0000-0000-000c-000000000007', '5eed0000-0000-0000-0005-000000000110', TRUE, 1.5, '2026-01-01', 'COUNT'),
 ('5eed0000-0000-0000-000d-00000000000b', '5eed0000-0000-0000-000c-000000000013', '5eed0000-0000-0000-0005-000000000123', TRUE, 1.0, '2026-01-01', 'COUNT'),
 ('5eed0000-0000-0000-000d-00000000000c', '5eed0000-0000-0000-000c-000000000008', '5eed0000-0000-0000-0005-000000000106', TRUE, 1.0, '2026-01-01', 'AMOUNT'),
 ('5eed0000-0000-0000-000d-00000000000d', '5eed0000-0000-0000-000c-000000000009', '5eed0000-0000-0000-0005-000000000108', TRUE, 1.0, '2026-01-01', 'AMOUNT'),
 ('5eed0000-0000-0000-000d-00000000000e', '5eed0000-0000-0000-000c-00000000000c', '5eed0000-0000-0000-0005-000000000109', TRUE, 1.0, '2026-01-01', 'COUNT'),
 ('5eed0000-0000-0000-000d-00000000000f', '5eed0000-0000-0000-000c-000000000015', '5eed0000-0000-0000-0005-000000000113', TRUE, 1.0, '2026-01-01', 'COUNT'),
 ('5eed0000-0000-0000-000d-000000000010', '5eed0000-0000-0000-000c-00000000000d', '5eed0000-0000-0000-0005-00000000010f', TRUE, 1.0, '2026-01-01', 'COUNT'),
 ('5eed0000-0000-0000-000d-000000000011', '5eed0000-0000-0000-000c-00000000000e', '5eed0000-0000-0000-0005-00000000010f', TRUE, 1.0, '2026-01-01', 'COUNT'),
 ('5eed0000-0000-0000-000d-000000000012', '5eed0000-0000-0000-000c-000000000011', '5eed0000-0000-0000-0005-000000000111', TRUE, 1.0, '2026-01-01', 'COUNT'),
 ('5eed0000-0000-0000-000d-000000000013', '5eed0000-0000-0000-000c-000000000014', '5eed0000-0000-0000-0005-000000000112', TRUE, 1.0, '2026-01-01', 'COUNT'),
 ('5eed0000-0000-0000-000d-000000000014', '5eed0000-0000-0000-000c-000000000014', '5eed0000-0000-0000-0005-000000000104', TRUE, 1.0, '2026-01-01', 'AMOUNT'),
 ('5eed0000-0000-0000-000d-000000000015', '5eed0000-0000-0000-000c-000000000016', '5eed0000-0000-0000-0005-00000000011e', TRUE, 1.0, '2026-01-01', 'AMOUNT'),
 ('5eed0000-0000-0000-000d-000000000016', '5eed0000-0000-0000-000c-000000000017', '5eed0000-0000-0000-0005-00000000010a', TRUE, 1.0, '2026-01-01', 'COUNT'),
 ('5eed0000-0000-0000-000d-000000000017', '5eed0000-0000-0000-000c-000000000003', '5eed0000-0000-0000-0005-00000000011d', TRUE, 1.0, '2026-01-01', 'AMOUNT')
) AS seed(id, work_type_id, kpi_definition_id, is_required, multiplier, effective_from, value_source)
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

