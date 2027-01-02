# Hợp đồng API: Chăm sóc khách hàng (M12 Khách hàng của tôi, M3 Ghi kết quả liên hệ)

**Trạng thái: đã rà kỹ thuật 02/01/2027, đang làm từng phần.** Phần nào đã chạy được ghi ở `docs/BE_STATUS.md` và `docs/FE_STATUS.md`.
Phần chưa làm vẫn chạy theo hợp đồng cũ. Các mục ở §10 được sửa cùng lúc với code.

Quy ước chung: `API_CONVENTIONS.md`. Mockup: `m12-khach-hang-cua-toi.html`, `m3-cap-nhat-lien-he.html`.

## 1. Ý chính

1. Phân bổ khách **không tạo công việc**. Khách được phân bổ là một **lời mời** đang mở (`campaign_customer`).
2. Liên hệ và bước tiếp theo gắn với **khách**, không gắn với công việc.
3. Khách đồng ý thì công việc được tạo ngay trong lần lưu đó: mỗi dịch vụ một công việc, mỗi việc có hạn riêng.
4. Trưởng phòng vẫn giao việc trực tiếp như cũ (`POST /works`).
5. Liên hệ không bao giờ ghi KPI. KPI vẫn chỉ lấy từ Core.

Ví dụ: chị B được mời gửi tiết kiệm. Nhân viên gọi, chị đồng ý và muốn mở thêm thẻ. Một lần bấm "Lưu và tạo công việc" ghi một lần liên hệ và tạo hai công việc: tiết kiệm (thuộc chiến dịch) và thẻ (ngoài chiến dịch).

## 2. Đổi cấu trúc dữ liệu

### 2.1 `customer`: dùng chung cho mọi khách

Theo quyết định ngày 10/12/2026: CIF không bắt buộc, chặn trùng theo CIF hoặc số điện thoại.

| Cột | Đổi | Ghi chú |
|---|---|---|
| `cif` | Cho phép null | Vẫn duy nhất khi có giá trị |
| `phone` | Mới, varchar(20) | Duy nhất trong số khách **chưa có CIF**. Khách có CIF được trùng số |
| `owner_employee_id` | Mới, FK `employee`, null | Người phụ trách khách |
| `next_step_type`, `next_step_at` | Mới, null | Lịch ngoài chiến dịch. Cùng null hoặc cùng có giá trị |

- Ràng buộc mới: phải có CIF hoặc số điện thoại.
- Khách bổ sung từ dữ liệu cũ có `event_status = PENDING`, không có ngày mở CIF, nên không phát sinh KPI "Khách hàng mới".
- Nhập CIF cho khách đang chỉ có số điện thoại: nếu CIF đó đã có bản ghi khách thì chuyển liên hệ, lời mời và công việc sang bản ghi đó. Bản ghi cũ giữ lại, không còn người phụ trách, để Hoàn tác được. `customerId` trong kết quả là bản ghi mới.

### 2.2 `customer_contact` và `customer_contact_result`: bảng mới

`customer_contact`, mỗi lần lưu một dòng: `id`, `customer_id`, `employee_id`, `channel`, `note` (≤500), `next_step_type`, `next_step_at`, `contacted_at`, `undone_at`, `undo_state` (jsonb, trạng thái trước khi lưu, không trả ra API).

`customer_contact_result`, mỗi lời mời hoặc nhóm "Dịch vụ đang dùng" một dòng: `id`, `contact_id`, `campaign_customer_id` (null nếu ngoài chiến dịch), `result`, `lost_reason`.

Nhờ tách hai bảng, khách có hai lời mời chỉ có một lần gọi trong lịch sử, nhưng kết quả ghi riêng cho từng lời mời.

### 2.3 Bảng có sẵn

