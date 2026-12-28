using G54.DAL;
using G54.DbMigrator.PostSeed;
using Npgsql;

namespace G54.UnitTests;

/// <summary>P6Z-05: the January 2027 readings the DbMigrator adds after the SQL seed, on the MAIN date 18/01/2027.</summary>
[Trait("CiPart", "Seed")]
public sealed class DemoMonthSeedPostgresTests(OperationalSeedDatabaseFixture fixture) : IClassFixture<OperationalSeedDatabaseFixture>
{
    [PostgresFact]
    public async Task JanuaryReadingsComeFromStoredRowsStopBeforeMainDateAndARerunAddsNothing()
    {
        await RunDemoMonthAsync();

        // Every reading is before the business date, and a KPI without a January source gets none instead of a made-up one.
        Assert.Equal(["0"], await QueryAsync("SELECT count(*)::text FROM actual_progress WHERE progress_date >= DATE '2027-01-18'"));
        Assert.Equal(
            ["KPI_CARD_ACTIVE", "KPI_CROSS_SELL", "KPI_LEAD_CONV", "KPI_NEW_CUST"],
            await QueryAsync("""
                SELECT DISTINCT k.code FROM actual_progress ap
                JOIN target_assignment t ON t.id = ap.target_assignment_id
                JOIN kpi_definition k ON k.id = t.kpi_definition_id
                WHERE ap.progress_date >= DATE '2027-01-01'
                  AND k.code IN ('KPI_CARD_ACTIVE', 'KPI_CROSS_SELL', 'KPI_LEAD_CONV', 'KPI_NEW_CUST',
                                 'KPI_NPL_RATIO', 'KPI_LOAN_DISB', 'KPI_TRAINING', 'KPI_CHURN')
                ORDER BY 1
                """));
        Assert.Equal(["2027-01-17 rm=28"], await QueryAsync("""
            SELECT business_date || ' rm=' || count(DISTINCT employee_id) FROM kpi_balance_snapshot
            WHERE business_date >= DATE '2027-01-01' GROUP BY business_date ORDER BY 1
            """));
        // The January file is complete up to two days before the business date and every code in it found its Work.
        Assert.Equal(
            ["CN-HN 2027-01-16 unmatched=0"],
            await QueryAsync("""
                SELECT d.code || ' ' || b.data_complete_through || ' unmatched=' ||
                       (SELECT count(*) FROM imported_transaction i WHERE i.import_batch_id = b.id AND NOT EXISTS (
                           SELECT 1 FROM work_transaction t WHERE t.imported_transaction_id = i.id AND t.status = 'MATCHED'))
                FROM import_batch b JOIN department d ON d.id = b.covered_department_id
                WHERE b.file_name = 'giao-dich-cn-hn-2027-01.xlsx'
                """));

        const string fingerprint = """
            SELECT (SELECT count(*) || ':' || sum(value) || ':' || coalesce(sum(denominator), 0) FROM actual_progress) || '/' ||
                   (SELECT count(*) FROM work) || '/' || (SELECT count(*) FROM work_transaction) || '/' ||
                   (SELECT count(*) FROM imported_transaction) || '/' || (SELECT count(*) FROM import_batch) || '/' ||
                   (SELECT count(*) FROM customer) || '/' || (SELECT count(*) FROM customer_kpi_credit) || '/' ||
                   (SELECT count(*) FROM campaign_customer WHERE contact_status = 'CLOSED') || '/' ||
                   (SELECT count(*) FROM kpi_balance_snapshot)
            """;
        var before = await QueryAsync(fingerprint);
        await RunDemoMonthAsync();
        Assert.Equal(before, await QueryAsync(fingerprint));
    }

    private async Task RunDemoMonthAsync()
    {
        await using var postSeed = PostSeedHost.Build(
            fixture.ConnectionString, new SeedDataOptions(), services => services.UseFixtureEfServices());
        await PostSeedHost.RunAsync(postSeed, (db, clock, options) => DemoMonthPlanner.PlansAsync(db, clock, options));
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
