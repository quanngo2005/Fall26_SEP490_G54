using System.Linq.Expressions;
using G54.BLL.Common.Exceptions;
using G54.DAL.Entities;

namespace G54.BLL.Common.Constants;

/// <summary>The five groups customers are shown in (docs/api/CAMPAIGN_CONTRACT.md §5.8), each customer in exactly one.</summary>
public static class CustomerGroups
{
    public const string NotContacted = "NOT_CONTACTED";
    public const string Unreached = "UNREACHED";
    public const string InProgress = "IN_PROGRESS";
    public const string Agreed = "AGREED";
    public const string Lost = "LOST";

    public static readonly IReadOnlyList<string> All = [NotContacted, Unreached, InProgress, Agreed, Lost];

    /// <summary>The group of a campaign customer; the same rule as <see cref="IsIn"/>.</summary>
    public static string Of(CampaignContactStatus status, bool? callAnswered) => status switch
    {
        CampaignContactStatus.NotContacted => NotContacted,
        CampaignContactStatus.Called when callAnswered != true => Unreached,
        CampaignContactStatus.Closed => Agreed,
        CampaignContactStatus.Lost => Lost,
        _ => InProgress,
    };

    public static Expression<Func<CampaignCustomer, bool>> IsIn(string group) => group switch
    {
        NotContacted => c => c.ContactStatus == CampaignContactStatus.NotContacted,
        Unreached => c => c.ContactStatus == CampaignContactStatus.Called && c.CallAnswered != true,
        Agreed => c => c.ContactStatus == CampaignContactStatus.Closed,
        Lost => c => c.ContactStatus == CampaignContactStatus.Lost,
        _ => c => c.ContactStatus == CampaignContactStatus.AppointmentSet
            || c.ContactStatus == CampaignContactStatus.Met
            || (c.ContactStatus == CampaignContactStatus.Called && c.CallAnswered == true),
    };

    /// <summary>Null when no group is asked for.</summary>
    /// <exception cref="ValidationException">The group is unknown.</exception>
    public static string? Parse(string? group)
    {
        if (string.IsNullOrWhiteSpace(group))
        {
            return null;
        }

        var value = group.Trim().ToUpperInvariant();
        return All.Contains(value) ? value : throw new ValidationException($"group phải là một trong: {string.Join(", ", All)}.");
    }
}
