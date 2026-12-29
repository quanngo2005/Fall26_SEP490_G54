using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace G54.DAL.Migrations
{
    /// <inheritdoc />
    public partial class AddVerificationResubmit : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "reason_category",
                table: "verification",
                type: "character varying(30)",
                maxLength: 30,
                nullable: true);

            migrationBuilder.AddColumn<DateOnly>(
                name: "resubmit_deadline",
                table: "verification",
                type: "date",
                nullable: true);

            migrationBuilder.AddCheckConstraint(
                name: "ck_verification_reason_category",
                table: "verification",
                sql: "reason_category IN ('EMPLOYEE_ERROR','CUSTOMER_REQUEST')");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "ck_verification_reason_category",
                table: "verification");

            migrationBuilder.DropColumn(
                name: "reason_category",
                table: "verification");

            migrationBuilder.DropColumn(
                name: "resubmit_deadline",
                table: "verification");
        }
    }
}
