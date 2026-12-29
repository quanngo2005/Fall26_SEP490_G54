# Work Lifecycle Contract — từ kết quả đến KPI (Phase 2–4)

> Trạng thái: **CONTRACT ONLY** (28/12/2026). Chưa có mục nào được code, trừ dòng sửa CIF (P1-4) ở bảng 1. Hành vi đang chạy vẫn theo `WORK_CONTRACT.md`,
> `WORK_TRANSACTION_CONTRACT.md`, `SUBMISSION_VERIFICATION_KPI_RESULT_CONTRACT.md`, `APPEAL_CONTRACT.md`, `HANDOVER_CONTRACT.md`.
> PR nào làm xong mục nào thì chuyển mục đó sang file gốc và đổi trạng thái ở bảng 1.
> Envelope, route, enum, thời gian: `API_CONVENTIONS.md`. Mã W/X: BPMS Work Master Spec v1.0. Test hiện trạng: `WorkBaseline*`.

## 1. Phạm vi và người sửa

| Mục | PR | Phụ thuộc migration | Trạng thái |
|---|---|---|---|
| 3. Nguồn ghi KPI, đóng bản nộp | P2-1 | B7 `work_transaction.submission_id` | Đã làm |
| 4. Hàng kiểm tra | P2-3 | B6 `imported_transaction.review_*`, `resolved_*`, `resolution_note` | API đã làm, màn hình chờ duyệt mockup |
| 5. Khiếu nại công việc | P2-2 | Không | Đã làm |
| Tranh chấp cùng mã khác số, người xác nhận điều chỉnh (`LEDGER_ADJUSTMENT_CONTRACT.md`) | P2-5 | Không | API đã làm |
| 6. Đóng, ngừng, mở lại | P3-2 | B1 `work.outcome`, `completed_at`, `creation_source`, `exclusion_confirmed_*`; `work_activity.detail` | API đã làm |
| 7. Trả lại và hạn bổ sung | P3-3 | B2 `verification.resubmit_deadline`, `reason_category` | API đã làm |
| 8. Tỷ lệ đúng hạn | P3-4 | B1, B2 | API đã làm |
| 9. Bàn giao | P4-1, P4-2, P4-4 | Migration dữ liệu quyền; `work_activity.from/to_employee_id` | Chưa làm |
| Sửa CIF trước xác nhận (`WORK_TRANSACTION_CONTRACT.md`) | P1-4 | Không | Đã làm |
| 10. Ngày làm cuối | P4-3 | B3 `employee.last_working_date` | Chưa làm |

Cột mới đều cho phép `NULL`. Trường mới trong response đều nullable, nên FE cũ vẫn chạy. Chỉ PR của Phase 2 sửa `WorkTransactionService.cs`
cho tới khi P2-3 merge.

## 2. Ba trạng thái độc lập

Không thêm giá trị vào `work_status` hay `submission_status`.

| Trạng thái | Nguồn | Trả lời câu hỏi |
|---|---|---|
| `work.status` + `work.outcome` | Sales thao tác | Việc xong chưa, xong thế nào |
| `result_submission.status` | DM duyệt, hoặc Core khớp đủ | Hồ sơ được xác nhận chưa |
| `kpi.status` (suy khi đọc, không lưu) | Mã giao dịch, hàng kiểm tra | KPI đã được cộng chưa |

`kpi` có trong `WorkDetailDto`, `WorkListItemDto` và `WorkTransactionsDto`:

```json
{ "status": "PARTIAL", "matchedCount": 2, "totalCount": 3, "reason": null }
```

Xét từ trên xuống, lấy dòng đúng đầu tiên:

| `kpi.status` | Điều kiện |
|---|---|
| `NOT_APPLICABLE` | Loại việc không map KPI nào có nguồn `TRANSACTION`, hoặc Work không có loại việc |
| `NEEDS_REVIEW` | Có mã `NOT_MATCHED` (trừ `NO_IMPORT_TIMEOUT`), hoặc dòng Core của mã đang `WAITING` ở hàng kiểm tra. `reason` là lý do mới nhất |
| `CONFIRMED` | Có ít nhất một mã và mọi mã đều `MATCHED` |
| `PARTIAL` | Ít nhất một mã `MATCHED`, còn mã đang chờ |
| `WAITING_CORE` | Còn lại, kể cả khi chưa gửi mã nào. `reason = NO_IMPORT_TIMEOUT` khi quá hạn chờ file |

