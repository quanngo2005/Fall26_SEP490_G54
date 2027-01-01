using G54.BLL.Common.Models;
using G54.BLL.Dtos.CampaignCustomer;
using G54.BLL.Dtos.WorkTransaction;

namespace G54.BLL.Dtos.Work;

public sealed class MyCustomerFilterDto
{
    /// <summary>Case-insensitive contains on the customer name, CIF or phone.</summary>
    public string? Search { get; set; }

    /// <summary>One of <c>CustomerGroups</c>; empty means every group.</summary>
    public string? Group { get; set; }

    /// <summary>Only customers of this campaign.</summary>
    public Guid? CampaignId { get; set; }

    /// <summary>Only customers handled outside every campaign. Cannot be combined with <see cref="CampaignId"/>.</summary>
    public bool OutsideCampaigns { get; set; }

    /// <summary>Only customers without a CIF, or whose CIF was opened in the current quarter.</summary>
    public bool NewOnly { get; set; }

    public int Page { get; set; } = 1;

    public int PageSize { get; set; } = 20;
}

/// <summary>One customer the caller handles, described by the work to act on: the open one updated last, else the last one.</summary>
public sealed record MyCustomerDto(
    string? CustomerCif,
    string? CustomerName,
    string? Phone,
    bool IsNew,
    string Group,
    Guid WorkId,
    string WorkCode,
    string WorkStatus,
    string? WorkTypeName,
    Guid? CampaignId,
    string? CampaignName,
    Guid? CampaignCustomerId,
    int MissedCallCount,
    DateTimeOffset? LastContactAt,
    string? NextStepType,
    DateTimeOffset? NextStepAt,
    int OpenWorkCount,
    int WorkCount);

/// <summary><c>ByGroup</c> uses the same filters as the page, except the group itself.</summary>
public sealed record MyCustomerListDto(PagedResult<MyCustomerDto> Page, IReadOnlyList<CampaignCustomerStatusCountDto> ByGroup);

/// <summary>Every work done for the customer of one work. <c>UnavailableReason</c> is <c>NO_CIF</c> when the customer has none yet.</summary>
public sealed record ServiceHistoryDto(string? CustomerCif, string? UnavailableReason, IReadOnlyList<ServiceHistoryItemDto> Items);

/// <summary>For a work the caller may not read, <c>WorkId</c>, <c>TransactionCodes</c> and <c>Kpi</c> are null.</summary>
public sealed record ServiceHistoryItemDto(
    string? WorkTypeName,
    string? CampaignName,
    string? HandledBy,
    string Status,
    string? Outcome,
    DateTimeOffset? CompletedAt,
    DateTimeOffset UpdatedAt,
    Guid? WorkId,
    IReadOnlyList<string>? TransactionCodes,
    WorkKpiStatusDto? Kpi);

/// <summary>Counts for the tabs and the load chart, with the filters of the list except its statuses.</summary>
/// <param name="Today">The business day every deadline here is compared with.</param>
public sealed record WorkSummaryDto(
    DateOnly Today,
    IReadOnlyList<CampaignCustomerStatusCountDto> ByStatus,
    IReadOnlyList<WorkLoadDto> OpenByAssignee,
    WorkTabCountsDto Tabs,
    IReadOnlyDictionary<string, int> Groups,
    IReadOnlyList<WorkColumnCountDto> Columns,
    WorkSourceCountsDto Sources,
    WorkOutputDto Output);

public sealed record WorkTabCountsDto(int Action, int Waiting, int Closed, int All);

/// <summary>One board column; the four deadline counts add up to the total and matter only for works still to be done.</summary>
public sealed record WorkColumnCountDto(string Column, int Total, int Late, int Today, int Next, int NoDate);

/// <summary>Counted without the source filter, so both choices show what they would return.</summary>
public sealed record WorkSourceCountsDto(int Campaign, int Other);

/// <param name="Submitted">Works with a result sent between completedFrom and completedTo.</param>
/// <param name="Confirmed">Works whose every code was matched by Core.</param>
public sealed record WorkOutputDto(int Submitted, int WaitingReview, int Confirmed);

/// <summary>
/// Open works of one employee; every work is in exactly one of the four counts, and in exactly one of the three board columns.
/// </summary>
public sealed record WorkLoadDto(
    Guid EmployeeId, string EmployeeCode, string EmployeeName, int Open, int WaitingReview, int Overdue, int InProgress, int NotStarted,
    int ColumnNew, int ColumnDoing, int ColumnReview);
