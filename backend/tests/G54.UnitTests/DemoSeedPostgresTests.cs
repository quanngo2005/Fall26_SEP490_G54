using G54.DAL;
using G54.DAL.Auditing;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Npgsql;

namespace G54.UnitTests;

/// <summary>
/// Acceptance-mode seed (SeedData__AcceptanceFixtures=true): the demo data plus the fixed acceptance cases of
/// 13_dashboard_acceptance.sql and the account-creation demo employee.
/// </summary>
public sealed class DemoSeedDatabaseFixture() : SeedDatabaseFixture(acceptanceFixtures: true);

/// <summary>Default (dev/demo) seed: no acceptance fixtures.</summary>
public sealed class OperationalSeedDatabaseFixture() : SeedDatabaseFixture(acceptanceFixtures: false);

/// <summary>One database and one EF service provider for the whole class (xunit builds a class instance per test).</summary>
public abstract class SeedDatabaseFixture(bool acceptanceFixtures) : IAsyncLifetime
{
    private string _database = null!;

    public string ConnectionString { get; private set; } = null!;

    public ServiceProvider? Provider { get; private set; }

    public async Task InitializeAsync()
    {
        if (TestPostgres.AdminConnectionString is not { } admin)
        {
            return;
        }

        _database = $"g54_demoseed_{Guid.NewGuid():N}";
        await using (var connection = new NpgsqlConnection(admin))
        {
            await connection.OpenAsync();
            await using var create = new NpgsqlCommand($"CREATE DATABASE \"{_database}\"", connection);
            await create.ExecuteNonQueryAsync();
        }

        ConnectionString = new NpgsqlConnectionStringBuilder(admin) { Database = _database, Pooling = false }.ConnectionString;
        var services = new ServiceCollection();
        services.AddSingleton(new SeedDataOptions(acceptanceFixtures));
        services.AddDataAccess(ConnectionString);
        // This fixture owns its EF services so each class can use a separate data source
        // without adding an entry to EF Core's process-wide provider cache.
        services.AddEntityFrameworkNpgsql();
        services.RemoveAll<DbContextOptions<AppDbContext>>();
        services.AddScoped(provider => new DbContextOptionsBuilder<AppDbContext>()
            .UseNpgsql(provider.GetRequiredService<NpgsqlDataSource>())
            .AddInterceptors(provider.GetRequiredService<AuditSaveChangesInterceptor>())
            .UseInternalServiceProvider(provider)
            .Options);
        Provider = services.BuildServiceProvider();

        await using var scope = Provider.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        await db.Database.MigrateAsync();
        // Same order as the DbMigrator in Development: migrations first, then the development seed with demo accounts.
        await scope.ServiceProvider.GetRequiredService<DatabaseSeeder>().SeedAsync("demo-password-hash");
    }

    /// <summary>
    /// AddDataImportSupport's Down drops the job positions it added, which only works while nobody holds them. A test that
    /// rolls back past it first puts every employee on the staff position.
    /// </summary>
    public async Task MoveEmployeesToStaffPositionAsync()
    {
        await using var connection = new NpgsqlConnection(ConnectionString);
        await connection.OpenAsync();
        await using var command = new NpgsqlCommand("""
            UPDATE employee SET job_position_id = (SELECT id FROM job_position WHERE code = 'SALES')
            WHERE job_position_id IN (SELECT id FROM job_position WHERE code <> 'SALES');
            """, connection);
        await command.ExecuteNonQueryAsync();
    }

    /// <summary>
    /// Parks the seeded rows that the KPI Phase 2 migration's Down guard refuses to roll back over (contract, decision
    /// 6B option b) in backup tables: department history, balance snapshots (TRUNCATE, the table is append-only),
    /// approval dates and signed CASA readings (zeroed, so evaluation contributions keep their rows).
    /// <see cref="RestorePhase2RollbackBlockersAsync"/> puts them back once the schema is migrated forward again.
    /// </summary>
    public Task SuspendPhase2RollbackBlockersAsync() => ExecuteAsync("""
        CREATE TABLE phase2_backup_history AS SELECT * FROM employee_department_history;
        CREATE TABLE phase2_backup_snapshot AS SELECT * FROM kpi_balance_snapshot;
        CREATE TABLE phase2_backup_approved AS SELECT id, approved_at FROM evaluation_profile WHERE approved_at IS NOT NULL;
        CREATE TABLE phase2_backup_signed AS SELECT id, value FROM actual_progress WHERE value < 0;
        DELETE FROM employee_department_history;
        TRUNCATE kpi_balance_snapshot;
        UPDATE evaluation_profile SET approved_at = NULL WHERE approved_at IS NOT NULL;
        UPDATE actual_progress SET value = 0 WHERE value < 0;
        """);

    public Task RestorePhase2RollbackBlockersAsync() => ExecuteAsync("""
        INSERT INTO employee_department_history SELECT * FROM phase2_backup_history ON CONFLICT DO NOTHING;
        INSERT INTO kpi_balance_snapshot SELECT * FROM phase2_backup_snapshot b WHERE NOT EXISTS (SELECT 1 FROM kpi_balance_snapshot s WHERE s.employee_id = b.employee_id AND s.kpi_definition_id = b.kpi_definition_id AND s.business_date = b.business_date AND s.revision = b.revision) ORDER BY business_date, revision;
        UPDATE evaluation_profile p SET approved_at = b.approved_at FROM phase2_backup_approved b WHERE b.id = p.id;
        UPDATE actual_progress a SET value = b.value FROM phase2_backup_signed b WHERE b.id = a.id;
        DROP TABLE phase2_backup_history, phase2_backup_snapshot, phase2_backup_approved, phase2_backup_signed;
        """);

    private async Task ExecuteAsync(string sql)
    {
        await using var connection = new NpgsqlConnection(ConnectionString);
        await connection.OpenAsync();
        await using var command = new NpgsqlCommand(sql, connection);
        await command.ExecuteNonQueryAsync();
    }

    public async Task DisposeAsync()
    {
        if (Provider is null)
        {
            return;
        }

        await Provider.DisposeAsync();
        NpgsqlConnection.ClearAllPools();
        await using var connection = new NpgsqlConnection(TestPostgres.AdminConnectionString);
        await connection.OpenAsync();
        await using var drop = new NpgsqlCommand($"DROP DATABASE IF EXISTS \"{_database}\" WITH (FORCE)", connection);
        await drop.ExecuteNonQueryAsync();
    }
}

/// <summary>
/// Runs the real migrations and the real development seed (<c>Scripts/Seed/*.sql</c> + demo accounts) on PostgreSQL and
/// checks what the demo accounts end up with: exactly one role each, and every role usable on its own, so a role can be
/// tried by signing in as one account. Skips when no Postgres is available (see <see cref="TestPostgres"/>).
/// </summary>
public sealed class DemoSeedPostgresTests(DemoSeedDatabaseFixture fixture) : IClassFixture<DemoSeedDatabaseFixture>
{
    private static readonly string[] StandardScopes = ["Own", "Dept", "Branch", "All"];

