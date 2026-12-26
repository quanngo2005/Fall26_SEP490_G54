using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace G54.DAL.Migrations;

/// <inheritdoc />
public partial class ImportBatchDataCoverage : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<Guid>(
            name: "covered_department_id",
            table: "import_batch",
            type: "uuid",
            nullable: true);

        migrationBuilder.AddColumn<DateOnly>(
            name: "data_complete_through",
            table: "import_batch",
            type: "date",
            nullable: true);

        migrationBuilder.CreateIndex(
            name: "ix_import_batch_covered_department",
            table: "import_batch",
            column: "covered_department_id");

        migrationBuilder.AddCheckConstraint(
            name: "ck_import_batch_coverage",
            table: "import_batch",
            sql: "(data_complete_through IS NULL) = (covered_department_id IS NULL)");

        migrationBuilder.AddForeignKey(
            name: "fk_import_batch_covered_department",
            table: "import_batch",
            column: "covered_department_id",
            principalTable: "department",
            principalColumn: "id",
            onDelete: ReferentialAction.Restrict);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropForeignKey(
            name: "fk_import_batch_covered_department",
            table: "import_batch");

        migrationBuilder.DropIndex(
            name: "ix_import_batch_covered_department",
            table: "import_batch");

        migrationBuilder.DropCheckConstraint(
            name: "ck_import_batch_coverage",
            table: "import_batch");

        migrationBuilder.DropColumn(
            name: "covered_department_id",
            table: "import_batch");

        migrationBuilder.DropColumn(
            name: "data_complete_through",
            table: "import_batch");
    }
}
