using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace G54.DAL.Migrations;

[DbContext(typeof(AppDbContext))]
[Migration("20261210120000_RemoveHrOfficerRole")]
public sealed class RemoveHrOfficerRole : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder) => migrationBuilder.Sql("""
        DELETE FROM sidebar_configurations
        WHERE role = 'hr';

        DELETE FROM role_permission
        WHERE role_id IN (SELECT id FROM role WHERE code = 'HR_OFFICER');

        DELETE FROM user_role
        WHERE role_id IN (SELECT id FROM role WHERE code = 'HR_OFFICER');

        UPDATE account
        SET is_locked = TRUE, updated_at = NOW()
        WHERE employee_id IN (
            SELECT e.id
            FROM employee e
            JOIN job_position jp ON jp.id = e.job_position_id
            WHERE jp.code = 'HR_OFFICER'
        )
          AND NOT EXISTS (SELECT 1 FROM user_role ur WHERE ur.account_id = account.id);

        DELETE FROM role
        WHERE code = 'HR_OFFICER';

        DELETE FROM job_position jp
        WHERE jp.code = 'HR_OFFICER'
          AND NOT EXISTS (SELECT 1 FROM employee e WHERE e.job_position_id = jp.id)
          AND NOT EXISTS (SELECT 1 FROM evaluation_profile ep WHERE ep.job_position_id = jp.id)
          AND NOT EXISTS (SELECT 1 FROM job_position_work_type jpwt WHERE jpwt.job_position_id = jp.id)
          AND NOT EXISTS (SELECT 1 FROM kpi_definition_job_position kdjp WHERE kdjp.job_position_id = jp.id);

        UPDATE job_position
        SET status = 'INACTIVE', updated_at = NOW()
        WHERE code = 'HR_OFFICER' AND status <> 'INACTIVE';
        """);

    protected override void Down(MigrationBuilder migrationBuilder) => migrationBuilder.Sql("""
        INSERT INTO role (id, code, name, description)
        VALUES ('5eed0000-0000-0000-0008-000000000009', 'HR_OFFICER', 'Chuyên viên nhân sự', 'Quản lý hồ sơ nhân sự và tổ chức')
        ON CONFLICT (code) DO NOTHING;

        UPDATE job_position
        SET status = 'ACTIVE', updated_at = NOW()
        WHERE code = 'HR_OFFICER' AND status = 'INACTIVE';
        """);
}