| Bảng | Đổi |
|---|---|
| `campaign_customer` | Thêm `next_step_type`, `next_step_at`. `customer_id` được điền cho mọi dòng; cột vẫn cho null vì seed ghi khách chiến dịch trước khi nối. `work_id` giữ nguyên nhưng đổi nghĩa: công việc cho sản phẩm của chiến dịch, **trống tới khi khách đồng ý** |
| `work` | Thêm `source_contact_id` (null): việc sinh từ lần liên hệ nào, dùng cho Hoàn tác. Ngừng ghi `next_step_*`, chưa xóa cột |
| `work_activity` | Liên hệ mới không ghi vào đây nữa. Dòng cũ giữ nguyên |
| `work_type` | Seed thêm `WT_SUPPORT` "Hỗ trợ khách hàng" và `WT_COMPLAINT` "Xử lý khiếu nại", không gắn KPI |
| `result_submission` | Giá trị đã khai đang nằm trong chuỗi JSON của `comment`. Đề xuất bảng `submission_declared_value` (`submission_id`, `kpi_definition_id`, `value`, `denominator`), mỗi KPI một dòng, vì bảo hiểm có hai số khai bắt buộc. **Chưa được duyệt, chưa làm** (câu 13, §9.2) |

`work.code` không đổi cách sinh.

## 3. Quyền

| Quyền | Nhân viên | Trưởng phòng | Giám đốc chi nhánh | Dùng cho |
|---|---|---|---|---|
| `customer:read` (mới) | Own | Dept | Branch | Xem khách, lịch sử liên hệ, dịch vụ |
| `customer:contact` (mới) | Own | Own | Own | Ghi liên hệ, đặt lịch, hoàn tác |

Người thẩm định và các vai trò khác không có hai quyền này. Quản trị hệ thống cũng không tự có quyền ghi liên hệ.

**Khách "của tôi"** khi có một trong ba: tôi là người phụ trách; tôi giữ một lời mời đang mở; tôi giữ một công việc đang mở của khách.

Kiểm ở BLL:
- Chỉ ghi kết quả cho lời mời giao cho chính mình. Gửi lời mời của người khác: 404.
- Khách ngoài phạm vi: 404, không báo là khách có tồn tại.
- Hai nhân viên cùng chi nhánh giữ cùng một khách xem được lịch sử liên hệ của nhau: ngày, kênh, kết quả, người liên hệ. `note` của người khác trả null (cách tạm, chờ người dùng). Khác chi nhánh: chỉ thấy liên hệ của mình.
- Dịch vụ do người khác xử lý: thấy tên dịch vụ, người xử lý, trạng thái; `workId`, mã giao dịch và KPI là null.

**Người phụ trách** được đặt khi khách chưa có ai (hoặc người cũ đã nghỉ): lấy người được phân bổ, hoặc người nhận công việc đầu tiên. Phân bổ thêm hay bàn giao công việc không tự đổi người phụ trách.

## 4. Endpoint

| Method | Route | Quyền | Mục đích |
|---|---|---|---|
| GET | `/my-customers` | `customer:read` Own | Danh sách M12, số đếm, bộ lọc |
| GET | `/customers/{id}` | `customer:read` | Ngăn khách hàng |
| GET | `/customers/{id}/timeline` | `customer:read` | Hoạt động, phân trang |
| GET | `/customers/{id}/service-history` | `customer:read` | Dịch vụ đã dùng |
| GET | `/customers/{id}/contact-form` | `customer:contact` Own | Dữ liệu mở hộp M3 |
| POST | `/customers/{id}/contacts` | `customer:contact` Own | Ghi liên hệ, tạo công việc |
| POST | `/customers/{id}/contacts/{contactId}/undo` | `customer:contact` Own | Hoàn tác |
| PUT | `/customers/{id}/next-step` | `customer:contact` Own | Nút "Đặt lịch", đổi hoặc bỏ lịch |
| POST | `/customers/lookup` | `work:create` | M5: khách đã có người phụ trách chưa |

`/customers` và `/my-customers` phải thêm vào danh sách route của `auth.interceptor.ts`.

### 4.1 `GET /my-customers`

| Tham số | Giá trị |
|---|---|
| `view` | `TODAY` (mặc định), `LATE`, `DUE`, `NEVER`, `INVITING`, `USING`, `ALL` |
| `search` | Chứa trong tên, CIF hoặc số điện thoại |
| `campaignId` / `outsideCampaigns` | Nguồn khách. Dùng cùng lúc: 400 |
| `group` | Trạng thái khách trong chiến dịch đang lọc (`NOT_CONTACTED`, `UNREACHED`, `IN_PROGRESS`, `AGREED`, `LOST`). Chỉ dùng cùng `campaignId`, không thì 400 |
| `newOnly` | Chưa có CIF, hoặc CIF mở trong quý này |
| `page`, `pageSize` | Mặc định 1 và 10, tối đa 100 |

