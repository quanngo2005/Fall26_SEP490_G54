using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace G54.DAL.Migrations;

/// <inheritdoc />
public partial class AddCustomerCare : Migration
{
    private static readonly string[] CustomerIndexColumns = ["customer_id", "contacted_at"];
    private static readonly string[] ResultIndexColumns = ["contact_id", "campaign_customer_id"];

    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<Guid>(
            name: "source_contact_id",
            table: "work",
            type: "uuid",
            nullable: true);

        migrationBuilder.AlterColumn<string>(
            name: "cif",
            table: "customer",
            type: "character varying(50)",
            maxLength: 50,
            nullable: true,
            oldClrType: typeof(string),
            oldType: "character varying(50)",
            oldMaxLength: 50);

        migrationBuilder.AddColumn<DateTimeOffset>(
            name: "next_step_at",
            table: "customer",
            type: "timestamp with time zone",
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "next_step_type",
            table: "customer",
            type: "character varying(20)",
            maxLength: 20,
            nullable: true);

        migrationBuilder.AddColumn<Guid>(
            name: "owner_employee_id",
            table: "customer",
            type: "uuid",
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "phone",
            table: "customer",
            type: "character varying(20)",
            maxLength: 20,
            nullable: true);

        migrationBuilder.AddColumn<DateTimeOffset>(
            name: "next_step_at",
            table: "campaign_customer",
            type: "timestamp with time zone",
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "next_step_type",
            table: "campaign_customer",
            type: "character varying(20)",
            maxLength: 20,
            nullable: true);

