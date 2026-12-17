using G54.BLL.Dtos.Admin;

namespace G54.BLL.Services;

public interface IAdminDashboardService
{
    Task<AdminDashboardDto> GetSummaryAsync(CancellationToken cancellationToken = default);
}