## 3. Nguồn ghi KPI (P2-1; W01, W03, W05)

1. **Quyết định 1A:** duyệt tay (`POST /verifications/{submissionId}/decision`) chỉ xác nhận hồ sơ. KPI có `data_source = TRANSACTION` hoặc
   `SERVICE_RATING` không ghi ledger khi duyệt. Danh mục hiện không có KPI nào được ghi tay. Bỏ hết mã giao dịch cũng không mở lại đường ghi tay.
2. Route và body duyệt giữ nguyên. Duyệt không còn trả các lỗi chỉ dành cho ghi ledger: `KPI_ALREADY_CONTRIBUTED`, `KPI_TARGET_NOT_ASSIGNED`,
   `EVIDENCE_DATE_REQUIRED`, `PERIOD_LOCKED`.
3. Đường ghi duy nhất cho KPI Core là đối soát mã với dòng import, chốt bằng `transaction_event`. Không khóa duy nhất theo Work: hai đợt 400 triệu
   khác mã trên một Work vẫn là 800 triệu.
4. Mã mới gắn `submission_id` là bản nộp đang mở (`SUBMITTED`, `UNDER_REVIEW`) mới nhất của Work. Nộp sau khi gửi mã thì các mã chưa gắn được gắn vào
   bản nộp đó.
5. Khi mọi mã đều `MATCHED` và Work đang `SUBMITTED`: Work sang `DONE`, mọi bản nộp đang mở (`SUBMITTED`, `UNDER_REVIEW`) của Work sang
   `APPROVED`, kể cả bản không mã nào trỏ tới (người dùng chốt "Tự duyệt theo Core", 28/12/2026). Bản đã `REJECTED` hoặc `WITHDRAWN` giữ nguyên.
   Ví dụ: nộp bản 1 và gửi mã, bị yêu cầu bổ sung, nộp bản 2, file về khớp đủ thì cả hai bản `APPROVED`. Không tạo dòng `verification`. `SubmissionDetailDto` thêm `approvedBy`: `MANAGER` (có quyết định `APPROVED`), `CORE` (không có), `null`
   (chưa `APPROVED`).
6. DM duyệt trước, mã khớp đủ sau: Work `VERIFIED` cũng sang `DONE`. Lúc DM duyệt mà mọi mã đã `MATCHED` thì Work sang `DONE` ngay.
7. **Work `REJECTED` có mã khớp Core** (người dùng chọn A, 28/12/2026): ghi KPI như thường, không vào hàng kiểm tra. Work giữ `REJECTED` kể cả khi
   mọi mã đã `MATCHED`; bản nộp bị trả lại không tự thành `APPROVED`. Sales vẫn phải bổ sung hồ sơ. Nộp lại thì chờ DM duyệt, không tự `DONE` nhờ
   các mã đã khớp từ trước; được duyệt thì áp mục 3.6. Ví dụ: bị trả lại ngày 10, file về ngày 11 với 50 triệu thì KPI +50 triệu ngay khi nhập
   file, việc vẫn chờ bổ sung.
   **Gửi thêm mã khi đang `REJECTED`** (người dùng chốt "Giữ bị trả lại", 28/12/2026): vẫn nhận mã, đối soát và cộng KPI như thường, nhưng Work giữ
   `REJECTED` cho tới khi Sales nộp lại hồ sơ; khớp đủ mã không đưa Work sang `DONE`. Ví dụ: bị trả lại ngày 10, gửi thêm mã 20 triệu ngày 11 và
   khớp ngay thì KPI +20 triệu, việc vẫn chờ bổ sung.

