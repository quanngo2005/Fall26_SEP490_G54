using System.Globalization;
using G54.DAL;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;

namespace G54.UnitTests;

/// <summary>
/// Verifies migration <c>20261221015257_KpiCalculationPhase2HistorySnapshotSignedActual</c> end to end against real
/// PostgreSQL: Up/Down on fresh and populated databases, the Down guard (AD-06), and the hand-written triggers /
/// constraints it installs (CP-D04/05/06, AD-01..05). Every test gets its own fresh database (see
/// <see cref="InitializeAsync"/>) because xunit builds a new class instance per test method.
/// Skips when no Postgres is available (see <see cref="TestPostgres"/>); under <c>CI=true</c> a missing Postgres fails instead.
/// </summary>
public sealed class KpiCalcPhase2MigrationPostgresTests : IAsyncLifetime
{
    private const string ThisMigration = "20261221015257_KpiCalculationPhase2HistorySnapshotSignedActual";
    private const string PreviousMigration = "20261216194920_AddBranchIdToBusinessObjective";

    private string _database = null!;
    private string _connectionString = null!;
    private ServiceProvider? _provider;

    public async Task InitializeAsync()
    {
        if (TestPostgres.AdminConnectionString is not { } admin)
        {
            return;
        }

        _database = $"g54_kpip2_{Guid.NewGuid():N}";
        await using (var connection = new NpgsqlConnection(admin))
        {
            await connection.OpenAsync();
            await using var create = new NpgsqlCommand($"CREATE DATABASE \"{_database}\"", connection);
            await create.ExecuteNonQueryAsync();
        }

        _connectionString = new NpgsqlConnectionStringBuilder(admin) { Database = _database, Pooling = false }.ConnectionString;
        var services = new ServiceCollection();
        services.AddFixtureDataAccess(_connectionString);
        _provider = services.BuildServiceProvider();
    }

    public async Task DisposeAsync()
    {
        if (_provider is null)
        {
            return;
        }

        await _provider.DisposeAsync();
        NpgsqlConnection.ClearAllPools();
        await using var connection = new NpgsqlConnection(TestPostgres.AdminConnectionString);
        await connection.OpenAsync();
        await using var drop = new NpgsqlCommand($"DROP DATABASE IF EXISTS \"{_database}\" WITH (FORCE)", connection);
        await drop.ExecuteNonQueryAsync();
    }

    // ---- migration/driver helpers -------------------------------------------------------------------------------

    private async Task MigrateToLatestAsync()
    {
        await using var scope = _provider!.CreateAsyncScope();
        await scope.ServiceProvider.GetRequiredService<AppDbContext>().Database.MigrateAsync();
    }

    private async Task MigrateToAsync(string migration)
    {
        await using var scope = _provider!.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        await db.GetService<IMigrator>().MigrateAsync(migration);
    }

    private async Task<List<string>> GetPendingMigrationsAsync()
    {
        await using var scope = _provider!.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        return (await db.Database.GetPendingMigrationsAsync()).ToList();
    }

    private async Task<List<string>> GetAppliedMigrationsAsync()
    {
        await using var scope = _provider!.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        return (await db.Database.GetAppliedMigrationsAsync()).ToList();
    }

    private async Task ExecuteAsync(string sql)
    {
        await using var connection = new NpgsqlConnection(_connectionString);
        await connection.OpenAsync();
        await using var command = new NpgsqlCommand(sql, connection);
        await command.ExecuteNonQueryAsync();
    }

    private async Task<List<string>> QueryAsync(string sql)
    {
        await using var connection = new NpgsqlConnection(_connectionString);
        await connection.OpenAsync();
        await using var command = new NpgsqlCommand(sql, connection);
        await using var reader = await command.ExecuteReaderAsync();
        var rows = new List<string>();
        while (await reader.ReadAsync())
        {
            rows.Add(reader.IsDBNull(0) ? "" : reader.GetValue(0).ToString() ?? "");
        }

        return rows;
    }

    private static async Task<Exception> AssertThrowsAnyAsync(Func<Task> action)
    {
        try
        {
            await action();
        }
        catch (Exception exception)
        {
            return exception;
        }

        throw new Xunit.Sdk.XunitException("Expected an exception but none was thrown.");
    }

    private static string FullMessage(Exception exception)
    {
        var text = exception.Message;
        var inner = exception.InnerException;
        while (inner is not null)
        {
            text += " | " + inner.Message;
            inner = inner.InnerException;
        }

        return text;
    }

    // ---- fixture helpers (raw SQL, so every test controls exactly which schema state it hits) ----------------------

    private static string D(decimal value) => value.ToString(CultureInfo.InvariantCulture);

    private async Task<Guid> InsertDepartmentAsync(string code)
    {
        var id = Guid.NewGuid();
        await ExecuteAsync($"""
            INSERT INTO department (id, code, name, level_type, status)
            VALUES ('{id}', '{code}', '{code}', 'BRANCH'::department_level_type, 'ACTIVE'::record_status);
            """);
        return id;
    }

    private async Task<Guid> InsertJobPositionAsync(string code)
    {
        var id = Guid.NewGuid();
        await ExecuteAsync($"""
            INSERT INTO job_position (id, code, title, status)
            VALUES ('{id}', '{code}', '{code}', 'ACTIVE'::record_status);
            """);
        return id;
    }

