namespace G54.BLL.Dtos.LedgerAdjustment;

// KPI-CALC F5: amounts are raw ledger values.
public sealed record LedgerAdjustmentRequestDto(
    string Kind, Guid KpiDefinitionId, decimal? NewValue, Guid? ToEmployeeId,
    string Reason, Guid ConfirmedByEmployeeId);

public sealed record LedgerAdjustmentDto(
    Guid Id, string Kind, Guid OriginalResultId, Guid? ReplacementResultId,
    Guid KpiDefinitionId, Guid FromEmployeeId, Guid? ToEmployeeId, decimal ValueBefore,
    decimal ValueAfter, string Reason, Guid RequestedBy, Guid ConfirmedBy,
    DateOnly BusinessDate, DateTimeOffset CreatedAt);
