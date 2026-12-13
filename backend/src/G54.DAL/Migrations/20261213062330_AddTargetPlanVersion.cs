using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace G54.DAL.Migrations;

/// <inheritdoc />
public partial class AddTargetPlanVersion : Migration
{
    private static readonly string[] BranchYearNumberColumns = ["branch_id", "year", "number"];
    private static readonly string[] LineColumns = ["version_id", "kpi_definition_id", "department_id", "evaluation_period_id"];

    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "target_plan_version",
            columns: table => new
            {
                id = table.Column<Guid>(type: "uuid", nullable: false),
                branch_id = table.Column<Guid>(type: "uuid", nullable: false),
                year = table.Column<int>(type: "integer", nullable: false),
                number = table.Column<int>(type: "integer", nullable: false),
                name = table.Column<string>(type: "character varying(120)", maxLength: 120, nullable: false),
                reason = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                status = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                applied_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                applied_by = table.Column<Guid>(type: "uuid", nullable: true),
                created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                created_by = table.Column<Guid>(type: "uuid", nullable: true),
                updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                updated_by = table.Column<Guid>(type: "uuid", nullable: true),
                is_deleted = table.Column<bool>(type: "boolean", nullable: false, defaultValue: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("target_plan_version_pkey", x => x.id);
                table.CheckConstraint("ck_target_plan_version_number", "number >= 1");
                table.CheckConstraint("ck_target_plan_version_status", "status IN ('DRAFT', 'PENDING_DM', 'APPLIED', 'SUPERSEDED')");
                table.CheckConstraint("ck_target_plan_version_year", "year >= 2000");
                table.ForeignKey(
                    name: "fk_target_plan_version_branch",
                    column: x => x.branch_id,
                    principalTable: "department",
                    principalColumn: "id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateTable(
            name: "target_plan_version_line",
            columns: table => new
            {
                id = table.Column<Guid>(type: "uuid", nullable: false),
                version_id = table.Column<Guid>(type: "uuid", nullable: false),
                kpi_definition_id = table.Column<Guid>(type: "uuid", nullable: false),
                department_id = table.Column<Guid>(type: "uuid", nullable: true),
                evaluation_period_id = table.Column<Guid>(type: "uuid", nullable: false),
                target_value = table.Column<decimal>(type: "numeric(18,4)", precision: 18, scale: 4, nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("target_plan_version_line_pkey", x => x.id);
                table.ForeignKey(
                    name: "fk_target_plan_version_line_department",
                    column: x => x.department_id,
                    principalTable: "department",
                    principalColumn: "id",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "fk_target_plan_version_line_kpi",
                    column: x => x.kpi_definition_id,
                    principalTable: "kpi_definition",
                    principalColumn: "id",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "fk_target_plan_version_line_period",
                    column: x => x.evaluation_period_id,
                    principalTable: "evaluation_period",
                    principalColumn: "id",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "fk_target_plan_version_line_version",
                    column: x => x.version_id,
                    principalTable: "target_plan_version",
                    principalColumn: "id",
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateIndex(
            name: "uq_target_plan_version_branch_year_number",
            table: "target_plan_version",
            columns: BranchYearNumberColumns,
            unique: true);

        migrationBuilder.CreateIndex(
            name: "IX_target_plan_version_line_department_id",
            table: "target_plan_version_line",
            column: "department_id");

        migrationBuilder.CreateIndex(
            name: "IX_target_plan_version_line_evaluation_period_id",
            table: "target_plan_version_line",
            column: "evaluation_period_id");

        migrationBuilder.CreateIndex(
            name: "IX_target_plan_version_line_kpi_definition_id",
            table: "target_plan_version_line",
            column: "kpi_definition_id");

        migrationBuilder.CreateIndex(
            name: "uq_target_plan_version_line",
            table: "target_plan_version_line",
            columns: LineColumns,
            unique: true)
            .Annotation("Npgsql:NullsDistinct", false);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "target_plan_version_line");

        migrationBuilder.DropTable(
            name: "target_plan_version");
    }
}