    private async Task<Guid> InsertEmployeeAsync(string code, Guid departmentId, Guid jobPositionId)
    {
        var id = Guid.NewGuid();
        await ExecuteAsync($"""
            INSERT INTO employee (id, employee_code, full_name, email, department_id, job_position_id, status)
            VALUES ('{id}', '{code}', '{code}', '{code.ToLowerInvariant()}@test.local', '{departmentId}', '{jobPositionId}', 'ACTIVE'::employee_status);
            """);
        return id;
    }

    private async Task<Guid> InsertKpiGroupAsync(string code)
    {
        var id = Guid.NewGuid();
        await ExecuteAsync($"""
            INSERT INTO kpi_group (id, code, name, status)
            VALUES ('{id}', '{code}', '{code}', 'ACTIVE'::kpi_status);
            """);
        return id;
    }

    /// <summary>
    /// Inserts a KpiDefinition. <paramref name="allowsNegativeActual"/> is only meaningful on schemas that already
    /// have the column (post-migration); on the pre-migration schema the column does not exist and the parameter is
    /// ignored by omitting it from the INSERT, exactly like production data would look at that point.
    /// </summary>
    private async Task<Guid> InsertKpiDefinitionAsync(Guid kpiGroupId, string code, string aggregation, bool? allowsNegativeActual = null, string unit = "VND")
    {
        var id = Guid.NewGuid();
        var extraColumn = allowsNegativeActual is null ? "" : ", allows_negative_actual";
        var extraValue = allowsNegativeActual is null ? "" : $", {(allowsNegativeActual.Value ? "TRUE" : "FALSE")}";
        await ExecuteAsync($"""
            INSERT INTO kpi_definition (id, kpi_group_id, code, name, unit, aggregation_type, direction, status{extraColumn})
            VALUES ('{id}', '{kpiGroupId}', '{code}', '{code}', '{unit}', '{aggregation}'::kpi_aggregation_type, 'HIGHER_BETTER'::kpi_direction, 'ACTIVE'::kpi_status{extraValue});
            """);
        return id;
    }

    private async Task<Guid> InsertEvaluationPeriodAsync(string code, DateOnly start, DateOnly end)
    {
        var id = Guid.NewGuid();
        await ExecuteAsync($"""
            INSERT INTO evaluation_period (id, code, name, period_type, start_date, end_date, status)
            VALUES ('{id}', '{code}', '{code}', 'YEAR'::period_type, '{start:yyyy-MM-dd}', '{end:yyyy-MM-dd}', 'OPEN'::period_status);
            """);
        return id;
    }

    private async Task<Guid> InsertTargetAssignmentAsync(Guid kpiId, Guid periodId, decimal targetValue, Guid? employeeId = null, DateOnly? effectiveFrom = null)
    {
        var id = Guid.NewGuid();
        var ef = effectiveFrom ?? new DateOnly(2025, 1, 1);
        var employeeSql = employeeId is { } e ? $"'{e}'" : "NULL";
        await ExecuteAsync($"""
            INSERT INTO target_assignment (id, kpi_definition_id, evaluation_period_id, employee_id, target_value, status, effective_from, approved_at)
            VALUES ('{id}', '{kpiId}', '{periodId}', {employeeSql}, {D(targetValue)}, 'ACTIVE'::target_assignment_status, '{ef:yyyy-MM-dd}', now());
            """);
        return id;
    }

    private async Task<Guid> InsertActualProgressAsync(Guid assignmentId, DateOnly date, decimal value, decimal? denominator = null, string status = "VALID")
    {
        var id = Guid.NewGuid();
        var denomSql = denominator is { } d ? D(d) : "NULL";
        await ExecuteAsync($"""
            INSERT INTO actual_progress (id, target_assignment_id, progress_date, value, denominator, status)
            VALUES ('{id}', '{assignmentId}', '{date:yyyy-MM-dd}', {D(value)}, {denomSql}, '{status}'::actual_progress_status);
            """);
        return id;
    }

