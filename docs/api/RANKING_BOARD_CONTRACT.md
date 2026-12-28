# Ranking Board Contract (Xếp hạng Phòng)

Trạng thái: đang triển khai theo 7 bước trong `context.md`. Phần đã có: cấu hình slot theo phòng và ngày chốt.

## 1. Ngày chốt xếp hạng

Tham số hệ thống `rankingLockDay` (nhóm `DEADLINES`, `INTEGER`, mặc định `20`, khoảng `1`–`28`). Xem `SYSTEM_PARAMETER_CONTRACT.md`.

## 2. Màn hình xếp hạng & Chính sách tỷ lệ % chung toàn chi nhánh

Quyền xem: `evaluation:read` (scope `Dept` / `Branch`). Quyền cấu hình tỷ lệ chung & gửi Giám đốc: `evaluation:finalize` (scope `Branch`) / `evaluation:calibrate` (scope `Dept`).

- `GET /evaluations/approvals/ratio-config?periodId={guid}`: trả về tỷ lệ phân bố điểm realtime toàn chi nhánh (`realtimeRatios`, `realtimeCounts`, `realtimeStaffCount`) cùng tỷ lệ chuẩn & ngưỡng chênh lệch BM đang cấu hình cho kỳ (`configuredRatios`, `deviationTolerancePercent`, `publishedAt`).
- `PUT /evaluations/approvals/ratio-config`: BM cập nhật tỷ lệ chuẩn (`A1Percent..CPercent`, tổng `<= 100`) và `deviationTolerancePercent` gửi các phòng ban (không đặt cứng slot từng phòng).
- `POST /evaluations/ranking-board/auto-assign`: đề xuất thẳng hạng theo điểm + cổng Focus KPI + RiskEvent nghiêm trọng (không nhồi slot cứng).
- `POST /evaluations/ranking-board/send-to-director`: nhận thêm `departmentDeviationReason` khi tỷ lệ hạng `A1`/`A2`/`A3` của phòng vượt quá `Target% + Tolerance%`.

### GET /evaluations/ranking-board?periodId={guid}&departmentId={guid?}&comparePeriodId={guid?}

Phạm vi: chỉ phòng của người đăng nhập. Bỏ trống `departmentId` thì dùng phòng của người gọi. Bỏ trống `comparePeriodId` thì dùng kỳ cùng loại ngay trước đó (`comparePeriodId` trong response là kỳ đã dùng, có thể `null`).

Response 200 (`data`):

```json
{
  "departmentId": "guid",
  "departmentName": "string",
  "periodId": "guid",
  "periodCode": "string",
  "periodName": "string",
  "comparePeriodId": "guid | null",
  "comparePeriodCode": "string | null",
  "rankingLockDay": 20,
  "rankingLockDate": "2026-11-20",
  "isLocked": true,
  "canSendToDirector": false,
  "isSentToDirector": false,
  "sendBlockers": ["string"],
  "tiers": [
    { "tierCode": "A1", "headcount": 2, "actualCount": 0, "isFilled": false }
  ],
  "staffRows": [
    {
      "rank": 1,
      "employeeId": "guid",
      "employeeCode": "string",
      "fullName": "string",
      "onTimeSla": { "value": 92.5, "previousValue": 90.0, "change": 2.5 },
      "achievedCriteria": 3,
      "totalCriteria": 4,
      "riskEventCount": { "value": 1, "previousValue": 2, "change": -1 },
      "riskPenalty": { "value": 1.5, "previousValue": 0, "change": 1.5 },
      "quantitativeScore": { "value": 88.2, "previousValue": 85.0, "change": 3.2 },
      "systemTier": "A3",
      "finalTier": "A3",
      "adjustmentReason": null
    }
  ],
  "generatedAt": "2026-11-19T00:00:00Z"
}
```

- `tiers` chỉ có A1, A2, A3, B. Hạng C không có dòng riêng; FE tính `C = tổng nhân viên − tổng actualCount của A1–B`.
- Delta `change = value − previousValue`, `null` khi thiếu một trong hai giá trị.
- `rank`: hạng chính thức theo loại cuối rồi tới điểm, dùng chung với trang cá nhân; đồng hạng kiểu 1-2-2-4; `null` khi chưa có loại. Sắp xếp trên màn hình không đổi `rank`. Quy tắc đầy đủ ở `CALIBRATION_APPROVAL_CONTRACT.md`.
- `scoreTier` (loại theo điểm), `tierCap` (trần nghiêm ngặt nhất, `null` khi không có), `systemTier` (loại hệ thống sau trần), `finalTier` (loại sau hiệu chỉnh). `systemTier`, `finalTier` là `null` khi nhân viên chưa có điểm, đã nghỉ trước cuối kỳ (`rankExclusionReason`) hoặc còn chờ căn cứ KPI trọng tâm (`focusPendingReason`).
- `sendBlockers`: danh sách lý do bằng tiếng Việt, rỗng khi `canSendToDirector = true`. Gồm: còn nhân viên đang khiếu nại (`DISPUTED`); còn nhân viên chưa ở `CALCULATED`; thiếu lý do điều chỉnh hạng; slot hạng không khớp. Không còn cổng thời gian theo ngày khóa.
- `rankingLockDate`: ngày chốt cụ thể của kỳ (`yyyy-MM-dd`), tính từ `rankingLockDay` và loại kỳ (tháng, quý, năm).
- `isSentToDirector`: `true` khi đã gửi giám đốc chi nhánh, tức mọi đánh giá của nhân viên trong bảng đã ở `SUBMITTED` hoặc `FINAL` (có ít nhất một nhân viên).

