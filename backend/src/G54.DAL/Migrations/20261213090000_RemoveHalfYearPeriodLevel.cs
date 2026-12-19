using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace G54.DAL.Migrations;

/// <summary>
/// Drops the HALF_YEAR level from the period tree: a quarter now sits directly under its year
/// (YEAR -> QUARTER -> MONTH -> DAY). Existing quarters are re-parented to their year, every reference to a half-year
/// period moves to its year, and the half-year rows are deleted. The enum label stays (PostgreSQL cannot drop it) but the
/// trigger rejects new HALF_YEAR rows.
/// </summary>
[DbContext(typeof(AppDbContext))]
[Migration("20261213090000_RemoveHalfYearPeriodLevel")]
public sealed class RemoveHalfYearPeriodLevel : Migration
{
    private const string FunctionHead = """
        CREATE OR REPLACE FUNCTION validate_evaluation_period()
        RETURNS TRIGGER LANGUAGE plpgsql AS $$
        DECLARE
            p evaluation_period%ROWTYPE;
        BEGIN
            IF NEW.period_type = 'YEAR' THEN
                IF NEW.parent_period_id IS NOT NULL THEN
                    RAISE EXCEPTION 'YEAR period cannot have a parent';
                END IF;
                RETURN NEW;
            END IF;

            IF NEW.parent_period_id IS NULL THEN
                RAISE EXCEPTION 'Non-YEAR evaluation period must have a parent';
            END IF;

            SELECT * INTO p FROM evaluation_period WHERE id = NEW.parent_period_id;
            IF NOT FOUND THEN
                RAISE EXCEPTION 'Parent evaluation period % not found', NEW.parent_period_id;
            END IF;

        """;

    private const string FunctionTail = """
            ELSIF NEW.period_type = 'MONTH' AND p.period_type <> 'QUARTER' THEN
                RAISE EXCEPTION 'MONTH must be directly under QUARTER';
            ELSIF NEW.period_type = 'DAY' AND p.period_type <> 'MONTH' THEN
                RAISE EXCEPTION 'DAY must be directly under MONTH';
            END IF;

            IF NEW.start_date < p.start_date OR NEW.end_date > p.end_date THEN
                RAISE EXCEPTION 'Child period dates must be contained within parent period';
            END IF;

            RETURN NEW;
        END;
        $$;
        """;

    protected override void Up(MigrationBuilder migrationBuilder) => migrationBuilder.Sql(FunctionHead + """
            IF NEW.period_type = 'HALF_YEAR' THEN
                RAISE EXCEPTION 'HALF_YEAR periods are no longer used';
            ELSIF NEW.period_type = 'QUARTER' AND p.period_type <> 'YEAR' THEN
                RAISE EXCEPTION 'QUARTER must be directly under YEAR';

        """ + FunctionTail + """

        CREATE TEMP TABLE half_year_map ON COMMIT DROP AS
        SELECT id AS half_id, parent_period_id AS year_id
        FROM evaluation_period
        WHERE period_type = 'HALF_YEAR';

        UPDATE evaluation_period e SET parent_period_id = m.year_id
        FROM half_year_map m WHERE e.parent_period_id = m.half_id;

        UPDATE target_assignment t SET evaluation_period_id = m.year_id
        FROM half_year_map m WHERE t.evaluation_period_id = m.half_id;
        UPDATE performance_evaluation t SET evaluation_period_id = m.year_id
        FROM half_year_map m WHERE t.evaluation_period_id = m.half_id;
        UPDATE performance_contribution t SET evaluation_period_id = m.year_id
        FROM half_year_map m WHERE t.evaluation_period_id = m.half_id;
        UPDATE ranking_policy t SET evaluation_period_id = m.year_id
        FROM half_year_map m WHERE t.evaluation_period_id = m.half_id;
        DO $$
        BEGIN
            IF to_regclass('public.ranking_slot_quota') IS NOT NULL THEN
                UPDATE ranking_slot_quota t SET evaluation_period_id = m.year_id
                FROM half_year_map m WHERE t.evaluation_period_id = m.half_id;
            END IF;
        END $$;
        UPDATE kpi_definition t SET effective_from_period_id = m.year_id
        FROM half_year_map m WHERE t.effective_from_period_id = m.half_id;
        UPDATE kpi_definition t SET effective_to_period_id = m.year_id
        FROM half_year_map m WHERE t.effective_to_period_id = m.half_id;
        UPDATE result_submission t SET carried_over_to_period_id = m.year_id
        FROM half_year_map m WHERE t.carried_over_to_period_id = m.half_id;

        DELETE FROM evaluation_period e USING half_year_map m WHERE e.id = m.half_id;
        """);

    protected override void Down(MigrationBuilder migrationBuilder) => migrationBuilder.Sql(FunctionHead + """
            IF NEW.period_type = 'HALF_YEAR' AND p.period_type <> 'YEAR' THEN
                RAISE EXCEPTION 'HALF_YEAR must be directly under YEAR';
            ELSIF NEW.period_type = 'QUARTER' AND p.period_type NOT IN ('HALF_YEAR', 'YEAR') THEN
                RAISE EXCEPTION 'QUARTER must be directly under HALF_YEAR';

        """ + FunctionTail + """

        INSERT INTO evaluation_period (id, code, name, period_type, parent_period_id, start_date, end_date, status, updated_at)
        SELECT gen_random_uuid(), y.code || '-H' || h.n,
               CASE h.n WHEN 1 THEN '6 tháng đầu ' ELSE '6 tháng cuối ' END || y.code,
               'HALF_YEAR', y.id,
               CASE h.n WHEN 1 THEN y.start_date ELSE make_date(extract(year FROM y.start_date)::int, 7, 1) END,
               CASE h.n WHEN 1 THEN make_date(extract(year FROM y.start_date)::int, 6, 30) ELSE y.end_date END,
               y.status, NOW()
        FROM evaluation_period y CROSS JOIN (VALUES (1), (2)) AS h(n)
        WHERE y.period_type = 'YEAR'
          AND EXISTS (SELECT 1 FROM evaluation_period q WHERE q.parent_period_id = y.id AND q.period_type = 'QUARTER')
        ON CONFLICT (code) DO NOTHING;

        UPDATE evaluation_period q SET parent_period_id = h.id
        FROM evaluation_period h
        WHERE q.period_type = 'QUARTER' AND h.period_type = 'HALF_YEAR'
          AND h.parent_period_id = q.parent_period_id
          AND q.start_date >= h.start_date AND q.end_date <= h.end_date;

        """ + FunctionHead + """
            IF NEW.period_type = 'HALF_YEAR' AND p.period_type <> 'YEAR' THEN
                RAISE EXCEPTION 'HALF_YEAR must be directly under YEAR';
            ELSIF NEW.period_type = 'QUARTER' AND p.period_type <> 'HALF_YEAR' THEN
                RAISE EXCEPTION 'QUARTER must be directly under HALF_YEAR';

        """ + FunctionTail);
}
