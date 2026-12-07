---
name: unit-testing-and-evidence-workbook
description: Khung hướng dẫn từng bước để thiết kế test case, viết Automated Unit Test cho Backend và Frontend, và lập file Excel Unit Test kèm tab ảnh chụp bằng chứng (Swagger cho BE, UI Element + kết quả cho FE) theo chuẩn mẫu dự án.
---

# Unit Testing & Evidence Workbook Skill

Tài liệu này là **khung quy trình tổng quát** để lập kế hoạch kiểm thử, viết **Automated Unit Test** (Backend & Frontend), và hoàn thiện **file Excel Unit Test kèm bằng chứng chụp ảnh** theo chuẩn báo cáo kiểm thử của dự án.

> **Nguyên tắc cốt lõi:** Tài liệu chỉ mô tả khung thực hiện, quy chuẩn và lưu ý chung — áp dụng linh hoạt cho mọi chức năng, API hoặc màn hình mới bằng cách thay thế các placeholder `<JIRA-ID>`, `<Feature>`, `<Endpoint>`, `<Component>`.

---

## 1. Cấu trúc chuẩn của File Excel Unit Test

Rút kinh nghiệm từ cấu trúc workbook chuẩn (`Unitest mẫu.xlsx`):

### 1.1. Quy ước đặt tên file
```text
<JIRA-ID>_<TênThànhViên>_<BE|FE> <Tên chức năng>.xlsx
```
Ví dụ: `GB-123_NguyenVanA_BE Verification Queue.xlsx` hoặc `GB-456_TranThiB_FE Personal Evaluation.xlsx`.

### 1.2. Cấu trúc các Sheet (Thẻ Excel)

Một file Excel chuẩn **luôn có `1 + N` sheet** (1 sheet tổng hợp + `N` sheet ảnh tương ứng với `N` test case):

1. **Sheet 1 — Tên bắt buộc: `Test`** (bảng tổng hợp test case)
   - **Vùng Metadata (hàng 3–4):**
     - `A3`: `JIRA` | `B3`: URL ticket Jira đầy đủ (gắn External Hyperlink trỏ tới Jira).
     - `A4`: `Reporter` | `B4`: Tên người thực hiện test.
   - **Vùng Bảng Test Case (bắt đầu từ hàng 6, định dạng Excel Table `A6:G<RowCuối>`):**

| Cột | Tiêu đề | Vai trò & Quy chuẩn ghi |
| :--- | :--- | :--- |
| **A** | `Test case#` | Mã định danh `<JIRA-ID>-01`, `<JIRA-ID>-02`... **Bắt buộc gắn Internal Hyperlink** tới `'<<JIRA-ID>-XX>'!A1`. |
| **B** | `Test case` | Tên ngắn gọn, nêu rõ hành vi được kiểm thử (VD: `Xem danh sách mặc định`, `Phân quyền truy cập`, `Hiển thị lỗi khi submit thiếu trường`). |
| **C** | `Precondition` | Điều kiện tiên quyết: đăng nhập tài khoản/role nào, dữ liệu seed tối thiểu nào phải có sẵn (`—` nếu test unauthenticated `401`). |
| **D** | `Test steps` | Các bước thao tác cụ thể theo thứ tự (`1.`, `2.`, ...). BE ghi `METHOD /path` + token/header; FE ghi luồng thao tác trên UI. |
| **E** | `Test data` | Dữ liệu đầu vào cụ thể (query params, payload JSON, giá trị biên, input sai, tài khoản dùng thử). |
| **F** | `Expected result` | Kết quả kỳ vọng **đo lường được**: HTTP status, `errorCode`, field/sort/paging (BE); text/badge/trạng thái nút/thông báo/API payload (FE). |
| **G** | `Result` | Trạng thái thực thi: `Passed` hoặc `Failed` (thống nhất một từ khóa trong cả file). |

2. **Sheet 2 trở đi — Mỗi Test Case một thẻ riêng: `<JIRA-ID>-01`, `<JIRA-ID>-02`, ...**
   - Tên tab **phải trùng khít 100%** với giá trị cột `Test case#` ở sheet `Test`.
   - Tab này dùng để **dán ảnh chụp bằng chứng thực thi** của đúng test case đó.
   - Nếu một test case kiểm thử nhiều nhánh/giá trị trong `Test data` (ví dụ thử 3–4 giá trị filter hoặc cả page hợp lệ lẫn page vượt quá giới hạn), chụp **đủ ảnh cho từng giá trị**, xếp gọn cạnh nhau hoặc từ trên xuống dưới trong cùng tab và ghi chú ngắn bên trên ảnh nếu cần phân biệt.

