using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace G54.DAL.Migrations;

/// <inheritdoc />
public partial class AddWorkTransactionSubmission : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<Guid>(
            name: "submission_id",
            table: "work_transaction",
            type: "uuid",
            nullable: true);

        migrationBuilder.CreateIndex(
            name: "ix_work_transaction_submission",
            table: "work_transaction",
            column: "submission_id");

        migrationBuilder.AddForeignKey(
            name: "fk_work_transaction_submission",
            table: "work_transaction",
            column: "submission_id",
            principalTable: "result_submission",
            principalColumn: "id",
            onDelete: ReferentialAction.SetNull);

        // Only a work with a single submission says which one its codes support; the others stay NULL.
        migrationBuilder.Sql("""
            UPDATE work_transaction t
            SET submission_id = s.id
            FROM (
                SELECT work_id, min(id::text)::uuid AS id
                FROM result_submission
                GROUP BY work_id
                HAVING count(*) = 1
            ) s
            WHERE s.work_id = t.work_id AND t.submission_id IS NULL;
            """);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropForeignKey(
            name: "fk_work_transaction_submission",
            table: "work_transaction");

        migrationBuilder.DropIndex(
            name: "ix_work_transaction_submission",
            table: "work_transaction");

        migrationBuilder.DropColumn(
            name: "submission_id",
            table: "work_transaction");
    }
}
