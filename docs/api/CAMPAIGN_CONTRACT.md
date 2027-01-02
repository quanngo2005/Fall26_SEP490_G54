# Business Campaigns & Batch Work Generator API Contract (SCR-CMP-01 & SCR-CMP-02)

**Ticket:** GB-332 / GN-332  
**Feature:** Business Campaigns Management & Batch Work Generator Workspace  
**Status:** IMPLEMENTED  
**Author:** G54 Engineering  
**Date:** 2026-10-20  

---

## 1. Architectural Overview & Compliance

This contract specifies the canonical backend API for **Business Campaigns (Chiến dịch Kinh doanh)** and the **Batch Work Generator (Công cụ Tự động Sinh Đầu việc Hàng loạt)**, addressing:
- `SCR-CMP-01`: Business Campaigns List & Batch Work Generator (UC20, UC21, UC22, UC24 / UC65, UC66, UC67, UC68, UC69, UC71)
- `SCR-CMP-02`: Campaign Plan Review & Approval (UC23 / UC70)

### Enforced Business Rules (BRs):
- **BR-02 (Campaign Approval):** Department Managers submit plans for Branch Manager review. A Branch Manager may also create and decide their own plan within their scope. Campaign participants cannot decide.
- **BR-08 (KPI Contribution Idempotency):** Every generated task receives an immutable unique UUID and `TSK-` code, ensuring distinct single-event traceability.
- **BR-11 (Server Time Authority):** Task deadlines and campaign periods are anchored to the authoritative server time. Date-only checks (campaign approval against `endDate`, the date in generated `TSK-` codes) use the Vietnam calendar day (UTC+7).
- **BR-12 / BR-12a (Lead Pools & Grace Period):** Campaigns serve as lead distribution pools. Work results submitted within deadlines or grace periods trace back to campaign leads.
- **BR-24 (100% Campaign Allocation Balance):** Campaign target allocations across participants must sum to 100%.
- **BR-25 (7-Day Campaign Lead Exclusivity):** Generated batch tasks record 7-day exclusive access for the assigned employee before being eligible for handover or revocation.
- **BR-26 (BAU vs. Campaign Progress Separation):** Campaign analytics isolate campaign work throughput from routine Business-As-Usual (BAU) operations.
- **BR-41 (Block Work for Inactive/Pending Resignation Staff):** Batch work generation strictly filters out employees whose status is `INACTIVE` or flagged for resignation.

### Conventions:
- **Root Resource:** `/campaigns` (kebab-case plural, no `/api/v1` prefix).
- **Envelope:** `ApiResponse<T>` with standard status codes.
- **Identifiers:** Primary keys are UUIDs (`Guid`); display codes are strings (e.g. `CMP-2026-AUTUMN`, `TSK-AUTUMN-20261020-0001`).
- **Date formats:** ISO-8601 UTC timestamps (`TIMESTAMPTZ`) and `YYYY-MM-DD` for `DateOnly`.

---

## 2. API Endpoints Summary

| Method | Endpoint | Description | Auth / Role |
| :--- | :--- | :--- | :--- |
| `GET` | `/business-objectives` | Lists the business objectives a campaign can be linked to (everything but `CANCELLED`), ordered by code. Feeds the objective dropdown of the plan form. Now served by `BusinessObjectivesController`, see `BUSINESS_OBJECTIVE_CONTRACT.md`. | `[Authorize]` `objective:read` (Dept) |
| `GET` | `/campaigns` | Lists business campaigns with status/objective filters, pagination, and KPI metric summary cards. | `[Authorize]` Dept Mgr, Branch Mgr |
| `GET` | `/campaigns/{id}` | Gets campaign detail including linked objective, configured work types, participants, and progress metrics. | `[Authorize]` Dept Mgr, Branch Mgr |
| `GET` | `/campaigns/{id}/weekly-progress` | Handled and agreed customers at the end of each week (§3.6). | `[Authorize]` `campaign:read` (Dept) |
| `POST` | `/campaigns` | Creates a new campaign plan with participants and work types (Status: `PLANNED`). | `[Authorize]` Dept Mgr |
| `PUT` | `/campaigns/{id}` | Updates an existing campaign plan before or during execution. | `[Authorize]` Dept Mgr |
| `DELETE` | `/campaigns/{id}` | Deletes a planned campaign that has not yet generated any tasks. | `[Authorize]` Dept Mgr |
| `POST` | `/campaigns/{id}/decision` | Reviews and approves or rejects a campaign plan (SCR-CMP-02 / UC23). | `[Authorize]` Branch Mgr |
| `POST` | `/campaigns/{id}/batch-generate-work` | Generates batch work items allocated across participants via Round-Robin, Load Balancing, or Equal Split (SCR-CMP-01 / UC24). | `[Authorize]` Dept Mgr |

---

## 3. Endpoint Specifications

### 3.0 GET `/business-objectives`
`data`: array of business objectives (the shape, the permission and the visibility rules are in `BUSINESS_OBJECTIVE_CONTRACT.md`; it still contains `id`, `code`, `name`, `description`), without `CANCELLED` ones unless `status` is given, ordered by `code`.

---

### 3.1 GET `/campaigns`
Gets paginated list of campaigns with summary metrics.

**Query Parameters:**
- `search` (string, optional): Keyword matching the campaign code or name, ignoring case and Vietnamese accents.
- `status` (string, optional): Filter by `PLANNED`, `RUNNING`, `PAUSED`, `COMPLETED`, `CANCELLED`.
- `objectiveId` (Guid, optional): Filter by Business Objective ID.
- `workTypeId` (Guid, optional): Campaigns of this product (work type).
- `departmentId` (Guid, optional): Campaigns owned by exactly this unit, without its child units. One outside the caller's scope gives an empty list.
- `from`, `to` (`YYYY-MM-DD`, optional, each may be sent alone): Campaigns whose `startDate`–`endDate` overlaps the range. `to` before `from` is `400 VALIDATION_ERROR`.
- `page` (int, optional, default: `1`): 1-based page number.
- `pageSize` (int, optional, default: `20`, max: `100`): Page size.

