using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace G54.DAL.Migrations;

/// <inheritdoc />
public partial class AddTargetChangeRequests : Migration
{
    private static readonly string[] BranchColumns = ["branch_id", "created_at"];
    private static readonly string[] PendingColumns = ["department_id", "kpi_definition_id", "evaluation_period_id"];
    private static readonly string[] LineColumns = ["request_id", "employee_id"];

    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "target_change_request",
            columns: table => new
            {
                id = table.Column<Guid>(type: "uuid", nullable: false),
                branch_id = table.Column<Guid>(type: "uuid", nullable: false),
                department_id = table.Column<Guid>(type: "uuid", nullable: false),
                year = table.Column<int>(type: "integer", nullable: false),
                kind = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                kpi_definition_id = table.Column<Guid>(type: "uuid", nullable: false),
                evaluation_period_id = table.Column<Guid>(type: "uuid", nullable: false),
                reason_type = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                reason = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: false),
                status = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                decided_by = table.Column<Guid>(type: "uuid", nullable: true),
                decided_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                decision_note = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                created_by = table.Column<Guid>(type: "uuid", nullable: true),
                updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                updated_by = table.Column<Guid>(type: "uuid", nullable: true),
                is_deleted = table.Column<bool>(type: "boolean", nullable: false, defaultValue: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("target_change_request_pkey", x => x.id);
                table.CheckConstraint("ck_target_change_request_kind", "kind IN ('MONTH', 'RATIO', 'SECONDARY')");
                table.CheckConstraint("ck_target_change_request_rejected_note", "status <> 'REJECTED' OR decision_note IS NOT NULL");
                table.CheckConstraint("ck_target_change_request_status", "status IN ('PENDING', 'APPROVED', 'REJECTED', 'WITHDRAWN')");
                table.ForeignKey(
                    name: "fk_target_change_request_branch",
                    column: x => x.branch_id,
                    principalTable: "department",
                    principalColumn: "id",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "fk_target_change_request_department",
                    column: x => x.department_id,
                    principalTable: "department",
                    principalColumn: "id",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "fk_target_change_request_kpi",
                    column: x => x.kpi_definition_id,
                    principalTable: "kpi_definition",
                    principalColumn: "id",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "fk_target_change_request_period",
                    column: x => x.evaluation_period_id,
                    principalTable: "evaluation_period",
                    principalColumn: "id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateTable(
            name: "target_change_request_line",
            columns: table => new
            {
                id = table.Column<Guid>(type: "uuid", nullable: false),
                request_id = table.Column<Guid>(type: "uuid", nullable: false),
                employee_id = table.Column<Guid>(type: "uuid", nullable: false),
                old_value = table.Column<decimal>(type: "numeric(18,4)", precision: 18, scale: 4, nullable: false),
                new_value = table.Column<decimal>(type: "numeric(18,4)", precision: 18, scale: 4, nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("target_change_request_line_pkey", x => x.id);
                table.ForeignKey(
                    name: "fk_target_change_request_line_employee",
                    column: x => x.employee_id,
                    principalTable: "employee",
                    principalColumn: "id",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "fk_target_change_request_line_request",
                    column: x => x.request_id,
                    principalTable: "target_change_request",
                    principalColumn: "id",
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateIndex(
            name: "ix_target_change_request_branch",
            table: "target_change_request",
            columns: BranchColumns);

        migrationBuilder.CreateIndex(
            name: "IX_target_change_request_evaluation_period_id",
            table: "target_change_request",
            column: "evaluation_period_id");

        migrationBuilder.CreateIndex(
            name: "IX_target_change_request_kpi_definition_id",
            table: "target_change_request",
            column: "kpi_definition_id");

        migrationBuilder.CreateIndex(
            name: "uq_target_change_request_pending",
            table: "target_change_request",
            columns: PendingColumns,
            unique: true,
            filter: "status = 'PENDING'");

        migrationBuilder.CreateIndex(
            name: "IX_target_change_request_line_employee_id",
            table: "target_change_request_line",
            column: "employee_id");

        migrationBuilder.CreateIndex(
            name: "uq_target_change_request_line",
            table: "target_change_request_line",
            columns: LineColumns,
            unique: true);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "target_change_request_line");

        migrationBuilder.DropTable(
            name: "target_change_request");
    }
}
