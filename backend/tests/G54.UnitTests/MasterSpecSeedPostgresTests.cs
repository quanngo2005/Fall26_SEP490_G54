using G54.BLL.Common.Models;
using G54.BLL.Services;
using G54.DAL;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Npgsql;

namespace G54.UnitTests;

/// <summary>
/// Source-data checks for the Master Spec seed (14_master_spec_organization_periods.sql): the CN-HN roster of Spec 02/04
/// and the 2027 period tree, on the real migrations and the full development seed. These check seeded rows only, not
/// what the KPI engine computes from them.
/// </summary>
public sealed class MasterSpecSeedPostgresTests(OperationalSeedDatabaseFixture fixture) : IClassFixture<OperationalSeedDatabaseFixture>
{
    // Spec 04: the 28 RM of CN-HN, selected by list.
    private const string SpecRmList = """
        'NV002', 'NV003', 'NV004', 'NV005', 'NV006', 'NV007', 'NV008', 'NV009', 'NV010', 'NV012', 'NV016', 'NV017', 'NV019',
        'NV020', 'NV021', 'NV024', 'NV025', 'NV026', 'NV027', 'NV028', 'NV029', 'NV030', 'NV032', 'NV033', 'NV034', 'NV035',
        'NV046-SO', 'NV047-SO'
        """;

    private const string CnHnSalesByUnitSql = $"""
        SELECT d.code || '=' || string_agg(e.employee_code, ',' ORDER BY e.employee_code)
        FROM employee e
        JOIN job_position jp ON jp.id = e.job_position_id AND jp.code = 'SALES'
        JOIN department d ON d.id = e.department_id
        WHERE e.status = 'ACTIVE' AND d.code LIKE 'CN-HN-%' AND e.employee_code IN ({SpecRmList})
        GROUP BY d.code
        ORDER BY d.code
        """;

    [PostgresFact]
    public async Task CnHnHasTheTwentyEightRmOfSpec04InTheirTeams()
    {
        Assert.Equal(
            [
                "CN-HN-PGD-CB-T1=NV017,NV019,NV024,NV025",
                "CN-HN-PGD-CB-T2=NV026,NV027,NV028,NV029",
                "CN-HN-PGD-CL=NV003,NV020,NV021,NV030",
                "CN-HN-PGD-HD=NV032,NV033,NV034,NV035",
                "CN-HN-TS-T1=NV002,NV004,NV005,NV006,NV012,NV046-SO,NV047-SO",
                "CN-HN-TS-T2=NV007,NV008,NV009,NV010,NV016",
            ],
            await QueryAsync(CnHnSalesByUnitSql));
    }

    [PostgresFact]
    public async Task TheActiveSalesOfTheCnHnSubtreeAreExactlyTheSpecList()
    {
        // The roster the services read: every ACTIVE employee in the CN-HN department subtree, by position. It must be
        // the 28 RM of the Spec list, 12/8/4/4, with no acceptance demo employee among them.
        const string Subtree = """
            WITH RECURSIVE tree AS (
                SELECT id, code, code AS unit FROM department WHERE code = 'CN-HN'
                UNION ALL
                SELECT d.id, d.code, CASE WHEN t.code = 'CN-HN' THEN d.code ELSE t.unit END
                FROM department d JOIN tree t ON d.parent_department_id = t.id
            )
            """;
        var byUnit = await QueryAsync($"""
            {Subtree}
            SELECT t.unit || '=' || count(*)
            FROM employee e JOIN job_position jp ON jp.id = e.job_position_id AND jp.code = 'SALES'
            JOIN tree t ON t.id = e.department_id
            WHERE e.status = 'ACTIVE'
            GROUP BY t.unit ORDER BY t.unit
            """);
        var outsideList = await QueryAsync($"""
            {Subtree}
            SELECT e.employee_code
            FROM employee e JOIN job_position jp ON jp.id = e.job_position_id AND jp.code = 'SALES'
            JOIN tree t ON t.id = e.department_id
            WHERE e.status = 'ACTIVE' AND e.employee_code NOT IN ({SpecRmList})
            """);

        Assert.Equal(["CN-HN-PGD-CB=8", "CN-HN-PGD-CL=4", "CN-HN-PGD-HD=4", "CN-HN-TS=12"], byUnit);
        Assert.Empty(outsideList);
    }

