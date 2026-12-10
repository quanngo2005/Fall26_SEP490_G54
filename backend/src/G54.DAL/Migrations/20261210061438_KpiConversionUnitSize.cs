using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace G54.DAL.Migrations;

/// <inheritdoc />
public partial class KpiConversionUnitSize : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<string>(
            name: "conversion_basis",
            table: "kpi_definition",
            type: "character varying(10)",
            maxLength: 10,
            nullable: false,
            defaultValue: "COUNT");

        migrationBuilder.AddColumn<decimal>(
            name: "unit_size",
            table: "kpi_definition",
            type: "numeric(18,4)",
            precision: 18,
            scale: 4,
            nullable: false,
            defaultValue: 1m);

        // The rule used to be implicit: a mapping's value_source picked the basis and an AMOUNT KPI earned points
        // per 1,000,000 VND. A KPI with no mapping followed its unit (VND = amount).
        migrationBuilder.Sql("""
            UPDATE kpi_definition k
            SET conversion_basis = 'AMOUNT', unit_size = 1000000
            WHERE EXISTS (SELECT 1 FROM work_type_kpi w WHERE w.kpi_definition_id = k.id AND w.value_source = 'AMOUNT')
               OR (NOT EXISTS (SELECT 1 FROM work_type_kpi w WHERE w.kpi_definition_id = k.id) AND trim(k.unit) = 'VND');
            """);

        migrationBuilder.AddCheckConstraint(
            name: "ck_kpi_conversion_basis",
            table: "kpi_definition",
            sql: "conversion_basis IN ('COUNT', 'AMOUNT')");

        migrationBuilder.AddCheckConstraint(
            name: "ck_kpi_unit_size",
            table: "kpi_definition",
            sql: "unit_size > 0");

        migrationBuilder.DropColumn(
            name: "value_source",
            table: "work_type_kpi");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<string>(
            name: "value_source",
            table: "work_type_kpi",
            type: "character varying(10)",
            maxLength: 10,
            nullable: false,
            defaultValue: "COUNT");

        migrationBuilder.Sql("""
            UPDATE work_type_kpi w
            SET value_source = k.conversion_basis
            FROM kpi_definition k
            WHERE k.id = w.kpi_definition_id;
            """);

        migrationBuilder.DropCheckConstraint(
            name: "ck_kpi_conversion_basis",
            table: "kpi_definition");

        migrationBuilder.DropCheckConstraint(
            name: "ck_kpi_unit_size",
            table: "kpi_definition");

        migrationBuilder.DropColumn(
            name: "conversion_basis",
            table: "kpi_definition");

        migrationBuilder.DropColumn(
            name: "unit_size",
            table: "kpi_definition");
    }
}
