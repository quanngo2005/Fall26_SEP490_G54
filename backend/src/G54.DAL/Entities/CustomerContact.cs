namespace G54.DAL.Entities;

/// <summary>Values of <see cref="WorkActivity.Channel"/> (varchar with <c>ck_work_activity_channel</c>).</summary>
public static class ContactChannel
{
    public const string Call = "CALL";
    public const string Message = "MESSAGE";
    public const string Meeting = "MEETING";
}

/// <summary>Values of <see cref="WorkActivity.ContactResult"/> (varchar with <c>ck_work_activity_contact_result</c>).</summary>
public static class ContactResult
{
    public const string NoAnswer = "NO_ANSWER";
    public const string Talked = "TALKED";
    public const string Agreed = "AGREED";
    public const string Lost = "LOST";
}

/// <summary>Values of <see cref="Work.NextStepType"/> (varchar with <c>ck_work_next_step</c>).</summary>
public static class ContactNextStep
{
    public const string CallBack = "CALL_BACK";
    public const string Appointment = "APPOINTMENT";
    public const string SendDocuments = "SEND_DOCUMENTS";
}
