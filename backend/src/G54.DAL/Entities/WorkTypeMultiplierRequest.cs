namespace G54.DAL.Entities;

public sealed class WorkTypeMultiplierRequest
{
    public Guid Id { get; set; }
    public Guid WorkTypeId { get; set; }
    public Guid KpiDefinitionId { get; set; }
    public string ProductCode { get; set; } = null!;
    public DateOnly EffectiveFrom { get; set; }
    public DateOnly? EffectiveTo { get; set; }
    public decimal OriginalMultiplier { get; set; }
    public decimal ProposedMultiplier { get; set; }
    public string Status { get; set; } = "PENDING_APPROVAL";
    public string? Reason { get; set; }
    public Guid SubmittedBy { get; set; }
    public DateTimeOffset SubmittedAt { get; set; }
    public Guid? DecidedBy { get; set; }
    public DateTimeOffset? DecidedAt { get; set; }
    public WorkType WorkType { get; set; } = null!;
    public KpiDefinition KpiDefinition { get; set; } = null!;
}
