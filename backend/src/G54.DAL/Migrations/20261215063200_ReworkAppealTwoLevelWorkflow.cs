using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace G54.DAL.Migrations;

/// <inheritdoc />
public partial class ReworkAppealTwoLevelWorkflow : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql("DELETE FROM evidence WHERE appeal_id IS NOT NULL; DELETE FROM appeal;");

        migrationBuilder.DropForeignKey(
            name: "fk_appeal_submission",
            table: "appeal");

        migrationBuilder.DropIndex(
            name: "ix_appeal_submission",
            table: "appeal");

        migrationBuilder.DropCheckConstraint(
            name: "ck_appeal_target_present",
            table: "appeal");

        migrationBuilder.DropColumn(
            name: "result_submission_id",
            table: "appeal");

        migrationBuilder.Sql("ALTER TYPE public.appeal_status ADD VALUE IF NOT EXISTS 'RETURNED';");
        migrationBuilder.Sql("ALTER TYPE public.appeal_status ADD VALUE IF NOT EXISTS 'FORWARDED_TO_BM';");
        migrationBuilder.Sql("ALTER TYPE public.appeal_status ADD VALUE IF NOT EXISTS 'FORWARDED_TO_QA';");

        migrationBuilder.AddColumn<bool>(
            name: "is_response_evidence",
            table: "evidence",
            type: "boolean",
            nullable: false,
            defaultValue: false);

        migrationBuilder.AlterColumn<Guid>(
            name: "performance_evaluation_id",
            table: "appeal",
            type: "uuid",
            nullable: false,
            defaultValue: new Guid("00000000-0000-0000-0000-000000000000"),
            oldClrType: typeof(Guid),
            oldType: "uuid",
            oldNullable: true);

        migrationBuilder.AddColumn<string>(
            name: "appeal_type",
            table: "appeal",
            type: "character varying(20)",
            maxLength: 20,
            nullable: false,
            defaultValue: "");

        migrationBuilder.AddColumn<string>(
            name: "dm_note",
            table: "appeal",
            type: "text",
            nullable: true);

        migrationBuilder.AddColumn<DateTimeOffset>(
            name: "forwarded_at",
            table: "appeal",
            type: "timestamp with time zone",
            nullable: true);

        migrationBuilder.AddColumn<Guid>(
            name: "forwarded_by",
            table: "appeal",
            type: "uuid",
            nullable: true);

        migrationBuilder.AddColumn<Guid>(
            name: "work_id",
            table: "appeal",
            type: "uuid",
            nullable: true);

        migrationBuilder.AddColumn<Guid>(
            name: "risk_event_id",
            table: "appeal",
            type: "uuid",
            nullable: true);

        migrationBuilder.AddColumn<DateTimeOffset>(
            name: "submitted_to_ho_at",
            table: "appeal",
            type: "timestamp with time zone",
            nullable: true);

        migrationBuilder.CreateIndex(
            name: "ix_appeal_forwarded_by",
            table: "appeal",
            column: "forwarded_by");

        migrationBuilder.CreateIndex(
            name: "ix_appeal_work",
            table: "appeal",
            column: "work_id");

        migrationBuilder.CreateIndex(
            name: "ix_appeal_risk_event",
            table: "appeal",
            column: "risk_event_id");

        migrationBuilder.AddCheckConstraint(
            name: "ck_appeal_target_type",
            table: "appeal",
            sql: "(appeal_type = 'WORK' AND work_id IS NOT NULL AND risk_event_id IS NULL) OR (appeal_type = 'RISK_EVENT' AND risk_event_id IS NOT NULL AND work_id IS NULL)");

        migrationBuilder.AddForeignKey(
            name: "fk_appeal_forwarded_by",
            table: "appeal",
            column: "forwarded_by",
            principalTable: "employee",
            principalColumn: "id",
            onDelete: ReferentialAction.Restrict);

        migrationBuilder.AddForeignKey(
            name: "fk_appeal_risk_event",
            table: "appeal",
            column: "risk_event_id",
            principalTable: "risk_event",
            principalColumn: "id",
            onDelete: ReferentialAction.Restrict);

        migrationBuilder.AddForeignKey(
            name: "fk_appeal_work",
            table: "appeal",
            column: "work_id",
            principalTable: "work",
            principalColumn: "id",
            onDelete: ReferentialAction.Restrict);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql("DELETE FROM evidence WHERE appeal_id IS NOT NULL; DELETE FROM appeal;");

        migrationBuilder.DropForeignKey(
            name: "fk_appeal_forwarded_by",
            table: "appeal");

        migrationBuilder.DropForeignKey(
            name: "fk_appeal_risk_event",
            table: "appeal");

        migrationBuilder.DropForeignKey(
            name: "fk_appeal_work",
            table: "appeal");

        migrationBuilder.DropIndex(
            name: "ix_appeal_forwarded_by",
            table: "appeal");

        migrationBuilder.DropIndex(
            name: "ix_appeal_risk_event",
            table: "appeal");

        migrationBuilder.DropCheckConstraint(
            name: "ck_appeal_target_type",
            table: "appeal");

        migrationBuilder.DropColumn(
            name: "is_response_evidence",
            table: "evidence");

        migrationBuilder.DropColumn(
            name: "appeal_type",
            table: "appeal");

        migrationBuilder.DropColumn(
            name: "dm_note",
            table: "appeal");

        migrationBuilder.DropColumn(
            name: "forwarded_at",
            table: "appeal");

        migrationBuilder.DropColumn(
            name: "forwarded_by",
            table: "appeal");

        migrationBuilder.DropColumn(
            name: "risk_event_id",
            table: "appeal");

        migrationBuilder.DropColumn(
            name: "submitted_to_ho_at",
            table: "appeal");

        migrationBuilder.DropIndex(
            name: "ix_appeal_work",
            table: "appeal");

        migrationBuilder.DropColumn(
            name: "work_id",
            table: "appeal");

        migrationBuilder.AddColumn<Guid>(
            name: "result_submission_id",
            table: "appeal",
            type: "uuid",
            nullable: true);

        migrationBuilder.CreateIndex(
            name: "ix_appeal_submission",
            table: "appeal",
            column: "result_submission_id");

        // PostgreSQL does not support dropping values from an existing enum type; added appeal_status labels remain safe in place on rollback.

        migrationBuilder.AlterColumn<Guid>(
            name: "performance_evaluation_id",
            table: "appeal",
            type: "uuid",
            nullable: true,
            oldClrType: typeof(Guid),
            oldType: "uuid");

        migrationBuilder.AddCheckConstraint(
            name: "ck_appeal_target_present",
            table: "appeal",
            sql: "result_submission_id IS NOT NULL OR performance_evaluation_id IS NOT NULL");

        migrationBuilder.AddForeignKey(
            name: "fk_appeal_submission",
            table: "appeal",
            column: "result_submission_id",
            principalTable: "result_submission",
            principalColumn: "id",
            onDelete: ReferentialAction.Restrict);
    }
}
