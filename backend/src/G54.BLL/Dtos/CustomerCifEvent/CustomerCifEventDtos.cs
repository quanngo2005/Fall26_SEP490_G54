namespace G54.BLL.Dtos.CustomerCifEvent;

// KPI-CALC CT14: revoking the opening evidence reverses its NEW_CUST credit with a reason.
public sealed record ReverseCifCreditRequestDto(string Reason);

// KPI-CALC P3D-06: opening evidence is independent of campaign assignments.
public sealed record RecordCifOpeningRequestDto(
    string Cif, string? FullName, DateOnly CifOpenedOn, Guid CreditedEmployeeId,
    string CreationEventSource, string CreationEventReference);

public sealed record CustomerCifEventResultDto(
    Guid CustomerId, string EventStatus, string Status, Guid? CreditId, string? Reason);