**Success Response (200 OK):**
```json
{
  "success": true,
  "data": {
    "canCreate": true,
    "canReview": true,
    "businessDate": "2026-10-20",
    "pendingApprovalCount": 1,
    "workTypeOptions": [{ "id": "w1a2b3c4-0000-0000-0000-000000000001", "name": "Mở sổ tiết kiệm" }],
    "departmentOptions": [{ "id": "d1a2b3c4-0000-0000-0000-000000000001", "name": "PGD Cửa Bắc", "level": "DEPARTMENT" }],
    "metrics": {
      "totalCampaigns": 4,
      "runningCampaigns": 3,
      "plannedCampaigns": 1,
      "completedCampaigns": 0,
      "totalTasksGenerated": 1420,
      "totalCompletedTasks": 972,
      "slowCampaignCount": 1
    },
    "campaigns": {
      "items": [
        {
          "id": "c1f2a3b4-0000-0000-0000-000000000001",
          "code": "CMP-2026-AUTUMN",
          "name": "Chiến dịch Tiết kiệm Tri ân Mùa Thu 2026",
          "description": "Huy động vốn tiền gửi dân cư lãi suất ưu đãi quý 4",
          "startDate": "2026-08-01",
          "endDate": "2026-10-31",
          "status": "RUNNING",
          "businessObjectiveId": "b1a2c3d4-0000-0000-0000-000000000001",
          "businessObjectiveCode": "OBJ-2026-HDV",
          "businessObjectiveName": "Tăng trưởng Huy động vốn Bán lẻ 2026",
          "participantsCount": 15,
          "workTypesCount": 2,
          "generatedWorksCount": 650,
          "completedWorksCount": 490,
          "progressPercent": 75.4,
          "timeElapsedPercent": 88.0,
          "paceGap": -12.6,
          "kpiCode": "HDV",
          "kpiName": "Huy động vốn",
          "targetUnit": "tỷ VND",
          "targetValue": 300,
          "actualValue": 66,
          "customerTotal": 200,
          "customerHandled": 120,
          "customerClosed": 40,
          "blockingIssueCount": 0,
          "warningIssueCount": 0,
          "ownerDepartmentName": "PGD Cửa Bắc",
          "ownerDepartmentLevel": "DEPARTMENT",
          "updatedAt": "2026-10-20T10:00:00Z"
        }
      ],
      "totalCount": 1,
      "page": 1,
      "pageSize": 20
    }
  },
  "message": "Lấy danh sách chiến dịch thành công.",
  "traceId": "trace-1234"
}
```

`progressPercent`, `timeElapsedPercent`, `paceGap`, `kpiCode`, `kpiName`, `targetUnit`, `targetValue`, `actualValue` and
`metrics.slowCampaignCount` serve the SCR-PRF-03 campaign card; their definitions are in
`BRANCH_DASHBOARD_CONTRACT.md` section 3 (nullable fields are `null` when the source data is missing, never `0`).
`customerTotal`, `customerHandled` and `customerClosed` are the campaign's customer counts (definitions in §3.2). The list
and the detail compute every one of these figures with the same function, so they are always equal.
`blockingIssueCount` and `warningIssueCount` count the approval issues of a `PLANNED` campaign by `code`, not by person
(§3.4); `0` for any other status.

- `campaigns` is ordered by status (`PLANNED`, `RUNNING`, `PAUSED`, `COMPLETED`, `CANCELLED`), then the latest update first, then `code`.
- `metrics`: the campaign and task counts follow every filter except `status`, so the count of each status tab equals the
  `totalCount` of that tab. `slowCampaignCount` also follows `status`, as before.
- `businessDate`: today by the server (UTC+7), for day counts and period presets on the screen.
- `pendingApprovalCount`: `PLANNED` campaigns the caller can read, whatever the filters.
- `workTypeOptions`: the products of the campaigns the caller can read, by name. `departmentOptions`: the active units the
  caller can filter by (branch and departments; a team only when it owns a campaign), empty when the caller reads at
  `Dept` scope. Neither follows the filters.
- `ownerDepartmentName`, `ownerDepartmentLevel` (`BRANCH | DEPARTMENT | TEAM`): the unit that owns the campaign, both
  `null` when it is not known. The detail (§3.2) returns them too.

---

### 3.2 GET `/campaigns/{id}`
Gets complete campaign details, linked work types, participant rosters, and progress analytics.

**Success Response (200 OK):**
```json
{
  "success": true,
  "data": {
    "id": "c1f2a3b4-0000-0000-0000-000000000001",
    "code": "CMP-2026-AUTUMN",
    "name": "Chiến dịch Tiết kiệm Tri ân Mùa Thu 2026",
    "description": "Huy động vốn tiền gửi dân cư lãi suất ưu đãi quý 4",
    "startDate": "2026-08-01",
    "endDate": "2026-10-31",
    "status": "RUNNING",
    "businessObjective": {
      "id": "b1a2c3d4-0000-0000-0000-000000000001",
      "code": "OBJ-2026-HDV",
      "name": "Tăng trưởng Huy động vốn Bán lẻ 2026",
      "description": "Mục tiêu huy động vốn toàn chi nhánh"
    },
    "workTypes": [
      {
        "workTypeId": "w1a2b3c4-0000-0000-0000-000000000001",
        "code": "WT-CALL-DEP",
        "name": "Tư vấn mở sổ tiết kiệm đến hạn",
        "expectedResult": "Sổ tiết kiệm tái tục hoặc gửi mới",
        "requiredEvidence": "Mã hợp đồng tiền gửi Core Banking",
        "targetUnit": "tài khoản"
      }
    ],
    "participants": [
      {
        "employeeId": "e1f2a3b4-0000-0000-0000-000000000001",
        "employeeCode": "NV-0214",
        "fullName": "Nguyễn Thu Thảo",
        "jobPositionTitle": "Giao dịch viên (UB)",
        "departmentName": "Phòng Khách hàng Cá nhân",
        "assignedTasksCount": 50,
        "completedTasksCount": 42
      }
    ],
    "metrics": {
      "totalWorksCount": 650,
      "completedWorksCount": 490,
      "inExecutionWorksCount": 130,
      "pendingWorksCount": 30,
      "progressPercent": 60.0,
      "timeElapsedPercent": 88.0,
      "daysLeft": 6,
      "customerTotal": 200,
      "customerUnassigned": 15,
      "customerClosed": 42,
      "customerHandled": 120,
      "customerVerified": 36,
      "customerLost": 22
    },
    "kpiName": "Huy động vốn",
    "targetUnit": "tỷ VND",
    "targetValue": 300,
    "actualValue": 66,
    "canGenerateBatchWork": true,
    "canApprove": false,
    "approvalIssues": [],
    "updatedAt": "2026-10-20T10:00:00Z"
  },
  "message": "Lấy thông tin chi tiết chiến dịch thành công.",
  "traceId": "trace-1234"
}
```

`customerTotal`, `customerUnassigned` and `customerClosed` (§5) are the campaign's customer counts: all rows,
rows with no `assigneeEmployeeId`, and rows with `contactStatus = CLOSED`. `0` when the campaign has no imported customers.

- `customerHandled`: customers the bank has actually reached: `contactStatus` is not `NOT_CONTACTED`, and a `CALLED` row
  counts only with `callAnswered = true`. A missed call is not handled. Unassigned customers count in the total only.
- `customerVerified`: `CLOSED` customers whose result is confirmed. When the KPI of the work type takes its number from Core
  (`DataSource = TRANSACTION`), that is a Work with a `MATCHED` transaction code; otherwise a Work that is `VERIFIED` or `DONE`.
  Reopening a Work with a matched code does not lower the count.
- `customerLost`: rows with `contactStatus = LOST`. `customerTotal - customerClosed - customerLost` customers are still open.
- `progressPercent`: `customerHandled / customerTotal × 100` (1 decimal). A campaign without customers uses
  `completedWorksCount / totalWorksCount × 100` instead; `0` without works.