    [PostgresFact]
    public async Task NoBusinessDataBeforeAnRmJoined()
    {
        var early = await QueryAsync("""
            SELECT e.employee_code || ' target ' || p.code
            FROM target_assignment t JOIN employee e ON e.id = t.employee_id
            JOIN evaluation_period p ON p.id = t.evaluation_period_id
            WHERE p.end_date < e.hire_date
            UNION ALL
            SELECT e.employee_code || ' actual ' || a.progress_date
            FROM actual_progress a JOIN target_assignment t ON t.id = a.target_assignment_id
            JOIN employee e ON e.id = t.employee_id
            WHERE a.progress_date < e.hire_date
            UNION ALL
            SELECT e.employee_code || ' work ' || w.code
            FROM work w JOIN employee e ON e.id = w.assignee_employee_id
            WHERE least(w.planned_start_date, w.planned_end_date) < e.hire_date
            UNION ALL
            SELECT e.employee_code || ' transaction ' || x.transaction_code
            FROM work_transaction x JOIN work w ON w.id = x.work_id JOIN employee e ON e.id = w.assignee_employee_id
            WHERE x.created_at < e.hire_date
            UNION ALL
            SELECT e.employee_code || ' ledger ' || i.id
            FROM work_result_item i JOIN employee e ON e.id = i.employee_id
            JOIN actual_progress a ON a.id = i.actual_progress_id
            WHERE a.progress_date < e.hire_date
            UNION ALL
            SELECT e.employee_code || ' rating ' || r.transaction_code
            FROM service_rating r JOIN employee e ON e.id = r.employee_id
            WHERE r.rating_date < e.hire_date
            UNION ALL
            SELECT e.employee_code || ' evaluation ' || p.code
            FROM performance_evaluation v JOIN employee e ON e.id = v.employee_id
            JOIN evaluation_period p ON p.id = v.evaluation_period_id
            WHERE p.end_date < e.hire_date
            """);

        Assert.Empty(early);
    }

    [PostgresFact]
    public async Task EveryCnHnRmTargetHangsOffThePlan()
    {
        // An individual RM target is the last level of a published plan: it has a parent assignment, so it is inside
        // a department/period total and never an extra amount added beside it.
        var detached = await QueryAsync($"""
            SELECT e.employee_code || ' ' || k.code || ' ' || p.code
            FROM target_assignment t
            JOIN employee e ON e.id = t.employee_id
            JOIN kpi_definition k ON k.id = t.kpi_definition_id
            JOIN evaluation_period p ON p.id = t.evaluation_period_id
            WHERE e.employee_code IN ({SpecRmList}) AND t.parent_assignment_id IS NULL
            ORDER BY 1
            """);

        Assert.Empty(detached);
    }

    [PostgresFact]
    public async Task TheDemoSeedKeepsNoAcceptanceFixture()
    {
        var fixtureRows = await QueryAsync("""
            SELECT 'work ' || code FROM work WHERE code LIKE 'W-ACCEPT-%'
            UNION ALL SELECT 'batch ' || file_name FROM import_batch
                WHERE id IN (md5('accept-rating-batch')::uuid, md5('chau-rating-batch')::uuid)
            UNION ALL SELECT 'evaluation ' || id FROM performance_evaluation
                WHERE id = md5('accept-evaluation:' || employee_id || ':' || evaluation_period_id)::uuid
            UNION ALL SELECT 'target ' || t.id FROM target_assignment t
                JOIN unnest(ARRAY['so1-dep', 'so1-card', 'so1-csat', 'so2-dep', 'so1-dep-history']) k(key)
                  ON t.id = md5('accept-target:' || k.key || ':' || t.evaluation_period_id)::uuid
            UNION ALL SELECT 'active ' || employee_code FROM employee
                WHERE employee_code = 'DEMO-F1-NO-ACCOUNT' AND status = 'ACTIVE'
            """);

        Assert.Empty(fixtureRows);
    }

    [PostgresFact]
    public async Task TheTwoSalesAccountsExistOnceWithTheirJoinDates()
    {
        var rows = await QueryAsync("""
            SELECT employee_code || '=' || email || '=' || coalesce(hire_date::text, '-')
            FROM employee WHERE employee_code LIKE 'NV046%' OR employee_code LIKE 'NV047%' OR email IN ('so1@bpms.com', 'so2@bpms.com')
            ORDER BY employee_code
            """);

        Assert.Equal(["NV046-SO=so1@bpms.com=2026-09-01", "NV047-SO=so2@bpms.com=2026-11-01"], rows);
    }

    [PostgresFact]
    public async Task CnHlKeepsItsManagersAndSixSalesAndNoBranchMixesWithCnHn()
    {
        var hl = await QueryAsync("""
            SELECT e.employee_code || '=' || jp.code || '@' || d.code
            FROM employee e
            JOIN job_position jp ON jp.id = e.job_position_id
            JOIN department d ON d.id = e.department_id
            WHERE d.code LIKE 'CN-HL%'
            ORDER BY e.employee_code
            """);
        var crossBranchManagers = await QueryAsync("""
            SELECT e.employee_code
            FROM employee e
            JOIN department d ON d.id = e.department_id
            JOIN employee m ON m.id = e.manager_id
            JOIN department md ON md.id = m.department_id
            WHERE left(d.code, 5) <> left(md.code, 5)
            """);

        Assert.Equal(
            [
                "NV036=BRANCH_MANAGER@CN-HL", "NV037=SALES_MANAGER@CN-HL-TS", "NV038=PGD_DIRECTOR@CN-HL-PGD-ST",
                "NV039=QA@CN-HL", "NV040=SALES@CN-HL-TS", "NV041=SALES@CN-HL-TS", "NV042=SALES@CN-HL-TS",
                "NV043=SALES@CN-HL-PGD-ST", "NV044=SALES@CN-HL-PGD-ST", "NV045=SALES@CN-HL-PGD-ST",
            ],
            hl);
        Assert.Empty(crossBranchManagers);
    }

