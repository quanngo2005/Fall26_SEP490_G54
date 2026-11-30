using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace G54.DAL.Migrations;

/// <inheritdoc />
public partial class AddWorkTypeMultiplierRequests : Migration
{
    private static readonly string[] PendingIndexColumns = ["work_type_id", "kpi_definition_id"];
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql("""
            INSERT INTO permission (code, name, resource, action)
            VALUES ('WORK_TYPE_APPROVE', 'Duyệt hệ số loại công việc', 'work-type', 'approve')
            ON CONFLICT DO NOTHING;
            INSERT INTO role_permission (role_id, permission_id, scope)
            SELECT r.id, p.id, 'All' FROM role r CROSS JOIN permission p
            WHERE r.code = 'BRANCH_MANAGER' AND p.code = 'WORK_TYPE_APPROVE'
            ON CONFLICT DO NOTHING;
            DELETE FROM role_permission WHERE role_id IN (SELECT id FROM role WHERE code = 'SYSTEM_ADMIN')
                AND permission_id IN (SELECT id FROM permission WHERE code = 'WORK_TYPE_APPROVE');
            UPDATE sidebar_configurations SET item_ids = array_append(item_ids, 'workTypes')
            WHERE role = 'branchManager' AND NOT ('workTypes' = ANY(item_ids));
            """);
        migrationBuilder.CreateTable(
            name: "work_type_multiplier_request",
            columns: table => new
            {
                id = table.Column<Guid>(type: "uuid", nullable: false),
                work_type_id = table.Column<Guid>(type: "uuid", nullable: false),
                kpi_definition_id = table.Column<Guid>(type: "uuid", nullable: false),
                product_code = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: false),
                effective_from = table.Column<DateOnly>(type: "date", nullable: false),
                effective_to = table.Column<DateOnly>(type: "date", nullable: true),
                original_multiplier = table.Column<decimal>(type: "numeric(6,4)", precision: 6, scale: 4, nullable: false),
                proposed_multiplier = table.Column<decimal>(type: "numeric(6,4)", precision: 6, scale: 4, nullable: false),
                status = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                reason = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                submitted_by = table.Column<Guid>(type: "uuid", nullable: false),
                submitted_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                decided_by = table.Column<Guid>(type: "uuid", nullable: true),
                decided_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_work_type_multiplier_request", x => x.id);
                table.CheckConstraint("ck_work_type_multiplier_request_multiplier", "proposed_multiplier >= 0.0001 AND proposed_multiplier <= 10");
                table.CheckConstraint("ck_work_type_multiplier_request_status", "status IN ('PENDING_APPROVAL','APPROVED','REJECTED','CANCELLED')");
                table.ForeignKey(
                    name: "FK_work_type_multiplier_request_account_decided_by",
                    column: x => x.decided_by,
                    principalTable: "account",
                    principalColumn: "id",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_work_type_multiplier_request_account_submitted_by",
                    column: x => x.submitted_by,
                    principalTable: "account",
                    principalColumn: "id",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_work_type_multiplier_request_kpi_definition_kpi_definition_~",
                    column: x => x.kpi_definition_id,
                    principalTable: "kpi_definition",
                    principalColumn: "id",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_work_type_multiplier_request_work_type_work_type_id",
                    column: x => x.work_type_id,
                    principalTable: "work_type",
                    principalColumn: "id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateIndex(
            name: "IX_work_type_multiplier_request_decided_by",
            table: "work_type_multiplier_request",
            column: "decided_by");

        migrationBuilder.CreateIndex(
            name: "IX_work_type_multiplier_request_kpi_definition_id",
            table: "work_type_multiplier_request",
            column: "kpi_definition_id");

        migrationBuilder.CreateIndex(
            name: "IX_work_type_multiplier_request_submitted_by",
            table: "work_type_multiplier_request",
            column: "submitted_by");

        migrationBuilder.CreateIndex(
            name: "uq_work_type_multiplier_request_pending",
            table: "work_type_multiplier_request",
            columns: PendingIndexColumns,
            unique: true,
            filter: "status = 'PENDING_APPROVAL'");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql("""
            DELETE FROM role_permission WHERE permission_id IN (SELECT id FROM permission WHERE code = 'WORK_TYPE_APPROVE');
            DELETE FROM permission WHERE code = 'WORK_TYPE_APPROVE';
            UPDATE sidebar_configurations SET item_ids = array_remove(item_ids, 'workTypes')
            WHERE role = 'branchManager' AND 'workTypes' = ANY(item_ids);
            """);
        migrationBuilder.DropTable(
            name: "work_type_multiplier_request");
    }
}
