using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace G54.DAL.Migrations;

/// <inheritdoc />
public partial class AddBranchIdToBusinessObjective : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<Guid>(
            name: "branch_id",
            table: "business_objective",
            type: "uuid",
            nullable: true);

        migrationBuilder.CreateIndex(
            name: "ix_business_objective_branch",
            table: "business_objective",
            column: "branch_id");

        migrationBuilder.AddForeignKey(
            name: "fk_business_objective_branch",
            table: "business_objective",
            column: "branch_id",
            principalTable: "department",
            principalColumn: "id",
            onDelete: ReferentialAction.Restrict);

        migrationBuilder.Sql("""
            UPDATE department
            SET name = 'Chi nhánh Phố Cổ',
                updated_at = NOW()
            WHERE code = 'CN-HN' AND name = 'Chi nhánh Hà Nội';

            UPDATE business_objective
            SET branch_id = (SELECT id FROM department WHERE code = 'CN-HN' LIMIT 1),
                name = REPLACE(name, 'Chi nhánh Hà Nội', 'Chi nhánh Phố Cổ'),
                updated_at = NOW()
            WHERE branch_id IS NULL
              AND (code LIKE 'OBJ-2026-TT%' OR code IN ('OBJ-2026-Q4-CASA', 'OBJ-2025-TT'))
              AND EXISTS (SELECT 1 FROM department WHERE code = 'CN-HN');
            """);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql("""
            UPDATE department
            SET name = 'Chi nhánh Hà Nội',
                updated_at = NOW()
            WHERE code = 'CN-HN' AND name = 'Chi nhánh Phố Cổ';

            UPDATE business_objective
            SET name = REPLACE(name, 'Chi nhánh Phố Cổ', 'Chi nhánh Hà Nội'),
                updated_at = NOW()
            WHERE code IN ('OBJ-2026-TT', 'OBJ-2025-TT');
            """);

        migrationBuilder.DropForeignKey(
            name: "fk_business_objective_branch",
            table: "business_objective");

        migrationBuilder.DropIndex(
            name: "ix_business_objective_branch",
            table: "business_objective");

        migrationBuilder.DropColumn(
            name: "branch_id",
            table: "business_objective");
    }
}
