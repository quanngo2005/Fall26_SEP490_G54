using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace G54.DAL.Migrations;

/// <inheritdoc />
public partial class KpiCalculationPhase2HistorySnapshotSignedActual : Migration
{
    private static readonly string[] HistoryDepartmentColumns = ["department_id", "effective_from"];
    private static readonly string[] HistoryStartColumns = ["employee_id", "effective_from"];
    private static readonly string[] SnapshotKpiDateColumns = ["kpi_definition_id", "business_date"];
    private static readonly string[] SnapshotRevisionColumns = ["employee_id", "kpi_definition_id", "business_date", "revision"];

    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropCheckConstraint(
            name: "ck_work_result_item_raw_value",
            table: "work_result_item");

        migrationBuilder.DropCheckConstraint(
            name: "ck_work_result_item_value",
            table: "work_result_item");

        migrationBuilder.DropCheckConstraint(
            name: "ck_actual_progress_value",
            table: "actual_progress");

        migrationBuilder.AlterDatabase()
            .Annotation("Npgsql:Enum:public.actual_progress_status", "VALID,INVALID")
            .Annotation("Npgsql:Enum:public.appeal_status", "OPEN,UNDER_REVIEW,RETURNED,FORWARDED_TO_BM,FORWARDED_TO_QA,ACCEPTED,REJECTED,WITHDRAWN")
            .Annotation("Npgsql:Enum:public.business_campaign_status", "PLANNED,RUNNING,PAUSED,COMPLETED,CANCELLED")
            .Annotation("Npgsql:Enum:public.business_objective_status", "DRAFT,ACTIVE,CLOSED,CANCELLED")
            .Annotation("Npgsql:Enum:public.campaign_contact_status", "NOT_CONTACTED,CALLED,APPOINTMENT_SET,MET,CLOSED")
            .Annotation("Npgsql:Enum:public.department_level_type", "BRANCH,DEPARTMENT,TEAM")
            .Annotation("Npgsql:Enum:public.employee_status", "ACTIVE,INACTIVE,ON_LEAVE,TERMINATED,PENDING_RESIGNATION")
            .Annotation("Npgsql:Enum:public.evaluation_profile_status", "DRAFT,ACTIVE,INACTIVE,ARCHIVED,PENDING_APPROVAL,REJECTED")
            .Annotation("Npgsql:Enum:public.handover_status", "PENDING,ACCEPTED,REJECTED,CANCELLED")
            .Annotation("Npgsql:Enum:public.kpi_aggregation_type", "SUM,RATIO,AVG,NO_AGGREGATION,BALANCE")
            .Annotation("Npgsql:Enum:public.kpi_direction", "HIGHER_BETTER,LOWER_BETTER,ON_TARGET")
            .Annotation("Npgsql:Enum:public.kpi_status", "DRAFT,ACTIVE,INACTIVE,ARCHIVED,PENDING_APPROVAL,REJECTED")
            .Annotation("Npgsql:Enum:public.performance_evaluation_history_action", "CALCULATED,STATUS_CHANGED,APPROVED,DISPUTED,DISPUTE_WITHDRAWN,APPEAL_RESOLVED")
            .Annotation("Npgsql:Enum:public.performance_evaluation_status", "DRAFT,DISPUTED,CALCULATED,SUBMITTED,FINAL")
            .Annotation("Npgsql:Enum:public.period_status", "OPEN,IN_REVIEW,LOCKED,CLOSED")
            .Annotation("Npgsql:Enum:public.period_type", "YEAR,HALF_YEAR,QUARTER,MONTH,WEEK,DAY")
            .Annotation("Npgsql:Enum:public.record_status", "ACTIVE,INACTIVE,ARCHIVED")
            .Annotation("Npgsql:Enum:public.risk_event_severity", "LOW,MEDIUM,HIGH,CRITICAL")
            .Annotation("Npgsql:Enum:public.risk_event_status", "OPEN,CONFIRMED,DISMISSED,RESOLVED")
            .Annotation("Npgsql:Enum:public.submission_status", "DRAFT,SUBMITTED,UNDER_REVIEW,APPROVED,REJECTED,WITHDRAWN")
            .Annotation("Npgsql:Enum:public.target_assignment_feedback_type", "CONFIRM,COMMENT")
            .Annotation("Npgsql:Enum:public.target_assignment_status", "DRAFT,ACTIVE,SUPERSEDED,CLOSED")
            .Annotation("Npgsql:Enum:public.target_split_dimension", "ORG,PERIOD")
            .Annotation("Npgsql:Enum:public.verification_decision", "PENDING,APPROVED,REJECTED,NEED_MORE_INFO")
            .Annotation("Npgsql:Enum:public.verified_result_status", "VALID,INVALID")
            .Annotation("Npgsql:Enum:public.work_priority", "LOW,MEDIUM,HIGH,CRITICAL")
            .Annotation("Npgsql:Enum:public.work_status", "NEW,IN_PROGRESS,HANDED_OVER,SUBMITTED,VERIFIED,REJECTED,DONE,CANCELLED,OVERDUE")
            .Annotation("Npgsql:PostgresExtension:btree_gist", ",,")
            .Annotation("Npgsql:PostgresExtension:pgcrypto", ",,")
            .OldAnnotation("Npgsql:Enum:public.actual_progress_status", "VALID,INVALID")
            .OldAnnotation("Npgsql:Enum:public.appeal_status", "OPEN,UNDER_REVIEW,RETURNED,FORWARDED_TO_BM,FORWARDED_TO_QA,ACCEPTED,REJECTED,WITHDRAWN")
            .OldAnnotation("Npgsql:Enum:public.business_campaign_status", "PLANNED,RUNNING,PAUSED,COMPLETED,CANCELLED")
            .OldAnnotation("Npgsql:Enum:public.business_objective_status", "DRAFT,ACTIVE,CLOSED,CANCELLED")
            .OldAnnotation("Npgsql:Enum:public.campaign_contact_status", "NOT_CONTACTED,CALLED,APPOINTMENT_SET,MET,CLOSED")
            .OldAnnotation("Npgsql:Enum:public.department_level_type", "BRANCH,DEPARTMENT,TEAM")
            .OldAnnotation("Npgsql:Enum:public.employee_status", "ACTIVE,INACTIVE,ON_LEAVE,TERMINATED,PENDING_RESIGNATION")
            .OldAnnotation("Npgsql:Enum:public.evaluation_profile_status", "DRAFT,ACTIVE,INACTIVE,ARCHIVED,PENDING_APPROVAL,REJECTED")
            .OldAnnotation("Npgsql:Enum:public.handover_status", "PENDING,ACCEPTED,REJECTED,CANCELLED")
            .OldAnnotation("Npgsql:Enum:public.kpi_aggregation_type", "SUM,RATIO,AVG,NO_AGGREGATION,BALANCE")
            .OldAnnotation("Npgsql:Enum:public.kpi_direction", "HIGHER_BETTER,LOWER_BETTER,ON_TARGET")
            .OldAnnotation("Npgsql:Enum:public.kpi_status", "DRAFT,ACTIVE,INACTIVE,ARCHIVED,PENDING_APPROVAL,REJECTED")
            .OldAnnotation("Npgsql:Enum:public.performance_evaluation_history_action", "CALCULATED,STATUS_CHANGED,APPROVED,DISPUTED,DISPUTE_WITHDRAWN,APPEAL_RESOLVED")
            .OldAnnotation("Npgsql:Enum:public.performance_evaluation_status", "DRAFT,DISPUTED,CALCULATED,SUBMITTED,FINAL")
            .OldAnnotation("Npgsql:Enum:public.period_status", "OPEN,IN_REVIEW,LOCKED,CLOSED")
            .OldAnnotation("Npgsql:Enum:public.period_type", "YEAR,HALF_YEAR,QUARTER,MONTH,WEEK,DAY")
            .OldAnnotation("Npgsql:Enum:public.record_status", "ACTIVE,INACTIVE,ARCHIVED")
            .OldAnnotation("Npgsql:Enum:public.risk_event_severity", "LOW,MEDIUM,HIGH,CRITICAL")
            .OldAnnotation("Npgsql:Enum:public.risk_event_status", "OPEN,CONFIRMED,DISMISSED,RESOLVED")
            .OldAnnotation("Npgsql:Enum:public.submission_status", "DRAFT,SUBMITTED,UNDER_REVIEW,APPROVED,REJECTED,WITHDRAWN")
            .OldAnnotation("Npgsql:Enum:public.target_assignment_feedback_type", "CONFIRM,COMMENT")
            .OldAnnotation("Npgsql:Enum:public.target_assignment_status", "DRAFT,ACTIVE,SUPERSEDED,CLOSED")
            .OldAnnotation("Npgsql:Enum:public.target_split_dimension", "ORG,PERIOD")
            .OldAnnotation("Npgsql:Enum:public.verification_decision", "PENDING,APPROVED,REJECTED,NEED_MORE_INFO")
            .OldAnnotation("Npgsql:Enum:public.verified_result_status", "VALID,INVALID")
            .OldAnnotation("Npgsql:Enum:public.work_priority", "LOW,MEDIUM,HIGH,CRITICAL")
            .OldAnnotation("Npgsql:Enum:public.work_status", "NEW,IN_PROGRESS,HANDED_OVER,SUBMITTED,VERIFIED,REJECTED,DONE,CANCELLED,OVERDUE")
            .OldAnnotation("Npgsql:PostgresExtension:pgcrypto", ",,");

