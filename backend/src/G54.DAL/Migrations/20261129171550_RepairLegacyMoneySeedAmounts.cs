using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace G54.DAL.Migrations;

/// <inheritdoc />
public partial class RepairLegacyMoneySeedAmounts : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql("""
            -- This seed row was written in billions on reseed. The original conversion could
            -- also leave its unit label in billions even when the amounts were converted.
            UPDATE target_change_log AS log
            SET old_value = 400000000000, new_value = 440000000000, unit = 'VND'
            FROM kpi_definition AS kpi
            WHERE log.id = md5('seed-2026-changelog-nv010-hdv')::uuid
              AND log.kpi_definition_id = kpi.id AND kpi.code = 'HDV' AND kpi.unit = 'VND'
              AND ((log.old_value = 400 AND log.new_value = 440 AND log.unit IN ('tỷ VND', 'VND'))
                OR (log.old_value = 400000000000 AND log.new_value = 440000000000 AND log.unit = 'tỷ VND'));

            -- The original conversion did not cover the feedback proposal table.
            UPDATE target_assignment_feedback AS feedback
            SET proposed_q4 = feedback.proposed_q4 * 1000000000
            FROM target_assignment AS target
            JOIN kpi_definition AS kpi ON kpi.id = target.kpi_definition_id
            WHERE feedback.id = md5('seed-2026-feedback-nv008')::uuid
              AND feedback.target_assignment_id = target.id
              AND target.id = '5eed0000-0000-0000-0035-000000000084'::uuid
              AND kpi.code = 'HDV' AND kpi.unit = 'VND' AND feedback.proposed_q4 = 90;
            """);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        // The preceding schema already expects VND. Restoring the invalid seed amounts would corrupt it.
    }
}
