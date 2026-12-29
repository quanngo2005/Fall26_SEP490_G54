using G54.BLL.Common.Exceptions;
using G54.BLL.Common.Extensions;
using G54.DAL.Entities;

namespace G54.BLL.Common.Workflow;

/// <summary>
/// What a contact with a customer leads to (docs/api/WORK_CONTRACT.md §3.7). The employee reports the channel, the result and
/// the next step; the contact status always follows from them.
/// </summary>
internal static class ContactFlow
{
    /// <summary>The request value that clears the plan.</summary>
    public const string NoNextStep = "NONE";

    private const int SlotMinutes = 30;

    private static readonly TimeOnly FirstSlot = new(7, 0);
    private static readonly TimeOnly LastSlot = new(20, 30);
    private static readonly string[] NextSteps = [ContactNextStep.CallBack, ContactNextStep.Appointment, ContactNextStep.SendDocuments];

    internal readonly record struct Plan(string Type, DateTimeOffset At);

    /// <summary>
    /// The plan after the contact. Nothing requested keeps a plan that is not due yet, except the meeting that has just
    /// taken place.
    /// </summary>
    public static Plan? NextPlan(Plan? pending, string? channel, string result, string? requestedType, DateTimeOffset? requestedAt, DateTimeOffset now)
    {
        if (result is ContactResult.Agreed or ContactResult.Lost)
        {
            return requestedType is null or NoNextStep
                ? null
                : throw new ValidationException("Khách đã có kết quả cuối thì không đặt bước tiếp theo.");
        }

        if (requestedType is null)
        {
            var hasJustMet = channel == ContactChannel.Meeting && result == ContactResult.Talked;
            return pending is { } plan && plan.At > now && !(hasJustMet && plan.Type == ContactNextStep.Appointment) ? plan : null;
        }

        if (requestedType == NoNextStep)
        {
            return null;
        }

        if (!NextSteps.Contains(requestedType))
        {
            throw new ValidationException($"nextStep.type phải là một trong: {NoNextStep}, {string.Join(", ", NextSteps)}.");
        }

        if (result == ContactResult.NoAnswer && requestedType != ContactNextStep.CallBack)
        {
            throw new ValidationException("Chưa liên lạc được khách thì chỉ đặt được lịch gọi lại.");
        }

        return new Plan(requestedType, RequireSlot(requestedAt, now));
    }

    /// <summary>A customer never returns to not contacted, and one who was met stays met; a meeting status lasts only as long as the meeting is planned.</summary>
    public static CampaignContactStatus NextStatus(CampaignContactStatus current, string? channel, string result, Plan? plan) => result switch
    {
        ContactResult.Agreed => CampaignContactStatus.Closed,
        ContactResult.Lost => CampaignContactStatus.Lost,
        _ when current == CampaignContactStatus.Met || (channel == ContactChannel.Meeting && result == ContactResult.Talked) => CampaignContactStatus.Met,
        _ when plan?.Type == ContactNextStep.Appointment => CampaignContactStatus.AppointmentSet,
        _ => CampaignContactStatus.Called,
    };

    private static DateTimeOffset RequireSlot(DateTimeOffset? requested, DateTimeOffset now)
    {
        if (requested is not { } at)
        {
            throw new ValidationException("Bước tiếp theo cần ngày giờ (nextStep.at).");
        }

        var time = TimeOnly.FromTimeSpan(at.ToOffset(TimeProviderExtensions.BusinessUtcOffset).TimeOfDay);
        if (time < FirstSlot || time > LastSlot || time.Ticks % TimeSpan.FromMinutes(SlotMinutes).Ticks != 0)
        {
            throw new ValidationException($"Giờ hẹn phải từ {FirstSlot:HH\\:mm} đến {LastSlot:HH\\:mm}, cách nhau {SlotMinutes} phút.");
        }

        return at > now ? at.ToUniversalTime() : throw new ValidationException("Giờ hẹn phải sau thời điểm hiện tại.");
    }
}
