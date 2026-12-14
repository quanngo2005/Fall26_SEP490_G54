using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace G54.DAL.Migrations;

/// <inheritdoc />
public partial class EvaluationFullWorkflowAndSnapshot : Migration
{
    private static readonly string[] DeptScopeTierColumns = ["department_id", "quota_scope", "tier_code"];
    private static readonly string[] PeriodDeptScopeTierColumns = ["evaluation_period_id", "department_id", "quota_scope", "tier_code"];
    private static readonly string[] DeptTierColumns = ["department_id", "tier_code"];
    private static readonly string[] PeriodDeptTierColumns = ["evaluation_period_id", "department_id", "tier_code"];

    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropIndex(
            name: "uq_ranking_slot_quota_department_tier",
            table: "ranking_slot_quota");

        migrationBuilder.DropIndex(
            name: "uq_ranking_slot_quota_period_department_tier",
            table: "ranking_slot_quota");

        migrationBuilder.AddColumn<string>(
            name: "quota_scope",
            table: "ranking_slot_quota",
            type: "character varying(20)",
            maxLength: 20,
            nullable: false,
            defaultValue: "DEPARTMENT");

        migrationBuilder.AddColumn<Guid>(
            name: "department_id",
            table: "performance_evaluation",
            type: "uuid",
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "final_tier",
            table: "performance_evaluation",
            type: "character varying(10)",
            maxLength: 10,
            nullable: true);

        migrationBuilder.AddColumn<DateTimeOffset>(
            name: "numbers_published_at",
            table: "performance_evaluation",
            type: "timestamp with time zone",
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "snapshot_json",
            table: "performance_evaluation",
            type: "jsonb",
            nullable: true);

        migrationBuilder.AddColumn<bool>(
            name: "is_on_pip",
            table: "employee",
            type: "boolean",
            nullable: false,
            defaultValue: false);

        migrationBuilder.AlterColumn<Guid>(
            name: "result_submission_id",
            table: "appeal",
            type: "uuid",
            nullable: true,
            oldClrType: typeof(Guid),
            oldType: "uuid");

        migrationBuilder.AddColumn<Guid>(
            name: "performance_evaluation_id",
            table: "appeal",
            type: "uuid",
            nullable: true);

        migrationBuilder.CreateIndex(
            name: "uq_ranking_slot_quota_department_scope_tier",
            table: "ranking_slot_quota",
            columns: DeptScopeTierColumns,
            unique: true,
            filter: "evaluation_period_id IS NULL");

        migrationBuilder.CreateIndex(
            name: "uq_ranking_slot_quota_period_department_scope_tier",
            table: "ranking_slot_quota",
            columns: PeriodDeptScopeTierColumns,
            unique: true,
            filter: "evaluation_period_id IS NOT NULL");

        migrationBuilder.AddCheckConstraint(
            name: "ck_ranking_slot_quota_scope",
            table: "ranking_slot_quota",
            sql: "quota_scope IN ('DEPARTMENT', 'DM')");

        migrationBuilder.CreateIndex(
            name: "ix_performance_evaluation_department",
            table: "performance_evaluation",
            column: "department_id");

        migrationBuilder.CreateIndex(
            name: "ix_appeal_evaluation",
            table: "appeal",
            column: "performance_evaluation_id");

        migrationBuilder.AddCheckConstraint(
            name: "ck_appeal_target_present",
            table: "appeal",
            sql: "result_submission_id IS NOT NULL OR performance_evaluation_id IS NOT NULL");

        migrationBuilder.AddForeignKey(
            name: "fk_appeal_evaluation",
            table: "appeal",
            column: "performance_evaluation_id",
            principalTable: "performance_evaluation",
            principalColumn: "id",
            onDelete: ReferentialAction.Restrict);

        migrationBuilder.AddForeignKey(
            name: "fk_performance_evaluation_department",
            table: "performance_evaluation",
            column: "department_id",
            principalTable: "department",
            principalColumn: "id",
            onDelete: ReferentialAction.Restrict);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropForeignKey(
            name: "fk_appeal_evaluation",
            table: "appeal");

        migrationBuilder.DropForeignKey(
            name: "fk_performance_evaluation_department",
            table: "performance_evaluation");

        migrationBuilder.DropIndex(
            name: "uq_ranking_slot_quota_department_scope_tier",
            table: "ranking_slot_quota");

        migrationBuilder.DropIndex(
            name: "uq_ranking_slot_quota_period_department_scope_tier",
            table: "ranking_slot_quota");

        migrationBuilder.DropCheckConstraint(
            name: "ck_ranking_slot_quota_scope",
            table: "ranking_slot_quota");

        migrationBuilder.DropIndex(
            name: "ix_performance_evaluation_department",
            table: "performance_evaluation");

        migrationBuilder.DropIndex(
            name: "ix_appeal_evaluation",
            table: "appeal");

        migrationBuilder.DropCheckConstraint(
            name: "ck_appeal_target_present",
            table: "appeal");

        migrationBuilder.DropColumn(
            name: "quota_scope",
            table: "ranking_slot_quota");

        migrationBuilder.DropColumn(
            name: "department_id",
            table: "performance_evaluation");

        migrationBuilder.DropColumn(
            name: "final_tier",
            table: "performance_evaluation");

        migrationBuilder.DropColumn(
            name: "numbers_published_at",
            table: "performance_evaluation");

        migrationBuilder.DropColumn(
            name: "snapshot_json",
            table: "performance_evaluation");

        migrationBuilder.DropColumn(
            name: "is_on_pip",
            table: "employee");

        migrationBuilder.DropColumn(
            name: "performance_evaluation_id",
            table: "appeal");

        migrationBuilder.AlterColumn<Guid>(
            name: "result_submission_id",
            table: "appeal",
            type: "uuid",
            nullable: false,
            defaultValue: new Guid("00000000-0000-0000-0000-000000000000"),
            oldClrType: typeof(Guid),
            oldType: "uuid",
            oldNullable: true);

        migrationBuilder.CreateIndex(
            name: "uq_ranking_slot_quota_department_tier",
            table: "ranking_slot_quota",
            columns: DeptTierColumns,
            unique: true,
            filter: "evaluation_period_id IS NULL");

        migrationBuilder.CreateIndex(
            name: "uq_ranking_slot_quota_period_department_tier",
            table: "ranking_slot_quota",
            columns: PeriodDeptTierColumns,
            unique: true,
            filter: "evaluation_period_id IS NOT NULL");
    }
}
