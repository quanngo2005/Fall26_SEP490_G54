-- ============================================================================
-- Progest - DEV ONLY: wipe sample business data so DatabaseSeeder can rebuild it.
-- Run by hand against a development database (never production):
--   psql -U postgres -d bpms_db -f reset_dev_business_data.sql
-- Keeps roles, permissions, role grants, sidebar settings, system parameters,
-- and EF migration history.
-- ============================================================================
BEGIN;

TRUNCATE TABLE
    appeal,
    performance_evaluation_history,
    performance_contribution,
    performance_evaluation,
    risk_event,
    verified_work_result,
    verification,
    work_result_item,
    result_submission,
    work,
    actual_progress,
    target_assignment_feedback,
    target_change_log,
    employee_target_ack,
    target_assignment,
    audit_logs,
    department,
    employee,
    account,
    user_role,
    ranking_slot_quota,
    business_objective,
    objective_kpi,
    business_campaign,
    campaign_work_type,
    participant,
    campaign_customer,
    evaluation_profile_item,
    evaluation_profile,
    job_position,
    kpi_group,
    kpi_definition,
    work_type,
    kpi_definition_job_position,
    job_position_work_type,
    work_type_kpi,
    evaluation_period,
    notification,
    imported_transaction,
    import_batch_error,
    import_batch
CASCADE;

COMMIT;