| Kịch bản | Trước P2 | Sau P2 |
|---|---|---|
| T01 · Actual 33, duyệt 50, import đúng 50 | 83, rồi 133 | 33, rồi 83 |
| T02 · 3 mã 50, khớp 2, duyệt bản nộp 150, khớp mã 3 | 100, 250, 300 | 100, 100, 150 |
| T04 · mã đã thuộc Work khác, vẫn duyệt hồ sơ | 100 | 50 |
| T05 · hai Sales khai cùng giao dịch | 50 + 50 | 50 cho người Core ghi, người kia 0 |
| T07 · khớp đủ 3 mã | Bản nộp kẹt `SUBMITTED` | Bản nộp `APPROVED`, `approvedBy = CORE` |

## 4. Hàng kiểm tra giao dịch (P2-3; W02, W10, W22, X01, X05, X09)

Một dòng Core là một yêu cầu. Mã giao dịch đã duy nhất, nên import lại không sinh yêu cầu thứ hai.

| `reviewReason` | Khi nào | Cho `CREDIT` (khi nguyên nhân còn) |
|---|---|---|
| `LOCKED_PERIOD` | Ngày giao dịch thuộc kỳ `LOCKED`/`CLOSED` hoặc tháng đã khóa cứng | Không. Kỳ gốc, điểm và tháng sau đều không đổi |
| `FINAL_EVALUATION` | Kỳ còn mở nhưng bản đánh giá của người hưởng đã `FINAL` | Không |
| `WORK_CLOSED` | Mã khớp về Work `CANCELLED`. Work không tự mở lại. Work `REJECTED` không vào đây, xem mục 3.7 | Có |
| `EMPLOYEE_MISMATCH` | Người trên Core khác người phụ trách Work, còn sản phẩm và CIF đều khớp. P2 so với người phụ trách hiện tại; so theo ngày giao dịch là P4-4 | Có |
| `HANDOVER_DAY` | Giao dịch cùng ngày duyệt bàn giao, file không có giờ (P4-4, hiện chưa sinh) | Có |

`reviewStatus`: `WAITING` → `CREDITED` hoặc `DISMISSED`. Hai trạng thái sau là cuối. Cùng mã khác số tiền hoặc ngày vẫn vào `transaction_conflict`.
Dòng `LOCKED_PERIOD`/`FINAL_EVALUATION` được **lưu** vào `imported_transaction` và tính vào `importedRows`; không còn là lỗi của file.
`ImportBatchDto` thêm `reviewRows`, chỉ có trong phản hồi của lần import.

Mã trên Work theo trạng thái dòng Core:

| Dòng Core | Mã trên Work |
|---|---|
| `WAITING`, `LOCKED_PERIOD` | `IN_REVIEW`, lý do `PERIOD_LOCKED` hoặc `MONTH_HARD_LOCKED` |
| `WAITING`, `FINAL_EVALUATION` hoặc `WORK_CLOSED` | `IN_REVIEW`, lý do cùng tên |
| `WAITING`, `EMPLOYEE_MISMATCH` | `NOT_MATCHED`, lý do cùng tên |
| `CREDITED` | `MATCHED` |
| `DISMISSED` | `NOT_MATCHED`, lý do `REVIEW_DISMISSED` |

- Nguyên nhân tự hết (kỳ được mở lại, Work về đúng người) thì lần đối soát sau tự ghi KPI và chuyển dòng sang `CREDITED`, `resolvedByName` là `null`.
- Nhân viên gỡ mã khỏi Work thì yêu cầu `EMPLOYEE_MISMATCH`/`WORK_CLOSED` đang chờ kết thúc theo. Yêu cầu của kỳ khóa và `FINAL` vẫn ở lại.

| Method | Route | Quyền | Thành công |
|---|---|---|---|
| GET | `/transaction-reviews?status=&reason=&departmentId=&page=&pageSize=` | `verification:decide` (`Dept`) | 200 `PagedResult<TransactionReviewDto>`, mặc định `WAITING`, ngày giao dịch cũ trước |
| POST | `/transaction-reviews/{importedTransactionId}/resolve` | `verification:decide` (`Dept`) | 200 `TransactionReviewDto` |

