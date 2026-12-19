using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace G54.DAL.Migrations;

[DbContext(typeof(AppDbContext))]
[Migration("20261208213500_RemoveTellerJobPositions")]
public sealed class RemoveTellerJobPositions : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder) => migrationBuilder.Sql("""
        DELETE FROM job_position jp
        WHERE jp.code IN ('TELLER', 'TELLER_MANAGER')
          AND NOT EXISTS (SELECT 1 FROM employee e WHERE e.job_position_id = jp.id)
          AND NOT EXISTS (SELECT 1 FROM evaluation_profile ep WHERE ep.job_position_id = jp.id)
          AND NOT EXISTS (SELECT 1 FROM job_position_work_type jpwt WHERE jpwt.job_position_id = jp.id)
          AND NOT EXISTS (SELECT 1 FROM kpi_definition_job_position kdjp WHERE kdjp.job_position_id = jp.id);

        UPDATE job_position
        SET status = 'INACTIVE', updated_at = NOW()
        WHERE code IN ('TELLER', 'TELLER_MANAGER') AND status <> 'INACTIVE';
        """);

    protected override void Down(MigrationBuilder migrationBuilder) => migrationBuilder.Sql("""
        UPDATE job_position
        SET status = 'ACTIVE', updated_at = NOW()
        WHERE code IN ('TELLER', 'TELLER_MANAGER') AND status = 'INACTIVE';
        """);
}