        migrationBuilder.CreateTable(
            name: "customer_contact",
            columns: table => new
            {
                id = table.Column<Guid>(type: "uuid", nullable: false, defaultValueSql: "gen_random_uuid()"),
                customer_id = table.Column<Guid>(type: "uuid", nullable: false),
                employee_id = table.Column<Guid>(type: "uuid", nullable: false),
                channel = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: true),
                note = table.Column<string>(type: "character varying(1500)", maxLength: 1500, nullable: true),
                next_step_type = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: true),
                next_step_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                contacted_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false, defaultValueSql: "now()"),
                undone_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                undo_state = table.Column<string>(type: "jsonb", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("customer_contact_pkey", x => x.id);
                table.CheckConstraint("ck_customer_contact_channel", "channel IN ('CALL', 'MESSAGE', 'MEETING')");
                table.CheckConstraint("ck_customer_contact_next_step", "(next_step_type IS NULL) = (next_step_at IS NULL) AND (next_step_type IS NULL OR next_step_type IN ('CALL_BACK', 'APPOINTMENT', 'SEND_DOCUMENTS'))");
                table.ForeignKey(
                    name: "fk_customer_contact_customer",
                    column: x => x.customer_id,
                    principalTable: "customer",
                    principalColumn: "id",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "fk_customer_contact_employee",
                    column: x => x.employee_id,
                    principalTable: "employee",
                    principalColumn: "id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateTable(
            name: "customer_contact_result",
            columns: table => new
            {
                id = table.Column<Guid>(type: "uuid", nullable: false, defaultValueSql: "gen_random_uuid()"),
                contact_id = table.Column<Guid>(type: "uuid", nullable: false),
                campaign_customer_id = table.Column<Guid>(type: "uuid", nullable: true),
                result = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: false),
                lost_reason = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("customer_contact_result_pkey", x => x.id);
                table.CheckConstraint("ck_customer_contact_result_lost_reason", "lost_reason IS NULL OR (result = 'LOST' AND lost_reason IN ('REFUSED', 'UNREACHABLE', 'NOT_ELIGIBLE', 'ALREADY_HAS_PRODUCT', 'OTHER'))");
                table.CheckConstraint("ck_customer_contact_result_result", "result IN ('NO_ANSWER', 'TALKED', 'AGREED', 'LOST') OR (campaign_customer_id IS NULL AND result IN ('WANTS_MORE', 'NEEDS_SUPPORT', 'COMPLAINT'))");
                table.ForeignKey(
                    name: "fk_customer_contact_result_campaign_customer",
                    column: x => x.campaign_customer_id,
                    principalTable: "campaign_customer",
                    principalColumn: "id",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "fk_customer_contact_result_contact",
                    column: x => x.contact_id,
                    principalTable: "customer_contact",
                    principalColumn: "id",
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateIndex(
            name: "ix_work_source_contact",
            table: "work",
            column: "source_contact_id");

        migrationBuilder.CreateIndex(
            name: "ix_customer_owner",
            table: "customer",
            column: "owner_employee_id");

        migrationBuilder.CreateIndex(
            name: "uq_customer_phone_without_cif",
            table: "customer",
            column: "phone",
            unique: true,
            filter: "cif IS NULL");

        migrationBuilder.AddCheckConstraint(
            name: "ck_customer_cif_or_phone",
            table: "customer",
            sql: "cif IS NOT NULL OR phone IS NOT NULL");

        migrationBuilder.AddCheckConstraint(
            name: "ck_customer_next_step",
            table: "customer",
            sql: "(next_step_type IS NULL) = (next_step_at IS NULL) AND (next_step_type IS NULL OR next_step_type IN ('CALL_BACK', 'APPOINTMENT', 'SEND_DOCUMENTS'))");

        migrationBuilder.AddCheckConstraint(
            name: "ck_campaign_customer_next_step",
            table: "campaign_customer",
            sql: "(next_step_type IS NULL) = (next_step_at IS NULL) AND (next_step_type IS NULL OR next_step_type IN ('CALL_BACK', 'APPOINTMENT', 'SEND_DOCUMENTS'))");

        migrationBuilder.CreateIndex(
            name: "ix_customer_contact_customer",
            table: "customer_contact",
            columns: CustomerIndexColumns);

        migrationBuilder.CreateIndex(
            name: "ix_customer_contact_employee",
            table: "customer_contact",
            column: "employee_id");

        migrationBuilder.CreateIndex(
            name: "ix_customer_contact_result_campaign_customer",
            table: "customer_contact_result",
            column: "campaign_customer_id");

        migrationBuilder.CreateIndex(
            name: "uq_customer_contact_result_invitation",
            table: "customer_contact_result",
            columns: ResultIndexColumns,
            unique: true)
            .Annotation("Npgsql:NullsDistinct", false);

        migrationBuilder.AddForeignKey(
            name: "fk_customer_owner",
            table: "customer",
            column: "owner_employee_id",
            principalTable: "employee",
            principalColumn: "id",
            onDelete: ReferentialAction.Restrict);

        migrationBuilder.AddForeignKey(
            name: "fk_work_source_contact",
            table: "work",
            column: "source_contact_id",
            principalTable: "customer_contact",
            principalColumn: "id",
            onDelete: ReferentialAction.Restrict);

        migrationBuilder.Sql(CustomerCareBackfill.Sql);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropForeignKey(
            name: "fk_customer_owner",
            table: "customer");

        migrationBuilder.DropForeignKey(
            name: "fk_work_source_contact",
            table: "work");

        migrationBuilder.DropTable(
            name: "customer_contact_result");

        migrationBuilder.DropTable(
            name: "customer_contact");

        // A customer without a CIF has no place in the old table. Campaign customers and Works keep their own name and phone.
        migrationBuilder.Sql("""
            ALTER TABLE work DISABLE TRIGGER trg_work_updated_at;
            UPDATE work SET customer_id = NULL WHERE customer_id IN (SELECT id FROM customer WHERE cif IS NULL);
            ALTER TABLE work ENABLE TRIGGER trg_work_updated_at;
            UPDATE campaign_customer SET customer_id = NULL WHERE customer_id IN (SELECT id FROM customer WHERE cif IS NULL);
            DELETE FROM customer WHERE cif IS NULL;
            """);

        migrationBuilder.DropIndex(
            name: "ix_work_source_contact",
            table: "work");

        migrationBuilder.DropIndex(
            name: "ix_customer_owner",
            table: "customer");

        migrationBuilder.DropIndex(
            name: "uq_customer_phone_without_cif",
            table: "customer");

        migrationBuilder.DropCheckConstraint(
            name: "ck_customer_cif_or_phone",
            table: "customer");

        migrationBuilder.DropCheckConstraint(
            name: "ck_customer_next_step",
            table: "customer");

        migrationBuilder.DropCheckConstraint(
            name: "ck_campaign_customer_next_step",
            table: "campaign_customer");

        migrationBuilder.DropColumn(
            name: "source_contact_id",
            table: "work");

        migrationBuilder.DropColumn(
            name: "next_step_at",
            table: "customer");

        migrationBuilder.DropColumn(
            name: "next_step_type",
            table: "customer");

        migrationBuilder.DropColumn(
            name: "owner_employee_id",
            table: "customer");

        migrationBuilder.DropColumn(
            name: "phone",
            table: "customer");

        migrationBuilder.DropColumn(
            name: "next_step_at",
            table: "campaign_customer");

        migrationBuilder.DropColumn(
            name: "next_step_type",
            table: "campaign_customer");

        migrationBuilder.AlterColumn<string>(
            name: "cif",
            table: "customer",
            type: "character varying(50)",
            maxLength: 50,
            nullable: false,
            oldClrType: typeof(string),
            oldType: "character varying(50)",
            oldMaxLength: 50,
            oldNullable: true);
    }
}