Lỗi: 400 `VALIDATION_ERROR` (thiếu `periodId`; hiện đang trả 404, cần thống nhất), 401, 403, 404 `NOT_FOUND` (kỳ, kỳ so sánh hoặc phòng không tồn tại).

### POST /evaluations/ranking-board/draft

Lưu nháp hạng chốt và lý do điều chỉnh. Request: `{ departmentId, periodId, adjustments: [{ employeeId, finalTier, reason }] }`. Không kiểm tra slot và không yêu cầu đủ xác nhận. Response 200: cùng dạng với GET.

### POST /evaluations/ranking-board/auto-assign

Chỉ dùng khi đã tới ngày chốt (`isLocked = true`); chưa tới ngày chốt trả 409 `CONFLICT`. Request: `{ departmentId, periodId }`. BE xếp hạng chốt A1 → C theo thứ tự điểm định lượng giảm dần, mỗi hạng nhận tối đa `headcount` người; nhân viên vượt slot giữ hạng hệ thống. Kết quả được lưu ngay vào bản nháp và ghi đè toàn bộ hạng chốt cũ; lý do điều chỉnh để trống. Response 200: cùng dạng với GET. Quyền `evaluation:calibrate` (scope `Dept`).

### POST /evaluations/ranking-board/send-to-director

Request giống draft. BE lưu hạng chốt trước, sau đó kiểm tra điều kiện trên dữ liệu đã lưu. Chỉ được gửi khi đã tới ngày chốt. Bị chặn (409 `CONFLICT`) khi: A1/A2/A3/B chưa đủ đúng slot, có nhân viên chưa xác nhận, hoặc hạng chốt khác hạng hệ thống nhưng thiếu lý do. Quyền `evaluation:finalize` (scope `Branch`); DEPT_MANAGER nhận 403.

Response 200: `{ departmentId, periodId, status, sentAt, message }`.

### GET /evaluations/ranking-board/export?periodId={guid}&departmentId={guid?}

File Excel `.xlsx` của bảng xếp hạng (hai sheet: "Hạng" và "Nhân viên"). Dùng kỳ so sánh tự động.

### GET /evaluations/ranking-compare?periodId={guid}&employeeIds={guid}&employeeIds={guid}

So sánh hai nhân viên theo điểm định lượng, chỉ tiêu, SLA, rủi ro và nhóm điểm (kinh doanh, chất lượng dịch vụ, tuân thủ). Chỉ dùng để tham khảo.

Lỗi chung: 400 `VALIDATION_ERROR`, 401, 403, 404 `NOT_FOUND`, 409 `CONFLICT`.

## 4. Mở rộng quy trình chốt số, DM Quota & Publish / Đóng kỳ tách biệt

- `POST /evaluations/ranking-board/bulk-calculate` (`evaluation:calibrate` scope `Dept`): chốt số hàng loạt `DRAFT -> CALCULATED` cho toàn phòng (bao gồm DM), giữ nguyên `DISPUTED` / `SUBMITTED` / `FINAL`.
- `POST /evaluations/ranking-board/publish-numbers` (`evaluation:calibrate` scope `Dept`): DM bấm Publish chốt số (lưu `numbersPublishedAt`), mở cửa sổ khiếu nại `appealWindowDays` (mặc định 5 ngày từ `system_parameters`) cho nhân viên. Bấm lại chỉ đặt mốc và báo cho người chưa được công bố hoặc có điểm tính lại sau lần công bố trước; người khác giữ hạn cũ. `publishedCount` là số người được đặt mốc lần này, có thể là 0.
- `auto-assign` xếp hạng gợi ý theo thứ tự: (1) Đạt đủ KPI trọng tâm kỳ mở `A1/A2` (chưa đạt thì trần là `A3`; chỉnh tay tối đa một bậc, không vượt trần, có lý do); (2) `quantitativeScore` giảm dần; (3) số lượng `incentiveEligibleCount` giảm dần; (4) vi phạm rủi ro nghiêm trọng hạ trần `B` và vẫn sắp theo điểm giảm dần; (5) slot quota.
- `GET/PUT /evaluations/approvals/dm-quota`: cấu hình quota hạng riêng cho cấp DM (`quota_scope = 'DM'`).
- `POST /evaluations/approvals/save-adjustments`: BM lưu điều chỉnh xếp hạng cho từng phòng (gồm cả DM của phòng ban đó) trước khi chốt phòng (`POST /evaluations/approvals/{departmentId}/approve`).
- `POST /evaluations/approvals/publish`: BM công bố kết quả của chi nhánh sau khi mọi phòng đã duyệt. Đã công bố thì không sửa hay công bố lại; thay đổi sau đó là ngoại lệ.
- Hệ thống tự khóa kỳ đúng hạn; `POST /evaluations/approvals/finalize` đã bị bỏ (`EVALUATION_LIFECYCLE_CONTRACT.md` mục 5).
