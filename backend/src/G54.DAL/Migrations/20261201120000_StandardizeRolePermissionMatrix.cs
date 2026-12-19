using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace G54.DAL.Migrations;

/// <summary>
/// Splits the generic "Trưởng phòng" job position into Trưởng phòng Giao dịch (TELLER_MANAGER) and Trưởng phòng Kinh
/// doanh (SALES_MANAGER), each running the KPIs and work types of the staff it leads, and retires DEPT_MANAGER.
/// Resets the grants of the six roles to the standard permission matrix (seed_dev_data.sql holds the same matrix for a
/// fresh database, whose roles do not exist yet when migrations run): one row per role and permission, scopes
/// Own / Dept / Branch / All, and the department head may submit their own results.
/// </summary>
[DbContext(typeof(AppDbContext))]
[Migration("20261201120000_StandardizeRolePermissionMatrix")]
public sealed class StandardizeRolePermissionMatrix : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder) => migrationBuilder.Sql("""
        INSERT INTO job_position (id, code, title, description) VALUES
         ('5eed0000-0000-0000-0006-000000000008', 'TELLER_MANAGER', 'Trưởng phòng Giao dịch',  'Quản lý phòng giao dịch và chạy KPI cá nhân'),
         ('5eed0000-0000-0000-0006-000000000009', 'SALES_MANAGER',  'Trưởng phòng Kinh doanh', 'Quản lý phòng kinh doanh và chạy KPI cá nhân')
        ON CONFLICT DO NOTHING;
        UPDATE job_position SET status = 'INACTIVE' WHERE code = 'DEPT_MANAGER' AND status = 'ACTIVE';

        INSERT INTO kpi_definition_job_position (kpi_definition_id, job_position_id)
        SELECT kjp.kpi_definition_id, head.id
        FROM kpi_definition_job_position kjp
        JOIN job_position staff ON staff.id = kjp.job_position_id
        JOIN (VALUES ('SALES', 'SALES_MANAGER'), ('TELLER', 'TELLER_MANAGER')) AS m(staff_code, head_code) ON m.staff_code = staff.code
        JOIN job_position head ON head.code = m.head_code
        ON CONFLICT DO NOTHING;

        INSERT INTO job_position_work_type (job_position_id, work_type_id)
        SELECT head.id, jpwt.work_type_id
        FROM job_position_work_type jpwt
        JOIN job_position staff ON staff.id = jpwt.job_position_id
        JOIN (VALUES ('SALES', 'SALES_MANAGER'), ('TELLER', 'TELLER_MANAGER')) AS m(staff_code, head_code) ON m.staff_code = staff.code
        JOIN job_position head ON head.code = m.head_code
        ON CONFLICT DO NOTHING;

        INSERT INTO permission (id, code, name, resource, action) VALUES
         ('5eed0000-0000-0000-0009-000000000038', 'QUEUE_COUNTER_OPERATE',   'Điều hành quầy cá nhân', 'queue_counter', 'operate'),
         ('5eed0000-0000-0000-0009-000000000039', 'QUEUE_COUNTER_SUPERVISE', 'Điều phối sảnh',         'queue_counter', 'supervise')
        ON CONFLICT DO NOTHING;

        CREATE TEMP TABLE standard_role_permission ON COMMIT DROP AS
        SELECT m.role_code, m.permission_code, m.scope
        FROM (VALUES
            -- Teller, Sales Officer: their own work, results, KPIs and evaluation.
            ('EMPLOYEE', 'WORK_READ', 'Own'), ('EMPLOYEE', 'WORK_UPDATE', 'Own'),
            ('EMPLOYEE', 'SUBMISSION_READ', 'Own'), ('EMPLOYEE', 'SUBMISSION_CREATE', 'Own'),
            ('EMPLOYEE', 'KPI_READ', 'All'), ('EMPLOYEE', 'EVALUATION_READ', 'Own'), ('EMPLOYEE', 'EMPLOYEE_READ', 'Own'),
            ('EMPLOYEE', 'HANDOVER_CREATE', 'Own'), ('EMPLOYEE', 'HANDOVER_RESPOND', 'Own'),
            ('EMPLOYEE', 'NOTIFICATION_READ', 'Own'), ('EMPLOYEE', 'CAMPAIGN_CONTACT', 'Own'), ('EMPLOYEE', 'QUEUE_COUNTER_OPERATE', 'Own'),

            -- Department head (Trưởng phòng Giao dịch / Kinh doanh): manages the department and runs a personal KPI (own work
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
            ('DEPT_MANAGER', 'QUEUE_COUNTER_SUPERVISE', 'Dept'),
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
            ('BRANCH_MANAGER', 'QUEUE_COUNTER_SUPERVISE', 'Branch'),
            ('BRANCH_MANAGER', 'TRANSACTION_IMPORT_MANAGE', 'All'), ('BRANCH_MANAGER', 'SERVICE_RATING_IMPORT_MANAGE', 'All'),
            ('BRANCH_MANAGER', 'OBJECTIVE_MANAGE', 'All'), ('BRANCH_MANAGER', 'KPI_REQUEST', 'All'), ('BRANCH_MANAGER', 'KPI_APPROVE', 'All'),
            ('BRANCH_MANAGER', 'EVALUATION_PROFILE_APPROVE', 'All'), ('BRANCH_MANAGER', 'WORK_TYPE_APPROVE', 'All'),
            ('BRANCH_MANAGER', 'EVALUATION_FINALIZE', 'Branch'),

            -- HR Officer: read-only employees, organization and evaluation results.
            ('HR_OFFICER', 'EMPLOYEE_READ', 'All'), ('HR_OFFICER', 'ORGANIZATION_READ', 'All'), ('HR_OFFICER', 'EVALUATION_READ', 'All'),
            ('HR_OFFICER', 'NOTIFICATION_READ', 'Own'),

            -- QA / Inspector: quality control, risk events, reconciliation, AI call triage, imports.
            ('VERIFIER', 'SUBMISSION_READ', 'Dept'), ('VERIFIER', 'VERIFICATION_DECIDE', 'Dept'),
            ('VERIFIER', 'KPI_READ', 'All'), ('VERIFIER', 'EVALUATION_READ', 'Own'), ('VERIFIER', 'NOTIFICATION_READ', 'Own'),
            ('VERIFIER', 'QUALITY_FLAG_CREATE', 'All'), ('VERIFIER', 'QUALITY_FLAG_READ', 'All'),
            ('VERIFIER', 'QUALITY_FLAG_REWORK', 'All'), ('VERIFIER', 'QUALITY_FLAG_DISMISS', 'All'),
            ('VERIFIER', 'QA_SAMPLE_READ', 'All'), ('VERIFIER', 'QA_SAMPLE_DECIDE', 'All'),
            ('VERIFIER', 'RISK_EVENT_CREATE', 'All'), ('VERIFIER', 'RISK_EVENT_READ', 'All'), ('VERIFIER', 'RISK_EVENT_CONFIRM', 'All'),
            ('VERIFIER', 'RISK_EVENT_DISMISS', 'All'), ('VERIFIER', 'RISK_EVENT_RESOLVE', 'All'), ('VERIFIER', 'RISK_EVENT_REVERSE', 'All'),
            ('VERIFIER', 'RECONCILIATION_READ', 'All'),
            ('VERIFIER', 'AI_REVIEW_FLAG_READ', 'All'), ('VERIFIER', 'AI_REVIEW_FLAG_REVIEW', 'All'), ('VERIFIER', 'CALL_RECORDING_PLAY', 'All'),
            ('VERIFIER', 'TRANSACTION_IMPORT_MANAGE', 'All'), ('VERIFIER', 'SERVICE_RATING_IMPORT_MANAGE', 'All')
        ) AS m(role_code, permission_code, scope)
        UNION ALL
        SELECT 'SYSTEM_ADMIN', p.code, 'All'
        FROM permission p
        WHERE p.code NOT IN ('FULL_ACCESS', 'DEPARTMENT_MANAGE', 'EMPLOYEE_MANAGE', 'JOB_POSITION_MANAGE', 'WORK_TYPE_APPROVE');

        DELETE FROM role_permission rp
        USING role r, permission p
        WHERE rp.role_id = r.id AND rp.permission_id = p.id
          AND r.code IN ('EMPLOYEE', 'DEPT_MANAGER', 'BRANCH_MANAGER', 'HR_OFFICER', 'VERIFIER', 'SYSTEM_ADMIN')
          AND NOT EXISTS (
              SELECT 1 FROM standard_role_permission s
              WHERE s.role_code = r.code AND s.permission_code = p.code AND s.scope = rp.scope);

        INSERT INTO role_permission (role_id, permission_id, scope)
        SELECT r.id, p.id, s.scope
        FROM standard_role_permission s
        JOIN role r ON r.code = s.role_code
        JOIN permission p ON p.code = s.permission_code
        ON CONFLICT DO NOTHING;
        """);

    /// <summary>
    /// Brings back the generic position and drops the head positions when nobody holds them. Of the grants, only the new
    /// one (department head submitting own results) is revoked; the removed duplicates and scope spellings were equivalent.
    /// </summary>
    protected override void Down(MigrationBuilder migrationBuilder) => migrationBuilder.Sql("""
        DELETE FROM role_permission rp USING role r, permission p
        WHERE rp.role_id = r.id AND rp.permission_id = p.id AND r.code = 'DEPT_MANAGER' AND p.code = 'SUBMISSION_CREATE';
        UPDATE job_position SET status = 'ACTIVE' WHERE code = 'DEPT_MANAGER';
        CREATE TEMP TABLE unused_head_position ON COMMIT DROP AS
        SELECT jp.id FROM job_position jp
        WHERE jp.code IN ('TELLER_MANAGER', 'SALES_MANAGER')
          AND NOT EXISTS (SELECT 1 FROM employee e WHERE e.job_position_id = jp.id)
          AND NOT EXISTS (SELECT 1 FROM evaluation_profile ep WHERE ep.job_position_id = jp.id);
        DELETE FROM kpi_definition_job_position WHERE job_position_id IN (SELECT id FROM unused_head_position);
        DELETE FROM job_position_work_type WHERE job_position_id IN (SELECT id FROM unused_head_position);
        DELETE FROM job_position WHERE id IN (SELECT id FROM unused_head_position);
        """);
}
