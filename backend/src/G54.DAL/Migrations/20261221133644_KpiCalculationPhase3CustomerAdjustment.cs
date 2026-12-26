using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace G54.DAL.Migrations;

/// <inheritdoc />
public partial class KpiCalculationPhase3CustomerAdjustment : Migration
{
    private static readonly string[] IndexColumns0 = ["business_campaign_id", "customer_id"];
    private static readonly string[] IndexColumns1 = ["creation_event_source", "creation_event_reference"];

    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<bool>(
            name: "credited_from_cif_event",
            table: "kpi_definition",
            type: "boolean",
            nullable: false,
            defaultValue: false);

        migrationBuilder.AddColumn<Guid>(
            name: "customer_id",
            table: "campaign_customer",
            type: "uuid",
            nullable: true);

        migrationBuilder.CreateTable(
            name: "customer",
            columns: table => new
            {
                id = table.Column<Guid>(type: "uuid", nullable: false, defaultValueSql: "gen_random_uuid()"),
                cif = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: false),
                full_name = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                cif_opened_on = table.Column<DateOnly>(type: "date", nullable: true),
                credited_employee_id = table.Column<Guid>(type: "uuid", nullable: true),
                creation_event_source = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: true),
                creation_event_reference = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                event_status = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false, defaultValue: "PENDING"),
                created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false, defaultValueSql: "now()"),
                updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("customer_pkey", x => x.id);
                table.CheckConstraint("ck_customer_cif", "cif = upper(btrim(cif)) AND cif <> ''");
                table.CheckConstraint("ck_customer_event_status", "event_status IN ('PENDING','VERIFIED','INVALID')");
                table.CheckConstraint("ck_customer_verified_evidence", "event_status <> 'VERIFIED' OR (cif_opened_on IS NOT NULL AND credited_employee_id IS NOT NULL AND creation_event_source IS NOT NULL AND creation_event_reference IS NOT NULL)");
                table.ForeignKey(
                    name: "fk_customer_credited_employee",
                    column: x => x.credited_employee_id,
                    principalTable: "employee",
                    principalColumn: "id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateTable(
            name: "ledger_adjustment",
            columns: table => new
            {
                id = table.Column<Guid>(type: "uuid", nullable: false, defaultValueSql: "gen_random_uuid()"),
                kind = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: false),
                original_result_id = table.Column<Guid>(type: "uuid", nullable: false),
                replacement_result_id = table.Column<Guid>(type: "uuid", nullable: true),
                kpi_definition_id = table.Column<Guid>(type: "uuid", nullable: false),
                from_employee_id = table.Column<Guid>(type: "uuid", nullable: false),
                to_employee_id = table.Column<Guid>(type: "uuid", nullable: true),
                value_before = table.Column<decimal>(type: "numeric(20,4)", precision: 20, scale: 4, nullable: false),
                value_after = table.Column<decimal>(type: "numeric(20,4)", precision: 20, scale: 4, nullable: false),
                reason = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: false),
                requested_by = table.Column<Guid>(type: "uuid", nullable: false),
                confirmed_by = table.Column<Guid>(type: "uuid", nullable: false),
                business_date = table.Column<DateOnly>(type: "date", nullable: false),
                created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false, defaultValueSql: "now()")
            },
            constraints: table =>
            {
                table.PrimaryKey("ledger_adjustment_pkey", x => x.id);
                table.CheckConstraint("ck_ledger_adjustment_kind", "kind IN ('AMOUNT_CORRECTION','CANCELLATION','EMPLOYEE_TRANSFER')");
                table.CheckConstraint("ck_ledger_adjustment_reason", "btrim(reason) <> ''");
                table.CheckConstraint("ck_ledger_adjustment_replacement", "(kind = 'CANCELLATION') = (replacement_result_id IS NULL)");
                table.CheckConstraint("ck_ledger_adjustment_transfer", "(kind = 'EMPLOYEE_TRANSFER') = (to_employee_id IS NOT NULL)");
                table.ForeignKey(
                    name: "fk_ledger_adjustment_kpi",
                    column: x => x.kpi_definition_id,
                    principalTable: "kpi_definition",
                    principalColumn: "id",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "fk_ledger_adjustment_original",
                    column: x => x.original_result_id,
                    principalTable: "verified_work_result",
                    principalColumn: "id",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "fk_ledger_adjustment_replacement",
                    column: x => x.replacement_result_id,
                    principalTable: "verified_work_result",
                    principalColumn: "id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateTable(
            name: "customer_kpi_credit",
            columns: table => new
            {
                id = table.Column<Guid>(type: "uuid", nullable: false, defaultValueSql: "gen_random_uuid()"),
                customer_id = table.Column<Guid>(type: "uuid", nullable: false),
                employee_id = table.Column<Guid>(type: "uuid", nullable: false),
                target_assignment_id = table.Column<Guid>(type: "uuid", nullable: false),
                actual_progress_id = table.Column<Guid>(type: "uuid", nullable: false),
                progress_date = table.Column<DateOnly>(type: "date", nullable: false),
                value = table.Column<decimal>(type: "numeric(20,4)", precision: 20, scale: 4, nullable: false),
                status = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false, defaultValue: "RECORDED"),
                recorded_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false, defaultValueSql: "now()"),
                reversed_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                reversed_by = table.Column<Guid>(type: "uuid", nullable: true),
                reversal_reason = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("customer_kpi_credit_pkey", x => x.id);
                table.CheckConstraint("ck_customer_kpi_credit_reversal", "(status = 'REVERSED') = (reversed_at IS NOT NULL)");
                table.CheckConstraint("ck_customer_kpi_credit_status", "status IN ('RECORDED','REVERSED')");
                table.ForeignKey(
                    name: "fk_customer_kpi_credit_customer",
                    column: x => x.customer_id,
                    principalTable: "customer",
                    principalColumn: "id",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "fk_customer_kpi_credit_employee",
                    column: x => x.employee_id,
                    principalTable: "employee",
                    principalColumn: "id",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "fk_customer_kpi_credit_progress",
                    column: x => x.actual_progress_id,
                    principalTable: "actual_progress",
                    principalColumn: "id",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "fk_customer_kpi_credit_target",
                    column: x => x.target_assignment_id,
                    principalTable: "target_assignment",
                    principalColumn: "id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateIndex(
            name: "ix_campaign_customer_customer",
            table: "campaign_customer",
            column: "customer_id");

        migrationBuilder.CreateIndex(
            name: "uq_campaign_customer_customer",
            table: "campaign_customer",
            columns: IndexColumns0,
            unique: true,
            filter: "customer_id IS NOT NULL");

        migrationBuilder.CreateIndex(
            name: "IX_customer_credited_employee_id",
            table: "customer",
            column: "credited_employee_id");

        migrationBuilder.CreateIndex(
            name: "uq_customer_cif",
            table: "customer",
            column: "cif",
            unique: true);

        migrationBuilder.CreateIndex(
            name: "uq_customer_creation_event",
            table: "customer",
            columns: IndexColumns1,
            unique: true,
            filter: "creation_event_reference IS NOT NULL");

        migrationBuilder.CreateIndex(
            name: "IX_customer_kpi_credit_actual_progress_id",
            table: "customer_kpi_credit",
            column: "actual_progress_id");

        migrationBuilder.CreateIndex(
            name: "IX_customer_kpi_credit_employee_id",
            table: "customer_kpi_credit",
            column: "employee_id");

        migrationBuilder.CreateIndex(
            name: "IX_customer_kpi_credit_target_assignment_id",
            table: "customer_kpi_credit",
            column: "target_assignment_id");

        migrationBuilder.CreateIndex(
            name: "uq_customer_kpi_credit_recorded",
            table: "customer_kpi_credit",
            column: "customer_id",
            unique: true,
            filter: "status = 'RECORDED'");

        migrationBuilder.CreateIndex(
            name: "IX_ledger_adjustment_kpi_definition_id",
            table: "ledger_adjustment",
            column: "kpi_definition_id");

        migrationBuilder.CreateIndex(
            name: "IX_ledger_adjustment_replacement_result_id",
            table: "ledger_adjustment",
            column: "replacement_result_id");

        migrationBuilder.CreateIndex(
            name: "uq_ledger_adjustment_original",
            table: "ledger_adjustment",
            column: "original_result_id",
            unique: true);

        migrationBuilder.AddForeignKey(
            name: "fk_campaign_customer_customer",
            table: "campaign_customer",
            column: "customer_id",
            principalTable: "customer",
            principalColumn: "id",
            onDelete: ReferentialAction.Restrict);

        // KPI-CALC F6 (P3D-06): NEW_CUST is credited from the CIF-opening event only.
        migrationBuilder.Sql("UPDATE kpi_definition SET credited_from_cif_event = TRUE WHERE code = 'KPI_NEW_CUST';");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        // KPI-CALC 6B: never drop customers, Lead links, NEW_CUST credits or adjustments silently.
        migrationBuilder.Sql("""
            DO $$
            DECLARE blockers text := '';
            BEGIN
                IF EXISTS (SELECT 1 FROM customer) THEN blockers := blockers || ' customer;'; END IF;
                IF EXISTS (SELECT 1 FROM campaign_customer WHERE customer_id IS NOT NULL) THEN blockers := blockers || ' campaign_customer.customer_id;'; END IF;
                IF EXISTS (SELECT 1 FROM customer_kpi_credit) THEN blockers := blockers || ' customer_kpi_credit;'; END IF;
                IF EXISTS (SELECT 1 FROM ledger_adjustment) THEN blockers := blockers || ' ledger_adjustment;'; END IF;
                IF blockers <> '' THEN
                    RAISE EXCEPTION 'Rollback KpiCalculationPhase3CustomerAdjustment bị chặn để bảo toàn dữ liệu:% Hãy sao lưu và xử lý các dữ liệu này trước khi rollback; migration không tự xóa dữ liệu.', blockers;
                END IF;
            END $$;
            """);

        migrationBuilder.DropForeignKey(
            name: "fk_campaign_customer_customer",
            table: "campaign_customer");

        migrationBuilder.DropTable(
            name: "customer_kpi_credit");

        migrationBuilder.DropTable(
            name: "ledger_adjustment");

        migrationBuilder.DropTable(
            name: "customer");

        migrationBuilder.DropIndex(
            name: "ix_campaign_customer_customer",
            table: "campaign_customer");

        migrationBuilder.DropIndex(
            name: "uq_campaign_customer_customer",
            table: "campaign_customer");

        migrationBuilder.DropColumn(
            name: "credited_from_cif_event",
            table: "kpi_definition");

        migrationBuilder.DropColumn(
            name: "customer_id",
            table: "campaign_customer");
    }
}
