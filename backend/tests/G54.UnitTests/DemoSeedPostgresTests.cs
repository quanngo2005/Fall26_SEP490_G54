using G54.DAL;
using G54.DAL.Auditing;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Npgsql;

namespace G54.UnitTests;

/// <summary>One database and one EF service provider for the whole class (xunit builds a class instance per test).</summary>
public sealed class DemoSeedDatabaseFixture : IAsyncLifetime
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

        // The seed script runs as one command; the 30s default times out on a loaded CI runner.
        ConnectionString = new NpgsqlConnectionStringBuilder(admin) { Database = _database, Pooling = false, CommandTimeout = 300 }.ConnectionString;
        var services = new ServiceCollection();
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
/// Runs the real migrations and the real development seed (<c>seed_dev_data.sql</c> + demo accounts) on PostgreSQL and
/// checks what the demo accounts end up with: exactly one role each, and every role usable on its own, so a role can be
/// tried by signing in as one account. Skips when no Postgres is available (see <see cref="TestPostgres"/>).
/// </summary>
public sealed class DemoSeedPostgresTests(DemoSeedDatabaseFixture fixture) : IClassFixture<DemoSeedDatabaseFixture>
{
    private static readonly string[] ExpectedAccountRoles =
    [
        "NV001=BRANCH_MANAGER",
        "NV002=DEPT_MANAGER",
        "NV003=DEPT_MANAGER",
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
        "NV020=DEPT_MANAGER",
        "NV021=EMPLOYEE",
        "NV022=VERIFIER",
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

        Assert.Equal(22, perAccount.Count);
        Assert.All(perAccount, row => Assert.EndsWith("=1", row, StringComparison.Ordinal));
    }

    [PostgresFact]
    public async Task HdvAndDuNoAreStoredInFullVndLikeEveryOtherMonetaryKpi()
    {
        var rows = await QueryAsync("""
            SELECT k.code || '=' || k.unit || '=' || (max(ta.target_value) >= 1000000000)
            FROM kpi_definition k
            JOIN target_assignment ta ON ta.kpi_definition_id = k.id
            WHERE k.code IN ('HDV', 'DU_NO')
            GROUP BY k.code, k.unit
            ORDER BY k.code
            """);

        Assert.Equal(["DU_NO=VND=true", "HDV=VND=true"], rows);
    }

    [PostgresFact]
    public async Task ResetAndReseedKeepsLegacyMoneyTargetsAndProgressInVnd()
    {
        var database = new DemoSeedDatabaseFixture();
        try
        {
            await database.InitializeAsync();
            await using var scope = database.Provider!.CreateAsyncScope();
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            await using var reset = typeof(DatabaseSeeder).Assembly.GetManifestResourceStream("G54.DAL.Scripts.reset_dev_business_data.sql")!;
            using var reader = new StreamReader(reset);
            var resetSql = await reader.ReadToEndAsync();
            await db.Database.ExecuteSqlRawAsync(resetSql);

            var seeder = scope.ServiceProvider.GetRequiredService<DatabaseSeeder>();
            await seeder.SeedAsync("demo-password-hash");
            await seeder.SeedAsync("demo-password-hash");

            var employeeTargets = await db.Database.SqlQueryRaw<string>("""
                SELECT k.code || '|' || k.unit || '|' || p.period_type || '|' || (min(t.target_value) >= 1000000000)
                FROM target_assignment t
                JOIN kpi_definition k ON k.id = t.kpi_definition_id
                JOIN evaluation_period p ON p.id = t.evaluation_period_id
                WHERE k.code IN ('HDV', 'DU_NO') AND t.employee_id IS NOT NULL
                GROUP BY k.code, k.unit, p.period_type
                ORDER BY k.code, p.period_type::text
                """).ToListAsync();
            Assert.Equal([
                "DU_NO|VND|MONTH|true", "DU_NO|VND|QUARTER|true", "DU_NO|VND|YEAR|true",
                "HDV|VND|MONTH|true", "HDV|VND|QUARTER|true", "HDV|VND|YEAR|true",
            ], employeeTargets);

            var quarters = await db.Database.SqlQueryRaw<string>("""
                SELECT trim_scale(parent.target_value)::text || '|' || trim_scale(sum(child.target_value))::text
                FROM target_assignment parent
                JOIN target_assignment child ON child.parent_assignment_id = parent.id
                WHERE parent.id = '5eed0000-0000-0000-0015-000000000015'
                  AND child.split_dimension = 'ORG' AND child.status = 'ACTIVE'
                GROUP BY parent.target_value
                """).ToListAsync();
            Assert.Equal(["190000000000|190000000000"], quarters);

            var progress = await db.Database.SqlQueryRaw<string>("""
                SELECT k.code || '|' || (min(ap.value) >= 1000000000)
                FROM actual_progress ap
                JOIN target_assignment t ON t.id = ap.target_assignment_id
                JOIN kpi_definition k ON k.id = t.kpi_definition_id
                WHERE k.code IN ('HDV', 'DU_NO')
                GROUP BY k.code ORDER BY k.code
                """).ToListAsync();
            Assert.Equal(["DU_NO|true", "HDV|true"], progress);

            await AssertMoneySeedFeedbackAsync(db);
        }
        finally
        {
            await database.DisposeAsync();
        }
    }

