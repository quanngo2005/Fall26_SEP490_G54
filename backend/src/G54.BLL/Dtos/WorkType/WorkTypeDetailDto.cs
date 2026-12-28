using G54.DAL.Entities;

namespace G54.BLL.Dtos.WorkType;

/// <summary>`Status` is the UPPER_SNAKE API value of <see cref="RecordStatus"/>: ACTIVE, INACTIVE, ARCHIVED.</summary>
public sealed record WorkTypeDetailDto(
    Guid Id,
    string Code,
    string Name,
    string? Description,
    string? ProductCode,
    string Status,
    DateTimeOffset CreatedAt,
    List<WorkTypeKpiDetailDto> Kpis,
    int OpenWorksCount,
    List<WorkTypePositionDto> Positions)
{
    // Legacy clients use createdAt; the underlying table stores only updated_at.
    public DateTimeOffset UpdatedAt => CreatedAt;
}