- `timeElapsedPercent`: the same number as in the list (§3.1).
- `daysLeft`: days from the business date to `endDate`; `0` on the last day, negative once it has passed.
- `targetValue`: the campaign's own target; when it has none, the sum of `work.target_value` of its works (`null` when no
  work has one or the campaign has no KPI). `actualValue`: see `BRANCH_DASHBOARD_CONTRACT.md` section 3.
  `kpiName` / `targetUnit` name the KPI both are measured by.
- `ownerDepartmentName`, `ownerDepartmentLevel`: as in the list (§3.1). `createdByName`: who sent the plan, `null` for
  campaigns from before it was recorded. `updatedAt` of a `PLANNED` campaign is the day it was last sent.
- `canGenerateBatchWork`: `true` only when the campaign is `RUNNING`.
- `approvalIssues`: what the plan still needs before approval (§3.4). Empty unless the campaign is `PLANNED`.
- **New customers.** `KPI_NEW_CUST` is credited by the CIF opening, not by Work. Each `RECORDED` credit counts for at most
  one campaign: the one whose customer has the same CIF, is assigned to the credited employee, was assigned no later than
  the opening day (UTC+7), and whose `startDate`–`endDate` contains that day. With several, the latest assignment wins. A
  reversed credit no longer counts. Reading only: no KPI is written. The branch dashboard and the department report
  (`campaignActualValue`) use the same rule.

---

### 3.3 POST `/campaigns`
Creates a new campaign plan.

**Request Body (`CreateCampaignRequestDto`):**
```json
{
  "businessObjectiveId": "b1a2c3d4-0000-0000-0000-000000000001",
  "name": "Gói Vay Mua nhà An Cư Lãi suất Cố định",
  "description": "Tiếp cận khách hàng vay mua nhà dịp cuối năm",
  "startDate": "2026-11-01",
  "endDate": "2026-12-31",
  "targetValue": 60,
  "workTypeIds": [
    "w1a2b3c4-0000-0000-0000-000000000001"
  ],
  "participantEmployeeIds": [
    "e1f2a3b4-0000-0000-0000-000000000001",
    "e1f2a3b4-0000-0000-0000-000000000002"
  ]
}
```

**Success Response (201 Created):**
- Header: `Location: /campaigns/c1f2a3b4-0000-0000-0000-000000000002`
- Body: `ApiResponse<CampaignDetailDto>`

**Code:** the server issues `code` as `CMP-{year of startDate}-{NNN}` (e.g. `CMP-2027-001`), one above the highest number of
that year; codes in another form are ignored. Two requests that race for a number both succeed (up to 3 attempts, then
409 `CONFLICT`). The code never changes afterwards, also when the dates do. A `code` sent by the client is ignored.

**Target (`targetValue`, optional; also on `PUT /campaigns/{id}`):** the result the whole campaign should reach, in the
unit of its KPI (money in VND). Greater than 0 after rounding to 4 decimals and at most `9,999,999,999,999`, otherwise
`400 VALIDATION_ERROR`. On `PUT`, omitting it (or `null`) keeps the stored value, like `workTypeIds`. Once the campaign has left
`PLANNED`, a stored target cannot be changed: another value returns `409 CONFLICT`. A campaign without a target may be
given one once.

### Campaign authorization

- Manager reads require `campaign:read` at `Dept` or wider. Mutations require `campaign:manage` at `Dept` or wider, except the decision endpoint, which requires `Branch` or wider. These rules also apply to campaign customer routes, including import templates and previews.
- The campaign’s owner department is set on creation and stays fixed if the creator transfers. `Dept` covers the caller’s department subtree. `Branch` covers the nearest branch subtree. `All` also covers campaigns with no known department. A caller lacking the minimum permission receives 403. An ID outside the caller’s scope is treated as missing (404).
- `GET /campaigns` scopes metrics and pagination to readable campaigns. Its `data` includes boolean `canCreate` and `canReview` for the caller. In detail, `canApprove` means the caller can review a planned campaign in scope and is not a participant. Approval still validates the campaign dates and linked objective on the server.
- `/my-campaigns` always limits customers to the caller’s own assignments. An unassigned campaign ID is treated as missing (404).

---

### 3.4 POST `/campaigns/{id}/decision` (Approve / Reject Plan - SCR-CMP-02)
Allows approval or rejection with `campaign:manage` at `Branch` scope or wider, for campaigns within the caller’s scope. Creating the campaign does not bar an authorized reviewer from deciding it. Participants cannot decide.

**Request Body (`CampaignDecisionRequestDto`):**
```json
{
  "decision": "APPROVE",
  "note": "Phê duyệt kế hoạch triển khai chiến dịch."
}
```

`note` is optional for `APPROVE` and required for `REJECT` (`400 VALIDATION_ERROR` when blank, nothing is changed).

**Success Response (200 OK):**
```json
{
  "success": true,
  "data": {
    "campaignId": "c1f2a3b4-0000-0000-0000-000000000002",
    "status": "RUNNING",
    "decidedAt": "2026-10-20T12:00:00Z",
    "message": "Đã phê duyệt kế hoạch chiến dịch kinh doanh thành công."
  },
  "message": "Phê duyệt kế hoạch chiến dịch thành công."
}
```

**Checks before approval (`approvalIssues` of `GET /campaigns/{id}`):** `APPROVE` runs the same checks again and returns
`409 CAMPAIGN_NOT_READY`, changing nothing, while a blocking issue remains. `REJECT` does not run them.

| `code` | `isBlocking` | Issue when |
| :--- | :--- | :--- |
| `KPI_MISSING` | `true` | The KPI of the campaign's work type (required first, then earliest) on `startDate` is missing or not a `SUM` KPI. |
| `TARGET_MISSING` | `true` | The campaign has no `targetValue` of its own. |
| `NO_ACTIVE_PARTICIPANT` | `true` | No participant is an `ACTIVE` employee. |
| `POSITION_MISMATCH` | `true` | One row per active participant whose job position is not linked to the work type. |
| `PARTICIPANT_NO_KPI_TARGET` | `false` | One row per active participant without an `ACTIVE` personal target for that KPI in a period overlapping the campaign. Not checked while `KPI_MISSING`. |

```json
{ "code": "POSITION_MISMATCH", "isBlocking": true, "employeeId": "e1f2a3b4-0000-0000-0000-000000000001", "employeeName": "Nguyễn Thu Thảo", "jobPositionTitle": "Giao dịch viên" }
```

The three employee fields are `null` for an issue of the whole plan. The API returns codes only; the client translates them.

A decision writes one audit log entry (`Approve` or `Reject`, with the status and the note) and notifies the active
participants and the campaign's creator, except the reviewer.

---

### 3.5 POST `/campaigns/{id}/batch-generate-work` (Batch Work Generator - SCR-CMP-01)
Generates and idempotently distributes lead tasks to active campaign participants. Only for a `RUNNING` campaign, otherwise
`409 CONFLICT`.

