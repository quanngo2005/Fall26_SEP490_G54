using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace G54.DAL.Migrations;

[DbContext(typeof(AppDbContext))]
[Migration("20261216100000_RenameSystemAdminRoleToVietnamese")]
public sealed class RenameSystemAdminRoleToVietnamese : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder) => migrationBuilder.Sql("""
        UPDATE role
        SET name = 'Quản trị hệ thống',
            updated_at = NOW()
        WHERE code = 'SYSTEM_ADMIN'
          AND name = 'System Administrator';
        """);

    protected override void Down(MigrationBuilder migrationBuilder) => migrationBuilder.Sql("""
        UPDATE role
        SET name = 'System Administrator',
            updated_at = NOW()
        WHERE code = 'SYSTEM_ADMIN'
          AND name = 'Quản trị hệ thống';
        """);
}
