-- Removes the acceptance fixture rows of 01_dashboard.sql (and the account-creation demo employee) by their
-- exact keys. DatabaseSeeder runs it before the development seed in both modes: the default (demo) seed keeps no fixture
-- data, and the acceptance seed re-creates the fixture fresh, so moving CURRENT_DATE into a new month or year never
-- updates a row that still points at an earlier period. NV046-SO / NV047-SO themselves are Master Spec RMs and stay.
-- Rows derived from a fixture row (ledger items, contributions, QA flags) go with it; nothing else is touched.

CREATE TEMP TABLE fixture_work ON COMMIT DROP AS
SELECT md5('accept-work:' || code)::uuid AS id
FROM unnest(ARRAY['W-ACCEPT-SO-01', 'W-ACCEPT-SO-02', 'W-ACCEPT-SO-03', 'W-ACCEPT-SO-04', 'W-ACCEPT-SO-05',
                  'W-ACCEPT-SO-06', 'W-ACCEPT-SO-07', 'W-ACCEPT-SO-08']) AS code;

CREATE TEMP TABLE fixture_target ON COMMIT DROP AS
SELECT t.id
FROM target_assignment t
JOIN unnest(ARRAY['so1-dep', 'so1-card', 'so1-csat', 'so2-dep', 'so1-dep-history']) AS k(key)
  ON t.id = md5('accept-target:' || k.key || ':' || t.evaluation_period_id)::uuid;

CREATE TEMP TABLE fixture_actual ON COMMIT DROP AS
SELECT a.id
FROM actual_progress a
WHERE a.target_assignment_id IN (SELECT id FROM fixture_target)
   OR a.id IN (SELECT md5('accept-actual:' || key)::uuid
               FROM unnest(ARRAY['so1-dep', 'so1-card', 'so1-csat-1', 'so1-csat-2', 'so1-csat-3', 'so2-dep',
                                 'so1-dep-history-1', 'so1-dep-history-2', 'so1-dep-history-3',
                                 'so1-dep-history-4', 'so1-dep-history-5']) AS key);

CREATE TEMP TABLE fixture_evaluation ON COMMIT DROP AS
SELECT v.id
FROM performance_evaluation v
WHERE v.id = md5('accept-evaluation:' || v.employee_id || ':' || v.evaluation_period_id)::uuid;

CREATE TEMP TABLE fixture_result ON COMMIT DROP AS
SELECT r.id
FROM verified_work_result r
WHERE r.verification_id IN (SELECT v.id FROM verification v
                            JOIN result_submission s ON s.id = v.result_submission_id
                            WHERE s.work_id IN (SELECT id FROM fixture_work))
   OR r.work_transaction_id IN (SELECT id FROM work_transaction WHERE work_id IN (SELECT id FROM fixture_work));

-- S04 risk event states of 02_extra_cases.sql, with what a calculation or upload attached to them.
DELETE FROM performance_contribution
WHERE risk_event_id IN (SELECT md5('accept-risk:' || s)::uuid FROM unnest(ARRAY['OPEN', 'DISMISSED', 'RESOLVED']) AS s);
DELETE FROM evidence
WHERE risk_event_id IN (SELECT md5('accept-risk:' || s)::uuid FROM unnest(ARRAY['OPEN', 'DISMISSED', 'RESOLVED']) AS s);
DELETE FROM risk_event
WHERE id IN (SELECT md5('accept-risk:' || s)::uuid FROM unnest(ARRAY['OPEN', 'DISMISSED', 'RESOLVED']) AS s);

DELETE FROM work_result_item
WHERE verified_work_result_id IN (SELECT id FROM fixture_result) OR actual_progress_id IN (SELECT id FROM fixture_actual);
DELETE FROM verified_work_result WHERE id IN (SELECT id FROM fixture_result);
DELETE FROM performance_contribution
WHERE performance_evaluation_id IN (SELECT id FROM fixture_evaluation) OR actual_progress_id IN (SELECT id FROM fixture_actual);
DELETE FROM appeal
WHERE id = md5('accept-appeal:W-ACCEPT-SO-07')::uuid
   OR performance_evaluation_id IN (SELECT id FROM fixture_evaluation)
   OR work_id IN (SELECT id FROM fixture_work);
DELETE FROM performance_evaluation WHERE id IN (SELECT id FROM fixture_evaluation);
DELETE FROM actual_progress WHERE id IN (SELECT id FROM fixture_actual);
DELETE FROM target_assignment WHERE id IN (SELECT id FROM fixture_target);

DELETE FROM quality_flag
WHERE result_submission_id IN (SELECT id FROM result_submission WHERE work_id IN (SELECT id FROM fixture_work));
DELETE FROM qa_sample
WHERE result_submission_id IN (SELECT id FROM result_submission WHERE work_id IN (SELECT id FROM fixture_work));
-- result_submission, verification, work_transaction, work_activity, checklist and handovers cascade from the work.
DELETE FROM work WHERE id IN (SELECT id FROM fixture_work);

-- Service ratings cascade from their import batches.
DELETE FROM import_batch WHERE id IN (md5('accept-rating-batch')::uuid, md5('accept-transaction-batch')::uuid,
    md5('chau-rating-batch')::uuid);

DELETE FROM employee_target_ack a
USING employee e
WHERE e.id = a.employee_id AND e.employee_code = 'NV046-SO'
  AND a.id = md5('accept-ack:NV046-SO:' || a.year)::uuid;

-- Account-creation demo (acceptance only): kept as a row because accounts and audit data may reference it, but not an
-- active SALES of CN-HN, so the operational roster is the 28 RM of Master Spec 04.
UPDATE employee SET status = 'INACTIVE', updated_at = now()
WHERE employee_code = 'DEMO-F1-NO-ACCOUNT' AND status <> 'INACTIVE';