| `view` | Khách nào |
|---|---|
| `LATE` | Lịch sớm nhất đã qua ngày |
| `DUE` | Lịch hôm nay |
| `NEVER` | Có lời mời đang mở, chưa liên hệ lần nào |
| `INVITING` | Có lời mời đang mở |
| `USING` | Có ít nhất một công việc đã đóng thành công |
| `TODAY` | Có ít nhất một lý do cần liên hệ |

Lý do cần liên hệ (`reasons`), xếp theo thứ tự này, rồi theo giờ hẹn, rồi theo số ngày im lặng:

| `code` | Khi nào |
|---|---|
| `APPOINTMENT_LATE` | Quá hẹn, `days` là số ngày quá |
| `APPOINTMENT_TODAY` | Lịch hôm nay |
| `NOT_CONTACTED` | Được giao quá N ngày, chưa liên hệ, chưa có lịch |
| `NO_FOLLOW_UP` | Đang mời, lần liên hệ cuối quá N ngày, chưa có lịch |

N là tham số hệ thống mới `customerUnattendedDays`, mặc định 7. Ví dụ N = 7: giao ngày 15/12, tới 23/12 mới hiện lý do (8 ngày). Nhắc khách đang dùng dịch vụ chưa làm vì chưa chốt ngưỡng (câu 10, §9.2).

```json
{
  "page": {
    "items": [{
      "id": "c1000000-0000-0000-0000-000000000001",
      "name": "Khách A", "cif": "1000001", "phone": "0900000001", "isNew": false,
      "lastContact": { "at": "2027-01-10T02:00:00Z", "channel": "CALL", "result": "TALKED", "note": "Gọi lại sau Tết" },
      "nextStep": { "type": "CALL_BACK", "at": "2027-01-16T02:00:00Z" },
      "reasons": [{ "code": "APPOINTMENT_LATE", "days": 2 }],
      "invitations": [{ "campaignCustomerId": "cc000000-0000-0000-0000-000000000001", "campaignId": "ca000000-0000-0000-0000-000000000001",
        "campaignCode": "CD-01", "campaignName": "Tiết kiệm đầu năm", "workTypeId": "d0000000-0000-0000-0000-000000000001", "workTypeName": "Gửi tiết kiệm", "contactStatus": "CALLED", "group": "IN_PROGRESS", "endDate": "2027-03-31" }],
      "openWorks": [{ "workId": "f0000000-0000-0000-0000-000000000001", "workTypeName": "Mở thẻ", "status": "IN_PROGRESS", "plannedEndDate": "2027-01-29", "assigneeName": "Nhân viên B" }],
      "usedServices": ["Ngân hàng điện tử"]
    }],
    "totalCount": 1, "page": 1, "pageSize": 10
  },
  "counts": { "TODAY": 1, "LATE": 1, "DUE": 0, "NEVER": 0, "INVITING": 1, "USING": 1, "ALL": 1 },
  "sources": { "campaigns": [{ "campaignId": "ca000000-0000-0000-0000-000000000001", "code": "CD-01", "name": "Tiết kiệm đầu năm", "ended": false, "count": 1 }], "outside": 0 },
  "campaign": null
}
```

- Mỗi khách một dòng. `counts` theo mọi bộ lọc trừ `view`. `sources` không theo bộ lọc.
- `campaign` chỉ có khi lọc theo một chiến dịch: `campaignId`, `code`, `name`, `ended`, `daysLeft` (âm khi quá hạn), `byGroup` (năm nhóm, khách của tôi), `coreConfirmed`.
- Chiến dịch không còn chạy thì lời mời không tính là đang mở.
- `nextStep` là lịch sớm nhất trong các lời mời đang mở của tôi và lịch của khách.
- `lastContact.result`: lần liên hệ có nhiều kết quả thì lấy kết quả quan trọng nhất (`AGREED`, `WANTS_MORE`, `NEEDS_SUPPORT`, `COMPLAINT`, `TALKED`, `LOST`, `NO_ANSWER`).
- `openWorks` không lặp lại công việc đang chờ của một lời mời đang mở. Việc của người khác: `workId` null.
- Khách có trạng thái đã liên hệ nhưng không có lần liên hệ nào được lưu (dữ liệu mẫu cũ): không vào `NEVER`, và không có lý do vì không biết ngày liên hệ.
- `outside`: khách có công việc không gắn chiến dịch, hoặc không có lời mời nào của tôi.