**Request Body (`BatchWorkGeneratorRequestDto`):**
```json
{
  "workTypeId": "w1a2b3c4-0000-0000-0000-000000000001",
  "leadPoolSource": "Pool KH Tiết kiệm đến hạn trong tháng (150 KH)",
  "allocationRule": "ROUND_ROBIN",
  "totalLeadsCount": 150,
  "workTitleTemplate": "Tiếp cận khách hàng tái tục sổ tiết kiệm - {CampaignName}",
  "estimatedHours": 2.0,
  "plannedStartDate": "2026-10-21",
  "plannedEndDate": "2026-10-31",
  "priority": "HIGH",
  "targetEmployeeIds": [],
  "targetValue": 600,
  "leads": [
    {
      "customerCode": "CUST-8801",
      "customerName": "Trần Văn An",
      "note": "Sổ tiết kiệm 500 triệu đáo hạn ngày 25/10"
    }
  ]
}
```

**Expected result (`targetValue`, optional):** the total result the generated works should reach, in the unit of the work type's KPI (`targetUnit` of the work type in `GET /campaigns/{id}`: accounts, VND billion, ...). It must be `>= 0` and at most `9,999,999,999,999`; otherwise `400 VALIDATION_ERROR` and nothing is created. It is split evenly across the generated works (rounded down to 4 decimals, the remainder goes on the last work so the shares add up exactly) and stored in `work.target_value`; each work description also ends with `Mức mong muốn: <value> <unit>.`. When omitted, `work.target_value` stays `null`. `targetUnit` is the unit of the current required KPI of the work type (otherwise the earliest current one), or `null` when it has none.

**Supported Allocation Rules:**
- `ROUND_ROBIN`: Sequential alternating distribution across participants.
- `LOAD_BALANCING`: Dynamically assigns each task to the participant with the fewest active tasks.
- `EQUAL_SPLIT`: Evenly divides lead quota across all participants.

**Success Response (200 OK):**
```json
{
  "success": true,
  "data": {
    "campaignId": "c1f2a3b4-0000-0000-0000-000000000001",
    "campaignCode": "CMP-2026-AUTUMN",
    "totalGenerated": 150,
    "participantCount": 15,
    "tasksPerParticipantAverage": 10.0,
    "generatedTaskCodes": [
      "TSK-AUTUMN-20261020-0001",
      "TSK-AUTUMN-20261020-0002"
    ],
    "leadPoolSource": "Pool KH Tiết kiệm đến hạn trong tháng (150 KH)",
    "generatedAt": "2026-10-20T12:00:00Z",
    "message": "Đã tự động sinh 150 đầu việc và phân bổ thành công cho 15 cán bộ theo quy tắc ROUND_ROBIN."
  },
  "message": "Sinh đầu việc hàng loạt thành công."
}
```

### 3.6 GET `/campaigns/{id}/weekly-progress`

For the chart of actual progress against elapsed time. Read from the contact history, without the contacts taken back.

```json
{
  "customerTotal": 200,
  "customersWithoutHistory": 12,
  "customerAssigned": 192,
  "weeks": [{ "from": "2027-01-04", "to": "2027-01-10", "contacts": 85, "handled": 60, "agreed": 14, "timeElapsedPercent": 14.0, "reached": 57 }]
}
```

- Weeks are seven days from the campaign's start day, up to the week of today or the end day; a campaign that has not started has none.
- Contacts are those about the campaign's customers (`CUSTOMER_CARE_CONTRACT.md` §2.2), with or without a Work, plus the older ones kept on a Work only. Each is read once.
- `customerAssigned` is the number of customers with an assignee today; the chart draws three layers over it: `agreed`, `reached - agreed`, and the rest. `weeks[].reached` adds up the customers talked to at least once (§5.10).
- `contacts` is the number made in that week. `handled` and `agreed` add up since the start: `handled` counts customers reached at least once, `agreed` those whose last contact by then is `AGREED`. Example: a customer agrees in week 2 and changes their mind in week 3; week 2 counts them in `agreed`, week 3 does not.
- `customersWithoutHistory` are handled customers with no such contact, handled before contacts were kept. No week counts them, so the last `handled` plus this number equals the campaign's `customerHandled`.
- Contacts dated outside the campaign count in its first or last week. Outside the caller's campaigns: `404`.

---

## 4. Error Codes & Edge Cases

| Error Code | HTTP Status | Context / Trigger Condition |
| :--- | :--- | :--- |
| `VALIDATION_ERROR` | 400 | Missing required fields, invalid date range (`endDate < startDate`), non-positive lead count. |
| `NOT_FOUND` | 404 | Campaign, BusinessObjective, WorkType, or Employee not found. |
| `CONFLICT` | 409 | No free campaign code after 3 attempts, campaign already completed/cancelled, a change of the target after `PLANNED`, a decision on a campaign that is not `PLANNED`, or batch generation on one that is not `RUNNING`. |
| `CAMPAIGN_NOT_READY` | 409 | `APPROVE` while the plan still has a blocking approval issue (§3.4). |
| `TARGET_ALLOCATION_NOT_100_PERCENT` | 400 | Total allocated target percentage does not sum to 100% (BR-24). |
| `VALIDATION_ERROR` | 400 | Also: work deadline exceeds campaign end date, or campaign end date is earlier than the deadline of already generated works (BR-12). |
| `KPI_ALREADY_CONTRIBUTED` | 409 | Work item already exists or duplicates an existing task ID (BR-08). |
| `MAKER_CANNOT_BE_CHECKER` | 400 | A campaign participant attempted to approve or reject the plan (BR-02). |

---

## 5. Campaign customers

**Status:** IMPLEMENTED (backend). Phase 1 shipped the DAL entity, migration, permission and error codes
(`G54.DAL.Entities.CampaignCustomer`, migration `AddCampaignCustomer`). Phase 2 shipped the Excel import
(`CampaignCustomerImportService`, `CampaignCustomersController` import endpoints). Phase 3 shipped the manager-side
list/allocate/reassign (`CampaignCustomerService`). Phase 4 shipped the employee ("My campaigns") side
(`MyCampaignService`, `MyCampaignsController`) and the campaign detail customer metrics. The frontend is deferred to
a later task per the contract-first rule in `API_CONVENTIONS.md`.

Business rules: to be confirmed by the team (lead rules option 3; BR-25/BR-43 open).

**Revision 2026-11-24 (contract only, backend not yet changed):** a campaign has exactly one product (work type); a `Work` is created for every lead at allocation and its status mirrors the contact status; closing needs a transaction code and submits the Work. §5.0, §5.1, §5.2, §5.4, §5.5 below are the target behaviour; §5.6 and §5.7 are new.

### 5.0 Concept

