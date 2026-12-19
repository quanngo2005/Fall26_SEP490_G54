namespace G54.BLL.Dtos.TargetAllocation;

// Saved versions of a branch's year plan (docs/api/TARGET_ALLOCATION_CONTRACT.md, section "Plan drafts").

/// <summary>One saved version in the list of a year's drafts.</summary>
public sealed record TargetPlanDraftItemDto(Guid Id, string Name, DateTimeOffset UpdatedAt, string? UpdatedByName);

/// <summary>One saved version with its plan document (<c>Payload</c> is a JSON object).</summary>
public sealed record TargetPlanDraftDto(
    Guid Id,
    Guid BranchId,
    int Year,
    string Name,
    string Payload,
    DateTimeOffset UpdatedAt,
    string? UpdatedByName);

/// <summary><c>POST /target-assignments/year-plan/drafts</c>. An empty <c>Payload</c> starts the year with no KPI.</summary>
public sealed record CreateTargetPlanDraftRequest(Guid BranchId, int Year, string? Name, string? Payload);

/// <summary><c>PUT /target-assignments/year-plan/drafts/{id}</c>: null fields are left as they are.</summary>
public sealed record UpdateTargetPlanDraftRequest(string? Name, string? Payload);
