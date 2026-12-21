using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace G54.DAL.Migrations;

/// <inheritdoc />
public partial class RenameBranchesAndRemoveUnusedTeams : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql("""
            UPDATE department
            SET name = 'Phố Cổ',
                updated_at = NOW()
            WHERE code = 'CN-HN' AND name = 'Chi nhánh Phố Cổ';

            UPDATE department
            SET name = 'Hoà Lạc',
                updated_at = NOW()
            WHERE code = 'CN-HL' AND name = 'Chi nhánh Hoà Lạc';

            UPDATE department
            SET name = 'Phòng Kinh doanh Phố Cổ',
                updated_at = NOW()
            WHERE code = 'CN-HN-TS' AND name = 'Điểm giao dịch Trụ sở';

            CREATE TEMP TABLE _retired_units (
                old_id uuid PRIMARY KEY,
                new_id uuid NOT NULL,
                is_pgd boolean NOT NULL
            ) ON COMMIT DROP;

            INSERT INTO _retired_units (old_id, new_id, is_pgd) VALUES
                ('5eed0000-0000-0000-0001-000000000004', '5eed0000-0000-0000-0001-000000000002', FALSE),
                ('5eed0000-0000-0000-0001-000000000005', '5eed0000-0000-0000-0001-000000000002', FALSE),
                ('5eed0000-0000-0000-0001-00000000000b', '5eed0000-0000-0000-0001-000000000002', FALSE),
                ('5eed0000-0000-0000-0001-00000000000c', '5eed0000-0000-0000-0001-000000000002', FALSE),
                ('5eed0000-0000-0000-0001-000000000009', '5eed0000-0000-0000-0001-000000000002', TRUE),
                ('5eed0000-0000-0000-0001-000000000008', '5eed0000-0000-0000-0001-000000000002', TRUE),
                ('5eed0000-0000-0000-0001-00000000000d', '5eed0000-0000-0000-0001-000000000002', TRUE),
                ('5eed0000-0000-0000-0001-000000000022', '5eed0000-0000-0000-0001-000000000021', TRUE);

            -- Reparent any non-retired child departments defensively.
            UPDATE department child
            SET parent_department_id = r.new_id,
                updated_at = NOW()
            FROM _retired_units r
            WHERE child.parent_department_id = r.old_id
              AND child.id NOT IN (SELECT old_id FROM _retired_units)
              AND EXISTS (SELECT 1 FROM department target WHERE target.id = r.new_id);

            -- Move employees BEFORE reparenting target_assignment so trg_validate_target_assignment
            -- (target_owner_matches) sees employee.department_id under the surviving department.
            UPDATE employee e
            SET department_id = r.new_id,
                updated_at = NOW()
            FROM _retired_units r
            WHERE e.department_id = r.old_id
              AND EXISTS (SELECT 1 FROM department target WHERE target.id = r.new_id);

            UPDATE performance_evaluation pe
            SET department_id = r.new_id,
                updated_at = NOW()
            FROM _retired_units r
            WHERE pe.department_id = r.old_id
              AND EXISTS (SELECT 1 FROM department target WHERE target.id = r.new_id);

            UPDATE business_campaign bc
            SET owner_department_id = r.new_id,
                updated_at = NOW()
            FROM _retired_units r
            WHERE bc.owner_department_id = r.old_id
              AND EXISTS (SELECT 1 FROM department target WHERE target.id = r.new_id);

            UPDATE target_change_log tcl
            SET department_id = r.new_id
            FROM _retired_units r
            WHERE tcl.department_id = r.old_id
              AND EXISTS (SELECT 1 FROM department target WHERE target.id = r.new_id);

            UPDATE employee_plan_draft epd
            SET department_id = r.new_id
            FROM _retired_units r
            WHERE epd.department_id = r.old_id
              AND EXISTS (SELECT 1 FROM department target WHERE target.id = r.new_id);

            UPDATE target_plan_version_employee_line tpvel
            SET department_id = r.new_id
            FROM _retired_units r
            WHERE tpvel.department_id = r.old_id
              AND EXISTS (SELECT 1 FROM department target WHERE target.id = r.new_id);

            DELETE FROM target_plan_version_department tpvd
            USING _retired_units r
            WHERE tpvd.department_id = r.old_id
              AND EXISTS (
                  SELECT 1 FROM target_plan_version_department existing
                  WHERE existing.version_id = tpvd.version_id
                    AND existing.department_id = r.new_id
              );

            UPDATE target_plan_version_department tpvd
            SET department_id = r.new_id
            FROM _retired_units r
            WHERE tpvd.department_id = r.old_id
              AND EXISTS (SELECT 1 FROM department target WHERE target.id = r.new_id);

            DELETE FROM target_plan_version_line tpvl
            USING _retired_units r
            WHERE tpvl.department_id = r.old_id
              AND EXISTS (
                  SELECT 1 FROM target_plan_version_line existing
                  WHERE existing.version_id = tpvl.version_id
                    AND existing.kpi_definition_id IS NOT DISTINCT FROM tpvl.kpi_definition_id
                    AND existing.department_id = r.new_id
                    AND existing.evaluation_period_id IS NOT DISTINCT FROM tpvl.evaluation_period_id
              );

            UPDATE target_plan_version_line tpvl
            SET department_id = r.new_id
            FROM _retired_units r
            WHERE tpvl.department_id = r.old_id
              AND EXISTS (SELECT 1 FROM department target WHERE target.id = r.new_id);

            -- Merge PGD SUM KPI targets (year and quarter rows) into CN-HN-TS / CN-HL-TS so the
            -- surviving department equals 100% of its branch and matches merged employee targets.
            WITH pgd_sums AS (
                SELECT r.new_id AS department_id,
                       ta.kpi_definition_id,
                       ta.evaluation_period_id,
                       ta.status,
                       ta.target_kind,
                       SUM(ta.target_value) AS extra_value
                FROM target_assignment ta
                JOIN _retired_units r ON r.old_id = ta.department_id AND r.is_pgd
                JOIN kpi_definition k ON k.id = ta.kpi_definition_id AND k.aggregation_type = 'SUM'
                GROUP BY r.new_id, ta.kpi_definition_id, ta.evaluation_period_id, ta.status, ta.target_kind
            )
            UPDATE target_assignment keep_ta
            SET target_value = keep_ta.target_value + ps.extra_value,
                updated_at = NOW()
            FROM pgd_sums ps
            WHERE keep_ta.department_id = ps.department_id
              AND keep_ta.kpi_definition_id = ps.kpi_definition_id
              AND keep_ta.evaluation_period_id = ps.evaluation_period_id
              AND keep_ta.status = ps.status
              AND keep_ta.target_kind = ps.target_kind;

            -- Reparent employee target assignments from any retired unit (TEAM or PGD) directly
            -- onto the matching target assignment of the surviving department (CN-HN-TS / CN-HL-TS).
            UPDATE target_assignment child
            SET parent_assignment_id = keep_ta.id,
                updated_at = NOW()
            FROM target_assignment old_ta
            JOIN _retired_units r ON r.old_id = old_ta.department_id
            JOIN target_assignment keep_ta
              ON keep_ta.department_id = r.new_id
             AND keep_ta.kpi_definition_id = old_ta.kpi_definition_id
             AND keep_ta.evaluation_period_id = old_ta.evaluation_period_id
             AND keep_ta.status = old_ta.status
             AND keep_ta.target_kind = old_ta.target_kind
            WHERE child.parent_assignment_id = old_ta.id
              AND child.employee_id IS NOT NULL;

            -- Merge SUM KPI actual_progress recorded directly on retired PGD targets into the
            -- surviving department target, keeping uq_actual_progress_target_date unique.
            WITH pgd_actuals AS (
                SELECT keep_ta.id AS target_assignment_id,
                       ap.progress_date,
                       SUM(ap.value) AS extra_value
                FROM actual_progress ap
                JOIN target_assignment old_ta ON old_ta.id = ap.target_assignment_id
                JOIN _retired_units r ON r.old_id = old_ta.department_id AND r.is_pgd
                JOIN kpi_definition k ON k.id = old_ta.kpi_definition_id AND k.aggregation_type = 'SUM'
                JOIN target_assignment keep_ta
                  ON keep_ta.department_id = r.new_id
                 AND keep_ta.kpi_definition_id = old_ta.kpi_definition_id
                 AND keep_ta.evaluation_period_id = old_ta.evaluation_period_id
                 AND keep_ta.status = old_ta.status
                 AND keep_ta.target_kind = old_ta.target_kind
                WHERE ap.status = 'VALID'
                GROUP BY keep_ta.id, ap.progress_date
            )
            UPDATE actual_progress target_ap
            SET value = target_ap.value + pa.extra_value,
                updated_at = NOW()
            FROM pgd_actuals pa
            WHERE target_ap.target_assignment_id = pa.target_assignment_id
              AND target_ap.progress_date = pa.progress_date;

            WITH pgd_actuals AS (
                SELECT keep_ta.id AS target_assignment_id,
                       ap.progress_date,
                       SUM(ap.value) AS total_value
                FROM actual_progress ap
                JOIN target_assignment old_ta ON old_ta.id = ap.target_assignment_id
                JOIN _retired_units r ON r.old_id = old_ta.department_id AND r.is_pgd
                JOIN kpi_definition k ON k.id = old_ta.kpi_definition_id AND k.aggregation_type = 'SUM'
                JOIN target_assignment keep_ta
                  ON keep_ta.department_id = r.new_id
                 AND keep_ta.kpi_definition_id = old_ta.kpi_definition_id
                 AND keep_ta.evaluation_period_id = old_ta.evaluation_period_id
                 AND keep_ta.status = old_ta.status
                 AND keep_ta.target_kind = old_ta.target_kind
                WHERE ap.status = 'VALID'
                GROUP BY keep_ta.id, ap.progress_date
            )
            INSERT INTO actual_progress (id, target_assignment_id, progress_date, value, status)
            SELECT md5('merged-pgd-actual:' || pa.target_assignment_id || ':' || pa.progress_date)::uuid,
                   pa.target_assignment_id,
                   pa.progress_date,
                   pa.total_value,
                   'VALID'::actual_progress_status
            FROM pgd_actuals pa
            WHERE NOT EXISTS (
                SELECT 1 FROM actual_progress existing
                WHERE existing.target_assignment_id = pa.target_assignment_id
                  AND existing.progress_date = pa.progress_date
            );

            DELETE FROM actual_progress ap
            USING target_assignment ta, _retired_units r
            WHERE ap.target_assignment_id = ta.id
              AND ta.department_id = r.old_id;

            -- Delete target_assignment rows child-first to satisfy fk_target_assignment_parent.
            DELETE FROM target_assignment ta
            USING _retired_units r
            WHERE ta.department_id = r.old_id
              AND ta.split_dimension = 'PERIOD';

            DELETE FROM target_assignment ta
            USING _retired_units r
            WHERE ta.department_id = r.old_id
              AND NOT r.is_pgd;

            DELETE FROM target_assignment ta
            USING _retired_units r
            WHERE ta.department_id = r.old_id
              AND r.is_pgd;

            -- Delete department rows child-first (TEAMs first, then PGDs).
            DELETE FROM department d
            USING _retired_units r
            WHERE d.id = r.old_id
              AND NOT r.is_pgd;

            DELETE FROM department d
            USING _retired_units r
            WHERE d.id = r.old_id
              AND r.is_pgd;

            -- Convert the local development bootstrap department into the HQ (Hội sở) branch.
            UPDATE department
            SET code = 'HQ',
                name = 'Hội sở',
                description = 'Hội sở chính',
                level_type = 'BRANCH',
                parent_department_id = NULL,
                updated_at = NOW()
            WHERE code = 'DEV_ADMIN'
              AND NOT EXISTS (SELECT 1 FROM department WHERE code = 'HQ');
            """);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql("""
            UPDATE department
            SET name = 'Chi nhánh Phố Cổ',
                updated_at = NOW()
            WHERE code = 'CN-HN' AND name = 'Phố Cổ';

            UPDATE department
            SET name = 'Chi nhánh Hoà Lạc',
                updated_at = NOW()
            WHERE code = 'CN-HL' AND name = 'Hoà Lạc';

            UPDATE department
            SET name = 'Điểm giao dịch Trụ sở',
                updated_at = NOW()
            WHERE code = 'CN-HN-TS' AND name = 'Phòng Kinh doanh Phố Cổ';

            UPDATE department
            SET code = 'DEV_ADMIN',
                name = 'Development Administration',
                description = 'Local development bootstrap data.',
                level_type = 'DEPARTMENT',
                updated_at = NOW()
            WHERE code = 'HQ' AND name = 'Hội sở'
              AND NOT EXISTS (SELECT 1 FROM department WHERE code = 'DEV_ADMIN');

            INSERT INTO department (id, code, name, description, parent_department_id, level_type)
            SELECT v.id::uuid, v.code, v.name, v.description, v.parent_id::uuid, 'DEPARTMENT'::department_level_type
            FROM (VALUES
                ('5eed0000-0000-0000-0001-000000000009', 'CN-HN-PGD-CB', 'PGD Cửa Bắc', 'Số 8 Cửa Bắc, P. Ba Đình', '5eed0000-0000-0000-0001-000000000001'),
                ('5eed0000-0000-0000-0001-000000000008', 'CN-HN-PGD-CL', 'PGD Cổ Linh', 'Tổ 7, P. Long Biên', '5eed0000-0000-0000-0001-000000000001'),
                ('5eed0000-0000-0000-0001-00000000000d', 'CN-HN-PGD-HD', 'PGD Hàng Đậu', 'Số 25B Phan Đình Phùng, P. Ba Đình', '5eed0000-0000-0000-0001-000000000001'),
                ('5eed0000-0000-0000-0001-000000000022', 'CN-HL-PGD-ST', 'PGD Sơn Tây', 'Số 12 Phùng Khắc Khoan, TX. Sơn Tây', '5eed0000-0000-0000-0001-000000000020')
            ) AS v(id, code, name, description, parent_id)
            WHERE EXISTS (SELECT 1 FROM department p WHERE p.id = v.parent_id::uuid)
            ON CONFLICT DO NOTHING;

            INSERT INTO department (id, code, name, description, parent_department_id, level_type)
            SELECT v.id::uuid, v.code, v.name, NULL, v.parent_id::uuid, 'TEAM'::department_level_type
            FROM (VALUES
                ('5eed0000-0000-0000-0001-000000000004', 'CN-HN-TS-T1', 'Team 1', '5eed0000-0000-0000-0001-000000000002'),
                ('5eed0000-0000-0000-0001-000000000005', 'CN-HN-TS-T2', 'Team 2', '5eed0000-0000-0000-0001-000000000002'),
                ('5eed0000-0000-0000-0001-00000000000b', 'CN-HN-PGD-CB-T1', 'Team 1', '5eed0000-0000-0000-0001-000000000009'),
                ('5eed0000-0000-0000-0001-00000000000c', 'CN-HN-PGD-CB-T2', 'Team 2', '5eed0000-0000-0000-0001-000000000009')
            ) AS v(id, code, name, parent_id)
            WHERE EXISTS (SELECT 1 FROM department p WHERE p.id = v.parent_id::uuid)
            ON CONFLICT DO NOTHING;
            """);
    }
}