    private static readonly string[] ExpectedAccountRoles =
    [
        "NV001=BRANCH_MANAGER",
        "NV002=EMPLOYEE",
        "NV003=EMPLOYEE",
        "NV004=EMPLOYEE",
        "NV005=EMPLOYEE",
        "NV006=EMPLOYEE",
        "NV007=EMPLOYEE",
        "NV008=EMPLOYEE",
        "NV009=EMPLOYEE",
        "NV010=EMPLOYEE",
        "NV011=DEPT_MANAGER",
        "NV012=EMPLOYEE",
        "NV013=SYSTEM_ADMIN",
        "NV014=VERIFIER",
        "NV015=DEPT_MANAGER",
        "NV016=EMPLOYEE",
        "NV017=EMPLOYEE",
        "NV018=DEPT_MANAGER",
        "NV019=EMPLOYEE",
        "NV020=EMPLOYEE",
        "NV021=EMPLOYEE",
        "NV022=VERIFIER",
        "NV024=EMPLOYEE",
        "NV025=EMPLOYEE",
        "NV026=EMPLOYEE",
        "NV027=EMPLOYEE",
        "NV028=EMPLOYEE",
        "NV029=EMPLOYEE",
        "NV030=EMPLOYEE",
        "NV031=DEPT_MANAGER",
        "NV032=EMPLOYEE",
        "NV033=EMPLOYEE",
        "NV034=EMPLOYEE",
        "NV035=EMPLOYEE",
        "NV036=BRANCH_MANAGER",
        "NV037=DEPT_MANAGER",
        "NV038=DEPT_MANAGER",
        "NV039=VERIFIER",
        "NV040=EMPLOYEE",
        "NV041=EMPLOYEE",
        "NV042=EMPLOYEE",
        "NV043=EMPLOYEE",
        "NV044=EMPLOYEE",
        "NV045=EMPLOYEE",
        "NV046-SO=EMPLOYEE",
        "NV047-SO=EMPLOYEE",
    ];

    [PostgresFact]
    public async Task ManualAccountDemoIsEligibleAndReseedingPreservesItsAccount()
    {
        Assert.Equal(["0"], await QueryAsync("""
            SELECT count(a.id)::text FROM employee e LEFT JOIN account a ON a.employee_id = e.id
            WHERE e.employee_code = 'DEMO-F1-NO-ACCOUNT'
            """));
        var account = Guid.NewGuid();
        try
        {
            await ExecuteAsync($"""
                INSERT INTO account (id, employee_id, username, password_hash, must_change_password)
                SELECT '{account}', id, 'demo-f1-seed-test', 'test-hash', true
                FROM employee WHERE employee_code = 'DEMO-F1-NO-ACCOUNT'
                """);
            await using var scope = fixture.Provider!.CreateAsyncScope();
            await scope.ServiceProvider.GetRequiredService<DatabaseSeeder>().SeedAsync("demo-password-hash");
            Assert.Equal([$"{account}|test-hash"], await QueryAsync($"SELECT id::text || '|' || password_hash FROM account WHERE id = '{account}'"));
        }
        finally
        {
            await ExecuteAsync($"DELETE FROM account WHERE id = '{account}'");
        }
    }

    [PostgresFact]
    public async Task ReseedingSyncsDemoAccountPasswordsToConfiguredHash()
    {
        const string rotatedHash = "rotated-demo-password-hash";
        try
        {
            await using var scope = fixture.Provider!.CreateAsyncScope();
            await scope.ServiceProvider.GetRequiredService<DatabaseSeeder>().SeedAsync(rotatedHash);

            var distinctHashes = await QueryAsync("""
                SELECT DISTINCT a.password_hash
                FROM account a
                JOIN employee e ON e.id = a.employee_id
                WHERE e.employee_code LIKE 'NV%'
                """);
            Assert.Equal([rotatedHash], distinctHashes);
        }
        finally
        {
            await using var restoreScope = fixture.Provider!.CreateAsyncScope();
            await restoreScope.ServiceProvider.GetRequiredService<DatabaseSeeder>().SeedAsync("demo-password-hash");
        }
    }

    [PostgresFact]
    public async Task PeriodsGoYearQuarterMonthWithNoHalfYear()
    {
        var halfYears = await QueryAsync("SELECT code FROM evaluation_period WHERE period_type = 'HALF_YEAR'");
        var quarterParents = await QueryAsync("""
            SELECT DISTINCT p.period_type::text
            FROM evaluation_period q
            JOIN evaluation_period p ON p.id = q.parent_period_id
            WHERE q.period_type = 'QUARTER'
            """);

        Assert.Empty(halfYears);
        Assert.Equal(["YEAR"], quarterParents);
        var error = await Assert.ThrowsAnyAsync<Exception>(() => ExecuteAsync("""
            INSERT INTO evaluation_period (id, code, name, period_type, parent_period_id, start_date, end_date, status)
            SELECT gen_random_uuid(), '2026-H9', 'H9', 'HALF_YEAR', id, '2026-01-01', '2026-06-30', 'OPEN'
            FROM evaluation_period WHERE code = '2026'
            """));
        Assert.Contains("HALF_YEAR periods are no longer used", error.Message, StringComparison.Ordinal);
    }

    [PostgresFact]
    public async Task EveryDemoAccountHasExactlyOneRole()
    {
        var perAccount = await QueryAsync("""
            SELECT e.employee_code || '=' || count(ur.id)
            FROM account a
            JOIN employee e ON e.id = a.employee_id
            LEFT JOIN user_role ur ON ur.account_id = a.id
            WHERE e.employee_code LIKE 'NV%'
            GROUP BY e.employee_code
            ORDER BY e.employee_code
            """);

        Assert.Equal(ExpectedAccountRoles.Length, perAccount.Count);
        Assert.All(perAccount, row => Assert.EndsWith("=1", row, StringComparison.Ordinal));
    }

    [PostgresFact]
    public async Task EachDemoAccountHoldsTheRoleItIsMeantToTest()
    {
        var roles = await QueryAsync("""
            SELECT e.employee_code || '=' || r.code
            FROM user_role ur
            JOIN account a ON a.id = ur.account_id
            JOIN employee e ON e.id = a.employee_id
            JOIN role r ON r.id = ur.role_id
            WHERE e.employee_code LIKE 'NV%'
            ORDER BY e.employee_code
            """);

        Assert.Equal(ExpectedAccountRoles, roles);
    }

