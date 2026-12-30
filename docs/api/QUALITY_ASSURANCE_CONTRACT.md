# Quality Assurance Contract

Trạng thái: gắn cờ chất lượng, yêu cầu làm lại (rework) và QA re-verify mẫu 5% (BR-32) **đã triển khai** (backend). Unit-test với InMemory (`QualityAssuranceServiceTests`); chưa chạy qua HTTP / Postgres thật, chưa có frontend.

Mọi response dùng envelope `ApiResponse` (xem `API_CONVENTIONS.md`). Entity: `quality_flag`, `qa_sample`. Migration: `AddQualityAssurance`.

## 1. Khái niệm

- **Quality flag**: QA gắn cờ một kết quả **đã duyệt** (`result_submission.status = APPROVED`). Cờ gắn vào submission và truy ngược ra nhân viên nộp (`employeeId`).
- **Rework**: QA gửi công việc về cho nhân viên làm lại.
- **QA sample**: khi verifier **duyệt thủ công** một kết quả (`POST /verifications/{id}/decision` = `APPROVED`), hệ thống bốc ngẫu nhiên 5% và tạo một mẫu `PENDING` cho QA kiểm tra lại. Mỗi submission tối đa một mẫu. Tỷ lệ là hằng số `RandomQaSamplingPolicy.SampleRate` (chưa có bảng system parameter). Việc bốc mẫu độc lập với người duyệt, không ảnh hưởng hay phạt người duyệt.

## 2. Vòng đời

```
quality_flag:  OPEN ──request-rework──▶ REWORK_REQUESTED
                 └────dismiss─────────▶ DISMISSED

qa_sample:     PENDING ──decision PASSED──▶ PASSED
                  └──────decision FAILED──▶ FAILED  (tạo quality_flag, tuỳ chọn rework ngay)
```

- `REWORK_REQUESTED`, `DISMISSED`, `PASSED`, `FAILED` là trạng thái cuối. Chuyển sai trạng thái là 409.
- Mỗi submission chỉ có **một cờ OPEN** tại một thời điểm (409 nếu gắn thêm).
- Người thao tác **không được là nhân viên nộp kết quả**: 403 `FORBIDDEN`.

## 3. Rework làm gì

`POST /quality-flags/{id}/request-rework` (hoặc `decision` `FAILED` kèm `requestRework: true`), trong một transaction serializable:

1. `verified_work_result` còn `VALID` của submission → `INVALID` + `invalidated_at`. Trigger Postgres `invalidate_source_actual_progress` trừ phần đóng góp khỏi `actual_progress` (xem `AlignRelationshipsWithErd`), nên điểm KPI của công việc này bị rút lại.
2. `work.status` → `IN_PROGRESS` (action `Rework` của `WorkStateMachine`, cho phép từ `VERIFIED` và `DONE`). Nhân viên nộp lại như bình thường (submission mới, `SubmissionNo` + 1); submission cũ giữ `APPROVED` làm lịch sử.
3. Cờ → `REWORK_REQUESTED` (`reworkComment`, `reworkRequestedAt`).
4. Thông báo `REWORK_REQUESTED` (liên kết `WORK`) cho nhân viên nộp và người được giao việc.

Điều kiện / lỗi:

| Tình huống | Lỗi |
|---|---|
| Submission không `APPROVED` | 409 `VERIFICATION_INVALID_STATE` |
| Không còn verified result `VALID` | 409 `VERIFICATION_INVALID_STATE` |
| Công việc ở trạng thái không thể mở lại (vd `CANCELLED`) | 409 `VERIFICATION_INVALID_STATE` |
| Tiến độ KPI thuộc kỳ đã khoá | 409 `PERIOD_LOCKED` |

Duyệt lại sau rework chỉ xác nhận hồ sơ, không ghi KPI. Từ Work Phase 2, KPI đến từ dòng Core nên rework không trừ phần đã khớp Core; rework chỉ gỡ KPI do duyệt tay ghi trước đó. Bản nộp do Core duyệt (`approvedBy = CORE`) không có verified result nên trả 409 `VERIFICATION_INVALID_STATE`.

## 4. Quyền

| Endpoint | Quyền (`resource:action`, scope) |
|---|---|
| `POST /submissions/{submissionId}/quality-flags` | `quality_flag:create`, `All` |
| `GET /quality-flags`, `GET /quality-flags/{id}` | `quality_flag:read`, `All` |
| `POST /quality-flags/{id}/request-rework` | `quality_flag:rework`, `All` |
| `POST /quality-flags/{id}/dismiss` | `quality_flag:dismiss`, `All` |
| `GET /qa-samples` | `qa_sample:read`, `All` |
| `POST /qa-samples/{id}/decision` | `qa_sample:decide`, `All` |