A campaign holds an imported customer list (CIF, name, phone, note). A customer needs a CIF or a phone number: one without
a CIF (`customerCif = null`) is identified by its phone number and gets its CIF when it is closed. The Dept Manager (campaign owner) imports the
list and splits it across campaign participants (auto rule or manual reassignment). Each participant tracks their
own customers' contact status. A campaign targets **one product** (one work type). Allocating a customer creates its
`Work` (status `NEW`, the campaign's work type, CIF and name); closing the customer with a transaction code submits
that Work, which feeds KPI through the existing submission → verification / Core Banking reconciliation flow (see
`WORK_CONTRACT.md`, `WORK_TRANSACTION_CONTRACT.md`, `SUBMISSION_VERIFICATION_KPI_RESULT_CONTRACT.md`). Contact status
itself never writes KPI; only the reconciled Work does.

### 5.1 Endpoints summary

| Method | Endpoint | Description | Auth / Role |
| :--- | :--- | :--- | :--- |
| `GET` | `/campaigns/{campaignId}/customers` | Lists a campaign's customers with filters and per-assignee status counts. | `[Authorize]` `campaign:read\|manage` (Dept) |
| `GET` | `/campaigns/{campaignId}/customers/import/template` | Downloads the `.xlsx` import template. | `[Authorize]` `campaign:manage` (Dept) |
| `POST` | `/campaigns/{campaignId}/customers/import/preview` | Validates an uploaded customer file without writing. | `[Authorize]` `campaign:manage` (Dept) |
| `POST` | `/campaigns/{campaignId}/customers/import/commit` | Re-validates and commits the same file. | `[Authorize]` `campaign:manage` (Dept) |
| `POST` | `/campaigns/{campaignId}/customers/allocate` | Assigns unassigned customers to active participants by rule. | `[Authorize]` `campaign:manage` (Dept) |
| `PUT` | `/campaigns/{campaignId}/customers/{customerId}/assignee` | Reassigns one customer to another active participant. | `[Authorize]` `campaign:manage` (Dept) |
| `POST` | `/campaigns/{id}/complete` | Completes a `RUNNING` campaign (§5.7). | `[Authorize]` `campaign:manage` (Dept) |
| `POST` | `/campaigns/{id}/cancel` | Cancels a `PLANNED` or `RUNNING` campaign; body `{ "reason": "..." }` required (§5.7). | `[Authorize]` `campaign:manage` (Dept) |
| `GET` | `/my-campaigns` | Lists campaigns where the caller has assigned customers, with per-status counts. | `[Authorize]` `campaign_customer:update` (Own) |
| `GET` | `/my-campaigns/{campaignId}/customers` | Lists the caller's own customers in the campaign. | `[Authorize]` `campaign_customer:update` (Own) |
| `PATCH` | `/my-campaigns/{campaignId}/customers/{customerId}/contact` | Kept for the current screens; records a contact through the same rules as `POST /works/{id}/contacts` (`WORK_CONTRACT.md` §Contacts). A customer without a Work goes through `POST /customers/{id}/contacts` (`CUSTOMER_CARE_CONTRACT.md` §4.4, §5) instead; `CLOSED` then creates the Work, due on the campaign's end date (today when that has passed). | `[Authorize]` `campaign_customer:update` (Own) |
| `POST` | `/my-campaigns/{campaignId}/customers/{customerId}/reopen` | Reopens the caller's own `LOST` customer and its Work. | `[Authorize]` `campaign_customer:update` (Own) |

File endpoints (`import/template`, `import/preview`, `import/commit`) follow the same notation as
`DATA_IMPORT_CONTRACT.md` §`/data-imports/employees/*`: `template` returns `200` with an `.xlsx` body and no
envelope; `preview` and `commit` take a multipart `file` field (`.xlsx`, magic-byte checked, ≤
`SystemParameters:ImportMaxFileMb`, ≤ `ImportMaxRows` data rows) and return `200` with `ApiResponse<ImportPreviewDto>`
/ `ApiResponse<ImportCommitResultDto>`; `commit` adds `Cache-Control: no-store`. Nothing is stored between preview
and commit.

### 5.2 DTOs

`CampaignCustomerDto`:
```json
{
  "id": "cc000000-0000-0000-0000-000000000001",
  "customerCif": "CUST-8801",
  "customerName": "Trần Văn An",
  "phone": "0901234567",
  "note": "Sổ tiết kiệm 500 triệu đáo hạn ngày 25/10",
  "assigneeEmployeeId": "e1f2a3b4-0000-0000-0000-000000000001",
  "assigneeEmployeeName": "Nguyễn Thu Thảo",
  "contactStatus": "CALLED",
  "callAnswered": false,
  "missedCallCount": 2,
  "appointmentAt": null,
  "metAt": null,
  "closedWorkTypeId": null,
  "closedWorkTypeName": null,
  "lostReason": null,
  "lostNote": null,
  "workId": "f0000000-0000-0000-0000-000000000001",
  "workStatus": "IN_PROGRESS",
  "updatedAt": "2026-11-23T10:00:00Z",
  "canReopen": false,
  "nextStepType": "CALL_BACK",
  "nextStepAt": "2026-11-24T02:00:00Z"
}
```

`nextStepType` / `nextStepAt` are the pending next step of the customer's Work, both null when nothing is planned. `appointmentAt` is set only
while a meeting is planned.

`canReopen` is true only for the assignee, on a `LOST` customer of a `RUNNING` campaign they still participate in.

`customerCif` is null while the customer has no CIF; the Work's `customerCif` is null too until then.

The API returns the facts only and the client writes the result line in the language of the screen, with date-times shown like
every other one. `callAnswered` is the answer of the latest call (`null` before the first one), `missedCallCount` counts every missed
call, and `lostNote` is the note typed when the customer became `LOST`.

Request DTOs:
```json
// POST .../customers/allocate (AllocateCampaignCustomersRequestDto)
{ "rule": "ROUND_ROBIN", "employeeIds": ["e1f2a3b4-0000-0000-0000-000000000001"] }

// PUT .../customers/{customerId}/assignee (ReassignCampaignCustomerRequestDto)
{ "employeeId": "e1f2a3b4-0000-0000-0000-000000000002" }

// PATCH my-campaigns/{campaignId}/customers/{customerId}/contact (UpdateCampaignCustomerContactRequestDto)
{
  "status": "CLOSED",
  "callAnswered": null,
  "appointmentAt": null,
  "metAt": null,
  "transactionCodes": ["TX-90001"],
  "note": "KH gửi tiết kiệm 500 triệu",
  "lostReason": null,
  "customerCif": null
}

// the same PATCH, the customer cannot be won
{ "status": "LOST", "lostReason": "REFUSED", "note": "KH đang dùng ngân hàng khác", "mistakenTransactionIds": [] }

// POST my-campaigns/{campaignId}/customers/{customerId}/reopen (ReopenCampaignCustomerRequestDto)
{ "reasonCode": "CLOSED_BY_MISTAKE", "reason": "Bấm nhầm, khách vẫn đang trao đổi" }
```

`mistakenTransactionIds` (optional) applies to `status = LOST` only, any other status with it is `VALIDATION_ERROR`. The rules are those of
`WORK_LIFECYCLE_CONTRACT.md` §6.

Reopen requires both fields: `reasonCode` is `CLOSED_BY_MISTAKE | MORE_WORK`, `reason` has 1–500 characters. The customer returns to the
furthest step recorded before (`MET`, `APPOINTMENT_SET`, `CALLED`, else `NOT_CONTACTED`) and its Work follows (§5.6). `lostReason` and
`lostNote` are cleared; the old values stay in the `REOPENED` activity of the Work.

`lostReason` applies to `status = LOST` only and is required there (§5.3). For `LOST`, `note` (≤1000 chars) is required when
`lostReason` is `OTHER`, optional otherwise, and is stored as `lostNote`: it never replaces the
imported `note`.

`customerCif` applies to `status = CLOSED` only and is required when transaction codes are sent for a customer that has no CIF yet (≤50 chars, trimmed, stored in upper
case). It is written to the customer and its Work before the transaction codes are reconciled, and links the shared Customer of that
CIF. It is ignored for a customer that already has a CIF: closing never changes one. A mistyped CIF is corrected from the Work (`PATCH /works/{id}/customer-cif`, `WORK_TRANSACTION_CONTRACT.md`).

`transactionCodes` applies to `status = CLOSED` only and `note` to `CLOSED` and `LOST`. For `CLOSED`, `transactionCodes` is optional (up to 10 codes, same format and
rules as `POST /works/{workId}/transactions`): a customer may agree before there is a transaction, and the codes are then added from the Work; `note` is optional (≤1000 chars) and is appended to the Work description.
`workTypeId` is no longer accepted: the product is the campaign's work type. The `closedWorkTypeId` / `closedWorkTypeName`
fields of `CampaignCustomerDto` are kept and are set to the campaign's work type when the customer is closed.

`rule` is one of `ROUND_ROBIN | LOAD_BALANCING | EQUAL_SPLIT` (same semantics as
`BatchWorkGeneratorRequestDto.allocationRule` in §3.5); `employeeIds` optional (defaults to all active participants).
Import endpoints reuse `ImportPreviewDto` / `ImportCommitResultDto` (`G54.BLL/Dtos/DataImport/DataImportDtos.cs`);
the import row columns are `Customer CIF`, `Tên khách hàng*`, `Số điện thoại`, `Ghi chú`. The former header `Customer CIF*` is still accepted.

`handled` (same definition as `customerHandled` in §3.2) is returned per employee next to `assigned` / `closed` in
`summary.byAssignee[]` of `GET /campaigns/{id}/customers`, and next to `totalAssigned` / `closed` in `GET /my-campaigns`.
A `LOST` customer is handled, never closed: it moves `progressPercent`, not the campaign's result or any KPI.

`summary.byLostReason[]` of `GET /campaigns/{id}/customers` counts the `LOST` customers of the whole campaign by reason, in the
shape of `byStatus`: `[{ "status": "REFUSED", "count": 9 }, ...]`, always the five reasons of §5.3 in that order.

### 5.3 Enum wire values

`contactStatus` (`campaign_contact_status`): `NOT_CONTACTED | CALLED | APPOINTMENT_SET | MET | CLOSED | LOST`. `CLOSED` and
`LOST` are final results: the contact update refuses them. A `LOST` customer can be reopened (§5.2), a `CLOSED` one cannot.

`lostReason`: `REFUSED | UNREACHABLE | NOT_ELIGIBLE | ALREADY_HAS_PRODUCT | OTHER`.

### 5.4 Error codes

| Error Code | HTTP Status | Context / Trigger Condition |
| :--- | :--- | :--- |
| `CAMPAIGN_CUSTOMER_CLOSED` | 409 | The customer row already has a final result (`CLOSED` or `LOST`) and a contact update or a reassignment was attempted. |
| `CAMPAIGN_CUSTOMER_NOT_LOST` | 409 | Reopen of a customer that is not `LOST`, including the second of two overlapping requests. |
| `CAMPAIGN_CUSTOMER_CIF_TAKEN` | 409 | On `CLOSED`: the `customerCif` sent for a customer without a CIF already belongs to another customer of the campaign. Nothing is saved. |
| `CAMPAIGN_NOT_RUNNING` | 409 | Import: the campaign is not `PLANNED` or `RUNNING`. Allocate, reassign, contact update and reopen: the campaign is not `RUNNING`. |
| `WORK_TYPE_NOT_IN_CAMPAIGN` | 400 | The campaign's work type is inactive at close time. |
| `CAMPAIGN_HAS_ASSIGNMENTS` | 409 | `PUT /campaigns/{id}`: changing the work type or removing a participant while the campaign already has customers assigned or Works generated. Reassign first. |
| `CAMPAIGN_WORK_LOCKED` | 409 | A generic Work endpoint (status change, hand over, result submission, transaction codes) was called on a **lead Work** (a Work referenced by `campaign_customer.work_id`) whose customer is not `CLOSED`, or a status change / hand over on any lead Work (two exceptions: §5.6). |
| `WORK_TRANSACTION_LIMIT` / `WORK_TRANSACTION_DUPLICATE` | 400 / 409 | On `CLOSED`: more than 10 codes, or a code already used by another Work (rejected immediately). |
| `CAMPAIGN_NOT_COMPLETABLE` | 409 | `complete`/`cancel` on a campaign whose status does not allow it (§5.7). |
| `EMPLOYEE_NOT_PARTICIPANT` | 400 | The target employee of allocate/reassign is not an active participant of the campaign; or, on a contact update, the caller is no longer an active participant (removed from the campaign or `INACTIVE`, BR-41). |
| `NOT_FOUND` | 404 | Campaign or customer row not found, or the customer row does not belong to the caller (own-scope PATCH). |
| `VALIDATION_ERROR` | 400 | Missing required field for the target status (e.g. `callAnswered` for `CALLED`, `appointmentAt` for `APPOINTMENT_SET`, `metAt` for `MET`, `transactionCodes` for `CLOSED`, `customerCif` for `CLOSED` when the customer has no CIF, `lostReason` for `LOST`, `note` for `LOST` with reason `OTHER`), an unknown `lostReason`, a `LOST` note over 1000 characters, `mistakenTransactionIds` with another status than `LOST`, a reopen without a valid `reasonCode` and `reason`, more than 2000 unassigned customers on allocate, or an invalid/non-`.xlsx` import file. |

### 5.5 Validation

- `customerCif` optional, ≤50 chars, unique within the campaign (case per import rules). A row needs `customerCif` or `phone` (`REQUIRED_FIELD` otherwise). Among the customers without a CIF, `phone` is unique within the campaign; customers with a CIF may share a phone number.
- `customerName` required, ≤200 chars; `phone` digits/`+`/space, 9–15 digits, stored without spaces and with a leading `+84` replaced by `0`; `note` optional, ≤1000 chars.
- An import row matches an existing customer by CIF first, then by phone among the customers without a CIF. A match updates name/phone/note only — assignment and status are kept; a row with a CIF that matched by phone also gives the customer (and its Work) that CIF. A row without a CIF never matches a customer that has one. When two rows of a file fit the same customer by phone, the row without a CIF takes it. Within a file, a repeated CIF, or a repeated phone among the rows without a CIF, is `DATA_IMPORT_DUPLICATE`.
- Import only when the campaign is `PLANNED` or `RUNNING`; max rows match the employee import cap.
- Allocate and reassign only when the campaign is `RUNNING`: customers may be imported before approval, not split. An import never assigns an employee or creates a Work. Allocate only assigns customers with no current assignee; reassign is refused for a `CLOSED` or `LOST` row and requires the target employee to be an active participant.
- A contact update row must belong to the caller (own scope), the campaign must be `RUNNING`, and the caller must still be an active participant (a removed or `INACTIVE` participant keeps the rows but cannot update them).
- A customer is held by one employee of the campaign at a time. Only that employee updates the row, and only a reassignment by a manager changes who it is. Allocate, reassign and contact update lock the customer row before reading it, so of two overlapping requests the second sees the result of the first: the former assignee gets `NOT_FOUND`, a second final result gets `CAMPAIGN_CUSTOMER_CLOSED`, and a second allocate skips customers that are already assigned. The rule is per campaign: two campaigns may give the same customer to different employees.
- No further contact updates once a row is `CLOSED` or `LOST`, with one exception: a `CLOSED` customer whose Work has no transaction code may still become `LOST` (the customer changed their mind). A `LOST` row takes updates again after it is reopened. `LOST` is reachable from every open status, including `NOT_CONTACTED`.
- `LOAD_BALANCING` counts open customers only, so a `CLOSED` or `LOST` customer adds no load.
- A campaign has exactly one work type: `POST /campaigns` and `PUT /campaigns/{id}` require `workTypeIds` of length 1. `batch-generate-work` requires its `workTypeId` to be the campaign's work type (`WORK_TYPE_NOT_IN_CAMPAIGN` otherwise) and no longer adds a work type to the campaign; its Works have no lead and are not locked. Campaigns that already hold several work types are cleaned by a data migration (§5.6).
- Allocate and reassign create no Work (§5.6); reassign moves the one a customer already has. A shared customer without an active owner gets the employee as `owner`. Reassigning a row that already has a contact status keeps the status and all recorded values.
- `CLOSED` without `transactionCodes` leaves the Work `IN_PROGRESS`. With codes, in one database transaction it records them on the Work, submits the Work (`WorkAction.Submit`, allowed from `NEW`/`IN_PROGRESS`/`REJECTED`/`OVERDUE`) and sets the status. A code not yet present in the Core Banking import leaves the Work in `SUBMITTED` until reconciliation (accepted). The Work description is `Nguồn: chiến dịch {code} - {name}. Mã KH: {cif}, Tên KH: {customerName}. Sản phẩm: {workTypeName}.` (`chưa có CIF` in place of a missing CIF), followed by ` Ghi chú: {note}` from the customer note or the close note.
- Import of an existing customer updates name/phone/note of a row that is not final and updates the Work's `customerName`, title and description with it; a `CLOSED` or `LOST` row is never updated.
- File endpoints accept `.xlsx` only, signature-checked, within the configured size/row limits.
- A CIF already stored as a shared Customer the caller can see (credited by a CIF event to an RM of a department the caller manages, or linked to a lead of a campaign the caller manages) with a different name — after trimming, collapsing spaces, Unicode NFC and ignoring case — still imports. The Customer keeps its stored name, the campaign row keeps the file name, and the row carries a `CUSTOMER_NAME_MISMATCH` warning: in preview `rows[].warnings`, in commit `warnings: [{ rowNumber, warnings: [...] }]` (same `{ column, code, message }` shape as errors; the field is omitted or null when there is none). Customers known only from campaigns outside the caller's scope are never compared or revealed.

### 5.6 Work mirror

A customer gets one `Work` (`campaign_customer.work_id`, unique where not null) when they agree (`CUSTOMER_CARE_CONTRACT.md`
§4.4), until then `workId` and `workStatus` are null. Reassign moves `assigneeEmployeeId`. The Work carries the campaign's
work type, CIF, name, `plannedStartDate = today` and the deadline given with the agreement (the campaign's `endDate` from the
older screen). A Work with this link is a **lead Work**. The rows below other than `CLOSED` only concern the Works of customers
who have not agreed that the migration kept because they had a code, a submission or an appeal.

| `contactStatus` | `Work.status` |
| :--- | :--- |
| `NOT_CONTACTED` | `NEW` |
| `CALLED`, `APPOINTMENT_SET`, `MET` | `IN_PROGRESS` |
| `CLOSED` without a code | `IN_PROGRESS` |
| `CLOSED` with codes | `SUBMITTED` (then follows the normal verification / reconciliation outcome) |
| `LOST`: `REFUSED`, `ALREADY_HAS_PRODUCT` | `DONE`, `outcome = REFUSED` |
| `LOST`: `UNREACHABLE` | `CANCELLED`, `outcome = UNREACHABLE` |
| `LOST`: `NOT_ELIGIBLE` | `CANCELLED`, `outcome = NOT_ELIGIBLE` |
| `LOST`: `OTHER` | `CANCELLED`, `outcome = DISCONTINUED` |

- `LOST` sets `completedAt` and records one `WorkActivity` (`CLOSED` or `STOPPED`). While a result is waiting for a decision (`SUBMITTED`) it is refused with `WORK_INVALID_STATE` (409).
- A lead Work changes status only through `/my-campaigns/...`; `PATCH /works/{id}/status` and hand over return `CAMPAIGN_WORK_LOCKED`. Two exceptions, for the assignee and only while the customer is `CLOSED`: reopening the Work from `VERIFIED` or `DONE`, and closing it again (`DONE` with `outcome = SUCCESS`) from `IN_PROGRESS` or `OVERDUE`. Result submission and `POST/DELETE /works/{id}/transactions` are allowed from My Work only once the customer is `CLOSED` (re-submit after `REJECTED`, or adding a code to a legacy Work). Removing the last code of a `SUBMITTED` lead Work takes it back to `IN_PROGRESS`. Closing the Work as a success also needs at least one code or one submitted result. The customer stays `CLOSED`; `CampaignCustomerDto.workStatus` lets the list show `Kết quả bị từ chối` with a link to the Work.
- Works created by `batch-generate-work` or manually with a `businessCampaignId` have no lead and keep the normal Work rules.
- Lead Works created since 2027-01-02 have a deadline and count as any Work; older ones without `plannedEndDate` stay out of every overdue / on-time count. Both count toward KPI once verified.
- Notifications: allocating customers sends one aggregate notification per employee (`Bạn được giao {n} khách hàng trong chiến dịch {code}`), never one per Work.
- My Work gets a `campaignId` filter; campaign Works are not shown in the default tab.
- The existing rule that `campaign.endDate` cannot be earlier than a generated Work's deadline stays (it only concerns Works with a date, i.e. not lead Works).
- Allocation limit per request: at most **2000** customers per allocate request (above that: `VALIDATION_ERROR`); Work codes are issued sequentially for the whole batch in one go.
- Works that allocation created before the customer agreed, in campaigns that have not ended, were closed as `CREATED_BY_MISTAKE` by the `CloseUnagreedLeadWorks` migration (`CUSTOMER_CARE_CONTRACT.md` §7). They are in no list and no count.
- Legacy data: a migration (a) keeps exactly one `CampaignWorkType` per campaign (the work type used by most of its Works, ties by the oldest link); (b) keeps Works created at close under the old flow (their customer is `CLOSED`, so the assignee adds the transaction code from My Work); (c) creates a lead Work for every customer that is assigned, not `CLOSED` and has no Work; (d) clears `plannedEndDate` of existing lead Works. Verified Works and their KPI are untouched.

### 5.7 Campaign lifecycle

| Action | From | To | Effect on Works |
| :--- | :--- | :--- | :--- |
| `POST /campaigns/{id}/complete` | `RUNNING` | `COMPLETED` | Works not yet `SUBMITTED` become `CANCELLED` (`WorkAction.Cancel`); `SUBMITTED` and later are kept, and so is every Work whose customer is `CLOSED`. Allowed with unclosed customers. |
| `POST /campaigns/{id}/cancel` | `PLANNED`, `RUNNING` | `CANCELLED` | Same as complete. Body `{ "reason": "..." }`, required, ≤1000 chars, stored in the audit log. |

- Both run in one transaction and are refused with `CAMPAIGN_NOT_COMPLETABLE` (409) from any other status.
- The campaign is **never completed automatically**. When `endDate` has passed and the campaign is still `RUNNING`, the system sends the campaign owner a notification asking them to complete it.
- Pause/Resume is out of scope for now. While a campaign is not `RUNNING`, employees still read their customers but cannot update them (`CAMPAIGN_NOT_RUNNING`).

### 5.8 Groups and Core counts

Every customer is in exactly one of five groups, returned as `group` on each customer and accepted as `?group=` by `GET /campaigns/{id}/customers` and `GET /my-campaigns/{id}/customers`. An unknown group returns `400`.

| `group` | Rule |
| :--- | :--- |
| `NOT_CONTACTED` | `contactStatus` `NOT_CONTACTED` |
| `UNREACHED` | `CALLED` without an answer |
| `IN_PROGRESS` | `CALLED` with an answer, `APPOINTMENT_SET`, `MET` |
| `AGREED` | `CLOSED` |
| `LOST` | `LOST` |

`summary` of the first endpoint and every item of `GET /my-campaigns` also return:

- `byGroup`: the five groups in this order, in the shape of `byStatus`. Only customers with an assignee are counted, so the groups add up to `total - unassigned`.
- `waitingCore`: agreed customers of a transaction product with at least one code sent and none matched yet.
- `coreConfirmed`: the same rule as `customerVerified` in §3.2.

Example: 40 customers agreed, 30 have codes, Core confirmed 22. Then `AGREED` is 40, `waitingCore` 8 and `coreConfirmed` 22; the other 10 have no code yet.

### 5.9 Customer in another campaign

A customer whose CIF is also in another `RUNNING` campaign of the same branch with the same product, and not `LOST` there, is flagged. This is a warning, it never blocks.

- `otherCampaigns` on each customer: the names of those campaigns, null when there is none.
- Import: the row carries the warning `CUSTOMER_IN_OTHER_CAMPAIGN` in the shape of `CUSTOMER_NAME_MISMATCH` (§5.5) and is still imported.
- A campaign of another branch is not named and gives no warning, so the check never tells who else knows the customer.

### 5.10 Campaign detail screen

**Figures.** Progress divides by all customers; every rate divides by the customers with an assignee.

| Figure | Rule |
| :--- | :--- |
| Handled | `customerHandled` (§3.2). `LOST` counts, whatever the reason. |
| Reached | Talked to at least once: a contact that was answered, or a current status that needs one. `LOST` for `UNREACHABLE` alone is not reached. A later missed call never takes it away. |
| Agreement rate | `closed / assigned` |
| Conversion rate | `confirmed / assigned`, `confirmed` being `customerVerified` (§3.2) |

**`GET /campaigns/{id}`** adds to `metrics`: `customerAssigned`, `customerReached`, `customerWaitingCore`; and to the campaign: `canManage` (may edit, import, allocate, complete or cancel it), `endedAt` and `endReason` (when it was completed or cancelled and the reason typed; null before), and `byDepartment[]`: `departmentId`, `departmentName`, `assigned`, `reached`, `closed`, `confirmed`, `actualValue` (the part of the campaign's `actualValue` credited to employees of the department). `byDepartment` is null unless the caller reads campaigns at branch scope or wider: a department manager never receives it.

**`GET /campaigns/{id}/customers`** also accepts `departmentId` (department of the assignee) and `lostReason` (§5.3); an unknown reason returns `400`. Each customer adds:

| Field | Meaning |
| :--- | :--- |
| `lastContactAt` | Latest contact about this invitation, null when there is none |
| `workCode`, `workKpi` | Code and KPI status (`WORK_CONTRACT.md`) of the Work, null until the customer agrees |
| `pendingSubmissionId` | The result waiting for review, null when there is none |
| `canReassign` | The caller may give the customer to someone else now |
| `reassignBlock` | Why an agreed customer cannot move: `WORK_ENDED` or `SUBMISSION_PENDING`; null otherwise |

`summary` adds:

- `filtered`: `{ "total": 40, "byGroup": [...] }`, counted with every filter of the list except `status` and `group`, for the strip above the list.
- `byAssignee[]`: `departmentId`, `departmentName`, `reached`, `confirmed`, `appointmentLate` (still invited, next step before today), `unattended` (still invited, nothing planned, more than `customerUnattendedDays` since the last contact, or since the assignment when never contacted).

**`GET /campaigns/{id}/customers/receivers`** (`campaign:manage`, Dept) lists the participants for the allocate and change-owner dialogs: `[{ "employeeId", "employeeCode", "employeeName", "inviting": 34, "canReceive": true }]`. `inviting` counts customers neither agreed nor lost in every `RUNNING` campaign. `canReceive` is false for an employee who is no longer active.

**`POST /campaigns/{id}/customers/allocate`** also accepts:

```json
{ "rule": "LOAD_BALANCING", "employeeIds": ["..."], "customerIds": ["..."], "assignments": [{ "customerId": "...", "employeeId": "..." }] }
```

- `customerIds`: allocate only these; omitted means every unassigned customer. `assignments`: customers given to a chosen person; the rule splits the others. A customer picked by hand must be in `customerIds` when both are sent.
- A customer in either list that has an assignee by now returns `409 CAMPAIGN_CUSTOMER_ALREADY_ASSIGNED`, and nothing is saved. A customer of another campaign returns `404`; a chosen person who is not an active participant returns `400 EMPLOYEE_NOT_PARTICIPANT`.
- `LOAD_BALANCING` starts from `inviting` above and adds the customers picked by hand.

**`PUT /campaigns/{id}/customers/{customerId}/assignee`** also accepts an agreed customer while the Work is open and no result waits for review; the customer and the Work move together. Otherwise `409 CAMPAIGN_CUSTOMER_CLOSED`. Codes already matched stay credited to the previous employee. A `LOST` customer never moves.

**`GET /works?waitingCore=true`** keeps works whose customer is counted in `waitingCore` (§5.8). The "By work" view calls `GET /works` and `GET /works/summary` with `campaignId` and `customerStage=AGREED`.
