using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace G54.DAL.Migrations;

/// <inheritdoc />
public partial class KpiCalculationPhase3TransactionIdentityCreditApproval : Migration
{
    private static readonly string[] ConflictCodeColumns = ["transaction_code", "status"];

    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<decimal>(
            name: "transaction_amount",
            table: "result_submission",
            type: "numeric(20,4)",
            precision: 20,
            scale: 4,
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "transaction_code",
            table: "result_submission",
            type: "character varying(100)",
            maxLength: 100,
            nullable: true);

        migrationBuilder.AddColumn<bool>(
            name: "requires_credit_approval",
            table: "kpi_definition",
            type: "boolean",
            nullable: false,
            defaultValue: false);

        migrationBuilder.CreateTable(
            name: "credit_approval",
            columns: table => new
            {
                id = table.Column<Guid>(type: "uuid", nullable: false, defaultValueSql: "gen_random_uuid()"),
                work_id = table.Column<Guid>(type: "uuid", nullable: false),
                dossier_code = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                approved_limit = table.Column<decimal>(type: "numeric(20,4)", precision: 20, scale: 4, nullable: false),
                approved_on = table.Column<DateOnly>(type: "date", nullable: false),
                confirmation_source = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                status = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false, defaultValue: "ACTIVE"),
                closed_on = table.Column<DateOnly>(type: "date", nullable: true),
                closed_by = table.Column<Guid>(type: "uuid", nullable: true),
                created_by = table.Column<Guid>(type: "uuid", nullable: false),
                created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false, defaultValueSql: "now()"),
                updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false, defaultValueSql: "now()")
            },
            constraints: table =>
            {
                table.PrimaryKey("credit_approval_pkey", x => x.id);
                table.CheckConstraint("ck_credit_approval_closed", "(status = 'CLOSED') = (closed_on IS NOT NULL)");
                table.CheckConstraint("ck_credit_approval_limit", "approved_limit > 0");
                table.CheckConstraint("ck_credit_approval_status", "status IN ('ACTIVE','CLOSED')");
                table.CheckConstraint("ck_credit_approval_text", "btrim(dossier_code) <> '' AND btrim(confirmation_source) <> ''");
                table.ForeignKey(
                    name: "fk_credit_approval_work",
                    column: x => x.work_id,
                    principalTable: "work",
                    principalColumn: "id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateTable(
            name: "transaction_conflict",
            columns: table => new
            {
                id = table.Column<Guid>(type: "uuid", nullable: false, defaultValueSql: "gen_random_uuid()"),
                transaction_code = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                channel = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                incoming_amount = table.Column<decimal>(type: "numeric(20,4)", precision: 20, scale: 4, nullable: false),
                incoming_date = table.Column<DateOnly>(type: "date", nullable: false),
                recorded_amount = table.Column<decimal>(type: "numeric(20,4)", precision: 20, scale: 4, nullable: false),
                recorded_date = table.Column<DateOnly>(type: "date", nullable: false),
                result_submission_id = table.Column<Guid>(type: "uuid", nullable: true),
                imported_transaction_id = table.Column<Guid>(type: "uuid", nullable: true),
                status = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false, defaultValue: "OPEN"),
                created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false, defaultValueSql: "now()")
            },
            constraints: table =>
            {
                table.PrimaryKey("transaction_conflict_pkey", x => x.id);
                table.CheckConstraint("ck_transaction_conflict_channel", "channel IN ('MANUAL','IMPORT')");
                table.CheckConstraint("ck_transaction_conflict_source", "(result_submission_id IS NULL) <> (imported_transaction_id IS NULL)");
                table.CheckConstraint("ck_transaction_conflict_status", "status IN ('OPEN','RESOLVED')");
                table.ForeignKey(
                    name: "fk_transaction_conflict_imported",
                    column: x => x.imported_transaction_id,
                    principalTable: "imported_transaction",
                    principalColumn: "id",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "fk_transaction_conflict_submission",
                    column: x => x.result_submission_id,
                    principalTable: "result_submission",
                    principalColumn: "id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateTable(
            name: "transaction_event",
            columns: table => new
            {
                id = table.Column<Guid>(type: "uuid", nullable: false, defaultValueSql: "gen_random_uuid()"),
                transaction_code = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                amount = table.Column<decimal>(type: "numeric(20,4)", precision: 20, scale: 4, nullable: false),
                transaction_date = table.Column<DateOnly>(type: "date", nullable: false),
                employee_id = table.Column<Guid>(type: "uuid", nullable: false),
                verified_work_result_id = table.Column<Guid>(type: "uuid", nullable: false),
                first_channel = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false, defaultValueSql: "now()")
            },
            constraints: table =>
            {
                table.PrimaryKey("transaction_event_pkey", x => x.id);
                table.CheckConstraint("ck_transaction_event_channel", "first_channel IN ('MANUAL','IMPORT')");
                table.CheckConstraint("ck_transaction_event_code", "transaction_code = upper(btrim(transaction_code)) AND transaction_code <> ''");
                table.ForeignKey(
                    name: "fk_transaction_event_employee",
                    column: x => x.employee_id,
                    principalTable: "employee",
                    principalColumn: "id",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "fk_transaction_event_result",
                    column: x => x.verified_work_result_id,
                    principalTable: "verified_work_result",
                    principalColumn: "id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateIndex(
            name: "uq_credit_approval_work",
            table: "credit_approval",
            column: "work_id",
            unique: true);

        migrationBuilder.CreateIndex(
            name: "ix_transaction_conflict_code",
            table: "transaction_conflict",
            columns: ConflictCodeColumns);

        migrationBuilder.CreateIndex(
            name: "IX_transaction_conflict_imported_transaction_id",
            table: "transaction_conflict",
            column: "imported_transaction_id");

        migrationBuilder.CreateIndex(
            name: "IX_transaction_conflict_result_submission_id",
            table: "transaction_conflict",
            column: "result_submission_id");

        migrationBuilder.CreateIndex(
            name: "IX_transaction_event_employee_id",
            table: "transaction_event",
            column: "employee_id");

        migrationBuilder.CreateIndex(
            name: "IX_transaction_event_verified_work_result_id",
            table: "transaction_event",
            column: "verified_work_result_id");

        migrationBuilder.CreateIndex(
            name: "uq_transaction_event_code",
            table: "transaction_event",
            column: "transaction_code",
            unique: true);

        // KPI-CALC F1 (AUDIT-D02): disbursement is the only KPI credited from approved credit tranches.
        migrationBuilder.Sql("UPDATE kpi_definition SET requires_credit_approval = TRUE WHERE code = 'KPI_LOAN_DISB';");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        // KPI-CALC 6B: never drop recorded transaction identities, conflicts, credit approvals or manual codes silently.
        migrationBuilder.Sql("""
            DO $$
            DECLARE blockers text := '';
            BEGIN
                IF EXISTS (SELECT 1 FROM transaction_event) THEN blockers := blockers || ' transaction_event;'; END IF;
                IF EXISTS (SELECT 1 FROM transaction_conflict) THEN blockers := blockers || ' transaction_conflict;'; END IF;
                IF EXISTS (SELECT 1 FROM credit_approval) THEN blockers := blockers || ' credit_approval;'; END IF;
                IF EXISTS (SELECT 1 FROM result_submission WHERE transaction_code IS NOT NULL OR transaction_amount IS NOT NULL) THEN
                    blockers := blockers || ' result_submission.transaction_code/amount;';
                END IF;
                IF blockers <> '' THEN
                    RAISE EXCEPTION 'Rollback KpiCalculationPhase3TransactionIdentityCreditApproval bị chặn để bảo toàn dữ liệu:% Hãy sao lưu và xử lý các dữ liệu này trước khi rollback; migration không tự xóa dữ liệu.', blockers;
                END IF;
            END $$;
            """);

        migrationBuilder.DropTable(
            name: "credit_approval");

        migrationBuilder.DropTable(
            name: "transaction_conflict");

        migrationBuilder.DropTable(
            name: "transaction_event");

        migrationBuilder.DropColumn(
            name: "transaction_amount",
            table: "result_submission");

        migrationBuilder.DropColumn(
            name: "transaction_code",
            table: "result_submission");

        migrationBuilder.DropColumn(
            name: "requires_credit_approval",
            table: "kpi_definition");
    }
}
