namespace G54.DAL.Entities;

/// <summary>Values of <see cref="TargetAssignment.ValueSource"/>.</summary>
public static class TargetValueSources
{
    public const string User = "USER";
    public const string Suggested = "SUGGESTED";
    public const string Imported = "IMPORTED";

    /// <summary>A KPI picked for the year whose branch number is not entered yet (target_value holds 0).</summary>
    public const string Empty = "EMPTY";

    public static bool IsValid(string? value) => value is User or Suggested or Imported;
}