    [PostgresFact]
    public async Task OnlyTheFiveRolesExistAndEveryOneIsUsableOnItsOwn()
    {
        var roles = await QueryAsync("SELECT code FROM role ORDER BY code");
        Assert.Equal(["BRANCH_MANAGER", "DEPT_MANAGER", "EMPLOYEE", "SYSTEM_ADMIN", "VERIFIER"], roles);
        Assert.Empty(await QueryAsync("SELECT role FROM sidebar_configurations WHERE role = 'hr'"));
        Assert.Empty(await QueryAsync("SELECT code FROM job_position WHERE code = 'HR_OFFICER' AND status <> 'INACTIVE'"));
        Assert.Contains("TRANSACTION_IMPORT_MANAGE=All", await GrantsAsync("DEPT_MANAGER"));
        Assert.Contains("WORK_READ=Dept", await GrantsAsync("DEPT_MANAGER"));
    }

    [PostgresFact]
    public async Task BranchManagerGetsTheManagerPermissionsWithDepartmentScopesWidenedToBranch()
    {
        var manager = await GrantsAsync("DEPT_MANAGER");
        var branch = await GrantsAsync("BRANCH_MANAGER");

        // The department head also runs a personal KPI (SUBMISSION_CREATE=Own); the Branch Manager does not.
        var widened = manager
            .Where(grant => !grant.StartsWith("TRANSACTION_IMPORT_MANAGE=", StringComparison.Ordinal))
            .Where(grant => grant != "SUBMISSION_CREATE=Own")
            .Select(grant => grant.Replace("=Department", "=Branch", StringComparison.Ordinal).Replace("=Dept", "=Branch", StringComparison.Ordinal))
            .Order(StringComparer.Ordinal)
            .ToList();
        // Approving evaluation profiles, and owning objectives and KPI requests / approvals, are the Branch Manager's own
        // permissions, not copies of the manager's. Reading objectives is the manager's own grant, widened like the others.
        string[] ownGrants = ["EVALUATION_PROFILE_APPROVE=", "OBJECTIVE_MANAGE=", "KPI_REQUEST=", "KPI_APPROVE=", "WORK_TYPE_APPROVE=", "TRANSACTION_IMPORT_MANAGE=", "EVALUATION_FINALIZE="];
        Assert.Equal(widened, branch.Where(grant => !ownGrants.Any(own => grant.StartsWith(own, StringComparison.Ordinal))));
        Assert.Contains("EVALUATION_PROFILE_APPROVE=All", branch);
        Assert.Contains("OBJECTIVE_MANAGE=All", branch);
        Assert.Contains("KPI_REQUEST=All", branch);
        Assert.Contains("KPI_APPROVE=All", branch);
        Assert.Contains("WORK_TYPE_APPROVE=All", branch);
        Assert.Contains("TRANSACTION_IMPORT_MANAGE=All", branch);
        Assert.Contains("OBJECTIVE_READ=Branch", branch);
        Assert.Contains("WORK_READ=Branch", branch);
        Assert.Contains("KPI_READ=All", branch); // wider scopes are kept
        Assert.Contains("HANDOVER_CREATE=Own", branch); // narrower scopes are kept
        Assert.DoesNotContain(branch, grant => grant.EndsWith("=Department", StringComparison.Ordinal));
    }

    [PostgresFact]
    public async Task EveryGrantUsesAStandardScopeAndAppearsOncePerRoleAndPermission()
    {
        var scopes = await QueryAsync("SELECT DISTINCT scope FROM role_permission ORDER BY scope");
        Assert.All(scopes, scope => Assert.Contains(scope, StandardScopes));
        Assert.Contains("SUBMISSION_CREATE=Own", await GrantsAsync("DEPT_MANAGER"));
        Assert.DoesNotContain("QUEUE_COUNTER_OPERATE=Own", await GrantsAsync("EMPLOYEE"));
        Assert.DoesNotContain("QUEUE_COUNTER_SUPERVISE=Dept", await GrantsAsync("DEPT_MANAGER"));
        Assert.DoesNotContain("QUEUE_COUNTER_SUPERVISE=Branch", await GrantsAsync("BRANCH_MANAGER"));
        Assert.DoesNotContain("SUBMISSION_CREATE=Own", await GrantsAsync("BRANCH_MANAGER"));
    }

    [PostgresFact]
    public async Task ReseedingRemovesAGrantOutsideTheStandardMatrix()
    {
        await ExecuteAsync("""
            INSERT INTO role_permission (role_id, permission_id, scope)
            SELECT r.id, p.id, 'All' FROM role r, permission p
            WHERE r.code = 'EMPLOYEE' AND p.code = 'ROLE_UPDATE'
            ON CONFLICT DO NOTHING;
            UPDATE role_permission SET scope = 'Department'
            WHERE role_id = (SELECT id FROM role WHERE code = 'DEPT_MANAGER')
              AND permission_id = (SELECT id FROM permission WHERE code = 'WORK_READ');
            """);

        await using (var scope = fixture.Provider!.CreateAsyncScope())
        {
            await scope.ServiceProvider.GetRequiredService<DatabaseSeeder>().SeedAsync("demo-password-hash");
        }

        Assert.DoesNotContain("ROLE_UPDATE=All", await GrantsAsync("EMPLOYEE"));
        Assert.Contains("WORK_READ=Dept", await GrantsAsync("DEPT_MANAGER"));
    }

    [PostgresFact]
    public async Task EveryDemoAccountHoldsTheRoleOfItsJobPosition()
    {
        var positions = await QueryAsync("""
            SELECT e.employee_code || '=' || jp.code
            FROM employee e JOIN job_position jp ON jp.id = e.job_position_id
            WHERE e.employee_code IN ('NV001', 'NV002', 'NV003', 'NV004', 'NV008', 'NV011', 'NV013', 'NV014', 'NV015', 'NV018', 'NV020', 'NV022', 'NV024')
            ORDER BY e.employee_code
            """);
        Assert.Equal([
            "NV001=BRANCH_MANAGER", "NV002=SALES", "NV003=SALES", "NV004=SALES", "NV008=SALES",
            "NV011=SALES_MANAGER", "NV013=SYS_ADMIN", "NV014=QA", "NV015=PGD_DIRECTOR", "NV018=PGD_DIRECTOR",
            "NV020=SALES", "NV022=QA", "NV024=SALES",
        ], positions);

        var mismatches = await QueryAsync("""
            SELECT e.employee_code || '=' || jp.code || '/' || r.code
            FROM user_role ur
            JOIN account a ON a.id = ur.account_id
            JOIN employee e ON e.id = a.employee_id
            JOIN job_position jp ON jp.id = e.job_position_id
            JOIN role r ON r.id = ur.role_id
            WHERE e.employee_code LIKE 'NV%'
              AND r.code <> CASE jp.code
                  WHEN 'SALES' THEN 'EMPLOYEE'
                  WHEN 'SALES_MANAGER' THEN 'DEPT_MANAGER'
                  WHEN 'BRANCH_MANAGER' THEN 'BRANCH_MANAGER' WHEN 'QA' THEN 'VERIFIER'
                  WHEN 'SYS_ADMIN' THEN 'SYSTEM_ADMIN' END
            """);
        Assert.Empty(mismatches);
    }

