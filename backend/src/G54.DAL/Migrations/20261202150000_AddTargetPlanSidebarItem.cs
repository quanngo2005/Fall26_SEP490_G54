using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace G54.DAL.Migrations;

/// <summary>Adds the year plan (SCR-STRAT-04, `/target-setup`) to the Branch Manager sidebar, right before the target overview.</summary>
[DbContext(typeof(AppDbContext))]
[Migration("20261202150000_AddTargetPlanSidebarItem")]
public sealed class AddTargetPlanSidebarItem : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder) => migrationBuilder.Sql("""
        UPDATE sidebar_configurations
        SET item_ids = CASE
                WHEN 'targetOverview' = ANY(item_ids) THEN
                    item_ids[1:array_position(item_ids, 'targetOverview') - 1]
                    || ARRAY['targetPlan']
                    || item_ids[array_position(item_ids, 'targetOverview'):]
                ELSE array_append(item_ids, 'targetPlan')
            END,
            version = version + 1
        WHERE role = 'branchManager' AND NOT ('targetPlan' = ANY(item_ids));
        """);

    protected override void Down(MigrationBuilder migrationBuilder) => migrationBuilder.Sql("""
        UPDATE sidebar_configurations SET item_ids = array_remove(item_ids, 'targetPlan'),
            routes = routes - 'targetPlan', version = version + 1 WHERE 'targetPlan' = ANY(item_ids);
        """);
}
