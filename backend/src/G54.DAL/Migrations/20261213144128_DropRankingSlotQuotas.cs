using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace G54.DAL.Migrations;

/// <inheritdoc />
public partial class DropRankingSlotQuotas : Migration
{
    private static readonly string[] DepartmentScopeTierColumns = ["department_id", "quota_scope", "tier_code"];
    private static readonly string[] PeriodDepartmentScopeTierColumns = ["evaluation_period_id", "department_id", "quota_scope", "tier_code"];

    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "ranking_slot_quota");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "ranking_slot_quota",
            columns: table => new
            {
                id = table.Column<Guid>(type: "uuid", nullable: false),
                department_id = table.Column<Guid>(type: "uuid", nullable: false),
                evaluation_period_id = table.Column<Guid>(type: "uuid", nullable: true),
                created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                created_by = table.Column<Guid>(type: "uuid", nullable: true),
                headcount = table.Column<int>(type: "integer", nullable: false),
                is_deleted = table.Column<bool>(type: "boolean", nullable: false, defaultValue: false),
                quota_scope = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false, defaultValue: "DEPARTMENT"),
                tier_code = table.Column<string>(type: "character varying(10)", maxLength: 10, nullable: false),
                updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                updated_by = table.Column<Guid>(type: "uuid", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("ranking_slot_quota_pkey", x => x.id);
                table.CheckConstraint("ck_ranking_slot_quota_headcount", "headcount >= 0");
                table.CheckConstraint("ck_ranking_slot_quota_scope", "quota_scope IN ('DEPARTMENT', 'DM')");
                table.CheckConstraint("ck_ranking_slot_quota_tier_code", "tier_code IN ('A1', 'A2', 'A3', 'B', 'C')");
                table.ForeignKey(
                    name: "fk_ranking_slot_quota_department",
                    column: x => x.department_id,
                    principalTable: "department",
                    principalColumn: "id",
                    onDelete: ReferentialAction.Cascade);
                table.ForeignKey(
                    name: "fk_ranking_slot_quota_evaluation_period",
                    column: x => x.evaluation_period_id,
                    principalTable: "evaluation_period",
                    principalColumn: "id",
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateIndex(
            name: "uq_ranking_slot_quota_department_scope_tier",
            table: "ranking_slot_quota",
            columns: DepartmentScopeTierColumns,
            unique: true,
            filter: "evaluation_period_id IS NULL");

        migrationBuilder.CreateIndex(
            name: "uq_ranking_slot_quota_period_department_scope_tier",
            table: "ranking_slot_quota",
            columns: PeriodDepartmentScopeTierColumns,
            unique: true,
            filter: "evaluation_period_id IS NOT NULL");
    }
}