    [PostgresFact]
    public async Task SalesProfilesHaveCompleteWeightsAtEveryLevel()
    {
        var totals = await QueryAsync("""
            SELECT ep.code || '=' || ep.status || '=' || trim_scale(sum(i.weight_percent))::text || '=' || count(*)
            FROM evaluation_profile ep
            JOIN evaluation_profile_item i ON i.evaluation_profile_id = ep.id AND i.parent_item_id IS NULL
            GROUP BY ep.code, ep.version, ep.status
            ORDER BY ep.code, ep.version
            """);
        Assert.Equal(
            ["EP-SALES=ACTIVE=100=3", "EP-SALES=DRAFT=100=3", "EP-SALES-MANAGER=ACTIVE=100=3", "EP-SALES-YEARKPI=INACTIVE=100=22"],
            totals);

        // EP-SALES v2 is Profile B of the Master Spec (File 15): 17 business KPIs in place of 16.
        var groups = await QueryAsync("""
            SELECT ep.code || '=' || root.display_order || '=' || trim_scale(root.weight_percent)::text
                || '=' || trim_scale(sum(leaf.weight_percent))::text || '=' || count(*)
            FROM evaluation_profile ep
            JOIN evaluation_profile_item root ON root.evaluation_profile_id = ep.id
            JOIN evaluation_profile_item leaf ON leaf.parent_item_id = root.id
            GROUP BY ep.code, ep.version, root.id
            ORDER BY ep.code, ep.version, root.display_order
            """);
        Assert.Equal(
            [
                "EP-SALES=1=70=100=16", "EP-SALES=2=20=100=3", "EP-SALES=3=10=100=3",
                "EP-SALES=1=70=100=17", "EP-SALES=2=20=100=3", "EP-SALES=3=10=100=3",
                "EP-SALES-MANAGER=1=70=100=16", "EP-SALES-MANAGER=2=20=100=3", "EP-SALES-MANAGER=3=10=100=3",
            ],
            groups);
    }

    [PostgresFact]
    public async Task SystemAdminHoldsEveryGrantAtAllScopeButNotTheDevelopmentWildcard()
    {
        var system = await GrantsAsync("SYSTEM_ADMIN");

        Assert.NotEmpty(system);
        Assert.DoesNotContain(system, g => g.StartsWith("FULL_ACCESS=", StringComparison.Ordinal));
        Assert.Contains("ROLE_UPDATE=All", system);
        Assert.Contains("WORK_TYPE_MANAGE=All", system);
        Assert.DoesNotContain(system, grant => grant.StartsWith("WORK_TYPE_APPROVE=", StringComparison.Ordinal));
        Assert.All(system, grant => Assert.EndsWith("=All", grant, StringComparison.Ordinal));
    }

    [PostgresFact]
    public async Task OnlyTheOrganizationRolesCanOpenTheOrganizationScreens()
    {
        var holders = await QueryAsync("""
            SELECT r.code || '=' || rp.scope
            FROM role_permission rp
            JOIN role r ON r.id = rp.role_id
            JOIN permission p ON p.id = rp.permission_id
            WHERE p.code = 'ORGANIZATION_READ'
            ORDER BY r.code
            """);

        Assert.Equal(
            ["BRANCH_MANAGER=Branch", "DEPT_MANAGER=Dept", "SYSTEM_ADMIN=All"],
            holders);
    }

    [PostgresFact]
    public async Task OnlyTheManagersCanManageJobPositionsAndTheSystemAdministratorCannot()
    {
        var holders = await QueryAsync("""
            SELECT r.code || '=' || rp.scope
            FROM role_permission rp
            JOIN role r ON r.id = rp.role_id
            JOIN permission p ON p.id = rp.permission_id
            WHERE p.code = 'JOB_POSITION_MANAGE'
            ORDER BY r.code
            """);

        Assert.Equal(["BRANCH_MANAGER=Branch", "DEPT_MANAGER=Dept"], holders);
    }

    [PostgresFact]
    public async Task TheSalesCatalogContainsExactlyTheSupportedKpisInTheirGroups()
    {
        var rows = await QueryAsync("""
            SELECT g.code || '=' || k.code
            FROM kpi_definition k JOIN kpi_group g ON g.id = k.kpi_group_id
            ORDER BY g.code, k.code
            """);

        Assert.Equal(
            [
                "COMPLIANCE=KPI_DOC_COMPLIANCE", "COMPLIANCE=KPI_RISK_SEVERE", "COMPLIANCE=KPI_TRAINING",
                "SALES=KPI_ACC_OPEN", "SALES=KPI_ACTIVE_CUST", "SALES=KPI_AUTO_SAVING",
                "SALES=KPI_CARD_ACTIVE", "SALES=KPI_CARD_CREDIT", "SALES=KPI_CARD_DEBIT", "SALES=KPI_CASA",
                "SALES=KPI_CHURN", "SALES=KPI_CROSS_SELL", "SALES=KPI_DIRECT_LOAN_DISB", "SALES=KPI_EBANK_ACTIVE",
                "SALES=KPI_FEE_CARD", "SALES=KPI_FX_FEE", "SALES=KPI_INSURANCE", "SALES=KPI_INSURANCE_CNT",
                "SALES=KPI_LEAD_CONV", "SALES=KPI_LOAN_DISB", "SALES=KPI_LOAN_OUTSTANDING", "SALES=KPI_NEW_CUST", "SALES=KPI_NFI",
                "SALES=KPI_QR", "SALES=KPI_TERM_DEP",
                "SERVICE_QUALITY=KPI_1STAR_RATE", "SERVICE_QUALITY=KPI_COMPLAINT", "SERVICE_QUALITY=KPI_CSAT",
            ],
            rows);
        Assert.Equal(["COMPLIANCE", "SALES", "SERVICE_QUALITY"], await QueryAsync("SELECT code FROM kpi_group ORDER BY code"));
    }

    /// <summary>% targets are percentage points, as PerformanceScoreFormula scales a % ratio by 100.</summary>
    [PostgresFact]
    public async Task EveryKpiHas2026ActualsAndPercentTargetsArePercentagePoints()
    {
        var percentTargets = await QueryAsync("""
            SELECT k.code || '=' || t.target_value::numeric(10, 1)
            FROM target_assignment t
            JOIN kpi_definition k ON k.id = t.kpi_definition_id AND trim(k.unit) = '%'
            JOIN department d ON d.id = t.department_id AND d.code = 'CN-HN'
            JOIN evaluation_period p ON p.id = t.evaluation_period_id AND p.code = '2026'
            ORDER BY k.code
            """);

        Assert.Equal(
            ["KPI_1STAR_RATE=2.0", "KPI_CARD_ACTIVE=85.0", "KPI_CHURN=3.5",
             "KPI_DOC_COMPLIANCE=98.0", "KPI_LEAD_CONV=25.0", "KPI_TRAINING=100.0"],
            percentTargets);

        // Only the KPIs whose target is zero incidents, and the two D20 credit KPIs that start in 2027, have no nonzero
        // 2026 actual.
        var withoutActuals = await QueryAsync("""
            SELECT k.code FROM kpi_definition k
            WHERE NOT EXISTS (
                SELECT 1 FROM actual_progress ap
                JOIN target_assignment t ON t.id = ap.target_assignment_id
                WHERE t.kpi_definition_id = k.id AND ap.value <> 0
                  AND ap.progress_date BETWEEN DATE '2026-01-01' AND DATE '2026-12-31')
            ORDER BY k.code
            """);

        Assert.Equal(["KPI_COMPLAINT", "KPI_DIRECT_LOAN_DISB", "KPI_LOAN_OUTSTANDING", "KPI_RISK_SEVERE"], withoutActuals);
    }

