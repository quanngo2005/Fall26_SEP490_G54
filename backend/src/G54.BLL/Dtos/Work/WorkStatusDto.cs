using System.ComponentModel.DataAnnotations;

namespace G54.BLL.Dtos.Work;

public sealed record WorkStatusDto
{
    /// <summary>UPPER_SNAKE (PascalCase also accepted): IN_PROGRESS, DONE, CANCELLED.</summary>
    [Required]
    public string Status { get; init; } = string.Empty;

    /// <summary>Required when cancelling; at most 500 characters.</summary>
    [StringLength(500)]
    public string? Reason { get; init; }

    /// <summary>How the work ended, one of <c>WorkOutcome</c>. Lets the assignee end their own work; must agree with the status.</summary>
    public string? Outcome { get; init; }

    /// <summary>
    /// Reason group kept with the activity; at most 50 characters. With IN_PROGRESS it reopens ended work and must be
    /// NOTE_ONLY, CLOSED_BY_MISTAKE or MORE_WORK.
    /// </summary>
    [StringLength(50)]
    public string? ReasonCode { get; init; }

    /// <summary>Codes of this work (<c>work_transaction.id</c>) typed by mistake, released for others to use. Only with an outcome.</summary>
    public IReadOnlyList<Guid>? MistakenTransactionIds { get; init; }
}
