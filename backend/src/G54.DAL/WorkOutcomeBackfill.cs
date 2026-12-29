namespace G54.DAL;

/// <summary>
/// Fills <c>work.outcome</c> and <c>work.completed_at</c> of works closed before the columns existed. Run by the
/// AddWorkOutcome migration, and again after the demo seed, which writes closed works directly. Only fills empty values;
/// what the data cannot prove stays null (two approved submissions, VERIFIED without one, every CANCELLED work).
/// </summary>
public static class WorkOutcomeBackfill
{
    public const string Sql = """
        ALTER TABLE work DISABLE TRIGGER trg_work_updated_at;

        UPDATE work w
        SET outcome = CASE c.lost_reason
            WHEN 'ALREADY_HAS_PRODUCT' THEN 'REFUSED'
            WHEN 'OTHER' THEN 'DISCONTINUED'
            ELSE c.lost_reason END
        FROM campaign_customer c
        WHERE c.work_id = w.id AND c.contact_status = 'LOST' AND w.status = 'CANCELLED' AND w.outcome IS NULL;

        UPDATE work w
        SET completed_at = s.submitted_at
        FROM (SELECT work_id, max(submitted_at) AS submitted_at
              FROM result_submission WHERE status = 'APPROVED'
              GROUP BY work_id HAVING count(*) = 1) s
        WHERE s.work_id = w.id AND w.status IN ('DONE', 'VERIFIED') AND w.completed_at IS NULL;

        UPDATE work w
        SET completed_at = t.created_at
        FROM (SELECT work_id, max(created_at) AS created_at
              FROM work_transaction
              GROUP BY work_id HAVING bool_and(status = 'MATCHED')) t
        WHERE t.work_id = w.id AND w.status = 'DONE' AND w.completed_at IS NULL
          AND NOT EXISTS (SELECT 1 FROM result_submission s WHERE s.work_id = w.id AND s.status = 'APPROVED');

        ALTER TABLE work ENABLE TRIGGER trg_work_updated_at;
        """;
}
