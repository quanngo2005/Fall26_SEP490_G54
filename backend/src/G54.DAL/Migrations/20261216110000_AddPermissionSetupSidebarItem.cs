using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace G54.DAL.Migrations;

/// <summary>Adds a dedicated Permission Setup (`/role-permissions`) sidebar item right after Roles &amp; Permissions for System Admins.</summary>
[DbContext(typeof(AppDbContext))]
[Migration("20261216110000_AddPermissionSetupSidebarItem")]
public sealed class AddPermissionSetupSidebarItem : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder) => migrationBuilder.Sql("""
        UPDATE sidebar_configurations
        SET item_ids = CASE
                WHEN 'rolesPermissions' = ANY(item_ids) THEN
                    item_ids[1:array_position(item_ids, 'rolesPermissions')]
                    || ARRAY['permissionSetup']
                    || item_ids[array_position(item_ids, 'rolesPermissions') + 1:]
                ELSE array_append(item_ids, 'permissionSetup')
            END,
            version = version + 1
        WHERE role = 'admin' AND NOT ('permissionSetup' = ANY(item_ids));
        """);

    protected override void Down(MigrationBuilder migrationBuilder) => migrationBuilder.Sql("""
        UPDATE sidebar_configurations
        SET item_ids = array_remove(item_ids, 'permissionSetup'),
            routes = routes - 'permissionSetup',
            version = version + 1
        WHERE 'permissionSetup' = ANY(item_ids);
        """);
}