### 4.2 `GET /customers/{id}` và các phần đọc khác

Trả các trường của một dòng §4.1, thêm `owner` (`employeeId`, `name`, null nếu chưa phân bổ), `sources` (như §4.1, của riêng khách này) và `canContact` (khách là của tôi và tôi có quyền `customer:contact`).

Phạm vi: nhân viên chỉ xem khách của mình. Trưởng phòng và giám đốc xem thêm khách mà nhân viên trong phòng hoặc chi nhánh đang phụ trách, từng nhận lời mời hoặc có công việc. Khách chưa phân bổ cho ai trong phạm vi: 404. `invitations` chỉ gồm lời mời trong phạm vi người xem.

- `timeline`: tham số `page`, `pageSize` (mặc định 1 và 10, tối đa 100), mới nhất trước. `items[]` gồm `at`, `kind` (`CONTACT`, `WORK_CREATED`, `RESULT_SUBMITTED`), `employeeName`, `channel`, `results[]` (`result`, `campaignCode`), `note`, `nextStep`, `workTypeName`. Trường không thuộc loại đó là null. Lần đã hoàn tác, công việc còn chờ lời mời, hồ sơ nháp hoặc đã rút không hiện.
- Chưa có loại `NEXT_STEP_SET`: nút "Đặt lịch" chỉ đổi lịch đang chờ, chưa có chỗ lưu lịch sử đặt. Lịch đặt trong lúc ghi liên hệ nằm ở `nextStep` của dòng `CONTACT`.
- `service-history`: như `GET /works/{id}/service-history` (`WORK_CONTRACT.md` §3.9) nhưng đi từ khách, nên khách chưa có CIF vẫn có lịch sử (`unavailableReason` luôn null). Mã và KPI theo phạm vi `work:read` của người gọi.

### 4.3 `GET /customers/{id}/contact-form`

Chỉ cho khách của tôi, kể cả khi người gọi là trưởng phòng.

| Trường | Nội dung |
|---|---|
| `customerId`, `name`, `cif`, `phone` | Khách |
| `recentContacts[]` | Ba lần liên hệ gần nhất, như một dòng `CONTACT` của `timeline` |
| `nextStep` | Lịch chưa tới giờ. Lưu mà không gửi `nextStep` thì giữ lịch này |
| `invitations[]` | `invitation` (như §4.1), `note` (ghi chú của danh sách chiến dịch), `options[]` đủ 12 cặp `channel`, `result` và `lockReason` (null là được ghi) |
| `hasUsedServices` | Hiện nhóm "Dịch vụ đang dùng" |
| `workTypes[]` | `id`, `code`, `name`: loại công việc theo chức danh của tôi |
| `openWorks[]` | `workId`, `workTypeId`, `workTypeName`, `plannedEndDate`: việc đang mở của tôi; chọn trùng loại thì nối vào việc đó |

Giao diện không tự tính lại luật bước.

### 4.4 `POST /customers/{id}/contacts`

```json
{
  "channel": "CALL",
  "note": "Khách đồng ý gửi 6 tháng, muốn mở thêm thẻ",
  "results": [
    { "campaignCustomerId": "cc000000-0000-0000-0000-000000000001", "result": "AGREED" }
  ],
  "works": [
    { "campaignCustomerId": "cc000000-0000-0000-0000-000000000001", "dueDate": "2027-01-29" },
    { "workTypeId": "d0000000-0000-0000-0000-000000000002", "dueDate": "2027-02-05" }
  ],
  "nextStep": null,
  "customerCif": "1000001"
}
```

