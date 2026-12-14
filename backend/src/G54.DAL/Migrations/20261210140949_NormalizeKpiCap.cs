using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace G54.DAL.Migrations;

/// <inheritdoc />
public partial class NormalizeKpiCap : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        // The cap is 5-10% over the baseline (105-110). Older KPIs outside that range are clamped into it.
        migrationBuilder.Sql("""
            UPDATE kpi_definition
            SET max_achievement_percent = LEAST(GREATEST(max_achievement_percent, 105), 110)
            WHERE max_achievement_percent IS NOT NULL AND max_achievement_percent NOT BETWEEN 105 AND 110;
            """);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        // The previous cap values are not recoverable; nothing to undo.
    }
}
