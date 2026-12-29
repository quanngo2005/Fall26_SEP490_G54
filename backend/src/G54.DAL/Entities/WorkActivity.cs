namespace G54.DAL.Entities;

/// <summary>One entry of a work's activity log (SCR-WRK-03). Entries are never removed; only <see cref="UndoneAt"/> is ever changed.</summary>
public sealed class WorkActivity
{
    public Guid Id { get; set; }

    public Guid WorkId { get; set; }

    /// <summary>Null when the system acted (for example the overdue job).</summary>
    public Guid? ActorEmployeeId { get; set; }

    /// <summary>A stable code such as <c>ASSIGNED</c>, <c>STATUS_CHANGED</c>, <c>CHECKLIST_UPDATED</c>, <c>PLAN_UPDATED</c>.</summary>
    public string Action { get; set; } = null!;

    /// <summary>Human readable text shown in the log (Vietnamese).</summary>
    public string Message { get; set; } = null!;

    /// <summary>Structured data of the event as a JSON object, e.g. the outcome and reason code of a close.</summary>
    public string? Detail { get; set; }

    /// <summary>How the customer was contacted, one of <see cref="ContactChannel"/>; null for other entries and for contacts recorded without it.</summary>
    public string? Channel { get; set; }

    /// <summary>One of <see cref="Entities.ContactResult"/>; set only on the entries that record a contact.</summary>
    public string? ContactResult { get; set; }

    /// <summary>The meeting planned at this contact.</summary>
    public DateTimeOffset? NextAppointmentAt { get; set; }

    /// <summary>When the contact was taken back; its entry stays in the log.</summary>
    public DateTimeOffset? UndoneAt { get; set; }

    public DateTimeOffset CreatedAt { get; set; }

    public Work Work { get; set; } = null!;

    public Employee? ActorEmployee { get; set; }
}
