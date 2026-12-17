using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace G54.DAL.Migrations;

/// <inheritdoc />
public partial class PeriodRankingRatioConfig : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<string>(
            name: "department_deviation_reason",
            table: "performance_evaluation",
            type: "character varying(1000)",
            maxLength: 1000,
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "ranking_ratio_config_json",
            table: "evaluation_period",
            type: "jsonb",
            nullable: true);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropColumn(
            name: "department_deviation_reason",
            table: "performance_evaluation");

        migrationBuilder.DropColumn(
            name: "ranking_ratio_config_json",
            table: "evaluation_period");
    }
}
