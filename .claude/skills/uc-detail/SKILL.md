---
name: uc-detail
description: Viết đặc tả Use Case chi tiết (UC Detail / UC Specification) cho G54 theo template bảng SRS của nhóm — Primary/Secondary Actors, Created By, Date Created, Description, Preconditions, Postconditions, Normal Sequence/Flow (Basic Flow), Alternative Sequences/Flows (Step x.y_...). Dùng skill này bất cứ khi nào người dùng nhờ viết/đặc tả/mô tả UC, use case, "UC detail", "UC spec", "đặc tả chức năng", luồng cơ bản/luồng thay thế cho một chức năng (vd "UC Tạo KPI", "UC duyệt hồ sơ"), hoặc cần nội dung UC cho tài liệu SRS/báo cáo — kể cả khi họ không nói chữ "template".
---

# UC Detail (G54 SRS format)

Mục tiêu: sinh một bảng đặc tả UC **bám đúng hành vi thật của code**, theo đúng bố cục template nhóm dùng trong SRS, để dán thẳng vào Word.

## 1. Thu thập sự thật từ code (đừng bịa)

Đặc tả UC bị chấm dựa trên việc khớp với hệ thống demo, nên mọi bước, tên nút, message đều phải lấy từ code:

1. **Backend**: tìm controller + service của chức năng (`backend/src/G54.Api/Controllers`, `G54.BLL/Services`).
   - Endpoint, `[HasPermission(...)]` → actor & precondition về quyền.
   - DTO `[Required]`, `[StringLength]`, `[Range]` + hàm `Validate` → bước validate & các luồng lỗi.
   - `ConflictException` / `NotFoundException` / `ValidationException` → mỗi cái thường là 1 alternative flow.
   - Trạng thái khởi tạo (vd `Status = Draft`) → postcondition.
2. **Frontend**: route trong `app.routes.ts`, component/modal của feature, hàm `submit()`.
   - Thứ tự validate phía client (thứ tự các `fail(...)`) → thứ tự bước trong flow.
   - Lấy **văn bản tiếng Việt thật** của nút, tiêu đề modal, menu sidebar, message lỗi/thành công từ `frontend/src/app/core/i18n/localization.json` (`translations.vi`). Ghi kèm bản tiếng Anh trong ngoặc nếu hữu ích: `"Tạo KPI" (Create)`.
3. Nếu có thông tin không tìm được trong code (actor nghiệp vụ, mã MSG), hỏi người dùng hoặc ghi rõ `[TBD]` — không đoán mò.

## 2. Quy ước nội dung (bám sát ảnh mẫu)

- **Primary Actors**: vai trò nghiệp vụ (vd "Strategy Admin"). **Secondary Actors**: thường để trống.
- **Created By**: tên viết tắt người viết. **Date Created**: hôm nay, `MM/DD/YYYY`.
- **Description**: 1 câu tiếng Anh dạng "Allows the <actor> to <action>, such as <fields>, to <purpose>."
- **Preconditions**: 3 bullet ngắn theo mẫu: "Internet connection is active" · "The user is logged in as a <role>." · "User navigates to the "<mục sidebar>" section in the sidebar."
- **Postconditions**: 2 bullet: dữ liệu được lưu/cập nhật trong database; thay đổi được phản ánh trên list/view.
- **Normal Sequence/Flow**: dòng `Basic Flow` (đậm nghiêng), rồi ~5–8 bước ngắn xen kẽ User/System: click nút → System hiển thị modal/màn → User nhập → System validate/check (mỗi kiểm tra 1 bước) → System saves → System đóng modal & refresh list. Không đưa chi tiết kỹ thuật (độ dài field, HTTP code, mã permission).
- **Alternative Sequences/Flows**: mỗi nhánh tiêu đề `Step <bước gốc>.<n>_<Tên> Error` (đậm nghiêng), đúng 3 bước: (1) User làm gì sai, (2) System checks ..., (3) System displays error message: "<message tiếng Việt nguyên văn từ localization>" (MSGxx). Không thêm "flow returns" hay nhánh Cancel trừ khi được yêu cầu. Chỉ tạo nhánh cho các bước check/validate trong Basic Flow.
- Tên nút/màn/message giữ tiếng Việt như UI, kèm tiếng Anh trong ngoặc khi cần; in nghiêng <i>other</i>/<i>another</i> như mẫu khi nói về bản ghi khác.

## 3. Định dạng đầu ra: Word (.docx, sửa được, upload Google Docs được)

1. Viết nội dung vào `docs/uc/UC-<slug>.json` theo schema:
   `primaryActors, secondaryActors, createdBy, dateCreated, description, preconditions[], postconditions[], basicFlow[], alternativeFlows[{title, steps[]}]`. Dùng `<i>..</i>` cho chữ nghiêng (vd <i>other</i>).
2. Sinh file Word bằng script đi kèm (đã dựng sẵn bảng đúng mẫu: viền đen, Calibri 11, cột nhãn căn phải, bullet ●, Basic Flow/Step x.y đậm nghiêng, danh sách đánh số đánh lại từ 1 cho mỗi nhánh):
   ```bash
   cd .claude/skills/uc-detail/scripts && [ -d node_modules ] || npm install --silent
   node .claude/skills/uc-detail/scripts/build-uc-docx.js docs/uc/UC-<slug>.json docs/uc/UC-<slug>.docx
   ```
   Không tự viết lại script; nếu cần đổi bố cục thì sửa `build-uc-docx.js`.
3. Kiểm tra: nếu có MS Word, xuất PDF qua COM (`Documents.Open` → `SaveAs(..., 17)`) để chắc file mở được.

Trong chat: liệt kê file code đã đối chiếu và các điểm cần người dùng xác nhận (actor, mã MSG). Nhắc người dùng: muốn dùng trên Google Docs thì upload .docx lên Drive → Open with Google Docs.