    [PostgresFact]
    public async Task Year2027HasOneYearFourQuartersTwelveMonthsAndEveryDay()
    {
        var counts = await QueryAsync("""
            SELECT period_type::text || '=' || count(*) || '=' || min(start_date) || '..' || max(end_date)
            FROM evaluation_period
            WHERE start_date >= '2027-01-01' AND end_date <= '2027-12-31'
            GROUP BY period_type ORDER BY period_type
            """);

        Assert.Equal(
            ["YEAR=1=2027-01-01..2027-12-31", "QUARTER=4=2027-01-01..2027-12-31", "MONTH=12=2027-01-01..2027-12-31", "DAY=365=2027-01-01..2027-12-31"],
            counts);
    }

    [PostgresFact]
    public async Task Year2027ChildrenSitUnderTheRightParentAndTileItWithoutGaps()
    {
        // Each 2027 child must be one level under its parent, inside its dates, and the children of a parent must cover it
        // day by day with no gap or overlap.
        var badParents = await QueryAsync("""
            SELECT c.code
            FROM evaluation_period c
            JOIN evaluation_period p ON p.id = c.parent_period_id
            WHERE c.start_date >= '2027-01-01' AND c.end_date <= '2027-12-31'
              AND (c.start_date < p.start_date OR c.end_date > p.end_date
                   OR (c.period_type, p.period_type) NOT IN (('QUARTER', 'YEAR'), ('MONTH', 'QUARTER'), ('DAY', 'MONTH')))
            """);
        var untiled = await QueryAsync("""
            SELECT p.code
            FROM evaluation_period p
            JOIN evaluation_period c ON c.parent_period_id = p.id
            WHERE p.start_date >= '2027-01-01' AND p.end_date <= '2027-12-31'
            GROUP BY p.id, p.code, p.start_date, p.end_date
            HAVING min(c.start_date) <> p.start_date OR max(c.end_date) <> p.end_date
                OR sum(c.end_date - c.start_date + 1) <> p.end_date - p.start_date + 1
            """);
        var orphans = await QueryAsync("""
            SELECT code FROM evaluation_period
            WHERE start_date >= '2027-01-01' AND period_type <> 'YEAR' AND parent_period_id IS NULL
            """);
        var duplicateCodes = await QueryAsync("SELECT code FROM evaluation_period GROUP BY code HAVING count(*) > 1");

        Assert.Empty(badParents);
        Assert.Empty(untiled);
        Assert.Empty(orphans);
        Assert.Empty(duplicateCodes);
    }

    [PostgresFact]
    public async Task TheD20CreditKpisAreSeededOnceWithTheirDefinition()
    {
        Assert.Equal(
            [
                "KPI_DIRECT_LOAN_DISB=SALES/SUM/HIGHER_BETTER/VND/AMOUNT",
                "KPI_LOAN_DISB=SALES/SUM/HIGHER_BETTER/VND/AMOUNT",
                "KPI_LOAN_OUTSTANDING=SALES/BALANCE/HIGHER_BETTER/VND/AMOUNT",
            ],
            await QueryAsync("""
                SELECT k.code || '=' || g.code || '/' || k.aggregation_type || '/' || k.direction || '/' || k.unit || '/' || k.conversion_basis
                FROM kpi_definition k JOIN kpi_group g ON g.id = k.kpi_group_id
                WHERE k.code LIKE '%LOAN%' ORDER BY k.code
                """));
        // 27 target KPIs of Spec 01 (21 business, 3 quality, 3 compliance) plus the legacy referral KPI kept for history.
        Assert.Equal(["COMPLIANCE=3", "SALES=22", "SERVICE_QUALITY=3"], await QueryAsync("""
            SELECT g.code || '=' || count(*) FROM kpi_definition k JOIN kpi_group g ON g.id = k.kpi_group_id
            WHERE k.id::text LIKE '5eed0000-0000-0000-0005-0000000001%' GROUP BY g.code ORDER BY g.code
            """));
    }

