using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace G54.DAL.Migrations;

/// <inheritdoc />
public partial class AddTargetKind : Migration
{
    private static readonly string[] ActiveDepartmentColumns = ["kpi_definition_id", "department_id", "evaluation_period_id", "target_kind"];
    private static readonly string[] ActiveEmployeeColumns = ["kpi_definition_id", "employee_id", "evaluation_period_id", "target_kind"];
    private static readonly string[] VersionDepartmentColumns = ["kpi_definition_id", "department_id", "evaluation_period_id", "version", "target_kind"];
    private static readonly string[] VersionEmployeeColumns = ["kpi_definition_id", "employee_id", "evaluation_period_id", "version", "target_kind"];
    private static readonly string[] OldActiveDepartmentColumns = ["kpi_definition_id", "department_id", "evaluation_period_id"];
    private static readonly string[] OldActiveEmployeeColumns = ["kpi_definition_id", "employee_id", "evaluation_period_id"];
    private static readonly string[] OldVersionDepartmentColumns = ["kpi_definition_id", "department_id", "evaluation_period_id", "version"];
    private static readonly string[] OldVersionEmployeeColumns = ["kpi_definition_id", "employee_id", "evaluation_period_id", "version"];

    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropIndex(
            name: "uq_target_assignment_active_department",
            table: "target_assignment");

        migrationBuilder.DropIndex(
            name: "uq_target_assignment_active_employee",
            table: "target_assignment");

        migrationBuilder.DropIndex(
            name: "uq_target_assignment_version_department",
            table: "target_assignment");

        migrationBuilder.DropIndex(
            name: "uq_target_assignment_version_employee",
            table: "target_assignment");

        migrationBuilder.AddColumn<string>(
            name: "target_kind",
            table: "target_assignment",
            type: "character varying(10)",
            maxLength: 10,
            nullable: false,
            defaultValue: "PRIMARY");

        migrationBuilder.CreateIndex(
            name: "uq_target_assignment_active_department",
            table: "target_assignment",
            columns: ActiveDepartmentColumns,
            unique: true,
            filter: "((department_id IS NOT NULL) AND (status = 'ACTIVE'::target_assignment_status))");

        migrationBuilder.CreateIndex(
            name: "uq_target_assignment_active_employee",
            table: "target_assignment",
            columns: ActiveEmployeeColumns,
            unique: true,
            filter: "((employee_id IS NOT NULL) AND (status = 'ACTIVE'::target_assignment_status))");

        migrationBuilder.CreateIndex(
            name: "uq_target_assignment_version_department",
            table: "target_assignment",
            columns: VersionDepartmentColumns,
            unique: true,
            filter: "(department_id IS NOT NULL)");

        migrationBuilder.CreateIndex(
            name: "uq_target_assignment_version_employee",
            table: "target_assignment",
            columns: VersionEmployeeColumns,
            unique: true,
            filter: "(employee_id IS NOT NULL)");

        migrationBuilder.AddCheckConstraint(
            name: "ck_target_assignment_kind",
            table: "target_assignment",
            sql: "target_kind IN ('PRIMARY', 'SECONDARY')");
        migrationBuilder.Sql("""
CREATE OR REPLACE FUNCTION validate_target_children_sum()
RETURNS TRIGGER LANGUAGE plpgsql AS $$
DECLARE
    check_id UUID;
    p_kpi kpi_aggregation_type;
    child_sum_by_dim RECORD;
    parent_target NUMERIC(30,4);
    p_status target_assignment_status;
    p_kind VARCHAR(10);
BEGIN
    FOREACH check_id IN ARRAY ARRAY[
        COALESCE(NEW.parent_assignment_id, OLD.parent_assignment_id),
        CASE WHEN TG_OP = 'DELETE' THEN NULL ELSE NEW.id END
    ] LOOP
        CONTINUE WHEN check_id IS NULL;

        SELECT k.aggregation_type, t.target_value, t.status, t.target_kind
        INTO p_kpi, parent_target, p_status, p_kind
        FROM target_assignment t
        JOIN kpi_definition k ON k.id = t.kpi_definition_id
        WHERE t.id = check_id;

        CONTINUE WHEN NOT FOUND OR p_kpi <> 'SUM' OR p_status <> 'ACTIVE';

        -- each split_dimension group separately, and only the children of the parent's kind (a secondary
        -- target never counts toward the primary one, D: lock / flex)
        FOR child_sum_by_dim IN
            SELECT COALESCE(split_dimension::text, 'NONE') as split_dim,
                   COUNT(*) as child_count,
                   COALESCE(SUM(target_value), 0) as total
            FROM target_assignment
            WHERE parent_assignment_id = check_id AND status = 'ACTIVE' AND target_kind = p_kind
            GROUP BY split_dimension
        LOOP
            IF child_sum_by_dim.child_count > 0 AND child_sum_by_dim.total <> parent_target THEN
                RAISE EXCEPTION 'Active child targets (%) for split_dimension % must sum to parent target (%) for SUM KPI on TargetAssignment %',
                    child_sum_by_dim.total, child_sum_by_dim.split_dim, parent_target, check_id;
            END IF;
        END LOOP;
    END LOOP;

    RETURN NULL;
END;
$$;
""");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropIndex(
            name: "uq_target_assignment_active_department",
            table: "target_assignment");

