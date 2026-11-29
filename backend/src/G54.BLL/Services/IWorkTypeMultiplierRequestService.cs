using G54.BLL.Dtos.WorkType;

namespace G54.BLL.Services;

public interface IWorkTypeMultiplierRequestService
{
    Task<MultiplierRequestDto> CreateAsync(Guid workTypeId, Guid accountId, CreateMultiplierRequestDto dto, CancellationToken ct);
    Task<List<MultiplierRequestDto>> HistoryAsync(Guid workTypeId, Guid accountId, CancellationToken ct);
    Task<List<MultiplierRequestDto>> QueueAsync(string? status, CancellationToken ct);
    Task<MultiplierRequestDto> DecideAsync(Guid workTypeId, Guid requestId, Guid accountId, bool approve, string? reason, CancellationToken ct);
}