    /// <summary>
    /// The pre-existing <c>trg_validate_work_result_item</c> trigger (from migration 20261021121052, tightened by
    /// 20261116120000) runs before <c>trg_validate_work_result_item_sign</c> (alphabetically "...item" &lt;
    /// "...item_sign") and rejects any <c>work_result_item</c> whose <c>verified_work_result</c> cannot be traced to
    /// a classified <c>work</c> (non-null <c>work_type_id</c>) whose WorkType is mapped to the target KPI via
    /// <c>work_type_kpi</c>. So a verified_work_result usable by work_result_item tests must be backed by a minimal
    /// work_type/work_type_kpi/work/work_transaction chain.
    /// </summary>
    private async Task<Guid> InsertClassifiedVerifiedWorkResultAsync(Guid employeeId, Guid kpiDefinitionId, string suffix)
    {
        var workTypeId = Guid.NewGuid();
        await ExecuteAsync($"""
            INSERT INTO work_type (id, code, name, status)
            VALUES ('{workTypeId}', 'WT-{suffix}', 'WT-{suffix}', 'ACTIVE'::record_status);
            """);

        await ExecuteAsync($"""
            INSERT INTO work_type_kpi (id, work_type_id, kpi_definition_id, effective_from)
            VALUES ('{Guid.NewGuid()}', '{workTypeId}', '{kpiDefinitionId}', '2020-01-01');
            """);

        var workId = Guid.NewGuid();
        await ExecuteAsync($"""
            INSERT INTO work (id, code, title, assignee_employee_id, created_by, priority, status, work_type_id)
            VALUES ('{workId}', 'W-{suffix}', 'W-{suffix}', '{employeeId}', '{employeeId}', 'MEDIUM'::work_priority, 'DONE'::work_status, '{workTypeId}');
            """);

        var workTransactionId = Guid.NewGuid();
        await ExecuteAsync($"""
            INSERT INTO work_transaction (id, work_id, transaction_code, status, created_at, updated_at)
            VALUES ('{workTransactionId}', '{workId}', 'WT-{suffix}', 'MATCHED', now(), now());
            """);

        var verifiedWorkResultId = Guid.NewGuid();
        await ExecuteAsync($"""
            INSERT INTO verified_work_result (id, status, verified_at, work_transaction_id)
            VALUES ('{verifiedWorkResultId}', 'VALID'::verified_result_status, now(), '{workTransactionId}');
            """);
        return verifiedWorkResultId;
    }

    private async Task<Guid> InsertWorkResultItemAsync(Guid verifiedWorkResultId, Guid actualProgressId, Guid employeeId, decimal value, decimal rawValue)
    {
        var id = Guid.NewGuid();
        await ExecuteAsync($"""
            INSERT INTO work_result_item (id, verified_work_result_id, actual_progress_id, employee_id, value, raw_value)
            VALUES ('{id}', '{verifiedWorkResultId}', '{actualProgressId}', '{employeeId}', {D(value)}, {D(rawValue)});
            """);
        return id;
    }

    private async Task<Guid> InsertKpiBalanceSnapshotAsync(Guid employeeId, Guid kpiDefinitionId, DateOnly businessDate, int revision, decimal balanceValue, string? changeReason = null)
    {
        var id = Guid.NewGuid();
        var reasonSql = changeReason is null ? "NULL" : $"'{changeReason}'";
        await ExecuteAsync($"""
            INSERT INTO kpi_balance_snapshot (id, employee_id, kpi_definition_id, business_date, revision, balance_value, source_reference, change_reason)
            VALUES ('{id}', '{employeeId}', '{kpiDefinitionId}', '{businessDate:yyyy-MM-dd}', {revision}, {D(balanceValue)}, 'SRC-{id:N}', {reasonSql});
            """);
        return id;
    }

    private async Task InsertEmployeeDepartmentHistoryAsync(Guid employeeId, Guid departmentId, DateOnly effectiveFrom, DateOnly? effectiveTo)
    {
        var toSql = effectiveTo is { } t ? $"'{t:yyyy-MM-dd}'" : "NULL";
        await ExecuteAsync($"""
            INSERT INTO employee_department_history (employee_id, department_id, effective_from, effective_to)
            VALUES ('{employeeId}', '{departmentId}', '{effectiveFrom:yyyy-MM-dd}', {toSql});
            """);
    }

    /// <summary>Common org fixture: one department, one job position, one employee, one KPI group.</summary>
    private async Task<(Guid Department, Guid JobPosition, Guid Employee, Guid KpiGroup)> InsertOrgFixtureAsync(string suffix)
    {
        var department = await InsertDepartmentAsync($"D-{suffix}");
        var jobPosition = await InsertJobPositionAsync($"JP-{suffix}");
        var employee = await InsertEmployeeAsync($"E-{suffix}", department, jobPosition);
        var kpiGroup = await InsertKpiGroupAsync($"G-{suffix}");
        return (department, jobPosition, employee, kpiGroup);
    }

    private async Task AssertSchemaAtLatestAsync()
    {
        Assert.Equal(["1"], await QueryAsync("SELECT count(*)::text FROM information_schema.tables WHERE table_name = 'employee_department_history'"));
        Assert.Equal(["1"], await QueryAsync("SELECT count(*)::text FROM information_schema.tables WHERE table_name = 'kpi_balance_snapshot'"));
        Assert.Equal(["1"], await QueryAsync("SELECT count(*)::text FROM information_schema.columns WHERE table_name = 'kpi_definition' AND column_name = 'allows_negative_actual'"));
        Assert.Equal(["1"], await QueryAsync("SELECT count(*)::text FROM information_schema.columns WHERE table_name = 'evaluation_profile' AND column_name = 'approved_at'"));
        Assert.Equal(["1"], await QueryAsync("SELECT count(*)::text FROM pg_constraint WHERE conname = 'ex_employee_department_history_no_overlap'"));
        Assert.Equal(["1"], await QueryAsync("SELECT count(*)::text FROM pg_trigger WHERE tgname = 'trg_validate_work_result_item_sign'"));
        Assert.Equal(["1"], await QueryAsync("SELECT count(*)::text FROM pg_trigger WHERE tgname = 'trg_validate_kpi_balance_snapshot'"));
        Assert.Contains(ThisMigration, await GetAppliedMigrationsAsync());
    }

