namespace G54.DAL.Entities;

/// <summary>Kinds of a target row (<c>target_assignment.target_kind</c>).</summary>
public static class TargetKinds
{
    /// <summary>Adds up to the parent target: the part aligned with the BM's number.</summary>
    public const string Primary = "PRIMARY";

    /// <summary>A DM stretch target given on top of the primary one; it never counts toward the BM's number.</summary>
    public const string Secondary = "SECONDARY";
}
