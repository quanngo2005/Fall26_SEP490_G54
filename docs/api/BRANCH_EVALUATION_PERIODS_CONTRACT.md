# Branch Evaluation Periods Contract (SCR-EVL-03 list)

> **Phase 5D (22/12/2026):** hệ thống tự khóa kỳ, không còn thao tác khóa tay và `POST /evaluations/approvals/finalize` đã bị bỏ. Chỗ nào khác với `EVALUATION_LIFECYCLE_CONTRACT.md` thì theo file đó.

Trạng thái: `GET /evaluations/branch-periods` **đã triển khai** (backend + frontend `branch-evaluation-list`).
Kỳ do hệ thống tự khóa đúng hạn.

Mọi response dùng envelope `ApiResponse` (xem `API_CONVENTIONS.md`). Nguồn dữ liệu: `evaluation_period`,
`performance_evaluation`, `employee`, `department`. Không có dữ liệu suy diễn hay mặc định: thứ gì chưa có nguồn thì trả `null`.

## 1. `GET /evaluations/branch-periods`

Danh sách kỳ đánh giá (trừ kỳ `DAY`) kèm tiến độ duyệt của các phòng trong chi nhánh của người gọi.

| Mục | Giá trị |
|---|---|
| Quyền | `evaluation:read`, scope `Branch` |
| Phạm vi phòng | Chỉ đếm phòng ban `DEPARTMENT` đang `ACTIVE` thuộc cây của chi nhánh người gọi **và** nằm trong scope `evaluation:read` của họ (`All` = toàn chi nhánh) |
| Chi nhánh | Chi nhánh (nearest `BRANCH` ancestor) của người gọi; nếu không có thì chi nhánh `ACTIVE` đầu tiên theo tên; không có chi nhánh nào là 404 `NOT_FOUND` |

### Query

| Tham số | Kiểu | Mô tả |
|---|---|---|
| `year` | `int?` | Kỳ có `startDate` hoặc `endDate` nằm trong năm này |
| `periodType` | `string?` | `YEAR`, `HALF_YEAR`, `QUARTER`, `MONTH`, `WEEK`; `ALL`/rỗng = không lọc. Giá trị lạ là 400 `VALIDATION_ERROR` |
| `status` | `string?` | Lọc theo `displayStatus`: `IN_PROGRESS`, `EVALUATING`, `IN_REVIEW`, `PUBLISHED`, `LOCKED`; `ALL`/rỗng = không lọc. Giá trị lạ là 400 `VALIDATION_ERROR` |

### 200 OK (`BranchEvaluationPeriodsOverviewDto`)

```json
{
  "success": true,
  "status": 200,
  "data": {
    "branchName": "Chi nhánh Hà Đông",
    "branchCode": "BR-HADONG",
    "availableYears": [2026, 2025],
    "periods": [
      {
        "id": "b2c3d4e5-0000-0000-0000-000000000002",
        "code": "2026-Q3",
        "name": "Quý 3/2026",
        "startDate": "2026-07-01",
        "endDate": "2026-09-30",
        "periodType": "QUARTER",
        "status": "IN_REVIEW",
        "displayStatus": "IN_REVIEW",
        "qualityRatio": null,
        "submittedDepartmentCount": 6,
        "approvedDepartmentCount": 4,
        "totalDepartmentCount": 8,
        "appealWindow": null,
        "canOpen": true,
        "canLock": false,
        "canViewHistory": false
      }
    ]
  }
}
```