    // ================================================================================================================
    // M01 - fresh DB, migrate to latest
    // ================================================================================================================

    [PostgresFact]
    public async Task M01_FreshDatabase_MigrateToLatest_CreatesTablesColumnsConstraintAndTriggers()
    {
        await MigrateToLatestAsync();

        await AssertSchemaAtLatestAsync();
    }

    // ================================================================================================================
    // M02 - upgrade with compatible pre-existing data
    // ================================================================================================================

    [PostgresFact]
    public async Task M02_UpgradeWithCompatibleData_KeepsDataAndFlagsCasaAsSigned()
    {
        await MigrateToAsync(PreviousMigration);

        var (department, jobPosition, employee, kpiGroup) = await InsertOrgFixtureAsync("m02");
        var casaKpi = await InsertKpiDefinitionAsync(kpiGroup, "KPI_CASA", "SUM");
        var otherKpi = await InsertKpiDefinitionAsync(kpiGroup, "KPI_OTHER_SUM", "SUM");
        var period = await InsertEvaluationPeriodAsync("P-M02", new DateOnly(2025, 1, 1), new DateOnly(2025, 12, 31));
        var assignment = await InsertTargetAssignmentAsync(casaKpi, period, 1000m, employee);
        await InsertActualProgressAsync(assignment, new DateOnly(2025, 6, 1), 50m);

        await MigrateToLatestAsync();

        Assert.Equal(["1"], await QueryAsync($"SELECT count(*)::text FROM department WHERE id = '{department}'"));
        Assert.Equal(["1"], await QueryAsync($"SELECT count(*)::text FROM job_position WHERE id = '{jobPosition}'"));
        Assert.Equal(["1"], await QueryAsync($"SELECT count(*)::text FROM employee WHERE id = '{employee}'"));
        Assert.Equal(["1"], await QueryAsync($"SELECT count(*)::text FROM target_assignment WHERE id = '{assignment}'"));
        Assert.Equal(["50.0000"], await QueryAsync($"SELECT value::text FROM actual_progress WHERE target_assignment_id = '{assignment}'"));

        Assert.Equal(["true"], await QueryAsync($"SELECT allows_negative_actual::text FROM kpi_definition WHERE id = '{casaKpi}'"));
        Assert.Equal(["false"], await QueryAsync($"SELECT allows_negative_actual::text FROM kpi_definition WHERE id = '{otherKpi}'"));
    }

    // ================================================================================================================
    // M03 - idempotent at latest
    // ================================================================================================================

    [PostgresFact]
    public async Task M03_AfterLatest_NoPendingMigrationsAndReapplyingIsNoOp()
    {
        await MigrateToLatestAsync();
        Assert.Empty(await GetPendingMigrationsAsync());

        await MigrateToLatestAsync();
        Assert.Empty(await GetPendingMigrationsAsync());
    }

    // ================================================================================================================
    // M04/M05 - Down then back up on a fresh, empty database
    // ================================================================================================================

    [PostgresFact]
    public async Task M04_DownOnFreshDatabaseWithNoNewData_RestoresOldSchema()
    {
        await MigrateToLatestAsync();

        await MigrateToAsync(PreviousMigration);

        Assert.Equal(["1"], await QueryAsync("SELECT count(*)::text FROM pg_constraint WHERE conname = 'ck_actual_progress_value'"));
        Assert.Equal(["0"], await QueryAsync("SELECT count(*)::text FROM information_schema.tables WHERE table_name = 'employee_department_history'"));
        Assert.Equal(["0"], await QueryAsync("SELECT count(*)::text FROM information_schema.tables WHERE table_name = 'kpi_balance_snapshot'"));
        Assert.Equal(["0"], await QueryAsync("SELECT count(*)::text FROM information_schema.columns WHERE table_name = 'kpi_definition' AND column_name = 'allows_negative_actual'"));
        Assert.Equal(["0"], await QueryAsync("SELECT count(*)::text FROM information_schema.columns WHERE table_name = 'evaluation_profile' AND column_name = 'approved_at'"));
        Assert.Equal(["1"], await QueryAsync("SELECT count(*)::text FROM pg_extension WHERE extname = 'btree_gist'"));
    }

    [PostgresFact]
    public async Task M05_ReApplyingLatestAfterDown_Succeeds()
    {
        await MigrateToLatestAsync();
        await MigrateToAsync(PreviousMigration);

        await MigrateToLatestAsync();

        Assert.Empty(await GetPendingMigrationsAsync());
        await AssertSchemaAtLatestAsync();
    }

    // ================================================================================================================
    // M06..M09 - Down is refused when data cannot be represented by the old schema; schema and data untouched (M10)
    // ================================================================================================================

