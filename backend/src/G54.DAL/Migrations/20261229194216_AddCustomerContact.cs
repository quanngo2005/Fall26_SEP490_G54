using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace G54.DAL.Migrations;

/// <inheritdoc />
public partial class AddCustomerContact : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<string>(
            name: "channel",
            table: "work_activity",
            type: "character varying(20)",
            maxLength: 20,
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "contact_result",
            table: "work_activity",
            type: "character varying(30)",
            maxLength: 30,
            nullable: true);

        migrationBuilder.AddColumn<DateTimeOffset>(
            name: "next_appointment_at",
            table: "work_activity",
            type: "timestamp with time zone",
            nullable: true);

        migrationBuilder.AddColumn<DateTimeOffset>(
            name: "undone_at",
            table: "work_activity",
            type: "timestamp with time zone",
            nullable: true);

        migrationBuilder.AddColumn<Guid>(
            name: "customer_id",
            table: "work",
            type: "uuid",
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "customer_phone",
            table: "work",
            type: "character varying(20)",
            maxLength: 20,
            nullable: true);

        migrationBuilder.AddColumn<DateTimeOffset>(
            name: "next_step_at",
            table: "work",
            type: "timestamp with time zone",
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "next_step_type",
            table: "work",
            type: "character varying(20)",
            maxLength: 20,
            nullable: true);

        migrationBuilder.AddCheckConstraint(
            name: "ck_work_activity_channel",
            table: "work_activity",
            sql: "channel IN ('CALL', 'MESSAGE', 'MEETING')");

        migrationBuilder.AddCheckConstraint(
            name: "ck_work_activity_contact_result",
            table: "work_activity",
            sql: "contact_result IN ('NO_ANSWER', 'TALKED', 'AGREED', 'LOST')");

        migrationBuilder.CreateIndex(
            name: "ix_work_customer",
            table: "work",
            column: "customer_id");

        migrationBuilder.AddCheckConstraint(
            name: "ck_work_next_step",
            table: "work",
            sql: "(next_step_type IS NULL) = (next_step_at IS NULL) AND (next_step_type IS NULL OR next_step_type IN ('CALL_BACK', 'APPOINTMENT', 'SEND_DOCUMENTS'))");

        migrationBuilder.AddForeignKey(
            name: "fk_work_customer",
            table: "work",
            column: "customer_id",
            principalTable: "customer",
            principalColumn: "id",
            onDelete: ReferentialAction.Restrict);

        migrationBuilder.Sql(WorkCustomerBackfill.Sql);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropForeignKey(
            name: "fk_work_customer",
            table: "work");

        migrationBuilder.DropCheckConstraint(
            name: "ck_work_activity_channel",
            table: "work_activity");

        migrationBuilder.DropCheckConstraint(
            name: "ck_work_activity_contact_result",
            table: "work_activity");

        migrationBuilder.DropIndex(
            name: "ix_work_customer",
            table: "work");

        migrationBuilder.DropCheckConstraint(
            name: "ck_work_next_step",
            table: "work");

        migrationBuilder.DropColumn(
            name: "channel",
            table: "work_activity");

        migrationBuilder.DropColumn(
            name: "contact_result",
            table: "work_activity");

        migrationBuilder.DropColumn(
            name: "next_appointment_at",
            table: "work_activity");

        migrationBuilder.DropColumn(
            name: "undone_at",
            table: "work_activity");

        migrationBuilder.DropColumn(
            name: "customer_id",
            table: "work");

        migrationBuilder.DropColumn(
            name: "customer_phone",
            table: "work");

        migrationBuilder.DropColumn(
            name: "next_step_at",
            table: "work");

        migrationBuilder.DropColumn(
            name: "next_step_type",
            table: "work");
    }
}
