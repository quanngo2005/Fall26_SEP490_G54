namespace G54.BLL.Common;

/// <summary>
/// Profiles whose KPI weights a unit borrows to order its own KPIs (P6Z-03): units have no approved profile yet. The scores
/// of the profile's people are never used.
/// </summary>
public sealed class UnitProfileReferenceOptions
{
    public const string SectionName = "UnitProfileReference";

    public UnitProfileReference[] Items { get; set; } = [];

    /// <summary>The reference that covers the whole period for a unit of the level; null leaves the weight unknown.</summary>
    internal UnitProfileReference? For(string level, DateOnly start, DateOnly end) =>
        Items.FirstOrDefault(r => string.Equals(r.Level, level, StringComparison.OrdinalIgnoreCase) && r.From <= start && r.To >= end);
}

public sealed class UnitProfileReference
{
    /// <summary>BRANCH or DEPARTMENT.</summary>
    public string Level { get; set; } = "";
    public DateOnly From { get; set; }
    public DateOnly To { get; set; }
    public string ProfileCode { get; set; } = "";
    public int ProfileVersion { get; set; }

    /// <summary>The decision that allows the borrowing, shown with the weights.</summary>
    public string Basis { get; set; } = "";
}