Phạm vi xét theo phòng của nhân viên trên Core **và** của người phụ trách Work. Hai người khác phòng thì cần phạm vi `Branch`.

```json
{
  "importedTransactionId": "guid", "transactionCode": "GN001", "transactionDate": "2026-11-28", "amount": 1000000000,
  "productCode": "LOAN", "customerCif": "CIF001",
  "coreEmployee": { "id": "guid", "code": "NV003", "fullName": "…" },
  "work": { "id": "guid", "code": "WRK-20261110-0001", "assignee": { "id": "guid", "code": "NV004", "fullName": "…" } },
  "originalPeriod": { "id": "guid", "name": "Tháng 11/2026", "status": "LOCKED" },
  "reviewReason": "LOCKED_PERIOD", "reviewStatus": "WAITING", "canCredit": false,
  "resolvedByName": null, "resolvedAt": null, "resolutionNote": null
}
```

`work` là `null` khi chưa Work nào nhận mã. Body xử lý:

| Trường | Bắt buộc | Quy tắc |
|---|---|---|
| `action` | có | `CREDIT` hoặc `DISMISS` |
| `employeeId` | khi `CREDIT` | Nhân viên trên Core, hoặc người phụ trách Work tại ngày giao dịch. Người khác: 400 |
| `note` | có | 1–500 ký tự sau khi cắt khoảng trắng |

| Tình huống | HTTP | `errorCode` |
|---|---|---|
| Ngoài phạm vi, hoặc người xử lý chính là người hưởng | 403 | `FORBIDDEN` |
| Dòng không tồn tại hoặc không có yêu cầu kiểm tra | 404 | `NOT_FOUND` |
| Đã xử lý (kể cả hai người bấm cùng lúc) | 409 | `TRANSACTION_REVIEW_RESOLVED` |
| `CREDIT` khi kỳ đang khóa hoặc đánh giá đang `FINAL`, hoặc chưa Work nào nhận mã | 409 | `PERIOD_LOCKED`; tháng khóa cứng trong kỳ còn mở: `MONTH_HARD_LOCKED` |
| `CREDIT` khi người hưởng chưa có chỉ tiêu | 409 | `KPI_TARGET_NOT_ASSIGNED` |
| `CREDIT` khi sản phẩm/CIF của Work không còn khớp | 409 | `WORK_INVALID_STATE` |

`CREDIT` đi qua cùng `transaction_event` như đối soát, nên một giao dịch không được cộng hai lần. FE hiển thị tổng `LOCKED_PERIOD`/`FINAL_EVALUATION`
riêng, ví dụ "FINAL 90%, chờ xử lý +1 tỷ", không cộng vào Actual.

`canCredit` và `CREDIT` xét tình trạng **hiện tại** của kỳ và đánh giá; `reviewReason` chỉ cho biết vì sao dòng vào hàng. Ví dụ: dòng vào hàng vì đánh giá
`FINAL`, sau đó khiếu nại đưa đánh giá sang `DISPUTED` thì `CREDIT` được; đánh giá `FINAL` lại thì bị chặn lại. `canCredit = true` khi ghi được cho ít nhất
một trong hai người (nhân viên trên Core, người phụ trách) và sản phẩm, CIF của Work còn khớp. Chưa Work nào nhận mã thì luôn `false`.

**Ghi song song và lỗi từng mã (P2-4, đã làm).** Mỗi mã đối soát trong giao dịch riêng, khóa theo thứ tự dòng Work, dòng Core, số trong ngày,
rồi đọc lại cả ba. Vì vậy số trong ngày cộng đủ khi nhiều người ghi (P0-10b), và CIF, người phụ trách, trạng thái Work vừa đổi được dùng thay cho bản cũ.
CASA giảm có người giới thiệu chia theo cùng tỷ lệ như khi tăng (P0-10c). Mã gặp lỗi ngoài dự kiến giữ nguyên trạng thái, được ghi log và thử lại ở lần import sau; các mã khác vẫn chạy.

## 5. Khiếu nại công việc (P2-2; W16)

**Quyết định 2A.** `POST /appeals/work/submit-to-head-office` giữ route và quyền, đổi hành vi:

