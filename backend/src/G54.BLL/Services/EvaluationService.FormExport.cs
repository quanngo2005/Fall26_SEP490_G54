using System.Globalization;
using ClosedXML.Excel;
using G54.BLL.Dtos.Evaluation;

namespace G54.BLL.Services;

/// <summary>
/// Employee Evaluation Form Excel export (`GET /evaluations/form/export`).
/// </summary>
public sealed partial class EvaluationService
{
    public async Task<EvaluationFormExportDto> ExportEvaluationFormAsync(
        Guid employeeId,
        Guid periodId,
        Guid currentUserId,
        Guid? comparePeriodId = null,
        CancellationToken cancellationToken = default)
    {
        var form = await GetEvaluationFormAsync(employeeId, periodId, currentUserId, comparePeriodId, cancellationToken);
        var generatedAt = timeProvider.GetUtcNow();
        var subtitle = BuildFormExportSubtitle(form, generatedAt);

        using var workbook = G54.BLL.Common.Export.ExcelExportHelper.CreateWorkbook();

        WriteFormCriteriaSheet(workbook.AddWorksheet("Tieu chi & KPI"), form, subtitle);
        WriteFormRiskSheet(workbook.AddWorksheet("Su kien rui ro"), form, subtitle);

        using var stream = new MemoryStream();
        workbook.SaveAs(stream);

        return new EvaluationFormExportDto(
            stream.ToArray(),
            $"danh-gia-nhan-vien-{SanitizeFileNameSegment(form.Employee.EmployeeCode)}-{SanitizeFileNameSegment(form.Period.Code)}.xlsx");
    }

    private static void WriteFormCriteriaSheet(
        IXLWorksheet sheet,
        EvaluationFormDto form,
        string subtitle)
    {
        var rows = new List<object?[]>();

        foreach (var group in form.CriteriaGroups)
        {
            if (group.IsQualitative || group.KpiItems.Count == 0)
            {
                rows.Add([
                    group.GroupName,
                    group.WeightPercent,
                    group.GroupScore,
                    group.IsQualitative ? "Định tính" : "Định lượng",
                    null,
                    group.IsQualitative ? "Nhóm tiêu chí định tính" : null,
                    null,
                    null,
                    null,
                    group.QualitativeScore,
                    null,
                    group.GroupScore,
                    group.QualitativeNotes,
                ]);
                continue;
            }

            foreach (var kpi in group.KpiItems)
            {
                rows.Add([
                    group.GroupName,
                    group.WeightPercent,
                    group.GroupScore,
                    "Định lượng",
                    kpi.KpiCode,
                    kpi.KpiName,
                    kpi.Unit,
                    kpi.WeightPercent,
                    kpi.TargetValue,
                    kpi.ActualValue,
                    kpi.AchievementPercent,
                    kpi.ComponentScore,
                    group.QualitativeNotes,
                ]);
            }
        }

        WriteExportTable(
            sheet,
            "CHI TIẾT NHÓM TIÊU CHÍ & KPI",
            subtitle,
            [
                "Nhóm tiêu chí",
                "Trọng số nhóm (%)",
                "Điểm nhóm",
                "Loại nhóm",
                "Mã KPI",
                "Tên chỉ tiêu",
                "Đơn vị",
                "Tỷ trọng KPI (%)",
                "Mục tiêu",
                "Thực đạt / Điểm nhập",
                "% Đạt",
                "Điểm quy đổi",
                "Ghi chú",
            ],
            rows.ToArray(),
            [
                null,
                "0.##",
                "0.##",
                null,
                null,
                null,
                null,
                "0.##",
                "#,##0.##",
                "#,##0.##",
                "[>=100][Color10]0.##\"%\";[Red]0.##\"%\"",
                "0.##",
                null,
            ],
            maxColumnWidth: 52);
    }

    private static void WriteFormRiskSheet(
        IXLWorksheet sheet,
        EvaluationFormDto form,
        string subtitle)
    {
        var rows = form.RiskEvents
            .Select(risk => new object?[]
            {
                risk.Code,
                risk.EventType,
                risk.Description,
                risk.Severity,
                risk.PenaltyPoints,
                risk.OccurredAt.ToString("dd/MM/yyyy HH:mm", CultureInfo.InvariantCulture),
            })
            .ToArray();

        WriteExportTable(
            sheet,
            "SỰ KIỆN RỦI RO & ĐIỂM TRỪ TRONG KỲ",
            subtitle,
            [
                "Mã sự kiện",
                "Loại sự kiện",
                "Mô tả",
                "Mức độ",
                "Điểm trừ",
                "Thời gian ghi nhận",
            ],
            rows,
            [
                null,
                null,
                null,
                null,
                "[Red]-0.##;0.##",
                null,
            ],
            maxColumnWidth: 52);

        for (var i = 0; i < rows.Length; i++)
        {
            var severityCell = sheet.Cell(ExportHeaderRow + 1 + i, 4);
            if (severityCell.GetString().Length > 0)
            {
                StyleBadge(severityCell, RiskSeverityTone(severityCell.GetString()));
            }
        }
    }

    private static string BuildFormExportSubtitle(EvaluationFormDto form, DateTimeOffset generatedAt)
    {
        var scoreText = form.Summary.TotalScore.HasValue
            ? $" · Điểm PE: {form.Summary.TotalScore.Value:0.##}"
            : string.Empty;
        var penaltyText = form.Summary.TotalRiskPenalty > 0m
            ? $" · Trừ rủi ro: -{form.Summary.TotalRiskPenalty:0.##}"
            : string.Empty;
        var statusLabel = FormatEvaluationStatusLabel(form.CurrentEvaluation.Status);
        return $"{form.Employee.EmployeeCode} · {form.Employee.FullName} · {form.Employee.DepartmentName} · Kỳ: {form.Period.Code} ({form.Period.Name}) · Trạng thái: {statusLabel}{scoreText}{penaltyText} · Xuất ngày {generatedAt:dd/MM/yyyy}";
    }

    private static string SanitizeFileNameSegment(string value)
    {
        var invalidChars = Path.GetInvalidFileNameChars();
        return string.Concat(value.Select(ch => invalidChars.Contains(ch) ? '-' : ch));
    }

    private static string FormatEvaluationStatusLabel(string status) => status switch
    {
        "DRAFT" => "Nháp",
        "DISPUTED" => "Đang khiếu nại",
        "CALCULATED" => "Đã chốt số",
        "SUBMITTED" => "Đã nộp BM",
        "FINAL" => "Đã chốt",
        _ => status,
    };

    private static (string Fill, string Font) RiskSeverityTone(string severity) => severity switch
    {
        "CRITICAL" or "HIGH" => ExportBadTone,
        "MEDIUM" => ExportWarnTone,
        _ => ExportInfoTone,
    };
}