| Trường | Quy tắc |
|---|---|
| `channel` | Bắt buộc: `CALL`, `MESSAGE`, `MEETING` |
| `note` | ≤500 ký tự. Bắt buộc khi `lostReason = OTHER` |
| `results` | Ít nhất một dòng, mỗi lời mời tối đa một dòng. `campaignCustomerId` null là "Dịch vụ đang dùng", tối đa một dòng |
| `results[].result` | Lời mời: `NO_ANSWER`, `TALKED`, `AGREED`, `LOST`. Dịch vụ đang dùng: `NO_ANSWER`, `TALKED`, `WANTS_MORE`, `NEEDS_SUPPORT`, `COMPLAINT` |
| `results[].lostReason` | Bắt buộc khi `LOST`, giá trị ở `CAMPAIGN_CONTRACT.md` §5.3 |
| `works` | Mỗi dịch vụ một dòng. Lời mời `AGREED` phải có đúng một dòng. `NEEDS_SUPPORT` cần dòng `WT_SUPPORT`, `COMPLAINT` cần dòng `WT_COMPLAINT`, `WANTS_MORE` cần ít nhất một dòng dịch vụ |
| `works[].dueDate` | Bắt buộc, không trước hôm nay |
| `nextStep` | Chỉ khi có `NO_ANSWER` hoặc `TALKED`. Không gửi: giữ lịch chưa tới giờ. `{ "type": "NONE" }`: bỏ lịch. `CALL_BACK`, `APPOINTMENT`, `SEND_DOCUMENTS`: cần `at` sau giờ hiện tại, 07:00-20:30 giờ Việt Nam, chẵn 30 phút |
| `customerCif` | Không bắt buộc. Chỉ nhận khi có `AGREED` và khách chưa có CIF |

Việc xảy ra, **tất cả trong một giao dịch**, lỗi một chỗ thì không lưu gì:
1. Khóa bản ghi khách, rồi các lời mời, kiểm luật bước §5.
2. Lưu một `customer_contact` và các dòng kết quả, đổi trạng thái từng lời mời, đặt lịch.
3. Tạo công việc. Việc từ lời mời gắn chiến dịch và `campaign_customer.work_id`. Các việc khác không gắn chiến dịch. Việc do khách đồng ý bắt đầu ở `IN_PROGRESS`, các việc khác ở `NEW`.
4. Loại dịch vụ đã có công việc đang mở của tôi cho khách này: nối vào việc đó, không tạo việc thứ hai, không đổi hạn.

Dịch vụ trùng sản phẩm của một lời mời đang mở phải ghi bằng `AGREED`, không thêm bằng `workTypeId`.

`201`, `data`:

```json
{
  "contactId": "ab000000-0000-0000-0000-000000000001",
  "undoUntil": "2027-01-18T03:05:00Z",
  "invitations": [{ "campaignCustomerId": "cc000000-0000-0000-0000-000000000001", "contactStatus": "CLOSED" }],
  "works": [{ "workId": "f0000000-0000-0000-0000-000000000002", "code": "WRK-20270118-0001", "workTypeName": "Gửi tiết kiệm", "dueDate": "2027-01-29", "created": true }],
  "nextStep": null
}
```

`created: false` là việc đang mở được nối vào.

### 4.5 `POST /customers/{id}/contacts/{contactId}/undo`

Chỉ lần mới nhất của chính mình, trong 5 phút. Trả lời mời, lịch, CIF vừa nhập và người phụ trách về như trước. Đánh dấu `undone_at`, giữ dòng liên hệ trong DB.

Công việc vừa tạo được **đóng `CANCELLED` với lý do `CREATED_BY_MISTAKE`** và ẩn khỏi danh sách, số đếm; không xóa dòng. Chỉ làm khi chưa ai đụng tới: chưa có mã, hồ sơ, khiếu nại, bàn giao, sửa kế hoạch hay đổi trạng thái. Nếu đã đụng: 409 `CONTACT_UNDO_UNAVAILABLE`, không hoàn tác một phần. Việc cũ được nối hoặc mở lại thì trở về trạng thái trước.

### 4.6 `PUT /customers/{id}/next-step`

`{ "type": "CALL_BACK", "at": "2027-01-20T02:00:00Z", "campaignCustomerIds": ["..."] }`. `type = NONE` bỏ lịch. Không gửi `campaignCustomerIds`: áp cho mọi lời mời đang mở của tôi, hoặc cho khách nếu không có lời mời. Đặt lịch không đổi trạng thái khi khách còn "Chưa liên hệ". Với khách "Đã gọi", đặt `APPOINTMENT` thì sang "Đã hẹn gặp".