    /// <summary>SCR-STRAT-05 needs every feedback state on the Hoàn Kiếm Q4 term deposit targets, and the demo employee needs a target.</summary>
    [PostgresFact]
    public async Task EmployeeTargetFeedbackCoversConfirmedCommentedAndNotViewed()
    {
        // The rollback test in this class can drop and recreate target_assignment_feedback empty; reseed (idempotent).
        await using (var scope = fixture.Provider!.CreateAsyncScope())
        {
            await scope.ServiceProvider.GetRequiredService<DatabaseSeeder>().SeedAsync("demo-password-hash");
        }

        var states = await QueryAsync("""
            SELECT e.employee_code || '=' || COALESCE(f.type::text, 'NOT_VIEWED')
            FROM target_assignment ta
            JOIN employee e ON e.id = ta.employee_id
            JOIN kpi_definition k ON k.id = ta.kpi_definition_id AND k.code = 'KPI_TERM_DEP'
            LEFT JOIN target_assignment_feedback f ON f.target_assignment_id = ta.id
            WHERE ta.evaluation_period_id = '5eed0000-0000-0000-000f-000000000003' AND ta.status = 'ACTIVE'
              AND e.employee_code IN ('NV004', 'NV005', 'NV006', 'NV007')
            ORDER BY e.employee_code
            """);

        Assert.Equal(["NV004=CONFIRM", "NV005=COMMENT", "NV006=NOT_VIEWED", "NV007=NOT_VIEWED"], states);
        Assert.Equal(["NV012=COMMENT"], await QueryAsync("""
            SELECT e.employee_code || '=' || f.type::text
            FROM target_assignment_feedback f JOIN employee e ON e.id = f.employee_id
            WHERE f.target_assignment_id = md5('seed-sales-target:NV012:KPI_TERM_DEP:2026')::uuid
            """));
        Assert.Equal(["NV010=RECONFIRM"], await QueryAsync("""
            SELECT e.employee_code || '=' || a.status
            FROM employee_target_ack a JOIN employee e ON e.id = a.employee_id
            WHERE e.employee_code = 'NV010' AND a.year = 2026
            """));
    }

    [PostgresFact]
    public async Task SeedingAgainIsIdempotentAndRemovesRolesThatAnEarlierSeedAddedByMistake()
    {
        // Simulate a database seeded by the previous layout: NV002 also holds two extra roles.
        await ExecuteAsync("""
            INSERT INTO user_role (account_id, role_id)
            SELECT a.id, r.id FROM account a
            JOIN employee e ON e.id = a.employee_id AND e.employee_code = 'NV002'
            JOIN role r ON r.code IN ('BRANCH_MANAGER', 'VERIFIER')
            ON CONFLICT DO NOTHING
            """);
        Assert.Equal(["3"], await QueryAsync("""
            SELECT count(*)::text FROM user_role ur JOIN account a ON a.id = ur.account_id
            JOIN employee e ON e.id = a.employee_id WHERE e.employee_code = 'NV002'
            """));

        await using (var scope = fixture.Provider!.CreateAsyncScope())
        {
            await scope.ServiceProvider.GetRequiredService<DatabaseSeeder>().SeedAsync("demo-password-hash");
            await scope.ServiceProvider.GetRequiredService<DatabaseSeeder>().SeedAsync("demo-password-hash");
        }

        var roles = await QueryAsync("""
            SELECT e.employee_code || '=' || r.code
            FROM user_role ur JOIN account a ON a.id = ur.account_id
            JOIN employee e ON e.id = a.employee_id JOIN role r ON r.id = ur.role_id
            WHERE e.employee_code LIKE 'NV%' ORDER BY e.employee_code
            """);
        Assert.Equal(ExpectedAccountRoles, roles);
        Assert.Equal([ExpectedAccountRoles.Length.ToString(System.Globalization.CultureInfo.InvariantCulture)], await QueryAsync("SELECT count(*)::text FROM account a JOIN employee e ON e.id = a.employee_id WHERE e.employee_code LIKE 'NV%'"));
    }

    [PostgresFact]
    public async Task TwoBranchesPhoCoAndHoaLacAreSeededWithAccountsObjectivesAndQuotas()
    {
        var branches = await QueryAsync("SELECT code || '=' || name FROM department WHERE level_type = 'BRANCH' ORDER BY code");
        Assert.Equal(["CN-HL=Hoà Lạc", "CN-HN=Phố Cổ"], branches);
        var departments = await QueryAsync("SELECT code || '=' || name FROM department WHERE level_type = 'DEPARTMENT' ORDER BY code");
        Assert.Equal(["CN-HL-TS=Phòng Kinh doanh Hoà Lạc", "CN-HN-TS=Phòng Kinh doanh Phố Cổ"], departments);
        Assert.Equal(["0"], await QueryAsync("SELECT count(*)::text FROM department WHERE level_type = 'TEAM'"));
        Assert.Equal(["4"], await QueryAsync("SELECT count(*)::text FROM department"));

        var hlAccounts = await QueryAsync("""
            SELECT a.username
            FROM account a
            JOIN employee e ON e.id = a.employee_id
            JOIN department d ON d.id = e.department_id
            WHERE d.code = 'CN-HL' OR d.code LIKE 'CN-HL-%'
            ORDER BY a.username
            """);
        Assert.Equal(10, hlAccounts.Count);
        Assert.Contains("bm.hola@bpms.com", hlAccounts);
        Assert.Contains("dm.hola@bpms.com", hlAccounts);
        Assert.Contains("qa.hola@bpms.com", hlAccounts);

        var branchObjectives = await QueryAsync("""
            SELECT bo.code || '=' || COALESCE(b.code, 'HQ')
            FROM business_objective bo
            LEFT JOIN department b ON b.id = bo.branch_id
            WHERE bo.code IN ('OBJ-2026-TT', 'OBJ-2026-HL', 'OBJ-2026-HL-HDV', 'OBJ-2027-PLAN')
            ORDER BY bo.code
            """);
        Assert.Equal(
            ["OBJ-2026-HL=CN-HL", "OBJ-2026-HL-HDV=CN-HL", "OBJ-2026-TT=CN-HN", "OBJ-2027-PLAN=HQ"],
            branchObjectives);
    }

