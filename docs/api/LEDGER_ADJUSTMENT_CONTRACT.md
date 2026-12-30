# Ledger adjustment command

Implemented in source. POST `/verified-results/{resultId}/adjustments` uses a UUID resultId, no query or pagination.
Bearer authentication requires `[HasPermission("verification", "decide", "Dept")]` covering all affected employees.
The token identifies the requesting employee. The caller supplies a different employee's ID to record confirmation.
Since Work Phase 2 the confirmer must be active, have an unlocked account and hold `verification:decide` (`Dept` or wider)
covering every affected employee; otherwise 400 LEDGER_ADJUSTMENT_INVALID. The confirmer does not sign in for this request.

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

## Transaction conflicts (Work Phase 2, P2-5; W02, W17)

A code already in `transaction_event` that comes again from Core with another amount or date opens one `transaction_conflict`
per Core row. The recorded KPI stays and the work code is `NOT_MATCHED` / `TRANSACTION_CONFLICT`.

| Method | Route | Permission | Success |
|---|---|---|---|
| GET | `/transaction-conflicts?status=&page=&pageSize=` | `verification:decide` (`Dept`) | 200 `PagedResult<TransactionConflictDto>`, `OPEN` by default, oldest first |
| POST | `/transaction-conflicts/{id}/resolve` | `verification:decide` (`Dept`) | 200 `TransactionConflictDto` |

The scope covers the department of the Core employee **and** of the employee already credited.

```json
{ "id": "guid", "transactionCode": "GN001", "status": "OPEN",
  "incoming": { "amount": 850000000, "date": "2026-12-20", "employee": { "id": "guid", "code": "NV003", "fullName": "…" } },
  "recorded": { "amount": 800000000, "date": "2026-12-20", "employee": { "id": "guid", "code": "NV003", "fullName": "…" } },
  "verifiedResultId": "guid", "adjusted": false,
  "recordedKpis": [ { "kpiDefinitionId": "guid", "kpiCode": "KPI_LOAN", "employeeId": "guid", "value": 800000000 } ],
  "createdAt": "2026-12-21T08:00:00Z", "resolvedByName": null, "resolvedAt": null, "resolutionNote": null }
```

Resolve takes `{ "note": "…" }` (1–500 trimmed characters) and only closes the conflict; it never writes the ledger. To take the
Core amount, first call `POST /verified-results/{verifiedResultId}/adjustments`; `adjusted` then becomes `true`. The resolver, time and
note are kept in `audit_log` (`TransactionConflict` / `Resolve`), because the table has no columns for them.

| Case | HTTP | `errorCode` |
|---|---|---|
| Missing or too long note, unknown `status` | 400 | `VALIDATION_ERROR` |
| Out of scope, or the caller is one of the two employees | 403 | `FORBIDDEN` |
| Unknown id | 404 | `NOT_FOUND` |
| Already resolved, also when two managers act at once | 409 | `TRANSACTION_CONFLICT_RESOLVED` |
