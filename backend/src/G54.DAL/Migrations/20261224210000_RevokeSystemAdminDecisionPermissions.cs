using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace G54.DAL.Migrations;

/// <summary>
/// Takes the 14 decision permissions back from SYSTEM_ADMIN on upgraded databases, as docs/api/ROLE_PERMISSION_MATRIX_CONTRACT.md
/// defines the role. The access seed does the same but runs only in Development; a fresh database has no grants here yet.
/// </summary>
[DbContext(typeof(AppDbContext))]
[Migration("20261224210000_RevokeSystemAdminDecisionPermissions")]
public sealed class RevokeSystemAdminDecisionPermissions : Migration
{
    private const string Codes = """
        'EVALUATION_SUBMIT', 'EVALUATION_CALIBRATE', 'EVALUATION_CALCULATE', 'EVALUATION_FINALIZE', 'VERIFICATION_DECIDE',
        'RISK_EVENT_CREATE', 'RISK_EVENT_CONFIRM', 'RISK_EVENT_DISMISS', 'RISK_EVENT_RESOLVE', 'RISK_EVENT_REVERSE',
        'QUALITY_FLAG_CREATE', 'QUALITY_FLAG_REWORK', 'QUALITY_FLAG_DISMISS', 'QA_SAMPLE_DECIDE'
        """;

    protected override void Up(MigrationBuilder migrationBuilder) => migrationBuilder.Sql($"""
        DELETE FROM role_permission rp USING role r, permission p
        WHERE rp.role_id = r.id AND rp.permission_id = p.id AND r.code = 'SYSTEM_ADMIN' AND p.code IN ({Codes});
        """);

    /// <summary>Gives the grants back at the scope of the previous standard matrix.</summary>
    protected override void Down(MigrationBuilder migrationBuilder) => migrationBuilder.Sql($"""
        INSERT INTO role_permission (role_id, permission_id, scope)
        SELECT r.id, p.id, 'All' FROM role r CROSS JOIN permission p
        WHERE r.code = 'SYSTEM_ADMIN' AND p.code IN ({Codes})
        ON CONFLICT DO NOTHING;
        """);
}
