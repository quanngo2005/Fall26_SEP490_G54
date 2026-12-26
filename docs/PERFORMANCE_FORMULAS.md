# Công thức tính hiệu suất

> Tổng hợp từ code (as of 2026-12-07). Không gồm các chỉ số riêng của dashboard.
> Nguồn chính: [PerformanceScoreFormula.cs](../backend/src/G54.BLL/Services/PerformanceScoreFormula.cs),
> [PerformanceScoreCalculator.cs](../backend/src/G54.BLL/Services/PerformanceScoreCalculator.cs),
> [EvaluationProfileTree.cs](../backend/src/G54.BLL/Services/EvaluationProfileTree.cs),
> [RankingRuleEngine.cs](../backend/src/G54.BLL/Common/Workflow/RankingRuleEngine.cs),
> [TierDeterminer.cs](../backend/src/G54.BLL/Common/Workflow/TierDeterminer.cs),
> [TargetSuggestionService.cs](../backend/src/G54.BLL/Services/TargetSuggestionService.cs).

## Mục lục

1. [Đầu vào của KPI](#1-đầu-vào-của-kpi)
2. [% đạt của KPI (= điểm KPI)](#2--đạt-của-kpi--điểm-kpi)
3. [Đổi chỉ tiêu giữa kỳ (BR-15)](#3-đổi-chỉ-tiêu-giữa-kỳ-br-15)
4. [Trọng số và điểm nhóm](#4-trọng-số-và-điểm-nhóm)
5. [Điểm phạt rủi ro](#5-điểm-phạt-rủi-ro)
6. [Tổng điểm](#6-tổng-điểm)
7. [Xếp hạng](#7-xếp-hạng)
8. [Thống kê](#8-thống-kê)
9. [Phân bổ chỉ tiêu](#9-phân-bổ-chỉ-tiêu)
10. [Công thức tổng](#10-công-thức-tổng)
11. [Ví dụ trọn vẹn](#11-ví-dụ-trọn-vẹn)
12. [Tham số hệ thống](#12-tham-số-hệ-thống)
13. [Điểm cần lưu ý](#13-điểm-cần-lưu-ý)

---

## 1. Đầu vào của KPI

| Chỉ số | Ý nghĩa | Ví dụ |
|---|---|---|
| **T** (chỉ tiêu) | Con số phải đạt. Nếu T ≤ 0 thì dùng **Baseline** | Huy động 1 tỷ |
| **A** (thực tế) | Gộp từ các kết quả hợp lệ (`Valid`) trong kỳ | Huy động được 1,1 tỷ |
| **Cách gộp** | **Sum**: cộng dồn · **Avg**: `Σ giá trị / Σ số lượt` · **Ratio**: `Σ tử / Σ mẫu` (× 100 nếu đơn vị `%`) | Avg: 75 phút / 14 lượt = 5,36 · Ratio: 6 lỗi / 200 GD = 3% |
| **Hệ số sản phẩm** (BR-48) | Chỉ với KPI Sum: điểm = số tiền × hệ số | 100 triệu × 1,5 = 150 |
| **Chiều KPI** | Cao tốt · Thấp tốt · Sát mốc | Doanh số: cao tốt · Tỷ lệ lỗi: thấp tốt |
| **Cap** | % đạt tối đa được tính (`MaxAchievementPercent`) | 120% |

Chỉ tiêu gán cho nhân viên được ưu tiên hơn chỉ tiêu gán cho phòng.

## 2. % đạt của KPI (= điểm KPI)

| Chiều | Công thức | Ví dụ |
|---|---|---|
| Cao tốt | `A / T × 100` | 1,1 / 1 → **110** |
| Thấp tốt (đơn vị thường) | `A ≤ T` → **Cap** (mặc định 100) · `A > T` → `T / A × 100` | T 5 phút, A 6,25 phút → **80** |
| Thấp tốt (đơn vị `%` hoặc T = 0) | `A > T` → `Cap − (A − T)` | T 2%, A 3% → 100 − 1 = **99** |
| Sát mốc | `100 − |A − T| / |T| × 100` | T 50, A 45 hoặc 55 → **90** |

Quy tắc chặn:

```
Raw     = clamp(kết quả, 0, 999999.9999)
Capped  = min(Raw, Cap)
Điểm KPI = Capped
```

- Đạt 300% với Cap 120 → điểm **120**.
- KPI đang hoạt động mà chưa có chỉ tiêu hoặc số liệu → tính **0**, vẫn giữ trọng số.
- Mọi điểm làm tròn **4 chữ số**, kiểu banker's (`MidpointRounding.ToEven`).

## 3. Đổi chỉ tiêu giữa kỳ (BR-15)

Mỗi phiên bản chỉ tiêu là một đoạn có hiệu lực `[max(EffectiveFrom, đầu kỳ), min(EffectiveTo, cuối kỳ)]`.

```
tỷ lệ    = số ngày của đoạn / số ngày của kỳ      (ngày lịch)
T_đoạn   = round(T × tỷ lệ, 4)
w_đoạn   = w × tỷ lệ
A_đoạn   = các kết quả có ngày nằm trong đoạn
Điểm KPI = Σ Điểm_đoạn                            (xem lưu ý 13.1)
```

**Ví dụ:** tháng 10 (31 ngày), chỉ tiêu 310, đổi phiên bản từ ngày 16.

| Đoạn | Số ngày | T_đoạn | A | Điểm đoạn |
|---|---|---|---|---|
| 1 (1–15/10) | 15 | 150 | 100 | 66,67 |
| 2 (16–31/10) | 16 | 160 | 50 | 31,25 |

## 4. Trọng số và điểm nhóm

Hồ sơ đánh giá là một cây: nhóm → nhóm con → KPI. Mỗi nút tính bằng trung bình có trọng số của các nút con:

```
Điểm nhóm = Σ (điểm con × w con) / Σ w con        (chỉ tính các con có điểm)
```

**Ví dụ:** Huy động 110 (w 70), KH mới 75 (w 30) → (110×70 + 75×30) / 100 = **99,5**

- KPI **Inactive** bị bỏ ra, trọng số chia lại cho các KPI còn lại.
- KPI **Active** chưa có số liệu → tính 0, giữ trọng số.
- Nhóm **định tính**: lấy điểm người chấm nhập, chưa chấm → 0.

## 5. Điểm phạt rủi ro

| Mức độ | Low | Medium | High | Critical |
|---|---|---|---|---|
| Điểm trừ mặc định | 2 | 5 | 10 | 20 |

- Sự kiện có ghi sẵn `PenaltyPoints` → dùng con số đó.
- Chỉ tính sự kiện xảy ra trong kỳ và không bị `Dismissed`.

## 6. Tổng điểm

```
Điểm trước phạt = Σ (Điểm nhóm gốc × W_nhóm / 100)
Tổng điểm       = max(0, Điểm trước phạt − Σ điểm phạt)
Điểm định lượng = trung bình có trọng số của các nhóm định lượng
```

## 7. Xếp hạng

| Quy tắc | Công thức / điều kiện | Ví dụ |
|---|---|---|
| Hạng theo điểm (mặc định) | A1 ≥ 95 · A2 ≥ 90 · A3 ≥ 85 · B ≥ 70 · C còn lại | 90,5 → **A2** |
| Chặn do rủi ro | Có sự kiện **Critical** → tối đa **B** | 96 điểm + 1 Critical → B |
| KPI trọng tâm | Đạt **tất cả** (≥ 100%) mới được A1/A2, thiếu → tối đa **A3** | Đạt 1/2 → A3 |
| Tiêu chí phụ (nếu cấu hình) | Điểm Kinh doanh / Chất lượng / Vận hành ≥ ngưỡng, số rủi ro mở ≤ ngưỡng; không đạt thì hạ dần | |
| Hạn ngạch hạng A | `max(1, ⌈N × 20%⌉)` | 12 người → **3** suất |
| Hạn ngạch hạng B / C | `⌈N × 60%⌉` / `⌈N × 15%⌉` | 12 người → 8 / 2 |
| Luật hạ/nâng bậc | `DEMOTE_STEPS` / `PROMOTE_STEPS` n bậc, `CAP_MAX_TIER`, `SET_MIN_TIER` | |
| Thứ tự khi bằng điểm | Điểm hiệu lực → Kinh doanh → Chất lượng → mã nhân viên | |
| Tỷ lệ mỗi hạng | `số người hạng đó × 100 / N` (1 chữ số) | 3/12 = 25% |

Điểm hiệu lực (`EffectiveScore`) là biểu thức cấu hình trong chính sách xếp hạng, mặc định = `TotalScore`.

## 8. Thống kê

| Chỉ số | Công thức | Ví dụ |
|---|---|---|
| Tỷ lệ đạt | `số KPI ≥ 100% / tổng số KPI × 100` | 1/4 = **25%** |
| Gần đạt | số KPI có 85% ≤ % đạt < 100% | KPI 99% |
| Xếp hạng ẩn danh | `thứ hạng = số người điểm cao hơn + 1` · `Top ⌈thứ hạng / N × 100⌉%` | Thứ 3/12 → **Top 25%** |
| Percentile trong nhóm (luật xếp hạng) | `(vị trí + 1) × 100 / N` (2 chữ số) | |
| Chênh lệch kỳ trước | `điểm kỳ này − điểm kỳ trước`; không có kỳ trước → trống, không phải 0 | 90,5 − 87 = **+3,5** |
| Đường chuông | `μ` = trung bình (mặc định 50) · `σ = max(1, √(Σ(s−μ)²/n))` (mặc định 15) · `y = e^(−½((x−μ)/σ)²) / (σ√2π) × 1000` | |

## 9. Phân bổ chỉ tiêu

| Chỉ số | Quy tắc | Ví dụ |
|---|---|---|
| Chia theo tỷ trọng | `Tổng × w_i / Σw`, làm tròn theo bước (10 triệu với tiền, 1 với số đếm); phần dư cấp theo **phần lẻ lớn nhất** | 1 tỷ cho 3 phòng ngang nhau → 340 / 330 / 330 triệu |
| Chia quý | Theo hình dạng các quý năm trước; không có lịch sử → **1:2:3:4** | 1 tỷ → 100 / 200 / 300 / 400 triệu |
| Trọng số phòng / nhân viên | Chỉ tiêu hoặc thực tế năm trước → trung bình theo vị trí → trung bình phòng → chia đều | |
| Cảnh báo lệch | `|(gợi ý / tỷ trọng) / (tổng / Σ tỷ trọng) − 1| × 100 > 30%` | Tỷ trọng 500, gợi ý 700 → lệch **40%** |
| Chia theo ngày | Mỗi ngày nhận phần nguyên, dư +1 cho các ngày đầu | 100 / 22 ngày → 12 ngày × 5 + 10 ngày × 4 |
| Chia tháng → ngày | Theo số ngày làm việc của tháng, dư +1 cho các tháng đầu | |
| Điểm người giới thiệu | Người giới thiệu `round(điểm × %, 4)`, người xử lý nhận phần còn lại | 100 điểm, 30% → 30 / 70 |
| Chiến dịch | Chia vòng · cân bằng tải · chia đều (dư cho người đầu danh sách) | 10 KH / 3 người → 4 / 3 / 3 |
| KPI không cộng dồn (Avg, Ratio) | Không chia quý: mỗi quý = chỉ tiêu năm | |

Gợi ý chỉ tiêu ở frontend ([plan-engine.ts](../frontend/src/app/features/target-setup/plan/plan-engine.ts)):

| Cách | Công thức |
|---|---|
| `PCT_ACTUAL` / `PCT_TARGET` | `cơ sở × (1 ± % / 100)` (dấu − với KPI thấp tốt) |
| `TREND` | `A × clamp(A / A_năm_trước, 0.9, 1.3)` |
| `MULTI_YEAR` | `0.6 × năm nay + 0.4 × năm trước` |
| `BLEND` | `0.5 × chỉ tiêu + 0.5 × thực tế` |
| `MOMENTUM` | tăng trưởng kẹp trong `[0.8, 1.25]` |

---

## 10. Công thức tổng

```
① Mỗi KPI k:
     %đạt_k  = f(chiều, A_k, T_k)                    (mục 2)
     Điểm_k  = min(Cap_k, max(0, %đạt_k))

② Mỗi nhóm g (lặp theo từng tầng của cây):
     Điểm_g  = Σ (Điểm_k × w_k) / Σ w_k

③ Tổng điểm = max(0,  Σ_g Điểm_g × W_g / 100  −  Σ điểm phạt)

④ Hạng = hạng cao nhất có MinScore ≤ Tổng điểm
        → chặn do rủi ro → chặn do KPI trọng tâm → kiểm tra hạn ngạch
```

Một dòng:

> **Tổng điểm = max(0, Σ_nhóm W/100 × [Σ_KPI w × min(Cap, %đạt) / Σw] − Σ phạt)**

## 11. Ví dụ trọn vẹn

Nhân viên giao dịch, phòng có 12 người. ⭐ = KPI trọng tâm.

**Nhóm Kinh doanh (W = 60%)**

| KPI | Chiều | T | A | Điểm | w |
|---|---|---|---|---|---|
| Huy động vốn ⭐ | Cao tốt | 1 tỷ | 1,1 tỷ | 110 | 70 |
| Khách hàng mới ⭐ | Cao tốt | 20 | 15 | 75 | 30 |

Điểm nhóm = (110×70 + 75×30) / 100 = **99,5**

**Nhóm Chất lượng (W = 40%)**

| KPI | Chiều | T | A | Điểm | w |
|---|---|---|---|---|---|
| Tỷ lệ lỗi | Thấp tốt, % | 2% | 3% | 100 − 1 = 99 | 50 |
| Thời gian phục vụ | Thấp tốt | 5 phút | 6,25 phút | 5 / 6,25 × 100 = 80 | 50 |

Điểm nhóm = (99×50 + 80×50) / 100 = **89,5**

**Tổng điểm**

| Bước | Tính | Kết quả |
|---|---|---|
| Điểm trước phạt | 99,5 × 0,6 + 89,5 × 0,4 | 95,5 |
| Phạt | 1 sự kiện Medium | −5 |
| **Tổng điểm** | | **90,5** |

**Xếp hạng**

| Bước | Kết quả |
|---|---|
| Theo điểm: 90,5 ≥ 90 | A2 |
| Không có Critical | giữ A2 |
| KPI trọng tâm đạt 1/2 (KH mới 75%) | **A3** |
| Hạn ngạch A: ⌈12 × 20%⌉ = 3 | hợp lệ |

**Thống kê:** tỷ lệ đạt 1/4 = 25%, 1 KPI gần đạt (99%), đứng thứ 3/12 → Top 25%.

> Nếu KPI Khách hàng mới **chưa có số liệu**: tính 0, nhóm Kinh doanh = (110×70 + 0) / 100 = 77.

## 12. Tham số hệ thống

Khai báo trong [SystemParametersOptions.cs](../backend/src/G54.BLL/Common/SystemParametersOptions.cs), chỉnh được qua màn tham số hệ thống.

| Tham số | Mặc định | Dùng cho |
|---|---|---|
| `RiskPenaltyLow / Medium / High / Critical` | 2 / 5 / 10 / 20 | Điểm phạt |
| `EvalKpiMetThresholdPercent` | 100 | Ngưỡng "đạt" |
| `EvalKpiNearThresholdPercent` | 85 | Ngưỡng "gần đạt" |
| `TierAQuotaPercent` | 20 | Hạn ngạch hạng A |
| `TierBTargetPercent` / `TierCTargetPercent` | 60 / 15 | Hạn ngạch hạng B / C |
| `TierDTargetPercent` | 5 | Chỉ hiển thị |
| `TargetSuggestionCeilingPercent` | 30 | Cảnh báo lệch khi gợi ý chỉ tiêu |
| `UnitUnderperformanceThresholdPercent` | 70 | **Chưa dùng** |
| `UnitPenaltyMultiplier` | 0,8 | **Chưa dùng** |
| `MinDeptSizeForOwnQuota` | 5 | **Chưa dùng** |

## 13. Điểm cần lưu ý

1. **Nghi lỗi BR-15.** Khi một KPI có nhiều đoạn, code cộng thẳng điểm các đoạn ([PerformanceScoreCalculator.cs:83-88](../backend/src/G54.BLL/Services/PerformanceScoreCalculator.cs)) mà không nhân tỷ lệ số ngày. Ví dụ mục 3 cho 66,67 + 31,25 = **97,92**, trong khi cả tháng chỉ đạt 150 / 310 = **48,4%**. Test hiện có chỉ kiểm điểm từng đoạn.
2. **% đạt có 3 cách tính.** [DepartmentService.cs:781](../backend/src/G54.BLL/Services/DepartmentService.cs) thiếu nhánh `Cap − (A − T)` cho KPI thấp tốt đơn vị `%`, trả trống khi T = 0 và làm tròn 2 chữ số. [MyDashboardService.cs:245-346](../backend/src/G54.BLL/Services/MyDashboardService.cs) có công thức riêng cho Sales (không xét chiều KPI, không trần) và không áp BR-15, hệ số sản phẩm hay điểm phạt.
3. **Phần dư dồn vào một ô.** Khi không làm tròn theo bước, phần dư vào ô cuối ([TargetSuggestionService.cs:95-101](../backend/src/G54.BLL/Services/TargetSuggestionService.cs)); phần dư nhỏ hơn một bước vào ô trọng số lớn nhất (:181-188). Frontend `distribute` dồn phần lẻ vào ô lớn nhất.
4. **Hai công thức percentile** khác nhau (mục 8).
5. **Ngày lịch và ngày làm việc.** BR-15 chia theo ngày lịch, còn chia tháng/ngày của chỉ tiêu theo ngày làm việc.
