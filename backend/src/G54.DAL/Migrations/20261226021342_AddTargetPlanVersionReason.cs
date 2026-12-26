using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace G54.DAL.Migrations;

/// <inheritdoc />
public partial class AddTargetPlanVersionReason : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<decimal>(
            name: "current_value",
            table: "target_plan_version_employee_line",
            type: "numeric(18,4)",
            precision: 18,
            scale: 4,
            nullable: true);

        migrationBuilder.AddColumn<DateOnly>(
            name: "document_date",
            table: "target_plan_version",
            type: "date",
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "document_file_name",
            table: "target_plan_version",
            type: "character varying(255)",
            maxLength: 255,
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "document_file_path",
            table: "target_plan_version",
            type: "character varying(255)",
            maxLength: 255,
            nullable: true);

        migrationBuilder.AddColumn<long>(
            name: "document_file_size",
            table: "target_plan_version",
            type: "bigint",
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "document_number",
            table: "target_plan_version",
            type: "character varying(50)",
            maxLength: 50,
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "reason_type",
            table: "target_plan_version",
            type: "character varying(20)",
            maxLength: 20,
            nullable: true);

        migrationBuilder.AddCheckConstraint(
            name: "ck_target_plan_version_reason_type",
            table: "target_plan_version",
            sql: "reason_type IN ('DOCUMENT', 'STAFFING', 'MARKET', 'CORRECTION', 'OTHER')");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropCheckConstraint(
            name: "ck_target_plan_version_reason_type",
            table: "target_plan_version");

        migrationBuilder.DropColumn(
            name: "current_value",
            table: "target_plan_version_employee_line");

        migrationBuilder.DropColumn(
            name: "document_date",
            table: "target_plan_version");

        migrationBuilder.DropColumn(
            name: "document_file_name",
            table: "target_plan_version");

        migrationBuilder.DropColumn(
            name: "document_file_path",
            table: "target_plan_version");

        migrationBuilder.DropColumn(
            name: "document_file_size",
            table: "target_plan_version");

        migrationBuilder.DropColumn(
            name: "document_number",
            table: "target_plan_version");

        migrationBuilder.DropColumn(
            name: "reason_type",
            table: "target_plan_version");
    }
}
