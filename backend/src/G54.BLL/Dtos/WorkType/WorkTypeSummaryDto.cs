namespace G54.BLL.Dtos.WorkType;

public sealed record WorkTypeSummaryDto(
    int TotalCount,
    int ActiveCount,
    int UnassignedCount,
    int FilteredTotalCount,
    int FilteredUnassignedCount);
