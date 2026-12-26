-- Master Spec seed, File 15 (BPMS-SEED-DATA-MASTER-SPEC v1.3, D20, Spec 01 §1.1, §14.B): the two approved credit KPIs
-- and Profile B. Files 02 and 13 are not touched; KPI_LOAN_DISB (Sales referral) stays in the catalog for history and
-- is not part of Profile B. LOAN_REFERRAL is not used for direct disbursement.

-- D20 codes. A code that already exists with the same definition is reused; one with a different meaning aborts the
-- seed (BLOCKED) instead of being overwritten.
INSERT INTO kpi_definition (id, kpi_group_id, code, name, description, unit, aggregation_type, direction,
                            conversion_basis, unit_size, allow_incentive, max_achievement_percent)
SELECT v.id::uuid, g.id, v.code, v.name, v.description, 'VND', v.aggregation::kpi_aggregation_type,
       'HIGHER_BETTER', 'AMOUNT', 1000000, v.allow_incentive, v.max_achievement
FROM (VALUES
 ('5eed0000-0000-0000-0005-000000000127', 'KPI_DIRECT_LOAN_DISB', 'Giải ngân trực tiếp',
  'Tổng giải ngân trực tiếp hợp lệ; mỗi giao dịch giải ngân ghi nhận đúng một lần (D20)', 'SUM', TRUE, 110::numeric),
 ('5eed0000-0000-0000-0005-000000000128', 'KPI_LOAN_OUTSTANDING', 'Dư nợ cuối kỳ',
  'Dư nợ cuối kỳ lấy từ snapshot Core Banking hợp lệ theo RM và ngày chốt (D20)', 'BALANCE', FALSE, NULL::numeric)
) AS v(id, code, name, description, aggregation, allow_incentive, max_achievement)
JOIN kpi_group g ON g.code = 'SALES'
ON CONFLICT DO NOTHING;

-- Rolling migrations back past 20261118130133 remaps every BALANCE KPI to SUM. Restore only this seed's own row (same
-- id and code); a KPI_LOAN_OUTSTANDING created by anyone else is left to the guard below.
UPDATE kpi_definition SET aggregation_type = 'BALANCE'
WHERE id = '5eed0000-0000-0000-0005-000000000128' AND code = 'KPI_LOAN_OUTSTANDING' AND aggregation_type = 'SUM';

DO $$
DECLARE
    mismatch text;
BEGIN
    SELECT string_agg(k.code || '=' || k.aggregation_type || '/' || k.direction || '/' || k.unit || '/' || g.code, ', ')
    INTO mismatch
    FROM kpi_definition k
    JOIN kpi_group g ON g.id = k.kpi_group_id
    JOIN (VALUES ('KPI_DIRECT_LOAN_DISB', 'SUM'), ('KPI_LOAN_OUTSTANDING', 'BALANCE')) AS d(code, aggregation)
      ON d.code = k.code
    WHERE k.aggregation_type::text <> d.aggregation OR k.direction <> 'HIGHER_BETTER'
       OR trim(k.unit) <> 'VND' OR g.code <> 'SALES';
    IF mismatch IS NOT NULL THEN
        RAISE EXCEPTION 'BLOCKED: D20 KPI code exists with a different definition: %', mismatch;
    END IF;
END $$;

INSERT INTO kpi_definition_job_position (kpi_definition_id, job_position_id)
SELECT k.id, p.id
FROM kpi_definition k
JOIN job_position p ON p.code IN ('SALES', 'SALES_MANAGER', 'PGD_DIRECTOR')
WHERE k.code IN ('KPI_DIRECT_LOAN_DISB', 'KPI_LOAN_OUTSTANDING')
ON CONFLICT DO NOTHING;

-- Profile B: a new version of EP-SALES from 01/01/2027; version 1 is left as it is. It stays DRAFT: the BALANCE Actual
-- source (Core Banking snapshot, BLOCK-01) has no data source or storage in the current schema, so it is not activated.
INSERT INTO evaluation_profile (id, job_position_id, code, name, description, version, effective_from, effective_to, status)
SELECT '5eed0000-0000-0000-0002-000000000006', p.id, 'EP-SALES', 'Hồ sơ đánh giá Sales - Profile B',
       'Master Spec v1.3 trọng số B: giải ngân trực tiếp 6%, dư nợ cuối kỳ 6% nhóm kinh doanh; chờ nguồn snapshot dư nợ',
       2, '2027-01-01', '2027-12-31', 'DRAFT'
FROM job_position p
WHERE p.code = 'SALES'
ON CONFLICT DO NOTHING;