    [PostgresFact]
    public async Task ProfileBIsANewDraftVersionWithTheWeightsOfMasterSpecB()
    {
        Assert.Equal(
            ["EP-SALES v1 2026-01-01 ACTIVE", "EP-SALES v2 2027-01-01 DRAFT"],
            await QueryAsync("""
                SELECT code || ' v' || version || ' ' || effective_from || ' ' || status
                FROM evaluation_profile WHERE code = 'EP-SALES' ORDER BY version
                """));
        Assert.Equal(
            [
                "Kinh doanh=70: KPI_CASA 7, KPI_TERM_DEP 7, KPI_AUTO_SAVING 6, KPI_ACC_OPEN 6, KPI_CARD_CREDIT 6, KPI_CARD_DEBIT 5, "
                + "KPI_CARD_ACTIVE 6, KPI_EBANK_ACTIVE 5, KPI_QR 5, KPI_INSURANCE 6, KPI_INSURANCE_CNT 6, KPI_FX_FEE 5, "
                + "KPI_NEW_CUST 6, KPI_CROSS_SELL 6, KPI_LEAD_CONV 6, KPI_DIRECT_LOAN_DISB 6, KPI_LOAN_OUTSTANDING 6",
                "Chất lượng dịch vụ=20: KPI_CSAT 34, KPI_1STAR_RATE 33, KPI_COMPLAINT 33",
                "Tuân thủ=10: KPI_RISK_SEVERE 34, KPI_TRAINING 33, KPI_DOC_COMPLIANCE 33",
            ],
            await QueryAsync("""
                SELECT g.name || '=' || g.weight_percent::int || ': '
                       || string_agg(k.code || ' ' || c.weight_percent::int, ', ' ORDER BY c.display_order)
                FROM evaluation_profile p
                JOIN evaluation_profile_item g ON g.evaluation_profile_id = p.id AND g.parent_item_id IS NULL
                JOIN evaluation_profile_item c ON c.parent_item_id = g.id
                JOIN kpi_definition k ON k.id = c.kpi_definition_id
                WHERE p.code = 'EP-SALES' AND p.version = 2
                GROUP BY g.name, g.weight_percent, g.display_order ORDER BY g.display_order
                """));
    }

    [PostgresFact]
    public async Task ReseedingAddsNoDuplicateRows()
    {
        const string Fingerprint = """
            SELECT (SELECT count(*) FROM employee) || '/' || (SELECT count(*) FROM evaluation_period) || '/' ||
                   (SELECT count(*) FROM employee WHERE hire_date IS NOT NULL) || '/' ||
                   (SELECT count(*) FROM target_assignment) || '/' || (SELECT count(*) FROM actual_progress) || '/' ||
                   (SELECT count(*) FROM work) || '/' || (SELECT count(*) FROM work_transaction) || '/' ||
                   (SELECT count(*) FROM service_rating) || '/' || (SELECT count(*) FROM performance_evaluation) || '/' ||
                   (SELECT count(*) FROM kpi_definition) || '/' || (SELECT count(*) FROM kpi_definition_job_position) || '/' ||
                   (SELECT count(*) FROM evaluation_profile) || '/' || (SELECT count(*) FROM evaluation_profile_item) || '/' ||
                   (SELECT count(*) FROM business_campaign) || '/' || (SELECT count(*) FROM campaign_customer) || '/' ||
                   (SELECT count(*) FROM work_activity) || '/' || (SELECT count(*) FROM work WHERE customer_cif IS NOT NULL)
            """;
        var before = await QueryAsync(Fingerprint);

        await using (var scope = fixture.Provider!.CreateAsyncScope())
        {
            await scope.ServiceProvider.GetRequiredService<DatabaseSeeder>().SeedAsync("demo-password-hash");
        }

        Assert.Equal(before, await QueryAsync(Fingerprint));
        Assert.Equal(6, (await QueryAsync(CnHnSalesByUnitSql)).Count);
    }

    [PostgresFact]
    public async Task Plan2027HitsTheMasterSpecCheckpointsAtBranchLevel()
    {
        // File 16: §14.C outstanding path, Spec 03 first month and the Spec 01 year totals, in tỷ (VND KPIs) or people.
        var rows = await QueryAsync("""
            SELECT k.code || '@' || p.code || '=' || (t.target_value / CASE WHEN k.unit = 'VND' THEN 1e9 ELSE 1 END)::numeric(12, 2)
            FROM target_assignment t
            JOIN kpi_definition k ON k.id = t.kpi_definition_id
            JOIN evaluation_period p ON p.id = t.evaluation_period_id
            JOIN department d ON d.id = t.department_id AND d.code = 'CN-HN'
            WHERE t.status = 'ACTIVE' AND p.code IN ('2027', '2027-01', '2027-Q1', '2027-Q2', '2027-Q3')
              AND k.code IN ('KPI_DIRECT_LOAN_DISB', 'KPI_LOAN_OUTSTANDING', 'KPI_TERM_DEP', 'KPI_NEW_CUST')
            ORDER BY 1
            """);

        Assert.Equal(
            [
                "KPI_DIRECT_LOAN_DISB@2027-01=35.28", "KPI_DIRECT_LOAN_DISB@2027-Q1=100.80",
                "KPI_DIRECT_LOAN_DISB@2027-Q2=126.00", "KPI_DIRECT_LOAN_DISB@2027-Q3=126.00",
                "KPI_DIRECT_LOAN_DISB@2027=504.00",
                "KPI_LOAN_OUTSTANDING@2027-01=846.00", "KPI_LOAN_OUTSTANDING@2027-Q1=858.90",
                "KPI_LOAN_OUTSTANDING@2027-Q2=890.40", "KPI_LOAN_OUTSTANDING@2027-Q3=921.90",
                "KPI_LOAN_OUTSTANDING@2027=966.00",
                "KPI_NEW_CUST@2027-01=235.00", "KPI_NEW_CUST@2027-Q1=706.00", "KPI_NEW_CUST@2027-Q2=874.00",
                "KPI_NEW_CUST@2027-Q3=873.00", "KPI_NEW_CUST@2027=3360.00",
                "KPI_TERM_DEP@2027-01=30.24", "KPI_TERM_DEP@2027-Q1=80.64", "KPI_TERM_DEP@2027-Q2=84.00",
                "KPI_TERM_DEP@2027-Q3=80.64", "KPI_TERM_DEP@2027=336.00",
            ],
            rows.Order(StringComparer.Ordinal).ToList());
    }

