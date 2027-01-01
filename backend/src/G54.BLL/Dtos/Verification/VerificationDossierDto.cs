using G54.BLL.Dtos.Work;
using G54.BLL.Dtos.WorkTransaction;

namespace G54.BLL.Dtos.Verification;

public sealed record SubmitterInfoDto(
    Guid EmployeeId,
    string EmployeeCode,
    string FullName,
    string JobPosition,
    string Department);

public sealed record KpiItemDto(
    Guid? KpiDefinitionId,
    string KpiCode,
    string KpiName,
    decimal DeclaredValue,
    string Unit);

public sealed record EvidenceItemDto(
    Guid FileId,
    string FileName,
    long? FileSize,
    string? MimeType,
    string PreviewUrl,
    string? DownloadUrl);

public sealed record ControlStandardDto(
    string Id,
    string Name,
    bool Passed);

/// <summary>The work behind the submission, for reviewers who may not read works.</summary>
public sealed record VerificationWorkDto(
    string Status,
    string? WorkTypeName,
    string? CustomerName,
    string? CustomerCif,
    DateOnly? PlannedEndDate,
    WorkKpiStatusDto? Kpi,
    IReadOnlyList<WorkDetailTransactionDto> Transactions);

public sealed record VerificationDossierDto(
    Guid SubmissionId,
    string SubmissionCode,
    int SubmissionNo,
    Guid WorkId,
    string WorkCode,
    string WorkTitle,
    SubmitterInfoDto Submitter,
    DateTimeOffset SubmittedAt,
    KpiItemDto? KpiItem,
    string? Narrative,
    List<EvidenceItemDto> EvidenceFiles,
    List<ControlStandardDto> ControlStandards,
    string Status,
    VerificationWorkDto Work);
