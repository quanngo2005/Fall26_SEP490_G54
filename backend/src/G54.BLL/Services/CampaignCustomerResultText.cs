using System.Globalization;
using G54.BLL.Common.Extensions;
using G54.DAL.Entities;

namespace G54.BLL.Services;

/// <summary>
/// Derives the human-readable <c>resultText</c> for a <see cref="CampaignCustomer"/> row
/// (docs/api/CAMPAIGN_CONTRACT.md §5.2). Never stored verbatim; computed on every read so Phase 4 (the employee
/// "my customers" / contact update screen) can reuse the exact same text as the manager list.
/// </summary>
public static class CampaignCustomerResultText
{
    /// <summary>The wire values of <c>lostReason</c> (CAMPAIGN_CONTRACT.md §5.3), in display order, with their text.</summary>
    internal static readonly IReadOnlyList<(string Code, string Text)> LostReasons =
    [
        ("REFUSED", "từ chối"),
        ("UNREACHABLE", "không liên lạc được"),
        ("NOT_ELIGIBLE", "không đủ điều kiện"),
        ("ALREADY_HAS_PRODUCT", "đã dùng sản phẩm"),
        ("OTHER", "khác"),
    ];

    public static string Compute(
        CampaignContactStatus status,
        bool? callAnswered,
        int missedCallCount,
        DateTimeOffset? appointmentAt,
        DateTimeOffset? metAt,
        string? closedWorkTypeName,
        string? lostReason = null,
        string? lostNote = null)
    {
        if (status == CampaignContactStatus.Lost)
        {
            var text = $"Không thành công: {LostReasons.FirstOrDefault(r => r.Code == lostReason).Text}";
            return lostNote is null ? text : $"{text} ({lostNote})";
        }

        if (status == CampaignContactStatus.Closed)
        {
            return $"Đã chốt được sản phẩm {closedWorkTypeName}";
        }

        if (status == CampaignContactStatus.Met)
        {
            return $"Đã gặp vào {FormatDateTime(metAt)}";
        }

        if (status == CampaignContactStatus.AppointmentSet)
        {
            return $"Đã hẹn gặp vào {FormatDateTime(appointmentAt)}";
        }

        if (status == CampaignContactStatus.Called && callAnswered == true)
        {
            return "Gọi thành công";
        }

        if (missedCallCount > 0)
        {
            return $"Không nghe máy {missedCallCount} lần";
        }

        return "Chưa liên hệ";
    }

    private static string FormatDateTime(DateTimeOffset? value) =>
        value?.ToOffset(TimeProviderExtensions.BusinessUtcOffset).ToString("dd/MM/yyyy HH:mm", CultureInfo.InvariantCulture) ?? string.Empty;
}
