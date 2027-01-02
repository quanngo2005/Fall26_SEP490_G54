namespace G54.DAL;

/// <summary>
/// Gives every campaign customer and Work its shared customer, and moves the contacts and next steps kept on Works to that
/// customer (CUSTOMER_CARE_CONTRACT.md §7, steps 1-3). Run by the AddCustomerCare migration, and again after the demo seed,
/// which writes campaign customers and Works directly. Only fills empty values, so running it again changes nothing.
/// New customers stay PENDING without a CIF opening date: they never earn NEW_CUST.
/// </summary>
public static class CustomerCareBackfill
{
    public const string Sql = """
        ALTER TABLE work DISABLE TRIGGER trg_work_updated_at;

        CREATE TEMP TABLE care_source AS
        SELECT nullif(upper(btrim(customer_cif)), '') AS cif, nullif(btrim(phone), '') AS phone, customer_name AS name, updated_at
        FROM campaign_customer WHERE customer_id IS NULL
        UNION ALL
        SELECT nullif(upper(btrim(customer_cif)), ''), nullif(btrim(customer_phone), ''), customer_name, updated_at
        FROM work WHERE customer_id IS NULL;

        INSERT INTO customer (id, cif, full_name, phone, event_status, created_at)
        SELECT DISTINCT ON (cif) gen_random_uuid(), cif, name, phone, 'PENDING', now()
        FROM care_source WHERE cif IS NOT NULL
        ORDER BY cif, updated_at DESC
        ON CONFLICT DO NOTHING;

        INSERT INTO customer (id, full_name, phone, event_status, created_at)
        SELECT DISTINCT ON (phone) gen_random_uuid(), name, phone, 'PENDING', now()
        FROM care_source WHERE cif IS NULL AND phone IS NOT NULL
        ORDER BY phone, updated_at DESC
        ON CONFLICT DO NOTHING;

        DROP TABLE care_source;

        UPDATE campaign_customer l SET customer_id = c.id
        FROM customer c
        WHERE l.customer_id IS NULL AND c.cif = upper(btrim(l.customer_cif));

        UPDATE campaign_customer l SET customer_id = c.id
        FROM customer c
        WHERE l.customer_id IS NULL AND nullif(btrim(l.customer_cif), '') IS NULL AND c.cif IS NULL AND c.phone = btrim(l.phone);

        UPDATE work w SET customer_id = c.id
        FROM customer c
        WHERE w.customer_id IS NULL AND c.cif = upper(btrim(w.customer_cif));

        UPDATE work w SET customer_id = c.id
        FROM customer c
        WHERE w.customer_id IS NULL AND nullif(btrim(w.customer_cif), '') IS NULL AND c.cif IS NULL AND c.phone = btrim(w.customer_phone);

        UPDATE customer c SET phone = l.phone
        FROM (SELECT DISTINCT ON (customer_id) customer_id, btrim(phone) AS phone
              FROM campaign_customer WHERE nullif(btrim(phone), '') IS NOT NULL
              ORDER BY customer_id, updated_at DESC) l
        WHERE c.phone IS NULL AND c.id = l.customer_id;

        -- Who holds the latest open invitation or open Work; without one, who held the latest Work.
        UPDATE customer c SET owner_employee_id = h.employee_id
        FROM (SELECT DISTINCT ON (customer_id) customer_id, employee_id
              FROM (SELECT l.customer_id, l.assignee_employee_id AS employee_id, 0 AS past, l.assigned_at
                    FROM campaign_customer l JOIN business_campaign b ON b.id = l.business_campaign_id
                    WHERE l.assignee_employee_id IS NOT NULL AND b.status = 'RUNNING' AND l.contact_status NOT IN ('CLOSED', 'LOST')
                    UNION ALL
                    SELECT w.customer_id, w.assignee_employee_id, (w.status IN ('DONE', 'CANCELLED', 'VERIFIED'))::int, w.assigned_at
                    FROM work w WHERE w.outcome IS DISTINCT FROM 'CREATED_BY_MISTAKE') s
              WHERE customer_id IS NOT NULL
              ORDER BY customer_id, past, assigned_at DESC NULLS LAST) h
        WHERE c.owner_employee_id IS NULL AND c.id = h.customer_id;

        -- A contact keeps the id of its activity, so it is never copied twice.
        INSERT INTO customer_contact (id, customer_id, employee_id, channel, note, next_step_type, next_step_at, contacted_at, undone_at)
        SELECT a.id, w.customer_id, a.actor_employee_id, a.channel, a.message,
               CASE WHEN a.next_appointment_at IS NOT NULL THEN 'APPOINTMENT' END, a.next_appointment_at, a.created_at, a.undone_at
        FROM work_activity a JOIN work w ON w.id = a.work_id
        WHERE a.contact_result IS NOT NULL AND a.actor_employee_id IS NOT NULL AND w.customer_id IS NOT NULL
        ON CONFLICT (id) DO NOTHING;

        INSERT INTO customer_contact_result (contact_id, campaign_customer_id, result, lost_reason)
        SELECT a.id, l.id, a.contact_result, CASE WHEN a.contact_result = 'LOST' THEN l.lost_reason END
        FROM work_activity a
        JOIN customer_contact c ON c.id = a.id
        LEFT JOIN campaign_customer l ON l.work_id = a.work_id
        WHERE NOT EXISTS (SELECT 1 FROM customer_contact_result r WHERE r.contact_id = a.id);

        UPDATE campaign_customer l SET next_step_type = w.next_step_type, next_step_at = w.next_step_at
        FROM work w
        WHERE w.id = l.work_id AND l.next_step_type IS NULL AND w.next_step_type IS NOT NULL
          AND l.contact_status NOT IN ('CLOSED', 'LOST');

        UPDATE campaign_customer SET next_step_type = 'APPOINTMENT', next_step_at = appointment_at
        WHERE next_step_type IS NULL AND contact_status = 'APPOINTMENT_SET' AND appointment_at IS NOT NULL;

        UPDATE customer c SET next_step_type = s.next_step_type, next_step_at = s.next_step_at
        FROM (SELECT DISTINCT ON (w.customer_id) w.customer_id, w.next_step_type, w.next_step_at
              FROM work w
              WHERE w.next_step_type IS NOT NULL AND w.status NOT IN ('DONE', 'CANCELLED', 'VERIFIED')
                AND NOT EXISTS (SELECT 1 FROM campaign_customer l WHERE l.work_id = w.id)
              ORDER BY w.customer_id, w.next_step_at) s
        WHERE c.next_step_type IS NULL AND c.id = s.customer_id;

        ALTER TABLE work ENABLE TRIGGER trg_work_updated_at;
        """;
}