        migrationBuilder.DropIndex(
            name: "uq_target_assignment_active_employee",
            table: "target_assignment");

        migrationBuilder.DropIndex(
            name: "uq_target_assignment_version_department",
            table: "target_assignment");

        migrationBuilder.DropIndex(
            name: "uq_target_assignment_version_employee",
            table: "target_assignment");

        migrationBuilder.Sql("""
CREATE OR REPLACE FUNCTION validate_target_children_sum()
RETURNS TRIGGER LANGUAGE plpgsql AS $$
DECLARE
    check_id UUID;
    p_kpi kpi_aggregation_type;
    child_sum_by_dim RECORD;
    parent_target NUMERIC(30,4);
    p_status target_assignment_status;
BEGIN
    FOREACH check_id IN ARRAY ARRAY[
        COALESCE(NEW.parent_assignment_id, OLD.parent_assignment_id),
        CASE WHEN TG_OP = 'DELETE' THEN NULL ELSE NEW.id END
    ] LOOP
        CONTINUE WHEN check_id IS NULL;

        SELECT k.aggregation_type, t.target_value, t.status
        INTO p_kpi, parent_target, p_status
        FROM target_assignment t
        JOIN kpi_definition k ON k.id = t.kpi_definition_id
        WHERE t.id = check_id;

        CONTINUE WHEN NOT FOUND OR p_kpi <> 'SUM' OR p_status <> 'ACTIVE';

        -- each split_dimension group separately
        FOR child_sum_by_dim IN
            SELECT COALESCE(split_dimension::text, 'NONE') as split_dim,
                   COUNT(*) as child_count,
                   COALESCE(SUM(target_value), 0) as total
            FROM target_assignment
            WHERE parent_assignment_id = check_id AND status = 'ACTIVE'
            GROUP BY split_dimension
        LOOP
            IF child_sum_by_dim.child_count > 0 AND child_sum_by_dim.total <> parent_target THEN
                RAISE EXCEPTION 'Active child targets (%) for split_dimension % must sum to parent target (%) for SUM KPI on TargetAssignment %',
                    child_sum_by_dim.total, child_sum_by_dim.split_dim, parent_target, check_id;
            END IF;
        END LOOP;
    END LOOP;

    RETURN NULL;
END;
$$;
""");

        migrationBuilder.DropCheckConstraint(
            name: "ck_target_assignment_kind",
            table: "target_assignment");

        migrationBuilder.DropColumn(
            name: "target_kind",
            table: "target_assignment");

        migrationBuilder.CreateIndex(
            name: "uq_target_assignment_active_department",
            table: "target_assignment",
            columns: OldActiveDepartmentColumns,
            unique: true,
            filter: "((department_id IS NOT NULL) AND (status = 'ACTIVE'::target_assignment_status))");

        migrationBuilder.CreateIndex(
            name: "uq_target_assignment_active_employee",
            table: "target_assignment",
            columns: OldActiveEmployeeColumns,
            unique: true,
            filter: "((employee_id IS NOT NULL) AND (status = 'ACTIVE'::target_assignment_status))");

        migrationBuilder.CreateIndex(
            name: "uq_target_assignment_version_department",
            table: "target_assignment",
            columns: OldVersionDepartmentColumns,
            unique: true,
            filter: "(department_id IS NOT NULL)");

        migrationBuilder.CreateIndex(
            name: "uq_target_assignment_version_employee",
            table: "target_assignment",
            columns: OldVersionEmployeeColumns,
            unique: true,
            filter: "(employee_id IS NOT NULL)");
    }
}
