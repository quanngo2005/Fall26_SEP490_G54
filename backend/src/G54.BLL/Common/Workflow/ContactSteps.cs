using G54.DAL.Entities;

namespace G54.BLL.Common.Workflow;

/// <summary>Which contacts an invitation accepts at its current step (docs/api/CUSTOMER_CARE_CONTRACT.md §5).</summary>
internal static class ContactSteps
{
    public const string MeetingNeedsAppointment = "MEETING_NEEDS_APPOINTMENT";
    public const string AppointmentNeedsCall = "APPOINTMENT_NEEDS_CALL";
    public const string AgreeNeedsTalk = "AGREE_NEEDS_TALK";

    /// <summary>Why the contact is refused, or null when it is allowed.</summary>
    public static string? LockReason(CampaignContactStatus current, string channel, string result, string? nextStepType, bool hasTalked)
    {
        if (channel == ContactChannel.Meeting && current is CampaignContactStatus.NotContacted or CampaignContactStatus.Called)
        {
            return MeetingNeedsAppointment;
        }

        if (result == ContactResult.Agreed && channel == ContactChannel.Message && !hasTalked)
        {
            return AgreeNeedsTalk;
        }

        return result == ContactResult.NoAnswer && nextStepType == ContactNextStep.Appointment && current == CampaignContactStatus.NotContacted
            ? AppointmentNeedsCall
            : null;
    }
}
