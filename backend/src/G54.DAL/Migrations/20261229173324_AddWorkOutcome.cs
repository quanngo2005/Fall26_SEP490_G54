using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace G54.DAL.Migrations
{
    /// <inheritdoc />
    public partial class AddWorkOutcome : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "uq_work_transaction_code",
                table: "work_transaction");

            migrationBuilder.AddColumn<string>(
                name: "detail",
                table: "work_activity",
                type: "jsonb",
                nullable: true);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "completed_at",
                table: "work",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "outcome",
                table: "work",
                type: "character varying(30)",
                maxLength: 30,
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "uq_work_transaction_code",
                table: "work_transaction",
                column: "transaction_code",
                unique: true,
                filter: "reason IS DISTINCT FROM 'ENTERED_BY_MISTAKE'");

            migrationBuilder.AddCheckConstraint(
                name: "ck_work_outcome",
                table: "work",
                sql: "outcome IN ('SUCCESS', 'REFUSED', 'UNREACHABLE', 'NOT_ELIGIBLE', 'DISCONTINUED', 'CREATED_BY_MISTAKE')");

            migrationBuilder.Sql(WorkOutcomeBackfill.Sql);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // The old index allows one row per code: a released code gives way to the row that took it over.
            migrationBuilder.Sql("""
                DELETE FROM work_transaction m
                USING work_transaction t
                WHERE m.reason = 'ENTERED_BY_MISTAKE' AND t.transaction_code = m.transaction_code AND t.id <> m.id
                  AND (t.reason IS DISTINCT FROM 'ENTERED_BY_MISTAKE' OR t.id < m.id);
                """);

            migrationBuilder.DropIndex(
                name: "uq_work_transaction_code",
                table: "work_transaction");

            migrationBuilder.DropCheckConstraint(
                name: "ck_work_outcome",
                table: "work");

            migrationBuilder.DropColumn(
                name: "detail",
                table: "work_activity");

            migrationBuilder.DropColumn(
                name: "completed_at",
                table: "work");

            migrationBuilder.DropColumn(
                name: "outcome",
                table: "work");

            migrationBuilder.CreateIndex(
                name: "uq_work_transaction_code",
                table: "work_transaction",
                column: "transaction_code",
                unique: true);
        }
    }
}
