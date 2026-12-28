# Work Transaction Reconcile Contract

Status: **IMPLEMENTED** (PR 3, 4/11/2026) - verified by unit tests and by the migration + seed on PostgreSQL; HTTP exchange not yet verified against a running API.

Planned Phase 2 changes (one KPI write path, review queue): `WORK_LIFECYCLE_CONTRACT.md` sections 3-4.

Follows `API_CONVENTIONS.md`. Imports are described in `TRANSACTION_IMPORT_CONTRACT.md`.

## Rules

- An employee attaches up to **10** transaction codes to a work they are assigned to. A code can belong to one work only (409 `WORK_TRANSACTION_DUPLICATE`); the 11th code is 409 `WORK_TRANSACTION_LIMIT`.
- Each code has its own status:

| Status | Meaning |
| --- | --- |
| `IN_REVIEW` | The code is not in any import yet, or it cannot be credited yet (`reason` holds the error code, e.g. `KPI_TARGET_NOT_ASSIGNED`, `KPI_AGGREGATION_NOT_SUPPORTED`). Retried on the next import. |
| `MATCHED` | Imported code, the imported employee is the work's assignee, `product_code` equals `WorkType.ProductCode` and the customer / referral checks below pass. KPI is credited immediately. `reason` is `null`, or `REFERRER_NOT_CREDITED` when the referrer's share was skipped (see Referral). |
| `NOT_MATCHED` | Final. `reason` is `EMPLOYEE_MISMATCH`, `PRODUCT_MISMATCH`, `CUSTOMER_MISMATCH`, `TRANSACTION_BEFORE_HANDOVER`, `REFERRER_MISMATCH`, `METRIC_TYPE_MISMATCH` or `NO_IMPORT_TIMEOUT`. Only `NO_IMPORT_TIMEOUT` is retried by a later import; `CUSTOMER_MISMATCH` is retried when the CIF is corrected (see below). |

- Adding a code moves the work to `SUBMITTED` (from `NEW`, `IN_PROGRESS`, `OVERDUE`). The work becomes `DONE` only when **all** its codes are `MATCHED`; otherwise it stays `SUBMITTED`. No new work status.
  A `REJECTED` work keeps `REJECTED` when a code is added or matched, and the KPI is still credited (`WORK_LIFECYCLE_CONTRACT.md` §3.7). A `VERIFIED` work also becomes `DONE` once all its codes match.
- A code points to the work's open submission (`submission_id`); when all codes match, the open submissions they point to become `APPROVED` (§3.4–3.5).
- A matched code credits **every** KPI mapped to the work type, each with its own value: `work_type_kpi.value_source` = `COUNT` (default, credits 1) or `AMOUNT` (credits the file's `amount`). The multiplier is applied only when the KPI is scored. SUM, RATIO (uses the file's `denominator`) and AVG are supported; `NO_AGGREGATION` is never credited (code stays `IN_REVIEW`, reason `KPI_AGGREGATION_NOT_SUPPORTED`).
- Reconcile runs when a code is added and after every `POST /transaction-imports`. After an import it retries **every** `IN_REVIEW` code that has an imported row in any batch, not only codes of the new batch, so a code left `IN_REVIEW` (locked period, missing target) is matched by the next import once the cause is fixed. It is idempotent: one matched code writes one ledger entry.
- Timeout: a code that is `IN_REVIEW` with no imported row in any batch for `reconcilePendingDays` (system parameter, default 7, counted from when the code was added) becomes `NOT_MATCHED` / `NO_IMPORT_TIMEOUT`; the assignee and their manager get a `TRANSACTION_MISMATCH` notification. The check runs in the work-overdue sweep. Codes of cancelled work and codes waiting with an imported row (`reason` set) never time out. A later import that contains the code still reconciles it as usual; the employee may also remove the code and enter another one.
- Transaction codes are trimmed and upper-cased when stored (both work codes and imported codes) and compared ignoring case, so `tx0001` and `TX0001` are the same code (and a duplicate on add).
- Checks, in order: employee (`EMPLOYEE_MISMATCH`), product (`PRODUCT_MISMATCH`), customer, then referral.
  - **Customer:** when the work has a `customerCif` and the file row has a customer code, they must be equal (trimmed,
    ignoring case), otherwise `CUSTOMER_MISMATCH`. A work without `customerCif` is not checked.
  - **Referral (BR-07):** the referrer is the work's latest `ACCEPTED` handover (`fromEmployee`, its `referrerSharePercent`).
    Without a handover, the file's Refer ID is the referrer with the default 30 % share (a Refer ID equal to the
    assignee is ignored). With a handover:
    - a transaction dated before the handover day (`handoverAt` at UTC+7) is `TRANSACTION_BEFORE_HANDOVER`;
    - a Refer ID naming someone other than the handover's referrer is `REFERRER_MISMATCH` (to be fixed by the manager).
  - The referrer gets `share %` of every KPI value and the assignee the rest. A referrer without an active target for a
    KPI (e.g. a Teller referring a term deposit has no `KPI_TERM_DEP` target) does not block the code: the assignee still
    gets their share, the referrer's share is not credited and the code is `MATCHED` with reason
    `REFERRER_NOT_CREDITED`. A missing target of the assignee still keeps the code `IN_REVIEW` (`KPI_TARGET_NOT_ASSIGNED`).