### 1.3. Các lỗi thường gặp cần tránh khi tạo từ file mẫu
- **Quên sửa Hyperlink cột `Test case#`:** Copy dòng từ file mẫu nhưng link vẫn trỏ sang tab cũ (`'GR-XX-01'!A1`) thay vì tab của test case hiện tại.
- **Sai/lệch tên Tab:** Cột `Test case#` ghi `<JIRA-ID>-01` nhưng tên tab chưa đổi hoặc dư khoảng trắng.
- **Mô tả chung chung:** `Expected result` chỉ ghi `"Thành công"` hoặc `"Hiển thị đúng"` thay vì nêu rõ status code, tên field, errorCode, giá trị cụ thể trên UI.
- **Thiếu ảnh cho nhánh trong `Test data`:** Cột `Test data` liệt kê 3 trường hợp nhưng tab chỉ dán ảnh của 1 trường hợp.
- **Không đồng nhất trạng thái:** Trộn lẫn `Pass` / `Passed` hoặc để dòng trống chưa điền `Result`.

---

## 2. Quy trình thực hiện theo từng bước

```text
Bước 1: Đọc Spec & Thiết kế Ma trận Test Case
   └─▶ Bước 2: Viết & Chạy Automated Unit Test (BE / FE)
          └─▶ Bước 3: Kiểm thử thực tế & Chụp ảnh Evidence (Swagger / Browser)
                 └─▶ Bước 4: Đóng gói File Excel & Rà soát Checklist
```

---

### Bước 1: Đọc Spec & Thiết kế Ma trận Test Case

Trước khi viết code test hoặc mở file Excel, rà soát tài liệu thiết kế/contract của `<Feature>` và liệt kê đủ **6 nhóm kịch bản**:

1. **Happy Path (Luồng chính mặc định):** Tạo/đọc/cập nhật/xóa thành công với dữ liệu chuẩn, đúng cấu trúc trả về hoặc hiển thị chuẩn.
2. **Filter, Search & Pagination (Lọc, Tìm kiếm, Phân trang):**
   - Lọc đơn lẻ & kết hợp nhiều bộ lọc.
   - Tìm kiếm không phân biệt hoa/thường, từ khóa có dấu/ký tự đặc biệt, từ khóa không khớp (`items=[]`, `totalCount=0`).
   - Phân trang trang giữa (`page=2&pageSize=...`) và trang vượt biên (`page=999999` → không lỗi `500`).
3. **Validation & Boundary (Kiểm tra đầu vào & Giá trị biên):**
   - Thiếu trường bắt buộc, giá trị `null`/rỗng/âm/`Guid.Empty`, sai enum, vượt min/max độ dài hoặc giá trị số.
   - Biên ngày tháng, múi giờ, làm tròn số.
4. **Business Rules & State Transitions (Nghiệp vụ & Chuyển trạng thái):**
   - Kiểm tra điều kiện chặn (VD: kỳ đã khóa, bản ghi đã duyệt/hủy, xung đột trùng lặp `409`, maker ≠ checker).
   - Tính Idempotency (gọi lặp lại thao tác xác nhận/duyệt không làm hỏng dữ liệu).
   - Thứ tự sắp xếp (deterministic ordering khi các bản ghi bằng điểm/bằng ngày).
5. **Authentication, Authorization & Data Scope (Bảo mật & Phạm vi dữ liệu):**
   - Chưa đăng nhập (`401 Unauthorized`).
   - Sai role / thiếu permission (`403 Forbidden`).
   - Kiểm tra **IDOR / Scope** (`Own` chỉ xem dữ liệu của chính mình, `Department` không xem chéo phòng khác).
6. **Edge / Empty / Error Recovery (Trạng thái rỗng & Xử lý lỗi):**
   - Chưa có dữ liệu (empty state), tải dữ liệu thất bại + nút thử lại (`retry`), thao tác async đang chạy (loading / disable chống double-submit).

> **Lưu ý phạm vi giao diện:** Webapp chỉ phục vụ và kiểm thử trên **Desktop view**; **không** viết test case hay chụp ảnh kiểm tra responsive mobile/tablet.

---

### Bước 2: Cách viết Automated Unit Test (Code)