        migrationBuilder.AddColumn<bool>(
            name: "allows_negative_actual",
            table: "kpi_definition",
            type: "boolean",
            nullable: false,
            defaultValue: false);

        migrationBuilder.AddColumn<DateTimeOffset>(
            name: "approved_at",
            table: "evaluation_profile",
            type: "timestamp with time zone",
            nullable: true);

        migrationBuilder.CreateTable(
            name: "employee_department_history",
            columns: table => new
            {
                id = table.Column<Guid>(type: "uuid", nullable: false, defaultValueSql: "gen_random_uuid()"),
                employee_id = table.Column<Guid>(type: "uuid", nullable: false),
                department_id = table.Column<Guid>(type: "uuid", nullable: false),
                effective_from = table.Column<DateOnly>(type: "date", nullable: false),
                effective_to = table.Column<DateOnly>(type: "date", nullable: true),
                created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false, defaultValueSql: "now()")
            },
            constraints: table =>
            {
                table.PrimaryKey("employee_department_history_pkey", x => x.id);
                table.CheckConstraint("ck_employee_department_history_range", "effective_to IS NULL OR effective_to > effective_from");
                table.ForeignKey(
                    name: "fk_employee_department_history_department",
                    column: x => x.department_id,
                    principalTable: "department",
                    principalColumn: "id",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "fk_employee_department_history_employee",
                    column: x => x.employee_id,
                    principalTable: "employee",
                    principalColumn: "id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateTable(
            name: "kpi_balance_snapshot",
            columns: table => new
            {
                id = table.Column<Guid>(type: "uuid", nullable: false, defaultValueSql: "gen_random_uuid()"),
                employee_id = table.Column<Guid>(type: "uuid", nullable: false),
                kpi_definition_id = table.Column<Guid>(type: "uuid", nullable: false),
                business_date = table.Column<DateOnly>(type: "date", nullable: false),
                revision = table.Column<int>(type: "integer", nullable: false),
                balance_value = table.Column<decimal>(type: "numeric(18,4)", precision: 18, scale: 4, nullable: false),
                source_reference = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                change_reason = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false, defaultValueSql: "now()"),
                created_by_employee_id = table.Column<Guid>(type: "uuid", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("kpi_balance_snapshot_pkey", x => x.id);
                table.CheckConstraint("ck_kpi_balance_snapshot_change_reason", "revision = 1 OR (change_reason IS NOT NULL AND btrim(change_reason) <> '')");
                table.CheckConstraint("ck_kpi_balance_snapshot_revision", "revision > 0");
                table.CheckConstraint("ck_kpi_balance_snapshot_source", "btrim(source_reference) <> ''");
                table.ForeignKey(
                    name: "fk_kpi_balance_snapshot_created_by",
                    column: x => x.created_by_employee_id,
                    principalTable: "employee",
                    principalColumn: "id",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "fk_kpi_balance_snapshot_employee",
                    column: x => x.employee_id,
                    principalTable: "employee",
                    principalColumn: "id",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "fk_kpi_balance_snapshot_kpi",
                    column: x => x.kpi_definition_id,
                    principalTable: "kpi_definition",
                    principalColumn: "id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateIndex(
            name: "ix_employee_department_history_department",
            table: "employee_department_history",
            columns: HistoryDepartmentColumns);

        migrationBuilder.CreateIndex(
            name: "uq_employee_department_history_start",
            table: "employee_department_history",
            columns: HistoryStartColumns,
            unique: true);

        migrationBuilder.CreateIndex(
            name: "ix_kpi_balance_snapshot_created_by",
            table: "kpi_balance_snapshot",
            column: "created_by_employee_id");

        migrationBuilder.CreateIndex(
            name: "ix_kpi_balance_snapshot_kpi_date",
            table: "kpi_balance_snapshot",
            columns: SnapshotKpiDateColumns);

        migrationBuilder.CreateIndex(
            name: "uq_kpi_balance_snapshot_revision",
            table: "kpi_balance_snapshot",
            columns: SnapshotRevisionColumns,
            unique: true);

        migrationBuilder.Sql(UpSql);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        // AD-06: refuse before any destructive step when data cannot be represented by the previous schema.
        migrationBuilder.Sql(DownGuardSql);
        migrationBuilder.Sql(DownFunctionsSql);

        migrationBuilder.DropTable(
            name: "employee_department_history");

        migrationBuilder.DropTable(
            name: "kpi_balance_snapshot");

        migrationBuilder.DropColumn(
            name: "allows_negative_actual",
            table: "kpi_definition");

        migrationBuilder.DropColumn(
            name: "approved_at",
            table: "evaluation_profile");

        // btree_gist stays installed: it may be shared by other objects (AD-05).

        migrationBuilder.AddCheckConstraint(
            name: "ck_work_result_item_raw_value",
            table: "work_result_item",
            sql: "raw_value >= 0");

        migrationBuilder.AddCheckConstraint(
            name: "ck_work_result_item_value",
            table: "work_result_item",
            sql: "value >= 0");

        migrationBuilder.AddCheckConstraint(
            name: "ck_actual_progress_value",
            table: "actual_progress",
            sql: "value >= 0");
    }
    // ---- KPI-CALC Phase 2 hand-written SQL (CP-D04/05/06, AD-01..06) ----------------------------------------

    private const string UpSql = """
        -- AD-05: one department per employee and day; adjacent [from, to) intervals are allowed.
        ALTER TABLE employee_department_history
            ADD CONSTRAINT ex_employee_department_history_no_overlap
            EXCLUDE USING gist (employee_id WITH =, daterange(effective_from, effective_to, '[)') WITH &&);

        -- CP-D06: sign and denominator rules read KPI metadata, which a CHECK constraint cannot do.
        CREATE OR REPLACE FUNCTION validate_actual_progress()
        RETURNS TRIGGER
        LANGUAGE plpgsql
        AS $$
        DECLARE
            a kpi_aggregation_type;
            signed BOOLEAN;
            p_start DATE;
            p_end DATE;
        BEGIN
            SELECT k.aggregation_type, k.allows_negative_actual, ep.start_date, ep.end_date
            INTO a, signed, p_start, p_end
            FROM target_assignment t
            JOIN kpi_definition k ON k.id = t.kpi_definition_id
            JOIN evaluation_period ep ON ep.id = t.evaluation_period_id
            WHERE t.id = NEW.target_assignment_id;

            IF a = 'RATIO' THEN
                IF NEW.denominator IS NULL OR NEW.denominator <= 0 THEN
                    RAISE EXCEPTION 'RATIO ActualProgress requires denominator > 0';
                END IF;
            ELSIF a <> 'AVG' AND NEW.denominator IS NOT NULL THEN
                -- AVG keeps the day's observation count (> 0 via ck_actual_progress_denominator).
                RAISE EXCEPTION 'Only RATIO and AVG ActualProgress may have a denominator';
            END IF;

            IF NEW.value < 0 AND NOT (a = 'SUM' AND signed) THEN
                RAISE EXCEPTION 'ActualProgress.value must be >= 0 unless the KPI is a signed SUM (allows_negative_actual)'
                    USING ERRCODE = 'check_violation';
            END IF;

            IF NEW.progress_date < p_start OR NEW.progress_date > p_end THEN
                RAISE EXCEPTION 'ActualProgress.progress_date must fall inside its TargetAssignment period';
            END IF;

            RETURN NEW;
        END;
        $$;

        CREATE OR REPLACE FUNCTION validate_work_result_item_sign()
        RETURNS TRIGGER
        LANGUAGE plpgsql
        AS $$
        DECLARE
            a kpi_aggregation_type;
            signed BOOLEAN;
        BEGIN
            IF NEW.value >= 0 AND NEW.raw_value >= 0 THEN
                RETURN NEW;
            END IF;

            SELECT k.aggregation_type, k.allows_negative_actual
            INTO a, signed
            FROM actual_progress ap
            JOIN target_assignment t ON t.id = ap.target_assignment_id
            JOIN kpi_definition k ON k.id = t.kpi_definition_id
            WHERE ap.id = NEW.actual_progress_id;

            IF NOT (a = 'SUM' AND signed) THEN
                RAISE EXCEPTION 'WorkResultItem value/raw_value must be >= 0 unless the KPI is a signed SUM (allows_negative_actual)'
                    USING ERRCODE = 'check_violation';
            END IF;
            RETURN NEW;
        END;
        $$;

        CREATE TRIGGER trg_validate_work_result_item_sign
        BEFORE INSERT OR UPDATE ON work_result_item
        FOR EACH ROW EXECUTE FUNCTION validate_work_result_item_sign();

        -- Invalidating a result takes its raw amount out of the day; only unsigned KPIs are floored at 0.
        CREATE OR REPLACE FUNCTION invalidate_source_actual_progress()
        RETURNS TRIGGER
        LANGUAGE plpgsql
        AS $$
        BEGIN
            IF NEW.status = 'INVALID' AND OLD.status IS DISTINCT FROM NEW.status THEN
                UPDATE actual_progress ap
                SET value = CASE
                        WHEN k.aggregation_type = 'SUM' AND k.allows_negative_actual THEN ap.value - s.amount
                        ELSE GREATEST(ap.value - s.amount, 0)
                    END,
                    denominator = CASE
                        WHEN ap.denominator IS NULL THEN NULL
                        WHEN ap.denominator - COALESCE(s.denominator, 0) > 0 THEN ap.denominator - COALESCE(s.denominator, 0)
                        ELSE ap.denominator
                    END,
                    status = CASE
                        WHEN EXISTS (
                            SELECT 1
                            FROM work_result_item other
                            JOIN verified_work_result v ON v.id = other.verified_work_result_id
                            WHERE other.actual_progress_id = ap.id AND v.status = 'VALID')
                        THEN ap.status
                        ELSE 'INVALID'::actual_progress_status
                    END,
                    updated_at = now()
                FROM (
                    SELECT actual_progress_id, SUM(raw_value) AS amount, SUM(denominator) AS denominator
                    FROM work_result_item
                    WHERE verified_work_result_id = NEW.id
                    GROUP BY actual_progress_id
                ) s,
                target_assignment t,
                kpi_definition k
                WHERE ap.id = s.actual_progress_id
                  AND t.id = ap.target_assignment_id
                  AND k.id = t.kpi_definition_id;
            END IF;
            RETURN NEW;
        END;
        $$;

        -- CP-D05: snapshots are append-only; a correction is the next revision of the same employee, KPI and date.
        CREATE OR REPLACE FUNCTION validate_kpi_balance_snapshot()
        RETURNS TRIGGER
        LANGUAGE plpgsql
        AS $$
        DECLARE
            a kpi_aggregation_type;
            signed BOOLEAN;
            previous INTEGER;
        BEGIN
            IF TG_OP <> 'INSERT' THEN
                RAISE EXCEPTION 'KpiBalanceSnapshot is append-only; record a new revision instead';
            END IF;

            SELECT k.aggregation_type, k.allows_negative_actual INTO a, signed
            FROM kpi_definition k WHERE k.id = NEW.kpi_definition_id;
            IF a IS DISTINCT FROM 'BALANCE' THEN
                RAISE EXCEPTION 'KpiBalanceSnapshot requires a BALANCE KPI';
            END IF;
            IF NEW.balance_value < 0 AND NOT signed THEN
                RAISE EXCEPTION 'KpiBalanceSnapshot.balance_value must be >= 0 for this KPI' USING ERRCODE = 'check_violation';
            END IF;

            SELECT MAX(s.revision) INTO previous
            FROM kpi_balance_snapshot s
            WHERE s.employee_id = NEW.employee_id
              AND s.kpi_definition_id = NEW.kpi_definition_id
              AND s.business_date = NEW.business_date;
            IF NEW.revision <> COALESCE(previous, 0) + 1 THEN
                RAISE EXCEPTION 'KpiBalanceSnapshot revision must be % for this employee, KPI and date', COALESCE(previous, 0) + 1
                    USING ERRCODE = 'unique_violation';
            END IF;
            RETURN NEW;
        END;
        $$;

        CREATE TRIGGER trg_validate_kpi_balance_snapshot
        BEFORE INSERT OR UPDATE OR DELETE ON kpi_balance_snapshot
        FOR EACH ROW EXECUTE FUNCTION validate_kpi_balance_snapshot();

        -- CP-D06 / AD-01: CASA is the signed net-movement KPI confirmed by the Master Spec (T05). Matched by business code.
        UPDATE kpi_definition
        SET allows_negative_actual = TRUE
        WHERE code = 'KPI_CASA' AND aggregation_type = 'SUM';
        """;

    private const string DownGuardSql = """
        DO $$
        DECLARE
            blockers TEXT := '';
        BEGIN
            IF EXISTS (SELECT 1 FROM actual_progress WHERE value < 0) THEN
                blockers := blockers || ' actual_progress có Actual âm;';
            END IF;
            IF EXISTS (SELECT 1 FROM work_result_item WHERE value < 0 OR raw_value < 0) THEN
                blockers := blockers || ' work_result_item có giá trị âm;';
            END IF;
            IF EXISTS (
                SELECT 1
                FROM actual_progress ap
                JOIN target_assignment t ON t.id = ap.target_assignment_id
                JOIN kpi_definition k ON k.id = t.kpi_definition_id
                WHERE k.aggregation_type <> 'RATIO' AND ap.denominator IS NOT NULL) THEN
                blockers := blockers || ' actual_progress AVG có denominator;';
            END IF;
            IF EXISTS (SELECT 1 FROM kpi_balance_snapshot) THEN
                blockers := blockers || ' kpi_balance_snapshot có dữ liệu;';
            END IF;
            IF EXISTS (SELECT 1 FROM employee_department_history) THEN
                blockers := blockers || ' employee_department_history có dữ liệu;';
            END IF;
            IF EXISTS (SELECT 1 FROM evaluation_profile WHERE approved_at IS NOT NULL) THEN
                blockers := blockers || ' evaluation_profile.approved_at có dữ liệu;';
            END IF;
            -- The KPI_CASA flag is set by Up itself and holds no user data; Down's column drop reverts it. Any other
            -- flag was turned on by a person and would be lost silently, so it blocks.
            IF EXISTS (SELECT 1 FROM kpi_definition
                       WHERE allows_negative_actual AND NOT (code = 'KPI_CASA' AND aggregation_type = 'SUM')) THEN
                blockers := blockers || ' kpi_definition.allows_negative_actual đang bật;';
            END IF;

            IF blockers <> '' THEN
                RAISE EXCEPTION 'Rollback KpiCalculationPhase2HistorySnapshotSignedActual bị chặn để bảo toàn dữ liệu:% Hãy sao lưu và xử lý các dữ liệu này trước khi rollback; migration không tự xóa hay sửa dữ liệu.', blockers;
            END IF;
        END;
        $$;
        """;

    // Previous bodies: validate_actual_progress from 20261021121052, invalidate_source_actual_progress from 20261105150000.
    private const string DownFunctionsSql = """
        DROP TRIGGER IF EXISTS trg_validate_work_result_item_sign ON work_result_item;
        DROP FUNCTION IF EXISTS validate_work_result_item_sign();
        DROP FUNCTION IF EXISTS validate_kpi_balance_snapshot() CASCADE;

        CREATE OR REPLACE FUNCTION validate_actual_progress()
        RETURNS TRIGGER
        LANGUAGE plpgsql
        AS $$
        DECLARE
            a kpi_aggregation_type;
            p_start DATE;
            p_end DATE;
        BEGIN
            SELECT k.aggregation_type, ep.start_date, ep.end_date
            INTO a, p_start, p_end
            FROM target_assignment t
            JOIN kpi_definition k ON k.id = t.kpi_definition_id
            JOIN evaluation_period ep ON ep.id = t.evaluation_period_id
            WHERE t.id = NEW.target_assignment_id;

            IF a = 'RATIO' THEN
                IF NEW.denominator IS NULL OR NEW.denominator <= 0 THEN
                    RAISE EXCEPTION 'RATIO ActualProgress requires denominator > 0';
                END IF;
            ELSE
                IF NEW.denominator IS NOT NULL THEN
                    RAISE EXCEPTION 'Non-RATIO ActualProgress must not have denominator';
                END IF;
            END IF;

            IF NEW.progress_date < p_start OR NEW.progress_date > p_end THEN
                RAISE EXCEPTION 'ActualProgress.progress_date must fall inside its TargetAssignment period';
            END IF;

            RETURN NEW;
        END;
        $$;

        CREATE OR REPLACE FUNCTION invalidate_source_actual_progress()
        RETURNS TRIGGER
        LANGUAGE plpgsql
        AS $$
        BEGIN
            IF NEW.status = 'INVALID' AND OLD.status IS DISTINCT FROM NEW.status THEN
                UPDATE actual_progress ap
                SET value = GREATEST(ap.value - s.amount, 0),
                    denominator = CASE
                        WHEN ap.denominator IS NULL THEN NULL
                        WHEN ap.denominator - COALESCE(s.denominator, 0) > 0 THEN ap.denominator - COALESCE(s.denominator, 0)
                        ELSE ap.denominator
                    END,
                    status = CASE
                        WHEN EXISTS (
                            SELECT 1
                            FROM work_result_item other
                            JOIN verified_work_result v ON v.id = other.verified_work_result_id
                            WHERE other.actual_progress_id = ap.id AND v.status = 'VALID')
                        THEN ap.status
                        ELSE 'INVALID'::actual_progress_status
                    END,
                    updated_at = now()
                FROM (
                    SELECT actual_progress_id, SUM(raw_value) AS amount, SUM(denominator) AS denominator
                    FROM work_result_item
                    WHERE verified_work_result_id = NEW.id
                    GROUP BY actual_progress_id
                ) s
                WHERE ap.id = s.actual_progress_id;
            END IF;
            RETURN NEW;
        END;
        $$;
        """;
}
