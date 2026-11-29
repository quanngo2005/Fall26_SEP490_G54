using System.ComponentModel.DataAnnotations;

namespace G54.BLL.Dtos.WorkType;

public sealed record CreateMultiplierRequestDto
{
    [Required] public Guid KpiDefinitionId { get; init; }
    [Required] public DateOnly EffectiveFrom { get; init; }
    [Range(typeof(decimal), "0.0001", "10")] public decimal ProposedMultiplier { get; init; }
}

public sealed record RejectMultiplierRequestDto
{
    [Required, StringLength(500)] public string Reason { get; init; } = string.Empty;
}

public sealed record MultiplierRequestDto(
    Guid Id, Guid WorkTypeId, string WorkTypeCode, string WorkTypeName, Guid KpiDefinitionId,
    string KpiCode, string KpiName, string ProductCode, DateOnly EffectiveFrom, DateOnly? EffectiveTo,
    decimal OriginalMultiplier, decimal ProposedMultiplier, string Status, string? Reason,
    Guid SubmittedBy, DateTimeOffset SubmittedAt, Guid? DecidedBy, DateTimeOffset? DecidedAt);
