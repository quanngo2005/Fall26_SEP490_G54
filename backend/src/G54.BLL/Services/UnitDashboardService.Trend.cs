using System.Globalization;
using G54.BLL.Common;
using G54.BLL.Common.Constants;
using G54.BLL.Common.Export;
using G54.BLL.Common.Extensions;
using G54.BLL.Dtos.UnitDashboard;
using G54.DAL.Entities;
using Microsoft.EntityFrameworkCore;

namespace G54.BLL.Services;

public sealed partial class UnitDashboardService
{
    private const int TrendMonths = 6;

    public async Task<UnitDashboardTrendDto> GetTrendAsync(
        Guid accountId, Guid unitId, string? period, CancellationToken cancellationToken = default)
    {
        var (hierarchy, unit) = await ResolveUnitAsync(accountId, unitId, cancellationToken);
        var today = time.GetBusinessToday();
        var view = ResolveView(period, await LoadPeriodsAsync(today, cancellationToken), unit, today);
        var last = view.End < today ? view.End : today;
        var months = await db.EvaluationPeriods.AsNoTracking()
            .Where(p => p.PeriodType == PeriodType.Month && p.StartDate <= last)
            .OrderByDescending(p => p.StartDate).Take(TrendMonths).ToListAsync(cancellationToken);
        months.Reverse();
        if (months.Count == 0)
        {
            return new UnitDashboardTrendDto([], null, null, []);
        }

        var first = months[0].StartDate;
        var current = months[^1];
        var subtree = hierarchy.Subtree(unit.Id);
        var definitions = await db.KpiDefinitions.AsNoTracking()
            .Where(k => k.Status == KpiStatus.Active || k.Status == KpiStatus.Inactive || k.Status == KpiStatus.Archived).ToListAsync(cancellationToken);
        var kpis = definitions.ToDictionary(k => k.Id);
        var rows = await LoadRowsAsync(definitions.Where(KpiBusinessRate.IsVolume).ToList(), subtree, first, current.EndDate, cancellationToken);
        var cifs = await KpiDistinctCustomerReader.LoadAsync(db.WorkResultItems,
            rows.Where(r => KpiDistinctCustomerReader.Applies(kpis[r.KpiId])).Select(r => r.Row.ToDistinct()).ToList(), cancellationToken);
        var rowsByKpi = rows.Where(r => !r.Unattributed).ToLookup(r => r.KpiId, r => r.Row);
        var monthIds = months.Select(m => m.Id).ToList();
        var targets = (await db.TargetAssignments.AsNoTracking()
                .Where(t => t.EmployeeId == null && t.DepartmentId == unit.Id && t.Status == TargetAssignmentStatus.Active
                    && monthIds.Contains(t.EvaluationPeriodId))
                .Select(t => new { t.EvaluationPeriodId, t.KpiDefinitionId, t.TargetValue }).ToListAsync(cancellationToken))
            .Where(t => kpis.ContainsKey(t.KpiDefinitionId)).ToLookup(t => t.EvaluationPeriodId);
        var finals = await db.EvaluationPeriods.AsNoTracking()
            .Where(p => (p.Status == PeriodStatus.Locked || p.Status == PeriodStatus.Closed) && p.StartDate <= current.EndDate && p.EndDate >= first)
            .Select(p => new { p.StartDate, p.EndDate }).ToListAsync(cancellationToken);
        bool IsFinal(EvaluationPeriod month) => finals.Any(p => p.StartDate <= month.StartDate && p.EndDate >= month.EndDate);

        var weights = new Dictionary<Guid, Dictionary<Guid, EvaluationProfileItem>>();
        var weightsByProfile = new Dictionary<(string? Code, int? Version), Dictionary<Guid, EvaluationProfileItem>>();
        foreach (var month in months)
        {
            var reference = profileReferences.Value.For(unit.Level.ToEnumString(), month.StartDate, month.EndDate);
            var key = (reference?.ProfileCode, reference?.ProfileVersion);
            if (!weightsByProfile.TryGetValue(key, out var profileWeights))
            {
                weightsByProfile[key] = profileWeights = reference is null ? [] : (await LoadReferenceItemsAsync(reference, cancellationToken))
                    .Where(i => i.KpiDefinitionId.HasValue).GroupBy(i => i.KpiDefinitionId!.Value).ToDictionary(g => g.Key, g => g.First());
            }

            weights[month.Id] = profileWeights;
        }

        var staffUnits = await db.Employees.AsNoTracking()
            .Where(e => e.Status == EmployeeStatus.Active && e.JobPosition.Code == JobPositionCodes.Sales && subtree.Contains(e.DepartmentId))
            .Select(e => e.DepartmentId).Distinct().ToListAsync(cancellationToken);
        var marks = await KpiSourceMarks.LoadAsync(db.ImportBatches, hierarchy, staffUnits.Count > 0 ? staffUnits : [unit.Id], cancellationToken);
        var days = await workingCalendar.GetWorkingDaysAsync(null, current.StartDate, current.EndDate, cancellationToken);
        var clock = KpiPeriodClock.At(days, current.StartDate, current.EndDate, today);
        var required = KpiSourceMarks.RequiredThrough(days, current.EndDate, today);

        KpiRateInput[] Inputs(EvaluationPeriod month, DateOnly until) => targets[month.Id].DistinctBy(t => t.KpiDefinitionId)
            .Select(t => (Kpi: kpis[t.KpiDefinitionId], t.TargetValue))
            .Where(t => KpiWithdrawal.IsJudgedIn(t.Kpi, month.EndDate, month.EndDate < today))
            .OrderBy(t => weights[month.Id].GetValueOrDefault(t.Kpi.Id)?.DisplayOrder ?? int.MaxValue).ThenBy(t => t.Kpi.Code, StringComparer.Ordinal)
            .Select(t =>
            {
                var actual = KpiBusinessRate.IsVolume(t.Kpi)
                    ? KpiProgressRow.Read(t.Kpi, rowsByKpi[t.Kpi.Id].Where(r => r.Date >= month.StartDate && r.Date <= until).ToList(), cifs,
                        month.Status == PeriodStatus.Closed)
                    : new KpiReading(null, false);
                // As on the sales dashboard: a confirmed source without rows is a real 0 in the month on screen.
                var isZero = !actual.HasRows && month.Id == current.Id && month.StartDate < today && marks.Check(t.Kpi, required, IsFinal(month)).IsProven;
                return new KpiRateInput(t.Kpi, t.TargetValue, isZero && KpiBusinessRate.IsVolume(t.Kpi) ? 0m : actual.Actual,
                    weights[month.Id].GetValueOrDefault(t.Kpi.Id)?.WeightPercent);
            }).ToArray();

        var inputs = Inputs(current, current.EndDate);
        var closedEnd = current.EndDate < today ? current.EndDate : today.AddDays(-1);
        return new UnitDashboardTrendDto(
            months.Select(m => new UnitDashboardTrendPointDto(m.Id, m.Code, m.StartDate,
                Round(KpiBusinessRate.Rate(KpiBusinessRate.Parts(m.Id == current.Id ? inputs : Inputs(m, m.EndDate)))),
                m.Id == current.Id, IsFinal(m), weights[m.Id].Count > 0)).ToArray(),
            Round(KpiBusinessRate.Rate(KpiBusinessRate.Parts(Inputs(current, closedEnd)))),
            Round(clock.ClosedShare * 100m),
            KpiBusinessRate.Parts(inputs).Zip(inputs, (part, input) => new UnitDashboardRatePartDto(
                part.Kpi.Id, part.Kpi.Code, part.Kpi.Name, Round(input.Target), Round(input.Actual), Round(part.Rate), Round(part.Share),
                Round(part.Rate * part.Share / 100m), part.Excluded)).ToArray());
    }