Áp dụng mô hình **Arrange – Act – Assert (AAA)** cho mọi test:
- **Mỗi test chỉ xác minh một hành vi/kịch bản cụ thể**; đặt tên test theo mẫu `<MethodOrFeature>_<Scenario>_<ExpectedOutcome>`.
- **Dữ liệu cô lập hoàn toàn:** mỗi test tự khởi tạo state/database riêng (hoặc fresh fixture), tuyệt đối không phụ thuộc dữ liệu hay thứ tự chạy của test khác.
- **Không bỏ sót test:** không commit `fit`/`fdescribe`/`xit`/`Skip`, không dùng catch rỗng nuốt assertion.

#### 2.1. Cách viết Unit Test cho Backend (BE)

1. **Tách rõ 2 lớp kiểm thử:**
   - **Controller Tests (tầng API):**
     - Dùng service giả/stub ghi nhận tham số (`Recording...Service`) và gắn `HttpContext.User` giả với claim định danh.
     - Kiểm tra: Route template, HTTP verb (`[HttpGet]`, `[HttpPost]`...), attribute phân quyền (`[Authorize]`, `[HasPermission(...)]`), chuyển tiếp đúng tham số + `UserId` vào Service, và bọc đúng `ApiResponse<T>` / status code.
   - **Service Tests (tầng Nghiệp vụ — BLL):**
     - Chạy với `AppDbContext` cô lập (InMemory DB tên `Guid.NewGuid().ToString()` cho unit test nhanh, hoặc test DB thật khi kiểm tra constraint SQL/migration).
     - Seed dữ liệu tối thiểu nhưng đầy đủ quan hệ (tổ chức, kỳ, nhân sự, permission, bản ghi nghiệp vụ).
2. **Các điểm bắt buộc phải phủ trong BE Unit Test:**
   - **Contract & Mapping:** kiểm tra giá trị tính toán, format ngày/số (`CultureInfo.InvariantCulture`), trạng thái trả về khớp API contract.
   - **Projection & Ordering:** kiểm tra phân trang và thứ tự sắp xếp xác định (nhất là trường hợp bằng điểm/bằng ngày).
   - **Exceptions & Error Codes:** dùng `Assert.ThrowsAsync<NotFoundException / BusinessRuleException / UnauthorizedException / ConflictException>` và assert đúng `ex.ErrorCode`.
   - **Scope / Isolation:** seed thêm dữ liệu thuộc **user khác / phòng ban khác** trong cùng DB test để chắc chắn API không làm rò rỉ dữ liệu ngoài phạm vi được phép.
   - **Idempotency & Mutation:** gọi hàm thay đổi trạng thái (VD: confirm/acknowledge/approve), đọc lại kết quả từ DB/service để xác nhận dữ liệu thực sự được lưu và không ghi đè mất dữ liệu cũ (VD: vẫn giữ comment/trạng thái trước đó).
3. **Lệnh kiểm chứng BE:**
   - Build kiểm tra không warning/error: `dotnet build`
   - Chạy bộ test vừa viết hoặc toàn solution: `dotnet test --filter "<TestClassOrPrefix>"`
   - Kiểm tra format chuẩn trước khi review: `dotnet format`

#### 2.2. Cách viết Unit Test cho Frontend (FE)

1. **Tách rõ 3 đối tượng kiểm thử:**
   - **Service Tests:** dùng `provideHttpClient()` + `provideHttpClientTesting()` + `HttpTestingController`. Kiểm tra đúng HTTP Method, URL, `HttpParams`/Body gửi lên, unwrap `ApiResponse`, và throw error khi `success = false` hoặc HTTP lỗi, cuối test gọi `httpMock.verify()`.
   - **Guard / Interceptor Tests:** kiểm tra allow/redirect theo role, permission (`Own` vs `Manager`) và header token.
   - **Component Tests:** dùng `TestBed.configureTestingModule`, cung cấp mock Service/Router/Auth bằng object giả hoặc `jasmine.createSpyObj`. Tương tác qua `fixture.debugElement.query(By.css(...))` và `fixture.detectChanges()`.
