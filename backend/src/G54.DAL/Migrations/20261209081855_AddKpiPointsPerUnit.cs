using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace G54.DAL.Migrations;

/// <inheritdoc />
public partial class AddKpiPointsPerUnit : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AlterColumn<decimal>(
            name: "multiplier_applied",
            table: "work_result_item",
            type: "numeric(18,10)",
            precision: 18,
            scale: 10,
            nullable: false,
            defaultValue: 1.0m,
            oldClrType: typeof(decimal),
            oldType: "numeric(6,4)",
            oldPrecision: 6,
            oldScale: 4,
            oldDefaultValue: 1.0m);

        migrationBuilder.AddColumn<decimal>(
            name: "points_per_unit",
            table: "kpi_definition",
            type: "numeric(18,4)",
            precision: 18,
            scale: 4,
            nullable: false,
            defaultValue: 1m);

        migrationBuilder.AddCheckConstraint(
            name: "ck_kpi_points_per_unit",
            table: "kpi_definition",
            sql: "points_per_unit > 0");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropCheckConstraint(
            name: "ck_kpi_points_per_unit",
            table: "kpi_definition");

        migrationBuilder.DropColumn(
            name: "points_per_unit",
            table: "kpi_definition");
    }
}