- Không tạo `imported_transaction`, không sinh mã `HO-…`, không sửa bất kỳ cột nào của dòng Core. Không đổi Work sang `VERIFIED`.
- Khiếu nại sang `ACCEPTED`. Mã của Work đang `NOT_MATCHED` được đối soát lại nếu nguyên nhân đã hết. Lệch người thì vào hàng kiểm tra.
- Core chưa có dòng: `AppealDetailDto.coreStatus = WAITING_CORE`, KPI +0. Khi dòng thật về, đối soát ghi một lần dù có mấy khiếu nại cho cùng Work.
- `coreStatus` (suy khi đọc, chỉ khi `ACCEPTED` và loại `WORK`): `CONFIRMED` khi `kpi.status = CONFIRMED`, ngược lại `WAITING_CORE`.

P0-2b: một Work 200 triệu, khiếu nại cả tháng 12 và quý 4, gửi một lượt. Trước P2 cộng 400 triệu; sau P2 là 0 cho tới khi có dòng Core, rồi 200 triệu.

## 6. Đóng, ngừng, mở lại (P3-2; W04, W06, W08, W18, W24, X01)

`PATCH /works/{id}/status` giữ route. Body: `{ "status", "outcome", "reasonCode", "reason", "mistakenTransactionIds" }`.

| `outcome` | `status` phải là | Nghĩa | Khách chiến dịch `lostReason` |
|---|---|---|---|
| `SUCCESS` | `DONE` | Đã bán được, KPI chờ Core | — (đi qua `CLOSED`) |
| `REFUSED` | `DONE` | Đã tư vấn, khách từ chối. Tính hoạt động, doanh số 0 | `REFUSED`, `ALREADY_HAS_PRODUCT` |
| `UNREACHABLE` | `CANCELLED` | Không liên lạc được, chưa chứng minh đã tư vấn | `UNREACHABLE` |
| `NOT_ELIGIBLE` | `CANCELLED` | Khách không đủ điều kiện | `NOT_ELIGIBLE` |
| `DISCONTINUED` | `CANCELLED` | Không tiếp tục | `OTHER` |
| `CREATED_BY_MISTAKE` | `CANCELLED` | Tạo nhầm | — |

- **Ai được làm:** người phụ trách, không cần DM duyệt. Người phụ trách gửi `DONE` hoặc `CANCELLED` phải kèm `outcome`, thiếu thì 403 như trước.
  Quản lý trực tiếp dùng được cả hai cách: có `outcome` theo bảng trên, hoặc không có như hiện nay (`outcome` để `null`). `reason` (≤ 500 ký tự) bắt buộc
  khi `CANCELLED`; `reasonCode` ≤ 50 ký tự. `outcome` lạ hoặc không đi với `status`: 400.
- **Đóng** được từ `NEW`, `IN_PROGRESS`, `HANDED_OVER`, `SUBMITTED`, `REJECTED`, `OVERDUE`, `VERIFIED`. KPI không đổi theo. Bản nộp đang chờ duyệt (`SUBMITTED`)
  thì 409 `WORK_SUBMISSION_PENDING`, phải rút trước; bản bị trả bổ sung (`UNDER_REVIEW`) thành `WITHDRAWN` cùng lúc.
- **Mã nhập nhầm:** `mistakenTransactionIds` là các mã của Work này chưa khớp Core. Mã thành `NOT_MATCHED`, lý do `ENTERED_BY_MISTAKE`, không bao giờ được đối soát
  lại, không xóa được, và Work khác gửi lại được. Mã không thuộc Work: 400. Mã đã khớp: 409 `WORK_INVALID_STATE`. Gửi mà không có `outcome`: 400.
- **`REFUSED` rồi Core mới về:** không cộng KPI, dòng Core vào hàng chờ xử lý với lý do `WORK_CLOSED` (mục 4).
- **`completedAt`:** lúc nộp của bản được duyệt; không có bản nộp thì lúc gửi mã cuối cùng (bỏ mã nhầm); không có cả hai thì lúc đóng. Không lấy ngày duyệt
  hay ngày Core khớp. `REFUSED` và mọi việc `CANCELLED`: lúc đóng. Core khớp đủ mã tự chuyển `DONE` thì `outcome` để `null`.
