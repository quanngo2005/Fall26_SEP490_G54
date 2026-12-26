using G54.BLL.Dtos.UnitDashboard;

namespace G54.BLL.Services;

/// <summary>Management dashboard of a department or a branch (docs/api/UNIT_DASHBOARD_CONTRACT.md).</summary>
public interface IUnitDashboardService
{
    /// <param name="unitId">Null for the caller's own unit.</param>
    /// <param name="period">Period code (`2027-01`, `2027-Q1`, `2027-H1`, `2027`); null for the running quarter of a branch or month of a department.</param>
    Task<UnitDashboardDto> GetAsync(Guid accountId, Guid? unitId, string? period, CancellationToken cancellationToken = default);

    Task<UnitDashboardTrendDto> GetTrendAsync(Guid accountId, Guid unitId, string? period, CancellationToken cancellationToken = default);

    Task<UnitDashboardExportDto> ExportAsync(Guid accountId, Guid unitId, string? period, CancellationToken cancellationToken = default);
}
