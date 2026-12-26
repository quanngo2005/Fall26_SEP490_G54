# BPMS · Seed Data Master Spec v1.4

Bản hợp nhất ngày 21/12/2026 · Nền v1.3 · SEP490-G54

## Quyết định áp dụng từ 21/12/2026

Đọc phần này trước phần gốc và các phụ lục audit. Nếu có khác biệt, áp dụng quyết định mới nhất cho đúng vấn đề. Các quy tắc khác của hai Master Spec giữ nguyên. Tài liệu này ghi yêu cầu nghiệp vụ. Trạng thái kiểm thử và quyền triển khai do checkpoint và handoff riêng xác định.

### Phase 3 · P3D-01–10 · 1B 2B 3B 4B 5B 6A 7B 8B 9B 10B

| ID | Quy tắc và điều kiện nghiệm thu |
|---|---|
| P3D-01 B | Không giới hạn số đợt theo số lần. Kiểm tra quyền, hiệu lực, phần chưa dùng, trạng thái kết thúc và hạn mức được duyệt theo AUDIT-D02 tại ngày nghiệp vụ. Tổng thực chi hợp lệ sau điều chỉnh không được vượt trần, kể cả ghi đồng thời. Thu gốc không tái cấp hạn mức. |
| P3D-02 B | Tại chi tiết Work tín dụng DONE đủ điều kiện, cho RM bổ sung giao dịch riêng. Giữ DONE và SLA. Hiển thị hạn mức, đã giải ngân, còn lại, trạng thái kết thúc và từng đợt. T04/X10 một Work 3 tỷ, ngày 29/12/2026 giải ngân 1 tỷ, ngày 10/01/2027 giải ngân 0,8 tỷ. Còn 1,2 tỷ nếu hồ sơ vẫn mở. Không tạo trước giao dịch tháng 2. |
| P3D-03 B | Import từ chối từng dòng có ngày nghiệp vụ sau BusinessDate. Báo dòng và nguyên nhân. Trong file 100 dòng có 2 dòng tương lai, xử lý 98 dòng còn lại nếu hợp lệ. Không ghi ledger/Actual hay xếp hàng tự chạy cho dòng bị từ chối. Phân biệt với cutoff riêng của seed. |
| P3D-04 B | Manual và import dùng mã giao dịch chuẩn hóa trong cùng không gian định danh nguồn. Xác minh phạm vi duy nhất thực tế trước khi chọn khóa vật lý. Không đưa kênh nhập vào khóa. Cùng sự kiện chỉ ghi một lần, vẫn cho phép nhiều đóng góp KPI hợp lệ. Chống trùng cả hai thứ tự, chạy lại và ghi đồng thời. |
| P3D-05 B | Cùng khóa nhưng khác số tiền hoặc dữ liệu trọng yếu thì giữ bản đã ghi, ghi nhận xung đột để đối soát, chưa cộng thêm. Điều chỉnh có xác nhận theo AUDIT-D01, không ghi đè. |
| P3D-06 A | NEW_CUST thuộc ngày tạo CIF thực sự hợp lệ. Tạo ngày 28/12/2026 và mở tài khoản ngày 05/01/2027 thì tháng 12 có 1 KH mới, tháng 1 có 1 TK mới. Chỉ một lần trên toàn ngân hàng, cho RM tạo CIF có bằng chứng. Đóng rồi mở lại, đổi đơn vị hoặc thêm tài khoản không tạo KH mới. Thiếu bằng chứng thì chờ đối soát. |
| P3D-07 B có điều kiện | Ưu tiên ngày mở CIF nghiệp vụ trên Customer hiện có nếu CIF duy nhất toàn hệ thống và truy vết được nguồn, RM. Không dùng CreatedAt kỹ thuật thay ngày mở CIF. Nếu không đáp ứng, trình bằng chứng và thiết kế CIF Master riêng trước khi đổi kiến trúc. |
| P3D-08 B | Rating hợp lệ là nguồn chính của CSAT. Tính lại từ tổng điểm và số quan sát thật. Bổ sung rating mô phỏng có căn cứ trong dữ liệu demo. Không bịa mẫu số hoặc ép đủ coverage. Không có quan sát là thiếu dữ liệu. Ví dụ 5,4,5,3,4 cho 21/5 = 4,2. |
| P3D-09 B | Đưa quy mô D05 gần 80 Work/RM/tháng bằng Work tư vấn hoặc chưa chuyển đổi hợp lý. Phân bổ theo thời gian làm việc thực tế và mùa vụ. Không ép số lượng cố định, không thêm Actual giả hay thay mốc D04. |
| P3D-10 B | Khi người dùng đã sửa trọng số B DRAFT, giữ thay đổi, cảnh báo rõ, bỏ qua phần xung đột và tiếp tục phần độc lập. Chặn phần phụ thuộc không còn hợp lệ. Không tự duyệt, reset, tạo version trùng hay ghi đè sau duyệt. |

### Các vòng phê duyệt trước vẫn áp dụng

- **CP-D01–06 · 1B 2B 3C 4C 5B 6C.** Publish theo chi nhánh. Finalize kỳ chung phải có quyền All nếu tác động ngoài phạm vi hoặc chưa chứng minh được phạm vi an toàn. Profile ACTIVE hoặc INACTIVE phải từng được duyệt và đúng hiệu lực. Giao dịch muộn thuộc kỳ khóa giữ IN_REVIEW, giữ ngày gốc và lý do, không tạo Actual hay dời kỳ. Tổng hợp theo phòng tại ngày nghiệp vụ. BALANCE dùng snapshot có phiên bản. SUM có dấu và AVG được kiểm tra ở cả Backend và PostgreSQL.
- **P2A-01–06 · 1C 2C 3C 4B 5B 6B.** Hai bảng employee_department_history và kpi_balance_snapshot. Bổ sung evaluation_profile.approved_at và kpi_definition.allows_negative_actual. Chuyển phòng từ đầu tháng kế tiếp. Khoảng phòng [from,to) không chồng nhau, ưu tiên exclusion GiST, dự phòng trigger có kiểm soát đồng thời nếu cần. Chỉ backfill có bằng chứng. Chặn Down có nguy cơ mất dữ liệu. Không cộng snapshot qua ngày hoặc revision. Chọn bản hợp lệ theo Spec 03, độc lập Target version.
- **SD-KPI-01–05 · 1A 2B 3B 4B 5B.** SALES A2025 INACTIVE đã duyệt, A2026 ACTIVE tại 21/12/2026, B2027 DRAFT chưa duyệt. Mỗi bản áp dụng cho năm tương ứng, DB lưu ngày cuối inclusive 31/12. Mốc duyệt mô phỏng A2025 và A2026 lần lượt 20/12/2024 và 20/12/2025. Không tự áp timeline cho Manager. Thiếu Profile hợp lệ không chấm 0 hay fallback năm cũ. Bổ sung HireDate mô phỏng CN-HN khi thiếu, giữ NV046-SO 01/09/2026 và NV047-SO 01/11/2026. Đối soát phí bảo hiểm với hợp đồng, không ép đạt Target.
- **P2R-01–06 · 1B 2B 3C 4B 5B 6B.** Cho duyệt B ngày 18/01 hiệu lực từ 01/01/2027 khi kỳ và kỳ cha cho phép, không vướng watermark hoặc kết quả chính thức. Giữ mốc duyệt thật theo timeline, không tự chạy lại đánh giá hoàn thành. Bản đã duyệt bất biến về nội dung, sửa qua version DRAFT mới. Giữ nguyên CN-HL, dùng fixture độc lập. CIF theo P3D-06. BusinessClock cố định chỉ cho Demo/Testing, Production dùng ngày thật. Phân biệt audit kỹ thuật với thời gian nghiệp vụ.
- **AUDIT-D01 1B và AUDIT-D02 2B** đã duyệt tại §10 KPI v1.0. Sửa số tiền, hủy ghi nhận sai hoặc chuyển nhầm RM phải liên kết gốc, trước/sau, lý do, người thực hiện và xác nhận, ngày nghiệp vụ, thời điểm thao tác. Tác động ròng một lần. Chuyển RM nguyên tử và bảo toàn tổng, kiểm tra hiệu lực lịch sử, đánh dấu điểm cũ. Không mở kỳ khóa, ghi thẳng kỳ cha hoặc hồi tố Ranking đã công bố. Hồ sơ Work tín dụng cần mã hồ sơ, hạn mức, ngày duyệt, nguồn xác nhận, tình trạng hiệu lực và kết thúc. Không lấy Target, dư nợ hay số đề nghị làm hạn mức.

### Đối soát liên module

Demo ngày 18/01/2027, Asia/Ho_Chi_Minh, RandomSeed 49054. Dữ liệu vận hành đã phát sinh trước 00:00 ngày demo theo D14. Snapshot 31/12/2026 CN-HN tổng 840 tỷ. T03 riêng tại cuối quý I dùng 846, 849 và 858,9 tỷ, revision tháng 3 từ 860 xuống 858,9. T05 CASA −30 + 50 = 20, hủy +50 còn −30. Mốc D04 năm 2026 là 3.820 TK mới và 3.080 KH mới. Đối soát theo raw_value, không dùng giá trị đã nhân điểm. Thiếu CIF không được tự suy diễn. Không sửa lịch sử đã khóa để khớp mốc.

---

## Bản gốc lưu nguyên văn để truy vết


# BPMS — Đặc tả dữ liệu mẫu cho AI Agent

**BPMS-SEED-DATA-MASTER-SPEC.md · v1.3 · 20/12/2026 · Demo 18/01/2027 · Asia/Ho_Chi_Minh**

Tài liệu hợp nhất 8 Spec, quyết định sau review và điều kiện nghiệm thu. Dùng cho chi nhánh bán lẻ giả lập tại Hà Nội. Ưu tiên Target và Work. Bản v1.3 giữ D01–D20 và trọng số B. Mục 0.3 và 14 cập nhật 4 quyết định từ KPI Calculation, thay các yêu cầu cũ về H1/H2. Chưa xác nhận hỗ trợ kỹ thuật. Prompt tiếp tục ở mục 13.

## 0. Hướng dẫn sử dụng và thứ tự ưu tiên