- **Mở lại:** `status = IN_PROGRESS` từ `DONE`, `VERIFIED`, `CANCELLED`, kèm `reasonCode`: `NOTE_ONLY` (giữ `completedAt`), `CLOSED_BY_MISTAKE` hoặc
  `MORE_WORK` (xóa `completedAt`, xét lại ở lần hoàn thành sau); mã lạ: 400. Chỉ người phụ trách. `outcome` bị xóa, giá trị cũ nằm trong `detail`. KPI, bản nộp và mã đã khớp giữ nguyên. Không dùng QA Rework, vì đường đó hủy KPI
  (Rework cũng xóa `outcome` và `completedAt`).
- Mỗi lần ghi một `work_activity` (`CLOSED`, `STOPPED`, `REOPENED`) có người, thời điểm, `detail = { "outcome", "reasonCode", "reason", "mistakenTransactionIds" }`.
- Work của khách chiến dịch: đóng hay ngừng vẫn qua `PATCH /my-campaigns/{id}/customers/{customerId}/contact`; `LOST` đặt `outcome` theo bảng trên.
  `PATCH /works/{id}/status` với Work này trả 409 `CAMPAIGN_WORK_LOCKED`, trừ hai trường hợp khi khách đã `CLOSED`: mở lại từ `VERIFIED`, `DONE`,
  và đóng lại (`DONE`, `SUCCESS`) từ `IN_PROGRESS`, `OVERDUE`. Khách `LOST` mở lại qua `POST /my-campaigns/{id}/customers/{customerId}/reopen`.
- `creationSource` (ghi một lần khi tạo): `ASSIGNED`, `SELF`, `CAMPAIGN`; `null` với dữ liệu cũ không đủ căn cứ. `EMPLOYEE` được `work:create` (`Own`),
  chỉ tự giao cho mình, ngoài ra 403. Việc gắn chiến dịch luôn là `CAMPAIGN`, kể cả khi Sales tự tạo; còn lại tự giao cho mình là `SELF`.
- **Loại khỏi mẫu số:** `POST /works/{id}/exclusion-confirmation`, quyền `verification:decide` (`Dept`), body `{ "reason" }` (1–500). Chỉ cho việc
  `CANCELLED`, ngoài ra 409 `WORK_INVALID_STATE`. Người phụ trách tự xác nhận: 403. Mở lại Work thì xóa xác nhận.
- `WorkDetailDto` và `WorkListItemDto` thêm: `outcome`, `completedAt`, `creationSource`, `exclusionConfirmedAt`, `canClose`, `canReopen`.
  `canClose` không xét bản nộp đang chờ: vẫn `true`, gọi thì nhận 409 `WORK_SUBMISSION_PENDING`.

`work.customer_id` (B4, P5-1): cột nullable, FK `customer(id)` `RESTRICT`. **W31 thay điều khoản cũ** "no `customer_id` on `work`" ở mục 1 của
Phase 3 Customer schema contract. Chỉ backfill khi CIF khớp đúng một Customer. Không tạo Customer từ Work. `imported_transaction` vẫn không có
`customer_id`. Phase 2–4 chưa được dựa vào cột này.

## 7. Trả lại và hạn bổ sung (P3-3; W07, W09)

`SubmitVerificationDecisionDto` thêm `reasonCategory` khi `REVISION_REQUIRED`. Tạm thời thiếu thì lưu `EMPLOYEE_ERROR`; bắt buộc khi màn thẩm định đã gửi:

| `reasonCategory` | Nghĩa | Mốc tính đúng hạn |
|---|---|---|
| `EMPLOYEE_ERROR` | Lỗi hoặc thiếu hồ sơ do nhân viên | Ngày sửa so với **hạn gốc**. Đạt hạn sửa không xóa lỗi trễ |
| `CUSTOMER_REQUEST` | Khách hoặc ngân hàng phát sinh yêu cầu thêm | Ngày nộp lại so với **hạn bổ sung** |