    [PostgresFact]
    public async Task M06_DownRefused_WhenSignedActualProgressIsNegative()
    {
        await MigrateToLatestAsync();
        var (_, _, employee, kpiGroup) = await InsertOrgFixtureAsync("m06");
        var casaKpi = await InsertKpiDefinitionAsync(kpiGroup, "KPI_CASA", "SUM", allowsNegativeActual: true);
        var period = await InsertEvaluationPeriodAsync("P-M06", new DateOnly(2026, 1, 1), new DateOnly(2026, 12, 31));
        var assignment = await InsertTargetAssignmentAsync(casaKpi, period, 100m, employee);
        var actualProgress = await InsertActualProgressAsync(assignment, new DateOnly(2026, 3, 1), -30m);

        var exception = await AssertThrowsAnyAsync(() => MigrateToAsync(PreviousMigration));
        Assert.Contains("bị chặn", FullMessage(exception));

        await AssertSchemaAtLatestAsync();
        Assert.Equal(["-30.0000"], await QueryAsync($"SELECT value::text FROM actual_progress WHERE id = '{actualProgress}'"));
    }

    [PostgresFact]
    public async Task M07_DownRefused_WhenAvgActualProgressHasDenominator()
    {
        await MigrateToLatestAsync();
        var (_, _, employee, kpiGroup) = await InsertOrgFixtureAsync("m07");
        var avgKpi = await InsertKpiDefinitionAsync(kpiGroup, "KPI_AVG", "AVG", allowsNegativeActual: false);
        var period = await InsertEvaluationPeriodAsync("P-M07", new DateOnly(2026, 1, 1), new DateOnly(2026, 12, 31));
        var assignment = await InsertTargetAssignmentAsync(avgKpi, period, 100m, employee);
        var actualProgress = await InsertActualProgressAsync(assignment, new DateOnly(2026, 3, 1), 85.5m, denominator: 3m);

        var exception = await AssertThrowsAnyAsync(() => MigrateToAsync(PreviousMigration));
        Assert.Contains("bị chặn", FullMessage(exception));

        await AssertSchemaAtLatestAsync();
        Assert.Equal(["3.0000"], await QueryAsync($"SELECT denominator::text FROM actual_progress WHERE id = '{actualProgress}'"));
    }

    [PostgresFact]
    public async Task M08_DownRefused_WhenKpiBalanceSnapshotExists()
    {
        await MigrateToLatestAsync();
        var (_, _, employee, kpiGroup) = await InsertOrgFixtureAsync("m08");
        var balanceKpi = await InsertKpiDefinitionAsync(kpiGroup, "KPI_BAL", "BALANCE", allowsNegativeActual: false);
        var snapshot = await InsertKpiBalanceSnapshotAsync(employee, balanceKpi, new DateOnly(2026, 3, 1), 1, 100m);

        var exception = await AssertThrowsAnyAsync(() => MigrateToAsync(PreviousMigration));
        Assert.Contains("bị chặn", FullMessage(exception));

        await AssertSchemaAtLatestAsync();
        Assert.Equal(["1"], await QueryAsync($"SELECT count(*)::text FROM kpi_balance_snapshot WHERE id = '{snapshot}'"));
    }

    [PostgresFact]
    public async Task M09_DownRefused_WhenEmployeeDepartmentHistoryExists()
    {
        await MigrateToLatestAsync();
        var (department, _, employee, _) = await InsertOrgFixtureAsync("m09");
        await InsertEmployeeDepartmentHistoryAsync(employee, department, new DateOnly(2026, 1, 1), null);

        var exception = await AssertThrowsAnyAsync(() => MigrateToAsync(PreviousMigration));
        Assert.Contains("bị chặn", FullMessage(exception));

        await AssertSchemaAtLatestAsync();
        Assert.Equal(["1"], await QueryAsync($"SELECT count(*)::text FROM employee_department_history WHERE employee_id = '{employee}'"));
    }

    // ================================================================================================================
    // DB-level constraint checks at latest schema
    // ================================================================================================================

    [PostgresFact]
    public async Task S07_ActualProgressNegativeValue_RejectedForNonSignedSum_AcceptedForSignedCasa()
    {
        await MigrateToLatestAsync();
        var (_, _, employee, kpiGroup) = await InsertOrgFixtureAsync("s07");
        var plainSum = await InsertKpiDefinitionAsync(kpiGroup, "KPI_PLAIN_SUM", "SUM", allowsNegativeActual: false);
        var casaKpi = await InsertKpiDefinitionAsync(kpiGroup, "KPI_CASA", "SUM", allowsNegativeActual: true);
        var period = await InsertEvaluationPeriodAsync("P-S07", new DateOnly(2026, 1, 1), new DateOnly(2026, 12, 31));
        var plainAssignment = await InsertTargetAssignmentAsync(plainSum, period, 100m, employee);
        var casaAssignment = await InsertTargetAssignmentAsync(casaKpi, period, 100m, employee);

        var exception = await AssertThrowsAnyAsync(() => InsertActualProgressAsync(plainAssignment, new DateOnly(2026, 3, 1), -10m));
        Assert.Contains("must be >= 0", FullMessage(exception));

        var casaRow = await InsertActualProgressAsync(casaAssignment, new DateOnly(2026, 3, 1), -10m);
        Assert.Equal(["-10.0000"], await QueryAsync($"SELECT value::text FROM actual_progress WHERE id = '{casaRow}'"));
    }

