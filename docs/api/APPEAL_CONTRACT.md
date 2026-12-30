# API Contract & Error Mapping — Appeal (Khiếu nại sau chốt số cuối kỳ — 2 loại, 2 cấp)

> Nguồn chuẩn cho BE và FE. Mọi thay đổi route / mã lỗi phải cập nhật file này.

## 1. Phạm vi & Luồng nghiệp vụ

- Cho phép nhân viên khiếu nại sau ngày chốt số kỳ (`NumbersPublishedAt ?? CalculatedAt ?? UpdatedAt`) trong cửa sổ `AppealWindowDays` (mặc định `5` ngày, cấu hình động trong `system_parameters`).
- Thay thế hoàn toàn luồng khiếu nại `ResultSubmission` 48h cũ (`POST /submissions/{submissionId}/appeals` và `POST /appeals/{id}/decision` đã bị xóa).
- Có **2 loại khiếu nại** (`appealType`):
  1. **`WORK`**: Công việc đã hoàn thành nhưng kết quả ghi nhận trong đánh giá / Core Banking (CIF, mã GD, sản phẩm, nhân viên, số tiền) bị sai lệch. Chỉ được gửi khi đối chiếu tức thời phát hiện chênh lệch (`hasDiscrepancy = true`).
  2. **`RISK_EVENT`**: Khiếu nại trực tiếp sự kiện rủi ro (`RiskEvent`) đang hiệu lực trong kỳ bị QA đánh dấu.
- Một nhân viên trong cùng 1 kỳ có thể tạo nhiều khiếu nại cho các `Work` hoặc `RiskEvent` khác nhau (chặn trùng theo `(performanceEvaluationId, workId)` và `(performanceEvaluationId, riskEventId)` đối với các khiếu nại đang xử lý).
- **Trạng thái 2 cấp (`AppealStatus`)**:
  - Đang xử lý (`InProgress` — giữ `PerformanceEvaluation.Status = DISPUTED` và chặn Publish/Đóng kỳ): `OPEN`, `UNDER_REVIEW`, `FORWARDED_TO_BM`, `FORWARDED_TO_QA`.
  - Kết thúc (`Terminal` — thoát `DISPUTED` về `pre_dispute_status` nếu không còn khiếu nại mở nào khác trong kỳ): `RETURNED`, `ACCEPTED`, `REJECTED`, `WITHDRAWN`.
- **Phân quyền & Định tuyến**:
  - **Nhân viên (`Own`)**: tạo khiếu nại (`OPEN`), tự rút khi còn `OPEN` (`WITHDRAWN`), xem khiếu nại của mình.
  - **DM (`verification:decide`, scope `Dept`)**: kiểm tra khiếu nại `OPEN` thuộc phòng mình → **Trả về Employee** (`RETURNED`, bắt buộc lý do ≥ `MinReasonLength`) HOẶC **Chuyển tiếp** (`FORWARDED_TO_BM` cho `WORK`, `FORWARDED_TO_QA` cho `RISK_EVENT`).
  - **QA (`risk_event:reverse`, scope `All`)**: xử lý `RISK_EVENT` ở `FORWARDED_TO_QA` → **Xác nhận & Rút sự kiện rủi ro** (`ACCEPTED`, tự động reverse `RiskEvent`, gỡ `PerformanceContribution` phạt và tính lại điểm `PerformanceEvaluation`) HOẶC **Từ chối từng appeal** (`REJECTED`, bắt buộc lý do + file bằng chứng phản hồi tùy chọn).
  - **BM (`verification:decide`, scope `Branch`)**: xử lý `WORK` ở `FORWARDED_TO_BM` → **Gửi lên Hội sở** (batch xử lý đồng loạt các Work appeal đang chờ BM, chuyển `ACCEPTED`, đối soát lại mã `NOT_MATCHED` đã hết nguyên nhân và tính lại `PerformanceEvaluation`; không tạo hay sửa dòng Core) HOẶC **Từ chối từng appeal** (`REJECTED`, bắt buộc lý do + file bằng chứng phản hồi tùy chọn; **không** có nút từ chối hàng loạt).