| Trường | Kiểu | Ghi chú |
|---|---|---|
| `availableYears` | `int[]` | Mọi năm có kỳ (kỳ không phải `DAY`), giảm dần, **không phụ thuộc** các bộ lọc; dùng cho ô chọn năm |
| `periodType` | enum | `YEAR` `HALF_YEAR` `QUARTER` `MONTH` `WEEK` (PgName của `PeriodType`) |
| `status` | enum | Trạng thái thật của kỳ: `OPEN` `IN_REVIEW` `LOCKED` `CLOSED` |
| `displayStatus` | enum | Xem mục 2 |
| `qualityRatio` | `number?` | **Luôn `null`** cho tới khi có cột lưu trong `evaluation_period` (chưa có nguồn). FE hiển thị "-" |
| `appealWindow` | object? | **Luôn `null`** cho tới khi có cột lưu cửa sổ khiếu nại của kỳ (chưa có nguồn). FE hiển thị "-" |
| `submittedDepartmentCount` | int | Số phòng có ít nhất 1 đánh giá `IN_REVIEW`, `APPROVED` hoặc `FINAL` |
| `approvedDepartmentCount` | int | Số phòng có đánh giá và tất cả đều `APPROVED` hoặc `FINAL` |
| `totalDepartmentCount` | int | Số phòng trong phạm vi |
| `canOpen` | bool | `displayStatus == IN_REVIEW` |
| `canLock` | bool | Luôn `false`: màn hình chưa có nút khóa kỳ |
| `canViewHistory` | bool | Kỳ đã `LOCKED` hoặc `CLOSED` |

`appealWindow` khi có dữ liệu thật sẽ có dạng `{ "startDate": "yyyy-MM-dd|null", "endDate": "yyyy-MM-dd|null", "isExpired": bool, "isClosed": bool }`.

Lỗi: 401 (chưa đăng nhập), 403 (thiếu `evaluation:read` Branch), 400 `VALIDATION_ERROR`, 404 `NOT_FOUND`.

## 2. Quy tắc `displayStatus`

Thứ tự ưu tiên:

1. `LOCKED`: kỳ `LOCKED` hoặc `CLOSED`.
2. `PUBLISHED` (review 5D M6, D01): kỳ chưa khóa, mọi đánh giá trong phạm vi đều `FINAL`, có ít nhất một bản đã công bố và mọi bản `FINAL` có hạng đều có snapshot `PUBLISHED`. Bản `FINAL` không hạng của người ngoài xếp hạng (D01) không được công bố và không tính. Chỉ duyệt mà chưa công bố thì vẫn `IN_REVIEW`.
3. `IN_REVIEW`: có phòng đã gửi (`submittedDepartmentCount > 0`) hoặc kỳ ở `IN_REVIEW`.
4. `EVALUATING`: đã có đánh giá của nhân sự trong phạm vi nhưng chưa phòng nào gửi.
5. `IN_PROGRESS`: chưa có đánh giá nào.

Đánh giá được tính cho phòng phụ trách của kỳ (phòng ghi trên đánh giá, nếu trống thì phòng theo lịch sử ở ngày cuối kỳ), không theo phòng
hiện tại. Người chờ nghỉ hoặc nghỉ sau ngày cuối kỳ vẫn được tính. Người nghỉ trước ngày cuối kỳ chỉ còn được tính khi đánh giá đã `FINAL`.

`canLock` luôn `false` vì màn hình chưa có nút khóa. Kỳ do hệ thống khóa tại `autoLockAt`, hoặc BM khóa sớm hơn qua
`POST /evaluation-periods/{id}/lock` (`EVALUATION_LIFECYCLE_CONTRACT.md` mục 5.1); cờ này không cho biết API có nhận hay không.

## 3. Phần chưa có nguồn dữ liệu (chờ xác nhận sản phẩm)

- **Quality ratio** theo kỳ do System Admin đặt: cần cột mới trên `evaluation_period` (cần migration).
- **Cửa sổ khiếu nại** của kỳ (ngày mở/đóng): cần cột mới hoặc cấu hình; hiện chỉ có hạn 48 giờ theo từng khiếu nại (`APPEAL_WINDOW_EXPIRED`).
- **Trạng thái Published thật** và **màn hình SCR-EVL-03 workspace / lịch sử**: chưa có route frontend. Nút "Mở" và "Xem" điều hướng tới
  `/evaluations?periodId={id}` (danh sách đánh giá của kỳ đó).

## 4. Frontend

`EvaluationService.branchPeriods(year, periodType, status)` truyền các bộ lọc lên API; frontend không lọc lại phía client. Năm mặc định là năm hiện tại,
danh sách năm lấy từ chính các kỳ trả về cộng năm hiện tại. Lỗi hiển thị theo loại: mất mạng (status 0), 403, lỗi khác.
