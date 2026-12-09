using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace G54.DAL.Migrations;

[DbContext(typeof(AppDbContext))]
[Migration("20261208161000_RemoveQueueCounterSystem")]
public sealed class RemoveQueueCounterSystem : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder) => migrationBuilder.Sql("""
        UPDATE sidebar_configurations
        SET item_ids = array_remove(item_ids, 'queueCounter'),
            routes = routes - 'queueCounter',
            version = version + 1
        WHERE 'queueCounter' = ANY(item_ids) OR routes ? 'queueCounter';

        UPDATE sidebar_configurations
        SET item_ids = array_remove(item_ids, 'queueLobby'),
            routes = routes - 'queueLobby',
            version = version + 1
        WHERE 'queueLobby' = ANY(item_ids) OR routes ? 'queueLobby';

        DELETE FROM role_permission
        WHERE permission_id IN (
            SELECT id FROM permission WHERE code IN ('QUEUE_COUNTER_OPERATE', 'QUEUE_COUNTER_SUPERVISE')
        );

        DELETE FROM permission
        WHERE code IN ('QUEUE_COUNTER_OPERATE', 'QUEUE_COUNTER_SUPERVISE');
        """);

    protected override void Down(MigrationBuilder migrationBuilder) => migrationBuilder.Sql("""
        INSERT INTO permission (id, code, name, resource, action)
        VALUES
            (gen_random_uuid(), 'QUEUE_COUNTER_OPERATE', 'Điều hành quầy cá nhân', 'queue_counter', 'operate'),
            (gen_random_uuid(), 'QUEUE_COUNTER_SUPERVISE', 'Điều phối sảnh', 'queue_counter', 'supervise')
        ON CONFLICT DO NOTHING;

        INSERT INTO role_permission (role_id, permission_id, scope)
        SELECT r.id, p.id, m.scope
        FROM (VALUES
            ('EMPLOYEE', 'QUEUE_COUNTER_OPERATE', 'Own'),
            ('DEPT_MANAGER', 'QUEUE_COUNTER_SUPERVISE', 'Dept'),
            ('BRANCH_MANAGER', 'QUEUE_COUNTER_SUPERVISE', 'Branch')
        ) m(role_code, permission_code, scope)
        JOIN role r ON r.code = m.role_code
        JOIN permission p ON p.code = m.permission_code
        ON CONFLICT DO NOTHING;

        UPDATE sidebar_configurations
        SET item_ids = array_append(item_ids, 'queueLobby'), version = version + 1
        WHERE role IN ('departmentManager', 'branchManager') AND NOT ('queueLobby' = ANY(item_ids));

        UPDATE sidebar_configurations
        SET item_ids = array_append(item_ids, 'queueCounter'), version = version + 1
        WHERE role = 'employee' AND NOT ('queueCounter' = ANY(item_ids));
        """);
}