Migration tạo role `QA` (nếu chưa có) và cấp toàn bộ sáu quyền trên cho `QA`, `ADMIN`, `SYSTEM_ADMIN`. Từ 24/12/2026 (TC-A02) seed chỉ để `SYSTEM_ADMIN` giữ hai quyền xem `quality_flag:read` và `qa_sample:read`.

## 5. Endpoint

### GET /qa-queue

Hàng đợi gộp cho màn SCR-REV-06: cờ chất lượng và mẫu 5% **chưa sinh cờ** (mẫu `FAILED` hiện qua cờ của nó). Quyền `quality_flag:read`.

Query: `tab` (`PENDING` mặc định / `CONFIRMED` / `REJECTED`), `kind` (`FLAG` / `SAMPLE`), `departmentId` (gồm phòng con), `periodId` (mục tạo trong kỳ), `search` (mã `QA-0331` hoặc `331`, mã/tên công việc, mã/tên nhân viên), `page`, `pageSize` (tối đa 100).

Tab: `PENDING` = cờ `OPEN` + mẫu `PENDING`; `CONFIRMED` = cờ `DISMISSED` + mẫu `PASSED`; `REJECTED` = cờ `REWORK_REQUESTED`. `PENDING` xếp theo hạn sớm nhất. Trả `{ items, totalCount, page, pageSize, counts: { pending, confirmed, rejected }, departments: [{ id, name }] }`; `counts` tính theo các bộ lọc khác nhưng không theo `tab`, `departments` là mọi phòng có mục QA (để bộ lọc phòng không cần quyền đọc phòng ban).

Mỗi item: `kind`, `id`, `code` (`QA-0331`, số lấy từ một sequence chung cho cờ và mẫu), `source` (`RANDOM_SAMPLE` / `MANUAL_FLAG` / `SAMPLE_FAILED`), `resultSubmissionId`, `submissionNo`, `workId`, `workCode`, `workTitle`, `employeeId`, `employeeCode`, `employeeName`, `departmentName`, `tab`, `status`, `severity`, `createdAt`, `dueAt`. **Hạn** = lúc tạo + 5 ngày (`QaQueueService.ReviewDays`), chưa lưu riêng.

### GET /qa-queue/{kind}/{id}

`kind` = `FLAG` hoặc `SAMPLE`. Trả `{ item, reason, submissionComment, submittedAt, jobPositionTitle, evidences: [{ id, fileName, fileSize, mimeType }], transactions: [{ transactionCode, status, reason, importBatchFileName, productCode, amount, transactionDate }], versions, verificationHistory, qaReview }`.

- `versions` (SCR-REV-02, UC85): mọi `result_submission` của cùng công việc, `submissionNo` giảm dần: `{ id, submissionNo, status, submittedAt, comment, evidences: [{ id, fileName, fileSize, mimeType }] }`. `evidences` ở gốc là tệp của submission đang được QA xem.
- `verificationHistory`: mọi lần duyệt của các submission đó, mới nhất trước: `{ submissionNo, roundNo, decision, comment, verifiedAt, verifierName }` (`decision` theo từ vựng `/verifications/{id}/history`: `APPROVED` / `REJECTED` / `REVISION_REQUIRED` / `PENDING`).
- `qaReview`: `{ reviewedByName, reviewedAt, dismissReason, reworkComment, reworkRequestedAt }`. Cờ: người và thời điểm dismiss / yêu cầu làm lại (`null` khi còn `OPEN`). Mẫu: chỉ `reviewedByName`, `reviewedAt` (nhận xét của mẫu là `reason`).

Chỉ đọc, cùng quyền `quality_flag:read`. Tệp bằng chứng mở qua `GET /evidence/{id}/preview`; quyền `quality_flag:read` đủ để QA xem bằng chứng của kết quả đã duyệt (không cần `verification:decide`). `transactions` là mã giao dịch của công việc đối chiếu với file import (panel "Đối soát").

### POST /submissions/{submissionId}/quality-flags → 201

```json
{ "reason": "Số liệu trên chứng từ không khớp với báo cáo.", "severity": "MEDIUM" }
```

`reason` bắt buộc, 10–2000 ký tự. `severity`: `LOW` / `MEDIUM` (mặc định) / `HIGH`. Trả `QualityFlagDto`.