### 4.7 `POST /customers/lookup`

Gửi `{ "cif": "...", "phone": null }` trong body (có `cif` thì tìm theo `cif`; thiếu cả hai: 400) để CIF và số điện thoại không nằm trên URL. Trả `exists`, `ownerName`, `isMine`. Khách do chi nhánh khác phụ trách: chỉ trả `exists: true`, `ownerName: null`. Đây là lời nhắc, không chặn tạo việc.

## 5. Luật bước

Kiểm riêng từng lời mời, ở BLL (quyết định 31/12/2026).

| Đang ở | Được ghi | Tới |
|---|---|---|
| `NOT_CONTACTED` | Gọi, nhắn tin | `CALLED` |
| `CALLED` | Gọi, nhắn tin; đặt hẹn gặp | `CALLED` hoặc `APPOINTMENT_SET` |
| `APPOINTMENT_SET` | Gặp; gọi, nhắn tin để dời hoặc bỏ lịch | `MET`, giữ nguyên, hoặc `CALLED` |
| `MET` | Mọi kênh, đặt hẹn thêm | `MET` |

- `AGREED` qua điện thoại được ở mọi bước nếu khách nghe máy. Các bước sau hiện "Không cần gặp".
- `AGREED` qua tin nhắn chỉ được khi đã từng trao đổi với khách.
- `LOST` được ở mọi bước.
- Một lần lưu được đi nhiều bước nếu việc đó xảy ra thật: khách "Chưa liên hệ", gọi được và hẹn gặp luôn thì tới `APPOINTMENT_SET`.
- Khách "Chưa liên hệ" chỉ được đặt lịch gọi hoặc gửi hồ sơ; hẹn gặp bị khóa nếu lần lưu đó không trao đổi được với khách.
- Không lùi về `NOT_CONTACTED`, trừ Hoàn tác.
- Khách than phiền, cần hỗ trợ hoặc muốn thêm dịch vụ trong lúc đang mời: lời mời ghi `TALKED` và vẫn mở.

**Đổi ý sau khi đồng ý:** ghi `LOST` được khi công việc chưa có mã và không có hồ sơ chờ thẩm định; công việc đóng theo lý do. Mở lại khách thì công việc vẫn đóng. Đồng ý lại thì mở lại chính công việc cũ với hạn mới.

## 6. Mã lỗi

| Mã | HTTP | Khi nào |
|---|---|---|
| `VALIDATION_ERROR` | 400 | Thiếu trường, sai giá trị, hạn trước hôm nay, sai khung giờ |
| `NOT_FOUND` | 404 | Khách hoặc lời mời không có, hoặc ngoài phạm vi |
| `CONTACT_STEP_NOT_ALLOWED` (mới) | 409 | Nhảy bước. `errors` ghi lời mời và `lockReason`: `MEETING_NEEDS_APPOINTMENT`, `APPOINTMENT_NEEDS_CALL`, `AGREE_NEEDS_TALK` |
| `CUSTOMER_SERVICE_INVITED` (mới) | 409 | Thêm dịch vụ trùng sản phẩm của lời mời đang mở |
| `CAMPAIGN_CUSTOMER_CLOSED` | 409 | Lời mời đã có kết quả cuối, gồm cả lần bấm lưu thứ hai |
| `CAMPAIGN_CUSTOMER_CIF_TAKEN` | 409 | CIF đã thuộc khách khác trong chiến dịch |
| `CAMPAIGN_NOT_RUNNING` | 409 | Chiến dịch không còn chạy |
| `EMPLOYEE_NOT_PARTICIPANT` | 400 | Không còn tham gia chiến dịch |
| `CONTACT_UNDO_UNAVAILABLE` | 409 | Quá 5 phút, không phải lần mới nhất, hoặc đã có thay đổi sau đó |

## 7. Chuyển dữ liệu cũ

Chạy một lần trong migration, một giao dịch. Chạy lại không sinh thêm gì.

