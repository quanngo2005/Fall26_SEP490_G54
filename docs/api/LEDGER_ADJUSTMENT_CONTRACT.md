# Ledger adjustment command

Implemented in source. POST `/verified-results/{resultId}/adjustments` uses a UUID resultId, no query or pagination.
Bearer authentication requires `[HasPermission("verification", "decide", "Dept")]` covering all affected employees.
The token identifies the requesting employee. The caller supplies a different existing employee's ID to record confirmation.
This command does not independently authenticate the confirmer.

The body requires kind (AMOUNT_CORRECTION, CANCELLATION or EMPLOYEE_TRANSFER), kpiDefinitionId and confirmedByEmployeeId
(UUIDs), and reason (1–500 trimmed characters). Only corrections require newValue (decimal 18,4).
Both raw and weighted values must fit the ledger's decimal precision.
Only transfers require toEmployeeId (UUID). Omit unused fields or pass null. The KPI must identify one line.

```json
{"kind":"AMOUNT_CORRECTION","kpiDefinitionId":"aaaaaaaa-aaaa-4aaa-8aaa-aaaaaaaaaaaa","newValue":800000000,"reason":"Điều chỉnh số tiền","confirmedByEmployeeId":"bbbbbbbb-bbbb-4bbb-8bbb-bbbbbbbbbbbb"}
```

HTTP 200 returns ApiResponse<LedgerAdjustmentDto>. IDs are UUIDs, amounts are raw decimals (20,4),
businessDate is a local date and createdAt is a UTC timestamp. Only replacementResultId (cancellation)
and toEmployeeId (non-transfer) may be null. Cancellation removes the entire result. Transfers preserve the amount.
The unique verification and transaction references move to the replacement, linked to the invalid original by this audit row.

```json
{"success":true,"status":200,"data":{"id":"cccccccc-cccc-4ccc-8ccc-cccccccccccc","kind":"AMOUNT_CORRECTION","originalResultId":"dddddddd-dddd-4ddd-8ddd-dddddddddddd","replacementResultId":"eeeeeeee-eeee-4eee-8eee-eeeeeeeeeeee","kpiDefinitionId":"aaaaaaaa-aaaa-4aaa-8aaa-aaaaaaaaaaaa","fromEmployeeId":"ffffffff-ffff-4fff-8fff-ffffffffffff","toEmployeeId":null,"valueBefore":1000000000,"valueAfter":800000000,"reason":"Điều chỉnh số tiền","requestedBy":"11111111-1111-4111-8111-111111111111","confirmedBy":"bbbbbbbb-bbbb-4bbb-8bbb-bbbbbbbbbbbb","businessDate":"2026-12-21","createdAt":"2026-12-21T08:00:00Z"}}
```

Framework authentication and permission errors use 401/403 ProblemDetails. Service failures use ApiResponse.Fail.
400 covers malformed input or LEDGER_ADJUSTMENT_INVALID, 403 insufficient scope, 404 NOT_FOUND for missing result,
409 LEDGER_ADJUSTMENT_ALREADY_APPLIED, LEDGER_ADJUSTMENT_INVALID (invalid source), KPI_TARGET_NOT_ASSIGNED,
PERIOD_LOCKED or MONTH_HARD_LOCKED. Unexpected failures return 500.