    [PostgresFact]
    public async Task Plan2027GivesEachSpec04RmItsYearAndNoReferralKpi()
    {
        var rows = await QueryAsync($"""
            SELECT count(DISTINCT e.employee_code) || '/' || count(*) || '/' ||
                   sum(t.target_value) FILTER (WHERE k.code = 'KPI_DIRECT_LOAN_DISB') / 1e9 || '/' ||
                   sum(t.target_value) FILTER (WHERE k.code = 'KPI_LOAN_OUTSTANDING') / 1e9 || '/' ||
                   max(t.target_value) FILTER (WHERE k.code = 'KPI_NEW_CUST' AND e.employee_code = 'NV024')
            FROM target_assignment t
            JOIN employee e ON e.id = t.employee_id AND e.employee_code IN ({SpecRmList})
            JOIN kpi_definition k ON k.id = t.kpi_definition_id
            JOIN evaluation_period p ON p.id = t.evaluation_period_id AND p.code = '2027'
            WHERE t.status = 'ACTIVE'
            """);
        var referral = await QueryAsync("""
            SELECT p.code FROM target_assignment t
            JOIN kpi_definition k ON k.id = t.kpi_definition_id AND k.code = 'KPI_LOAN_DISB'
            JOIN evaluation_period p ON p.id = t.evaluation_period_id AND p.code LIKE '2027%'
            """);

        // 28 Spec 04 RMs x 17 Profile B sales KPIs (Spec 02 department totals split per RM by File 16).
        Assert.Equal(["28/476/504.0000000000000000/966.0000000000000000/150.0000"], rows);
        Assert.Empty(referral);
    }

    [PostgresFact]
    public async Task CampaignDataStopsBeforeTheBusinessDateAndKeepsOneNamePerCif()
    {
        // Default BusinessDate 18/01/2027 (Asia/Ho_Chi_Minh): nothing recorded at or after 17/01/2027 17:00 UTC.
        var future = await QueryAsync("""
            SELECT 'activity ' || id FROM work_activity WHERE created_at >= TIMESTAMPTZ '2027-01-18 00:00+07'
            UNION ALL SELECT 'lead ' || id FROM campaign_customer
            WHERE assigned_at >= TIMESTAMPTZ '2027-01-18 00:00+07' OR met_at >= TIMESTAMPTZ '2027-01-18 00:00+07'
            UNION ALL SELECT 'actual ' || id FROM actual_progress WHERE progress_date >= DATE '2027-01-18'
            """);
        var mismatched = await QueryAsync("""
            SELECT customer_cif FROM work WHERE customer_cif IS NOT NULL GROUP BY customer_cif HAVING count(DISTINCT customer_name) > 1
            UNION ALL
            SELECT c.customer_cif FROM campaign_customer c JOIN work w ON w.id = c.work_id JOIN business_campaign b ON b.id = c.business_campaign_id
            WHERE w.customer_cif <> c.customer_cif
               OR (b.status = 'RUNNING' AND (c.contact_status = 'NOT_CONTACTED') <> (w.status = 'NEW'))
               OR (b.status = 'COMPLETED' AND w.status <> 'CANCELLED')
            """);
        var multiProductCustomers = await QueryAsync(
            "SELECT count(*)::text FROM (SELECT customer_cif FROM work WHERE customer_cif IS NOT NULL GROUP BY 1 HAVING count(*) > 1) x");

        Assert.Empty(future);
        Assert.Empty(mismatched);
        Assert.True(int.Parse(multiProductCustomers[0], System.Globalization.CultureInfo.InvariantCulture) > 0);
    }

