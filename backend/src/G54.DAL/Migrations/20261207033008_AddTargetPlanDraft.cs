using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace G54.DAL.Migrations;

/// <summary>Saved versions of a branch's year plan (target_plan_draft), see TargetPlanDraft.</summary>
public partial class AddTargetPlanDraft : Migration
{
    private static readonly string[] BranchYearColumns = ["branch_id", "year"];

    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "target_plan_draft",
            columns: table => new
            {
                id = table.Column<Guid>(type: "uuid", nullable: false),
                branch_id = table.Column<Guid>(type: "uuid", nullable: false),
                year = table.Column<int>(type: "integer", nullable: false),
                name = table.Column<string>(type: "character varying(120)", maxLength: 120, nullable: false),
                payload = table.Column<string>(type: "jsonb", nullable: false, defaultValueSql: "'{}'::jsonb"),
                created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                created_by = table.Column<Guid>(type: "uuid", nullable: true),
                updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                updated_by = table.Column<Guid>(type: "uuid", nullable: true),
                is_deleted = table.Column<bool>(type: "boolean", nullable: false, defaultValue: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("target_plan_draft_pkey", x => x.id);
                table.CheckConstraint("ck_target_plan_draft_year", "year >= 2000");
                table.ForeignKey(
                    name: "fk_target_plan_draft_branch",
                    column: x => x.branch_id,
                    principalTable: "department",
                    principalColumn: "id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateIndex(
            name: "ix_target_plan_draft_branch_year",
            table: "target_plan_draft",
            columns: BranchYearColumns);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "target_plan_draft");
    }
}