    [PostgresFact]
    public async Task ReseedingPreservesAnOverlappingMappingFromAnOlderSeed()
    {
        const string seededId = "5eed0000-0000-0000-000d-000000000008";
        const string legacyId = "5eed0000-0000-0000-000d-000000000099";
        await ExecuteAsync($"""
            DELETE FROM work_type_kpi WHERE id = '{seededId}';
            INSERT INTO work_type_kpi (id, work_type_id, kpi_definition_id, is_required, multiplier, effective_from)
            VALUES ('{legacyId}', '5eed0000-0000-0000-000c-000000000005',
                    '5eed0000-0000-0000-0005-000000000110', TRUE, 1.0, '2026-01-01');
            """);
        try
        {
            await using var scope = fixture.Provider!.CreateAsyncScope();
            await scope.ServiceProvider.GetRequiredService<DatabaseSeeder>().SeedAsync("demo-password-hash");
            Assert.Equal([legacyId], await QueryAsync($"SELECT id::text FROM work_type_kpi WHERE id = '{legacyId}'"));
        }
        finally
        {
            await ExecuteAsync($"""
                DELETE FROM work_type_kpi WHERE id = '{legacyId}';
                INSERT INTO work_type_kpi (id, work_type_id, kpi_definition_id, is_required, multiplier, effective_from)
                VALUES ('{seededId}', '5eed0000-0000-0000-000c-000000000005',
                        '5eed0000-0000-0000-0005-000000000110', TRUE, 1.0, '2026-01-01');
                """);
        }
    }

    [PostgresFact]
    public async Task AnAdministratorsExtraRoleOnANonDemoAccountIsNotTouched()
    {
        var account = Guid.NewGuid();
        var suffix = account.ToString("N")[..8];
        await ExecuteAsync($"""
            INSERT INTO employee (id, employee_code, full_name, email, department_id, job_position_id)
              SELECT '{account}', 'X{suffix}', 'X', 'x{suffix}@test.local', department_id, job_position_id FROM employee WHERE employee_code = 'NV004';
            INSERT INTO account (id, employee_id, username, password_hash) VALUES ('{account}', '{account}', 'x{suffix}', 'h');
            INSERT INTO user_role (account_id, role_id) SELECT '{account}', id FROM role WHERE code IN ('EMPLOYEE', 'VERIFIER');
            """);

        await using (var scope = fixture.Provider!.CreateAsyncScope())
        {
            await scope.ServiceProvider.GetRequiredService<DatabaseSeeder>().SeedAsync("demo-password-hash");
        }

        Assert.Equal(["2"], await QueryAsync($"SELECT count(*)::text FROM user_role WHERE account_id = '{account}'"));
    }

    [PostgresFact]
    public async Task TheGrantMigrationCopiesTheSourceRolesAndCanBeRolledBackWithoutLosingOrganizationRead()
    {
        // Down migrations reset profile status and drop the multiplier column.
        // Isolate the rollback from the fixture used by the seed assertions.
        var rollbackFixture = new DemoSeedDatabaseFixture();
        try
        {
            await rollbackFixture.InitializeAsync();

            await using var scope = rollbackFixture.Provider!.CreateAsyncScope();
            var migrator = scope.ServiceProvider.GetRequiredService<AppDbContext>().GetService<IMigrator>();
            var before = await GrantsAsync("DEPT_MANAGER", rollbackFixture.ConnectionString);

            await using var connection = new NpgsqlConnection(rollbackFixture.ConnectionString);
            await connection.OpenAsync();
            await using (var prepare = new NpgsqlCommand("""
                CREATE TEMP TABLE roster_positions AS
                SELECT e.id, p.code FROM employee e JOIN job_position p ON p.id = e.job_position_id;
                """, connection))
            {
                await prepare.ExecuteNonQueryAsync();
            }

            await rollbackFixture.MoveEmployeesToStaffPositionAsync();
            await rollbackFixture.SuspendPhase2RollbackBlockersAsync();
            await migrator.MigrateAsync("20261027120000_SeedOrganizationReadAccess");
            var afterRollback = await GrantsAsync("DEPT_MANAGER", rollbackFixture.ConnectionString);
            await migrator.MigrateAsync();
            await rollbackFixture.RestorePhase2RollbackBlockersAsync();

            await using (var restore = new NpgsqlCommand("""
                UPDATE employee e SET job_position_id = p.id
                FROM roster_positions roster JOIN job_position p ON p.code = roster.code
                WHERE e.id = roster.id AND e.job_position_id <> p.id;
                """, connection))
            {
                await restore.ExecuteNonQueryAsync();
            }

            await scope.ServiceProvider.GetRequiredService<DatabaseSeeder>().SeedAsync("demo-password-hash");
            var reapplied = await GrantsAsync("DEPT_MANAGER", rollbackFixture.ConnectionString);

            Assert.Equal(["ORGANIZATION_READ=Dept"], afterRollback);
            Assert.Equal(before, reapplied);
        }
        finally
        {
            await rollbackFixture.DisposeAsync();
        }
    }