1. **Bổ sung khách** từ công việc và khách chiến dịch: gộp theo CIF, chưa có CIF thì theo số điện thoại. Nối `customer_id`. Công việc chỉ có tên khách thì để trống và đưa vào danh sách cần xem.
2. **Đặt người phụ trách**: người giữ lời mời hoặc công việc đang mở mới nhất, không có thì người giữ công việc gần nhất.
3. **Chuyển liên hệ và bước tiếp theo** từ `work_activity` và `work` sang khách. Bước này phải xong trước bước 4.
4. **Xử lý công việc tạo sẵn**:

| Khách | Công việc |
|---|---|
| Đồng ý | Giữ việc và liên kết. Việc **còn mở** mà chưa có hạn: lấy ngày kết thúc chiến dịch. Việc đã đóng không đổi hạn, để tỷ lệ đúng hạn cũ không đổi |
| Đang mời | Gỡ liên kết, đóng `CANCELLED` + `CREATED_BY_MISTAKE`, nhật ký "Đổi cách tạo việc" |
| Không thành công | Như trên. Lý do vẫn lưu ở khách |
| Chưa đồng ý nhưng việc có mã, hồ sơ hoặc khiếu nại | **Không đổi gì.** Ghi mã công việc ra nhật ký migration để người dùng xem |

- Không xóa công việc nào.
- Việc `CREATED_BY_MISTAKE` không tính vào danh sách và mọi số đếm công việc. Ngoại lệ: việc do người khác giao, có hạn và chưa được quản lý xác nhận (`WORK_LIFECYCLE_CONTRACT.md` mục 6) vẫn hiện cho tới khi xác nhận.
- Migration là `CloseUnagreedLeadWorks`. Mã việc ngoại lệ được ghi ở mức WARNING trong nhật ký PostgreSQL.
- Seed `07_operations_2027.sql` không tạo việc cho khách của chiến dịch 2027 nữa, và có lần liên hệ mẫu cho M12.

**Số đếm trên dữ liệu mẫu (02/01/2027, chỉ đọc):**

| Nhóm | Chiến dịch đang chạy | Chiến dịch đã hoàn thành |
|---|---:|---:|
| Đồng ý, giữ việc | 29 | 647 |
| Đang mời, có việc | 195 | 13.799 (đã ngừng sẵn) |
| Không thành công, có việc | 17 | 160 (đã ngừng sẵn) |
| Chưa đồng ý mà có mã, hồ sơ hoặc khiếu nại | 0 | 0 |

- Cần bổ sung 13.469 bản ghi khách trên tổng 16.612 CIF. Không có CIF nào có hai người đang giữ việc.
- Migration không tự dựng lịch sử liên hệ từ trạng thái khách. Lần liên hệ mẫu do seed 07 thêm.
- Đây là DB mẫu. Trước khi chạy ở nơi khác phải đếm lại bằng cùng câu truy vấn.

**Kiểm trước và sau:** tổng KPI, mã giao dịch và hồ sơ phải giữ nguyên. Số công việc và tỷ lệ đúng hạn ghi lại cả hai lần để giải thích chênh lệch.

**Quay lại:** `Down` bỏ cột và bảng mới nhưng không mở lại công việc đã đóng. Cần sao lưu DB trước khi chạy.

## 8. Ảnh hưởng tới phần khác

- Kết thúc chiến dịch: việc của khách đã đồng ý được giữ, việc dịch vụ khác không gắn chiến dịch nên không bị hủy.
- Tiến độ theo tuần tính theo liên hệ của khách. Người tham gia đếm khách thay cho công việc.
- Khách đã phân bổ nhưng chưa đồng ý không còn xuất hiện ở Công việc của tôi.
- `POST /works/{id}/contacts`, `/undo` và `GET /works/my-customers` bị bỏ. Ghi liên hệ cho việc ngoài chiến dịch đi qua khách.
- Bỏ màn Chiến dịch của tôi (M6). M12 hiện dải chiến dịch khi lọc theo Nguồn. Màn và endpoint `/my-campaigns` cũ chỉ giữ tới khi M12 chạy được.
- Phần cho M7 (số theo nhân viên, lọc theo phòng, phân bổ một phần) không làm ở đây.

