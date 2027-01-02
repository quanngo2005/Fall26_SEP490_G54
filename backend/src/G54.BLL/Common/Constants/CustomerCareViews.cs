namespace G54.BLL.Common.Constants;

/// <summary>The views of "My customers" (docs/api/CUSTOMER_CARE_CONTRACT.md §4.1).</summary>
public static class CustomerCareViews
{
    public const string Today = "TODAY";
    public const string Late = "LATE";
    public const string Due = "DUE";
    public const string Never = "NEVER";
    public const string Inviting = "INVITING";
    public const string Using = "USING";
    public const string Everyone = "ALL";

    public static readonly IReadOnlyList<string> All = [Today, Late, Due, Never, Inviting, Using, Everyone];
}

/// <summary>Why a customer needs a contact, the most urgent first.</summary>
public static class CustomerCareReasons
{
    public const string AppointmentLate = "APPOINTMENT_LATE";
    public const string AppointmentToday = "APPOINTMENT_TODAY";
    public const string NotContacted = "NOT_CONTACTED";
    public const string NoFollowUp = "NO_FOLLOW_UP";

    public static readonly IReadOnlyList<string> All = [AppointmentLate, AppointmentToday, NotContacted, NoFollowUp];
}

public static class CustomerTimelineKinds
{
    public const string Contact = "CONTACT";
    public const string WorkCreated = "WORK_CREATED";
    public const string ResultSubmitted = "RESULT_SUBMITTED";
}