    [Fact]
    public void TheLatestMigrationsAreInOrder()
    {
        using var scope = fixture.Provider?.CreateScope() ?? new ServiceCollection().AddDataAccess("Host=unused").BuildServiceProvider().CreateScope();
        var allMigrations = scope.ServiceProvider.GetRequiredService<AppDbContext>().Database.GetMigrations().ToArray();

        Assert.Equal("20261221141636_RenameBranchesAndRemoveUnusedTeams", allMigrations[^1]);
        // The dev migration and the KPI Phase 2 migration landed together.
        Assert.Equal("20261221015257_KpiCalculationPhase2HistorySnapshotSignedActual", allMigrations[^2]);
        Assert.Equal("20261216194920_AddBranchIdToBusinessObjective", allMigrations[^3]);
        Assert.Equal("20261216110000_AddPermissionSetupSidebarItem", allMigrations[^4]);
        Assert.Equal("20261216100000_RenameSystemAdminRoleToVietnamese", allMigrations[^5]);
        Assert.Equal("20261215063200_ReworkAppealTwoLevelWorkflow", allMigrations[^6]);
        Assert.Equal("20261215010000_ReplaceTargetOverviewSidebarItem", allMigrations[^7]);
        Assert.Equal("20261214074918_RemoveCallRecordingAiTriage", allMigrations[^8]);
        Assert.Equal("20261213162400_AddTargetPlanVersionDepartment", allMigrations[^9]);
        Assert.Equal("20261213144128_DropRankingSlotQuotas", allMigrations[^10]);
        Assert.Equal("20261213141749_PeriodRankingRatioConfig", allMigrations[^11]);
        Assert.Equal("20261213104304_AddTargetKind", allMigrations[^12]);
        Assert.Equal("20261213090000_RemoveHalfYearPeriodLevel", allMigrations[^13]);
        Assert.Equal("20261213082348_EvaluationFullWorkflowAndSnapshot", allMigrations[^14]);
        Assert.Equal("20261213062330_AddTargetPlanVersion", allMigrations[^15]);
        Assert.Equal("20261210140949_NormalizeKpiCap", allMigrations[^16]);
        Assert.Equal("20261210120000_RemoveHrOfficerRole", allMigrations[^17]);
        Assert.Equal("20261210061438_KpiConversionUnitSize", allMigrations[^18]);
        Assert.Equal("20261209081855_AddKpiPointsPerUnit", allMigrations[^19]);
        Assert.Equal("20261208213500_RemoveTellerJobPositions", allMigrations[^20]);
        Assert.Equal("20261208161000_RemoveQueueCounterSystem", allMigrations[^21]);
        Assert.Equal("20261208032640_AddEmployeePlanDraft", allMigrations[^22]);
        Assert.Equal("20261207155344_PointBasedEvaluationRules", allMigrations[^23]);
        Assert.Equal("20261207033008_AddTargetPlanDraft", allMigrations[^24]);
        Assert.Equal("20261202150000_AddTargetPlanSidebarItem", allMigrations[^25]);
        Assert.Equal("20261202084444_AddTargetAssignmentValueSource", allMigrations[^26]);
        Assert.Equal("20261201120000_StandardizeRolePermissionMatrix", allMigrations[^27]);
        Assert.Equal("20261129103507_AddWorkTypeMultiplierRequests", allMigrations[^28]);
        Assert.Equal("20261129031751_AddCampaignOwnerDepartment", allMigrations[^29]);
        var migrations = allMigrations[..^29];

        Assert.Equal("20261127041931_AddFocusKpisToEvaluationPeriod", migrations[^1]);
        Assert.Equal("20261126120000_AddQueueCounterPermission", migrations[^2]);
        Assert.Equal("20261126090000_GrantQualityFlagToDeptManager", migrations[^3]);
        Assert.Equal("20261126072205_AddEvaluationPeriodToRankingSlotQuota", migrations[^4]);
        Assert.Equal("20261125090000_ConvertTyVndKpisToVnd", migrations[^5]);
        Assert.Equal("20261124050823_CampaignLeadWorks", migrations[^6]);
        Assert.Equal("20261123132248_AddCampaignCustomer", migrations[^7]);
        Assert.Equal("20261123062514_AddCallRecordingAiTriage", migrations[^8]);
        Assert.Equal("20261123062510_AddServiceRatingImport", migrations[^9]);
        Assert.Equal("20261123062048_AddQualityFlagReviewTrail", migrations[^10]);
        Assert.Equal("20261120020000_RemoveEmployeeCheckEvaluationStatuses", migrations[^11]);
        Assert.Equal("20261119154738_ChangePerformanceEvaluationFinalFlow", migrations[^12]);
        Assert.Equal("20261119140000_ConsolidateRoles", migrations[^13]);
        Assert.Equal("20261119073218_AddRankingSlotTierC", migrations[^14]);
        Assert.Equal("20261118130133_AddEmployeeTargetAckAndChangeLog", migrations[^15]);
        Assert.Equal("20261118122406_AddRankingSlotQuota", migrations[^16]);
        Assert.Equal("20261117162433_GrantQaPermissionsToVerifier", migrations[^17]);
        Assert.Equal("20261117153644_GrantReconciliationRead", migrations[^18]);
        Assert.Equal("20261116175434_ExpandNotificationsAndPermissions", migrations[^19]);
        Assert.Equal("20261116130000_GrantEvaluationCalculate", migrations[^20]);
        Assert.Equal("20261116120000_AlignWorkResultItemTriggerWithProgressDate", migrations[^21]);
        Assert.Equal("20261116071858_AddAccountMustChangePassword", migrations[^22]);
        Assert.Equal("20261116041639_AddImportedTransactionCustomerCode", migrations[^23]);
        Assert.Equal("20261115073220_AddDynamicRankingPolicyAndSystemParameters", migrations[^24]);
        Assert.Equal("20261112092307_RemoveDirectScoreAppeals", migrations[^25]);
        Assert.Equal("20261112044702_AddWorkDetailChecklistAndActivity", migrations[^26]);
        Assert.Equal("20261112031743_AddResultSubmissionCarryOver", migrations[^27]);
        Assert.Equal("20261110000000_GrantTransactionImportToManagersAndQa", migrations[^28]);
        Assert.Equal("20261109182557_AddImportBatchError", migrations[^29]);
        Assert.Equal("20261108063514_AddTargetVersionEffectiveDates", migrations[^30]);
        Assert.Equal("20261105160000_AddRiskEventScreens", migrations[^31]);
        Assert.Equal("20261105151226_AddSystemParameters", migrations[^32]);
        Assert.Equal("20261105150000_FixInvalidateProgressUsesRawValue", migrations[^33]);
        Assert.Equal("20261105094144_AddQaItemCode", migrations[^34]);
        Assert.Equal("20261105082939_AddQualityAssurance", migrations[^35]);
        Assert.Equal("20261104171857_AddKpiCatalogFields", migrations[^36]);
        Assert.Equal("20261104160611_AddWorkTransactionReconcile", migrations[^37]);
        Assert.Equal("20261104153505_AddTransactionImport", migrations[^38]);
        Assert.Equal("20261104121610_AddNotifications", migrations[^39]);
        Assert.Equal("20261104100000_RemoveReportsComplaintsSidebarItem", migrations[^40]);
        Assert.Equal("20261104090751_AddContributionWeightedActual", migrations[^41]);
        Assert.Equal("20261104090000_GrantAppealDecisionToBranchManager", migrations[^42]);
        Assert.Equal("20261103171853_AddScoreEntryAdjustmentKind", migrations[^43]);
        Assert.Equal("20261103132840_AddObjectiveWeightAndKpiRequestApproval", migrations[^44]);
        Assert.Equal("20261103112541_UpdateTargetChildrenSumTriggerBySplitDimension", migrations[^45]);
        Assert.Equal("20261102134713_AddDataImportSupport", migrations[^46]);
        Assert.Equal("20261102112929_AddWorkTypeProductMultiplier", migrations[^47]);
        Assert.Equal("20261101165132_AddEvaluationProfileApproval", migrations[^48]);
    }

