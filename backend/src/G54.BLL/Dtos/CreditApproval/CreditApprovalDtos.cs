namespace G54.BLL.Dtos.CreditApproval;

// KPI-CALC P3D-01: one approval per Work, with its matched disbursements.
public sealed record PutCreditApprovalRequestDto(
    string DossierCode, decimal ApprovedLimit, DateOnly ApprovedOn, string ConfirmationSource);

public sealed record CloseCreditApprovalRequestDto(DateOnly ClosedOn);

public sealed record CreditTrancheDto(string TransactionCode, DateOnly TransactionDate, decimal Amount);

public sealed record CreditApprovalDto(
    Guid WorkId, string DossierCode, decimal ApprovedLimit, DateOnly ApprovedOn, string ConfirmationSource,
    string Status, DateOnly? ClosedOn, decimal Disbursed, decimal Remaining, IReadOnlyList<CreditTrancheDto> Tranches);