    [PostgresFact]
    public async Task OperationalReseedAfterAMigrationRollbackRestoresTheMasterSpecRows()
    {
        // Rolling back past CampaignLeadWorks drops business_campaign.created_by and past AddEmployeeTargetAckAndChangeLog
        // turns BALANCE into SUM; the operational reseed (files 14-17) must still run and repair its own rows.
        var rollbackFixture = new OperationalSeedDatabaseFixture();
        try
        {
            await rollbackFixture.InitializeAsync();
            await using var scope = rollbackFixture.Provider!.CreateAsyncScope();
            var migrator = scope.ServiceProvider.GetRequiredService<AppDbContext>().GetService<IMigrator>();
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
            await migrator.MigrateAsync();
            await using (var restore = new NpgsqlCommand("""
                UPDATE employee e SET job_position_id = p.id
                FROM roster_positions roster JOIN job_position p ON p.code = roster.code
                WHERE e.id = roster.id AND e.job_position_id <> p.id;
                """, connection))
            {
                await restore.ExecuteNonQueryAsync();
            }

            await scope.ServiceProvider.GetRequiredService<DatabaseSeeder>().SeedAsync("demo-password-hash");
            await rollbackFixture.RestorePhase2RollbackBlockersAsync();

            await using var check = new NpgsqlCommand("""
                SELECT (SELECT count(*) FROM business_campaign WHERE code LIKE 'CMP-HN-%' AND created_by IS NULL) || '/' ||
                       (SELECT aggregation_type::text FROM kpi_definition WHERE code = 'KPI_LOAN_OUTSTANDING') || '/' ||
                       (SELECT count(*) FROM business_campaign WHERE code LIKE 'CMP-HN-%')
                """, connection);
            // 2025-Q1 .. 2027-Q1 = 9 quarters x 4 departments
            Assert.Equal("0/BALANCE/36", (string?)await check.ExecuteScalarAsync());
        }
        finally
        {
            await rollbackFixture.DisposeAsync();
        }
    }

    [PostgresFact]
    public async Task AReseedKeepsAProfileBApprovedThroughTheWorkflow()
    {
        // P2R-01 scenario B / P2R-05 case C: Profile B is submitted and approved through the service on 18/01/2027,
        // then the operational seed runs again. The approval, the weights and the closed A2026 range must survive.
        var approvalFixture = new OperationalSeedDatabaseFixture();
        try
        {
            await approvalFixture.InitializeAsync();
            const string profiles = """
                SELECT string_agg(concat_ws('|', code, version, status, effective_from, effective_to,
                       to_char(approved_at AT TIME ZONE 'Asia/Ho_Chi_Minh', 'YYYY-MM-DD HH24:MI')), ';' ORDER BY code, version)
                FROM evaluation_profile WHERE code IN ('EP-SALES', 'EP-SALES-YEARKPI')
                """;
            const string weights = """
                SELECT string_agg(i.id || '=' || i.weight_percent, ',' ORDER BY i.id)
                FROM evaluation_profile_item i JOIN evaluation_profile p ON p.id = i.evaluation_profile_id
                WHERE p.code = 'EP-SALES'
                """;
            await using var connection = new NpgsqlConnection(approvalFixture.ConnectionString);
            await connection.OpenAsync();
            var weightsBefore = await ScalarAsync(connection, weights);
            var profileB = Guid.Parse("5eed0000-0000-0000-0002-000000000006");

            await using (var scope = approvalFixture.Provider!.CreateAsyncScope())
            {
                var service = new EvaluationProfileService(
                    scope.ServiceProvider.GetRequiredService<AppDbContext>(),
                    NullLogger<EvaluationProfileService>.Instance,
                    timeProvider: new FixedClock(new DateTimeOffset(2027, 1, 18, 9, 0, 0, TimeSpan.FromHours(7))));
                var submitted = await service.SubmitBatchAsync(new SubmitBatchRequestDto { Ids = [profileB] });
                Assert.Equal(1, submitted.SucceededCount);
                await service.ApproveProfileAsync(profileB);
            }

            var approved = await ScalarAsync(connection, profiles);
            await using (var scope = approvalFixture.Provider!.CreateAsyncScope())
            {
                await scope.ServiceProvider.GetRequiredService<DatabaseSeeder>().SeedAsync("demo-password-hash");
            }

            Assert.Equal(
                "EP-SALES|1|INACTIVE|2026-01-01|2026-12-31|2025-12-20 09:00;"
                + "EP-SALES|2|ACTIVE|2027-01-01|2027-12-31|2027-01-18 09:00;"
                + "EP-SALES-YEARKPI|1|INACTIVE|2025-01-01|2025-12-31|2024-12-20 09:00",
                approved);
            Assert.Equal(approved, await ScalarAsync(connection, profiles));
            Assert.Equal(weightsBefore, await ScalarAsync(connection, weights));
        }
        finally
        {
            await approvalFixture.DisposeAsync();
        }
    }