    [PostgresFact]
    public async Task LegacyMoneyRepairConvertsKnownSeedRowsOnlyOnce()
    {
        var database = new DemoSeedDatabaseFixture();
        try
        {
            await database.InitializeAsync();
            await using var scope = database.Provider!.CreateAsyncScope();
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var migrator = db.GetService<IMigrator>();
            const string previous = "20261129103507_AddWorkTypeMultiplierRequests";
            await migrator.MigrateAsync(previous);
            await db.Database.ExecuteSqlRawAsync("""
                UPDATE target_change_log SET unit = 'tỷ VND', old_value = 400, new_value = 440
                WHERE id = md5('seed-2026-changelog-nv010-hdv')::uuid;

                UPDATE target_assignment_feedback SET proposed_q4 = 90
                WHERE id IN (md5('seed-2026-feedback-nv008')::uuid, '5eed0000-0000-0000-0036-000000000002');
                """);

            await migrator.MigrateAsync();
            await AssertMoneySeedFeedbackAsync(db);
            await migrator.MigrateAsync(previous);
            await migrator.MigrateAsync();
            await AssertMoneySeedFeedbackAsync(db);
            var unrelatedProposal = await db.Database.SqlQueryRaw<decimal>("""
                SELECT proposed_q4 FROM target_assignment_feedback
                WHERE id = '5eed0000-0000-0000-0036-000000000002'
                """).ToListAsync();
            Assert.Equal([90m], unrelatedProposal);
        }
        finally
        {
            await database.DisposeAsync();
        }
    }

