namespace G54.DAL.Entities;

/// <summary>KPI-CALC F4 (P3D-04): channels a transaction event can be recorded from; informational, never part of the key.</summary>
public static class TransactionChannel
{
    public const string Manual = "MANUAL";
    public const string Import = "IMPORT";
}

/// <summary>
/// KPI-CALC F4 (P3D-04/05): one business transaction, recorded once whichever channel (manual result or Core Banking
/// import) reached it first. The normalized code is unique; a later record with other data becomes a
/// <see cref="TransactionConflict"/> instead of a second credit.
/// </summary>
public sealed class TransactionEvent
{
    public Guid Id { get; set; }
    public string TransactionCode { get; set; } = null!;
    public decimal Amount { get; set; }
    public DateOnly TransactionDate { get; set; }
    public Guid EmployeeId { get; set; }
    public Guid VerifiedWorkResultId { get; set; }
    public string FirstChannel { get; set; } = null!;
    public DateTimeOffset CreatedAt { get; set; }
}

public static class TransactionConflictStatus
{
    public const string Open = "OPEN";
    public const string Resolved = "RESOLVED";
}

/// <summary>KPI-CALC F4 (P3D-05): same code, different amount or date. The recorded event is kept; nothing is added.</summary>
public sealed class TransactionConflict
{
    public Guid Id { get; set; }
    public string TransactionCode { get; set; } = null!;
    public string Channel { get; set; } = null!;
    public decimal IncomingAmount { get; set; }
    public DateOnly IncomingDate { get; set; }
    public decimal RecordedAmount { get; set; }
    public DateOnly RecordedDate { get; set; }
    public Guid? ResultSubmissionId { get; set; }
    public Guid? ImportedTransactionId { get; set; }
    public string Status { get; set; } = TransactionConflictStatus.Open;
    public DateTimeOffset CreatedAt { get; set; }
}

public static class CreditApprovalStatus
{
    public const string Active = "ACTIVE";
    public const string Closed = "CLOSED";
}

/// <summary>
/// KPI-CALC F1 (AUDIT-D02): minimal approval record of a credit Work — dossier code, approved limit, approval date,
/// confirmation source and active/closed state. Work has none of these today. Repayment never restores the limit.
/// </summary>
public sealed class CreditApproval
{
    public Guid Id { get; set; }
    public Guid WorkId { get; set; }
    public string DossierCode { get; set; } = null!;
    public decimal ApprovedLimit { get; set; }
    public DateOnly ApprovedOn { get; set; }
    public string ConfirmationSource { get; set; } = null!;
    public string Status { get; set; } = CreditApprovalStatus.Active;
    public DateOnly? ClosedOn { get; set; }
    public Guid? ClosedBy { get; set; }
    public Guid CreatedBy { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }
    public Work Work { get; set; } = null!;
}

public static class CustomerEventStatus
{
    public const string Pending = "PENDING";
    public const string Verified = "VERIFIED";
    public const string Invalid = "INVALID";
}

/// <summary>
/// KPI-CALC F6 (P3D-06/07, Customer architecture B): one Customer per normalized CIF, bank-wide; a customer without a CIF yet
/// is known by phone number (CUSTOMER_CARE_CONTRACT.md §2.1). Identity plus the minimal
/// evidence of the CIF opening. Campaign import creates PENDING customers without evidence; only VERIFIED evidence earns
/// NEW_CUST, once, through <see cref="CustomerKpiCredit"/>.
/// </summary>
public sealed class Customer
{
    public Guid Id { get; set; }
    public string? Cif { get; set; }
    public string? FullName { get; set; }

    /// <summary>Unique among the customers without a CIF.</summary>
    public string? Phone { get; set; }

    /// <summary>Who looks after the customer; allocating or handing over a Work does not change it.</summary>
    public Guid? OwnerEmployeeId { get; set; }

    /// <summary>The plan outside any campaign, one of <see cref="ContactNextStep"/>; set together with <see cref="NextStepAt"/>.</summary>
    public string? NextStepType { get; set; }

    public DateTimeOffset? NextStepAt { get; set; }
    public DateOnly? CifOpenedOn { get; set; }
    public Guid? CreditedEmployeeId { get; set; }
    public string? CreationEventSource { get; set; }
    public string? CreationEventReference { get; set; }
    public string EventStatus { get; set; } = CustomerEventStatus.Pending;
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset? UpdatedAt { get; set; }
    public Employee? CreditedEmployee { get; set; }
    public Employee? OwnerEmployee { get; set; }
}

public static class CustomerKpiCreditStatus
{
    public const string Recorded = "RECORDED";
    public const string Reversed = "REVERSED";
}

/// <summary>KPI-CALC F6: the single NEW_CUST credit of a Customer (unique while RECORDED), with its ledger row.</summary>
public sealed class CustomerKpiCredit
{
    public Guid Id { get; set; }
    public Guid CustomerId { get; set; }
    public Guid EmployeeId { get; set; }
    public Guid TargetAssignmentId { get; set; }
    public Guid ActualProgressId { get; set; }
    public DateOnly ProgressDate { get; set; }
    public decimal Value { get; set; }
    public string Status { get; set; } = CustomerKpiCreditStatus.Recorded;
    public DateTimeOffset RecordedAt { get; set; }
    public DateTimeOffset? ReversedAt { get; set; }
    public Guid? ReversedBy { get; set; }
    public string? ReversalReason { get; set; }
}

public static class LedgerAdjustmentKind
{
    public const string AmountCorrection = "AMOUNT_CORRECTION";
    public const string Cancellation = "CANCELLATION";
    public const string EmployeeTransfer = "EMPLOYEE_TRANSFER";
}

/// <summary>
/// KPI-CALC F5 (AUDIT-D01): a traced correction of a verified result — the original is invalidated (the database trigger
/// takes its value out of the ledger) and, unless cancelled, a replacement result carries the corrected value or employee.
/// </summary>
public sealed class LedgerAdjustment
{
    public Guid Id { get; set; }
    public string Kind { get; set; } = null!;
    public Guid OriginalResultId { get; set; }
    public Guid? ReplacementResultId { get; set; }
    public Guid KpiDefinitionId { get; set; }
    public Guid FromEmployeeId { get; set; }
    public Guid? ToEmployeeId { get; set; }
    public decimal ValueBefore { get; set; }
    public decimal ValueAfter { get; set; }
    public string Reason { get; set; } = null!;
    public Guid RequestedBy { get; set; }
    public Guid ConfirmedBy { get; set; }
    public DateOnly BusinessDate { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
}
