using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace G54.DAL.Migrations;

/// <inheritdoc />
public partial class AddCampaignOwnerDepartment : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<Guid>(
            name: "owner_department_id",
            table: "business_campaign",
            type: "uuid",
            nullable: true);

        migrationBuilder.Sql("""
            UPDATE business_campaign AS campaign
            SET owner_department_id = creator.department_id
            FROM employee AS creator
            WHERE campaign.created_by = creator.id;
            """);

        migrationBuilder.CreateIndex(
            name: "ix_business_campaign_owner_department",
            table: "business_campaign",
            column: "owner_department_id");

        migrationBuilder.AddForeignKey(
            name: "fk_business_campaign_owner_department",
            table: "business_campaign",
            column: "owner_department_id",
            principalTable: "department",
            principalColumn: "id",
            onDelete: ReferentialAction.Restrict);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropForeignKey(
            name: "fk_business_campaign_owner_department",
            table: "business_campaign");

        migrationBuilder.DropIndex(
            name: "ix_business_campaign_owner_department",
            table: "business_campaign");

        migrationBuilder.DropColumn(
            name: "owner_department_id",
            table: "business_campaign");
    }
}
