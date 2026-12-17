using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace G54.DAL.Migrations;

/// <summary>
/// The old target overview (<c>targetOverview</c>, <c>/target-overview</c>) is gone: the year plan (<c>targetPlan</c>)
/// replaced it for the Branch Manager, and the Department Manager now opens the employee targets
/// (<c>targetAllocation</c>, <c>/target-allocation</c>) in its place. Data-only and idempotent; no schema change.
/// </summary>
[DbContext(typeof(AppDbContext))]
[Migration("20261215010000_ReplaceTargetOverviewSidebarItem")]
public partial class ReplaceTargetOverviewSidebarItem : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql("""
            UPDATE sidebar_configurations
            SET item_ids = CASE
                    WHEN role = 'departmentManager' AND NOT ('targetAllocation' = ANY(item_ids))
                        THEN array_replace(item_ids, 'targetOverview', 'targetAllocation')
                    ELSE array_remove(item_ids, 'targetOverview')
                END,
                routes = routes - 'targetOverview',
                version = version + 1
            WHERE 'targetOverview' = ANY(item_ids)
               OR jsonb_exists(routes, 'targetOverview');
            """);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        // The department manager's entry goes back to the old id; which other configurations held it is not recorded.
        migrationBuilder.Sql("""
            UPDATE sidebar_configurations
            SET item_ids = array_replace(item_ids, 'targetAllocation', 'targetOverview'),
                routes = routes - 'targetAllocation',
                version = version + 1
            WHERE 'targetAllocation' = ANY(item_ids);
            """);
    }
}
