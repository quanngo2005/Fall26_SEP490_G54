using G54.BLL.Dtos.SystemParameter;

namespace G54.BLL.Services;

public interface IRankingSlotQuotaService
{
    Task<RankingSlotQuotasDto> GetAsync(Guid departmentId, Guid? periodId = null, CancellationToken ct = default);

    Task<RankingSlotQuotasDto> UpdateAsync(UpdateRankingSlotQuotasDto request, CancellationToken ct = default);

    Task<RankingSlotQuotasDto> GetBranchQuotaAsync(Guid periodId, Guid? branchId = null, Guid? accountId = null, CancellationToken ct = default);

    Task<RankingSlotQuotasDto> UpdateBranchQuotaAsync(Guid periodId, List<RankingSlotQuotaDto> slots, Guid? branchId = null, Guid? accountId = null, CancellationToken ct = default);
}