### GET /quality-flags

Query: `status` (`OPEN` / `REWORK_REQUESTED` / `DISMISSED`), `employeeId`, `page` (1), `pageSize` (20, tối đa 100). Mới nhất trước. Trả `PagedResult<QualityFlagDto>`.

### POST /quality-flags/{id}/request-rework → 200

```json
{ "comment": "Làm lại báo cáo và đính kèm chứng từ." }
```

`comment` bắt buộc, 10–2000 ký tự. Trả `QualityFlagDto`.

### POST /quality-flags/{id}/dismiss → 200

```json
{ "reason": "Đã đối chiếu lại, chứng từ khớp với báo cáo." }
```

`reason` bắt buộc, 10–2000 ký tự sau khi bỏ khoảng trắng đầu/cuối (400 `VALIDATION_ERROR` nếu thiếu hoặc sai độ dài, REV-06-M3). Lưu vào `dismiss_reason` cùng người và thời điểm xử lý. Trả `QualityFlagDto`.

### GET /qa-samples

Query: `status` (`PENDING` / `PASSED` / `FAILED`), `page`, `pageSize`. `PENDING` lên trước, rồi mới nhất trước. Trả `PagedResult<QaSampleDto>`.

### POST /qa-samples/{id}/decision → 200

```json
{ "result": "FAILED", "comment": "Chứng từ không hợp lệ.", "severity": "HIGH", "requestRework": true }
```

- `result`: `PASSED` hoặc `FAILED`.
- `FAILED`: `comment` bắt buộc (10–2000 ký tự); tạo `quality_flag` liên kết mẫu (`severity` mặc định `MEDIUM`); `requestRework: true` gửi công việc về làm lại ngay trong cùng lời gọi.
- `PASSED` kèm `requestRework: true` là 400.

Trả `{ "sample": QaSampleDto, "flag": QualityFlagDto | null }`.

## 6. DTO

`QualityFlagDto`: `id`, `resultSubmissionId`, `submissionNo`, `workId`, `workCode`, `workTitle`, `employeeId`, `employeeCode`, `employeeName`, `flaggedByEmployeeId`, `flaggedByName`, `qaSampleId`, `severity`, `reason`, `status`, `reworkComment`, `reworkRequestedAt`, `dismissReason`, `reviewedByName`, `reviewedAt`, `createdAt`. `reviewedByName` / `reviewedAt` là QA đã dismiss hoặc yêu cầu làm lại (cột `reviewed_by_employee_id`, `reviewed_at`, migration `AddQualityFlagReviewTrail`).

`QaSampleDto`: `id`, `resultSubmissionId`, `submissionNo`, `workId`, `workCode`, `workTitle`, `employeeId`, `employeeCode`, `employeeName`, `status`, `sampledAt`, `reviewedByEmployeeId`, `reviewedByName`, `reviewedAt`, `comment`, `qualityFlagId`.

## 7. Chưa làm / lưu ý

- Frontend: màn hàng chờ và màn quyết định QA (`/qa-queue`, xem `FE_STATUS.md`). Phần còn thiếu: tự khóa màn sau 5 phút không thao tác (mockup), hạn xử lý theo kỳ, chuyển cấp (escalated).
- Tỷ lệ 5% là hằng số, chưa đọc từ system parameter.
- Hiện **mọi** công việc đều đi qua duyệt thủ công (API tạo work bắt buộc có WorkType, chưa có luồng work không thuộc WorkType), nên mẫu 5% bốc trên mọi lần duyệt thủ công. Khi `BE_STATUS.md` mục 3 được làm (chỉ work ngoài danh mục WorkType mới duyệt tay), mẫu sẽ tự chỉ còn rơi vào nhóm đó. Kết quả auto-match từ giao dịch import không bị bốc mẫu.
- `actual_progress.value` là tổng số **thô** (`raw_value`) của các kết quả trong ngày; hệ số chỉ áp khi tính điểm (từ `work_result_item.value`). Migration `FixInvalidateProgressUsesRawValue` sửa trigger `invalidate_source_actual_progress` trừ `raw_value` (trước đó trừ giá trị đã nhân hệ số) và chỉ đánh dòng `INVALID` khi không còn kết quả `VALID` nào trỏ vào. Một ngày có nhiều hệ số khác nhau vẫn đúng. Duyệt mới vào dòng đã `INVALID` sẽ bật lại dòng đó.
- Rework không tạo bút toán đảo (BR-16); chặn bằng `PERIOD_LOCKED` khi kỳ đã khoá.