2. **Các điểm bắt buộc phải phủ trong FE Unit Test:**
   - **Hiển thị dữ liệu:** kiểm tra title, badge, giá trị số/tiền tệ sau pipe, số lượng dòng bảng, class CSS theo trạng thái (VD: tăng điểm xanh `↑`, giảm điểm đỏ `↓`, badge đã xác nhận).
   - **Tương tác & Cascading UI:** thay đổi filter (Năm/Quý/Tháng, search, tab), kiểm tra danh sách option phụ thuộc được cập nhật và gọi lại service với ID mới.
   - **Modal / Drawer / Form:** mở dialog, hủy/đóng bằng nút hoặc phím `Escape`, disable nút khi điều kiện không cho phép hoặc đang xử lý, validation input khi submit sai.
   - **Luồng bất đồng bộ & Lỗi:** giả lập API trả lỗi bằng `throwError(() => new Error(...))` cho **mọi hành động chính** (tải dữ liệu ban đầu + nút Retry, submit form/modal, tải drilldown/drawer) để chắc chắn UI không bị kẹt spinner (`loading = false`) và có hiển thị thông báo lỗi (`role="alert"`).
   - **Hủy Request / Lifecycle:** đảm bảo component có `takeUntilDestroyed` và hủy subscription đang chạy khi người dùng đổi bộ lọc nhanh.
3. **Lệnh kiểm chứng FE:**
   - Format & Lint: kiểm tra Prettier + ESLint không lỗi/cảnh báo.
   - Chạy unit test headless: chạy spec riêng trong lúc phát triển rồi chạy toàn bộ suite để chắc chắn không vỡ test khác và đạt coverage.
   - Production build: kiểm tra `ng build` không lỗi biên dịch template và không vượt style budget.

---

### Bước 3: Kiểm thử thực tế & Chụp ảnh Bằng chứng (Bắt buộc cho từng Test Case)

Sau khi code và unit test tự động đã xanh, khởi chạy môi trường (API + DB seed + Frontend) để thực hiện kiểm thử thực tế và chụp ảnh cho **từng Test Case** vào **từng Tab riêng trong Excel**.

#### 3.1. Quy chuẩn chụp ảnh cho Backend (Swagger UI)
Với mỗi `<JIRA-ID>-XX` ở BE, thực hiện trực tiếp trên **Swagger UI** (đã `Authorize` bằng Bearer token của đúng role trong `Precondition`):

1. **Những thành phần BẮT BUỘC phải thấy rõ trong ảnh chụp Swagger:**
   - **Khối Request (`Curl` và `Request URL`):** thấy rõ HTTP Method, đường dẫn endpoint, query parameters hoặc Request Body đã gửi, và có/không có `Authorization: Bearer ...` (đối với case `401`).
   - **Khối `Server response`:** thấy rõ HTTP status **`Code`** (`200`, `400`, `401`, `403`, `404`, `409`).
   - **Khối `Response body`:** cuộn tới phần JSON chứng minh kết quả khớp `Expected result` (VD: danh sách `items`, tổng `totalCount`, đúng `status`/`errorCode`, hoặc thông báo lỗi tiếng Việt/Anh chuẩn xác).
   - **Khối `Response headers` (khuyến nghị giữ trong khung chụp):** giúp đối chiếu `content-type`, `date`, `x-trace-id`.
2. **Mẹo chụp ảnh BE dễ chấm, không bị từ chối:**
   - Nếu `Response body` dài, ưu tiên hiển thị phần đầu có metadata quan trọng hoặc chụp 2 ảnh nối tiếp nếu cần thấy cả cuối payload.
   - Nếu 1 test case thử nhiều tham số (VD: `status=A`, `status=B`, `status=INVALID`), **chụp đủ từng request**, xếp các ảnh thành hàng hoặc cột ngay ngắn trong cùng tab `<JIRA-ID>-XX` và thêm dòng tiêu đề nhỏ phía trên mỗi ảnh (`[Input: matchStatus=NONE]`, `[Input: matchStatus=MATCHED]`).
   - Với case phân quyền (`401`, `403`), phải thấy rõ response trả `401` hoặc `403` với `errorCode: "FORBIDDEN"`.

#### 3.2. Quy chuẩn chụp ảnh cho Frontend (Trình duyệt thực tế)
Với mỗi `<JIRA-ID>-XX` ở FE, thao tác trực tiếp trên **trình duyệt** ở đúng route màn hình cần test:

