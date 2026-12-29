using G54.DAL.Entities;

namespace G54.BLL.Services;

/// <summary>A work with the deadline that applies to it now.</summary>
internal sealed class WorkWithDeadline
{
    public required Work Work { get; init; }

    /// <summary>The resubmit deadline of the latest return while the result is still open; null otherwise.</summary>
    public DateOnly? Resubmit { get; init; }

    /// <summary>The resubmit deadline when there is one, otherwise the planned end date.</summary>
    public DateOnly? Deadline { get; init; }
}

/// <summary>The single definition of a work's effective deadline, shared by the overdue job, the lists and the counts.</summary>
internal static class WorkDeadline
{
    /// <summary>
    /// A returned submission stays UNDER_REVIEW after the employee resubmits, so the return only stops counting once
    /// a later submission is approved or rejected.
    /// </summary>
    public static IQueryable<WorkWithDeadline> WithDeadline(this IQueryable<Work> works) => works
        .Select(w => new
        {
            Work = w,
            Resubmit = w.ResultSubmissions
                .Where(s => s.Status == SubmissionStatus.UnderReview
                    && !w.ResultSubmissions.Any(later => later.SubmissionNo > s.SubmissionNo
                        && (later.Status == SubmissionStatus.Approved || later.Status == SubmissionStatus.Rejected)))
                .SelectMany(s => s.Verifications)
                .Where(v => v.Decision == VerificationDecision.NeedMoreInfo)
                .OrderByDescending(v => v.VerifiedAt)
                .Select(v => v.ResubmitDeadline)
                .FirstOrDefault(),
        })
        .Select(x => new WorkWithDeadline { Work = x.Work, Resubmit = x.Resubmit, Deadline = x.Resubmit ?? x.Work.PlannedEndDate });
}
