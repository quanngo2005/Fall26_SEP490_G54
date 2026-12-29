using System.ComponentModel.DataAnnotations;

namespace G54.BLL.Dtos.Work;

/// <summary><c>POST /works/{id}/contacts</c> body (docs/api/WORK_CONTRACT.md §3.7).</summary>
public sealed record RecordWorkContactDto
{
    /// <summary><c>CALL | MESSAGE | MEETING</c>.</summary>
    [Required(ErrorMessage = "Kênh liên hệ là bắt buộc.")]
    public string? Channel { get; init; }

    /// <summary><c>NO_ANSWER | TALKED | AGREED | LOST</c>.</summary>
    [Required(ErrorMessage = "Kết quả liên hệ là bắt buộc.")]
    public string? Result { get; init; }

    [StringLength(1000, ErrorMessage = "Ghi chú không được vượt quá 1000 ký tự.")]
    public string? Note { get; init; }

    /// <summary>Null keeps a plan that is not due yet.</summary>
    public WorkContactNextStepDto? NextStep { get; init; }

    public string? LostReason { get; init; }
}

/// <summary><c>NONE</c> clears the plan; <c>CALL_BACK | APPOINTMENT | SEND_DOCUMENTS</c> set a new one and need <c>At</c>.</summary>
public sealed record WorkContactNextStepDto(string? Type, DateTimeOffset? At = null);

/// <summary>The work and its customer after a contact was recorded or taken back. The contact fields are null outside a campaign.</summary>
public sealed record WorkContactDto(
    Guid ContactId,
    Guid WorkId,
    string WorkStatus,
    string? ContactStatus,
    int? MissedCallCount,
    string? NextStepType,
    DateTimeOffset? NextStepAt,
    DateTimeOffset? UndoUntil);