-- SD-KPI-02 (21/12/2026): one SALES profile per year, effective_to inclusive as the services read it
-- (EffectiveTo >= period start). A 2025 ends 2025-12-31 and is INACTIVE today; A 2026 stays ACTIVE until
-- 2026-12-31; B 2027 stays DRAFT (SD-KPI-01). Only a profile still in its seed baseline is touched, so a
-- rerun never undoes what a user did in the application. EP-SALES-MANAGER is reconciled separately (open-ended).
UPDATE evaluation_profile SET effective_to = '2025-12-31', status = 'INACTIVE'
WHERE id = '5eed0000-0000-0000-0002-000000000003' AND effective_to IS NULL AND status = 'ACTIVE';
UPDATE evaluation_profile SET effective_to = '2026-12-31'
WHERE id = '5eed0000-0000-0000-0002-000000000001' AND effective_to IS NULL AND status = 'ACTIVE';
UPDATE evaluation_profile SET effective_to = '2027-12-31'
WHERE id = '5eed0000-0000-0000-0002-000000000006' AND effective_to IS NULL AND status = 'DRAFT';
-- SD-KPI-02 simulated approval dates (KPI Phase 2 contract §11): A 2025 approved 20/12/2024, A 2026 approved
-- 20/12/2025. B stays NULL while DRAFT. EP-SALES-MANAGER has no approved timeline, so it stays NULL (legacy gap).
UPDATE evaluation_profile SET approved_at = TIMESTAMPTZ '2024-12-20 09:00:00+07'
WHERE id = '5eed0000-0000-0000-0002-000000000003' AND approved_at IS NULL AND status = 'INACTIVE';
UPDATE evaluation_profile SET approved_at = TIMESTAMPTZ '2025-12-20 09:00:00+07'
WHERE id = '5eed0000-0000-0000-0002-000000000001' AND approved_at IS NULL AND status = 'ACTIVE';

-- Groups 70/20/10, then 17 business KPIs (2×7 + 11×6 + 4×5 = 100) and 3 + 3 quality and compliance KPIs.
INSERT INTO evaluation_profile_item (id, evaluation_profile_id, parent_item_id, kpi_definition_id, name, weight_percent, display_order)
SELECT md5('master-spec-profile-b:' || i.item_key)::uuid,
       ep.id,
       CASE WHEN i.parent_key IS NULL THEN NULL ELSE md5('master-spec-profile-b:' || i.parent_key)::uuid END,
       k.id, i.name, i.weight, i.display_order
FROM (VALUES
 ('SALES', NULL, NULL, 'Kinh doanh', 70, 1),
 ('SERVICE_QUALITY', NULL, NULL, 'Chất lượng dịch vụ', 20, 2),
 ('COMPLIANCE', NULL, NULL, 'Tuân thủ', 10, 3),
 ('KPI_CASA', 'SALES', 'KPI_CASA', NULL, 7, 1),
 ('KPI_TERM_DEP', 'SALES', 'KPI_TERM_DEP', NULL, 7, 2),
 ('KPI_AUTO_SAVING', 'SALES', 'KPI_AUTO_SAVING', NULL, 6, 3),
 ('KPI_ACC_OPEN', 'SALES', 'KPI_ACC_OPEN', NULL, 6, 4),
 ('KPI_CARD_CREDIT', 'SALES', 'KPI_CARD_CREDIT', NULL, 6, 5),
 ('KPI_CARD_DEBIT', 'SALES', 'KPI_CARD_DEBIT', NULL, 5, 6),
 ('KPI_CARD_ACTIVE', 'SALES', 'KPI_CARD_ACTIVE', NULL, 6, 7),
 ('KPI_EBANK_ACTIVE', 'SALES', 'KPI_EBANK_ACTIVE', NULL, 5, 8),
 ('KPI_QR', 'SALES', 'KPI_QR', NULL, 5, 9),
 ('KPI_INSURANCE', 'SALES', 'KPI_INSURANCE', NULL, 6, 10),
 ('KPI_INSURANCE_CNT', 'SALES', 'KPI_INSURANCE_CNT', NULL, 6, 11),
 ('KPI_FX_FEE', 'SALES', 'KPI_FX_FEE', NULL, 5, 12),
 ('KPI_NEW_CUST', 'SALES', 'KPI_NEW_CUST', NULL, 6, 13),
 ('KPI_CROSS_SELL', 'SALES', 'KPI_CROSS_SELL', NULL, 6, 14),
 ('KPI_LEAD_CONV', 'SALES', 'KPI_LEAD_CONV', NULL, 6, 15),
 ('KPI_DIRECT_LOAN_DISB', 'SALES', 'KPI_DIRECT_LOAN_DISB', NULL, 6, 16),
 ('KPI_LOAN_OUTSTANDING', 'SALES', 'KPI_LOAN_OUTSTANDING', NULL, 6, 17),
 ('KPI_CSAT', 'SERVICE_QUALITY', 'KPI_CSAT', NULL, 34, 1),
 ('KPI_1STAR_RATE', 'SERVICE_QUALITY', 'KPI_1STAR_RATE', NULL, 33, 2),
 ('KPI_COMPLAINT', 'SERVICE_QUALITY', 'KPI_COMPLAINT', NULL, 33, 3),
 ('KPI_RISK_SEVERE', 'COMPLIANCE', 'KPI_RISK_SEVERE', NULL, 34, 1),
 ('KPI_TRAINING', 'COMPLIANCE', 'KPI_TRAINING', NULL, 33, 2),
 ('KPI_DOC_COMPLIANCE', 'COMPLIANCE', 'KPI_DOC_COMPLIANCE', NULL, 33, 3)
) AS i(item_key, parent_key, kpi_code, name, weight, display_order)
JOIN evaluation_profile ep ON ep.code = 'EP-SALES' AND ep.version = 2
LEFT JOIN kpi_definition k ON k.code = i.kpi_code
ORDER BY i.parent_key NULLS FIRST, i.display_order
ON CONFLICT DO NOTHING;