| ID | Quyết định cuối cùng |
|---|---|
| D01 | Nền đối chiếu là [QuanNT tại 7ac0a25](https://github.com/quanngo2005/Fall26_SEP490_G54/tree/7ac0a2520137c2c3feae5a63d37c6be6ee50a6dc). Nếu HEAD đổi, ghi SHA và kiểm tra diff trước khi dùng nhận xét về code. |
| D02 | Giữ tổ chức CN-HL, quản lý, mã và quan hệ hiện có. Phạm vi chính của bộ demo là CN-HN, 28 RM, 4 đơn vị kinh doanh. Không tính lẫn số liệu hai chi nhánh. |
| D03 | Tái sử dụng NV046-SO và NV047-SO. Tách ca kiểm thử cố định của file 13 khỏi dữ liệu vận hành. Không đổi NV036/NV037 của CN-HL. |
| D04 | Lập lại Target lịch sử 2025–2026 trong bộ demo theo quy mô bên dưới. Không ghi đè lịch sử thật hay snapshot đã khóa. |
| D05 | Chuẩn hóa kỳ vọng về 2.240 Work/tháng đủ 28 RM. Tách Lead thu hút mới khỏi bán chéo. |
| D06 | Bảo toàn yêu cầu đích của 8 Spec. Báo riêng khoảng trống ứng dụng, không tự sửa nghiệp vụ hoặc lách validator bằng seed. |
| D07 | Business Service và cấu hình hiệu lực quyết định điểm, penalty và hạng. Không hardcode điểm chuẩn, không ép A1. |
| B | Giải ngân trực tiếp 6%, dư nợ cuối kỳ 6% trong nhóm kinh doanh. Giữ 70/20/10. Bảng mục 1 là nguồn trọng số duy nhất của profile mới. |

**Thứ tự đọc** — D01–D20 và B → Spec 01–08 → tiêu chí nghiệm thu → Cross-Spec Review và nguồn. Bảng cũ trong review mô tả phần mềm ở commit tham chiếu. Không dùng số cũ thay mục tiêu mới. Nếu code chặn yêu cầu, ghi BLOCKED cho phần đó và làm tiếp phần độc lập.

**Phân biệt ba loại số liệu**

- **Bắt buộc** gồm phạm vi, quan hệ, tổng Target đã chốt, trọng số, luồng hợp lệ, tính duy nhất và khả năng đối soát.
- **Mốc mô phỏng** gồm cơ cấu phòng, giá trị gợi ý, xác suất, khoảng thời gian, số lượng và Actual kỳ vọng. Đây là giả định thiết kế, không phải quy định ngành ngân hàng. Dữ liệu gốc phải giải thích được kết quả.
- **Ca kiểm thử** là ví dụ độc lập. Không cộng vào kế hoạch hoặc bộ dữ liệu demo.

### 0.1. Quyết định triển khai v1.1

Ngày 20/12/2026 chốt **1B** ngày mô phỏng cấu hình được, **2B** chỉ thay dữ liệu thuộc Master Spec tại CN-HN, **3B** làm tiếp phần độc lập khi có vướng mắc. Các quy tắc dưới đây áp dụng cho lần triển khai tiếp theo. Mục 10 và 12 lưu bằng chứng tại commit tham chiếu.

| ID | Quy tắc áp dụng |
|---|---|
| D08 | DatabaseSeeder mặc định bỏ qua file 13. Chỉ bật SeedData__AcceptanceFixtures=true trên DB Acceptance cô lập. Giữ nguyên file 02 và 13. Với DB cũ, xác định đúng khóa fixture, nguồn tạo và quan hệ FK trước khi dọn. Không xóa theo tiền tố chung. Giữ NV046/047-SO. |
| D09 | Chỉ tạo DEMO-F1-NO-ACCOUNT trong chế độ Acceptance. Cho phép sửa file 03 trong phạm vi này. Kiểm tra cả danh sách và truy vấn đếm SALES ACTIVE thực tế tại CN-HN. Nếu bản ghi cũ đã có dữ liệu ngoài seed, dừng xử lý bản ghi đó và báo xung đột. |
| D10 | Chỉ với kỳ mới tạo cho lịch sử, khởi tạo OPEN → phân bổ → ghi nghiệp vụ → ledger → đánh giá qua service → đối soát → áp trạng thái cuối theo Spec 08. Giữ luồng tháng 12/2026 còn được phép và kỳ 2027 đang chạy. Không mở lại kỳ đã khóa, không vượt PeriodLockGuard. Chạy lại thì đối chiếu và giữ nguyên kỳ đã khớp. |
| D11 | Dùng RecordImportedAsync và TransactionDate cho nghiệp vụ import hợp lệ. Nếu RecordAsync chỉ ghi ngày chạy, đánh dấu BLOCKED cho xác minh lịch sử tương ứng. Không đổi nguồn xác minh, chèn thẳng ledger hoặc điểm. Phân biệt ngày phát sinh với calculated_at. |
| D12 | Kiểm tra HireDate và thời gian phân công với Target cá nhân, Work, Activity, giao dịch, ledger, rating, đánh giá, xếp hạng và bàn giao. NV046-SO từ 01/09/2026, NV047-SO từ 01/11/2026. Kiểm tra thời gian hiệu lực thực tế trong kỳ tổng hợp. |
| D13 | Thử seed mới, chạy lại cùng kỳ và chuyển 12/2026 → 01/2027 cho cả hai chế độ trên DB riêng. Giữ DB qua lần chuyển tháng để phát hiện bản ghi bị đổi kỳ. Lỗi phải rollback và có bằng chứng. |
| D14 | Ngày mô phỏng mặc định 18/01/2027 tại Asia/Ho_Chi_Minh, cho phép đổi bằng cấu hình. Chỉ ghi Actual trước 00:00 ngày mô phỏng theo giờ địa phương. Không dịch toàn bộ kế hoạch khi đổi ngày chạy. |
| D15 | Chỉ thay dữ liệu seed CN-HN có khóa và nguồn đã xác minh thuộc Master Spec. Kiểm kê trước khi ghi, bảo toàn CN-HL, cấu hình dùng chung, dữ liệu người dùng và mọi dòng ngoài phạm vi. Không reset DB. |
| D16 | Cố định RandomSeed, phiên bản bộ sinh, thứ tự duyệt và khóa nghiệp vụ. Cùng đầu vào cho cùng dữ liệu nghiệp vụ. Loại riêng timestamp kỹ thuật khi so sánh, giữ nguyên ngày nghiệp vụ. |
| D17 | Báo cáo tách ba phần gồm dữ liệu nguồn, kết quả service và đối chiếu màn hình. Không loại dòng sai khỏi validation để đạt PASS. |
| D18 | Khi thiếu mapping hoặc service, ghi BLOCKED đúng phần phụ thuộc, tiếp tục phần độc lập. Không phát hành profile thiếu trọng số, tạo mã thay thế hay công nhận nghiệm thu toàn bộ. |
| D19 | Ghi SHA, diff, DB đích, migration, múi giờ, quyền, cấu hình và khả năng rollback trước khi ghi. Nếu DB dev lệch schema, dùng DB thử nghiệm cô lập đồng bộ source. Không tự nâng cấp DB dev cũ. |

### 0.2. Cấu hình và mốc đối soát

Tên khóa dưới đây là giao diện cấu hình đề xuất. Giá trị 49054 là mặc định kỹ thuật đề xuất cho bộ sinh dữ liệu.

```json
{
  "SeedData": {
    "AcceptanceFixtures": false,
    "BusinessDate": "2027-01-18",
    "RandomSeed": 49054
  }
}
```

- Với cấu hình mặc định, ghi nhận đến hết 17/01/2027. Mốc loại trừ tương ứng là 17/01/2027 17:00 UTC. Giữ kế hoạch cả năm và Work tương lai hợp lệ, không tạo kết quả thực hiện tương lai.
- Tách ngày mô phỏng, ngày máy chủ và thời điểm tính điểm. Khi thử chuyển năm, giữ BusinessDate cố định và mô phỏng ngày hệ thống ở cả hai phía giao năm. Thử riêng việc đổi BusinessDate để xác nhận giới hạn Actual.
- Kiểm tra Dashboard đang đọc kỳ nào. Nếu ứng dụng dùng ngày máy chủ, ghi rõ ảnh hưởng và chuyển sang luồng Dashboard. Không sửa ngày giao dịch để bù.
- Với Acceptance, xác minh file 13 thực sự tạo fixture mong đợi trên DB mới khi kỳ 2027 đã tồn tại. Kiểm tra thứ tự tạo kỳ và chạy fixture. Không coi trường hợp chạy xong nhưng thiếu fixture là PASS.

### 0.3. Bàn giao KPI Calculation và định danh đã duyệt

**D20 · 20/12/2026 · Đã duyệt mã chính thức.** Cho phép seed `KPI_DIRECT_LOAN_DISB` và `KPI_LOAN_OUTSTANDING` trong File 15 và tạo phiên bản Profile B theo mục 14.B. Không cần xin duyệt lại hai mã.

Chốt 1B 2B 3C 4B 5B. Đọc mục 14 trước khi triển khai. Phân biệt quyết định nghiệp vụ với kết quả kiểm thử. Báo cáo kỹ thuật tại mục 10 mô tả commit tham chiếu.

| ID | Đã chốt | Hành động và giới hạn |
|---|---|---|
| BLOCK-01 | Snapshot Core Banking hợp lệ theo RM và ngày là nguồn BALANCE. Biến động chỉ để đối soát. | Chuẩn bị nguồn và kiểm tra bàn giao 20 + 22 tỷ. Thiếu nơi lưu thì tách dữ liệu đầu vào, chưa ghi chính thức. Chạy T03, T14, B01-01 đến B01-04. |
| BLOCK-02 | Giải ngân trực tiếp SUM và dư nợ BALANCE độc lập, mỗi KPI 6% nhóm kinh doanh. | Triển khai Profile B và Target theo D20. Kiểm tra ràng buộc DB và mapping nguồn. Không dùng mã giới thiệu, không kích hoạt profile thiếu trọng số. |
| BLOCK-03 | H1/H2 chỉ là phạm vi báo cáo. | Giữ 382 kỳ năm 2027. Không tạo kỳ bán niên. Đối soát mốc ở mục 14.E. Kiểm tra báo cáo riêng, không chặn seed. |
| BLOCK-04 | Một hồ sơ, một Work, nhiều đợt hợp lệ kể cả sau DONE. | Chạy T04 qua service trên DB cô lập. Nếu bị chặn, giữ bằng chứng và làm tiếp phần độc lập. |

## Spec 01 — Danh mục, Target và tín dụng

### 1.1. Kế hoạch và hồ sơ đánh giá

Tiền ghi bằng tỷ đồng, dấu phẩy là phần thập phân, dấu chấm phân tách hàng nghìn. Khi lưu dùng VND, decimal đúng scale. Dấu — ở cột điểm nghĩa là ngoài profile này. Mã viết tắt bỏ tiền tố KPI_. Mã đầy đủ của hai KPI tín dụng theo D20. Không dùng LOAN_REFERRAL cho giải ngân trực tiếp.

Nhóm kinh doanh có 21 KPI trong danh mục đích, 17 KPI có trọng số. Target chính thức của Spec 01 là huy động, KH mới, giải ngân và dư nợ. Các giá trị sản phẩm còn lại là mốc mặc định mô phỏng từ các bảng đã thảo luận. Đặc biệt, 18.000 KH hoạt động chưa được xác nhận lại sau khi phát hiện hệ số 1,6.

| Mã | Nghiệp vụ | Mốc năm 2027 | Kiểu | % trong nhóm |
| --- | --- | --- | --- | --- |
| CASA | CASA tăng ròng | 100 tỷ | SUM biến động | 7 |
| TERM_DEP | Tiền gửi mở mới | 336 tỷ | SUM | 7 |
| AUTO_SAVING | Sinh lời tự động | 1.344 | SUM | 6 |
| ACC_OPEN | Tài khoản mới | 4.200 | SUM | 6 |
| CARD_CREDIT | Thẻ tín dụng | 672 | SUM | 6 |
| CARD_DEBIT | Thẻ ghi nợ | 2.352 | SUM | 5 |
| CARD_ACTIVE | Tỷ lệ kích hoạt thẻ | 85% | RATIO | 6 |
| EBANK_ACTIVE | Kích hoạt eBanking | 3.024 | SUM | 5 |
| QR | Mở QR | 504 | SUM | 5 |
| INSURANCE | Phí bảo hiểm | 1,344 tỷ | SUM | 6 |
| INSURANCE_CNT | HĐ bảo hiểm mới | 168 | SUM | 6 |
| FX_FEE | Phí ngoại hối | 0,504 tỷ | SUM | 5 |
| NEW_CUST | Khách hàng mới | 3.360 | SUM | 6 |
| CROSS_SELL | Sản phẩm/KH | 2,8 | AVG | 6 |
| LEAD_CONV | Lead chuyển đổi | 25% | RATIO | 6 |
| DIRECT_LOAN_DISB | Giải ngân trực tiếp | 504 tỷ | SUM | 6 |
| LOAN_OUTSTANDING | Dư nợ cuối kỳ | 966 tỷ | BALANCE | 6 |
| NFI | Thu nhập thuần dịch vụ | 5,04 tỷ | SUM | — |
| FEE_CARD | Thu phí thẻ | 1,008 tỷ | SUM | — |
| ACTIVE_CUST | KH hoạt động | 18.000 (tham khảo) | NO_AGGREGATION | — |
| CHURN | Tỷ lệ rời bỏ ↓ | 3,5% | AVG | — |

Ưu tiên nguồn danh mục được duyệt cho ACTIVE_CUST. Không tự nhân thêm 1,6 hoặc tạo đủ số Work để khớp danh mục. Các KPI mặc định chiều thuận, ↓ là chiều nghịch.

| Nhóm | Mã | Ngưỡng | Kiểu | % trong nhóm |
|---|---|---:|---|---:|
| Chất lượng 20% | KPI_CSAT | 4,6/5 | AVG | 34 |
| Chất lượng 20% | KPI_1STAR_RATE ↓ | 2% | AVG theo cấu hình | 33 |
| Chất lượng 20% | KPI_COMPLAINT ↓ | 0 vụ | SUM | 33 |
| Tuân thủ 10% | KPI_RISK_SEVERE ↓ | 0 vụ | SUM | 34 |
| Tuân thủ 10% | KPI_TRAINING | 100% | AVG | 33 |
| Tuân thủ 10% | KPI_DOC_COMPLIANCE | 98% | RATIO | 33 |

**Đối soát B** — Kinh doanh 2×7 + 11×6 + 4×5 = 100%. Toàn danh mục đích 27, profile dự kiến 23 KPI chấm. Tín dụng chiếm 12% trong nhóm và 8,4% toàn profile. Áp dụng profile mới theo hiệu lực, không sửa phiên bản cũ. Mốc triển khai đề xuất 01/01/2027 cho profile B. Dựng lịch sử kinh doanh trực tiếp cùng định nghĩa trong dataset riêng theo D04. Không đổi nhãn giao dịch giới thiệu cũ. Khi profile khác nhau, ghi phiên bản khi so điểm.

### 1.2. Target và mốc hiệu chỉnh Actual lịch sử

| Chỉ tiêu | T 2025 | A 2025 | T 2026 | A 2026 | T 2027 |
|---|---:|---:|---:|---:|---:|
| Huy động | 280 | 265 | 300 | 308 | 336 |
| CASA | 80 | 76 | 90 | 91 | 100 |
| Giải ngân trực tiếp | 420 | 392 | 440 | 448 | 504 |
| Dư nợ cuối năm | 735 | 720 | 825 | 840 | 966 |
| KH mới | 2.800 | 2.650 | 3.000 | 3.080 | 3.360 |
| NFI | 4 | 3,86 | 4,5 | 4,62 | 5,04 |

Mốc Actual bổ sung 2025/2026 lần lượt là TK mới 3.250/3.820, thẻ ghi nợ 1.810/2.175, tín dụng 490/598, eBanking 2.320/2.760, sinh lời 940/1.185, bảo hiểm 125/151, QR 365/450. Với Target lịch sử còn thiếu, dùng cấu hình phù hợp hoặc báo giả định, không dùng Actual của chính kỳ để suy ngược kế hoạch đã ban hành.

### 1.3. Danh mục tín dụng PA3

| Kỳ | Mở đầu | Giải ngân | Thu gốc | Tăng ròng | Kết thúc |
|---|---:|---:|---:|---:|---:|
| 2025 mô phỏng | 630 | 392 | 302 | 90 | 720 |
| 2026 mô phỏng | 720 | 448 | 328 | 120 | 840 |
| 2027 kế hoạch | 840 | 504 | 378 | 126 | 966 |

Đầu 2027 bình quân 30 tỷ/RM, giải ngân 1,5 tỷ/tháng, đích cuối năm 34,5 tỷ/RM, tăng 15%. Tăng ròng và tỷ lệ nợ xấu phục vụ quản trị. Thu gốc là biến đối soát. Dư nợ bình quân ngoài phạm vi. Dữ liệu vận hành chỉ có tới ngày cắt, tuyệt đối không ghi 966 tỷ thành Actual cuối năm 2027.

## Spec 02 — Phân bổ tổ chức

BM NV001 lập kế hoạch CN-HN. TS do NV011 quản lý, CB do NV018, CL do NV015, HD do NV031. Giữ nguyên tên và quan hệ trong source. TS mạnh tổng hợp và huy động, CB bán lẻ và QR, CL tài sản tích lũy, HD tín dụng. Team dùng để drill-down, không cộng thêm một lần vào tổng phòng.

| KPI | TS | CB | CL | HD | CN |
|---|---:|---:|---:|---:|---:|
| RM | 12 | 8 | 4 | 4 | 28 |
| Dư nợ đầu | 390 | 222 | 132 | 96 | 840 |
| Giải ngân | 210 | 144 | 72 | 78 | 504 |
| Thu gốc | 159 | 108 | 54 | 57 | 378 |
| Dư nợ cuối | 441 | 258 | 150 | 117 | 966 |
| Huy động | 156 | 80 | 62 | 38 | 336 |
| CASA tăng ròng | 42 | 34 | 13 | 11 | 100 |
| KH mới | 1.380 | 1.080 | 432 | 468 | 3.360 |
| TK mới | 1.720 | 1.380 | 520 | 580 | 4.200 |
| Thẻ ghi nợ | 960 | 768 | 288 | 336 | 2.352 |
| Thẻ tín dụng | 300 | 180 | 96 | 96 | 672 |
| eBanking | 1.224 | 1.008 | 360 | 432 | 3.024 |
| Sinh lời | 600 | 360 | 240 | 144 | 1.344 |
| HĐ bảo hiểm | 78 | 42 | 30 | 18 | 168 |
| QR | 168 | 204 | 48 | 84 | 504 |
| NFI, triệu | 2.400 | 1.260 | 840 | 540 | 5.040 |
| Phí thẻ, triệu | 468 | 276 | 144 | 120 | 1.008 |
| Phí bảo hiểm, triệu | 624 | 336 | 240 | 144 | 1.344 |
| Phí ngoại hối, triệu | 288 | 96 | 84 | 36 | 504 |

**Quy tắc giao** — Dùng tổng đã có trong bảng làm biên kế hoạch mẫu. Với phần cần tính gợi ý, chuẩn hóa từng yếu tố theo tập đủ điều kiện, rồi lấy tổng có trọng số. Không nhân thêm các hệ số vào bảng đã cân. BM điều chỉnh trước khi duyệt, DM giao từng RM và nhận xác nhận hoặc phản hồi.

| Nhóm | Nhân sự | Lịch sử | Danh mục | Tiềm năng | Chiến lược |
|---|---:|---:|---:|---:|---:|
| Huy động | 20 | 35 | 25 | 15 | 5 |
| Giải ngân | 20 | 35 | 15 | 20 | 10 |
| CASA | 20 | 30 | 25 | 20 | 5 |
| KH mới | 35 | 25 | 5 | 25 | 10 |
| Thẻ, số | 30 | 30 | 15 | 20 | 5 |
| Bảo hiểm | 20 | 40 | 20 | 15 | 5 |
| QR | 25 | 25 | 10 | 30 | 10 |
| NFI, phí | 15 | 40 | 25 | 15 | 5 |

Gợi ý RM dùng kết quả năm trước 40%, danh mục 25%, sở trường 20%, thời gian hiệu lực 10%, điều chỉnh quản lý 5%. Không dùng quyết định quản lý hai lần. Người mới dùng đối tượng tương đương và kỳ hoạt động thực. Dải 65–160% bình quân CN theo sản phẩm cho RM đủ năm, ngoại lệ sản lượng thấp. NV004/NV007 giảm 15–25% KH mới, vẫn có danh mục riêng. Đây là trọng số gợi ý dữ liệu độc lập với điểm profile.

## Spec 03 — Mùa vụ, lũy kế và khóa kỳ

Tỷ trọng theo % của năm. Cho phép khác biệt giữa phòng, giữ biên kế hoạch CN theo tháng và từng phòng theo năm. Tách kế hoạch đã duyệt khỏi bảng gợi ý. Lịch sử 2025–2026 điều chỉnh theo lịch công tác từng năm, không tự lặp tháng Tết.

| Nhóm | T1 | T2 | T3 | T4 | T5 | T6 | T7 | T8 | T9 | T10 | T11 | T12 |
|---|---:|---:|---:|---:|---:|---:|---:|---:|---:|---:|---:|---:|
| Giải ngân | 7 | 5 | 8 | 8 | 8 | 9 | 8 | 8 | 9 | 9 | 10 | 11 |
| Huy động | 9 | 6 | 9 | 8 | 8 | 9 | 7 | 8 | 9 | 8 | 9 | 10 |
| CASA | 7 | 5 | 9 | 8 | 8 | 10 | 7 | 8 | 9 | 8 | 10 | 11 |
| KH mới | 7 | 5 | 9 | 8 | 8 | 10 | 8 | 9 | 9 | 8 | 9 | 10 |
| Thẻ, số | 8 | 5 | 9 | 8 | 8 | 9 | 8 | 9 | 9 | 8 | 9 | 10 |
| NFI, phí | 7 | 5 | 8 | 8 | 8 | 10 | 7 | 8 | 9 | 9 | 10 | 11 |

### Lộ trình Target 2027

| Tháng | Giải ngân | Thu gốc | Dư nợ cuối | Huy động | CASA | KH mới |
| --- | --- | --- | --- | --- | --- | --- |
| 1 | 35,28 | 29,28 | 846,00 | 30,24 | 7 | 235 |
| 2 | 25,20 | 22,20 | 849,00 | 20,16 | 5 | 168 |
| 3 | 40,32 | 30,42 | 858,90 | 30,24 | 9 | 303 |
| 4 | 40,32 | 31,32 | 867,90 | 26,88 | 8 | 269 |
| 5 | 40,32 | 30,32 | 877,90 | 26,88 | 8 | 269 |
| 6 | 45,36 | 32,86 | 890,40 | 30,24 | 10 | 336 |
| 7 | 40,32 | 31,32 | 899,40 | 23,52 | 7 | 269 |
| 8 | 40,32 | 30,32 | 909,40 | 26,88 | 8 | 302 |
| 9 | 45,36 | 32,86 | 921,90 | 30,24 | 9 | 302 |
| 10 | 45,36 | 33,36 | 933,90 | 26,88 | 8 | 269 |
| 11 | 50,40 | 36,40 | 947,90 | 30,24 | 10 | 302 |
| 12 | 55,44 | 37,34 | 966,00 | 33,60 | 11 | 336 |

- SUM cộng giao dịch hợp lệ đúng một lần. Cân phòng × tháng rồi RM × tháng. Làm tròn theo đơn vị và phân phần dư lớn nhất trên các ô hợp lệ, kiểm tra cả hai biên. Không tạo phần lẻ của người, thẻ hoặc hợp đồng. Nếu vô nghiệm, báo phần xung đột.
- BALANCE lấy cùng mốc cuối kỳ, cộng các danh mục không trùng giữa RM. Quý 1–4 là 858,9 / 890,4 / 921,9 / 966. H1 và H2 bằng tháng 6 và 12. Không chia số dư theo số ngày.
- RATIO phát sinh cộng riêng tử và mẫu rồi chia. Tỷ lệ nợ xấu dùng tử và mẫu cùng ngày. AVG tuân theo đơn vị quan sát thực. NO_AGGREGATION dùng nguồn đúng phạm vi. Ngưỡng chất lượng kế thừa, không chia cho số RM.
- Sản lượng thấp phân nguyên và theo dõi lũy kế. VD bảo hiểm 6 HĐ có lịch 0/0/1/0/1/1/0/1/0/0/1/1. Ghi sớm một HĐ T1, Q1 đạt 1/1. T1 không chia cho 0, không chép lại sang T3. Phân biệt ngưỡng 0 chiều nghịch, target 0 chiều thuận, chưa giao và thiếu dữ liệu.
- Giữ tổng năm sau ban hành, chỉ đổi phần chưa khóa qua phê duyệt. DRAFT → ACTIVE → SUPERSEDED theo version và hiệu lực. Không chấm hai phiên bản cùng ngày. Kiểm tra HardLockedThrough, xác nhận lại, nhật ký, và ảnh hưởng của bàn giao.
- Đánh giá chính thức theo tháng, quý, năm. Kiểm tra chọn kỳ, Target, tổng hợp, điểm, duyệt và khóa cho các kỳ này. H1/H2 chỉ tổng hợp báo cáo theo mục 14.E.

## Spec 04 — Ma trận 28 RM và kế hoạch năm

Mã số rút gọn mang tiền tố NV. Số 1/2 sau TS hoặc CB là team. Các cột tiền là tỷ đồng. Mức Top/High/Stable/Average/Risk/Low mô tả hành vi giả lập, không ghi thành xếp hạng. Kinh nghiệm S trên 5 năm, E 3–5, M 1–3, D 6–12 tháng, N dưới 6 tháng tại mốc demo.

| ĐV | RM | KN | Thế mạnh | Mức | Xu hướng | Đầu | Giải ngân | Thu gốc | Cuối | Huy động | KH mới |
| --- | --- | --- | --- | --- | --- | --- | --- | --- | --- | --- | --- |
| TS1 | NV004 | S | Huy động | High | ổn định | 42 | 18 | 14 | 46 | 16 | 92 |
| TS1 | NV002 | S | Tín dụng | Top | tăng nhẹ | 37 | 23 | 17 | 43 | 12 | 108 |
| TS1 | NV005 | E | Huy động | Stable | ổn định | 31 | 16 | 12 | 35 | 15 | 124 |
| TS1 | NV006 | M | KH mới | Average | tăng | 28 | 15 | 11 | 32 | 11 | 132 |
| TS1 | NV012 | E | Tín dụng | High | ổn định | 34 | 20 | 15 | 39 | 13 | 110 |
| TS1 | NV046-SO | N | KH mới | Risk | tăng nhanh | 20 | 13 | 9 | 24 | 9 | 130 |
| TS1 | NV047-SO | N | KH mới | Average | tăng | 22 | 14 | 10 | 26 | 10 | 128 |
| TS2 | NV007 | S | Huy động | Top | ổn định | 41 | 17 | 13 | 45 | 17 | 90 |
| TS2 | NV008 | E | Tín dụng | High | giảm nhẹ | 39 | 22 | 17 | 44 | 14 | 100 |
| TS2 | NV009 | E | Đa năng | Stable | ổn định | 36 | 19 | 15 | 40 | 15 | 114 |
| TS2 | NV010 | M | Đa năng | Stable | biến động | 32 | 18 | 14 | 36 | 13 | 122 |
| TS2 | NV016 | M | KH mới | Low | giảm | 28 | 15 | 12 | 31 | 11 | 130 |
| CB1 | NV019 | S | Tín dụng | High | tăng nhẹ | 34 | 21 | 16 | 39 | 11 | 120 |
| CB1 | NV017 | E | Đa năng | Stable | ổn định | 30 | 18 | 14 | 34 | 10 | 135 |
| CB1 | NV024 | M | KH mới | Average | tăng | 23 | 15 | 11 | 27 | 9 | 150 |
| CB1 | NV025 | M | Bán chéo | Stable | biến động | 25 | 17 | 12 | 30 | 10 | 145 |
| CB2 | NV026 | E | Tín dụng | Top | tăng nhanh | 33 | 22 | 16 | 39 | 12 | 115 |
| CB2 | NV027 | M | Đa năng | Average | giảm nhẹ | 28 | 19 | 15 | 32 | 11 | 130 |
| CB2 | NV028 | M | Bán chéo | Risk | giảm | 27 | 18 | 14 | 31 | 9 | 135 |
| CB2 | NV029 | D | KH mới | Risk | tăng nhanh | 22 | 14 | 10 | 26 | 8 | 150 |
| CL | NV003 | S | Huy động | High | ổn định | 40 | 21 | 16 | 45 | 19 | 90 |
| CL | NV020 | E | Huy động | Stable | ổn định | 36 | 20 | 15 | 41 | 16 | 105 |
| CL | NV021 | M | Đa năng | Average | tăng nhẹ | 31 | 17 | 13 | 35 | 15 | 115 |
| CL | NV030 | M | KH mới | Low | giảm | 25 | 14 | 10 | 29 | 12 | 122 |
| HD | NV032 | S | Tín dụng | Stable | tăng | 31 | 24 | 18 | 37 | 11 | 102 |
| HD | NV033 | E | Tín dụng | Stable | biến động | 26 | 21 | 15 | 32 | 10 | 112 |
| HD | NV034 | M | Đa năng | Average | tăng nhẹ | 21 | 18 | 13 | 26 | 9 | 122 |
| HD | NV035 | D | KH mới | Risk | tăng nhanh | 18 | 15 | 11 | 22 | 8 | 132 |

NV046-SO vào 01/09/2026, NV047-SO vào 01/11/2026. Chuyển danh mục có ngày, bên giao và bên nhận. Mốc 20 và 22 tỷ là số dư đầu 2027 sau biến động. Không cộng bàn giao vào giải ngân. Không tạo Work, Target cá nhân hay điểm trước ngày gia nhập. D/E/S/M là mức kinh nghiệm nghề nghiệp hoặc năng lực mô phỏng, không tự suy ngày tuyển dụng từ nhóm. Để 26 RM còn lại có đủ lịch sử, coi D là đang phát triển năng lực ở vị trí hiện tại, không rút ngắn lịch sử khi chưa có bằng chứng.

## Spec 05 — Khối lượng Work và khách hàng

**Đơn vị đếm** — Một Work có mục tiêu, người phụ trách và vòng đời độc lập. Một lần tư vấn được tách khi khác hạn, quy trình duyệt, trách nhiệm hoặc chứng từ. Mở tài khoản và tạo CIF có thể cùng Work nếu mapping và bằng chứng cho phép. Thẻ tín dụng, vay và gửi tiền có luồng độc lập. Cuộc gọi bổ sung là Activity, bước xử lý là Checklist. Mỗi mã giao dịch là một sự kiện, không phải một Work mới. Một CIF giữ nguyên tên giả, bảo toàn số 0 đầu. Không lưu điện thoại, địa chỉ hoặc PII khác. Chống trùng theo chiến dịch và CIF.

| Nhóm việc chính | Cơ sở/RM/tháng | TS | CB | CL | HD |
|---|---:|---:|---:|---:|---:|
| Lead Campaign | 22 | 20 | 28 | 16 | 22 |
| KH ngoài Campaign | 10 | 10 | 14 | 7 | 10 |
| Tiền gửi | 10 | 12 | 8 | 16 | 7 |
| Tín dụng | 9 | 9 | 8 | 8 | 13 |
| Thẻ tín dụng | 5 | 6 | 5 | 4 | 5 |
| Bảo hiểm | 4 | 5 | 3 | 6 | 3 |
| Số, QR và bán chéo độc lập | 6 | 5 | 10 | 4 | 6 |
| Chăm sóc | 8 | 9 | 7 | 12 | 7 |
| Sau giải ngân | 4 | 4 | 3 | 4 | 6 |
| Nội bộ | 2 | 2 | 2 | 2 | 2 |
| Tổng trước chuẩn hóa | 80 | 82 | 88 | 79 | 81 |

- D05 ưu tiên 80/RM/tháng đủ ngày, 25–35% Campaign toàn danh mục. Bảng phòng và Persona là trọng số tương đối. Cân tổng theo nhóm và phòng, sau đó chia cho người hợp lệ, điều chỉnh khối lượng theo ngày hiệu lực. Không cộng trùng Lead đã chuyển thành hồ sơ hay ép mọi RM có 80 Work.
- 2025 dự kiến 24.960, 2026 dự kiến 25.440 và tháng demo khoảng 1.100 việc mới. Tổng khoảng 51.500. Báo riêng việc chuyển tiếp. Các nhóm thiếu WorkType được báo thiếu, không tạo loại nghiệp vụ giả.
- Trong 22 Lead, mốc 18 thu hút mới × 25% = 4,5 KH, 4 bán chéo × 40% = 1,6 chuyển đổi nhưng 0 KH mới. Thêm 10 cơ hội ngoài Campaign × 55% = 5,5 KH. Kỳ vọng 10 KH mới duy nhất. Tỷ lệ chuyển đổi gộp Campaign ở ví dụ này khoảng 27,73%. 25% là ngưỡng đánh giá. Loại trùng khách theo CIF và kiểm tra định nghĩa khách mới tại nguồn.
- Khi tạo Lead, kiểm tra participant, hạn và trạng thái chiến dịch. Một lead Work cho mỗi CampaignCustomer theo quan hệ hỗ trợ. Dùng luồng Campaign riêng, không cưỡng ép Submit/Handover trực tiếp.

## Spec 06 — Giá trị giao dịch và snapshot

Tách giá trị cơ hội, số tiền giao dịch và giá trị được công nhận. Chỉ nghiệp vụ đủ điều kiện mới tăng ledger. Cho phép Actual vượt Target, áp cap lúc chấm. Ví dụ nhận 2,5 tỷ tiền gửi khi Target 1 tỷ thì Actual vẫn là 2,5 tỷ.

### 6.1. Tiền gửi, triệu đồng

| Khoảng | Tỷ lệ số khoản | Kỳ vọng có điều kiện |
|---|---:|---:|
| 10–50 | 20% | 30 |
| >50–150 | 35% | 100 |
| >150–300 | 25% | 220 |
| >300–700 | 12% | 450 |
| >700–1.500 | 6% | 1.000 |
| >1.500–3.000 | 2% | 2.000 |

Kỳ vọng 250 triệu. Lấy mẫu trong mỗi khoảng để đạt trung bình quy định, không mặc định phân phối đều. Mốc phòng TS/CB/CL/HD lần lượt 270/200/325/220 triệu. Kỳ hạn 1/3/6/9/12/>12 tháng có tỷ lệ 10/20/30/10/25/5%. Không tính tái tục tự động vào mở mới khi chưa có quy tắc.

### 6.2. Tín dụng

| Sản phẩm | Đầu năm, tỷ | Giải ngân | Thu gốc | Cuối năm | Lần giải ngân | Min/TB/Max triệu | % hồ sơ 1/2/3+ đợt |
|---|---:|---:|---:|---:|---:|---|---|
| Nhà ở | 378 | 126 | 63 | 441 | 84 | 300/1.500/5.000 | 65/25/10 |
| Kinh doanh | 252 | 252 | 210 | 294 | 504 | 50/500/3.000 | 60/25/15 |
| Ô tô | 84 | 42 | 35 | 91 | 84 | 100/500/1.500 | 100/0/0 |
| Tiêu dùng có bảo đảm | 84 | 50,4 | 42 | 92,4 | 168 | 50/300/1.000 | 90/10/0 |
| Tín chấp | 42 | 33,6 | 28 | 47,6 | 336 | 10/100/500 | 100/0/0 |

Khoảng 60 khoản đang quản lý/RM là giả định danh mục, không cần dựng hợp đồng và lịch trả nợ trong BPMS. Một Work có nhiều đợt, tổng thực chi không vượt số tiền phê duyệt hợp lệ. Mỗi đợt một mã riêng và ngày riêng. Kiểm tra đợt đầu đã MATCHED trước khi đợt 2 phát sinh. Không tạo trước mã tương lai để giữ Work mở.

### 6.3. Snapshot RM

- Nguồn nghiệp vụ dự kiến gồm ngày chốt, đơn vị, RM, số dư CASA, dư nợ gốc, dư nợ xấu. Không tự tạo bảng hoặc API. Cần ít nhất các mốc biên kỳ và mốc dữ liệu gần demo, ghi thời điểm cập nhật, phạm vi và điều chỉnh.
- CASA = cuối − đầu cho cùng danh mục. Nếu dùng SUM chỉ cộng biến động không chồng lấn. Giữ số âm. Dư nợ cuối = đầu + thực giải ngân − thu gốc ± điều chỉnh. Nội bộ chuyển đi và nhận về phải triệt tiêu tại CN.
- NPL = tổng dư nợ xấu / tổng dư nợ cùng ngày × 100. Mẫu 0 thì không xác định. Không lấy trung bình tỷ lệ RM hoặc cộng nhiều snapshot. Thiếu mốc thì báo thiếu hoặc dữ liệu cũ, không tự gán 0.
- Quy đổi điểm theo mapping WorkTypeKpi, đơn vị, multiplier và hiệu lực. Chống đếm trùng giữa import và verification. Không gán đồng loạt phí bảo hiểm theo số hợp đồng, không cộng NFI với phí thành phần khi trùng phạm vi.

### 6.4. Bán chéo và làm tròn

Với khách mở tài khoản mới, tham khảo eBanking 70–85%, thẻ ghi nợ 50–65%, sinh lời 25–40%, thẻ tín dụng 10–20%, QR 8–15%, tiền gửi 5–12%, nhu cầu vay 5–10%, hợp đồng bảo hiểm 1–3%. Các xác suất có thể đồng thời xảy ra. Mỗi sản phẩm cần bằng chứng riêng. Điều chỉnh nếu vượt quy mô từ tập khách cũ. Khách mới chỉ ghi nhận lần đầu hợp lệ.

Bước giá trị tham khảo theo triệu đồng cho tiết kiệm nhỏ 1–5, khoản lớn 10–50, nhà ở 10–50, ô tô 1–10 và tín chấp 1. Thu gốc, số dư và phí giữ chi tiết đến đồng theo nguồn. Không cắt số gốc theo định dạng rút gọn tỷ/triệu trên FE.

## Spec 07 — Vòng đời, chuyển đổi, đối soát

### 7.1. Trạng thái và thời gian

Tách bốn câu hỏi độc lập. Việc đang ở bước nào? Khách có chuyển đổi không? Kết quả đã được xác minh chưa? KPI ghi nhận bao nhiêu? Work hoàn thành tư vấn và khách từ chối có thể có doanh số 0. Chỉ dùng đường kết thúc được hỗ trợ. Không dùng REJECTED thay khách từ chối.

- Work thường đi NEW → IN_PROGRESS → SUBMITTED → VERIFIED → DONE. Theo WorkStateMachine có thể Submit từ NEW, IN_PROGRESS, REJECTED, OVERDUE. Start từ NEW, REJECTED, HANDED_OVER. Không Start lại từ OVERDUE.
- Hồ sơ chưa đủ ở IN_PROGRESS. Từ chối có lý do, lưu các lần nộp lại. Quản lý hoàn tất khi hợp lệ. Hủy có lý do. Đánh dấu quá hạn theo hạn thực tế. Tách đã hoàn thành trễ khỏi còn mở quá hạn.
- Bàn giao việc thường giữa nhân viên đủ điều kiện và hai người mới. Kiểm tra ngưỡng, yêu cầu pending, phạm vi và tác động EmployeePeriodService.MoveWithWorkAsync. Không tự chuyển Target thêm lần nữa, không chuyển toàn bộ lịch sử.
- Tạo → giao → bắt đầu → gửi → xác nhận → hoàn tất đúng thứ tự đường đi. Mốc chưa diễn ra để trống. Thời gian nhanh/phổ biến/dài khoảng 20/65/15%. Hạn tham khảo bên dưới tính theo ngày làm việc, ưu tiên cấu hình thật.

| Loại | Nhanh / thường / dài | Hạn | Chuyển đổi cơ sở |
|---|---|---:|---|
| Lead | 0 / 1–3 / 5–7 | 5 | Thu hút mới 25%, bán chéo 40% |
| KH ngoài chiến dịch | 0 / 1–3 / 5–10 | 7 | 55% theo D05 |
| Tài khoản, eBanking, sinh lời | 0 / 0–1 / 2–3 | 2 | Kích hoạt số 80%, sinh lời 40% trên cơ hội tương ứng |
| Thẻ ghi nợ | 0 / 1–3 / 5–7 | 5 | 65% |
| Thẻ tín dụng | 2 / 3–7 / 10–15 | 10 | 40% |
| QR | 0 / 1–3 / 5–7 | 5 | 60% |
| Huy động | 0 / 1–5 / 7–15 | 7 | 40% |
| Bảo hiểm | 1 / 3–10 / 15–30 | 14 | 12,5% |
| Tín chấp | 1 / 2–5 / 7–10 | 7 | Tín dụng chung 32% |
| Ô tô | 2 / 5–10 / 15–20 | 12 | Theo nhóm tín dụng |
| Vay kinh doanh | 3 / 5–15 / 20–30 | 15 | Theo nhóm tín dụng |
| Vay nhà | 5 / 10–25 / 30–60 | 25 | Theo nhóm tín dụng |
| Chăm sóc | 0 / 1–2 / 3–5 | 3 | Đo theo mục tiêu phục vụ |
| Sau giải ngân | 1 / 2–5 / 7–10 | 7 | Đo theo hồ sơ kiểm tra |

Dùng mẫu số đúng bước phễu. Phân biệt tỷ lệ chốt trên Lead với xác suất bán kèm trên khách đã mở tài khoản. Không nhân hai lần. Có thể dùng funnel tham khảo 1.000 lead → 850 liên hệ → 500 quan tâm → 320 đồng ý → 250 thành công. Chỉ cập nhật liên hệ khi campaign đang chạy. CLOSED cần mã hợp lệ.

### 7.2. Phân phối tham khảo và QA

- Kỳ lịch sử đã đủ thời gian xử lý, Work thông thường có DONE/VERIFIED/CANCELLED/REJECTED/OVERDUE khoảng 80/2/15/2/1%. Ưu tiên guard khóa kỳ và kết quả thật của đường đi.
- 1.100 Work mới trong tháng demo tham khảo NEW 110, IN_PROGRESS 264, SUBMITTED 110, VERIFIED 88, DONE 352, REJECTED 44, OVERDUE 55, CANCELLED 55, HANDED_OVER 22. Không ép trạng thái nếu thời gian không phù hợp.
- Lần gửi thủ công đầu tiên đã kiểm tra có 88% đạt, 8% cần bổ sung, 4% không hợp lệ. Khoảng 85–95% nhóm bổ sung hoàn thiện sau. Người xác nhận khác người nộp. Không gửi lại kết quả đã duyệt ngoài luồng rework.
- Đối soát lần đầu MATCHED/NOT_MATCHED/IN_REVIEW khoảng 92/5/3%. Phân biệt sai mã, sai RM, sai sản phẩm, thiếu file, trùng. Dữ liệu bị validator chặn chỉ dùng trong test cô lập. Không đưa giao dịch chờ vào Actual.
- QA đích lấy mẫu theo rủi ro. Tài khoản 3%, số 2%, ghi nợ 3%, tín dụng thẻ 8%, huy động 5%, bảo hiểm 10%, vay 15%, giao dịch đặc biệt lớn 30%, lịch sử lỗi 25%. Lấy mức cao nhất nếu giao nhau. Nền 7ac0a25 chỉ thấy random 5% mặc định trên kết quả duyệt tay. Báo riêng chính sách đang chạy. Không giả kết quả chọn mẫu.
- Trong mẫu QA, đạt/lỗi nhẹ/rework/nghiêm trọng khoảng 90/6/3/1%. Một cờ OPEN mỗi submission. Không tự kiểm tra. Rework chỉ khi mọi kỳ liên quan còn mở, vô hiệu phần sai và chỉ ghi nhận lại một lần. Không quy tất cả lỗi thành RiskEvent.
- Trong các việc trễ, số ngày 1–2/3–5/6–10/>10 chiếm 50/30/15/5%. Công việc không hạn nằm ngoài mẫu SLA nếu đúng quy định.

## Spec 08 — Hiệu suất, chất lượng và tương quan

### 8.1. Hành vi cần mô phỏng

| Nhóm | RM | Work tham chiếu | Hệ số chuyển đổi | % hoàn thành kinh doanh tham khảo | % đúng hạn |
|---|---:|---:|---:|---|---|
| Top | 3 | 95 | 1,30 | 120–145 | 90–98 |
| High | 5 | 90 | 1,15 | 105–120 | 88–96 |
| Stable | 8 | 82 | 1,00 | 95–105 | 85–95 |
| Average | 6 | 76 | 0,90 | 80–95 | 78–90 |
| Risk | 4 | 68 | 0,75 | 60–80 | 65–85 |
| Low | 2 | 55 | 0,60 | 35–60 | 50–75 |

Điều chỉnh theo nguồn Lead, sở trường, thời gian, kinh nghiệm và xu hướng. Hiệu chỉnh đồng thời khối lượng, giá trị và xác suất, không nhân cứng tất cả hệ số. Giữ xác suất trong [0,1]. Không dàn đều thành tích. Ví dụ NV002 có hồ sơ làm lại, NV007 chất lượng cao, NV008 danh mục lớn tăng chậm, NV016 suy giảm, NV026 doanh số tốt nhưng lỗi hồ sơ, NV028 nhiều việc ít chốt, NV032 tăng tín dụng kèm cảnh báo NPL. Chỉ là tình huống mô phỏng.

Chi nhánh kỳ vọng hoàn thành kinh doanh 92–98% năm 2025, 98–105% năm 2026. So trên cùng tập KPI và công thức được duyệt, không lấy trung bình cộng % RM. Ghi rõ mẫu số, phạm vi, thời điểm và trọng số. Nếu chưa có chỉ số tổng hợp thống nhất thì báo từng KPI riêng. TS mạnh tổng hợp, CB nhiều KH và QR nhưng có lỗi hồ sơ, CL huy động và CSAT cao, HD tăng tín dụng và có rủi ro. Không cố định phòng đứng đầu mọi kỳ.

### 8.2. Rating, rủi ro và điểm

| Mức | 5 sao | 4 sao | 3 sao | 2 sao | 1 sao | CSAT kỳ vọng |
|---|---:|---:|---:|---:|---:|---:|
| Xuất sắc | 86 | 11 | 2 | 0,5 | 0,5 | 4,815 |
| Tốt | 78 | 17 | 3 | 1 | 1 | 4,70 |
| Sát chuẩn | 72 | 20 | 5 | 1 | 2 | 4,59 |
| Cần cải thiện | 60 | 25 | 8 | 3 | 4 | 4,34 |
| Kém | 45 | 28 | 15 | 5 | 7 | 3,99 |

- Với 35–55 tương tác hợp lệ, phản hồi khoảng 35–60%, thường 12–33 mẫu/RM/tháng. Có cả kỳ 0 mẫu và mẫu nhỏ. Rating duy nhất theo mã giao dịch, điểm 1–5. Độc lập tương đối giữa doanh số và chất lượng. Không lấy mẫu QA thay toàn bộ hồ sơ tuân thủ.
- Mỗi năm tham khảo 40–70 lỗi nhẹ, 15–25 trung bình, 3–6 nghiêm trọng, 0–1 đặc biệt nghiêm trọng, chỉ khi danh mục và nguồn hỗ trợ. Đào tạo đúng hạn/muộn/chưa hoàn thành ở mốc đo khoảng 85/10/5%. Không suy cờ vi phạm bắt buộc từ tên hoặc IsRequired của WorkTypeKpi.
- Tách sản lượng thô, điểm quy đổi, Achievement, điểm thành phần, điểm nhóm và hạng. Với SUM incentive, điểm cơ sở theo target × hệ số cơ sở, điểm thực theo từng giao dịch × hệ số hiệu lực. Áp cap theo cấu hình khi chấm. Non-incentive, chiều nghịch, ngưỡng 0 và null đi qua service. Dùng quy tắc làm tròn của service. Ví dụ nhóm 90/80/85, penalty 5 thì tổng 82,5. Không tự áp phạt hai lần hay sửa hạng để lấp quota.
- Thứ tự thời gian 2025 hoàn tất, T1–T11/2026 hoàn tất khi hợp lệ, T12/2026 đủ dữ liệu và còn một số luồng đánh giá/phúc khảo được phép, 2027 đang chạy. Chỉ ghi kết quả demo tới hết 17/01/2027 UTC+7. Nếu chạy sớm, dừng tại ngày thực tế, không sinh Actual tương lai. Cho phép kế hoạch và lịch dự kiến tương lai. Ngày tham chiếu không tự thay đổi CURRENT_DATE hoặc TimeProvider.

## 9. Dashboard và nghiệm thu xuyên màn hình

| ID | Yêu cầu | Ca đối chiếu |
|---|---|---|
| DASH-01 | Tiến độ theo mùa vụ | SUM thuận có Expected Actual bằng tổng tháng đã qua trong kỳ cộng Target tháng hiện tại × phần ngày làm việc đã qua. Giữa T3, Actual 75, kỳ vọng 80,64 tỷ, tiến độ tương đối 93,01%. Không nhầm với 74,40% Q1 hay 14,88% năm. Khi kỳ vọng bằng 0, không chia. |
| DASH-02 | Thống nhất lịch | Cùng múi giờ, ngày nghỉ, ngày làm bù, tính ngày hiện tại và ngày chốt dữ liệu. So Dashboard, Target, Forecast và Report. |
| DASH-03 | BALANCE | Đầu 840, cuối tháng cần 846. Nếu nội suy tuyến tính ở nửa tháng thì cần 843. Cảnh báo phần tăng trưởng thiếu riêng với tỷ lệ hoàn thành số dư. |
| DASH-04 | Sản lượng thấp | Ngưỡng 0 chiều nghịch hợp lệ. Target 0 sản lượng vẫn phải kiểm tra khả năng ghi nhận sớm và lũy kế đúng kỳ. |
| DASH-05 | Tỷ lệ | Lead 1/2 và 9/10 cho kết quả 10/12. NPL 10/857 cuối quý chỉ lấy cùng mốc. |
| DASH-06 | Version | Bản điều chỉnh chờ duyệt chưa có hiệu lực. Giữ kết quả kỳ khóa, không cộng bản SUPERSEDED và ACTIVE. |
| DASH-07 | Đồng bộ | So Work → ledger → My Targets → SO → DM/BM → Performance → Report. Cùng phạm vi, KPI, ngày cắt và profile. Hiển thị thời điểm tính điểm nếu snapshot trễ. |
| DASH-08 | Ưu tiên | AT_RISK trước SLOW, thiếu tương đối, trọng số toàn hồ sơ, mã KPI. Kiểm tra các trường hợp thiếu trọng số và không có dữ liệu. |

SO tháng dùng nhãn thực tế MET, ON_TRACK, SLOW, AT_RISK, NO_TARGET, NO_DATA. Mặc định 95% và 85% của kỳ vọng chỉ áp dụng nhánh pacing phù hợp. Run rate cần thiết = phần thiếu / ngày còn lại khi cả hai dương. Không dùng logic này cho mọi KPI.

### 9.1. Trình tự giao việc cho Agent khi được phép triển khai

1. **Preflight.** Ghi SHA, diff, môi trường, timezone, ngày nghiệp vụ, random seed, phiên bản generator, profile và tham số hiệu lực. Đọc AGENTS.md. Chụp tập mã, role và cấu hình. Bảo vệ dữ liệu thật. Chỉ dùng DB demo cô lập.
2. **Phạm vi D03.** Tạo hoặc tái sử dụng danh tính và tài khoản của hai Sales trước bước chọn RM. Chọn bằng danh sách và hiệu lực, không dựa regex mã ba số. Tách phần tạo ca W-ACCEPT-SO, target, ledger và rating cố định khỏi seed vận hành. Giữ nguyên khả năng chạy bộ test S13 độc lập. Không xóa hàng loạt CN-HL hay reset DB khác.
3. **Kế hoạch.** Tạo cây kỳ và master data đã duyệt, ghi nhận lịch sử phân công, kế hoạch, xác nhận, điều chỉnh theo thứ tự thời gian. Tạo snapshot đầu kỳ và bàn giao đúng mốc trước khi tính biến động.
4. **Mô phỏng theo ngày.** Tạo CIF → Campaign/Work → Activity → Transaction hoặc Submission → đối soát/xác minh → ledger → QA/rework. Với snapshot, kiểm tra ngày và loại nguồn trước khi ghi. Không phát sinh cùng một Actual từ hai đường.
5. **Đánh giá.** Đồng bộ điểm qua service sau khi ledger hợp lệ. Kiểm tra đánh giá, lịch sử, ranking, quyền và đối soát trước khi khóa. Không dùng seed SQL sửa điểm tổng. Nếu cơ chế hiện hành không cho tái tạo đúng ngày, báo blocker ứng dụng.
6. **Lặp lại.** Dùng khóa nghiệp vụ ổn định, nguồn random theo phiên bản và ngày mô phỏng, chạy hai lần để kiểm tra idempotency. Không đụng dữ liệu không thuộc bộ seed. Nếu một bước lỗi, rollback phần liên quan và ghi bằng chứng.
7. **Bàn giao.** Báo cáo theo Spec và T01–T28 với trạng thái PASS/FAIL/BLOCKED/NOT RUN, đầu vào, kỳ, kỳ vọng, thực tế, chênh lệch, file/hàm và ảnh hưởng. Phân loại Seed/BE/FE/DB/Business Rule. Không đánh dấu hoàn thành chỉ vì insert thành công.

### 9.2. Điều kiện đánh giá

- **Bắt buộc 0 lỗi** FK, orphan, unique, sai vai trò, sai trạng thái, ghi nhận trùng, kết quả tương lai, ngày trước gia nhập, sai tiền/điểm vượt độ chính xác, sai tổng SUM theo ORG hoặc PERIOD, vi phạm khóa kỳ, lẫn chi nhánh, sai liên tục dư nợ. Kiểm tra 28/28 dòng kế hoạch mẫu và ba kỳ đánh giá tháng, quý, năm. Đối soát riêng báo cáo H1/H2.
- **Mục tiêu mềm** 48–55 nghìn Work, thường 55–100/RM/tháng đủ kỳ, 25–35% Campaign. Chuyển đổi tiền gửi 30–50%, tín dụng 25–40%, Lead 20–30%. Khớp lần đầu 88–96%, duyệt lần đầu 83–93%, đúng hạn 80–95%, CSAT 4,4–4,8. Giải thích ngoại lệ thay vì ép từng đơn vị.
- **Kiểm tra chéo** 500 + 700 triệu MATCHED, 400 triệu IN_REVIEW và 300 triệu NOT_MATCHED thì Actual 1,2 tỷ. Sau khi 400 triệu hợp lệ thì 1,6 tỷ. Rework khoản 500 triệu hợp lệ khi kỳ mở thì còn 1,1 tỷ, duyệt lại về 1,6 tỷ. Dùng đúng nguồn có hỗ trợ rework, không tự sửa giao dịch đã khớp.
- **Khoảng trống ứng dụng theo D06** gồm BALANCE, import snapshot, ghi nhận nhiều đợt sau DONE, Target 0 phát sinh sớm, đánh giá và khóa đa kỳ, QA theo rủi ro, mapping sản phẩm trực tiếp và phiên bản profile. Tách ticket theo bằng chứng. Không tự thay bằng SUM, đóng mở Work giả hoặc chèn kết quả cuối.

### 9.3. Kiểm thử bổ sung T17–T28

Đây là tiêu chí cần chạy. Mỗi ca ghi DB, chế độ, mốc thời gian, lệnh hoặc truy vấn, kỳ vọng và kết quả thực tế. Dùng cả DB mới và bản sao cô lập có dữ liệu cũ khi phù hợp.

| ID | Thao tác | Kết quả bắt buộc |
|---|---|---|
| T17 | Seed mặc định trên DB mới và DB từng có fixture | Không còn Target, Work, ledger, rating hoặc điểm gán cứng của fixture trong dữ liệu vận hành và truy vấn service. Hai danh tính hợp lệ vẫn tồn tại. |
| T18 | Bật Acceptance trên DB riêng | Có đủ fixture SO01–SO07, rating và nhân viên demo theo kịch bản. Test cũ chạy đúng, không lẫn DB demo. |
| T19 | Đếm SALES ACTIVE theo truy vấn thực và đối chiếu mã | Tại ngày demo CN-HN có 28 người, TS/CB/CL/HD lần lượt 12/8/4/4. Không lọc trước theo danh sách 28 mã. |
| T20 | Khôi phục kiểm tra HireDate, thử chèn ca sai trên DB thử rồi rollback | Không có nghiệp vụ trước ngày gia nhập. Truy vấn phát hiện được cả Target và Actual tháng 7–8/2026 của NV046-SO nếu tái hiện lỗi. |
| T21 | Chạy hai lần cùng DB và cấu hình | Số dòng, khóa, tổng tiền, điểm hợp lệ và liên kết không đổi. Không nhân đôi ledger hoặc đánh giá. |
| T22 | Chạy tháng 12/2026 rồi tháng 01/2027 trên cùng DB cho từng chế độ, so với DB mới tháng 1 | Không lỗi FK hoặc trigger, không dời Actual sang kỳ khác trên Target cũ. Kiểm tra fixture ở đúng kỳ nếu bật. |
| T23 | So sánh trước và sau theo khóa, giá trị và liên kết | CN-HL, NV036/037 và dữ liệu ngoài phạm vi không đổi. |
| T24 | Ghi giao dịch lịch sử hợp lệ qua service | Ngày và kỳ theo TransactionDate, mỗi giao dịch chỉ ghi một lần. Không ghi xuyên kỳ khóa. |
| T25 | Đánh giá, đối soát rồi chạy lại | Kỳ hoàn tất giữ trạng thái cuối, luồng tháng 12/2026 đúng Spec 08, kỳ mở không bị khóa nhầm. |
| T26 | Thử hai phía mốc 00:00 ngày 18/01/2027 giờ Việt Nam và đổi cấu hình | Chấp nhận kết quả hợp lệ trước mốc, không có Actual từ mốc trở đi. Không loại kế hoạch cả năm. |
| T27 | Tạo hai DB mới cùng đầu vào và phiên bản | So sánh dữ liệu nghiệp vụ đã sắp theo khóa cho kết quả giống nhau. Liệt kê trường kỹ thuật loại khỏi so sánh. |
| T28 | Chủ động gây lỗi sau bước ghi SQL và trong bước service trên DB cô lập | Không còn dữ liệu dở dang. Xác minh phạm vi transaction thực tế, phục hồi trạng thái trước chạy và chạy lại thành công. |

## 10. Cross-Spec Review đã cập nhật theo D01–D07 và B

S01–S13 bên dưới là mã nguồn SQL, khác số thứ tự 8 Spec. Phần này lưu bằng chứng, xung đột và ca kiểm thử. Các quyết định tại mục 0 đã thay thế lựa chọn mở của bản review cũ.

**Phạm vi** — HEAD [7ac0a25 · feat: Dashboard Sales Officer](https://github.com/quanngo2005/Fall26_SEP490_G54/commit/7ac0a2520137c2c3feae5a63d37c6be6ee50a6dc) trên QuanNT. Đã xem danh sách thay đổi và đọc chọn lọc 10 file trên bản mới, kế thừa review 27 file ở b2fae6a. Đối chiếu trực tiếp cho thấy 01, 03, 08, 09 giống nội dung đã đọc lần trước. Không đồng nhất bản GitHub với working tree 6aba520a trong audit. Đây là review tĩnh, chưa chạy PostgreSQL, API, FE hoặc test. Số liệu là phép tính trên Spec và SQL.

### Những thay đổi có tác động đến quyết định

| Spec | Kết quả kiểm tra lại | Hành động đề xuất |
|---|---|---|
| 01 | S02 chuyển CSAT và tỷ lệ 1 sao sang SERVICE_RATING. KPI_LOAN_DISB vẫn là giới thiệu. | Phân biệt nguồn hiển thị với nguồn chấm điểm. Chưa xác nhận tự tạo ActualProgress từ import rating. |
| 02, 04 | S13 dòng 6–14 thêm NV046-SO, NV047-SO vào TS. S08 dòng 100–101 chỉ lấy mã NV và ba chữ số, có cả SALES_MANAGER. | 28 SALES tại HN nếu chạy đủ seed, nhưng hai mã mới nằm ngoài phép chia năm. Không thay vai trò NV036/037. |
| 03 | B15 dòng 201–220 ưu tiên tháng, có nhánh quy đổi quý theo ngày làm việc khi thiếu dữ liệu tháng. Dòng 295–307 tính tiến độ theo ngày trong phạm vi. | Không coi đây là bằng chứng đã hỗ trợ ma trận mùa vụ và chấm điểm độc lập H1/H2. |
| 05–06 | S13 tạo bộ ca kiểm thử riêng, có Target huy động 100 triệu cho mỗi người và ghi trực tiếp Actual. | Không cộng bộ kiểm thử này vào tổng 336 tỷ, 504 tỷ hoặc 51.500 Work. Nếu tái sử dụng hai mã phải tách bộ nghiệm thu để tránh đếm hai lần. |
| 07 | Sampling mặc định vẫn 5%. Không thấy thay đổi WorkTransactionService hay WorkStateMachine trong danh sách thay đổi. | Giữ ca kiểm thử giải ngân lần 2 sau DONE và yêu cầu lấy mẫu theo rủi ro. |
| 08 | B15 dòng 262–286 và 459 trở đi xếp AT_RISK trước SLOW, theo khoảng thiếu tương đối, trọng số toàn profile rồi mã. Có test T-SO dòng 306. | Đã có bằng chứng xử lý trọng số liên nhóm trên Dashboard SO. Chưa xác nhận các màn khác. |

#### Ca phải bổ sung trước demo

- **T12 · Mốc 18/01/2027.** S13 dòng 16–28 phụ thuộc CURRENT_DATE và kỳ MONTH chứa ngày đó. T-DB dòng 21–32 cho phép thiếu Work nghiệm thu nếu không có kỳ. Kiểm tra riêng số kỳ tháng 1, target và Work thực sự tồn tại. Test xanh chưa đủ bảo đảm có dữ liệu trình diễn.
- **T13 · D03.** Tái sử dụng đúng hai mã NV046-SO và NV047-SO. Tách fixture nghiệm thu và dữ liệu vận hành. Kiểm tra 26 → 27 → 28 RM, không lẫn quản lý hoặc đếm hai lần.
- **T14 · BALANCE.** B15 dòng 333–350 có nhánh mặc định cộng tổng, trong khi B08 trả null ở nhánh mặc định. Nếu đưa các snapshot 846, 849, 858,9 vào cùng tập tổng hợp mà thiếu xử lý riêng, có nguy cơ đọc 2.553,9 thay vì 858,9. Đây là phân tích nhánh code, chưa phải lỗi tái hiện trên UI.
- **T15 · Target 0.** B15 dòng 412–444 cho LowerBetter dùng target 0, chiều thuận cần >0. Kiểm tra hợp đồng ghi sớm và kết quả lũy kế cả quý. B11 dùng ngưỡng và trần riêng cho chiều nghịch, không suy từ trạng thái Dashboard.
- **T16 · Tham số.** B09 dòng 38 vẫn mặc định 100, S09 dòng 404 fallback 85. Đọc điểm riêng của KPI và tham số runtime trước khi đối soát. Ngưỡng 95/85 là tỷ lệ đánh giá tiến độ trên màn Sales và độc lập với điểm chuẩn.

**Mức độ** — P0 ảnh hưởng tính đúng, P1 ảnh hưởng độ phủ và khả năng giải thích. Những nhận định thiếu bằng chứng runtime cần kiểm thử.

### Điều chỉnh các kết luận trước đây

| Hạng mục | Kiểm tra tại nhánh GitHub | Hệ quả |
|---|---|---|
| Tổ chức | S03 ghi 26 SALES ở CN-HN và 6 ở CN-HL. S13 thêm 2 SALES nghiệm thu ở CN-HN. NV036/037 quản lý CN-HL. | Chỉ tiêu 28 RM cần kiểm soát tập người được chọn và thời điểm gia nhập. |
| Số file seed | Đã có 13 file trong Scripts/Seed. | Tách bài test S13 khỏi dữ liệu mô phỏng vận hành. |
| Target | S08 dòng 32–58 nhân hệ số chi nhánh 1,6 và năm 2026 là 1,0 với SUM và KPI_ACTIVE_CUST. | Các mức 133 tỷ, 53 tỷ, 1.060 và 18.000 được gọi là Target CN-HN trước đây thực tế là giá trị cơ sở trong SQL này. |
| Điểm chuẩn | S09 dòng 404 dùng COALESCE(k.standard_points,85). B08 dòng 234 ưu tiên điểm của KPI rồi tham số hệ thống. B09 dòng 38 mặc định 100. | Chỉ phát sinh sai khác nếu điểm riêng trống và cấu hình thực tế khác 85. Không kết luận A1 bất khả thi hoặc tự đổi tham số. |
| Tháng | B02 giữ ba tháng nháp nếu khớp quý, nếu không thì dùng lịch sử và phần dư. S08 chia gần đều. | Khác mô tả cũ về chia mọi tháng theo ngày làm việc. Phải kiểm tra kết quả sau khi publish. |

#### Mốc 2026 từ công thức S08

| KPI | Cơ sở | Kết quả biểu thức CN-HN năm 2026 | Mốc Spec 2027 |
|---|---:|---:|---:|
| Huy động mới | 133 tỷ | 212,8 tỷ | 336 tỷ |
| Giải ngân giới thiệu | 53 tỷ | 84,8 tỷ | 504 tỷ giải ngân trực tiếp, khác phạm vi |
| Khách hàng mới | 1.060 | 1.696 | 3.360 |
| Khách hàng hoạt động | 18.000 | 28.800 | 18.000 là đề xuất trước đó, cần quyết định lại |
| CASA | 64 tỷ | 102,4 tỷ | 100 tỷ đề xuất |
| NFI | 3,2 tỷ | 5,12 tỷ | 5,04 tỷ đề xuất |

Đây là phép tính khi tạo mới theo CTE. S08 có WHERE NOT EXISTS nên DB đã seed có thể giữ số cũ. Không nhân 1,6 lần nữa lên mục tiêu mới. Không so tăng trưởng YoY giữa giải ngân giới thiệu và giải ngân trực tiếp nếu chưa chuẩn hóa phạm vi.

### Đối chiếu từng Spec với source và các Spec khác

#### 01 · Target Scale và tín dụng

- **P0 · S02, S05, S03, B03.** Danh mục có 26 KPI. KPI_LOAN_DISB là giải ngân giới thiệu, GIAI_NGAN dùng product_code LOAN_REFERRAL. Đổi tên hiển thị chưa đủ. Phải xác định sản phẩm nguồn, RM nhận doanh số, ngày hiệu lực và cách giữ lịch sử. Kiểm tra một khoản trực tiếp không bị chia referral ngoài ý muốn.
- **P0 · B01:27–57, B08:435–451.** Chỉ SUM cộng theo thời gian và được phân bổ theo nhánh kiểm tra này. Non-SUM ép quý bằng năm. Bộ tổng hợp điểm xử lý Sum, Avg, Ratio rồi trả null ở nhánh mặc định. BALANCE chưa đáp ứng yêu cầu dư nợ. NPL cuối kỳ cũng không thể dùng phép cộng tử và mẫu xuyên các mốc.
- **P0 · S03:26–51.** Profile cũ 16 KPI kinh doanh có tổng trọng số 4×7 + 12×6 = 100. NFI, phí thẻ, khách hàng hoạt động, churn nằm ngoài profile. Áp dụng B ở mục 1 cho profile mới. Kiểm tra đủ 17 KPI kinh doanh và 23 KPI con được chấm, 27 trong danh mục đích.

#### 02 · Phân bổ tổ chức

- **P0 · S08:78–105.** Seed chia TS/CB/CL/HD theo 35/25/20/20. Nhân viên SALES trọng số 1 và SALES_MANAGER trọng số 2. Spec phân bổ theo sản phẩm và 28 RM. Đề xuất tách dataset CN-HN, giữ bản gốc, không đưa thêm target cá nhân của NV011 vào tổng đã giao đủ. Nếu quản lý có target riêng phải cân lại tổng.
- **Kiểm tra số học đạt.** Đã kiểm từng dòng trong bảng 28 RM của Spec 02 và cộng ngược lên đơn vị. Tất cả 28 dòng có đầu năm + giải ngân − thu gốc = cuối năm.

| Đơn vị | RM | Đầu năm | Giải ngân | Thu gốc | Cuối năm | Huy động | KH mới |
|---|---:|---:|---:|---:|---:|---:|---:|
| TS | 12 | 390 | 210 | 159 | 441 | 156 | 1.380 |
| CB | 8 | 222 | 144 | 108 | 258 | 80 | 1.080 |
| CL | 4 | 132 | 72 | 54 | 150 | 62 | 432 |
| HD | 4 | 96 | 78 | 57 | 117 | 38 | 468 |
| Tổng, tiền tính bằng tỷ đồng | 28 | 840 | 504 | 378 | 966 | 336 | 3.360 |

#### 03 · Phân bổ theo kỳ và Dashboard

- **P0 · S06, S08, S09.** Seed tập trung 2025–2026, không suy ra có kỳ đang hoạt động vào 18/01/2027. Cần xác minh cây kỳ, lịch làm việc, quyền gửi/duyệt/khóa và lịch sử cho MONTH, QUARTER, HALF_YEAR, YEAR riêng biệt. Việc cộng báo cáo không chứng minh chấm điểm độc lập.
- **P0 · B02:54–93, F01:48–67.** Cân theo cả người và tháng. Giữ đủ ba tháng draft cho từng quý nếu có mùa vụ riêng. Kiểm tra lại khi phòng được điều chỉnh và hệ thống lấy tổng các phòng. Không tự gán ACTIVE nếu service từ chối. Kiểm tra ràng buộc khóa tổng năm và duyệt phân bổ lại Q3/Q4 riêng, chưa xác nhận toàn luồng.
- **P1 · B15:295–307,412–459.** Dashboard Sales có ngưỡng 95/85 và trạng thái MET, ON_TRACK, SLOW, AT_RISK, NO_TARGET, NO_DATA. Với Actual 75 tỷ tại giữa T3, kỳ vọng theo mùa vụ 80,64 tỷ, tiến độ tương đối 93,01%. Cần test riêng ở phạm vi quý và năm.
- Đã cộng sáu ma trận 12 tháng, mỗi ma trận bằng 100%. Tổng KH mới 3.360, thu gốc 378 tỷ. Dư nợ Q1/Q2/Q3/Q4 là 858,9 / 890,4 / 921,9 / 966 tỷ. H1 = 890,4 và H2 = 966. Tháng không giao sản lượng phải phân biệt target 0, thiếu target và thiếu Actual. Kiểm tra HĐ T1 có target 0, thực hiện 1, Q1 target 1 thì Q1 ghi nhận 1 đúng một lần.

#### 04 · Persona và bàn giao

- **P0 · S01, S03, S08:97–102.** 26 RM gốc cùng hai tài khoản S13 theo D03. Chọn theo ngày gia nhập thay vì chỉ kiểm ACTIVE. NV036/NV037 giữ nguyên vai trò quản lý CN-HL.
- Hai danh mục đầu 2027 là 20 và 22 tỷ. Đối soát số bàn giao cộng biến động sau ngày nhận, ghi giảm bên giao cùng mốc. Tổng chuyển nội bộ bằng 0, không tạo 42 tỷ giải ngân mới.
- **P1.** 3/5/8/6/4/2 cộng 28. NV004 nhận 92 KH và NV007 nhận 90, thấp hơn bình quân CN 120 lần lượt 23,33% và 25%. Nếu lấy bình quân TS 115, tỷ lệ lần lượt 20% và 21,74%. Chọn một mốc khi kiểm tra.

#### 05 · Khối lượng Work

- **P1.** Bảng phòng bằng 2.328 Work/tháng, bảng Persona bằng 2.229, kế hoạch 28×80 bằng 2.240. Dùng 2.240 làm kỳ vọng tháng đủ người. Hai bảng còn lại là trọng số tương đối. Tổng lịch sử 630 RM-tháng × 80 + khoảng 1.100 = 51.500 trước hiệu chỉnh. Không biến số lượng thành quota bắt buộc.
- **P0 · S05, B03:182, F02.** Một Work gắn loại việc có mapping. COUNT có thể cho 1 trên mỗi mapping hợp lệ, AMOUNT lấy số tiền giao dịch. Chỉ gom nếu bằng chứng xác nhận đồng thời các KPI. Không gán eBanking hay khách mới tự động cho mọi mở tài khoản. Tách việc độc lập khi thời điểm kích hoạt hoặc nguồn xác nhận khác nhau. Chưa xác nhận mọi nhóm như nhắc nợ và việc nội bộ có WorkType hợp lệ.
- 22/80 = 27,5% Lead. Phễu 22×25% + 10×45% = 10 khách mới chỉ khi tất cả là khách mới và không trùng. Nếu 20% Lead bán chéo khách cũ và cùng xác suất, kỳ vọng còn 8,9. Tách tập thu hút mới, chăm sóc và bán chéo, không cộng hai lần một CIF.

#### 06 · Giá trị và giao dịch

- **P0 · B04:77–118,417–430, B05:54–58, B03:35–39,137–210.** Nhiều mã có thể thuộc một Work, tối đa mặc định 10. Khi mọi mã đã nhập đều MATCHED thì tự chuyển DONE. DONE không có đường Submit trực tiếp. Nguy cơ chặn đợt 2 nếu đợt đầu đã khớp. Luồng thủ công còn kiểm tra alreadyContributed. Không áp kết luận này máy móc cho RecordImportedAsync. Kiểm thử hai lần khác ngày với mã thứ hai chưa tồn tại khi đợt một hoàn tất.
- **P0 · S02, S09, B03.** CASA cấu hình SUM và seed dựa WT_DEPOSIT. Quyết định nghiệp vụ là chênh lệch snapshot. Chỉ cộng biến động ròng của khoảng không giao nhau, bảo toàn số âm. Chưa xác minh được đường nhập snapshot RM dùng chung CASA, dư nợ và NPL. Snapshot điểm đánh giá không thay thế snapshot Core Banking.
- Bình quân huy động theo 6 nhóm bằng 250 triệu. Bình quân giải ngân 504 tỷ/1.176 = 428,57 triệu/lần. Khoảng 956 hồ sơ thành công dựa trên giả định nhóm 3+ đúng 3 lần. Đây là ước tính trên hồ sơ đã đủ thời gian quan sát.

#### 07 · Workflow, đối soát và QA

- **P0 · B05, B06:165–217, F02, S10.** DONE đi qua VERIFIED ở luồng chuẩn. Campaign CLOSED yêu cầu mã giao dịch. Không dùng CLOSED, REJECTED hoặc giao dịch giả cho khách từ chối. Phải kiểm chứng đường hoàn tất không doanh số riêng cho Work thường và Lead.
- **P1 · B07:12–19, B09:29, F03:174–223.** Cơ chế hiện thấy lấy mẫu ngẫu nhiên theo một tỷ lệ mặc định 5%, dùng Random.Shared. Chưa phản ánh lấy mẫu theo rủi ro và chưa bảo đảm lặp lại bằng seed cố định. Dashboard QA hiển thị hàng chờ và số mẫu, không chứng minh thuật toán chọn mẫu. Giữ rủi ro theo Spec 07 là yêu cầu còn thiếu.
- **P0 · B03:44,147–155.** Xác minh thủ công dùng ngày nghiệp vụ hiện tại, import dùng ngày giao dịch, có nhánh carry-over. Dựng dữ liệu quá khứ bằng service tại hôm nay có nguy cơ ghi sai kỳ. Tách thời điểm tạo, giao dịch, xác nhận, ghi nhận. Không mở lại kỳ đã khóa để ép khớp.
- Không ép tỷ lệ 80% DONE và 15% CANCELLED trên toàn bộ dữ liệu xuyên các loại việc. Đếm trạng thái tại một ngày cắt, đối soát riêng tỷ lệ chuyển đổi trên nhóm hồ sơ đã đủ thời gian xử lý.

#### 08 · Hiệu suất và xếp hạng

- **Đã chốt 1B–7B.** Lịch sử ổn định, phòng có thế mạnh riêng, chất lượng đa dạng và mẫu nhỏ, sự kiện nghiêm trọng hiếm, xếp hạng tự nhiên, tháng 12/2026 còn luồng hợp lệ, random có kiểm soát. Không chèn hạng để đạt phân phối.
- **P0 · S09:127–147,404,472–511, B08:234, B09:38, B11:53–73.** Seed cũ tạo sản lượng theo dải phần trăm Target, ghi evaluation và metadata hiệu chỉnh hạng. Dữ liệu mới cần đi từ Work và giao dịch, đối soát bằng engine. Khi KPI thiếu điểm riêng, 110% với hệ số 85 cho 93,5 điểm, với hệ số 100 cho 110 điểm. Đọc tham số thực tế trước khi kết luận. 
- **P0.** S09 giữ 2026-11 ở CALCULATED. Không sao chép nguyên mốc sang bài demo. Ngày 18/01/2027 cần tháng 12 đã đủ dữ liệu và chỉ giữ hồ sơ còn được thao tác theo lock thực tế. Không giả định ngày khóa mặc định 20 là đủ để mọi luồng đều mở.
- **P1.** Actual lịch sử trong Spec 08 là mức tham chiếu. Nếu giữ Target 2026 từ S08, 308/212,8 = 144,74% huy động và 3.080/1.696 = 181,60% KH mới. Không thể dùng riêng hai tỷ lệ này để kết luận tổng 98–105%. Cần thiết kế lại kế hoạch lịch sử cùng phạm vi và định nghĩa rõ chỉ số kinh doanh tổng hợp. Không so 448 tỷ trực tiếp với KPI referral cũ.
- 94,79% là trung bình theo đầu người của sáu nhóm Persona. Không đồng nhất với điểm profile hoặc tỷ lệ chi nhánh. CSAT nhóm sát chuẩn 4,59 thấp hơn ngưỡng 4,6. Một đánh giá 1 sao trên 15 mẫu bằng 6,67%. Hiển thị số mẫu và không coi không có rating là 0.

### Các ca cần chạy trên bản đồng bộ

| ID | Đầu vào | Kết quả yêu cầu |
|---|---|---|
| T01 | Roster tháng 8, 9, 11/2026 | 26, 27, 28 RM CN-HN nếu gia nhập từ đầu tháng. Không trùng mã với CN-HL |
| T02 | Q3 126 → 140, Q4 151,2 → 137,2 | Năm vẫn 504, Q1/Q2 không đổi, không cộng version cũ |
| T03 | Q1 dư nợ 846, 849, 858,9 | Cuối Q1 là 858,9. Kiểm tra chọn kỳ, Actual, điểm, gửi và khóa theo tháng, quý, năm. H1/H2 chỉ kiểm tra báo cáo |
| T04 | Work đã khớp 1 tỷ ngày 29/12, thêm 0,8 tỷ ngày 10/01 | 1 tỷ về năm trước, 0,8 tỷ năm sau, không yêu cầu nhập trước mã tương lai |
| T05 | CASA 100 → 70 → 120 | −30 và +50, cả kỳ +20, phân biệt thiếu snapshot |
| T06 | Nợ xấu 10/857 tại cuối quý | 1,17%, không cộng các mốc. Cùng ngày cộng tử và mẫu giữa phòng |
| T07 | Lead từ chối, một người mở TK nhưng chưa kích hoạt số | Không tạo mã giả. Không ghi nhận eBanking hoặc gán khách mới khi CIF cũ |
| T08 | Điểm riêng null, tham số lần lượt 85 và 100 | So seed với service cùng đầu vào, giữ nguyên cap và penalty |
| T09 | QA rework và xác nhận lại | Hủy phần ghi nhận cũ đúng một lần, không tác động kỳ khóa |
| T10 | Cùng mốc dữ liệu, cấu hình và random seed | So tổng, khóa nghiệp vụ, mẫu QA, KPI, hạng và thời điểm cập nhật. Không yêu cầu GUID ngẫu nhiên giống nhau nếu không thuộc khóa nghiệp vụ |
| T11 | 18/01/2027, dữ liệu đến hết 17/01 UTC+7 | Tách việc tương lai khỏi kết quả tương lai. So RBAC SO/DM/BM, Actual trực tiếp và điểm sau đồng bộ |

Các ca trên chưa chạy. Không chấp nhận seed tay vượt qua validator để thay cho kiểm thử nghiệp vụ.

## 11. Giới hạn của dự án

1. **Phạm vi nghiệp vụ.** BPMS theo dõi công việc và hiệu suất RM. Việc phê duyệt khoản vay, hạch toán giải ngân, thu nợ và phân loại nợ thuộc hệ thống nghiệp vụ nguồn. BPMS phụ thuộc vào kết quả đã được xác nhận để ghi nhận KPI.
2. **Độ mới của dữ liệu.** Dư nợ cuối kỳ và tỷ lệ nợ xấu phụ thuộc số liệu tại cùng ngày chốt. Nếu nguồn chỉ cung cấp số liệu cuối tháng, báo cáo giữa tháng chỉ thể hiện mốc gần nhất có dữ liệu. Cần hiển thị ngày dữ liệu. Không coi thiếu dữ liệu là dư nợ bằng 0 hoặc dùng số cũ để chốt điểm mà không có quy tắc được duyệt.
3. **Biến động danh mục.** Khi khoản vay chuyển từ RM A sang RM B, dư nợ quản lý của B tăng dù không phát sinh giải ngân mới. Nếu thiếu lịch sử chuyển giao, BPMS không thể tách chính xác tăng trưởng do bán hàng khỏi thay đổi do phân công lại. Tổng dư nợ chi nhánh phải giữ nguyên khi chỉ chuyển nội bộ.
4. **Mức độ chi tiết.** Nếu nguồn chỉ cung cấp số tổng hợp theo RM, BPMS có thể đối chiếu theo RM và kỳ nhưng không thể truy ngược từng khoản vay cấu thành dư nợ hoặc tự xác minh nhóm nợ. Giới hạn này chỉ áp dụng nếu phương án dữ liệu tổng hợp được chọn.
5. **Tính đại diện.** Dữ liệu phục vụ kiểm thử mô phỏng một chi nhánh tại Hà Nội. Các mức giao và phân phối giả lập không đại diện cho định mức chính thức của ngân hàng hoặc hiệu suất toàn hệ thống.

6. Mẫu đánh giá ít có thể làm tỷ lệ 1 sao biến động mạnh. Công bố số mẫu và chính sách thiếu dữ liệu. Điểm và xếp hạng phụ thuộc tham số hiệu lực. Không dùng kết quả mô phỏng làm chuẩn ngành.

## 12. Chỉ mục nguồn tại commit tham chiếu

- S01 [01_organization.sql](https://github.com/quanngo2005/Fall26_SEP490_G54/blob/7ac0a2520137c2c3feae5a63d37c6be6ee50a6dc/backend/src/G54.DAL/Scripts/Seed/01_organization.sql)
- S02 [02_kpi_catalog.sql](https://github.com/quanngo2005/Fall26_SEP490_G54/blob/7ac0a2520137c2c3feae5a63d37c6be6ee50a6dc/backend/src/G54.DAL/Scripts/Seed/02_kpi_catalog.sql)
- S03 [03_positions_profiles_employees.sql](https://github.com/quanngo2005/Fall26_SEP490_G54/blob/7ac0a2520137c2c3feae5a63d37c6be6ee50a6dc/backend/src/G54.DAL/Scripts/Seed/03_positions_profiles_employees.sql)
- S05 [05_work_types.sql](https://github.com/quanngo2005/Fall26_SEP490_G54/blob/7ac0a2520137c2c3feae5a63d37c6be6ee50a6dc/backend/src/G54.DAL/Scripts/Seed/05_work_types.sql)
- S06 [06_periods.sql](https://github.com/quanngo2005/Fall26_SEP490_G54/blob/7ac0a2520137c2c3feae5a63d37c6be6ee50a6dc/backend/src/G54.DAL/Scripts/Seed/06_periods.sql)
- S07 [07_strategy_targets_work_items.sql](https://github.com/quanngo2005/Fall26_SEP490_G54/blob/7ac0a2520137c2c3feae5a63d37c6be6ee50a6dc/backend/src/G54.DAL/Scripts/Seed/07_strategy_targets_work_items.sql)
- S08 [08_comparison_year.sql](https://github.com/quanngo2005/Fall26_SEP490_G54/blob/7ac0a2520137c2c3feae5a63d37c6be6ee50a6dc/backend/src/G54.DAL/Scripts/Seed/08_comparison_year.sql)
- S09 [09_evaluation_performance.sql](https://github.com/quanngo2005/Fall26_SEP490_G54/blob/7ac0a2520137c2c3feae5a63d37c6be6ee50a6dc/backend/src/G54.DAL/Scripts/Seed/09_evaluation_performance.sql)
- S10 [10_work_transactions.sql](https://github.com/quanngo2005/Fall26_SEP490_G54/blob/7ac0a2520137c2c3feae5a63d37c6be6ee50a6dc/backend/src/G54.DAL/Scripts/Seed/10_work_transactions.sql)
- B01 [TargetSetupService.cs](https://github.com/quanngo2005/Fall26_SEP490_G54/blob/7ac0a2520137c2c3feae5a63d37c6be6ee50a6dc/backend/src/G54.BLL/Services/TargetSetupService.cs)
- B02 [TargetSetupService.PublishMonths.cs](https://github.com/quanngo2005/Fall26_SEP490_G54/blob/7ac0a2520137c2c3feae5a63d37c6be6ee50a6dc/backend/src/G54.BLL/Services/TargetSetupService.PublishMonths.cs)
- B03 [VerifiedResultRecorder.cs](https://github.com/quanngo2005/Fall26_SEP490_G54/blob/7ac0a2520137c2c3feae5a63d37c6be6ee50a6dc/backend/src/G54.BLL/Services/VerifiedResultRecorder.cs)
- B04 [WorkTransactionService.cs](https://github.com/quanngo2005/Fall26_SEP490_G54/blob/7ac0a2520137c2c3feae5a63d37c6be6ee50a6dc/backend/src/G54.BLL/Services/WorkTransactionService.cs)
- B05 [WorkStateMachine.cs](https://github.com/quanngo2005/Fall26_SEP490_G54/blob/7ac0a2520137c2c3feae5a63d37c6be6ee50a6dc/backend/src/G54.BLL/Common/Workflow/WorkStateMachine.cs)
- B06 [MyCampaignService.cs](https://github.com/quanngo2005/Fall26_SEP490_G54/blob/7ac0a2520137c2c3feae5a63d37c6be6ee50a6dc/backend/src/G54.BLL/Services/MyCampaignService.cs)
- B07 [RandomQaSamplingPolicy.cs](https://github.com/quanngo2005/Fall26_SEP490_G54/blob/7ac0a2520137c2c3feae5a63d37c6be6ee50a6dc/backend/src/G54.BLL/Services/RandomQaSamplingPolicy.cs)
- B08 [PerformanceScoreCalculator.cs](https://github.com/quanngo2005/Fall26_SEP490_G54/blob/7ac0a2520137c2c3feae5a63d37c6be6ee50a6dc/backend/src/G54.BLL/Services/PerformanceScoreCalculator.cs)
- B09 [SystemParametersOptions.cs](https://github.com/quanngo2005/Fall26_SEP490_G54/blob/7ac0a2520137c2c3feae5a63d37c6be6ee50a6dc/backend/src/G54.BLL/Common/SystemParametersOptions.cs)
- B10 [MyDashboardService.cs](https://github.com/quanngo2005/Fall26_SEP490_G54/blob/7ac0a2520137c2c3feae5a63d37c6be6ee50a6dc/backend/src/G54.BLL/Services/MyDashboardService.cs)
- B11 [PerformanceScoreFormula.cs](https://github.com/quanngo2005/Fall26_SEP490_G54/blob/7ac0a2520137c2c3feae5a63d37c6be6ee50a6dc/backend/src/G54.BLL/Services/PerformanceScoreFormula.cs)
- B12 [SystemParameterCatalog.cs](https://github.com/quanngo2005/Fall26_SEP490_G54/blob/7ac0a2520137c2c3feae5a63d37c6be6ee50a6dc/backend/src/G54.BLL/Services/SystemParameterCatalog.cs)
- B13 [CampaignCustomerService.cs](https://github.com/quanngo2005/Fall26_SEP490_G54/blob/7ac0a2520137c2c3feae5a63d37c6be6ee50a6dc/backend/src/G54.BLL/Services/CampaignCustomerService.cs)
- B14 [PerformanceEvaluationService.cs](https://github.com/quanngo2005/Fall26_SEP490_G54/blob/7ac0a2520137c2c3feae5a63d37c6be6ee50a6dc/backend/src/G54.BLL/Services/PerformanceEvaluationService.cs)
- F01 [plan-engine.ts](https://github.com/quanngo2005/Fall26_SEP490_G54/blob/7ac0a2520137c2c3feae5a63d37c6be6ee50a6dc/frontend/src/app/features/target-setup/plan/plan-engine.ts)
- F02 [work-board.component.ts](https://github.com/quanngo2005/Fall26_SEP490_G54/blob/7ac0a2520137c2c3feae5a63d37c6be6ee50a6dc/frontend/src/app/features/work-board/work-board.component.ts)
- F03 [qa-dashboard.component.ts](https://github.com/quanngo2005/Fall26_SEP490_G54/blob/7ac0a2520137c2c3feae5a63d37c6be6ee50a6dc/frontend/src/app/features/home/qa-dashboard/qa-dashboard.component.ts)
- F04 [performance-page.ts](https://github.com/quanngo2005/Fall26_SEP490_G54/blob/7ac0a2520137c2c3feae5a63d37c6be6ee50a6dc/frontend/src/app/features/performance-dashboard/performance-page.ts)
- S13 [13_dashboard_acceptance.sql](https://github.com/quanngo2005/Fall26_SEP490_G54/blob/7ac0a2520137c2c3feae5a63d37c6be6ee50a6dc/backend/src/G54.DAL/Scripts/Seed/13_dashboard_acceptance.sql)
- B15 [MyDashboardService.Sales.cs](https://github.com/quanngo2005/Fall26_SEP490_G54/blob/7ac0a2520137c2c3feae5a63d37c6be6ee50a6dc/backend/src/G54.BLL/Services/MyDashboardService.Sales.cs)
- T-DB [SalesDashboardSeedPostgresTests.cs](https://github.com/quanngo2005/Fall26_SEP490_G54/blob/7ac0a2520137c2c3feae5a63d37c6be6ee50a6dc/backend/tests/G54.UnitTests/SalesDashboardSeedPostgresTests.cs)
- T-SO [MySalesDashboardServiceTests.cs](https://github.com/quanngo2005/Fall26_SEP490_G54/blob/7ac0a2520137c2c3feae5a63d37c6be6ee50a6dc/backend/tests/G54.UnitTests/MySalesDashboardServiceTests.cs)


## 13. Prompt cho AI Agent tiếp tục implement

```text
Tiếp tục implement Seed Data BPMS trên nhánh QuanNT theo BPMS-SEED-DATA-MASTER-SPEC.md v1.3. Đọc AGENTS.md, mục 14, 0, 9, 10 và các Spec liên quan. Giữ D01–D20, trọng số B và các thay đổi chưa commit của nhóm. Đối chiếu HEAD với 7ac0a252, kiểm tra diff và trạng thái File 14 cùng test trước khi sửa. Không làm lại phần đã đạt.

1. Chạy preflight D19. Dùng DB cô lập khớp migration. Ghi rõ phạm vi ghi đè, khóa nhận diện và khả năng rollback cả SQL lẫn service. Bảo toàn CN-HL và dữ liệu ngoài Master Spec.
2. Ưu tiên hoàn tất File 14 và xử lý D08–D09 trong DatabaseSeeder. Không sửa file 02, 13. Chỉ sửa file 03 để cô lập DEMO-F1-NO-ACCOUNT. Giữ NV046/047-SO đúng ngày gia nhập. Xử lý DB từng có fixture an toàn trước khi seed lại. Khôi phục test HireDate, không Skip, không làm yếu assertion.
3. Cấu hình BusinessDate, RandomSeed và hai chế độ chạy theo mục 0.2. Kiểm thử DB mới, chạy lại và chuyển năm trên từng chế độ. Nếu Acceptance còn lỗi, báo đúng nguyên nhân và giữ test tái hiện. Không gỡ kỳ 2027.
4. Triển khai File 15 theo D20 và mục 14.B với KPI_DIRECT_LOAN_DISB và KPI_LOAN_OUTSTANDING. Không chờ duyệt lại mã. Tiếp tục phần độc lập của ma trận Target, CIF, Campaign, Work, Activity, Transaction, rating, QA và RiskEvent khi đủ mapping. Kiểm tra tổng theo kỳ và phạm vi trước khi ghi. Không kích hoạt Profile B thiếu trọng số. Không tự đặt mã KPI, migration hay sửa Dashboard, Evaluation, Ranking, trigger hoặc công thức tính.
5. Với kỳ lịch sử mới tạo, làm theo D10–D11. Kiểm tra quyền và ngày nghiệp vụ. Không bypass khóa kỳ, không chèn thẳng ledger hoặc điểm. Nếu service không hỗ trợ, cô lập đúng phần bị chặn. Không thay bằng dữ liệu giả để vượt test.
6. Chạy T04 sau DONE và thử import lại đợt 2. Không ghi đợt 3 vào demo. Thực hiện B01-01 đến B01-04, T01–T28 và DASH-01–08 trong phạm vi có thể kiểm chứng. Chạy bộ test seed và kiểm tra backend theo repo. Báo riêng PASS, FAIL, BLOCKED, NOT RUN kèm bằng chứng và bước mở khóa. Tách dữ liệu nguồn, service và màn hình. Không suy ra PASS từ số lượng test xanh.
7. Cập nhật tài liệu chạy seed, báo file thay đổi, cấu hình, lệnh chạy, số liệu trước/sau, kết quả rollback và bảng bằng chứng theo mục 14.H cho BLOCK-01 đến BLOCK-04. Tiếp tục mọi phần độc lập, không chờ duyệt lại 1B/2B/3B. Không commit, push hoặc tạo PR.
```

## 14. Quy tắc và kiểm thử từ KPI Calculation

### A. Nguồn quyết định

- Spec 01 – Actual: `1B 2B 3C 4C 5C 6C`.
- Spec 02 – Expected Progress: `1B 2B 3B 4B 5C 6C 7C`.
- Spec 03 – BALANCE: `1C 2B 3C 4C 5C 6C 7B 8C`.
- Seed Data Blockers: `1B 2B 3C 4B 5B`.

Các phần B–H áp dụng cho v1.3. Các ca có ngày sau mốc demo chỉ chạy trên dữ liệu kiểm thử cô lập.

### B. BLOCK-02 – Định danh và mapping KPI tín dụng

**Trạng thái: CODES APPROVED – PENDING TECHNICAL VALIDATION.**

Giữ nguyên hai KPI tín dụng độc lập.

| Thuộc tính            | Giải ngân trực tiếp        | Dư nợ cuối kỳ          |
| --------------------- | -------------------------- | ---------------------- |
| Mã chính thức D20  | `KPI_DIRECT_LOAN_DISB`     | `KPI_LOAN_OUTSTANDING` |
| Aggregation           | SUM                        | BALANCE                |
| Direction             | HigherBetter               | HigherBetter           |
| Unit                  | VND                        | VND                    |
| Target 2027           | 504 tỷ                     | 966 tỷ                 |
| Trọng số kinh doanh   | 6%                         | 6%                     |
| Trọng số toàn profile | 4,2%                       | 4,2%                   |
| Nguồn Actual          | Giao dịch giải ngân hợp lệ | Snapshot dư nợ hợp lệ  |

#### Quy tắc mapping đã chốt

1. Work tín dụng hỗ trợ ghi nhận các đợt giải ngân trực tiếp hợp lệ.
2. Mỗi giao dịch giải ngân chỉ được ghi nhận một lần vào KPI giải ngân trực tiếp.
3. Dư nợ được lấy từ nguồn snapshot độc lập.
4. Không tự cộng số tiền giải ngân vào Actual BALANCE.
5. Hai nguồn được đối soát khi đủ dữ liệu.
6. Không sử dụng `KPI_LOAN_DISB` hoặc `LOAN_REFERRAL` để thay thế giải ngân trực tiếp.
7. Không thay đổi ý nghĩa dữ liệu lịch sử của nghiệp vụ giới thiệu.
8. Không bổ sung KPI tăng trưởng dư nợ vào profile chấm điểm.

#### Phần được tiếp tục implement

- Ma trận Target tín dụng theo RM, phòng, chi nhánh và thời gian.
- Dữ liệu nguồn giải ngân trực tiếp.
- Dữ liệu nguồn dư nợ.
- Kiểm tra khả năng mapping sản phẩm hiện có.
- Tạo phiên bản Profile B theo tổng trọng số đã phê duyệt.

Triển khai File 15 trên schema hiện có. Kiểm tra độ dài, tính duy nhất, enum và cấu hình trước khi ghi. Mã thiếu thì tạo, mã có cùng định nghĩa thì tái sử dụng. Nếu trùng mã khác nghĩa, giữ nguyên và báo BLOCKED kèm bằng chứng. Không sửa file 02/13, không tự migration.

Tạo phiên bản Profile B riêng. Kiểm tra 23 KPI chấm điểm, trong đó 17 KPI kinh doanh có tổng trọng số 100%, nhóm 70/20/10. Mỗi mã D20 xuất hiện đúng một lần. Giữ KPI_LOAN_DISB cho lịch sử và loại khỏi B. Phân biệt 27 KPI đích với số hàng vật lý có thể gồm mã cũ.

Chạy lại hai lần để kiểm tra không trùng mã, phiên bản hoặc liên kết. Tách kết quả tạo profile khỏi khả năng ghi Actual, tính điểm và kích hoạt. Nếu thiếu nguồn, hiệu lực chưa xác nhận hoặc service chưa hỗ trợ, giữ bản chưa kích hoạt khi schema cho phép.

Nếu không có mapping hoặc định danh đủ điều kiện, cô lập phần phụ thuộc và tiếp tục phần độc lập.

Không publish Profile B khi tổng trọng số nhóm kinh doanh mới đạt 88%.

### C. BLOCK-01 – BALANCE, snapshot và bàn giao danh mục

**Trạng thái: BUSINESS RULE RESOLVED – STORAGE AND CALCULATION VALIDATION REQUIRED.**

#### C.1. Nguồn số dư

- Snapshot Core Banking được xác nhận là nguồn Actual chính thức.
- BPMS sử dụng giải ngân, thu gốc và các biến động hợp lệ để đối soát.
- Không tự thay thế snapshot bị thiếu bằng số dư suy ra.
- Dữ liệu snapshot ở cấp RM theo ngày có dữ liệu hợp lệ.
- Ưu tiên tái sử dụng cấu trúc lưu trữ hiện có nếu đáp ứng đúng nghiệp vụ.
- Chỉ đề xuất cấu trúc bổ sung tối thiểu khi xác minh cấu trúc hiện tại không đáp ứng.
- Không tự thực hiện migration.

#### C.2. Dữ liệu cần chuẩn bị

| Chỉ tiêu         | Kế hoạch CN-HN năm 2027 |
| ---------------- | ----------------------- |
| Dư nợ đầu năm    | 840 tỷ                  |
| Giải ngân        | 504 tỷ                  |
| Thu gốc          | 378 tỷ                  |
| Tăng trưởng ròng | 126 tỷ                  |
| Dư nợ cuối năm   | 966 tỷ                  |

Đối soát mô hình cơ sở:

`840 + 504 − 378 = 966 tỷ`

Đây là kế hoạch và dữ liệu kỳ vọng đối soát. Tuyệt đối không sinh Actual tương lai để khớp kế hoạch.

| Thời điểm | Target dư nợ |
| --------- | ------------ |
| Cuối T1   | 846 tỷ       |
| Cuối T2   | 849 tỷ       |
| Cuối Q1   | 858,9 tỷ     |
| Cuối Q2   | 890,4 tỷ     |
| Cuối Q3   | 921,9 tỷ     |
| Cuối Q4   | 966 tỷ       |

#### C.3. Tổng hợp

- Tháng lấy số dư tại ngày chốt tháng.
- Quý lấy số dư cuối quý.
- H1 lấy số dư cuối tháng 6.
- H2 và năm lấy số dư cuối tháng 12.
- Kỳ đang chạy lấy số dư tại ngày dữ liệu hợp lệ theo quy tắc ngày chốt.
- Cấp phòng, chi nhánh cộng các danh mục không trùng nhau tại cùng ngày.
- Không cộng snapshot qua thời gian.
- Không lấy trung bình snapshot.
- Không tự lấy dữ liệu khác ngày để tạo kết quả đầy đủ.

#### C.4. Bàn giao danh mục

Các tình huống bàn giao danh mục 20 tỷ và 22 tỷ giữ nguyên theo Seed Data Master Spec.

- Bên nhận tăng danh mục đang quản lý.
- Bên chuyển giảm danh mục tương ứng.
- Tổng dư nợ chi nhánh không tăng do bàn giao nội bộ.
- Không tính phần nhận bàn giao thành doanh số giải ngân.
- Không tính phần bàn giao thành tăng trưởng kinh doanh khi có đủ thông tin để tách.
- Không dùng `TaskHandover` để giả lập chuyển dư nợ nếu cấu trúc này chỉ phục vụ Work.

Nếu chưa có nguồn lưu phù hợp, chuẩn bị dữ liệu đầu vào và báo cáo đối soát độc lập. Giữ BLOCKED ở phần ghi nhận chính thức.

#### C.5. Nghiệm thu

| Test   | Expected                                                  |
| ------ | --------------------------------------------------------- |
| T03    | Snapshot 846, 849, 858,9 cho Actual cuối Q1 bằng 858,9 tỷ |
| T14    | Không cộng thành 2.553,9 tỷ                               |
| B01-01 | Bàn giao 42 tỷ nội bộ không làm tăng dư nợ chi nhánh      |
| B01-02 | Chạy lại cùng snapshot không nhân đôi                     |
| B01-03 | Thiếu số dư một RM tại ngày chốt được xác định là PARTIAL |
| B01-04 | Snapshot phiên bản cũ và mới không được cộng đồng thời    |

Tách riêng kết quả kiểm thử dữ liệu nguồn, service tổng hợp, service chấm điểm và Dashboard.

### D. BLOCK-04 – Nhiều đợt giải ngân trên cùng Work

**Trạng thái: BUSINESS RULE RESOLVED – SERVICE VALIDATION REQUIRED.**

#### D.1. Quan hệ nghiệp vụ

Một Work tín dụng đại diện cho quy trình xử lý hồ sơ vay. Một Work có thể có nhiều đợt giải ngân thực tế.

Work được phép DONE khi hoàn thành trách nhiệm xử lý hồ sơ. Việc phát sinh giao dịch giải ngân hợp lệ sau đó không bắt buộc mở lại Work.

Không tạo Work mới cho từng lần giải ngân chỉ để vượt qua giới hạn service hiện tại.

#### D.2. Ghi nhận giao dịch bổ sung

Nguồn import hoặc luồng xác minh được phân quyền có thể bổ sung giao dịch giải ngân hợp lệ cho Work đã DONE.

Điều kiện:

- Work thuộc nghiệp vụ hỗ trợ giải ngân nhiều đợt.
- Hồ sơ có phê duyệt hợp lệ.
- Mỗi đợt có mã giao dịch riêng.
- Mỗi đợt có ngày giao dịch nghiệp vụ riêng.
- Không ghi nhận trùng giao dịch.
- Tổng tiền thực chi không vượt hạn mức được phê duyệt có hiệu lực.
- Không thay đổi thời điểm DONE và SLA của Work gốc chỉ vì có giao dịch bổ sung.
- Không thay đổi kết quả kỳ đã khóa.

Ưu tiên kiểm tra `RecordImportedAsync` và `TransactionDate` theo D11.

Kiểm tra các điều kiện `DONE`, `MATCHED`, `alreadyContributed` và khóa chống trùng trên chính đường đi thực tế của service.

Không suy luận rằng manual bị chặn thì import cũng bị chặn hoặc ngược lại.

#### D.3. Test T04 bắt buộc

| Nội dung          | Giá trị                                                          |
| ----------------- | ---------------------------------------------------------------- |
| Work              | Một hồ sơ tín dụng                                               |
| Hạn mức phê duyệt | 3 tỷ                                                             |
| Đợt 1             | 1 tỷ ngày 29/12/2026                                             |
| Đợt 2             | 0,8 tỷ ngày 10/01/2027                                           |
| Đợt 3             | 1,2 tỷ ngày 15/02/2027, chỉ dùng khi thời điểm kiểm thử cho phép |

Kỳ vọng:

- Đợt 1 đã MATCHED và Work có thể DONE trước đợt 2.
- Không tạo trước mã giao dịch đợt 2.
- Actual năm 2026 ghi nhận 1 tỷ.
- Actual tháng 1/2027 ghi nhận 0,8 tỷ.
- Khi đủ điều kiện ghi nhận đợt 3, Actual năm 2027 là 2 tỷ.
- Tổng số tiền thực chi là 3 tỷ khi đủ cả ba đợt.
- Tổng số Work là một.
- Import lại đợt 2 không ghi nhận thêm doanh số.

Với ngày demo 18/01/2027, chỉ ghi Actual hợp lệ đến hết 17/01/2027. Đợt 3 chưa được ghi thành Actual và không tạo mã giao dịch thực tế giả cho tương lai.

#### D.4. Không giải ngân hết hạn mức

Khoản vay được phê duyệt 3 tỷ nhưng khách hàng chỉ giải ngân 1,8 tỷ và có xác nhận kết thúc phần chưa sử dụng.

- Actual giải ngân là 1,8 tỷ.
- Không ghi nhận 1,2 tỷ chưa sử dụng.
- Không bắt buộc Work phải mở đến khi sử dụng hết hạn mức.
- Không coi toàn bộ hạn mức phê duyệt là doanh số.

#### D.5. Khi source không hỗ trợ

Nếu service hiện tại không cho phép đợt giải ngân hợp lệ sau DONE:

- Giữ test hoặc bằng chứng tái hiện.
- Báo BLOCKED đúng thành phần service.
- Không sửa service nghiệp vụ trong phạm vi Seed Data.
- Không tạo trước mã tương lai.
- Không tạo Work giả.
- Không chèn thẳng ledger.
- Không thay đổi trạng thái Work giả để vượt validator.
- Tiếp tục các Work và giao dịch độc lập có thể thực hiện hợp lệ.

### E. BLOCK-03 – HALF_YEAR

**Trạng thái: REPORTING SCOPE AGREED – ACCEPTED LIMITATION.**

Theo phạm vi đã thống nhất trong section KPI Calculation, H1/H2 được sử dụng làm phạm vi báo cáo tổng hợp. Chưa yêu cầu kỳ đánh giá chính thức độc lập.

Giữ riêng trạng thái nghiệm thu ứng dụng cho đến khi xác minh được luồng báo cáo.

Quy tắc triển khai Seed Data:

- Giữ cây YEAR → QUARTER → MONTH → DAY.
- Giữ 382 kỳ năm 2027 theo cấu trúc hiện tại.
- Không tạo `EvaluationPeriod` loại HALF_YEAR.
- Không sửa trigger `validate_evaluation_period`.
- Không sửa test `PeriodsGoYearQuarterMonthWithNoHalfYear` chỉ để thêm loại kỳ.
- Không yêu cầu seed độc lập workflow gửi, duyệt, khóa hoặc phúc khảo H1/H2.

Dữ liệu cần hỗ trợ tổng hợp:

| KPI                        | H1       | H2       |
| -------------------------- | -------- | -------- |
| Target giải ngân           | 226,8 tỷ | 277,2 tỷ |
| Target dư nợ cuối kỳ       | 890,4 tỷ | 966 tỷ   |
| Tăng trưởng dư nợ kế hoạch | 50,4 tỷ  | 75,6 tỷ  |

Có thể tiếp tục toàn bộ Seed Data theo cấu trúc kỳ hiện có.

### F. Những phần chưa được chốt trong KPI Calculation

Không tự quyết định thay section KPI Calculation đối với các nội dung sau:

- Spec 04 – Đơn vị quan sát, mẫu số và thời hạn đánh giá RATIO/AVG.
- Spec 05 – Achievement, Target 0, cap, điểm chuẩn 85/100 và thiếu mẫu.
- Spec 06 – Điều chỉnh giao dịch, ghi nhận lịch sử và version ngoài các quyết định nhiều đợt đã bàn giao.
- Spec 07 – Ngưỡng cảnh báo và thứ tự ưu tiên KPI.
- Spec 08 – Nghiệm thu tính nhất quán giữa các module.

Có thể tiếp tục sinh dữ liệu nguồn, giữ đủ thông tin chi tiết để hỗ trợ tính toán sau này. Không hardcode kết quả cuối cùng theo công thức chưa được phê duyệt.

### G. Thứ tự tiếp tục implement

1. Kiểm tra HEAD, diff so với `7ac0a252` và trạng thái các thay đổi hiện tại.
2. Giữ nguyên D01–D20 và hoàn thành phần cô lập fixture, danh sách 28 RM, dữ liệu lịch sử theo mục 0.1.
3. Kiểm tra tương thích rồi seed hai mã D20 và Profile B theo mục 14.B. Xác minh riêng mapping nguồn.
4. Tiếp tục ma trận Target, dữ liệu CIF, Campaign, Work, Activity và Transaction độc lập.
5. Chuẩn bị nguồn snapshot tín dụng và bảng đối soát theo RM, ngày, phòng và chi nhánh.
6. Kiểm thử T04 qua service thực tế trên DB cô lập.
7. Chạy validation cho các phần đã đủ điều kiện.
8. Tiếp tục tất cả phần độc lập còn lại, không dừng toàn bộ pipeline vì một blocker cục bộ.

### H. Yêu cầu báo cáo kết quả

Trả lại bảng sau mỗi nhóm công việc chính.

| Blocker  | Business Rule              | Source Support | Seed Source | Ledger | Evaluation | Dashboard | Remaining Gap |
| -------- | -------------------------- | -------------- | ----------- | ------ | ---------- | --------- | ------------- |
| BLOCK-01 | APPROVED                   |                |             |        |            |           |               |
| BLOCK-02 | CODES APPROVED |                |             |        |            |           |               |
| BLOCK-03 | REPORTING ONLY             |                |             |        |            |           |               |
| BLOCK-04 | APPROVED                   |                |             |        |            |           |               |

Sử dụng trạng thái `PASS`, `FAIL`, `BLOCKED`, `NOT RUN`, `N/A` kèm bằng chứng tương ứng.

Không đánh dấu PASS chỉ vì insert thành công hoặc toàn bộ unit test hiện có đang xanh.

Giữ các giới hạn triển khai tại mục 0.1. Không tự migration, không thay đổi công thức tính điểm, không sửa Dashboard/Evaluation/Ranking để seed vượt kiểm thử, không commit, push hoặc tạo PR.
