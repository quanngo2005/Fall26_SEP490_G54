using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace G54.DAL.Migrations;

/// <inheritdoc />
public partial class AddTargetPlanVersionDepartment : Migration
{
    private static readonly string[] VersionDepartmentColumns = ["version_id", "department_id"];
    private static readonly string[] EmployeeLineColumns = ["version_id", "kpi_definition_id", "employee_id", "evaluation_period_id"];

    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "target_plan_version_department",
            columns: table => new
            {
                id = table.Column<Guid>(type: "uuid", nullable: false),
                version_id = table.Column<Guid>(type: "uuid", nullable: false),
                department_id = table.Column<Guid>(type: "uuid", nullable: false),
                status = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                confirmed_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                confirmed_by = table.Column<Guid>(type: "uuid", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("target_plan_version_department_pkey", x => x.id);
                table.CheckConstraint("ck_target_plan_version_department_status", "status IN ('WAITING', 'CONFIRMED')");
                table.ForeignKey(
                    name: "fk_target_plan_version_department_department",
                    column: x => x.department_id,
                    principalTable: "department",
                    principalColumn: "id",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "fk_target_plan_version_department_version",
                    column: x => x.version_id,
                    principalTable: "target_plan_version",
                    principalColumn: "id",
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateTable(
            name: "target_plan_version_employee_line",
            columns: table => new
            {
                id = table.Column<Guid>(type: "uuid", nullable: false),
                version_id = table.Column<Guid>(type: "uuid", nullable: false),
                department_id = table.Column<Guid>(type: "uuid", nullable: false),
                kpi_definition_id = table.Column<Guid>(type: "uuid", nullable: false),
                employee_id = table.Column<Guid>(type: "uuid", nullable: false),
                evaluation_period_id = table.Column<Guid>(type: "uuid", nullable: false),
                target_value = table.Column<decimal>(type: "numeric(18,4)", precision: 18, scale: 4, nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("target_plan_version_employee_line_pkey", x => x.id);
                table.ForeignKey(
                    name: "fk_target_plan_version_employee_line_department",
                    column: x => x.department_id,
                    principalTable: "department",
                    principalColumn: "id",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "fk_target_plan_version_employee_line_employee",
                    column: x => x.employee_id,
                    principalTable: "employee",
                    principalColumn: "id",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "fk_target_plan_version_employee_line_kpi",
                    column: x => x.kpi_definition_id,
                    principalTable: "kpi_definition",
                    principalColumn: "id",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "fk_target_plan_version_employee_line_period",
                    column: x => x.evaluation_period_id,
                    principalTable: "evaluation_period",
                    principalColumn: "id",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "fk_target_plan_version_employee_line_version",
                    column: x => x.version_id,
                    principalTable: "target_plan_version",
                    principalColumn: "id",
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateIndex(
            name: "IX_target_plan_version_department_department_id",
            table: "target_plan_version_department",
            column: "department_id");

        migrationBuilder.CreateIndex(
            name: "uq_target_plan_version_department",
            table: "target_plan_version_department",
            columns: VersionDepartmentColumns,
            unique: true);

        migrationBuilder.CreateIndex(
            name: "ix_target_plan_version_employee_line_department",
            table: "target_plan_version_employee_line",
            columns: VersionDepartmentColumns);

        migrationBuilder.CreateIndex(
            name: "IX_target_plan_version_employee_line_department_id",
            table: "target_plan_version_employee_line",
            column: "department_id");

        migrationBuilder.CreateIndex(
            name: "IX_target_plan_version_employee_line_employee_id",
            table: "target_plan_version_employee_line",
            column: "employee_id");

        migrationBuilder.CreateIndex(
            name: "IX_target_plan_version_employee_line_evaluation_period_id",
            table: "target_plan_version_employee_line",
            column: "evaluation_period_id");

        migrationBuilder.CreateIndex(
            name: "IX_target_plan_version_employee_line_kpi_definition_id",
            table: "target_plan_version_employee_line",
            column: "kpi_definition_id");

        migrationBuilder.CreateIndex(
            name: "uq_target_plan_version_employee_line",
            table: "target_plan_version_employee_line",
            columns: EmployeeLineColumns,
            unique: true);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "target_plan_version_department");

        migrationBuilder.DropTable(
            name: "target_plan_version_employee_line");
    }
}
