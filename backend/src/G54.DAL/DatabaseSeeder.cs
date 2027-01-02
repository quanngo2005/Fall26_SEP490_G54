using G54.DAL.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;

namespace G54.DAL;

/// <summary>Development seed mode. <see cref="AcceptanceFixtures"/> is off for dev/demo databases and on only in isolated
/// acceptance environments (<c>SeedData__AcceptanceFixtures=true</c> in the DbMigrator).
/// <see cref="BusinessDate"/> is the simulated demo day (Asia/Ho_Chi_Minh): operational seeds record Actual only before it.
/// <see cref="RandomSeed"/> fixes every generated value so the same inputs give the same business data.</summary>
public sealed record SeedDataOptions(bool AcceptanceFixtures = false, DateOnly? BusinessDate = null, int RandomSeed = 49054)
{
    public static readonly DateOnly DefaultBusinessDate = new(2027, 1, 18);
    public DateOnly EffectiveBusinessDate => BusinessDate ?? DefaultBusinessDate;
}

public sealed class DatabaseSeeder(AppDbContext dbContext, SeedDataOptions options)
{
    private readonly AppDbContext _dbContext = dbContext;
    private readonly SeedDataOptions _options = options;

    /// <summary>
    /// Permissions the SYSTEM_ADMIN role never receives automatically. It reads and configures evaluations but does not
    /// submit, calibrate, calculate or finalize them (5E, N18), does not decide work results,
    /// and only reads risk events, quality flags and QA samples (TC-A02).
    /// </summary>
    public static readonly string[] SystemAdminExcludedPermissions =
        ["FULL_ACCESS", "DEPARTMENT_MANAGE", "EMPLOYEE_MANAGE", "JOB_POSITION_MANAGE", "WORK_TYPE_APPROVE",
         "EVALUATION_SUBMIT", "EVALUATION_CALIBRATE", "EVALUATION_CALCULATE", "EVALUATION_FINALIZE",
         "VERIFICATION_DECIDE",
         "RISK_EVENT_CREATE", "RISK_EVENT_CONFIRM", "RISK_EVENT_DISMISS", "RISK_EVENT_RESOLVE", "RISK_EVENT_REVERSE",
         "QUALITY_FLAG_CREATE", "QUALITY_FLAG_REWORK", "QUALITY_FLAG_DISMISS", "QA_SAMPLE_DECIDE",
         "CUSTOMER_CONTACT"];

    private const string ScriptResourcePrefix = "G54.DAL.Scripts.";

    // Execution order of each mode; a new script must be added here. Later scripts read temp tables of earlier ones.
    private static readonly string[] DemoScripts =
        ["Acceptance.00_remove_acceptance_fixtures.sql", "Seed.01_master_data.sql", "Seed.02_targets_2025_2026.sql",
         "Seed.03_performance_2025_2026.sql", "Seed.04_demo_samples.sql", "Seed.05_foundation_2027.sql",
         "Seed.06_targets_2027.sql", "Seed.07_operations_2027.sql"];

    // Acceptance mode adds the fixed cases (dates relative to CURRENT_DATE). D03: files 06 and 07 share the 2027 slots of
    // NV046/047-SO with that fixture, and 07 closes open works its tests use, so an acceptance database skips both. File 05 runs
    // before the fixture because it creates the 2027 months, and the fixture skips its cases when today has no MONTH period.
    private static readonly string[] AcceptanceScripts =
        ["Acceptance.00_remove_acceptance_fixtures.sql", "Seed.01_master_data.sql", "Seed.02_targets_2025_2026.sql",
         "Seed.03_performance_2025_2026.sql", "Seed.04_demo_samples.sql", "Seed.05_foundation_2027.sql",
         "Acceptance.01_dashboard.sql", "Acceptance.02_extra_cases.sql"];
    private static readonly TimeSpan SeedCommandTimeout = TimeSpan.FromMinutes(5);