    [PostgresFact]
    public async Task BalanceRevisionsAndSignedCasaFollowThePhase2Contract()
    {
        // T03 / T05 acceptance on the seeded database, inside a transaction that is rolled back so no 2027 snapshot or
        // movement stays in the baseline. Only storage rules are checked; the Q1 reading by the calculator is KPI work.
        await using var connection = new NpgsqlConnection(fixture.ConnectionString);
        await connection.OpenAsync();
        await using var transaction = await connection.BeginTransactionAsync();
        await using (var arrange = new NpgsqlCommand("""
            CREATE TEMP TABLE t03_rm ON COMMIT DROP AS
            SELECT s.employee_id, s.kpi_definition_id, s.balance_value,
                   row_number() OVER (ORDER BY e.employee_code) AS rn
            FROM kpi_balance_snapshot s JOIN employee e ON e.id = s.employee_id
            WHERE s.business_date = DATE '2026-12-31' AND s.revision = 1;

            INSERT INTO kpi_balance_snapshot (id, employee_id, kpi_definition_id, business_date, revision, balance_value,
                                              source_reference, created_at)
            SELECT gen_random_uuid(), r.employee_id, r.kpi_definition_id, m.d, 1,
                   r.balance_value + CASE WHEN r.rn = 1 THEN m.delta ELSE 0 END, 'T03:' || m.d, now()
            FROM t03_rm r
            CROSS JOIN (VALUES (DATE '2027-01-31', 6e9), (DATE '2027-02-28', 9e9), (DATE '2027-03-31', 20e9)) m(d, delta);

            INSERT INTO kpi_balance_snapshot (id, employee_id, kpi_definition_id, business_date, revision, balance_value,
                                              source_reference, change_reason, created_at)
            SELECT gen_random_uuid(), r.employee_id, r.kpi_definition_id, DATE '2027-03-31', 2,
                   r.balance_value + 18.9e9, 'T03:revision', 'Core banking correction 860 -> 858.9', now()
            FROM t03_rm r WHERE r.rn = 1;
            """, connection, transaction))
        {
            await arrange.ExecuteNonQueryAsync();
        }

        var totals = await ScalarAsync(connection, transaction, """
            SELECT string_agg(d || '=' || round(total / 1e9, 1), ';' ORDER BY d)
            FROM (SELECT s.business_date AS d, sum(s.balance_value) AS total
                  FROM kpi_balance_snapshot s
                  WHERE s.revision = (SELECT max(x.revision) FROM kpi_balance_snapshot x
                                      WHERE x.employee_id = s.employee_id AND x.kpi_definition_id = s.kpi_definition_id
                                        AND x.business_date = s.business_date)
                  GROUP BY 1) t
            """);
        Assert.Equal("2026-12-31=840.0;2027-01-31=846.0;2027-02-28=849.0;2027-03-31=858.9", totals);

        await AssertRejectedAsync(connection, transaction,
            "UPDATE kpi_balance_snapshot SET balance_value = 0 WHERE business_date = DATE '2027-03-31'");
        await AssertRejectedAsync(connection, transaction, """
            INSERT INTO kpi_balance_snapshot (id, employee_id, kpi_definition_id, business_date, revision, balance_value,
                                              source_reference, created_at)
            SELECT gen_random_uuid(), employee_id, kpi_definition_id, DATE '2027-03-31', 1, 1, 'T03:duplicate', now()
            FROM t03_rm WHERE rn = 1
            """);

        // T05: -30 + 50 = +20 on KPI_CASA; invalidating +50 leaves -30 (no ABS, no clamp).
        await using (var casa = new NpgsqlCommand("""
            CREATE TEMP TABLE t05_target ON COMMIT DROP AS
            SELECT t.id FROM target_assignment t
            JOIN kpi_definition k ON k.id = t.kpi_definition_id AND k.code = 'KPI_CASA'
            JOIN evaluation_period p ON p.id = t.evaluation_period_id AND p.code = '2027-01'
            JOIN employee e ON e.id = t.employee_id
            ORDER BY e.employee_code LIMIT 1;

            INSERT INTO actual_progress (id, target_assignment_id, progress_date, value, status, updated_at)
            SELECT md5('t05:' || v.value)::uuid, t.id, v.d, v.value, 'VALID', now()
            FROM t05_target t
            CROSS JOIN (VALUES (DATE '2027-01-16', -30000000::numeric), (DATE '2027-01-17', 50000000)) v(d, value);
            """, connection, transaction))
        {
            await casa.ExecuteNonQueryAsync();
        }

        const string casaTotal = """
            SELECT (sum(a.value) / 1e6)::int::text FROM actual_progress a JOIN t05_target t ON t.id = a.target_assignment_id
            WHERE a.status = 'VALID' AND a.id IN (md5('t05:-30000000')::uuid, md5('t05:50000000')::uuid)
            """;
        Assert.Equal("20", await ScalarAsync(connection, transaction, casaTotal));
        await using (var invalidate = new NpgsqlCommand(
            "UPDATE actual_progress SET status = 'INVALID' WHERE id = md5('t05:50000000')::uuid", connection, transaction))
        {
            await invalidate.ExecuteNonQueryAsync();
        }

        Assert.Equal("-30", await ScalarAsync(connection, transaction, casaTotal));
        await AssertRejectedAsync(connection, transaction, """
            INSERT INTO actual_progress (id, target_assignment_id, progress_date, value, status, updated_at)
            SELECT gen_random_uuid(), t.id, DATE '2027-01-16', -1, 'VALID', now()
            FROM target_assignment t
            JOIN kpi_definition k ON k.id = t.kpi_definition_id AND k.code = 'KPI_TERM_DEP'
            JOIN evaluation_period p ON p.id = t.evaluation_period_id AND p.code = '2027-01'
            WHERE t.employee_id IS NOT NULL LIMIT 1
            """);
        await transaction.RollbackAsync();
    }