    private static async Task AssertMoneySeedFeedbackAsync(AppDbContext db)
    {
        var rows = await db.Database.SqlQueryRaw<string>("""
            SELECT unit || '|' || trim_scale(old_value)::text || '|' || trim_scale(new_value)::text
            FROM target_change_log WHERE id = md5('seed-2026-changelog-nv010-hdv')::uuid
            UNION ALL
            SELECT trim_scale(proposed_q4)::text
            FROM target_assignment_feedback WHERE id = md5('seed-2026-feedback-nv008')::uuid
            ORDER BY 1
            """).ToListAsync();
        Assert.Equal(["90000000000", "VND|400000000000|440000000000"], rows);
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
    public async Task OnlyTheSixRolesExistAndEveryOneIsUsableOnItsOwn()
    {
        var roles = await QueryAsync("SELECT code FROM role ORDER BY code");
        Assert.Equal(["BRANCH_MANAGER", "DEPT_MANAGER", "EMPLOYEE", "HR_OFFICER", "SYSTEM_ADMIN", "VERIFIER"], roles);
        Assert.Contains("TRANSACTION_IMPORT_MANAGE=All", await GrantsAsync("DEPT_MANAGER"));
        Assert.Contains("WORK_READ=Department", await GrantsAsync("DEPT_MANAGER"));
    }

    [PostgresFact]
    public async Task BranchManagerGetsTheManagerPermissionsWithDepartmentScopesWidenedToBranch()
    {
        var manager = await GrantsAsync("DEPT_MANAGER");
        var branch = await GrantsAsync("BRANCH_MANAGER");

        var widened = manager
            .Where(grant => !grant.StartsWith("TRANSACTION_IMPORT_MANAGE=", StringComparison.Ordinal))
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
            ["BRANCH_MANAGER=Branch", "DEPT_MANAGER=Dept", "HR_OFFICER=All", "SYSTEM_ADMIN=All"],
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

    /// <summary>SCR-STRAT-05 needs every feedback state on the Q4 HDV employee targets, and the demo employee needs a target.</summary>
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
            JOIN kpi_definition k ON k.id = ta.kpi_definition_id AND k.code = 'HDV'
            LEFT JOIN target_assignment_feedback f ON f.target_assignment_id = ta.id
            WHERE ta.evaluation_period_id = '5eed0000-0000-0000-000f-000000000003' AND ta.status = 'ACTIVE'
              AND ta.parent_assignment_id IS NOT NULL
            ORDER BY e.employee_code
            """);

        Assert.Equal(["NV004=CONFIRM", "NV005=COMMENT", "NV006=NOT_VIEWED", "NV007=NOT_VIEWED"], states);
        Assert.Equal(["NV012=COMMENT"], await QueryAsync("""
            SELECT e.employee_code || '=' || f.type::text
            FROM target_assignment_feedback f JOIN employee e ON e.id = f.employee_id
            WHERE f.target_assignment_id = '5eed0000-0000-0000-0015-00000000000f'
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
            JOIN role r ON r.code IN ('HR_OFFICER', 'VERIFIER')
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
        Assert.Equal(["22"], await QueryAsync("SELECT count(*)::text FROM account a JOIN employee e ON e.id = a.employee_id WHERE e.employee_code LIKE 'NV%'"));
    }

    [PostgresFact]
    public async Task ReseedingPreservesAnOverlappingMappingFromAnOlderSeed()
    {
        const string seededId = "5eed0000-0000-0000-000d-000000000003";
        const string legacyId = "5eed0000-0000-0000-000d-000000000099";
        await ExecuteAsync($"""
            DELETE FROM work_type_kpi WHERE id = '{seededId}';
            INSERT INTO work_type_kpi (id, work_type_id, kpi_definition_id, is_required, multiplier, effective_from)
            VALUES ('{legacyId}', '5eed0000-0000-0000-000c-000000000002',
                    '5eed0000-0000-0000-0005-000000000001', TRUE, 1.0, '2026-01-01');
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
                VALUES ('{seededId}', '5eed0000-0000-0000-000c-000000000002',
                        '5eed0000-0000-0000-0005-000000000001', TRUE, 1.0, '2026-01-01');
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
        await using var scope = fixture.Provider!.CreateAsyncScope();
        var migrator = scope.ServiceProvider.GetRequiredService<AppDbContext>().GetService<IMigrator>();
        var before = await GrantsAsync("DEPT_MANAGER");

        await migrator.MigrateAsync("20261027120000_SeedOrganizationReadAccess");
        var afterRollback = await GrantsAsync("DEPT_MANAGER");
        await migrator.MigrateAsync();
        var reapplied = await GrantsAsync("DEPT_MANAGER");

        Assert.Equal(["ORGANIZATION_READ=Dept"], afterRollback);
        Assert.Equal(before, reapplied);
    }

    [Fact]
    public void TheLatestMigrationsAreInOrder()
    {
        using var scope = fixture.Provider?.CreateScope() ?? new ServiceCollection().AddDataAccess("Host=unused").BuildServiceProvider().CreateScope();
        var allMigrations = scope.ServiceProvider.GetRequiredService<AppDbContext>().Database.GetMigrations().ToArray();

        Assert.Equal("20261130052142_AddDepartmentTargetHandovers", allMigrations[^1]);
        Assert.Equal("20261129171550_RepairLegacyMoneySeedAmounts", allMigrations[^2]);
        Assert.Equal("20261129103507_AddWorkTypeMultiplierRequests", allMigrations[^3]);
        Assert.Equal("20261129031751_AddCampaignOwnerDepartment", allMigrations[^4]);
        var migrations = allMigrations[..^4];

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
    private async Task<List<string>> GrantsAsync(string role)
    {
        var rows = await QueryAsync($"""
            SELECT p.code || '=' || rp.scope
            FROM role_permission rp
            JOIN role r ON r.id = rp.role_id
            JOIN permission p ON p.id = rp.permission_id
            WHERE r.code = '{role}'
            """);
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
            SELECT status || '/' || COALESCE(reason, '-') || '=' || count(*)
            FROM work_transaction GROUP BY status, reason ORDER BY 1
            """);
        Assert.Equal(
            ["IN_REVIEW/-=1", "MATCHED/-=2", "NOT_MATCHED/EMPLOYEE_MISMATCH=1", "NOT_MATCHED/PRODUCT_MISMATCH=1"],
            statuses);

        var sources = await QueryAsync("SELECT value_source || '=' || count(*) FROM work_type_kpi GROUP BY value_source");
        Assert.Equal(["COUNT=10"], sources);

        var credited = await QueryAsync("""
            SELECT w.status || '/' || count(i.id)
            FROM work w
            JOIN work_transaction wt ON wt.work_id = w.id
            JOIN verified_work_result vwr ON vwr.work_transaction_id = wt.id
            JOIN work_result_item i ON i.verified_work_result_id = vwr.id
            GROUP BY w.status
            """);
        Assert.Equal(["DONE/2"], credited);
    }

    private async Task<List<string>> QueryAsync(string sql)
    {
        await using var connection = new NpgsqlConnection(fixture.ConnectionString);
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