- `resubmitDeadline` giữ kiểu hiện tại trong request, lưu thành ngày theo giờ Việt Nam và so với đồng hồ nghiệp vụ, không dùng giờ máy.
- `work.planned_end_date` là hạn gốc, không bị ghi đè. `VerificationHistoryDto` thêm `resubmitDeadline`, `reasonCategory`.
- `WorkDetailDto` và `WorkListItemDto` thêm `effectiveDeadline`: hạn bổ sung của lần trả lại mới nhất nếu bản nộp còn mở, ngược lại hạn gốc.
  Bản nộp còn mở là đang `UNDER_REVIEW` và chưa có bản nộp sau được duyệt hoặc từ chối. Hạn bổ sung sớm hơn hạn gốc vẫn được dùng, và sửa kế hoạch không ghi đè nó.
  Job quá hạn, bộ lọc quá hạn, số việc quá hạn ở phòng ban và dashboard Sales đều dùng ngày này.
- Dữ liệu cũ để `null` cả hai cột và tính như `EMPLOYEE_ERROR`.

## 8. Tỷ lệ đúng hạn (P3-4; W25, W27, X03)

Một hàm dùng chung (`WorkPunctuality`) cho phiếu và dashboard đánh giá, bảng xếp hạng, phòng ban, dashboard Sales và file Excel.

**Hạn đánh giá:** lần trả lại mới nhất là `CUSTOMER_REQUEST` có hạn bổ sung thì lấy hạn bổ sung, còn lại lấy `plannedEndDate`. Khác `effectiveDeadline` (mục 7):
hạn đánh giá không quay về hạn gốc khi hồ sơ được duyệt. Kỳ của Work là kỳ chứa hạn đánh giá. Xét theo thứ tự, dừng ở nhóm đầu tiên khớp:

| Nhóm | Điều kiện |
|---|---|
| Loại hẳn | Không có hạn; `creationSource = SELF`; chưa qua hết ngày hạn; `CANCELLED` có `exclusionConfirmedAt` |
| Dữ liệu cũ (`legacyExcludedCount`) | `DONE`, `VERIFIED`, `CANCELLED` mà `completedAt` null; không tính, chỉ đếm |
| Chờ (`pendingCount`) | Bản nộp mới nhất còn `SUBMITTED`/`UNDER_REVIEW` và chưa có lần trả lại nào; hoặc đã bị trả lại, bản mới nhất `SUBMITTED` và nộp không quá hạn đánh giá; hoặc Work `SUBMITTED` chỉ có mã giao dịch và mã cuối (trừ mã nhập nhầm) gửi không quá hạn đánh giá |
| Đúng hạn (`onTimeCompletedCount`) | Ngày của `completedAt` ≤ hạn đánh giá |
| Trễ (`overdueCount`) | Phần còn lại, kể cả quá hạn chưa làm, bị trả lại chưa nộp lại và `CANCELLED` chưa được xác nhận |

`completedAt` là lúc Sales nộp bản được chấp nhận, lúc gửi mã cuối nếu Core tự khớp, hoặc lúc Sales đóng Work nếu không nộp. Không dùng ngày DM duyệt, ngày file về hay `updated_at`.
DTO: `onTimeCompletedCount`, `overdueCount`, `inProgressCount`, `pendingCount`, `legacyExcludedCount`, `completedWithDeadlineCount`, `onTimeRatePercent` (2 chữ số, `null` khi mẫu số
bằng 0; FE hiện "—" và số chờ). Tỷ lệ của một đơn vị tính từ tổng số việc, không lấy trung bình tỷ lệ từng người.
Ví dụ: 10 việc gồm 7 đúng, 2 trễ, 1 chờ là 7/9 = 77,78% và 1 chờ. Bản đã `FINAL` và kỳ đã khóa đọc số đã lưu, không tính lại;
bản lưu trước ngày 30/12/2026 không có `pendingCount`, `legacyExcludedCount` nên đọc là 0.