-- §14.B guard: 23 scored KPIs (17 business), each sibling set totals 100, groups 70/20/10, each D20 code once and
-- KPI_LOAN_DISB absent. A violation aborts the seed rather than leaving an under-weighted profile.
DO $$
DECLARE
    profile_id uuid;
    actual text;
BEGIN
    SELECT id INTO profile_id FROM evaluation_profile WHERE code = 'EP-SALES' AND version = 2;
    IF profile_id IS NULL THEN
        RAISE EXCEPTION 'BLOCKED: Profile B (EP-SALES v2) was not created';
    END IF;

    SELECT concat_ws(',',
        (SELECT string_agg(name || '=' || weight_percent::int, '/' ORDER BY display_order)
         FROM evaluation_profile_item WHERE evaluation_profile_id = profile_id AND parent_item_id IS NULL),
        'scored=' || (SELECT count(*) FROM evaluation_profile_item
                      WHERE evaluation_profile_id = profile_id AND kpi_definition_id IS NOT NULL),
        (SELECT string_agg(g.name || ':' || c.n || '/' || c.total, ',' ORDER BY g.display_order)
         FROM evaluation_profile_item g
         JOIN LATERAL (SELECT count(*) AS n, sum(weight_percent)::int AS total
                       FROM evaluation_profile_item c WHERE c.parent_item_id = g.id) c ON TRUE
         WHERE g.evaluation_profile_id = profile_id AND g.parent_item_id IS NULL),
        (SELECT string_agg(k.code || 'x' || n, ',' ORDER BY k.code)
         FROM kpi_definition k
         LEFT JOIN LATERAL (SELECT count(*) AS n FROM evaluation_profile_item i
                            WHERE i.evaluation_profile_id = profile_id AND i.kpi_definition_id = k.id) i ON TRUE
         WHERE k.code IN ('KPI_DIRECT_LOAN_DISB', 'KPI_LOAN_DISB', 'KPI_LOAN_OUTSTANDING')))
    INTO actual;
    IF actual IS DISTINCT FROM
        'Kinh doanh=70/Chất lượng dịch vụ=20/Tuân thủ=10,scored=23,Kinh doanh:17/100,Chất lượng dịch vụ:3/100,'
        || 'Tuân thủ:3/100,KPI_DIRECT_LOAN_DISBx1,KPI_LOAN_DISBx0,KPI_LOAN_OUTSTANDINGx1' THEN
        RAISE EXCEPTION 'Profile B weights do not match Master Spec B: %', actual;
    END IF;
END $$;

-- D20 mapping (approved 20/12/2026): direct disbursement Work and its Core Banking product code. GIAI_NGAN /
-- LOAN_REFERRAL stay as they are for referral history. The mapping is in effect from 01/01/2025 so dated history
-- (D04) and the 29/12/2026 tranche of T04 find it; Profile B (scoring) still starts on 01/01/2027, so 2026 scores, built
-- on EP-SALES v1 which has no KPI_DIRECT_LOAN_DISB, do not change.
INSERT INTO work_type (id, code, name, description, product_code)
VALUES ('5eed0000-0000-0000-000c-000000000020', 'WT_DIRECT_LOAN', 'Giải ngân khoản vay trực tiếp',
        'Hồ sơ vay do RM trực tiếp xử lý; mỗi đợt giải ngân là một giao dịch riêng (D20)', 'DIRECT_LOAN_DISB')
ON CONFLICT DO NOTHING;

DO $$
BEGIN
    IF EXISTS (SELECT 1 FROM work_type WHERE (code = 'WT_DIRECT_LOAN' OR product_code = 'DIRECT_LOAN_DISB')
               AND id <> '5eed0000-0000-0000-000c-000000000020') THEN
        RAISE EXCEPTION 'BLOCKED: WT_DIRECT_LOAN / DIRECT_LOAN_DISB already exists outside File 15';
    END IF;
END $$;

INSERT INTO work_type_kpi (id, work_type_id, kpi_definition_id, is_required, multiplier, effective_from)
SELECT '5eed0000-0000-0000-000d-000000000020', '5eed0000-0000-0000-000c-000000000020', k.id, TRUE, 1.0, DATE '2025-01-01'
FROM kpi_definition k WHERE k.code = 'KPI_DIRECT_LOAN_DISB'
ON CONFLICT DO NOTHING;

INSERT INTO job_position_work_type (job_position_id, work_type_id)
SELECT p.id, '5eed0000-0000-0000-000c-000000000020' FROM job_position p WHERE p.code = 'SALES'
ON CONFLICT DO NOTHING;