- Amount and date are never declared by the employee (only the code is entered): an `AMOUNT` KPI is credited with the
  Core Banking `amount` and the progress date is the Core Banking date. Not supported: a negative contribution (e.g.
  `KPI_CASA` = deposits − withdrawals) and per-customer counting (`KPI_NEW_CUST`, `KPI_CROSS_SELL`).
- A matched code is the only way to credit these KPIs: the manual verification only confirms the dossier (`WORK_LIFECYCLE_CONTRACT.md` §3).
- **Late import of a carried-over result** (see `EVALUATION_PERIOD_CONTRACT.md` §7): when the work's latest
  `result_submission` has `carried_over_to_period_id` set (its original period locked while the result was still
  `SUBMITTED`/`UNDER_REVIEW`), the credit uses the carried-over period's `StartDate` as the progress/target-lookup
  date instead of the imported transaction's own date, whenever the transaction date falls before that period's
  start. This lets the ledger post into the period the result now belongs to instead of its original (now locked)
  period, so matching a code for such a work does **not** fail with 409 `PERIOD_LOCKED`. A transaction for a work
  with no carried-over result is unaffected: still credited (or blocked) against its own transaction date, and
  still 409 `PERIOD_LOCKED` when that period is `LOCKED`/`CLOSED`.

## Endpoints (authenticated; only the work's assignee, otherwise 403)

| Method | Route | Purpose |
| --- | --- | --- |
| GET | `/works/{workId}/transactions` | List the codes. |
| POST | `/works/{workId}/transactions` | Body `{ "transactionCodes": ["TX1", "TX2"] }`. Adds and reconciles. |
| DELETE | `/works/{workId}/transactions/{transactionId}` | Remove a code that is not `MATCHED` (409 `WORK_INVALID_STATE` otherwise). |

All three return `ApiResponse<WorkTransactionsDto>`:

```json
{ "workId": "guid", "workStatus": "SUBMITTED",
  "kpi": { "status": "CONFIRMED", "matchedCount": 1, "totalCount": 1, "reason": null },
  "items": [ { "id": "guid", "transactionCode": "TX1", "status": "MATCHED", "reason": null, "updatedAt": "..." } ] }
```

Errors: 400 `VALIDATION_ERROR` (no codes, code over 100 characters), 401, 403, 404, 409 `WORK_INVALID_STATE`, `WORK_TRANSACTION_LIMIT`, `WORK_TRANSACTION_DUPLICATE`.

### `PATCH /works/{workId}/customer-cif` — correct a mistyped CIF

Body `{ customerCif, reason }`: `customerCif` ≤50 characters, trimmed and stored in upper case, different from the current one; `reason`
required, ≤500 characters. Returns the same body as `GET /works/{workId}/transactions`, after reconciliation.

- Permission `work:update` (Own), and the caller must be the assignee; otherwise 403.
- Allowed while the work has a CIF, is not `VERIFIED`, `DONE` or `CANCELLED`, and **none of its codes is `MATCHED`**. After that the CIF is
  corrected through an adjustment request (Phase 5), not here.
- In one database transaction: `work.customerCif` and the CIF of its campaign customer (with the Customer link and the CIF named in the
  work's description) change together; an activity `CIF_CORRECTED` records the old CIF, the new CIF and the reason; codes that are
  `CUSTOMER_MISMATCH` or `IN_REVIEW` are reconciled again and credited like any other code when they match.
- The Customer record of the old CIF is not changed and no NEW_CUST credit is created. For a campaign customer, a CIF not known yet gets a
  pending Customer, as closing a customer does.

| `errorCode` | HTTP | When |
|---|---|---|
| `VALIDATION_ERROR` | 400 | Missing or too long `customerCif` / `reason`, or the CIF the work already has |
| `CAMPAIGN_CUSTOMER_CIF_TAKEN` | 409 | Another customer of the same campaign has this CIF. Nothing is saved; the department manager handles it |
| `WORK_CUSTOMER_CIF_LOCKED` | 409 | The work is confirmed or cancelled, has no CIF, or already has a matched code |

## Data

- `work_transaction` (new): work, code (unique), status, reason, `imported_transaction_id` (unique).
- `work_type_kpi.value_source` (new, default `COUNT`, existing rows backfilled by the column default).
- `verified_work_result.verification_id` is now nullable and `work_transaction_id` links import-credited entries; the `validate_work_result_item` trigger accepts either source.
- Seed (`seed_dev_data.sql`): a demo import batch and NV004 works in `MATCHED` (DONE), `NOT_MATCHED` and `IN_REVIEW` states.