    // Seeded demo employees (NV001-NV045 and Sales acceptance accounts) -> the single role of their job position (one role per account), the same
    // mapping as G54.BLL PositionMapping. Accounts use the employee email as username.
    private const string DemoUserRolesSql = """
        WITH position_role(position_code, role_code) AS (VALUES
            ('SALES', 'EMPLOYEE'),
            ('SALES_MANAGER', 'DEPT_MANAGER'),
            ('PGD_DIRECTOR', 'DEPT_MANAGER'),
            ('BRANCH_MANAGER', 'BRANCH_MANAGER'), ('QA', 'VERIFIER'), ('SYS_ADMIN', 'SYSTEM_ADMIN')
        ),
        demo AS (
            SELECT e.employee_code, pr.role_code
            FROM employee e
            JOIN job_position jp ON jp.id = e.job_position_id
            JOIN position_role pr ON pr.position_code = jp.code
            WHERE e.employee_code IN (SELECT 'NV' || lpad(n::text, 3, '0') FROM generate_series(1, 45) AS n)
               OR e.employee_code IN ('NV046-SO', 'NV047-SO')
        ),
        removed AS (
            DELETE FROM user_role ur
            USING account a, employee e, demo d, role r
            WHERE ur.account_id = a.id
              AND a.employee_id = e.id
              AND e.employee_code = d.employee_code
              AND ur.role_id = r.id
              AND r.code <> d.role_code
            RETURNING ur.id
        )
        INSERT INTO user_role (account_id, role_id)
        SELECT a.id, r.id
        FROM demo m
        JOIN employee e ON e.employee_code = m.employee_code
        JOIN account a ON a.employee_id = e.id
        JOIN role r ON r.code = m.role_code
        ON CONFLICT DO NOTHING;
        """;
    /// <summary>
    /// Seeds idempotent development data. When <paramref name="demoPasswordHash"/> is
    /// provided, login accounts are created for the seeded employees with that hash.
    /// </summary>
    public async Task SeedAsync(string? demoPasswordHash = null, CancellationToken cancellationToken = default)
    {
        await using var transaction = await BeginSeedTransactionAsync("2025", cancellationToken);
        // The fixture is removed first in both modes: demo data keeps none, and acceptance re-creates it for the
        // current month, so a run in a new month or year never moves an old fixture row across periods.
        await RunScriptsAsync(_options.AcceptanceFixtures ? AcceptanceScripts : DemoScripts, cancellationToken);

        if (!string.IsNullOrEmpty(demoPasswordHash))
        {
            var now = DateTimeOffset.UtcNow;
            var existingDemoAccounts = await _dbContext.Accounts
                .Where(account => account.Employee.EmployeeCode.StartsWith("NV")
                    && account.PasswordHash != demoPasswordHash)
                .ToListAsync(cancellationToken);
            foreach (var account in existingDemoAccounts)
            {
                account.PasswordHash = demoPasswordHash;
                account.UpdatedAt = now;
            }

            var employees = await _dbContext.Employees
                .Where(item => item.EmployeeCode.StartsWith("NV")
                    && !_dbContext.Accounts.Any(account => account.EmployeeId == item.Id))
                .ToListAsync(cancellationToken);
            foreach (var employee in employees)
            {
                _dbContext.Accounts.Add(new Account
                {
                    EmployeeId = employee.Id,
                    Username = employee.Email.ToLowerInvariant(),
                    PasswordHash = demoPasswordHash,
                    LastSyncAt = now,
                    UpdatedAt = now,
                });
            }

            await _dbContext.SaveChangesAsync(cancellationToken);
            // sql-reviewed: executes compile-time constant SQL synchronizing seeded demo user roles
            await _dbContext.Database.ExecuteSqlRawAsync(DemoUserRolesSql, cancellationToken);
        }

        await transaction.CommitAsync(cancellationToken);
    }

