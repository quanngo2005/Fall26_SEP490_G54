using System.ComponentModel.DataAnnotations;

namespace G54.BLL.Dtos.Work;

public sealed record ConfirmWorkExclusionDto
{
    /// <summary>Why the stopped work does not count against its assignee; at most 500 characters.</summary>
    [Required]
    [StringLength(500, MinimumLength = 1)]
    public string Reason { get; init; } = string.Empty;
}
