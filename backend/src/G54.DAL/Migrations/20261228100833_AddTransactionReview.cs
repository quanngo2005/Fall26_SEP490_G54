using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace G54.DAL.Migrations;

/// <inheritdoc />
public partial class AddTransactionReview : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<string>(
            name: "resolution_note",
            table: "imported_transaction",
            type: "character varying(500)",
            maxLength: 500,
            nullable: true);

        migrationBuilder.AddColumn<DateTimeOffset>(
            name: "resolved_at",
            table: "imported_transaction",
            type: "timestamp with time zone",
            nullable: true);

        migrationBuilder.AddColumn<Guid>(
            name: "resolved_by",
            table: "imported_transaction",
            type: "uuid",
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "review_reason",
            table: "imported_transaction",
            type: "character varying(30)",
            maxLength: 30,
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "review_status",
            table: "imported_transaction",
            type: "character varying(20)",
            maxLength: 20,
            nullable: true);

        migrationBuilder.CreateIndex(
            name: "ix_imported_transaction_resolved_by",
            table: "imported_transaction",
            column: "resolved_by");

        migrationBuilder.CreateIndex(
            name: "ix_imported_transaction_review_waiting",
            table: "imported_transaction",
            column: "review_status",
            filter: "review_status = 'WAITING'");

        migrationBuilder.AddCheckConstraint(
            name: "ck_imported_transaction_review",
            table: "imported_transaction",
            sql: "(review_status IS NULL) = (review_reason IS NULL) AND (coalesce(review_status, 'WAITING') = 'WAITING') = (resolved_at IS NULL)");

        migrationBuilder.AddCheckConstraint(
            name: "ck_imported_transaction_review_reason",
            table: "imported_transaction",
            sql: "review_reason IN ('LOCKED_PERIOD','FINAL_EVALUATION','WORK_CLOSED','EMPLOYEE_MISMATCH','HANDOVER_DAY')");

        migrationBuilder.AddCheckConstraint(
            name: "ck_imported_transaction_review_status",
            table: "imported_transaction",
            sql: "review_status IN ('WAITING','CREDITED','DISMISSED')");

        migrationBuilder.AddForeignKey(
            name: "fk_imported_transaction_resolved_by",
            table: "imported_transaction",
            column: "resolved_by",
            principalTable: "employee",
            principalColumn: "id",
            onDelete: ReferentialAction.Restrict);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        // Without its columns a dismissed row would be credited by the next reconcile.
        migrationBuilder.Sql("""
            DO $$
            BEGIN
                IF EXISTS (SELECT 1 FROM imported_transaction WHERE review_status IS NOT NULL) THEN
                    RAISE EXCEPTION 'Cannot revert AddTransactionReview: imported_transaction still holds reviews.';
                END IF;
            END $$;
            """);

        migrationBuilder.DropForeignKey(
            name: "fk_imported_transaction_resolved_by",
            table: "imported_transaction");

        migrationBuilder.DropIndex(
            name: "ix_imported_transaction_resolved_by",
            table: "imported_transaction");

        migrationBuilder.DropIndex(
            name: "ix_imported_transaction_review_waiting",
            table: "imported_transaction");

        migrationBuilder.DropCheckConstraint(
            name: "ck_imported_transaction_review",
            table: "imported_transaction");

        migrationBuilder.DropCheckConstraint(
            name: "ck_imported_transaction_review_reason",
            table: "imported_transaction");

        migrationBuilder.DropCheckConstraint(
            name: "ck_imported_transaction_review_status",
            table: "imported_transaction");

        migrationBuilder.DropColumn(
            name: "resolution_note",
            table: "imported_transaction");

        migrationBuilder.DropColumn(
            name: "resolved_at",
            table: "imported_transaction");

        migrationBuilder.DropColumn(
            name: "resolved_by",
            table: "imported_transaction");

        migrationBuilder.DropColumn(
            name: "review_reason",
            table: "imported_transaction");

        migrationBuilder.DropColumn(
            name: "review_status",
            table: "imported_transaction");
    }
}