    [PostgresFact]
    public async Task S05_WorkResultItemNegativeRawValue_RejectedForNonSignedKpi()
    {
        await MigrateToLatestAsync();
        var (_, _, employee, kpiGroup) = await InsertOrgFixtureAsync("s05");
        var plainSum = await InsertKpiDefinitionAsync(kpiGroup, "KPI_PLAIN_SUM", "SUM", allowsNegativeActual: false);
        var period = await InsertEvaluationPeriodAsync("P-S05", new DateOnly(2026, 1, 1), new DateOnly(2026, 12, 31));
        var assignment = await InsertTargetAssignmentAsync(plainSum, period, 100m, employee);
        var actualProgress = await InsertActualProgressAsync(assignment, new DateOnly(2026, 3, 1), 50m);
        var verifiedResult = await InsertClassifiedVerifiedWorkResultAsync(employee, plainSum, "s05");

        var exception = await AssertThrowsAnyAsync(() => InsertWorkResultItemAsync(verifiedResult, actualProgress, employee, -5m, -5m));
        Assert.Contains("must be >= 0", FullMessage(exception));
    }

    [PostgresFact]
    public async Task A04_SumActualProgressWithDenominator_Rejected()
    {
        await MigrateToLatestAsync();
        var (_, _, employee, kpiGroup) = await InsertOrgFixtureAsync("a04");
        var plainSum = await InsertKpiDefinitionAsync(kpiGroup, "KPI_PLAIN_SUM", "SUM", allowsNegativeActual: false);
        var period = await InsertEvaluationPeriodAsync("P-A04", new DateOnly(2026, 1, 1), new DateOnly(2026, 12, 31));
        var assignment = await InsertTargetAssignmentAsync(plainSum, period, 100m, employee);

        var exception = await AssertThrowsAnyAsync(() => InsertActualProgressAsync(assignment, new DateOnly(2026, 3, 1), 10m, denominator: 2m));
        Assert.Contains("may have a denominator", FullMessage(exception));
    }

    [PostgresFact]
    public async Task A01_AvgActualProgressWithDenominatorOne_Accepted()
    {
        await MigrateToLatestAsync();
        var (_, _, employee, kpiGroup) = await InsertOrgFixtureAsync("a01");
        var avgKpi = await InsertKpiDefinitionAsync(kpiGroup, "KPI_AVG", "AVG", allowsNegativeActual: false);
        var period = await InsertEvaluationPeriodAsync("P-A01", new DateOnly(2026, 1, 1), new DateOnly(2026, 12, 31));
        var assignment = await InsertTargetAssignmentAsync(avgKpi, period, 100m, employee);

        var row = await InsertActualProgressAsync(assignment, new DateOnly(2026, 3, 1), 42m, denominator: 1m);

        Assert.Equal(["1.0000"], await QueryAsync($"SELECT denominator::text FROM actual_progress WHERE id = '{row}'"));
    }

    [PostgresFact]
    public async Task RatioActualProgressWithoutDenominator_Rejected()
    {
        await MigrateToLatestAsync();
        var (_, _, employee, kpiGroup) = await InsertOrgFixtureAsync("ratio");
        var ratioKpi = await InsertKpiDefinitionAsync(kpiGroup, "KPI_RATIO", "RATIO", allowsNegativeActual: false);
        var period = await InsertEvaluationPeriodAsync("P-RATIO", new DateOnly(2026, 1, 1), new DateOnly(2026, 12, 31));
        var assignment = await InsertTargetAssignmentAsync(ratioKpi, period, 100m, employee);

        var exception = await AssertThrowsAnyAsync(() => InsertActualProgressAsync(assignment, new DateOnly(2026, 3, 1), 1m));
        Assert.Contains("requires denominator", FullMessage(exception));
    }

    [PostgresFact]
    public async Task H04_EmployeeDepartmentHistory_OverlapRejected_AdjacentAccepted_InvertedRangeRejected()
    {
        await MigrateToLatestAsync();
        var (deptA, _, employee, _) = await InsertOrgFixtureAsync("h04");
        var deptB = await InsertDepartmentAsync("D-h04-b");

        await InsertEmployeeDepartmentHistoryAsync(employee, deptA, new DateOnly(2026, 1, 1), new DateOnly(2026, 7, 1));

        var overlap = await AssertThrowsAnyAsync(() =>
            InsertEmployeeDepartmentHistoryAsync(employee, deptB, new DateOnly(2026, 3, 1), new DateOnly(2026, 9, 1)));
        Assert.IsType<PostgresException>(overlap);

        // Adjacent [from, to) ranges are allowed: the first ends exactly where the second starts.
        await InsertEmployeeDepartmentHistoryAsync(employee, deptB, new DateOnly(2026, 7, 1), null);
        Assert.Equal(["2"], await QueryAsync($"SELECT count(*)::text FROM employee_department_history WHERE employee_id = '{employee}'"));

        var otherEmployee = (await InsertOrgFixtureAsync("h04b")).Employee;
        var inverted = await AssertThrowsAnyAsync(() =>
            InsertEmployeeDepartmentHistoryAsync(otherEmployee, deptA, new DateOnly(2026, 1, 1), new DateOnly(2026, 1, 1)));
        Assert.Contains("ck_employee_department_history_range", FullMessage(inverted));
    }

