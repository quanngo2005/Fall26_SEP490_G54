# Work credit approval · P3D-01/02 · AUDIT-D02 B

Backend routes under `/works/{workId}/credit-approval` require bearer authentication.
`workId` is a UUID. No query parameters or pagination. Dates use YYYY-MM-DD and business today (UTC+7).
All body fields are required and non-null.

- GET has no body. Requires `[HasPermission("work", "read", "Own")]`; within it, only the active assignee can read.
- PUT creates or replaces an ACTIVE approval. Requires `[HasPermission("verification", "decide", "Dept")]`
  covering the assignee's department (Dept/Branch subtree or All). The work type must map at least
  one KPI with RequiresCreditApproval. Both strings are trimmed and must contain 1–100 characters.
  approvedLimit is a positive decimal(20,4) at least equal to disbursed. approvedOn cannot be in the future.

```json
{"dossierCode":"HS-01","approvedLimit":3000000000,"approvedOn":"2026-11-01","confirmationSource":"Core Banking"}
```

- POST `/works/{workId}/credit-approval/close` uses the same permission and scope as PUT.
  closedOn must fall between approvedOn and business today inclusive. Records the caller account and
  closes the dossier without crediting the unused limit. Neither operation changes work status or SLA.

```json
{"closedOn":"2026-11-04"}
```

All three return HTTP 200 with ApiResponse<CreditApprovalDto>, including PUT on first recording.
Status is ACTIVE (closedOn null) or CLOSED (closedOn set). Tranches include only MATCHED imports,
ordered by date then code. Amounts have up to four fractional digits. Disbursed sums the amounts,
and remaining always equals approvedLimit minus disbursed, even after closure.

```json
{"success":true,"status":200,"traceId":"example","data":{"workId":"9bc394cb-11ae-4091-b4e0-ce86513428bc","dossierCode":"HS-01","approvedLimit":3000000000,"approvedOn":"2026-11-01","confirmationSource":"Core Banking","status":"CLOSED","closedOn":"2026-11-04","disbursed":1000000000,"remaining":2000000000,"tranches":[{"transactionCode":"GD-01","transactionDate":"2026-11-02","amount":1000000000}]}}
```

Framework challenges and denials use 401/403 ProblemDetails. Service failures use ApiResponse.Fail.
400 VALIDATION_ERROR covers invalid fields or dates, 401 covers missing/inactive identity,
403 FORBIDDEN covers ownership or scope, 404 NOT_FOUND covers missing work or approval (GET/close).
409 CONFLICT covers non-credit PUT, CREDIT_LIMIT_EXCEEDED covers insufficient limit,
and CREDIT_DOSSIER_CLOSED covers edits or repeated closure. Unexpected errors return 500.

```json
{"success":false,"status":409,"errorCode":"CONFLICT","message":"Công việc này không thuộc nghiệp vụ tín dụng."}
```