> Từ Work Phase 2 (28/12/2026), chấp nhận khiếu nại không sinh mã `HO-…` và không tự cộng KPI: KPI chờ dòng Core thật. `AppealDetailDto.coreStatus` là
> `CONFIRMED`, `WAITING_CORE` hoặc `null` (chưa `ACCEPTED`, hoặc không phải khiếu nại công việc); xem `WORK_LIFECYCLE_CONTRACT.md` mục 5.

## 2. Routes

| Method | Route | Quyền | Mô tả |
|---|---|---|---|
| GET | `/evaluations/{evaluationId}/appeals/eligible-works?search=` | `evaluation:read` (`Own`) | Tìm kiếm Work trong kỳ của nhân viên kèm đối chiếu tức thời Work vs Core Banking / CIF |
| GET | `/evaluations/{evaluationId}/appeals/eligible-risk-events` | `evaluation:read` (`Own`) | Danh sách RiskEvent đang hiệu lực trong kỳ của nhân viên kèm chi tiết |
| POST | `/evaluations/{evaluationId}/appeals` | `evaluation:read` (`Own`) | Tạo khiếu nại `WORK` hoặc `RISK_EVENT` (`multipart/form-data`: `appealType`, `workId`/`riskEventId`, `reason`, `files[]`) |
| POST | `/appeals/{id}/withdraw` | Authenticated (Owner) | Nhân viên tự rút khiếu nại khi còn `OPEN` |
| POST | `/appeals/{id}/dm-review` | `verification:decide` (`Dept`) | DM Trả về Employee (`RETURN`) hoặc Chuyển tiếp lên BM / QA (`FORWARD`) |
| POST | `/appeals/{id}/qa-decision` | `risk_event:reverse` (`All`) | QA Xác nhận & tự động rút RiskEvent (`ACCEPT`) hoặc Từ chối từng appeal (`REJECT`, kèm lý do + `files[]` tùy chọn) |
| POST | `/appeals/{id}/bm-reject` | `verification:decide` (`Branch`) | BM Từ chối từng Work appeal (`multipart/form-data`: `note`, `files[]` tùy chọn) |
| POST | `/appeals/work/submit-to-head-office` | `verification:decide` (`Branch`) | BM bấm **Gửi lên Hội sở** — chấp nhận đồng loạt các Work appeal `FORWARDED_TO_BM`, đối soát lại mã và tính lại eval |
| GET | `/appeals` | Authenticated | Danh sách khiếu nại (filter: `status`, `appealType`, `scope`, `periodId`, `jobPositionId`, `page`, `pageSize`) |
| GET | `/appeals/{id}` | Authenticated | Chi tiết khiếu nại kèm đối chiếu Work/CoreBanking hoặc chi tiết RiskEvent, ghi chú DM/QA/BM, bằng chứng nhân viên & bằng chứng phản hồi |

## 3. Error Mapping

| Tình huống | HTTP | errorCode |
|---|---|---|
| Dữ liệu đầu vào sai (`appealType`, `workId`/`riskEventId`, `reason`, `note`, file không hợp lệ) | 400 | `VALIDATION_ERROR` |
| Thiếu / hết hạn token, nhân viên không active | 401 | `UNAUTHORIZED` |
| Ngoài phạm vi phòng/chi nhánh/quyền xử lý | 403 | `FORBIDDEN` |
| Không tìm thấy Evaluation / Appeal / Work / RiskEvent / Period | 404 | `NOT_FOUND` |
| Kỳ đã khóa (`LOCKED`/`CLOSED`) | 409 | `PERIOD_LOCKED` |
| Trạng thái Evaluation / Appeal không hợp lệ; Work không có chênh lệch Core Banking | 409 | `APPEAL_INVALID_STATE` |
| Work / RiskEvent đó đã có khiếu nại đang xử lý trong kỳ | 409 | `APPEAL_ALREADY_OPEN` |
| Quá hạn `AppealWindowDays` (mặc định 5 ngày) kể từ ngày chốt số | 422 | `APPEAL_WINDOW_EXPIRED` |
| Tự xử lý khiếu nại của chính mình | 422 | `MAKER_CANNOT_BE_CHECKER` |
