using System.ComponentModel.DataAnnotations;

namespace G54.BLL.Common.Models;

public sealed record SubmitBatchRequestDto
{
    [Required]
    public IReadOnlyList<Guid> Ids { get; init; } = [];
}

public sealed record BatchSubmitFailureDto(Guid Id, string? Code, string Message);

public sealed record BatchSubmitResultDto(
    int SucceededCount,
    int FailedCount,
    IReadOnlyList<Guid> SucceededIds,
    IReadOnlyList<BatchSubmitFailureDto> Failed);