## 9. Điểm kỹ thuật và điểm nghiệp vụ

### 9.1 Điểm kỹ thuật: hiện thực quyết định đã có

| Điểm | Quyết định gốc |
|---|---|
| `customer` cho phép chưa có CIF, chặn trùng theo CIF hoặc số điện thoại, người phụ trách là người tạo (§2.1) | 10/12/2026, bảng khách dùng chung |
| Phân bổ không tạo việc; đồng ý mới tạo, mỗi dịch vụ một việc có hạn (§1, §4.4) | Luồng hai nhánh |
| Liên hệ gắn với khách, khách ở hai chiến dịch có một lịch sử, kết quả riêng từng lời mời (§2.2) | "Một hộp lưu cả liên hệ và công việc" |
| Chặn nhảy bước ở backend (§5) | 31/12/2026, cách B "không cần gặp" |
| Hoàn tác trong 5 phút, gỡ cả việc vừa tạo (§4.5) | Quyết định Hoàn tác 5 phút |
| Chuyển liên hệ trước, rồi đóng việc "Tạo nhầm", không xóa (§7) | Quyết định về việc cũ |
| Hai loại việc hỗ trợ, khiếu nại không có KPI (§2.3) | Quyết định hai loại việc mới |
| Không xem được mã và KPI của dịch vụ do người khác xử lý (§3) | Quyết định lịch sử dịch vụ |

Đã rà 02/01/2027:
- Hai quyền mới `customer:read`, `customer:contact` và ba điều kiện "khách của tôi" (§3): chấp nhận.
- Hoàn tác đóng việc "Tạo nhầm" và ẩn, không xóa (§4.5).
- Hai nhân viên cùng chi nhánh xem lịch sử liên hệ của nhau; bỏ màn M6 (quyết định 01/01/2027).

### 9.2 Điểm nghiệp vụ mới: chờ người dùng

Chưa code phần nào, trừ cách tạm giữ hành vi hiện tại. Số câu theo `.ai-local/plans/cau-hoi-sang-02-01.md`.

| Câu | Cách tạm | Đề xuất |
|---|---|---|
| 4. Hẹn gặp của khách có hai lời mời | Khóa theo từng lời mời, như mockup | Xét theo khách |
| 7. Công việc tạo sẵn của chiến dịch đã hoàn thành có đổi sang "Tạo nhầm" không? 13.959 việc này đã ngừng sẵn | Không đụng, chỉ xử lý chiến dịch chưa kết thúc | Giữ như cách tạm, để báo cáo kỳ cũ không đổi |
| Ghi chú liên hệ của nhân viên khác cùng chi nhánh | Không hiện | Giữ như cách tạm |
| 10. Bao lâu thì nhắc khách đang dùng dịch vụ (mockup giả định 90 ngày) | Chưa nhắc | Chốt số ngày rồi mới làm |
| 11. Nhân viên xem sự kiện rủi ro trên việc của mình | Chưa cho xem | Cho xem, không sửa |
| 12. Nhập CIF lần đầu ở việc ngoài chiến dịch | Chưa có nút | Cho nhập, không cần lý do ở lần đầu |
| 13. Cột riêng cho giá trị khai | Vẫn lưu trong `comment`, chưa tạo bảng | Tạo bảng ở §2.3 |

Câu 7 sửa lại bảng ở §7: cho tới khi người dùng chốt, migration chỉ đổi việc của chiến dịch chưa kết thúc.

## 10. Hợp đồng phải sửa sau khi duyệt

| Tài liệu | Mục |
|---|---|
| `CAMPAIGN_CONTRACT.md` | §5.0, §5.1, §5.2, §5.5, §5.6, §5.7: bỏ "phân bổ là tạo việc" |
| `WORK_CONTRACT.md` | §3.7, §3.8, §3.9 |
| `ROLE_PERMISSION_MATRIX_CONTRACT.md` | Hai quyền mới |
| `SUBMISSION_VERIFICATION_KPI_RESULT_CONTRACT.md` | Chỗ lưu giá trị khai |

Thứ tự làm sau khi duyệt: migration và test PostgreSQL; luật bước và ghi liên hệ; danh sách và ngăn khách; đổi phân bổ và seed; giao diện M12 rồi M3.
