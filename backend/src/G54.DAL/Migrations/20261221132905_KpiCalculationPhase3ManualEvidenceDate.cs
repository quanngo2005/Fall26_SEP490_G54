using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace G54.DAL.Migrations;

/// <inheritdoc />
public partial class KpiCalculationPhase3ManualEvidenceDate : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<DateOnly>(
            name: "evidence_date",
            table: "result_submission",
            type: "date",
            nullable: true);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        // KPI-CALC 6B: never drop recorded evidence dates silently; the operator must back them up first.
        migrationBuilder.Sql("""
            DO $$
            BEGIN
                IF EXISTS (SELECT 1 FROM result_submission WHERE evidence_date IS NOT NULL) THEN
                    RAISE EXCEPTION 'Rollback KpiCalculationPhase3ManualEvidenceDate bị chặn để bảo toàn dữ liệu: result_submission có evidence_date. Hãy sao lưu và xử lý dữ liệu này trước khi rollback; migration không tự xóa dữ liệu.';
                END IF;
            END $$;
            """);

        migrationBuilder.DropColumn(
            name: "evidence_date",
            table: "result_submission");
    }
}
