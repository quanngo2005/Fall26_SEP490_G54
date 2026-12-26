# Ghi nhận mở CIF

`POST /customer-cif-events` nhận JSON, xác thực Bearer, quyền `verification:decide` từ Dept.
Phạm vi theo phòng của nhân viên tại ngày mở CIF. Khi thiếu lịch sử, dùng phòng hiện tại để kiểm quyền lưu chứng từ chờ đối soát.

- `cif` là chuỗi bắt buộc, trim rồi viết hoa, 1–50 ký tự, giữ số 0 đầu.
- `fullName` là chuỗi tùy chọn, tối đa 200 ký tự, chỉ đặt khi tạo khách hàng.
- `cifOpenedOn` là ngày mở thực tế YYYY-MM-DD, không sau ngày nghiệp vụ hiện tại.
- `creditedEmployeeId` là UUID nhân viên mở CIF.
- `creationEventSource` và `creationEventReference` là chuỗi bắt buộc, trim, phân biệt hoa thường, tối đa 50 và 100 ký tự. Cặp này duy nhất toàn hệ thống.

HTTP 200 theo ApiResponse, data gồm `customerId` (UUID), `eventStatus` (VERIFIED),
`status`, `creditId` (UUID hoặc null), `reason` (chuỗi hoặc null).

- RECORDED trả mã ghi nhận, reason null. Gửi lại cùng bằng chứng, ngày và nhân viên trả cùng mã.
- PENDING_RECONCILIATION giữ bằng chứng, creditId null, chưa cộng tiến độ. reason là
  KPI_TARGET_NOT_ASSIGNED, AMBIGUOUS_CIF_TARGET, MISSING_DEPARTMENT_HISTORY, PERIOD_LOCKED hoặc MONTH_HARD_LOCKED.
  Gửi lại cùng sự kiện sau khi xử lý để xét lại.

400 khi dữ liệu không hợp lệ, 401 khi chưa đăng nhập, 403 khi thiếu quyền hoặc ngoài phạm vi,
404 khi không tìm thấy nhân viên, 409 CONFLICT khi đổi chứng từ, ngày, nhân viên của CIF đã xác minh
hoặc dùng lại cặp nguồn và mã cho CIF khác, 409 CIF_EVIDENCE_REVOKED khi gửi lại chứng từ đã bị thu hồi.
Lỗi nghiệp vụ theo ApiResponse, lỗi xác thực theo quy ước API chung.

## Thu hồi ghi nhận khách hàng mới

`POST /customer-cif-events/credits/{creditId}/reversal` nhận JSON `{ "reason": "..." }`, xác thực Bearer,
quyền `verification:decide` từ Dept, phạm vi theo phòng của nhân viên được ghi nhận tại ngày ghi nhận.

- `reason` bắt buộc, trim, tối đa 500 ký tự.
- Trừ đúng giá trị đã cộng khỏi tiến độ NEW_CUST, ghi nhận chuyển REVERSED kèm người, thời điểm, lý do;
  chứng từ của khách hàng chuyển INVALID. Ghi nhận tài khoản (NEW_ACCOUNT) không bị ảnh hưởng.
- Sau khi thu hồi, gửi lại cùng nguồn và mã chứng từ trả 409 CIF_EVIDENCE_REVOKED; chứng từ mới đúng (mã khác) được ghi nhận lại.

HTTP 200 theo ApiResponse, data cùng dạng trên: `eventStatus` INVALID, `status` REVERSED, `creditId` là mã đã thu hồi, `reason` null.
400 khi thiếu lý do, 401, 403 khi thiếu quyền hoặc ngoài phạm vi, 404 khi không tìm thấy ghi nhận,
409 CUSTOMER_CREDIT_ALREADY_REVERSED khi đã thu hồi, 409 PERIOD_LOCKED hoặc MONTH_HARD_LOCKED khi kỳ đã khóa (không thay đổi gì).
