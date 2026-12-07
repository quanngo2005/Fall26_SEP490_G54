using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace G54.DAL.Migrations
{
    /// <inheritdoc />
    public partial class PointBasedEvaluationRules : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "ck_ranking_tier_threshold_min_score",
                table: "ranking_tier_threshold");

            migrationBuilder.AlterColumn<decimal>(
                name: "min_score",
                table: "ranking_tier_threshold",
                type: "numeric(18,4)",
                precision: 18,
                scale: 4,
                nullable: false,
                oldClrType: typeof(decimal),
                oldType: "numeric(7,4)",
                oldPrecision: 7,
                oldScale: 4);

            migrationBuilder.AlterColumn<decimal>(
                name: "old_total_score",
                table: "performance_evaluation_history",
                type: "numeric(18,4)",
                precision: 18,
                scale: 4,
                nullable: true,
                oldClrType: typeof(decimal),
                oldType: "numeric(10,4)",
                oldPrecision: 10,
                oldScale: 4,
                oldNullable: true);

            migrationBuilder.AlterColumn<decimal>(
                name: "new_total_score",
                table: "performance_evaluation_history",
                type: "numeric(18,4)",
                precision: 18,
                scale: 4,
                nullable: true,
                oldClrType: typeof(decimal),
                oldType: "numeric(10,4)",
                oldPrecision: 10,
                oldScale: 4,
                oldNullable: true);

            migrationBuilder.AlterColumn<decimal>(
                name: "total_score",
                table: "performance_evaluation",
                type: "numeric(18,4)",
                precision: 18,
                scale: 4,
                nullable: true,
                oldClrType: typeof(decimal),
                oldType: "numeric(10,4)",
                oldPrecision: 10,
                oldScale: 4,
                oldNullable: true);

            migrationBuilder.AlterColumn<decimal>(
                name: "component_score",
                table: "performance_contribution",
                type: "numeric(18,4)",
                precision: 18,
                scale: 4,
                nullable: true,
                oldClrType: typeof(decimal),
                oldType: "numeric(10,4)",
                oldPrecision: 10,
                oldScale: 4,
                oldNullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "cap_points",
                table: "performance_contribution",
                type: "numeric(18,4)",
                precision: 18,
                scale: 4,
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "is_baseline_met",
                table: "performance_contribution",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<bool>(
                name: "is_incentive_eligible",
                table: "performance_contribution",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<bool>(
                name: "allow_incentive",
                table: "kpi_definition",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<decimal>(
                name: "standard_points",
                table: "kpi_definition",
                type: "numeric(10,4)",
                precision: 10,
                scale: 4,
                nullable: true);

            migrationBuilder.AddCheckConstraint(
                name: "ck_ranking_tier_threshold_min_score",
                table: "ranking_tier_threshold",
                sql: "min_score >= 0");

            migrationBuilder.AddCheckConstraint(
                name: "ck_performance_contribution_cap_points",
                table: "performance_contribution",
                sql: "cap_points IS NULL OR cap_points >= 0");

            migrationBuilder.AddCheckConstraint(
                name: "ck_kpi_standard_points",
                table: "kpi_definition",
                sql: "standard_points IS NULL OR standard_points > 0");

            migrationBuilder.Sql("""
                UPDATE kpi_definition
                SET allow_incentive = TRUE
                WHERE aggregation_type = 'SUM' AND direction = 'HIGHER_BETTER';
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "ck_ranking_tier_threshold_min_score",
                table: "ranking_tier_threshold");

            migrationBuilder.DropCheckConstraint(
                name: "ck_performance_contribution_cap_points",
                table: "performance_contribution");

            migrationBuilder.DropCheckConstraint(
                name: "ck_kpi_standard_points",
                table: "kpi_definition");

            migrationBuilder.DropColumn(
                name: "cap_points",
                table: "performance_contribution");

            migrationBuilder.DropColumn(
                name: "is_baseline_met",
                table: "performance_contribution");

            migrationBuilder.DropColumn(
                name: "is_incentive_eligible",
                table: "performance_contribution");

            migrationBuilder.DropColumn(
                name: "allow_incentive",
                table: "kpi_definition");

            migrationBuilder.DropColumn(
                name: "standard_points",
                table: "kpi_definition");

            migrationBuilder.AlterColumn<decimal>(
                name: "min_score",
                table: "ranking_tier_threshold",
                type: "numeric(7,4)",
                precision: 7,
                scale: 4,
                nullable: false,
                oldClrType: typeof(decimal),
                oldType: "numeric(18,4)",
                oldPrecision: 18,
                oldScale: 4);

            migrationBuilder.AlterColumn<decimal>(
                name: "old_total_score",
                table: "performance_evaluation_history",
                type: "numeric(10,4)",
                precision: 10,
                scale: 4,
                nullable: true,
                oldClrType: typeof(decimal),
                oldType: "numeric(18,4)",
                oldPrecision: 18,
                oldScale: 4,
                oldNullable: true);

            migrationBuilder.AlterColumn<decimal>(
                name: "new_total_score",
                table: "performance_evaluation_history",
                type: "numeric(10,4)",
                precision: 10,
                scale: 4,
                nullable: true,
                oldClrType: typeof(decimal),
                oldType: "numeric(18,4)",
                oldPrecision: 18,
                oldScale: 4,
                oldNullable: true);

            migrationBuilder.AlterColumn<decimal>(
                name: "total_score",
                table: "performance_evaluation",
                type: "numeric(10,4)",
                precision: 10,
                scale: 4,
                nullable: true,
                oldClrType: typeof(decimal),
                oldType: "numeric(18,4)",
                oldPrecision: 18,
                oldScale: 4,
                oldNullable: true);

            migrationBuilder.AlterColumn<decimal>(
                name: "component_score",
                table: "performance_contribution",
                type: "numeric(10,4)",
                precision: 10,
                scale: 4,
                nullable: true,
                oldClrType: typeof(decimal),
                oldType: "numeric(18,4)",
                oldPrecision: 18,
                oldScale: 4,
                oldNullable: true);

            migrationBuilder.AddCheckConstraint(
                name: "ck_ranking_tier_threshold_min_score",
                table: "ranking_tier_threshold",
                sql: "min_score >= 0 AND min_score <= 100");
        }
    }
}