    [PostgresFact]
    public async Task H07_ConcurrentOverlappingHistoryInserts_ExactlyOneCommits()
    {
        await MigrateToLatestAsync();
        var (deptA, _, employee, _) = await InsertOrgFixtureAsync("h07");
        var deptB = await InsertDepartmentAsync("D-h07-b");

        await using var connection1 = new NpgsqlConnection(_connectionString);
        await connection1.OpenAsync();
        await using var transaction1 = await connection1.BeginTransactionAsync();
        await using (var command1 = new NpgsqlCommand(
            $"INSERT INTO employee_department_history (employee_id, department_id, effective_from, effective_to) VALUES ('{employee}', '{deptA}', '2027-01-01', '2027-06-01')",
            connection1, transaction1))
        {
            await command1.ExecuteNonQueryAsync();
        }

        await using var connection2 = new NpgsqlConnection(_connectionString);
        await connection2.OpenAsync();
        await using var transaction2 = await connection2.BeginTransactionAsync();
        var insert2Task = Task.Run(async () =>
        {
            await using var command2 = new NpgsqlCommand(
                $"INSERT INTO employee_department_history (employee_id, department_id, effective_from, effective_to) VALUES ('{employee}', '{deptB}', '2027-03-01', '2027-09-01')",
                connection2, transaction2);
            await command2.ExecuteNonQueryAsync();
        });

        // Give the second insert time to start and block on the first transaction's uncommitted range.
        await Task.Delay(300);
        Assert.False(insert2Task.IsCompleted);
        await transaction1.CommitAsync();

        Exception? failure = null;
        try
        {
            await insert2Task;
            await transaction2.CommitAsync();
        }
        catch (Exception exception)
        {
            failure = exception;
            try
            {
                await transaction2.RollbackAsync();
            }
            catch
            {
                // best-effort cleanup
            }
        }

        Assert.NotNull(failure);
        Assert.Equal(["1"], await QueryAsync($"SELECT count(*)::text FROM employee_department_history WHERE employee_id = '{employee}'"));
    }

    [PostgresFact]
    public async Task B05_KpiBalanceSnapshot_DuplicateRevisionRejected_MissingChangeReasonRejected_RevisionGapRejected()
    {
        await MigrateToLatestAsync();
        var (_, _, employee, kpiGroup) = await InsertOrgFixtureAsync("b05");
        var balanceKpi = await InsertKpiDefinitionAsync(kpiGroup, "KPI_BAL", "BALANCE", allowsNegativeActual: false);
        var date = new DateOnly(2026, 3, 1);

        await InsertKpiBalanceSnapshotAsync(employee, balanceKpi, date, 1, 100m);

        var duplicate = await AssertThrowsAnyAsync(() => InsertKpiBalanceSnapshotAsync(employee, balanceKpi, date, 1, 200m));
        Assert.Contains("revision must be", FullMessage(duplicate));

        var missingReason = await AssertThrowsAnyAsync(() => InsertKpiBalanceSnapshotAsync(employee, balanceKpi, date, 2, 150m));
        Assert.Contains("ck_kpi_balance_snapshot_change_reason", FullMessage(missingReason));

        var gap = await AssertThrowsAnyAsync(() => InsertKpiBalanceSnapshotAsync(employee, balanceKpi, date, 3, 150m, changeReason: "correction"));
        Assert.Contains("revision must be", FullMessage(gap));

        Assert.Equal(["1"], await QueryAsync($"SELECT count(*)::text FROM kpi_balance_snapshot WHERE employee_id = '{employee}' AND kpi_definition_id = '{balanceKpi}' AND business_date = '{date:yyyy-MM-dd}'"));
    }

    [PostgresFact]
    public async Task KpiBalanceSnapshot_UpdateAndDeleteRejected_NonBalanceKpiRejected()
    {
        await MigrateToLatestAsync();
        var (_, _, employee, kpiGroup) = await InsertOrgFixtureAsync("bupd");
        var balanceKpi = await InsertKpiDefinitionAsync(kpiGroup, "KPI_BAL", "BALANCE", allowsNegativeActual: false);
        var sumKpi = await InsertKpiDefinitionAsync(kpiGroup, "KPI_NOTBAL", "SUM", allowsNegativeActual: false);
        var date = new DateOnly(2026, 3, 1);
        var snapshot = await InsertKpiBalanceSnapshotAsync(employee, balanceKpi, date, 1, 100m);

        var update = await AssertThrowsAnyAsync(() => ExecuteAsync($"UPDATE kpi_balance_snapshot SET balance_value = 999 WHERE id = '{snapshot}'"));
        Assert.Contains("append-only", FullMessage(update));

        var delete = await AssertThrowsAnyAsync(() => ExecuteAsync($"DELETE FROM kpi_balance_snapshot WHERE id = '{snapshot}'"));
        Assert.Contains("append-only", FullMessage(delete));

        var wrongKpi = await AssertThrowsAnyAsync(() => InsertKpiBalanceSnapshotAsync(employee, sumKpi, date, 1, 100m));
        Assert.Contains("requires a BALANCE KPI", FullMessage(wrongKpi));

        Assert.Equal(["100.0000"], await QueryAsync($"SELECT balance_value::text FROM kpi_balance_snapshot WHERE id = '{snapshot}'"));
    }

