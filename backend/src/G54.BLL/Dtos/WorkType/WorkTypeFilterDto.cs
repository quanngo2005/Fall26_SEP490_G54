namespace G54.BLL.Dtos.WorkType;

public sealed record WorkTypeFilterDto
{
    public string? Keyword { get; init; }

    /// <summary>UPPER_SNAKE status filter (ACTIVE, INACTIVE, ARCHIVED); unknown value is 400.</summary>
    public string? Status { get; init; }

    public Guid? KpiDefinitionId { get; init; }
    public Guid? JobPositionId { get; init; }
    public bool? UnassignedOnly { get; init; }

    /// <summary>Sort field: code (default), name, openWorksCount, or status; unknown value is 400.</summary>
    public string? SortBy { get; init; }

    /// <summary>Sort direction: asc (default) or desc; unknown value is 400.</summary>
    public string? SortDir { get; init; }

    public int Page { get; init; } = 1;
    public int PageSize { get; init; } = 20;
}
