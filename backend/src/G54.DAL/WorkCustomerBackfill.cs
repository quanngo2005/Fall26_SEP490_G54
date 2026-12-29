namespace G54.DAL;

/// <summary>
/// Fills <c>work.customer_id</c>, <c>customer_phone</c> and the next step of works written before the columns existed. Run by
/// the AddCustomerContact migration, and again after the demo seed, which writes works directly. Only fills empty values and
/// never creates a customer: a CIF nobody has on record stays unlinked.
/// </summary>
public static class WorkCustomerBackfill
{
    public const string Sql = """
        ALTER TABLE work DISABLE TRIGGER trg_work_updated_at;

        UPDATE work w
        SET customer_id = c.id
        FROM (SELECT upper(btrim(cif)) AS cif, (array_agg(id))[1] AS id
              FROM customer GROUP BY upper(btrim(cif)) HAVING count(*) = 1) c
        WHERE w.customer_id IS NULL AND upper(btrim(w.customer_cif)) = c.cif;

        UPDATE work w
        SET customer_phone = c.phone
        FROM campaign_customer c
        WHERE c.work_id = w.id AND w.customer_phone IS NULL AND c.phone IS NOT NULL;

        UPDATE work w
        SET next_step_type = 'APPOINTMENT', next_step_at = c.appointment_at
        FROM campaign_customer c
        WHERE c.work_id = w.id AND w.next_step_type IS NULL
          AND c.contact_status = 'APPOINTMENT_SET' AND c.appointment_at IS NOT NULL;

        ALTER TABLE work ENABLE TRIGGER trg_work_updated_at;
        """;
}