## 9. Bàn giao (P4-1, P4-2, P4-4; W10, W11, W20, W21, X04–X06)

- **Quyền:** `handover:manage` đổi từ `Own` sang `Dept` (`DEPT_MANAGER`) và `Branch` (`BRANCH_MANAGER`). Database đã seed cần migration dữ liệu, vì seed
  dùng `ON CONFLICT DO NOTHING`. `EMPLOYEE`, kể cả tổ trưởng, không có quyền này.
- **Ai duyệt** (approve / reassign / reject, và chuyển ngay): người có phạm vi phủ phòng của **người giao**, gồm mọi tổ bên dưới. `Branch` dùng khi
  phòng khuyết trưởng phòng, trưởng phòng bàn giao việc của mình, hoặc người nhận khác phòng. Khác chi nhánh: 403. Người giao hoặc người nhận tự
  duyệt: 403.
- **Thông báo:** yêu cầu `PENDING` gửi trưởng phòng gần nhất tính từ tổ của người giao; không có hoặc chính là người giao thì gửi giám đốc chi nhánh.
- `HandoverListItemDto`, `HandoverDetailDto` thêm `canDecide`. FE dùng trường này, không tự so `managerId`.
- **Target:** không tự chuyển khi bàn giao. Phản hồi thêm `targetSuggestion` (`null` khi Work không có `targetValue`):
  `{ "kpiCode", "periodId", "value", "fromEmployeeId", "toEmployeeId" }` để FE mở màn chỉ tiêu. Không ghi gì.
- **Mốc hiệu lực** là `acceptedAt`, không phải `handoverAt`. Giao dịch trước ngày duyệt thuộc người giao, sau ngày duyệt thuộc người nhận, đúng ngày
  duyệt thì vào hàng kiểm tra `HANDOVER_DAY`. Hàm "ai phụ trách Work tại ngày D" đọc `task_handover` đã nhận và `work_activity.from/to_employee_id`.
- **Work chiến dịch (P5-3):** cho chuyển Work sang B, `campaign_customer.assignee_employee_id` giữ A. Tới lúc đó vẫn 409 `CAMPAIGN_WORK_LOCKED`.
- **Trách nhiệm trễ:** lần nộp lỗi trước bàn giao tính cho người nộp (`EMPLOYEE_ERROR`); người nhận chỉ xét hạn bổ sung.

## 10. Ngày làm cuối (P4-3; W12)

- `EmployeeDto` và form cập nhật thêm `lastWorkingDate` (`YYYY-MM-DD`, nullable). Quyền như cập nhật nhân viên hiện nay.
- Đăng nhập được tới hết `lastWorkingDate` theo giờ Việt Nam; sau đó khóa. `TERMINATED` mà không có ngày thì khóa ngay như hiện nay.
- Từ lúc có `lastWorkingDate`: không nhận việc mới, khách mới hay bàn giao mới (400 `VALIDATION_ERROR`); vẫn xử lý việc đang có.
- Import nhận dòng khi `transaction_date` ≤ `lastWorkingDate`. Sau ngày đó, hoặc người nghỉ không có ngày: vẫn `EMPLOYEE_TERMINATED`.

## 11. Mã lỗi mới

| `errorCode` | HTTP | PR |
|---|---|---|
| `TRANSACTION_REVIEW_RESOLVED` | 409 | P2-3 |
| `TRANSACTION_CONFLICT_RESOLVED` | 409 | P2-5 |
| `WORK_SUBMISSION_PENDING` | 409 | P3-2 |
| `CAMPAIGN_CUSTOMER_NOT_LOST` | 409 | P3-2 |

Route gốc mới: `/transaction-reviews`, `/transaction-conflicts`. Cả hai đã có trong `auth.interceptor.ts`; nginx định tuyến theo host nên không đổi.

## 12. Kiểm chứng

`dotnet test --filter "FullyQualifiedName~WorkBaseline"` khóa số hiện tại. Đặt `G54_WORK_EXPECTED=1` để so với số kỳ vọng. PR sửa mục nào thì thay
`WorkBaseline.Gap` của kịch bản đó bằng khẳng định thường.