    private async Task<IDbContextTransaction> BeginSeedTransactionAsync(string evaluationScope, CancellationToken cancellationToken)
    {
        // Each script is one command; the comparison-year and evaluation scripts insert tens of thousands of
        // trigger-validated rows and can run past Npgsql's 30-second default on a busy machine.
        _dbContext.Database.SetCommandTimeout(SeedCommandTimeout);
        var transaction = await _dbContext.Database.BeginTransactionAsync(cancellationToken);
        // Transaction-local settings read by the seed scripts: the simulated business date (never CURRENT_DATE), the
        // deterministic random seed, the bank's time zone, the evaluation years to build and whether an earlier run already
        // wrote the 2026 history. The machine clock is not touched.
        var businessDate = _options.EffectiveBusinessDate.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture);
        var randomSeed = _options.RandomSeed.ToString(System.Globalization.CultureInfo.InvariantCulture);
        await _dbContext.Database.ExecuteSqlInterpolatedAsync(
            $"SELECT set_config('bpms.business_date', {businessDate}, true), set_config('bpms.random_seed', {randomSeed}, true), set_config('TimeZone', 'Asia/Ho_Chi_Minh', true), set_config('bpms.evaluation_scope', {evaluationScope}, true), set_config('bpms.history_2026_exists', EXISTS (SELECT 1 FROM work WHERE code LIKE 'W-BULK-2026-%')::text, true)",
            cancellationToken);
        return transaction;
    }

    private async Task RunScriptsAsync(IEnumerable<string> scripts, CancellationToken cancellationToken)
    {
        foreach (var script in scripts)
        {
            var sql = await ReadEmbeddedScriptAsync(ScriptResourcePrefix + script, cancellationToken);
            // sql-reviewed: executes static embedded seed SQL bundled inside G54.DAL assembly
            await _dbContext.Database.ExecuteSqlRawAsync(sql, cancellationToken);
        }
    }

    private static async Task<string> ReadEmbeddedScriptAsync(string resourceName, CancellationToken cancellationToken)
    {
        await using var stream = typeof(DatabaseSeeder).Assembly.GetManifestResourceStream(resourceName)
            ?? throw new InvalidOperationException($"Embedded seed script '{resourceName}' was not found.");
        using var reader = new StreamReader(stream);
        return await reader.ReadToEndAsync(cancellationToken);
    }

    public async Task SeedDevelopmentAdminAsync(
        string email,
        string passwordHash,
        CancellationToken cancellationToken = default)
    {
        var normalizedEmail = email.Trim().ToLowerInvariant();
        await using var transaction = await _dbContext.Database.BeginTransactionAsync(cancellationToken);

        var employee = await _dbContext.Employees
            .SingleOrDefaultAsync(
                candidate => EF.Functions.ILike(candidate.Email, normalizedEmail),
                cancellationToken);
        if (employee is null)
        {
            var now = DateTimeOffset.UtcNow;
            var department = await _dbContext.Departments
                .SingleOrDefaultAsync(item => item.Code == "HQ" || item.Code == "DEV_ADMIN", cancellationToken);
            if (department is null)
            {
                department = new Department
                {
                    Code = "HQ",
                    Name = "Hội sở",
                    Description = "Hội sở chính",
                    LevelType = DepartmentLevelType.Branch,
                    Status = RecordStatus.Active,
                    LastSyncAt = now,
                    UpdatedAt = now,
                };
                _dbContext.Departments.Add(department);
            }
            else if (department.Code == "DEV_ADMIN")
            {
                department.Code = "HQ";
                department.Name = "Hội sở";
                department.Description = "Hội sở chính";
                department.LevelType = DepartmentLevelType.Branch;
                department.ParentDepartmentId = null;
                department.UpdatedAt = now;
            }

            var jobPosition = await _dbContext.JobPositions
                .SingleOrDefaultAsync(item => item.Code == "DEV_ADMIN", cancellationToken);
            if (jobPosition is null)
            {
                jobPosition = new JobPosition
                {
                    Code = "DEV_ADMIN",
                    Title = "Development Administrator",
                    Description = "Local development bootstrap position.",
                    LastSyncAt = now,
                    UpdatedAt = now,
                    Status = RecordStatus.Active,
                };
                _dbContext.JobPositions.Add(jobPosition);
            }

            var hasEvaluationProfile = await _dbContext.EvaluationProfiles
                .AnyAsync(item => item.Code == "DEV_ADMIN", cancellationToken);
            if (!hasEvaluationProfile)
            {
                _dbContext.EvaluationProfiles.Add(new EvaluationProfile
                {
                    Code = "DEV_ADMIN",
                    Name = "Development Administrator",
                    Description = "Local development bootstrap profile.",
                    Version = 1,
                    EffectiveFrom = DateOnly.FromDateTime(now.UtcDateTime),
                    JobPosition = jobPosition,
                    UpdatedAt = now,
                    Status = EvaluationProfileStatus.Draft,
                });
            }

            employee = new Employee
            {
                EmployeeCode = "DEV-ADMIN",
                FullName = "Development Administrator",
                Email = normalizedEmail,
                Department = department,
                JobPosition = jobPosition,
                LastSyncAt = now,
                UpdatedAt = now,
                Status = EmployeeStatus.Active,
            };
            _dbContext.Employees.Add(employee);
            await _dbContext.SaveChangesAsync(cancellationToken);
        }

        var account = await _dbContext.Accounts
            .Include(candidate => candidate.UserRoles)
            .SingleOrDefaultAsync(candidate => candidate.EmployeeId == employee.Id, cancellationToken);
        if (account is null)
        {
            var usernameInUse = await _dbContext.Accounts
                .AnyAsync(candidate => candidate.Username == normalizedEmail, cancellationToken);
            if (usernameInUse)
            {
                throw new InvalidOperationException(
                    $"Cannot provision development admin: username '{normalizedEmail}' is already in use.");
            }

            var now = DateTimeOffset.UtcNow;
            account = new Account
            {
                Employee = employee,
                Username = normalizedEmail,
                PasswordHash = passwordHash,
                LastSyncAt = now,
                UpdatedAt = now,
            };
            _dbContext.Accounts.Add(account);
        }

        var adminRole = await _dbContext.Roles
            .SingleOrDefaultAsync(candidate => candidate.Code == "SYSTEM_ADMIN", cancellationToken);
        if (adminRole is null)
        {
            adminRole = new Role
            {
                Code = "SYSTEM_ADMIN",
                Name = "Quản trị hệ thống",
                Description = "Quản trị hệ thống",
                UpdatedAt = DateTimeOffset.UtcNow,
                Status = RecordStatus.Active,
            };
            _dbContext.Roles.Add(adminRole);
            await _dbContext.SaveChangesAsync(cancellationToken);
        }

        if (!await _dbContext.UserRoles.AnyAsync(
                item => item.AccountId == account.Id && item.RoleId == adminRole.Id,
                cancellationToken))
        {
            _dbContext.UserRoles.Add(new UserRole
            {
                Account = account,
                Role = adminRole,
                UpdatedAt = DateTimeOffset.UtcNow,
            });
        }

        var fullAccessPermission = await _dbContext.Permissions
            .SingleOrDefaultAsync(item => item.Code == "FULL_ACCESS", cancellationToken);
        if (fullAccessPermission is null)
        {
            fullAccessPermission = new PermissionRecord
            {
                Code = "FULL_ACCESS",
                Name = "Full access",
                Resource = "*",
                Action = "*",
                Description = "Wildcard permission for the local development administrator.",
                UpdatedAt = DateTimeOffset.UtcNow,
            };
            _dbContext.Permissions.Add(fullAccessPermission);
            await _dbContext.SaveChangesAsync(cancellationToken);
        }

        // The system administrator holds every permission explicitly, except the development wildcard and the ones the business
        // rules keep out of its hands (departments, job positions and employees are view-only or import-only).
        var permissions = await _dbContext.Permissions
            .AsNoTracking()
            .Where(item => !SystemAdminExcludedPermissions.Contains(item.Code))
            .Select(item => item.Id)
            .ToListAsync(cancellationToken);
        var assignedPermissionIds = await _dbContext.RolePermissions
            .Where(item => item.RoleId == adminRole.Id)
            .Select(item => item.PermissionId)
            .ToListAsync(cancellationToken);
        foreach (var permissionId in permissions.Except(assignedPermissionIds))
        {
            _dbContext.RolePermissions.Add(new RolePermissionAssignment
            {
                RoleId = adminRole.Id,
                PermissionId = permissionId,
                Scope = "All",
                UpdatedAt = DateTimeOffset.UtcNow,
            });
        }

        await _dbContext.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
    }
}
