using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace G54.DAL.Migrations;

/// <inheritdoc />
public partial class AddWorkCreationSource : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<string>(
            name: "creation_source",
            table: "work",
            type: "character varying(20)",
            maxLength: 20,
            nullable: true);

        migrationBuilder.AddColumn<DateTimeOffset>(
            name: "exclusion_confirmed_at",
            table: "work",
            type: "timestamp with time zone",
            nullable: true);

        migrationBuilder.AddColumn<Guid>(
            name: "exclusion_confirmed_by",
            table: "work",
            type: "uuid",
            nullable: true);

        migrationBuilder.CreateIndex(
            name: "IX_work_exclusion_confirmed_by",
            table: "work",
            column: "exclusion_confirmed_by");

        migrationBuilder.AddCheckConstraint(
            name: "ck_work_creation_source",
            table: "work",
            sql: "creation_source IN ('ASSIGNED', 'SELF', 'CAMPAIGN')");

        migrationBuilder.AddForeignKey(
            name: "fk_work_exclusion_confirmed_by",
            table: "work",
            column: "exclusion_confirmed_by",
            principalTable: "employee",
            principalColumn: "id",
            onDelete: ReferentialAction.Restrict);

        // Only a campaign work can be told apart; every other old work stays null and is still counted.
        migrationBuilder.Sql("UPDATE work SET creation_source = 'CAMPAIGN' WHERE business_campaign_id IS NOT NULL;");

        migrationBuilder.Sql("""
            INSERT INTO role_permission (role_id, permission_id, scope)
            SELECT r.id, p.id, 'Own'
            FROM role r
            JOIN permission p ON p.code = 'WORK_CREATE'
            WHERE r.code = 'EMPLOYEE'
            ON CONFLICT DO NOTHING;
            """);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql("""
            DELETE FROM role_permission rp
            USING role r, permission p
            WHERE rp.role_id = r.id AND rp.permission_id = p.id
              AND r.code = 'EMPLOYEE' AND p.code = 'WORK_CREATE';
            """);

        migrationBuilder.DropForeignKey(
            name: "fk_work_exclusion_confirmed_by",
            table: "work");

        migrationBuilder.DropIndex(
            name: "IX_work_exclusion_confirmed_by",
            table: "work");

        migrationBuilder.DropCheckConstraint(
            name: "ck_work_creation_source",
            table: "work");

        migrationBuilder.DropColumn(
            name: "creation_source",
            table: "work");

        migrationBuilder.DropColumn(
            name: "exclusion_confirmed_at",
            table: "work");

        migrationBuilder.DropColumn(
            name: "exclusion_confirmed_by",
            table: "work");
    }
}
