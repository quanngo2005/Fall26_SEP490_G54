using G54.BLL.Dtos.Evaluation;

namespace G54.BLL.Dtos.Department;

/// <summary>
/// Escalated has no data source yet and is always null; CompletedInPeriod is null without a period. InProgress excludes
/// overdue work so completed, in-progress, waiting and overdue are disjoint.
/// </summary>
public sealed record DepartmentOperationalDto(
    int Waiting,
    int InProgress,
    int Overdue,
    int? Escalated,
    int? CompletedInPeriod,
    int PendingReview)
{
    /// <summary>On-time figures of the selected period (WORK_LIFECYCLE_CONTRACT §8); null without a period.</summary>
    public EvaluationSlaSummaryDto? SlaSummary { get; init; }
}