    private static async Task AssertRejectedAsync(NpgsqlConnection connection, NpgsqlTransaction transaction, string sql)
    {
        await using (var savepoint = new NpgsqlCommand("SAVEPOINT rejected", connection, transaction))
        {
            await savepoint.ExecuteNonQueryAsync();
        }

        await using (var command = new NpgsqlCommand(sql, connection, transaction))
        {
            await Assert.ThrowsAsync<PostgresException>(() => command.ExecuteNonQueryAsync());
        }

        await using var rollback = new NpgsqlCommand("ROLLBACK TO SAVEPOINT rejected", connection, transaction);
        await rollback.ExecuteNonQueryAsync();
    }

    private static async Task<string?> ScalarAsync(NpgsqlConnection connection, NpgsqlTransaction transaction, string sql)
    {
        await using var command = new NpgsqlCommand(sql, connection, transaction);
        return (string?)await command.ExecuteScalarAsync();
    }

    private static async Task<string?> ScalarAsync(NpgsqlConnection connection, string sql)
    {
        await using var command = new NpgsqlCommand(sql, connection);
        return (string?)await command.ExecuteScalarAsync();
    }

    private sealed class FixedClock(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now.ToUniversalTime();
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

/// <summary>
/// Acceptance mode (SeedData__AcceptanceFixtures=true): the fixture of 13_dashboard_acceptance.sql is rebuilt for the
/// month that contains CURRENT_DATE. Simulates the move from 12/2026 to 01/2027 by running DatabaseSeeder's cleanup and the
/// fixture with CURRENT_DATE fixed to 18/01/2027, in a transaction that is rolled back.
/// </summary>
public sealed class AcceptanceFixtureSeedPostgresTests(DemoSeedDatabaseFixture fixture) : IClassFixture<DemoSeedDatabaseFixture>
{
    private const string CleanupScript = "G54.DAL.Scripts.Acceptance.00_remove_acceptance_fixtures.sql";
    private const string FixtureScript = "G54.DAL.Scripts.Seed.13_dashboard_acceptance.sql";

    [PostgresFact]
    public async Task TheFixtureMovesToJanuary2027WithoutFailingAndKeepsNothingFromTheOldMonth()
    {
        var fixtureSql = (await ReadScriptAsync(FixtureScript)).Replace("(now() AT TIME ZONE 'UTC')::date", "DATE '2027-01-18'", StringComparison.Ordinal);
        await using var connection = new NpgsqlConnection(fixture.ConnectionString);
        await connection.OpenAsync();
        await using var transaction = await connection.BeginTransactionAsync();

        await ExecuteAsync(connection, await ReadScriptAsync(CleanupScript));
        await ExecuteAsync(connection, fixtureSql);
        var months = await QueryAsync(connection, """
            SELECT DISTINCT p.code
            FROM target_assignment t JOIN evaluation_period p ON p.id = t.evaluation_period_id
            JOIN employee e ON e.id = t.employee_id
            WHERE e.employee_code = 'NV047-SO'
            """);
        var evaluations = await QueryAsync(connection, """
            SELECT p.code FROM performance_evaluation v JOIN evaluation_period p ON p.id = v.evaluation_period_id
            WHERE v.id = md5('accept-evaluation:' || v.employee_id || ':' || v.evaluation_period_id)::uuid
            """);
        await transaction.RollbackAsync();

        Assert.Equal(["2027-01"], months);
        Assert.Equal(["2027-01"], evaluations);
    }

    [PostgresFact]
    public async Task SwitchingToTheDemoSeedRemovesTheFixtureButKeepsTheTwoSalesRm()
    {
        await using var connection = new NpgsqlConnection(fixture.ConnectionString);
        await connection.OpenAsync();
        await using var transaction = await connection.BeginTransactionAsync();
        var before = await QueryAsync(connection, "SELECT count(*)::text FROM work WHERE code LIKE 'W-ACCEPT-%'");

        await ExecuteAsync(connection, await ReadScriptAsync(CleanupScript));
        var after = await QueryAsync(connection, """
            SELECT 'works=' || (SELECT count(*) FROM work WHERE code LIKE 'W-ACCEPT-%')
            UNION ALL SELECT 'rm=' || string_agg(employee_code || ':' || status, ',' ORDER BY employee_code) FROM employee
                WHERE employee_code IN ('NV046-SO', 'NV047-SO', 'DEMO-F1-NO-ACCOUNT')
            """);
        await transaction.RollbackAsync();

        Assert.NotEqual(["0"], before);
        Assert.Equal(["works=0", "rm=DEMO-F1-NO-ACCOUNT:INACTIVE,NV046-SO:ACTIVE,NV047-SO:ACTIVE"], after);
    }

    private static async Task<string> ReadScriptAsync(string resourceName)
    {
        await using var stream = typeof(DatabaseSeeder).Assembly.GetManifestResourceStream(resourceName)!;
        using var reader = new StreamReader(stream);
        return await reader.ReadToEndAsync();
    }

    private static async Task ExecuteAsync(NpgsqlConnection connection, string sql)
    {
        await using var command = new NpgsqlCommand(sql, connection);
        await command.ExecuteNonQueryAsync();
    }

    private static async Task<List<string>> QueryAsync(NpgsqlConnection connection, string sql)
    {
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
