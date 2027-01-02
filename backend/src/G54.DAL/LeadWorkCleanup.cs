namespace G54.DAL;

/// <summary>
/// Closes the Works that allocation used to create before the customer agreed (CUSTOMER_CARE_CONTRACT.md §7, step 4). Run by
/// the CloseUnagreedLeadWorks migration right after <see cref="CustomerCareBackfill"/>, which first moves their contacts and
/// next steps to the customer. Campaigns that have ended are left alone, and so is a Work with a code, a submission or an
/// appeal: its code is written to the log instead. Nothing is deleted, and running it again changes nothing.
/// </summary>
public static class LeadWorkCleanup
{
    public const string Sql = """
        ALTER TABLE work DISABLE TRIGGER trg_work_updated_at;

        CREATE TEMP TABLE lead_work AS
        SELECT l.id AS lead_id, l.contact_status, w.id AS work_id, w.code, b.end_date,
               w.status IN ('DONE', 'VERIFIED')
                   OR EXISTS (SELECT 1 FROM work_transaction t WHERE t.work_id = w.id)
                   OR EXISTS (SELECT 1 FROM result_submission s WHERE s.work_id = w.id)
                   OR EXISTS (SELECT 1 FROM appeal a WHERE a.work_id = w.id) AS has_result
        FROM campaign_customer l
        JOIN business_campaign b ON b.id = l.business_campaign_id AND b.status NOT IN ('COMPLETED', 'CANCELLED')
        JOIN work w ON w.id = l.work_id;

        DO $$
        DECLARE codes text;
        BEGIN
            SELECT string_agg(code, ', ' ORDER BY code) INTO codes FROM lead_work WHERE contact_status <> 'CLOSED' AND has_result;
            IF codes IS NOT NULL THEN
                RAISE WARNING 'Works of customers who have not agreed, kept because they have a result: %', codes;
            END IF;
        END $$;

        UPDATE campaign_customer l SET work_id = NULL
        FROM lead_work x
        WHERE x.lead_id = l.id AND x.contact_status <> 'CLOSED' AND NOT x.has_result;

        UPDATE work w
        SET status = 'CANCELLED', outcome = 'CREATED_BY_MISTAKE', completed_at = COALESCE(w.completed_at, now()), updated_at = now(),
            next_step_type = NULL, next_step_at = NULL
        FROM lead_work x
        WHERE x.work_id = w.id AND x.contact_status <> 'CLOSED' AND NOT x.has_result;

        INSERT INTO work_activity (id, work_id, action, message, created_at)
        SELECT gen_random_uuid(), x.work_id, 'STATUS_CHANGED', 'Đổi cách tạo việc: công việc chỉ bắt đầu khi khách đồng ý.', now()
        FROM lead_work x
        WHERE x.contact_status <> 'CLOSED' AND NOT x.has_result;

        UPDATE work w SET planned_end_date = GREATEST(x.end_date, w.planned_start_date)
        FROM lead_work x
        WHERE x.work_id = w.id AND x.contact_status = 'CLOSED' AND w.planned_end_date IS NULL
          AND w.status NOT IN ('DONE', 'CANCELLED', 'VERIFIED');

        DROP TABLE lead_work;

        ALTER TABLE work ENABLE TRIGGER trg_work_updated_at;
        """;
}
