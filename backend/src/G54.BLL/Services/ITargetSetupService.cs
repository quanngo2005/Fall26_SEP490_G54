using G54.BLL.Dtos.TargetAllocation;

namespace G54.BLL.Services;

/// <summary>
/// Quarter split, department allocation, and publish operations for branch-year targets.
/// Phase 2 of the year-target workflow (docs/api/TARGET_ALLOCATION_CONTRACT.md, 2.A).
/// </summary>
public interface ITargetSetupService
{
    /// <summary>
    /// Get department allocation grids for every allocatable KPI of the branch-year (matrix view). Ratio/no-aggregation
    /// KPIs and KPIs whose quarter split is not yet matched to the year value are omitted. Ordered like quarter-split
    /// rows (KPI group code, then KPI code).
    /// </summary>
    Task<IReadOnlyList<KpiAllocationDto>> GetAllAllocationsAsync(Guid branchYearId, Guid userId, CancellationToken cancellationToken);

    /// <summary>
    /// Get the wizard state: current step, completion counts, and blockers (KPIs not yet matched).
    /// </summary>
    Task<TargetSetupDto> GetSetupAsync(Guid branchId, int year, Guid userId, CancellationToken cancellationToken);

    /// <summary>
    /// Publish all quarter splits and allocations (sets branch-year, branch-quarters, dept-years, dept-quarters to ACTIVE).
    /// Throws InvalidOperationException (409 TARGET_INVALID_STATE) or ApiValidationException (422 TARGET_PUBLISH_BLOCKED with details).
    /// </summary>
    Task<PublishResultDto> PublishAsync(Guid branchYearId, Guid userId, CancellationToken cancellationToken);

    // =========================================================================
    // Tier 3: department -> employee allocation (opens only once the department's own tier,
    // tier 2, is Published/ACTIVE). docs/api/TARGET_ALLOCATION_CONTRACT.md, Phase 3.
    // =========================================================================

    /// <summary>
    /// Publish employee allocations for every KPI of the department that owns deptYearId (sets employee-year and
    /// employee-quarter rows to ACTIVE). Requires every allocatable KPI's department tier to already be ACTIVE.
    /// Throws BusinessRuleException (422 TARGET_EMPLOYEE_PUBLISH_BLOCKED with details).
    /// </summary>
    Task<PublishEmployeesResultDto> PublishEmployeesAsync(Guid deptYearId, Guid userId, CancellationToken cancellationToken);

    // =========================================================================
    // Mid-term adjustment (Target Allocation v3, D12/D13): the only way to change a published target.
    // =========================================================================

    /// <summary>
    /// DM adjusts the employee allocation (tier 3) of an already-published department-year KPI row. Validates the
    /// same sums as <see cref="SaveEmployeeAllocationAsync"/>, versions the changed employee-year/quarter rows, and
    /// flips every affected employee's ack (CONFIRMED or PENDING) to RECONFIRM. Notifies each affected employee.
    /// Throws ConflictException (409 TARGET_INVALID_STATE if not yet published, PERIOD_LOCKED) or
    /// BusinessRuleException (422 TARGET_EMPLOYEE_NOT_ELIGIBLE, TARGET_EMPLOYEE_ALLOCATION_SUM_MISMATCH, TARGET_EMPLOYEE_QUARTER_SUM_MISMATCH).
    /// </summary>
    Task<EmployeeAllocationDto> AdjustEmployeeAllocationAsync(Guid deptYearId, AdjustEmployeeAllocationRequest request, Guid userId, CancellationToken cancellationToken);

    /// <summary>BM "remind" (W8): sends a one-off notification to the department manager to rebalance/republish tier 3. No-op (Sent = false) when the department has no resolvable manager.</summary>
    Task<RemindDepartmentManagerResultDto> RemindDepartmentManagerAsync(Guid branchYearId, Guid departmentId, Guid userId, CancellationToken cancellationToken);

    // Phase 2.1 allocation (departments, quarters, confirm, tree)
    Task<List<TargetNodeDto>> GetTreeAsync(Guid branchId, int year, int? compareYear, Guid userId, CancellationToken ct = default);

    // Year plan (docs/api/TARGET_ALLOCATION_CONTRACT.md, "Year plan")

    /// <summary>The plan list: every year of the branch with a plan or a saved version, newest first.</summary>
    Task<IReadOnlyList<YearPlanSummaryDto>> ListYearPlansAsync(Guid branchId, Guid userId, CancellationToken cancellationToken);

    /// <summary>The year plan of a branch: KPIs, branch / department year and quarter numbers, past years.</summary>
    Task<YearPlanDto> GetYearPlanAsync(Guid branchId, int year, Guid userId, CancellationToken cancellationToken);

    /// <summary>The plan with KPIs it does not have (<paramref name="withKpis"/>), empty: a version may add them.</summary>
    Task<YearPlanDto> GetYearPlanAsync(Guid branchId, int year, IReadOnlyList<Guid> withKpis, Guid userId, CancellationToken cancellationToken);

    /// <summary>The employees behind a published year plan: sent targets, actuals by month and secondary targets of every SUM KPI.</summary>
    Task<YearPlanEmployeesDto> GetYearPlanEmployeesAsync(Guid branchId, int year, Guid userId, CancellationToken cancellationToken);

    /// <summary><c>GET /target-assignments/plan-completion</c>: how far a branch or a department has met its published year, or one quarter (1-4) of it.</summary>
    Task<PlanCompletionDto> GetPlanCompletionAsync(Guid departmentId, int year, int? quarter, Guid userId, CancellationToken cancellationToken);

    /// <summary>Creates the DRAFT plan of a year with the picked KPIs (no numbers yet).</summary>
    Task<YearPlanDto> CreateYearPlanAsync(CreateYearPlanRequest request, Guid userId, CancellationToken cancellationToken);

    /// <summary>Adds or removes KPIs of a DRAFT plan.</summary>
    Task<YearPlanDto> UpdateYearPlanKpisAsync(UpdateYearPlanKpisRequest request, Guid userId, CancellationToken cancellationToken);

    /// <summary>Gives KPIs of a DRAFT plan to departments (no number yet) or takes them back with their numbers.</summary>
    Task<YearPlanDto> UpdateYearPlanDepartmentsAsync(UpdateYearPlanDepartmentsRequest request, Guid userId, CancellationToken cancellationToken);

    /// <summary>Every KPI of the catalogue with the branch numbers of the two years before (the import template).</summary>
    Task<KpiDictionaryDto> GetKpiDictionaryAsync(Guid branchId, int year, Guid userId, CancellationToken cancellationToken);

    /// <summary>Deletes a year that is still a DRAFT (its rows and saved versions); refused once published.</summary>
    Task DeleteYearPlanAsync(Guid branchId, int year, Guid userId, CancellationToken cancellationToken);

    /// <summary>Saves year numbers of the branch and of departments (null clears a cell). No quarter is required.</summary>
    Task<YearPlanDto> SaveYearPlanCellsAsync(SaveYearPlanCellsRequest request, Guid userId, CancellationToken cancellationToken);

    /// <summary>Saves department quarters of SUM KPIs; the branch quarters become the department totals.</summary>
    Task<YearPlanDto> SaveYearPlanQuartersAsync(SaveYearPlanQuartersRequest request, Guid userId, CancellationToken cancellationToken);

    /// <summary><c>PUT /target-assignments/year-plan/months</c>: the 3 DRAFT months of a quarter of a SUM KPI.</summary>
    Task<YearPlanDto> SaveYearPlanMonthsAsync(SaveYearPlanMonthsRequest request, Guid userId, CancellationToken cancellationToken);
}
