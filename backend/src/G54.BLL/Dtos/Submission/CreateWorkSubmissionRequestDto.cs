using Microsoft.AspNetCore.Http;

namespace G54.BLL.Dtos.Submission;

public sealed class CreateWorkSubmissionRequestDto
{
    public string? Comment { get; set; }

    public List<SubmissionMetricInputDto>? MetricItems { get; set; }

    public string? MetricItemsJson { get; set; }

    /// <summary>KPI-CALC F2 (P3R-01): business date of the evidenced event (yyyy-MM-dd), not later than the business date. Optional; shown on
    /// the dossier only, since an approval writes no Actual.</summary>
    public DateOnly? EvidenceDate { get; set; }

    /// <summary>KPI-CALC F4 (P3D-04): source transaction code, same code space as Core Banking imports. Requires
    /// <see cref="TransactionAmount"/>.</summary>
    public string? TransactionCode { get; set; }

    /// <summary>KPI-CALC F4 (P3D-05): amount of <see cref="TransactionCode"/>; required with it.</summary>
    public decimal? TransactionAmount { get; set; }

    /// <summary>New codes of the work, saved and reconciled together with the result: all of it is kept or none of it.</summary>
    public List<string>? TransactionCodes { get; set; }

    /// <summary>Required with <see cref="TransactionCodes"/> for a campaign customer that has no CIF yet, ignored otherwise.</summary>
    public string? CustomerCif { get; set; }

    public List<IFormFile>? Files { get; set; }
}

public sealed record SubmissionMetricInputDto(
    Guid KpiDefinitionId,
    decimal Value,
    decimal? Denominator);
