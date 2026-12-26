using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace G54.DAL.Migrations;

/// <inheritdoc />
public partial class KpiCalculationPhase5Evaluation : Migration
{
    // Events confirmed before this migration: keep the penalty that was recorded, mark the source LEGACY and leave the
    // confirmer and the time empty, because nobody recorded them (P5Y-03, P5Z-04). An event without a recorded
    // penalty keeps it empty.
    private const string LegacyPenaltySql = """
        UPDATE risk_event r
        SET penalty_source = 'LEGACY',
            confirmed_penalty = COALESCE(
                (SELECT abs(c.component_score) FROM performance_contribution c WHERE c.risk_event_id = r.id),
                r.penalty_points)
        WHERE r.status IN ('CONFIRMED', 'RESOLVED');
        """;

    // Refuse before any destructive step when the previous schema cannot hold the data; nothing is deleted or changed.
    private const string DownGuardSql = """
        DO $$
        DECLARE
            negative_rows bigint;
            confirmed_rows bigint;
        BEGIN
            SELECT count(*) INTO negative_rows FROM performance_contribution WHERE achievement_percent_raw < 0;
            SELECT count(*) INTO confirmed_rows FROM risk_event WHERE penalty_source <> 'LEGACY';
            IF negative_rows > 0 OR confirmed_rows > 0 THEN
                RAISE EXCEPTION 'Rollback KpiCalculationPhase5Evaluation bị chặn để bảo toàn dữ liệu: % dòng có tỷ lệ thô âm, % vụ rủi ro đã chốt mức phạt. Hãy sao lưu và xử lý trước khi rollback.', negative_rows, confirmed_rows;
            END IF;
        END $$;
        """;

    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropCheckConstraint(
            name: "ck_performance_contribution_achievement_raw",
            table: "performance_contribution");

        migrationBuilder.DropCheckConstraint(
            name: "ck_performance_contribution_capped_not_above_raw",
            table: "performance_contribution");

        migrationBuilder.AddColumn<DateTimeOffset>(
            name: "confirmed_at",
            table: "risk_event",
            type: "timestamp with time zone",
            nullable: true);

        migrationBuilder.AddColumn<Guid>(
            name: "confirmed_by",
            table: "risk_event",
            type: "uuid",
            nullable: true);

        migrationBuilder.AddColumn<decimal>(
            name: "confirmed_penalty",
            table: "risk_event",
            type: "numeric(8,2)",
            precision: 8,
            scale: 2,
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "penalty_source",
            table: "risk_event",
            type: "character varying(100)",
            maxLength: 100,
            nullable: true);

        migrationBuilder.CreateIndex(
            name: "ix_risk_event_confirmed_by",
            table: "risk_event",
            column: "confirmed_by");

        migrationBuilder.AddCheckConstraint(
            name: "ck_risk_event_confirmed_penalty",
            table: "risk_event",
            sql: "confirmed_penalty IS NULL OR (penalty_source IS NOT NULL AND confirmed_penalty >= 0 AND confirmed_penalty <= 100)");

        migrationBuilder.AddCheckConstraint(
            name: "ck_performance_contribution_capped_not_above_raw",
            table: "performance_contribution",
            sql: "achievement_percent_raw IS NULL OR achievement_percent_capped IS NULL OR achievement_percent_capped <= GREATEST(achievement_percent_raw, 0)");

        migrationBuilder.AddForeignKey(
            name: "fk_risk_event_confirmed_by",
            table: "risk_event",
            column: "confirmed_by",
            principalTable: "employee",
            principalColumn: "id",
            onDelete: ReferentialAction.Restrict);

        migrationBuilder.Sql(LegacyPenaltySql);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql(DownGuardSql);

        migrationBuilder.DropForeignKey(
            name: "fk_risk_event_confirmed_by",
            table: "risk_event");

        migrationBuilder.DropIndex(
            name: "ix_risk_event_confirmed_by",
            table: "risk_event");

        migrationBuilder.DropCheckConstraint(
            name: "ck_risk_event_confirmed_penalty",
            table: "risk_event");

        migrationBuilder.DropCheckConstraint(
            name: "ck_performance_contribution_capped_not_above_raw",
            table: "performance_contribution");

        migrationBuilder.DropColumn(
            name: "confirmed_at",
            table: "risk_event");

        migrationBuilder.DropColumn(
            name: "confirmed_by",
            table: "risk_event");

        migrationBuilder.DropColumn(
            name: "confirmed_penalty",
            table: "risk_event");

        migrationBuilder.DropColumn(
            name: "penalty_source",
            table: "risk_event");

        migrationBuilder.AddCheckConstraint(
            name: "ck_performance_contribution_achievement_raw",
            table: "performance_contribution",
            sql: "achievement_percent_raw IS NULL OR achievement_percent_raw >= 0");

        migrationBuilder.AddCheckConstraint(
            name: "ck_performance_contribution_capped_not_above_raw",
            table: "performance_contribution",
            sql: "achievement_percent_raw IS NULL OR achievement_percent_capped IS NULL OR achievement_percent_capped <= achievement_percent_raw");
    }
}
