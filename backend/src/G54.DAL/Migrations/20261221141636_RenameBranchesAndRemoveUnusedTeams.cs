using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace G54.DAL.Migrations;

/// <summary>
/// Turns the bootstrap department into the head office. It used to rename the branches and remove the PGDs and teams too; the seed
/// keeps those units (decision of 25/12/2026), so that part is gone. A database that already ran it needs its sample data reset.
/// </summary>
public partial class RenameBranchesAndRemoveUnusedTeams : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql("""
            -- Convert the local development bootstrap department into the HQ (Hội sở) branch.
            UPDATE department
            SET code = 'HQ',
                name = 'Hội sở',
                description = 'Hội sở chính',
                level_type = 'BRANCH',
                parent_department_id = NULL,
                updated_at = NOW()
            WHERE code = 'DEV_ADMIN'
              AND NOT EXISTS (SELECT 1 FROM department WHERE code = 'HQ');
            """);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql("""
            UPDATE department
            SET code = 'DEV_ADMIN',
                name = 'Development Administration',
                description = 'Local development bootstrap data.',
                level_type = 'DEPARTMENT',
                updated_at = NOW()
            WHERE code = 'HQ' AND name = 'Hội sở'
              AND NOT EXISTS (SELECT 1 FROM department WHERE code = 'DEV_ADMIN');
            """);
    }
}