    [PostgresFact]
    public async Task TheSidebarMigrationRemovesTheRetiredItemAndItsRouteAndKeepsTheRest()
    {
        await using var scope = fixture.Provider!.CreateAsyncScope();
        var migrator = scope.ServiceProvider.GetRequiredService<AppDbContext>().GetService<IMigrator>();
        await fixture.SuspendPhase2RollbackBlockersAsync();
        await migrator.MigrateAsync("20261104090000_GrantAppealDecisionToBranchManager");
        await ExecuteAsync("""
            DELETE FROM sidebar_configurations WHERE role IN ('sidebar-old', 'sidebar-clean');
            INSERT INTO sidebar_configurations (id, role, item_ids, version, routes, created_at, is_deleted)
            VALUES
              (gen_random_uuid(), 'sidebar-old', ARRAY['overview','reportsComplaints','appeals'], 3,
               '{"reportsComplaints": "/home", "appeals": "/appeals"}'::jsonb, now(), false),
              (gen_random_uuid(), 'sidebar-clean', ARRAY['overview','appeals'], 5, '{"appeals": "/appeals"}'::jsonb, now(), false);
            """);

        await migrator.MigrateAsync();
        await migrator.MigrateAsync();
        await fixture.RestorePhase2RollbackBlockersAsync();

        Assert.Equal(["appeals,overview|3|appeals"], await QueryAsync("""
            SELECT (SELECT string_agg(i, ',' ORDER BY i) FROM unnest(item_ids) i) || '|' || version || '|'
                   || (SELECT string_agg(k, ',') FROM jsonb_object_keys(routes) k)
            FROM sidebar_configurations WHERE role = 'sidebar-old'
            """));
        Assert.Equal(["appeals,overview|5|appeals"], await QueryAsync("""
            SELECT (SELECT string_agg(i, ',' ORDER BY i) FROM unnest(item_ids) i) || '|' || version || '|'
                   || (SELECT string_agg(k, ',') FROM jsonb_object_keys(routes) k)
            FROM sidebar_configurations WHERE role = 'sidebar-clean'
            """));
        await ExecuteAsync("DELETE FROM sidebar_configurations WHERE role IN ('sidebar-old', 'sidebar-clean')");
    }

    /// <summary>The role's grants as <c>CODE=Scope</c>, ordered.</summary>
    private async Task<List<string>> GrantsAsync(string role, string? connectionString = null)
    {
        var rows = await QueryAsync($"""
            SELECT p.code || '=' || rp.scope
            FROM role_permission rp
            JOIN role r ON r.id = rp.role_id
            JOIN permission p ON p.id = rp.permission_id
            WHERE r.code = '{role}'
            """, connectionString);
        return [.. rows.Order(StringComparer.Ordinal)];
    }
    private async Task ExecuteAsync(string sql)
    {
        await using var connection = new NpgsqlConnection(fixture.ConnectionString);
        await connection.OpenAsync();
        await using var command = new NpgsqlCommand(sql, connection);
        await command.ExecuteNonQueryAsync();
    }

    [PostgresFact]
    public async Task ReconcileDemoDataIsSeededAndExistingWorkTypeKpisDefaultToCount()
    {
        // The rollback test in this class drops and recreates these tables empty; reseed (idempotent).
        await using (var scope = fixture.Provider!.CreateAsyncScope())
        {
            await scope.ServiceProvider.GetRequiredService<DatabaseSeeder>().SeedAsync("demo-password-hash");
        }

        var statuses = await QueryAsync("""
            SELECT e.employee_code || '/' || x.status || '/' || COALESCE(x.reason, '-') || '=' || count(*)
            FROM work_transaction x
            JOIN work w ON w.id = x.work_id
            JOIN employee e ON e.id = w.assignee_employee_id
            WHERE w.code LIKE 'W-DEMO-TX-%'
            GROUP BY e.employee_code, x.status, x.reason ORDER BY 1
            """);
        Assert.Equal(
            [
                "NV003/IN_REVIEW/-=1", "NV003/MATCHED/-=2",
                "NV003/NOT_MATCHED/EMPLOYEE_MISMATCH=1", "NV003/NOT_MATCHED/PRODUCT_MISMATCH=1",
                "NV004/IN_REVIEW/-=1", "NV004/MATCHED/-=2",
                "NV004/NOT_MATCHED/EMPLOYEE_MISMATCH=1", "NV004/NOT_MATCHED/PRODUCT_MISMATCH=1",
            ],
            statuses);

        var sources = await QueryAsync("SELECT conversion_basis || '=' || count(*) FROM kpi_definition k JOIN work_type_kpi m ON m.kpi_definition_id = k.id GROUP BY conversion_basis ORDER BY conversion_basis");
        Assert.Equal(["AMOUNT=6", "COUNT=12"], sources);

        var mappings = await QueryAsync("""
            SELECT wt.code || '=' || k.code || '=' || trim_scale(m.multiplier)::text || '=' || k.conversion_basis
            FROM work_type_kpi m JOIN work_type wt ON wt.id = m.work_type_id
            JOIN kpi_definition k ON k.id = m.kpi_definition_id
            ORDER BY wt.code, k.code
            """);
        Assert.Equal(
            [
                "GIAI_NGAN=KPI_LOAN_DISB=1=AMOUNT",
                "THE_TD_CLASSIC=KPI_CARD_CREDIT=1=COUNT", "THE_TD_GOLD=KPI_CARD_CREDIT=1.2=COUNT",
                "THE_TD_PLATINUM=KPI_CARD_CREDIT=1.5=COUNT", "WT_ACCOUNT_OPEN=KPI_ACC_OPEN=1=COUNT",
                "WT_ACCOUNT_OPEN=KPI_NEW_CUST=1=COUNT",
                "WT_AUTO_SAVING=KPI_AUTO_SAVING=1=COUNT", "WT_CARD_DEBIT_GOLD=KPI_CARD_DEBIT=1=COUNT",
                "WT_CARD_DEBIT_STD=KPI_CARD_DEBIT=1=COUNT", "WT_DEPOSIT=KPI_CASA=1=AMOUNT",
                "WT_DIRECT_LOAN=KPI_DIRECT_LOAN_DISB=1=AMOUNT",
                "WT_EBANKING=KPI_EBANK_ACTIVE=1=COUNT", "WT_FX=KPI_FX_FEE=1=AMOUNT",
                "WT_INSURANCE=KPI_INSURANCE=1=AMOUNT", "WT_INSURANCE=KPI_INSURANCE_CNT=1=COUNT",
                "WT_NEW_CUSTOMER=KPI_NEW_CUST=1=COUNT", "WT_QR_MERCHANT=KPI_QR=1=COUNT",
                "WT_TERM_DEPOSIT=KPI_TERM_DEP=1=AMOUNT",
            ],
            mappings);

        var positionLinks = await QueryAsync("""
            SELECT p.code || '=' || count(DISTINCT m.work_type_id)
            FROM job_position_work_type link
            JOIN job_position p ON p.id = link.job_position_id
            JOIN work_type_kpi m ON m.work_type_id = link.work_type_id
            GROUP BY p.code ORDER BY p.code
            """);
        Assert.Equal(["PGD_DIRECTOR=15", "SALES=16", "SALES_MANAGER=15"], positionLinks);
    }

    private async Task<List<string>> QueryAsync(string sql, string? connectionString = null)
    {
        await using var connection = new NpgsqlConnection(connectionString ?? fixture.ConnectionString);
        await connection.OpenAsync();
        await using var command = new NpgsqlCommand(sql, connection);
        await using var reader = await command.ExecuteReaderAsync();
        var rows = new List<string>();
        while (await reader.ReadAsync())
        {
            rows.Add(reader.GetString(0));
        }

        return rows;
    }
}