1. **Những thành phần BẮT BUỘC phải thấy rõ trong ảnh chụp FE:**
   - **Ngữ cảnh phiên làm việc:** Thanh **URL address bar** (thấy đúng route), **Role / Tài khoản đang đăng nhập** (trên sidebar hoặc header) để chứng minh đúng `Precondition`.
   - **Element đang được test:** Khoanh rõ hoặc hiển thị trực diện thành phần UI vừa thao tác (ô filter vừa chọn, dòng dữ liệu vừa click, modal vừa mở, nút vừa chuyển sang `disabled` hoặc badge trạng thái).
   - **Kết quả hiển thị thực tế:** Dữ liệu mới được cập nhật trên bảng/card, thông báo thành công (`alert-success`), thông báo lỗi validation/`role="alert"`, hoặc trạng thái rỗng.
2. **Khi nào cần chụp kèm Browser DevTools (`F12`):**
   - **Kiểm tra dữ liệu gửi/nhận với BE:** Mở tab **DevTools → Network** (chọn đúng request XHR/Fetch vừa gọi, thấy **Status Code** + tab **Payload** hoặc **Response**) đặt bên cạnh/dưới giao diện UI đang hiển thị kết quả tương ứng.
   - **Kiểm tra trạng thái lỗi API / Fallback:** Khi test FE xử lý lỗi `400/403/500`, có thể bật Network (hoặc block request / gửi dữ liệu lỗi) để ảnh vừa thấy response lỗi ở Network vừa thấy UI hiển thị đúng alert và nút Retry (không bị trắng trang hay kẹt loading).
3. **Mẹo chụp ảnh FE dễ đọc:**
   - Thực hiện kiểm thử và chụp ở kích thước màn hình **Desktop view** chuẩn, zoom trình duyệt ở `100%` (tránh cắt chữ hoặc mờ chữ). Không chụp kiểm thử responsive mobile/tablet.
   - Với luồng 2 bước (VD: `Trước khi xác nhận` → `Sau khi bấm xác nhận`), đặt 2 ảnh theo thứ tự trái → phải (hoặc trên → dưới) có chú thích `Before` / `After` rõ ràng trong tab `<JIRA-ID>-XX`.

---

### Bước 4: Đóng gói File Excel & Pre-Submit Checklist

Trước khi hoàn tất và bàn giao file Excel Unit Test, kiểm tra lần lượt **10 mục** sau:

- [ ] **1. Tên file:** Đúng chuẩn `<JIRA-ID>_<TênThànhViên>_<BE|FE> <Tên chức năng>.xlsx`.
- [ ] **2. Metadata (`Test` sheet):** Ô `B3` đúng link Jira (có External Hyperlink), ô `B4` đúng tên Reporter.
- [ ] **3. Định dạng bảng:** Sheet `Test` có đủ 7 cột từ `A6:G<N>` (`Test case#`, `Test case`, `Precondition`, `Test steps`, `Test data`, `Expected result`, `Result`), bật `Wrap Text` và căn chỉnh độ rộng cột dễ đọc.
- [ ] **4. Độ phủ Test Case:** Có đủ các nhóm: Happy path, Filter/Search/Paging, Validation/Biên, Business Rule/State, Auth/Role/Scope (`401`/`403`/IDOR), Empty/Error/Retry.
- [ ] **5. Tên Tab khớp 100%:** Mỗi dòng ở bảng `Test` đều có 1 tab riêng mang tên đúng hệt mã `Test case#`, không còn tab thừa hay tab nháp (`GR-XX-01`).
- [ ] **6. Hyperlink nội bộ hoạt động:** Bấm từng ô cột `A` (`Test case#`) ở sheet `Test` đều nhảy đúng về `'<TestCaseID>'!A1`.
- [ ] **7. Ảnh bằng chứng đầy đủ & sắc nét:**
  - BE: thấy rõ `Request URL`/`Curl` + HTTP `Code` + `Response body` khớp kỳ vọng.
  - FE: thấy rõ URL/Role + **Element được test** + **Kết quả hiển thị** (+ DevTools Network nếu test payload/lỗi API).
- [ ] **8. Đủ ảnh cho multi-data case:** Nếu `Test data` ghi nhiều giá trị thử nghiệm, trong tab phải có đủ ảnh tương ứng cho các giá trị đó.
- [ ] **9. Trạng thái `Result`:** Mọi test case đều đã điền nhất quán `Passed` (hoặc ghi rõ `Failed` kèm mô tả bug/Jira liên kết nếu có lỗi đang tồn tại).
- [ ] **10. Automated Tests & Build xanh:** Toàn bộ unit test code mới (BE `dotnet test` / FE `ng test`), formatter (`dotnet format` / `prettier`) và linter đều đã chạy pass sau lần chỉnh sửa cuối cùng.

