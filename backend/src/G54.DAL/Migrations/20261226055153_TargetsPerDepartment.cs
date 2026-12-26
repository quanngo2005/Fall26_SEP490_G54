using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace G54.DAL.Migrations;

/// <summary>
/// An employee who changes departments during the year has targets of the same KPI under both: the old department keeps
/// the periods worked there, the new one gives the later ones. The unique indexes therefore count per parent target, and
/// a target may belong to anyone who is, was or will be in the department (employee_department_history).
/// </summary>
public partial class TargetsPerDepartment : Migration
{
    private const string Active = "uq_target_assignment_active_employee";
    private const string Version = "uq_target_assignment_version_employee";
    private const string ActiveFilter = "((employee_id IS NOT NULL) AND (status = 'ACTIVE'::target_assignment_status))";
    private const string VersionFilter = "(employee_id IS NOT NULL)";

    private static readonly string[] ActiveColumns = ["kpi_definition_id", "employee_id", "evaluation_period_id", "target_kind"];
    private static readonly string[] VersionColumns = ["kpi_definition_id", "employee_id", "evaluation_period_id", "version", "target_kind"];

    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropIndex(Active, "target_assignment");
        migrationBuilder.DropIndex(Version, "target_assignment");
        migrationBuilder.CreateIndex(
            Active, "target_assignment", [.. ActiveColumns, "parent_assignment_id"], unique: true, filter: ActiveFilter)
            .Annotation("Npgsql:NullsDistinct", false);
        migrationBuilder.CreateIndex(
            Version, "target_assignment", [.. VersionColumns, "parent_assignment_id"], unique: true, filter: VersionFilter)
            .Annotation("Npgsql:NullsDistinct", false);
        migrationBuilder.Sql(OwnerMatches("""
                    RETURN EXISTS (
                        SELECT 1
                        FROM employee e
                        WHERE e.id = c_employee
                          AND department_is_descendant(e.department_id, p_department)
                    ) OR EXISTS (
                        SELECT 1
                        FROM employee_department_history h
                        WHERE h.employee_id = c_employee
                          AND department_is_descendant(h.department_id, p_department)
                    );
            """));
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql(OwnerMatches("""
                    RETURN EXISTS (
                        SELECT 1
                        FROM employee e
                        WHERE e.id = c_employee
                          AND department_is_descendant(e.department_id, p_department)
                    );
            """));
        migrationBuilder.DropIndex(Active, "target_assignment");
        migrationBuilder.DropIndex(Version, "target_assignment");
        migrationBuilder.CreateIndex(Active, "target_assignment", ActiveColumns, unique: true, filter: ActiveFilter);
        migrationBuilder.CreateIndex(Version, "target_assignment", VersionColumns, unique: true, filter: VersionFilter);
    }

    private static string OwnerMatches(string employeeRule) => $"""
        CREATE OR REPLACE FUNCTION target_owner_matches(
            p_department UUID,
            p_employee UUID,
            c_department UUID,
            c_employee UUID
        )
        RETURNS BOOLEAN
        LANGUAGE plpgsql
        STABLE
        AS $$
        BEGIN
            IF p_employee IS NOT NULL THEN
                RETURN FALSE;
            END IF;

            IF c_department IS NOT NULL THEN
                RETURN c_department <> p_department
                   AND department_is_descendant(c_department, p_department);
            END IF;

            IF c_employee IS NOT NULL THEN
        {employeeRule}
            END IF;

            RETURN FALSE;
        END;
        $$;
        """;
}
