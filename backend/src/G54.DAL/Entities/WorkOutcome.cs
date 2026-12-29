namespace G54.DAL.Entities;

/// <summary>Values of <see cref="Work.Outcome"/> (varchar with <c>ck_work_outcome</c>).</summary>
public static class WorkOutcome
{
    public const string Success = "SUCCESS";
    public const string Refused = "REFUSED";
    public const string Unreachable = "UNREACHABLE";
    public const string NotEligible = "NOT_ELIGIBLE";
    public const string Discontinued = "DISCONTINUED";
    public const string CreatedByMistake = "CREATED_BY_MISTAKE";
}
