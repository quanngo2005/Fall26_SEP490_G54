using G54.BLL.Common.Extensions;
using G54.BLL.Common.Models;
using G54.BLL.Dtos.EvaluationProfile;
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
/// Source-data checks for the Master Spec seed (05_foundation_2027.sql): the CN-HN roster of Spec 02/04
/// and the 2027 period tree, on the real migrations and the full development seed. These check seeded rows only, not
/// what the KPI engine computes from them.
/// </summary>
[Trait("CiPart", "Seed")]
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
            UNION ALL SELECT 'risk ' || code FROM risk_event WHERE code LIKE 'ACC-RISK-%'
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
        // 27 target KPIs of Spec 01 (21 business, 3 quality, 3 compliance), the referral KPI KPI_LOAN_DISB and the
        // unweighted KPI_NPL_RATIO (T06 decision of 22/12/2026).
        Assert.Equal(["COMPLIANCE=3", "SALES=23", "SERVICE_QUALITY=3"], await QueryAsync("""
            SELECT g.code || '=' || count(*) FROM kpi_definition k JOIN kpi_group g ON g.id = k.kpi_group_id
            WHERE k.id::text LIKE '5eed0000-0000-0000-0005-0000000001%' GROUP BY g.code ORDER BY g.code
            """));
        // P6Z-06A: both are withdrawn. The 2026 profiles score KPI_LOAN_DISB, so 2026-Q4 is its last period.
        Assert.Equal(["KPI_LOAN_DISB=INACTIVE=QUARTER 2026-Q4", "KPI_NPL_RATIO=INACTIVE="], await QueryAsync("""
            SELECT k.code || '=' || k.status || '=' || COALESCE(p.period_type || ' ' || p.code, '')
            FROM kpi_definition k LEFT JOIN evaluation_period p ON p.id = k.effective_to_period_id
            WHERE k.status <> 'ACTIVE' ORDER BY k.code
            """));
    }

    [PostgresFact]
    public async Task TheFiveFocusKpisCoverEvery2027YearQuarterAndMonth()
    {
        Assert.Equal(
            ["2027 periods=17 KPI_CASA,KPI_DIRECT_LOAN_DISB,KPI_LOAN_OUTSTANDING,KPI_NEW_CUST,KPI_TERM_DEP"],
            await QueryAsync("""
                SELECT left(p.code, 4) || ' periods=' || count(*) || ' ' || p.codes
                FROM (SELECT p.code, (SELECT string_agg(k.code, ',' ORDER BY k.code) FROM kpi_definition k
                                      WHERE p.focus_kpi_ids::jsonb ? k.id::text) AS codes
                      FROM evaluation_period p WHERE p.focus_kpi_ids IS NOT NULL AND p.start_date >= DATE '2027-01-01') p
                GROUP BY left(p.code, 4), p.codes
                """));
    }

    [PostgresFact]
    public async Task ProfileBIsANewVersionWithTheWeightsOfMasterSpecB()
    {
        // Z02 (5E): the SQL seeds B as DRAFT and PostSeed approves it through the workflow, which ends A 2026 as INACTIVE.
        Assert.Equal(
            ["EP-SALES v1 2026-01-01 INACTIVE", "EP-SALES v2 2027-01-01 ACTIVE"],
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
    public async Task The2026SalesBacklogIsClosedWithoutAnyActual()
    {
        var open = await QueryAsync("""
            SELECT DISTINCT substr(code, 1, 15) || ' ' || (status IN ('NEW', 'OVERDUE'))::text
            FROM work WHERE code LIKE 'W-SALES-2026-%' AND status NOT IN ('VERIFIED', 'DONE', 'CANCELLED')
            """);
        Assert.Equal(["W-SALES-2026-11 true"], open); // the not-started examples only

        Assert.Equal(["true/0/0/0"], await QueryAsync("""
            SELECT (count(*) > 500)::text || '/' ||
                   count(*) FILTER (WHERE r.status <> 'REJECTED') || '/' ||
                   count(*) FILTER (WHERE EXISTS (SELECT 1 FROM verification v WHERE v.result_submission_id = r.id AND v.decision IN ('PENDING', 'APPROVED'))) || '/' ||
                   count(*) FILTER (WHERE EXISTS (SELECT 1 FROM verification v JOIN verified_work_result x ON x.verification_id = v.id WHERE v.result_submission_id = r.id))
            FROM work w JOIN result_submission r ON r.work_id = w.id
            WHERE w.code LIKE 'W-SALES-2026-%' AND w.status = 'CANCELLED'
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
        // File 06: §14.C outstanding path, Spec 03 first month and the Spec 01 year totals, in tỷ (VND KPIs) or people.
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
    public async Task Plan2027GivesEachSpec04RmItsYearAndNoWeightToTheUnweightedKpis()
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
        var unweighted = await QueryAsync("""
            SELECT k.code || ':' || count(*) FILTER (WHERE t.employee_id IS NOT NULL)
                   || ':' || (SELECT count(*) FROM evaluation_profile_item i
                              WHERE i.kpi_definition_id = k.id AND i.evaluation_profile_id = '5eed0000-0000-0000-0000-000000000006')
            FROM kpi_definition k
            JOIN target_assignment t ON t.kpi_definition_id = k.id AND t.status = 'ACTIVE'
            JOIN evaluation_period p ON p.id = t.evaluation_period_id AND p.code = '2027'
            WHERE k.code IN ('KPI_LOAN_DISB', 'KPI_NPL_RATIO')
            GROUP BY k.id, k.code ORDER BY k.code
            """);

        // 28 Spec 04 RMs x (23 Profile B KPIs, P6Z-05, + KPI_LOAN_DISB and KPI_NPL_RATIO, T04/T06 decision of 22/12/2026).
        Assert.Equal(["28/700/504.0000000000000000/966.0000000000000000/150.0000"], rows);
        // Both reach every RM year and never carry a Profile B weight.
        Assert.Equal(["KPI_LOAN_DISB:28:0", "KPI_NPL_RATIO:28:0"], unweighted);
    }

    [PostgresFact]
    public async Task TheNplQuarterEndIsOneReadingOfTenOver857Billion()
    {
        var rows = await QueryAsync("""
            SELECT count(DISTINCT ap.progress_date) || '/' || count(*) || '/' || sum(ap.value) / 1e9 || '/' || sum(ap.denominator) / 1e9
                   || '/' || round(100 * sum(ap.value) / sum(ap.denominator), 2)
            FROM actual_progress ap
            JOIN target_assignment t ON t.id = ap.target_assignment_id
            JOIN kpi_definition k ON k.id = t.kpi_definition_id AND k.code = 'KPI_NPL_RATIO'
            """);

        // T06: one quarter-end date (31/12/2026), one reading per RM, branch 10 / 857 tỷ = 1,17 %.
        Assert.Equal(["1/28/10.0000000000000000/857.0000000000000000/1.17"], rows);
    }

    [PostgresFact]
    public async Task TheCnHn2026AccountAndDistinctCustomerAnchorsComeFromTransactionsWithACif()
    {
        // Phase 4 D04 / EX04 / EX06, from the verified ledger and the CIF of each imported transaction (trim, upper case,
        // leading zeros kept): KPI|items|distinct CIF|items without CIF|CIF that were campaign leads.
        var rows = await QueryAsync("""
            WITH item AS (
                SELECT k.code, NULLIF(upper(trim(it.customer_code)), '') AS cif, e.employee_code,
                       date_trunc('month', ap.progress_date) AS month
                FROM work_result_item i
                JOIN verified_work_result v ON v.id = i.verified_work_result_id AND v.status = 'VALID'
                JOIN work_transaction wt ON wt.id = v.work_transaction_id
                JOIN imported_transaction it ON it.id = wt.imported_transaction_id
                JOIN actual_progress ap ON ap.id = i.actual_progress_id AND ap.status = 'VALID'
                JOIN target_assignment t ON t.id = ap.target_assignment_id
                JOIN kpi_definition k ON k.id = t.kpi_definition_id
                JOIN employee e ON e.id = i.employee_id
                JOIN department d ON d.id = e.department_id AND d.code LIKE 'CN-HN%'
                WHERE ap.progress_date BETWEEN DATE '2026-01-01' AND DATE '2026-12-31'
                  AND k.code IN ('KPI_ACC_OPEN', 'KPI_EBANK_ACTIVE', 'KPI_AUTO_SAVING'))
            SELECT code || '|' || count(*) || '|' || count(DISTINCT cif) || '|' || count(*) FILTER (WHERE cif IS NULL)
                   || CASE WHEN code = 'KPI_ACC_OPEN' THEN '|' || count(DISTINCT cif) FILTER (
                          WHERE cif IN (SELECT upper(trim(c.customer_cif)) FROM campaign_customer c
                              JOIN work w ON w.id = c.work_id AND w.code LIKE 'TSK-%')) ELSE '' END
            FROM item GROUP BY code ORDER BY code
            """);
        // A CIF counted twice for eBanking / auto saving within any RM-month would also be a duplicate at branch-year level.
        var duplicates = await QueryAsync("""
            SELECT k.code || ' ' || upper(trim(it.customer_code))
            FROM work_result_item i
            JOIN verified_work_result v ON v.id = i.verified_work_result_id AND v.status = 'VALID'
            JOIN work_transaction wt ON wt.id = v.work_transaction_id
            JOIN imported_transaction it ON it.id = wt.imported_transaction_id
            JOIN actual_progress ap ON ap.id = i.actual_progress_id AND ap.status = 'VALID'
            JOIN target_assignment t ON t.id = ap.target_assignment_id
            JOIN kpi_definition k ON k.id = t.kpi_definition_id AND k.code IN ('KPI_EBANK_ACTIVE', 'KPI_AUTO_SAVING')
            WHERE ap.progress_date BETWEEN DATE '2026-01-01' AND DATE '2026-12-31'
            GROUP BY k.code, upper(trim(it.customer_code)) HAVING count(*) > 1
            """);

        // 3,820 accounts on 3,580 CIF: 3,080 opened a new CIF, 240 are a second account of one of them, 500 belong to a
        // customer met earlier in a campaign. eBanking 2,760 and auto saving 1,185 distinct CIF, one transaction each.
        Assert.Equal(["KPI_ACC_OPEN|3820|3580|0|500", "KPI_AUTO_SAVING|1185|1185|0", "KPI_EBANK_ACTIVE|2760|2760|0"], rows);
        Assert.Empty(duplicates);
    }

    [PostgresFact]
    public async Task NewCustomersAreCreditedOnlyByTheirCifEventOncePerCif()
    {
        // D04 / CA: credits|distinct customers|customers with the seed CIF evidence|credited CIF met in a campaign|
        // NEW_CUST 2026 Actual|NEW_CUST 2026 Work ledger items|credits not on the day and RM of the CIF's first account.
        var rows = await QueryAsync("""
            WITH credit AS (
                SELECT k.*, c.cif, c.cif_opened_on, c.credited_employee_id, c.creation_event_source
                FROM customer_kpi_credit k JOIN customer c ON c.id = k.customer_id
                WHERE k.status = 'RECORDED' AND k.progress_date BETWEEN DATE '2026-01-01' AND DATE '2026-12-31')
            SELECT count(*) || '|' || count(DISTINCT customer_id)
                   || '|' || count(*) FILTER (WHERE creation_event_source = 'SEED_CORE_CIF')
                   || '|' || count(*) FILTER (WHERE cif IN (SELECT upper(trim(c.customer_cif)) FROM campaign_customer c
                              JOIN work w ON w.id = c.work_id AND w.code LIKE 'TSK-%'))
                   || '|' || (SELECT COALESCE(sum(ap.value), 0)::int FROM actual_progress ap
                              JOIN target_assignment t ON t.id = ap.target_assignment_id
                              JOIN kpi_definition d ON d.id = t.kpi_definition_id AND d.code = 'KPI_NEW_CUST'
                              WHERE ap.status = 'VALID' AND ap.progress_date BETWEEN DATE '2026-01-01' AND DATE '2026-12-31')
                   || '|' || (SELECT count(*) FROM work_result_item i
                              JOIN actual_progress ap ON ap.id = i.actual_progress_id
                              JOIN target_assignment t ON t.id = ap.target_assignment_id
                              JOIN kpi_definition d ON d.id = t.kpi_definition_id AND d.code = 'KPI_NEW_CUST'
                              WHERE ap.progress_date BETWEEN DATE '2026-01-01' AND DATE '2026-12-31')
                   || '|' || count(*) FILTER (WHERE progress_date <> cif_opened_on OR employee_id <> credited_employee_id)
            FROM credit
            """);

        Assert.Equal(["3080|3080|3080|0|3080|0|0"], rows);
    }

    [PostgresFact]
    public async Task The2026EvaluationsReadNewCustomersFromTheCreditsAndMatchTheScoreCalculator()
    {
        // Every evaluated 2026 period: the stored KPI_NEW_CUST actual equals the employee's credits in that period.
        var stored = await QueryAsync("""
            SELECT p.code || ' ' || e.employee_code || ' stored=' || pc.actual_value || ' credits=' || COALESCE(x.n, 0)
            FROM performance_contribution pc
            JOIN performance_evaluation pe ON pe.id = pc.performance_evaluation_id
            JOIN evaluation_period p ON p.id = pe.evaluation_period_id AND p.start_date >= DATE '2026-01-01' AND p.end_date <= DATE '2026-12-31'
            JOIN employee e ON e.id = pe.employee_id
            JOIN actual_progress ap ON ap.id = pc.actual_progress_id
            JOIN target_assignment t ON t.id = ap.target_assignment_id
            JOIN kpi_definition k ON k.id = t.kpi_definition_id AND k.code = 'KPI_NEW_CUST'
            LEFT JOIN LATERAL (SELECT sum(c.value) AS n FROM customer_kpi_credit c
                               WHERE c.employee_id = pe.employee_id AND c.status = 'RECORDED'
                                 AND c.progress_date BETWEEN p.start_date AND p.end_date) x ON TRUE
            WHERE pc.actual_value IS DISTINCT FROM COALESCE(x.n, 0)
            """);
        var missing = await QueryAsync("""
            SELECT p.code || ' ' || e.employee_code
            FROM performance_evaluation pe
            JOIN evaluation_period p ON p.id = pe.evaluation_period_id AND p.start_date >= DATE '2026-01-01'
            JOIN employee e ON e.id = pe.employee_id
            WHERE NOT EXISTS (
                SELECT 1 FROM performance_contribution pc
                JOIN actual_progress ap ON ap.id = pc.actual_progress_id
                JOIN target_assignment t ON t.id = ap.target_assignment_id
                JOIN kpi_definition k ON k.id = t.kpi_definition_id AND k.code = 'KPI_NEW_CUST'
                WHERE pc.performance_evaluation_id = pe.id)
              AND EXISTS (SELECT 1 FROM customer_kpi_credit c WHERE c.employee_id = pe.employee_id AND c.status = 'RECORDED'
                          AND c.progress_date BETWEEN p.start_date AND p.end_date)
            """);

        // The production calculator, reading the same rows, finds the same KPI_NEW_CUST actual for every stored evaluation.
        var differences = new List<string>();
        await using (var postSeed = G54.DbMigrator.PostSeed.PostSeedHost.Build(fixture.ConnectionString, new SeedDataOptions(), services => services.UseFixtureEfServices()))
        await using (var scope = postSeed.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var calculator = scope.ServiceProvider.GetRequiredService<IPerformanceScoreCalculator>();
            var evaluations = await db.PerformanceEvaluations.AsNoTracking()
                .Include(v => v.Employee)
                .Include(v => v.EvaluationPeriod)
                .Include(v => v.EvaluationProfile).ThenInclude(p => p.EvaluationProfileItems).ThenInclude(i => i.KpiDefinition).ThenInclude(k => k!.KpiGroup)
                .Include(v => v.PerformanceContributions).ThenInclude(c => c.ActualProgress!).ThenInclude(a => a.TargetAssignment)
                .Where(v => v.EvaluationPeriod.StartDate >= new DateOnly(2026, 1, 1) && v.EvaluationPeriod.EndDate <= new DateOnly(2026, 12, 31))
                .AsSplitQuery()
                .ToListAsync();
            var newCust = await db.KpiDefinitions.Where(k => k.Code == "KPI_NEW_CUST").Select(k => k.Id).SingleAsync();
            foreach (var period in evaluations.GroupBy(v => v.EvaluationPeriodId))
            {
                var subjects = period.Select(v => new PerformanceScoreSubject(
                    v.EmployeeId, v.Employee.DepartmentId, v.EvaluationProfile,
                    new Dictionary<Guid, G54.BLL.Dtos.Evaluation.QualitativeScoreInputDto>())).ToList();
                var scored = await calculator.CalculateAsync(subjects, period.First().EvaluationPeriod);
                foreach (var v in period)
                {
                    var expected = scored[v.EmployeeId].Groups.SelectMany(g => g.Kpis)
                        .SingleOrDefault(k => k.KpiDefinitionId == newCust)?.ActualValue;
                    var actual = v.PerformanceContributions
                        .SingleOrDefault(c => c.ActualProgress?.TargetAssignment.KpiDefinitionId == newCust)?.ActualValue;
                    // A KPI read from no Actual row (a team-target fallback with no credit, e.g. NV046/NV047 in a quarter)
                    // stores no contribution; the calculator reads 0 there, and `missing` above checks no credit is dropped.
                    if (expected != actual && !(actual is null && expected == 0m))
                    {
                        differences.Add($"{v.EvaluationPeriod.Code} {v.Employee.EmployeeCode} stored={actual} calculator={expected}");
                    }
                }
            }
        }

        Assert.Empty(stored);
        Assert.Empty(missing);
        Assert.Empty(differences);
    }

    /// <summary>
    /// A 2026 evaluation is stale (EVALUATION_STALE) when what the calculator reads now gives another fingerprint than the
    /// one stored with its score, the same test as EvaluationService. A second CIF credit on the same RM day updates that
    /// day's Actual, so each RM day carries at most one credit. Lists the stale evaluations, those RM days and how many
    /// evaluations were compared (every 2026 evaluation of the post-seed carries a fingerprint).
    /// </summary>
    internal static async Task<IReadOnlyList<string>> Stale2026EvaluationsAsync(string connectionString)
    {
        await using var postSeed = G54.DbMigrator.PostSeed.PostSeedHost.Build(connectionString, new SeedDataOptions(), services => services.UseFixtureEfServices());
        await using var scope = postSeed.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var calculator = scope.ServiceProvider.GetRequiredService<IPerformanceScoreCalculator>();
        var evaluations = await db.PerformanceEvaluations.AsNoTracking()
            .Include(v => v.Employee)
            .Include(v => v.EvaluationPeriod)
            .Include(v => v.EvaluationProfile).ThenInclude(p => p.EvaluationProfileItems).ThenInclude(i => i.KpiDefinition).ThenInclude(k => k!.KpiGroup)
            .Where(v => v.EvaluationPeriod.StartDate >= new DateOnly(2026, 1, 1) && v.EvaluationPeriod.EndDate <= new DateOnly(2026, 12, 31))
            .AsSplitQuery()
            .ToListAsync();
        var stale = new List<string>();
        var compared = 0;
        foreach (var period in evaluations.GroupBy(v => v.EvaluationPeriodId))
        {
            var withFingerprint = period
                .Select(v => (Evaluation: v, Stored: StoredFingerprint(v.SnapshotJson)))
                .Where(x => x.Stored is not null)
                .ToList();
            if (withFingerprint.Count == 0)
            {
                continue;
            }

            var scored = await calculator.CalculateAsync(
                withFingerprint.Select(x => new PerformanceScoreSubject(
                    x.Evaluation.EmployeeId, x.Evaluation.DepartmentId ?? x.Evaluation.Employee.DepartmentId, x.Evaluation.EvaluationProfile,
                    new Dictionary<Guid, G54.BLL.Dtos.Evaluation.QualitativeScoreInputDto>())).ToList(),
                period.First().EvaluationPeriod);
            foreach (var (v, stored) in withFingerprint)
            {
                compared++;
                if (EvaluationService.Fingerprint(v.EvaluationProfileId, scored[v.EmployeeId]) != stored)
                {
                    stale.Add($"{v.EvaluationPeriod.Code}:{v.Employee.EmployeeCode}:{v.Status.ToEnumString()}");
                }
            }
        }

        var severalCredits = await db.Database.SqlQueryRaw<int>("""
            SELECT count(*)::int AS "Value" FROM (
                SELECT 1 FROM customer_kpi_credit WHERE status = 'RECORDED'
                GROUP BY employee_id, progress_date HAVING count(*) > 1) d
            """).SingleAsync();
        return [$"stale={stale.Count}{(stale.Count > 0 ? " " + string.Join(",", stale.Take(10)) : "")}|rm_days_with_several_credits={severalCredits}|evaluated={compared}"];

        static string? StoredFingerprint(string? json)
        {
            if (string.IsNullOrWhiteSpace(json))
            {
                return null;
            }

            using var document = System.Text.Json.JsonDocument.Parse(json);
            return document.RootElement.TryGetProperty("Fingerprint", out var value) && value.ValueKind == System.Text.Json.JsonValueKind.String
                ? value.GetString()
                : null;
        }
    }

    /// <summary>
    /// EX06: eBanking and auto-saving Actuals count distinct CIF, so a valid item without a CIF makes the period's Actual
    /// MissingData. Per KPI, branch and period: valid items, items without CIF, distinct CIF and valid Actual rows
    /// without a Work item. 2025 is locked history and has no items.
    /// </summary>
    internal const string ProductCustomersSql = """
        SELECT x.kpi || ' ' || x.branch || ' ' || x.period
               || ' items=' || count(x.item_id) || ' missing_cif=' || count(x.item_id) FILTER (WHERE x.cif IS NULL)
               || ' cif=' || count(DISTINCT x.cif)
               || ' progress_without_item=' || count(DISTINCT x.progress_id) FILTER (WHERE x.item_id IS NULL)
        FROM (
            SELECT k.code AS kpi, CASE WHEN d.code LIKE 'CN-HN%' THEN 'CN-HN' ELSE 'OTHER' END AS branch,
                   CASE WHEN ap.progress_date < DATE '2027-01-01' THEN '2026' ELSE '2027-01' END AS period,
                   ap.id AS progress_id, i.id AS item_id, upper(nullif(trim(w.customer_cif), '')) AS cif
            FROM actual_progress ap
            JOIN target_assignment t ON t.id = ap.target_assignment_id
            JOIN kpi_definition k ON k.id = t.kpi_definition_id AND k.code IN ('KPI_EBANK_ACTIVE', 'KPI_AUTO_SAVING')
            JOIN employee e ON e.id = t.employee_id
            JOIN department d ON d.id = e.department_id
            LEFT JOIN (work_result_item i
                       JOIN verified_work_result r ON r.id = i.verified_work_result_id AND r.status = 'VALID'
                       JOIN verification v ON v.id = r.verification_id
                       JOIN result_submission s ON s.id = v.result_submission_id
                       JOIN work w ON w.id = s.work_id) ON i.actual_progress_id = ap.id
            WHERE ap.status = 'VALID' AND ap.progress_date BETWEEN DATE '2026-01-01' AND DATE '2027-01-31'
        ) x
        GROUP BY x.kpi, x.branch, x.period
        ORDER BY x.kpi, x.branch, x.period
        """;

    [PostgresFact]
    public async Task EveryCnHn2026EbankingAndAutoSavingItemHasACustomer()
    {
        var rows = fixture.FreshProductCustomers;

        Assert.Equal(
            ["KPI_AUTO_SAVING CN-HN 2026 items=1185 missing_cif=0 cif=1185 progress_without_item=0",
             "KPI_EBANK_ACTIVE CN-HN 2026 items=2760 missing_cif=0 cif=2760 progress_without_item=0"],
            rows.Where(row => row.Contains(" CN-HN 2026 ")));
    }

    [PostgresFact]
    public async Task NoCifCreditLeavesA2026EvaluationStale()
    {
        var rows = fixture.FreshStale2026Evaluations;

        var row = Assert.Single(rows);
        Assert.True(System.Text.RegularExpressions.Regex.IsMatch(row, @"^stale=0\|rm_days_with_several_credits=0\|evaluated=[1-9]\d*$"), row);
    }

    /// <summary>
    /// Per locked period: an evaluation is UNPUBLISHED_AT_LOCK exactly when the lock block names its employee. Lists the
    /// employees on one side only.
    /// </summary>
    internal const string UnpublishedAtLockMismatchSql = """
        WITH named AS (
            SELECT p.id AS period_id, jsonb_array_elements_text(p.ranking_policy_snapshot_json::jsonb -> 'lock' -> 'unpublishedEmployeeCodes') AS code
            FROM evaluation_period p WHERE p.status = 'LOCKED' AND p.ranking_policy_snapshot_json::jsonb ? 'lock'
        ), snapshot AS (
            SELECT pe.evaluation_period_id AS period_id, e.employee_code AS code
            FROM performance_evaluation pe
            JOIN employee e ON e.id = pe.employee_id
            JOIN evaluation_period p ON p.id = pe.evaluation_period_id AND p.status = 'LOCKED' AND p.ranking_policy_snapshot_json::jsonb ? 'lock'
            WHERE pe.snapshot_json::jsonb ->> 'Kind' = 'UNPUBLISHED_AT_LOCK'
        )
        SELECT p.code || ' ' || x.code || ' ' || x.side
        FROM (
            SELECT s.period_id, s.code, 'snapshot-only' AS side FROM snapshot s
            WHERE NOT EXISTS (SELECT 1 FROM named n WHERE n.period_id = s.period_id AND n.code = s.code)
            UNION ALL
            SELECT n.period_id, n.code, 'named-only' FROM named n
            WHERE EXISTS (SELECT 1 FROM performance_evaluation pe JOIN employee e ON e.id = pe.employee_id
                          WHERE pe.evaluation_period_id = n.period_id AND e.employee_code = n.code)
              AND NOT EXISTS (SELECT 1 FROM snapshot s WHERE s.period_id = n.period_id AND s.code = n.code)
        ) x
        JOIN evaluation_period p ON p.id = x.period_id
        ORDER BY 1
        """;

    /// <summary>
    /// N20: the post-seed locks every 2026 period through the system sweep at its autoLockAt (period end + 12 days,
    /// 17:00 Vietnam time) and leaves January 2027, which locks after the business date, open.
    /// </summary>
    [PostgresFact]
    public async Task The2026PeriodsLockAtTheirDeadlineAndJanuary2027StaysOpen()
    {
        var periods = await QueryAsync("""
            SELECT p.code || '=' || p.status
                   || COALESCE(' ' || (p.ranking_policy_snapshot_json::jsonb -> 'lock' ->> 'lockedBy'), '')
                   || CASE WHEN (p.ranking_policy_snapshot_json::jsonb -> 'lock' ->> 'lockedAt')::timestamptz
                                = ((p.end_date + 12) + time '17:00') AT TIME ZONE 'Asia/Ho_Chi_Minh' THEN ' on-deadline' ELSE '' END
            FROM evaluation_period p
            WHERE p.period_type IN ('MONTH', 'QUARTER', 'HALF_YEAR', 'YEAR')
              AND ((p.start_date >= DATE '2026-01-01' AND p.end_date <= DATE '2026-12-31') OR p.code = '2027-01')
            ORDER BY p.end_date, p.period_type DESC
            """);

        Assert.Equal(18, periods.Count);
        Assert.All(periods.Where(r => !r.StartsWith("2027-01=", StringComparison.Ordinal)), r => Assert.EndsWith("=LOCKED SYSTEM on-deadline", r));
        Assert.Contains("2027-01=OPEN", periods);
    }

    /// <summary>
    /// The 2026 evaluations come from the evaluation services only: none keeps an ID of the old SQL history, every
    /// approved one was approved by the CN-HN branch manager before its period locked, and every one is frozen by the
    /// publication or by the lock (UNPUBLISHED_AT_LOCK), with the lock block naming exactly the unpublished ones.
    /// </summary>
    [PostgresFact]
    public async Task The2026EvaluationsGoThroughTheLifecycleAndAreFrozenByPublicationOrLock()
    {
        var sqlHistory = await QueryAsync("""
            SELECT p.code || ' ' || e.employee_code FROM performance_evaluation pe
            JOIN evaluation_period p ON p.id = pe.evaluation_period_id AND p.start_date >= DATE '2026-01-01' AND p.end_date <= DATE '2026-12-31'
            JOIN employee e ON e.id = pe.employee_id
            WHERE pe.id IN (md5('evaluation-demo-' || e.employee_code || '-' || p.code)::uuid,
                            md5('evaluation-chart-seed-' || e.employee_code || '-' || p.code)::uuid)
            """);
        var unapproved = await QueryAsync("""
            SELECT p.code || ' ' || e.employee_code FROM performance_evaluation pe
            JOIN evaluation_period p ON p.id = pe.evaluation_period_id AND p.start_date >= DATE '2026-01-01' AND p.end_date <= DATE '2026-12-31'
            JOIN employee e ON e.id = pe.employee_id
            WHERE pe.status = 'FINAL' AND NOT EXISTS (
                SELECT 1 FROM performance_evaluation_history h JOIN employee bm ON bm.id = h.changed_by AND bm.employee_code = 'NV001'
                WHERE h.performance_evaluation_id = pe.id AND h.action = 'APPROVED'
                  AND pe.approved_at < ((p.end_date + 12) + time '17:00') AT TIME ZONE 'Asia/Ho_Chi_Minh')
            """);
        var kinds = await QueryAsync("""
            SELECT DISTINCT COALESCE(pe.snapshot_json::jsonb ->> 'Kind', '-') FROM performance_evaluation pe
            JOIN evaluation_period p ON p.id = pe.evaluation_period_id AND p.start_date >= DATE '2026-01-01' AND p.end_date <= DATE '2026-12-31'
            ORDER BY 1
            """);

        Assert.Empty(sqlHistory);
        Assert.Empty(unapproved);
        Assert.Empty(await QueryAsync(UnpublishedAtLockMismatchSql));
        Assert.Subset(new HashSet<string> { "PUBLISHED", "UNPUBLISHED_AT_LOCK" }, kinds.ToHashSet());
    }

    /// <summary>
    /// The two decided October 2026 appeals are recorded on the service-made evaluations with their stable IDs, filed after
    /// the calculation and decided before the department sends its board (16:00 that day), and the ACCEPTED WORK appeal synced nothing to Core Banking (no HO-
    /// transaction). That the Actuals did not move is the fingerprint check of NoCifCreditLeavesA2026EvaluationStale.
    /// </summary>
    [PostgresFact]
    public async Task TheTwoDecidedOctoberAppealsSitOnTheServiceEvaluationsWithoutACoreBankingSync()
    {
        var appeals = await QueryAsync("""
            SELECT e.employee_code || ' ' || a.appeal_type || ' ' || a.status
                   || CASE WHEN a.id = md5(CASE a.appeal_type WHEN 'WORK' THEN 'seed-eval-work-appeal:' ELSE 'seed-eval-risk-appeal:' END
                                           || md5('evaluation-demo-' || e.id::text || '-' || p.id::text)::uuid)::uuid THEN ' stable-id' ELSE '' END
                   || CASE WHEN a.filed_at > pe.calculated_at AND a.decided_at > a.filed_at AND a.decided_at < ((pe.calculated_at AT TIME ZONE 'Asia/Ho_Chi_Minh')::date + time '16:00') AT TIME ZONE 'Asia/Ho_Chi_Minh' THEN ' in-order' ELSE '' END
                   || COALESCE(' ' || to_char(w.assigned_at AT TIME ZONE 'Asia/Ho_Chi_Minh', 'YYYY-MM'), '')
                   || COALESCE(' ' || r.code, '')
            FROM appeal a
            JOIN performance_evaluation pe ON pe.id = a.performance_evaluation_id
            JOIN evaluation_period p ON p.id = pe.evaluation_period_id AND p.code = '2026-10'
            JOIN employee e ON e.id = a.employee_id
            LEFT JOIN work w ON w.id = a.work_id
            LEFT JOIN risk_event r ON r.id = a.risk_event_id
            ORDER BY 1
            """);
        var headOffice = await QueryAsync("SELECT count(*)::text FROM imported_transaction WHERE transaction_code LIKE 'HO-%'");

        Assert.Equal(
            ["NV003 WORK ACCEPTED stable-id in-order 2026-10", "NV020 RISK_EVENT REJECTED stable-id in-order EVL-RISK-2026-10-NV020"],
            appeals);
        Assert.Equal(["0"], headOffice);
    }

    [PostgresFact]
    public async Task RunningTheCifEventsAndThe2026EvaluationsAgainAddsNothing()
    {
        const string Fingerprint = """
            SELECT (SELECT count(*) FROM customer) || '/' || (SELECT count(*) FROM customer_kpi_credit) || '/' ||
                   (SELECT sum(value) FROM actual_progress) || '/' || (SELECT count(*) FROM performance_evaluation) || '/' ||
                   (SELECT count(*) FROM performance_contribution) || '/' || (SELECT sum(total_score) FROM performance_evaluation) || '/' ||
                   (SELECT string_agg(left(p.code, 4) || ':' || v.status || '=' || n, ',' ORDER BY left(p.code, 4), v.status)
                    FROM (SELECT evaluation_period_id, status, count(*) AS n FROM performance_evaluation GROUP BY 1, 2) v
                    JOIN evaluation_period p ON p.id = v.evaluation_period_id) || '/' ||
                   (SELECT count(*) FROM performance_evaluation_history) || '/' || (SELECT count(*) FROM notification) || '/' ||
                   (SELECT string_agg(code || ':' || status || ':' || COALESCE(ranking_policy_snapshot_json::text, '-'), ',' ORDER BY code)
                    FROM evaluation_period WHERE period_type <> 'DAY')
            """;
        var before = await QueryAsync(Fingerprint);

        await using (var postSeed = G54.DbMigrator.PostSeed.PostSeedHost.Build(fixture.ConnectionString, new SeedDataOptions(), services => services.UseFixtureEfServices()))
        {
            await G54.DbMigrator.PostSeed.PostSeedHost.RunCifEventsAndEvaluation2026Async(postSeed);
        }

        Assert.Equal(before, await QueryAsync(Fingerprint));
    }

    [PostgresFact]
    public async Task OnlyAccountsOfTheSeedAreCreditedAsNewCustomers()
    {
        // The same account is read as a seeded one first, then as one a user brought in; rolled back at the end.
        await using var connection = new NpgsqlConnection(fixture.ConnectionString);
        await connection.OpenAsync();
        await using var transaction = await connection.BeginTransactionAsync();
        const string Openings = $"""SELECT count(*)::text FROM ({G54.DbMigrator.PostSeed.PostSeedRunner.CifOpeningSql}) o WHERE "Cif" = 'CIFNEWTEST' """;
        await ScalarAsync(connection, transaction, """
            UPDATE imported_transaction SET customer_code = 'CIFNEWTEST'
            WHERE id = (SELECT it.id FROM imported_transaction it
                        JOIN work_transaction wt ON wt.imported_transaction_id = it.id AND it.id = md5('seed-sales-imported:' || wt.work_id)::uuid
                        JOIN verified_work_result v ON v.work_transaction_id = wt.id AND v.status = 'VALID'
                        JOIN work_result_item i ON i.verified_work_result_id = v.id
                        JOIN actual_progress ap ON ap.id = i.actual_progress_id AND ap.status = 'VALID'
                        JOIN target_assignment t ON t.id = ap.target_assignment_id
                        JOIN kpi_definition k ON k.id = t.kpi_definition_id AND k.code = 'KPI_ACC_OPEN'
                        JOIN employee e ON e.id = i.employee_id
                        JOIN department d ON d.id = e.department_id AND d.code LIKE 'CN-HN%'
                        WHERE ap.progress_date BETWEEN DATE '2026-01-01' AND DATE '2026-12-31'
                        LIMIT 1)
            RETURNING id::text
            """);
        Assert.Equal("1", await ScalarAsync(connection, transaction, Openings));

        await ScalarAsync(connection, transaction, """
            INSERT INTO imported_transaction
            SELECT (jsonb_populate_record(it, jsonb_build_object('id', gen_random_uuid(), 'transaction_code', 'TXNEWTEST'))).*
            FROM imported_transaction it WHERE it.customer_code = 'CIFNEWTEST'
            RETURNING id::text
            """);
        await ScalarAsync(connection, transaction, """
            UPDATE work_transaction wt SET imported_transaction_id = own.id
            FROM imported_transaction own, imported_transaction seeded
            WHERE own.transaction_code = 'TXNEWTEST' AND seeded.customer_code = 'CIFNEWTEST' AND seeded.id <> own.id
              AND wt.imported_transaction_id = seeded.id
            RETURNING wt.id::text
            """);
        Assert.Equal("0", await ScalarAsync(connection, transaction, Openings));
    }

    [PostgresFact]
    public async Task CampaignDataStopsBeforeTheBusinessDateAndKeepsOneNamePerCif()
    {
        // Default BusinessDate 18/01/2027 (Asia/Ho_Chi_Minh): nothing recorded at or after 17/01/2027 17:00 UTC.
        var future = await QueryAsync("""
            SELECT 'activity ' || id FROM work_activity WHERE created_at >= TIMESTAMPTZ '2027-01-18 00:00+07'
            UNION ALL SELECT 'lead ' || id FROM campaign_customer
            WHERE assigned_at >= TIMESTAMPTZ '2027-01-18 00:00+07' OR met_at >= TIMESTAMPTZ '2027-01-18 00:00+07'
               OR (contact_status = 'LOST' AND updated_at >= TIMESTAMPTZ '2027-01-18 00:00+07')
            UNION ALL SELECT 'actual ' || id FROM actual_progress WHERE progress_date >= DATE '2027-01-18'
            """);
        var mismatched = await QueryAsync("""
            SELECT customer_cif FROM work WHERE customer_cif IS NOT NULL GROUP BY customer_cif HAVING count(DISTINCT customer_name) > 1
            UNION ALL
            SELECT c.customer_cif FROM campaign_customer c JOIN work w ON w.id = c.work_id JOIN business_campaign b ON b.id = c.business_campaign_id
            WHERE w.customer_cif <> c.customer_cif
               OR (b.status = 'RUNNING' AND (c.contact_status = 'NOT_CONTACTED') <> (w.status = 'NEW'))
               OR (b.status = 'COMPLETED' AND (c.contact_status = 'CLOSED') = (w.status = 'CANCELLED'))
            """);
        var multiProductCustomers = await QueryAsync(
            "SELECT count(*)::text FROM (SELECT customer_cif FROM work WHERE customer_cif IS NOT NULL GROUP BY 1 HAVING count(*) > 1) x");

        Assert.Empty(future);
        Assert.Empty(mismatched);
        Assert.True(int.Parse(multiProductCustomers[0], System.Globalization.CultureInfo.InvariantCulture) > 0);
    }

    [PostgresFact]
    public async Task TheCampaignsHaveTargetsUnassignedCustomersAndTheVerifiedResultsOfTheirQuarter()
    {
        // Campaign|target|customers|unassigned|closed. The attached results and the credited CIF openings are the only CLOSED
        // customers here: the leads of January 2027 are closed by the demo-month step, which this fixture does not run.
        var campaigns = await QueryAsync("""
            SELECT b.code || '|' || trim_scale(b.target_value) || '|' || count(c.id) || '|' || count(c.id) FILTER (WHERE c.assignee_employee_id IS NULL)
                   || '|' || count(c.id) FILTER (WHERE c.contact_status = 'CLOSED')
            FROM business_campaign b LEFT JOIN campaign_customer c ON c.business_campaign_id = b.id
            WHERE b.target_value IS NOT NULL GROUP BY b.code, b.target_value ORDER BY b.code
            """);
        var wrong = await QueryAsync("""
            SELECT 'attached ' || w.code FROM campaign_customer c
            JOIN business_campaign b ON b.id = c.business_campaign_id AND b.code LIKE '%2026Q4'
            JOIN work w ON w.id = c.work_id
            WHERE c.contact_status = 'CLOSED' AND b.code NOT IN ('CMP-HN-TS-2026Q4', 'CMP-HN-HD-2026Q4')
              AND (w.status NOT IN ('VERIFIED', 'DONE') OR w.business_campaign_id <> b.id OR w.assignee_employee_id <> c.assignee_employee_id
                   OR NOT EXISTS (SELECT 1 FROM participant p WHERE p.business_campaign_id = b.id AND p.employee_id = w.assignee_employee_id)
                   OR NOT EXISTS (SELECT 1 FROM campaign_work_type t WHERE t.business_campaign_id = b.id AND t.work_type_id = w.work_type_id))
            -- Trụ sở and Hàng Đậu are measured by KPI_NEW_CUST: each CLOSED customer is a credit of its RM, and the account
            -- opening linked to it stays outside the campaign.
            UNION ALL SELECT 'credited ' || c.customer_cif FROM campaign_customer c
            JOIN business_campaign b ON b.id = c.business_campaign_id AND b.code IN ('CMP-HN-TS-2026Q4', 'CMP-HN-HD-2026Q4')
            JOIN work w ON w.id = c.work_id
            WHERE c.contact_status = 'CLOSED'
              AND (w.status NOT IN ('VERIFIED', 'DONE') OR w.business_campaign_id IS NOT NULL OR w.assignee_employee_id <> c.assignee_employee_id
                   OR NOT EXISTS (SELECT 1 FROM customer u JOIN customer_kpi_credit k ON k.customer_id = u.id AND k.status = 'RECORDED'
                                  WHERE u.cif = c.customer_cif AND k.employee_id = c.assignee_employee_id
                                    AND k.progress_date BETWEEN b.start_date AND b.end_date
                                    AND k.progress_date >= (c.assigned_at AT TIME ZONE 'Asia/Ho_Chi_Minh')::date))
            UNION ALL SELECT 'unassigned ' || c.id FROM campaign_customer c
            WHERE c.assignee_employee_id IS NULL AND (c.work_id IS NOT NULL OR c.assigned_at IS NOT NULL OR c.contact_status <> 'NOT_CONTACTED')
            -- An unsuccessful customer has a reason, a cancelled Work with one entry for it, and no credit; every campaign with a
            -- target has some.
            UNION ALL SELECT 'lost ' || c.id FROM campaign_customer c JOIN work w ON w.id = c.work_id
            WHERE c.contact_status = 'LOST'
              AND (c.lost_reason IS NULL OR (c.lost_reason = 'OTHER' AND c.lost_note IS NULL) OR w.status <> 'CANCELLED'
                   OR (c.lost_reason = 'UNREACHABLE') = c.call_answered
                   OR 1 <> (SELECT count(*) FROM work_activity a WHERE a.work_id = w.id AND a.message LIKE 'Hủy công việc%')
                   OR EXISTS (SELECT 1 FROM customer u JOIN customer_kpi_credit k ON k.customer_id = u.id WHERE u.cif = c.customer_cif))
            UNION ALL SELECT 'unanswered without a missed call ' || id FROM campaign_customer WHERE NOT call_answered AND missed_call_count = 0
            UNION ALL SELECT 'reason without lost ' || id FROM campaign_customer WHERE contact_status <> 'LOST' AND lost_reason IS NOT NULL
            UNION ALL SELECT 'no lost ' || b.code FROM business_campaign b WHERE b.target_value IS NOT NULL AND b.code LIKE 'CMP-HN-%'
              AND NOT EXISTS (SELECT 1 FROM campaign_customer c WHERE c.business_campaign_id = b.id AND c.contact_status = 'LOST')
            UNION ALL SELECT 'still running ' || code FROM business_campaign WHERE status = 'RUNNING' AND end_date < DATE '2027-01-18'
            """);

        Assert.Equal(
            ["CMP-HN-CB-2026Q4|320|955|0|282", "CMP-HN-CB-2027Q1|40|652|565|0", "CMP-HN-CL-2026Q4|5200000000|226|0|37",
             "CMP-HN-CL-2027Q1|600000000|55|33|0", "CMP-HN-HD-2026Q4|150|376|0|129", "CMP-HN-HD-2027Q1|40|74|38|0",
             "CMP-HN-TS-2026Q4|320|925|0|199", "CMP-HN-TS-2027Q1|60|706|610|0"],
            campaigns);
        Assert.Empty(wrong);
    }

    [PostgresFact]
    public async Task ThePlanOfTheNextQuarterLacksItsTargetAndAReseedKeepsAnEdit()
    {
        // Code|dates|creator|product|participants|participants without a personal target for its KPI in the quarter.
        const string plan = """
            SELECT concat_ws('|', b.code, b.start_date, b.end_date, m.employee_code, (SELECT string_agg(w.code, ',') FROM campaign_work_type t JOIN work_type w ON w.id = t.work_type_id
                       WHERE t.business_campaign_id = b.id), count(p.id), string_agg(e.employee_code, ',') FILTER (WHERE NOT EXISTS (
                       SELECT 1 FROM target_assignment t JOIN kpi_definition k ON k.id = t.kpi_definition_id AND k.code = 'KPI_TERM_DEP'
                       JOIN evaluation_period ep ON ep.id = t.evaluation_period_id AND ep.start_date <= b.end_date AND ep.end_date >= b.start_date
                       WHERE t.employee_id = e.id AND t.status = 'ACTIVE')), b.target_value)
            FROM business_campaign b JOIN employee m ON m.id = b.created_by JOIN participant p ON p.business_campaign_id = b.id JOIN employee e ON e.id = p.employee_id
            WHERE b.status = 'PLANNED' GROUP BY b.id, m.employee_code
            """;
        Assert.Equal(["CMP-HN-TS-2027Q2-TG|2027-04-05|2027-06-30|NV011|WT_TERM_DEPOSIT|13|NV011"], await QueryAsync(plan));

        await using var scope = fixture.Provider!.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        await db.Database.ExecuteSqlRawAsync("""
            UPDATE business_campaign SET target_value = 5000000000, start_date = '2027-04-12' WHERE status = 'PLANNED';
            DELETE FROM participant p USING employee e WHERE e.id = p.employee_id AND e.employee_code = 'NV011';
            """);
        await scope.ServiceProvider.GetRequiredService<DatabaseSeeder>().SeedAsync("demo-password-hash");
        Assert.Equal(["CMP-HN-TS-2027Q2-TG|2027-04-12|2027-06-30|NV011|WT_TERM_DEPOSIT|12|5000000000.0000"], await QueryAsync(plan));

        // The other tests of this fixture list the campaigns with a target.
        await db.Database.ExecuteSqlRawAsync("UPDATE business_campaign SET target_value = NULL WHERE status = 'PLANNED'");
    }

    [PostgresFact]
    public async Task PostSeedApprovesProfileBThroughTheWorkflowAndAReseedKeepsIt()
    {
        // Z02 (5E): PostSeed submits Profile B (NV013) and the branch manager approves it (NV001) through
        // EvaluationProfileService on 20/12/2026 09:00, before 2027; approving it ends A 2026 as INACTIVE. Then, as in
        // P2R-01 scenario B, the operational seed and the PostSeed approval run again and change nothing. P3D-10: weights
        // changed after the seed (a swap of two siblings, still 100) are not reset by it.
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
        const string swap = """
            UPDATE evaluation_profile_item SET weight_percent = 13 - weight_percent
            WHERE id IN (md5('master-spec-profile-b:KPI_CASA')::uuid, md5('master-spec-profile-b:KPI_AUTO_SAVING')::uuid)
            """;
        await using var connection = new NpgsqlConnection(fixture.ConnectionString);
        await connection.OpenAsync();
        var casaItem = await ScalarAsync(connection, "SELECT md5('master-spec-profile-b:KPI_CASA')::uuid::text");
        var approved = await ScalarAsync(connection, profiles);
        Assert.Equal(
            "EP-SALES|1|INACTIVE|2026-01-01|2026-12-31|2025-12-20 09:00;"
            + "EP-SALES|2|ACTIVE|2027-01-01|2027-12-31|2026-12-20 09:00;"
            + "EP-SALES-YEARKPI|1|INACTIVE|2025-01-01|2025-12-31|2024-12-20 09:00",
            approved);

        await ExecuteAsync(connection, swap);
        try
        {
            var weightsBefore = await ScalarAsync(connection, weights);
            Assert.Contains(casaItem + "=6", weightsBefore);
            await using (var scope = fixture.Provider!.CreateAsyncScope())
            {
                await scope.ServiceProvider.GetRequiredService<DatabaseSeeder>().SeedAsync("demo-password-hash");
            }

            await using (var postSeed = G54.DbMigrator.PostSeed.PostSeedHost.Build(
                fixture.ConnectionString, new SeedDataOptions(false), services => services.UseFixtureEfServices()))
            {
                Assert.False(await postSeed.GetRequiredService<G54.DbMigrator.PostSeed.PostSeedRunner>().ApproveProfileBAsync());
            }

            Assert.Equal(approved, await ScalarAsync(connection, profiles));
            Assert.Equal(weightsBefore, await ScalarAsync(connection, weights));
        }
        finally
        {
            await ExecuteAsync(connection, swap);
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

    [PostgresFact]
    public async Task TheHireDateCheckFindsAnInjectedRecordBeforeTheHireDate()
    {
        // T20: no Actual or Work of a CN-HN employee before the hire date; a Work injected one day before it is found,
        // then rolled back.
        const string beforeHire = """
            SELECT ((SELECT count(*) FROM actual_progress a
                     JOIN target_assignment t ON t.id = a.target_assignment_id
                     JOIN employee e ON e.id = t.employee_id JOIN department d ON d.id = e.department_id
                     WHERE d.code LIKE 'CN-HN%' AND a.progress_date < e.hire_date)
                  + (SELECT count(*) FROM work w
                     JOIN employee e ON e.id = w.assignee_employee_id JOIN department d ON d.id = e.department_id
                     WHERE d.code LIKE 'CN-HN%' AND w.planned_start_date < e.hire_date))::text
            """;
        await using var connection = new NpgsqlConnection(fixture.ConnectionString);
        await connection.OpenAsync();
        Assert.Equal("0", await ScalarAsync(connection, beforeHire));

        await using var transaction = await connection.BeginTransactionAsync();
        await using (var inject = new NpgsqlCommand("""
            INSERT INTO work (id, work_type_id, assignee_employee_id, created_by, code, title,
                              planned_start_date, planned_end_date, status, assigned_at, updated_at)
            SELECT gen_random_uuid(), w.work_type_id, w.assignee_employee_id, w.created_by, 'T20-' || w.code, w.title,
                   e.hire_date - 1, e.hire_date, 'NEW', now(), now()
            FROM work w JOIN employee e ON e.id = w.assignee_employee_id AND e.employee_code = 'NV047-SO'
            ORDER BY w.id LIMIT 1
            """, connection, transaction))
        {
            Assert.Equal(1, await inject.ExecuteNonQueryAsync());
        }

        Assert.Equal("1", await ScalarAsync(connection, transaction, beforeHire));
        await transaction.RollbackAsync();
        Assert.Equal("0", await ScalarAsync(connection, beforeHire));
    }

    [PostgresFact]
    public async Task AFailingSeedFileLeavesNoPartialWrite()
    {
        // T28 (SQL step): the seed files run in one transaction. File 04 restores a notification early; File 07 then
        // fails on purpose, so the notification must still be missing. Without the failure the rerun restores it.
        // The post-seed service step belongs to DbMigrator and is not covered here.
        const string notification = "SELECT count(*)::text FROM notification WHERE id = '5eed0000-0000-0000-0050-000000000001'";
        await using var connection = new NpgsqlConnection(fixture.ConnectionString);
        await connection.OpenAsync();
        Assert.Equal("1", await ScalarAsync(connection, notification));
        await using (var arrange = new NpgsqlCommand("""
            DELETE FROM notification WHERE id = '5eed0000-0000-0000-0050-000000000001';
            CREATE FUNCTION t28_fail() RETURNS trigger LANGUAGE plpgsql AS $$
            BEGIN RAISE EXCEPTION 'T28 injected failure'; END $$;
            CREATE TRIGGER t28_fail BEFORE INSERT ON service_rating FOR EACH STATEMENT EXECUTE FUNCTION t28_fail();
            """, connection))
        {
            await arrange.ExecuteNonQueryAsync();
        }

        try
        {
            await using (var scope = fixture.Provider!.CreateAsyncScope())
            {
                var failure = await Assert.ThrowsAsync<PostgresException>(
                    () => scope.ServiceProvider.GetRequiredService<DatabaseSeeder>().SeedAsync("demo-password-hash"));
                Assert.Contains("T28 injected failure", failure.MessageText, StringComparison.Ordinal);
            }

            Assert.Equal("0", await ScalarAsync(connection, notification));
        }
        finally
        {
            await using var cleanup = new NpgsqlCommand(
                "DROP TRIGGER t28_fail ON service_rating; DROP FUNCTION t28_fail();", connection);
            await cleanup.ExecuteNonQueryAsync();
        }

        await using (var scope = fixture.Provider!.CreateAsyncScope())
        {
            await scope.ServiceProvider.GetRequiredService<DatabaseSeeder>().SeedAsync("demo-password-hash");
        }

        Assert.Equal("1", await ScalarAsync(connection, notification));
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

    /// <summary>
    /// TC-S01: NV032's 2026-10 score rebuilt from the raw rows with a query of its own (targets, VALID Actual, the verified
    /// result items behind them, the multipliers, the ratings and the risk events), never from a stored or computed score.
    /// One row per Profile A KPI: code|status|target|actual|denominator|points|base multiplier|achievement raw|applied|score.
    /// </summary>
    internal const string Nv032HandCalculationSql = """
        WITH emp AS (SELECT id, department_id, job_position_id FROM employee WHERE employee_code = 'NV032'),
        per AS (SELECT id, start_date, end_date, status FROM evaluation_period WHERE code = '2026-10' AND period_type = 'MONTH'),
        prof AS (
            SELECT p.id FROM evaluation_profile p, emp, per
            WHERE p.job_position_id = emp.job_position_id AND p.status IN ('ACTIVE', 'INACTIVE') AND p.approved_at IS NOT NULL
              AND p.effective_from <= per.start_date AND (p.effective_to IS NULL OR p.effective_to >= per.end_date)
            ORDER BY p.effective_from DESC, p.version DESC LIMIT 1),
        std AS (SELECT COALESCE((SELECT value::numeric FROM system_parameters WHERE key = 'evalStandardKpiPoints'), 100) AS points),
        leaf AS (
            SELECT root.id AS group_id, root.weight_percent AS group_weight, root.display_order AS group_order, i.weight_percent AS weight,
                   i.display_order, k.id AS kpi_id, k.code, k.aggregation_type::text AS agg, k.direction::text AS direction, k.unit,
                   k.data_source::text AS data_source, k.allow_incentive, k.max_achievement_percent, k.baseline_value,
                   COALESCE(k.standard_points, std.points) AS standard_points, k.points_per_unit, k.unit_size
            FROM evaluation_profile_item i
            JOIN evaluation_profile_item root ON root.id = i.parent_item_id AND root.parent_item_id IS NULL
            JOIN kpi_definition k ON k.id = i.kpi_definition_id
            LEFT JOIN evaluation_period last_period ON last_period.id = k.effective_to_period_id
            CROSS JOIN std CROSS JOIN per
            WHERE i.evaluation_profile_id = (SELECT id FROM prof)
              AND (k.status = 'ACTIVE' OR (k.status = 'INACTIVE' AND last_period.end_date >= per.end_date))),
        target AS (
            SELECT t.kpi_definition_id, t.target_value FROM target_assignment t, emp, per
            WHERE t.employee_id = emp.id AND t.evaluation_period_id = per.id AND t.status = 'ACTIVE'
              AND t.effective_from <= per.start_date AND (t.effective_to IS NULL OR t.effective_to >= per.end_date)),
        progress AS (
            SELECT t.kpi_definition_id, a.id, a.value, a.denominator,
                   COALESCE((SELECT sum(w.raw_value) FROM work_result_item w JOIN verified_work_result r ON r.id = w.verified_work_result_id
                             WHERE w.actual_progress_id = a.id AND r.status = 'VALID'), 0) AS recorded_amount,
                   COALESCE((SELECT sum(w.value) FROM work_result_item w JOIN verified_work_result r ON r.id = w.verified_work_result_id
                             WHERE w.actual_progress_id = a.id AND r.status = 'VALID'), 0) AS recorded_points
            FROM actual_progress a JOIN target_assignment t ON t.id = a.target_assignment_id, emp, per
            WHERE t.employee_id = emp.id AND a.status = 'VALID' AND a.progress_date BETWEEN per.start_date AND per.end_date),
        cif AS (
            SELECT p.kpi_definition_id, p.id AS progress_id, w.raw_value, upper(trim(COALESCE(sw.customer_cif, tw.customer_cif))) AS cif
            FROM progress p
            JOIN work_result_item w ON w.actual_progress_id = p.id
            JOIN verified_work_result r ON r.id = w.verified_work_result_id AND r.status = 'VALID'
            LEFT JOIN verification v ON v.id = r.verification_id
            LEFT JOIN result_submission s ON s.id = v.result_submission_id
            LEFT JOIN work sw ON sw.id = s.work_id
            LEFT JOIN work_transaction wt ON wt.id = r.work_transaction_id
            LEFT JOIN work tw ON tw.id = wt.work_id),
        mult AS (
            SELECT l.kpi_id, COALESCE(min(l.points_per_unit * m.multiplier / l.unit_size)
                       FILTER (WHERE m.effective_from <= GREATEST(per.start_date, f.first_from)), l.points_per_unit / l.unit_size) AS base
            FROM leaf l CROSS JOIN per
            LEFT JOIN work_type_kpi m ON m.kpi_definition_id = l.kpi_id AND m.multiplier > 0
                 AND m.effective_from <= per.end_date AND (m.effective_to IS NULL OR m.effective_to >= per.start_date)
            LEFT JOIN LATERAL (SELECT CASE WHEN bool_or(x.effective_from <= per.start_date) THEN per.start_date ELSE min(x.effective_from) END AS first_from
                               FROM work_type_kpi x WHERE x.kpi_definition_id = l.kpi_id AND x.multiplier > 0
                                 AND x.effective_from <= per.end_date AND (x.effective_to IS NULL OR x.effective_to >= per.start_date)) f ON true
            GROUP BY l.kpi_id, l.points_per_unit, l.unit_size),
        branch_source AS (
            SELECT DISTINCT t.kpi_definition_id FROM actual_progress a JOIN target_assignment t ON t.id = a.target_assignment_id
            LEFT JOIN employee e ON e.id = t.employee_id
            JOIN department d ON d.id = COALESCE(e.department_id, t.department_id), per
            WHERE a.status = 'VALID' AND a.progress_date BETWEEN per.start_date AND per.end_date
              AND (d.code = 'CN-HN' OR d.code LIKE 'CN-HN-%')),
        ratings AS (
            SELECT sum(r.score)::numeric AS total, count(*)::numeric AS n, count(*) FILTER (WHERE r.score = 1)::numeric AS one_star
            FROM service_rating r, emp, per
            WHERE r.employee_id = emp.id AND r.rating_date BETWEEN per.start_date AND per.end_date),
        actual AS (
            SELECT l.*, t.target_value, m.base,
                   (SELECT count(*) FROM progress p WHERE p.kpi_definition_id = l.kpi_id) AS row_count,
                   -- Matrix SA17: 100 x 1-star ratings / ratings; SA16: stars / ratings; SA07: unreversed CIF credits.
                   -- AVG Actuals round to 4 digits, banker's (PERFORMANCE_EVALUATION_CONTRACT.md line 58); Postgres round()
                   -- rounds half away from zero, which differs only on an exact half (not hit by NV032 2026-10).
                   CASE WHEN l.code = 'KPI_1STAR_RATE'
                        THEN (SELECT CASE WHEN n > 0 THEN round(100 * one_star / n, 4) END FROM ratings)
                        WHEN l.data_source = 'SERVICE_RATING' AND l.agg = 'AVG'
                        THEN (SELECT CASE WHEN n > 0 THEN round(total / n, 4) END FROM ratings)
                        WHEN l.code = 'KPI_NEW_CUST'
                        THEN (SELECT count(DISTINCT c.customer_id) FROM customer_kpi_credit c JOIN target_assignment t ON t.id = c.target_assignment_id
                              WHERE c.employee_id = emp.id AND t.kpi_definition_id = l.kpi_id AND c.status = 'RECORDED'
                                AND c.progress_date BETWEEN per.start_date AND per.end_date)
                        WHEN l.code IN ('KPI_EBANK_ACTIVE', 'KPI_AUTO_SAVING') AND EXISTS (SELECT 1 FROM progress p WHERE p.kpi_definition_id = l.kpi_id)
                        THEN (SELECT count(DISTINCT c.cif) FROM cif c WHERE c.kpi_definition_id = l.kpi_id AND c.raw_value > 0 AND c.cif <> '')
                        -- Matrix source W: the verified Work items behind the RM's progress rows, not the stored value.
                        WHEN l.code IN ('KPI_CASA', 'KPI_TERM_DEP', 'KPI_ACC_OPEN', 'KPI_CARD_CREDIT', 'KPI_CARD_DEBIT', 'KPI_QR',
                                        'KPI_INSURANCE', 'KPI_INSURANCE_CNT', 'KPI_FX_FEE', 'KPI_LOAN_DISB')
                        THEN (SELECT COALESCE(sum(p.recorded_amount),
                                              CASE WHEN EXISTS (SELECT 1 FROM branch_source b WHERE b.kpi_definition_id = l.kpi_id) THEN 0 END)
                              FROM progress p WHERE p.kpi_definition_id = l.kpi_id)
                        WHEN l.agg = 'SUM' THEN (SELECT COALESCE(sum(p.value), CASE WHEN EXISTS (SELECT 1 FROM branch_source b WHERE b.kpi_definition_id = l.kpi_id) THEN 0 END)
                                                 FROM progress p WHERE p.kpi_definition_id = l.kpi_id)
                        WHEN l.agg = 'AVG' THEN (SELECT round(sum(p.value) / NULLIF(sum(COALESCE(p.denominator, 1)), 0), 4) FROM progress p WHERE p.kpi_definition_id = l.kpi_id)
                        WHEN l.agg = 'RATIO' THEN (SELECT sum(p.value) FROM progress p WHERE p.kpi_definition_id = l.kpi_id) END AS actual,
                   CASE WHEN l.agg = 'RATIO' THEN (SELECT NULLIF(sum(p.denominator), 0) FROM progress p WHERE p.kpi_definition_id = l.kpi_id) END AS denominator,
                   (SELECT sum(p.value) FROM progress p WHERE p.kpi_definition_id = l.kpi_id) AS recorded,
                   (SELECT sum(p.recorded_points + (p.value - p.recorded_amount) * m.base) FROM progress p WHERE p.kpi_definition_id = l.kpi_id) AS points
            FROM leaf l LEFT JOIN target t ON t.kpi_definition_id = l.kpi_id JOIN mult m ON m.kpi_id = l.kpi_id CROSS JOIN emp CROSS JOIN per),
        status AS (
            SELECT a.*,
                   CASE WHEN a.target_value IS NULL AND a.baseline_value IS NULL THEN 'MISSING_TARGET'
                        WHEN a.target_value <= 0 AND a.direction <> 'LOWER_BETTER' THEN 'NOT_APPLICABLE'
                        WHEN a.actual IS NULL THEN CASE WHEN a.agg IN ('AVG', 'RATIO') THEN 'NO_SAMPLE' ELSE 'MISSING_SOURCE' END
                        ELSE 'SCORED' END AS status,
                   CASE WHEN a.agg = 'RATIO' THEN a.actual / a.denominator * CASE WHEN trim(a.unit) = '%' THEN 100 ELSE 1 END ELSE a.actual END AS resolved,
                   CASE WHEN a.agg = 'SUM' THEN COALESCE(a.points, 0)
                        ELSE a.actual END AS weighted_raw
            FROM actual a),
        scored AS (
            SELECT s.*,
                   CASE WHEN s.code IN ('KPI_EBANK_ACTIVE', 'KPI_AUTO_SAVING') AND s.recorded > 0 THEN s.actual * s.points / s.recorded
                        ELSE s.weighted_raw END AS weighted,
                   COALESCE(s.target_value, s.baseline_value) AS threshold,
                   s.allow_incentive AND s.agg = 'SUM' AND s.direction = 'HIGHER_BETTER' AS scores_points,
                   CASE WHEN s.max_achievement_percent IS NOT NULL THEN s.max_achievement_percent WHEN s.allow_incentive THEN NULL ELSE 100 END AS cap
            FROM status s),
        achieved AS (
            SELECT c.*,
                   CASE WHEN c.status <> 'SCORED' THEN NULL
                        WHEN c.scores_points AND c.threshold * c.base > 0 THEN c.weighted / (c.threshold * c.base) * 100
                        WHEN c.direction = 'HIGHER_BETTER' THEN c.resolved / c.threshold * 100
                        WHEN c.direction = 'LOWER_BETTER' THEN CASE WHEN c.resolved <= c.threshold THEN 100 ELSE c.threshold / c.resolved * 100 END
                        ELSE 100 - abs(c.resolved - c.threshold) / abs(c.threshold) * 100 END AS raw_percent
            FROM scored c)
        -- concat_ws drops NULL arguments, so every nullable column is written as '' to keep the positions.
        SELECT concat_ws('|', a.code, a.status, COALESCE(trim_scale(a.target_value)::text, ''), COALESCE(trim_scale(round(a.actual, 4))::text, ''),
                         COALESCE(trim_scale(a.denominator)::text, ''), COALESCE(trim_scale(round(a.weighted, 4))::text, ''),
                         COALESCE(trim_scale(round(a.base, 6))::text, ''), COALESCE(trim_scale(round(a.raw_percent, 4))::text, ''),
                         COALESCE(trim_scale(round(GREATEST(0, LEAST(a.raw_percent, COALESCE(a.cap, a.raw_percent))), 4))::text, ''),
                         COALESCE(trim_scale(round(a.standard_points * GREATEST(0, LEAST(a.raw_percent, COALESCE(a.cap, a.raw_percent))) / 100, 4))::text, ''),
                         a.group_weight, a.weight)
        FROM achieved a
        ORDER BY a.group_order, a.display_order
        """;

    [PostgresFact]
    public async Task TcS01Nv032OctoberMatchesAHandCalculationFromTheRawRows()
    {
        var hand = (await QueryAsync(Nv032HandCalculationSql)).Select(row => row.Split('|')).ToList();
        Assert.Equal(22, hand.Count);

        await using var postSeed = G54.DbMigrator.PostSeed.PostSeedHost.Build(fixture.ConnectionString, new SeedDataOptions(), services => services.UseFixtureEfServices());
        await using var scope = postSeed.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var employee = await db.Employees.AsNoTracking().SingleAsync(e => e.EmployeeCode == "NV032");
        var period = await db.EvaluationPeriods.AsNoTracking().SingleAsync(p => p.Code == "2026-10");
        var profile = await db.EvaluationProfiles.AsNoTracking()
            .Include(p => p.EvaluationProfileItems).ThenInclude(i => i.KpiDefinition).ThenInclude(k => k!.KpiGroup)
            .SingleAsync(p => p.Code == "EP-SALES" && p.Version == 1);
        var result = (await scope.ServiceProvider.GetRequiredService<IPerformanceScoreCalculator>().CalculateAsync(
            [new PerformanceScoreSubject(employee.Id, employee.DepartmentId, profile, new Dictionary<Guid, G54.BLL.Dtos.Evaluation.QualitativeScoreInputDto>())],
            period))[employee.Id];

        // Per KPI: the status and the score of the service equal the hand calculation.
        var service = result.Groups.SelectMany(g => g.Kpis)
            .Select(k => $"{k.Code}|{k.Status.ToEnumString()}|{Trim(k.ComponentScore)}").ToList();
        if (Environment.GetEnvironmentVariable("G54_SEED_MEASURE_OUT") is { Length: > 0 } outPath)
        {
            await File.WriteAllLinesAsync(Path.ChangeExtension(outPath, ".nv032.txt"),
                ["code|status|target|actual|den|weighted|base|raw|applied|score|group_weight|weight", .. hand.Select(h => string.Join('|', h)),
                 "", "service: code|status|score", .. service, "", FormattableString.Invariant($"service total {result.TotalScore}")]);
        }

        Assert.Equal(hand.Select(h => $"{h[0]}|{h[1]}|{h[9]}").ToList(), service);

        // Groups: mean of the scored KPI scores weighted by their weight, N/A left out; total: groups by their weight.
        decimal? Mean(IEnumerable<string[]> rows)
        {
            var scored = rows.Where(r => r[9].Length > 0).ToList();
            var weight = scored.Sum(r => decimal.Parse(r[11], System.Globalization.CultureInfo.InvariantCulture));
            return weight == 0 ? null : Math.Round(scored.Sum(r => decimal.Parse(r[9], System.Globalization.CultureInfo.InvariantCulture)
                * decimal.Parse(r[11], System.Globalization.CultureInfo.InvariantCulture)) / weight, 4, MidpointRounding.ToEven);
        }

        var groups = hand.GroupBy(h => h[10]).Select(g => (Weight: decimal.Parse(g.Key, System.Globalization.CultureInfo.InvariantCulture), Score: Mean(g))).ToList();
        Assert.Equal(groups.Select(g => g.Score).ToList(), result.Groups.Select(g => g.Score).ToList());
        var penalty = decimal.Parse((await QueryAsync("""
            SELECT COALESCE(sum(COALESCE(r.confirmed_penalty, r.penalty_points)), 0)::text FROM risk_event r
            JOIN employee e ON e.id = r.employee_id AND e.employee_code = 'NV032'
            WHERE r.status IN ('CONFIRMED', 'RESOLVED') AND r.reversed_at IS NULL
              AND (r.occurred_at AT TIME ZONE 'Asia/Ho_Chi_Minh')::date BETWEEN DATE '2026-10-01' AND DATE '2026-10-31'
            """))[0], System.Globalization.CultureInfo.InvariantCulture);
        var total = Math.Round(Math.Max(0m, Math.Round(groups.Sum(g => g.Score!.Value * g.Weight / 100m), 4, MidpointRounding.ToEven) - penalty), 4, MidpointRounding.ToEven);
        Assert.Equal(total, result.TotalScore);

        static string Trim(decimal? value) => value is { } v ? (v / 1.0000000000000000000000000000m).ToString(System.Globalization.CultureInfo.InvariantCulture) : string.Empty;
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

    private static async Task ExecuteAsync(NpgsqlConnection connection, string sql)
    {
        await using var command = new NpgsqlCommand(sql, connection);
        await command.ExecuteNonQueryAsync();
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
/// Acceptance mode (SeedData__AcceptanceFixtures=true): the fixture of Acceptance/01_dashboard.sql is rebuilt for the
/// month that contains CURRENT_DATE. Simulates the move from 12/2026 to 01/2027 by running DatabaseSeeder's cleanup and the
/// fixture with CURRENT_DATE fixed to 18/01/2027, in a transaction that is rolled back.
/// </summary>
[Trait("CiPart", "Seed")]
public sealed class AcceptanceFixtureSeedPostgresTests(DemoSeedDatabaseFixture fixture) : IClassFixture<DemoSeedDatabaseFixture>
{
    private const string CleanupScript = "G54.DAL.Scripts.Acceptance.00_remove_acceptance_fixtures.sql";
    private const string FixtureScript = "G54.DAL.Scripts.Acceptance.01_dashboard.sql";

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
