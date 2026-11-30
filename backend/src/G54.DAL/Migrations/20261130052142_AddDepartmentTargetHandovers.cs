using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace G54.DAL.Migrations
{
    /// <inheritdoc />
    public partial class AddDepartmentTargetHandovers : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<Guid>(
                name: "target_department_id",
                table: "notification",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "target_year",
                table: "notification",
                type: "integer",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "department_target_handover",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    department_id = table.Column<Guid>(type: "uuid", nullable: false),
                    year = table.Column<int>(type: "integer", nullable: false),
                    version = table.Column<int>(type: "integer", nullable: false),
                    status = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    released_by_id = table.Column<Guid>(type: "uuid", nullable: false),
                    released_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    decided_by_id = table.Column<Guid>(type: "uuid", nullable: true),
                    decided_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    reason = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_department_target_handover", x => x.id);
                    table.CheckConstraint("ck_department_target_handover_decision", "(status = 'PENDING' AND decided_by_id IS NULL AND decided_at IS NULL AND reason IS NULL) OR (status = 'CONFIRMED' AND decided_by_id IS NOT NULL AND decided_at IS NOT NULL AND reason IS NULL) OR (status = 'RETURNED' AND decided_by_id IS NOT NULL AND decided_at IS NOT NULL AND length(trim(reason)) > 0 AND reason IS NOT NULL)");
                    table.CheckConstraint("ck_department_target_handover_version", "version > 0");
                    table.ForeignKey(
                        name: "FK_department_target_handover_account_released_by_id",
                        column: x => x.released_by_id,
                        principalTable: "account",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_department_target_handover_department_department_id",
                        column: x => x.department_id,
                        principalTable: "department",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_department_target_handover_employee_decided_by_id",
                        column: x => x.decided_by_id,
                        principalTable: "employee",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_department_target_handover_decided_by_id",
                table: "department_target_handover",
                column: "decided_by_id");

            migrationBuilder.CreateIndex(
                name: "IX_department_target_handover_department_id_year_version",
                table: "department_target_handover",
                columns: ["department_id", "year", "version"],
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_department_target_handover_released_by_id",
                table: "department_target_handover",
                column: "released_by_id");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "department_target_handover");

            migrationBuilder.DropColumn(
                name: "target_department_id",
                table: "notification");

            migrationBuilder.DropColumn(
                name: "target_year",
                table: "notification");
        }
    }
}