    [PostgresFact]
    public async Task B10_ConcurrentRevisionTwoInserts_ExactlyOneCommits()
    {
        await MigrateToLatestAsync();
        var (_, _, employee, kpiGroup) = await InsertOrgFixtureAsync("b10");
        var balanceKpi = await InsertKpiDefinitionAsync(kpiGroup, "KPI_BAL", "BALANCE", allowsNegativeActual: false);
        var date = new DateOnly(2026, 3, 1);
        await InsertKpiBalanceSnapshotAsync(employee, balanceKpi, date, 1, 100m);

        await using var connection1 = new NpgsqlConnection(_connectionString);
        await connection1.OpenAsync();
        await using var transaction1 = await connection1.BeginTransactionAsync();
        var id1 = Guid.NewGuid();
        await using (var command1 = new NpgsqlCommand(
            $"INSERT INTO kpi_balance_snapshot (id, employee_id, kpi_definition_id, business_date, revision, balance_value, source_reference, change_reason) " +
            $"VALUES ('{id1}', '{employee}', '{balanceKpi}', '{date:yyyy-MM-dd}', 2, 110, 'SRC-A', 'first')",
            connection1, transaction1))
        {
            await command1.ExecuteNonQueryAsync();
        }

        await using var connection2 = new NpgsqlConnection(_connectionString);
        await connection2.OpenAsync();
        await using var transaction2 = await connection2.BeginTransactionAsync();
        var id2 = Guid.NewGuid();
        var insert2Task = Task.Run(async () =>
        {
            await using var command2 = new NpgsqlCommand(
                $"INSERT INTO kpi_balance_snapshot (id, employee_id, kpi_definition_id, business_date, revision, balance_value, source_reference, change_reason) " +
                $"VALUES ('{id2}', '{employee}', '{balanceKpi}', '{date:yyyy-MM-dd}', 2, 120, 'SRC-B', 'second')",
                connection2, transaction2);
            await command2.ExecuteNonQueryAsync();
        });

        await Task.Delay(300);
        await transaction1.CommitAsync();

        Exception? failure = null;
        try
        {
            await insert2Task;
            await transaction2.CommitAsync();
        }
        catch (Exception exception)
        {
            failure = exception;
            try
            {
                await transaction2.RollbackAsync();
            }
            catch
            {
                // best-effort cleanup
            }
        }

        Assert.NotNull(failure);
        Assert.Equal(["2"], await QueryAsync($"SELECT count(*)::text FROM kpi_balance_snapshot WHERE employee_id = '{employee}' AND kpi_definition_id = '{balanceKpi}' AND business_date = '{date:yyyy-MM-dd}'"));
        Assert.Equal(["1"], await QueryAsync($"SELECT count(*)::text FROM kpi_balance_snapshot WHERE id = '{id1}'"));
        Assert.Equal(["0"], await QueryAsync($"SELECT count(*)::text FROM kpi_balance_snapshot WHERE id = '{id2}'"));
    }

    [PostgresFact]
    public async Task S09_InvalidatingVerifiedWorkResult_SubtractsItsAmountFromSignedKpiDayValue_SecondInvalidationIsNoOp()
    {
        await MigrateToLatestAsync();
        var (_, _, employee, kpiGroup) = await InsertOrgFixtureAsync("s09");
        var casaKpi = await InsertKpiDefinitionAsync(kpiGroup, "KPI_CASA", "SUM", allowsNegativeActual: true);
        var period = await InsertEvaluationPeriodAsync("P-S09", new DateOnly(2026, 1, 1), new DateOnly(2026, 12, 31));
        var assignment = await InsertTargetAssignmentAsync(casaKpi, period, 100m, employee);
        // Day value already aggregated as -30 (withdrawal) + 50 (deposit) = 20.
        var actualProgress = await InsertActualProgressAsync(assignment, new DateOnly(2026, 3, 1), 20m);

        var withdrawalResult = await InsertClassifiedVerifiedWorkResultAsync(employee, casaKpi, "s09-w");
        await InsertWorkResultItemAsync(withdrawalResult, actualProgress, employee, -30m, -30m);
        var depositResult = await InsertClassifiedVerifiedWorkResultAsync(employee, casaKpi, "s09-d");
        await InsertWorkResultItemAsync(depositResult, actualProgress, employee, 50m, 50m);

        await ExecuteAsync($"UPDATE verified_work_result SET status = 'INVALID'::verified_result_status, invalidated_at = now() WHERE id = '{depositResult}'");

        Assert.Equal(["-30.0000"], await QueryAsync($"SELECT value::text FROM actual_progress WHERE id = '{actualProgress}'"));

        // Setting INVALID again is a no-op: OLD.status IS DISTINCT FROM NEW.status is false, so the trigger body does not run.
        await ExecuteAsync($"UPDATE verified_work_result SET status = 'INVALID'::verified_result_status, invalidated_at = now() WHERE id = '{depositResult}'");

        Assert.Equal(["-30.0000"], await QueryAsync($"SELECT value::text FROM actual_progress WHERE id = '{actualProgress}'"));
    }
}