    public async Task<UnitDashboardExportDto> ExportAsync(
        Guid accountId, Guid unitId, string? period, CancellationToken cancellationToken = default)
    {
        // Same queries as the screen, so the file and the dashboard always show the same numbers and scope.
        var dashboard = await GetAsync(accountId, unitId, period, cancellationToken);
        var trend = await GetTrendAsync(accountId, unitId, period, cancellationToken);
        var kpis = dashboard.Kpis.ToDictionary(k => k.KpiId);
        var rank = dashboard.PriorityKpiIds.Select((id, index) => (id, index)).ToDictionary(p => p.id, p => p.index + 1);
        var subtitle = string.Create(CultureInfo.InvariantCulture,
            $"{dashboard.Unit.Name} · {dashboard.Period.Name} · {Format(dashboard.Period.StartDate)} – {Format(dashboard.Period.EndDate)} · " +
            $"Chốt đến {Format(dashboard.ClosedThrough)}, {dashboard.ClosedWorkingDays}/{dashboard.WorkingDays} ngày làm việc · " +
            $"Giao dịch đủ đến {Format(dashboard.Sources[0].CompleteThrough)} · Đánh giá dịch vụ đủ đến {Format(dashboard.Sources[1].CompleteThrough)} · " +
            $"Xuất lúc {time.GetUtcNow():yyyy-MM-dd HH:mm} UTC");

        using var workbook = ExcelExportHelper.CreateWorkbook();
        ExcelExportHelper.WriteTable(workbook.AddWorksheet("KPI"), "KPI của đơn vị", subtitle,
            ["Ưu tiên", "Mã KPI", "KPI", "Đơn vị", "Chỉ tiêu", "Thực đạt", "Tỷ lệ đạt (%)", "Khoảng cách đến ngưỡng", "Thực đạt đến ngày chốt",
                "Kỳ vọng đến ngày chốt", "Bám kế hoạch (%)", "Trạng thái", "Lý do chưa phân loại", "Dự báo cuối kỳ", "Lý do chưa dự báo",
                "Cần đạt/ngày", "Điểm ưu tiên", "Trọng số (%)", "Đã giao cấp dưới", "Chưa phân bổ", "Chờ duyệt (hồ sơ)"],
            dashboard.Kpis.Select(k => new object?[]
            {
                rank.TryGetValue(k.KpiId, out var order) ? order : null, k.Code, k.Name, k.Unit, k.Target, k.Actual, k.AchievementRate, k.Gap,
                k.ClosedActual, k.Expected, k.AdherenceRate, k.Status, k.StatusReason, k.Forecast.Value, k.Forecast.Reason, k.RequiredDailyPace,
                k.PriorityScore, k.Weight, k.AllocatedTarget, k.UnallocatedTarget, k.PendingCount,
            }).ToArray(),
            ["#,##0", null, null, null, "#,##0.##", "#,##0.##", "0.00", "#,##0.##", "#,##0.##", "#,##0.##", "0.00", null, null, "#,##0.##", null,
                "#,##0.##", "0.00", "0.00", "#,##0.##", "#,##0.##", "#,##0"]);
        ExcelExportHelper.WriteTable(workbook.AddWorksheet("Cap duoi"), "Kết quả theo cấp dưới", subtitle,
            ["Mã", "Tên", "Thuộc", "Mã KPI", "KPI", "Đơn vị", "Chỉ tiêu", "Thực đạt", "Tỷ lệ đạt (%)", "Kỳ vọng đến ngày chốt", "Bám kế hoạch (%)",
                "Trạng thái", "Lý do chưa phân loại"],
            dashboard.Children.SelectMany(c => c.Cells.Select(cell => new object?[]
            {
                c.Code, c.Name, c.UnitName, kpis[cell.KpiId].Code, kpis[cell.KpiId].Name, kpis[cell.KpiId].Unit, cell.Target, cell.Actual,
                cell.AchievementRate, cell.Expected, cell.AdherenceRate, cell.Status, cell.StatusReason,
            })).ToArray(),
            [null, null, null, null, null, null, "#,##0.##", "#,##0.##", "0.00", "#,##0.##", "0.00", null, null]);
        ExcelExportHelper.WriteTable(workbook.AddWorksheet("Xu huong"), "Xu hướng 6 tháng", subtitle,
            ["Kỳ", "Từ ngày", "Tỷ lệ kinh doanh (%)", "Ghi chú"],
            trend.Points.Select(t => new object?[] { t.Code, t.StartDate, t.BusinessRate, t.BusinessRate.HasValue ? null : "Chưa có dữ liệu" }).ToArray(),
            [null, "dd/MM/yyyy", "0.00", null]);

        using var stream = new MemoryStream();
        workbook.SaveAs(stream);
        return new UnitDashboardExportDto(stream.ToArray(), $"dashboard-{dashboard.Unit.Code}-{dashboard.Period.Code}.xlsx".ToLowerInvariant());

        static string Format(DateOnly? date) => date?.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture) ?? "—";
    }
}
