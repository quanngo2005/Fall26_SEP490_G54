namespace G54.DAL.Entities;

/// <summary>
/// A saved version of a branch's year plan (SCR-STRAT-04 draft). <see cref="Payload"/> is the plan as the BM left it:
/// KPIs, branch and department numbers, quarters and temporary KPI definitions. An empty payload is a plan started
/// with no KPI; its existence makes the year count as started even before any KPI is picked.
/// </summary>
public sealed class TargetPlanDraft : BaseEntity
{
    public Guid BranchId { get; set; }

    public int Year { get; set; }

    public string Name { get; set; } = null!;

    /// <summary>JSON document of the plan draft (see <c>TargetPlanDraftPayload</c>).</summary>
    public string Payload { get; set; } = "{}";

    public Department Branch { get; set; } = null!;
}
