using System;
using System.Threading;
using System.Threading.Tasks;
using G54.BLL.Dtos.Dashboard;

namespace G54.BLL.Services;

/// <summary>
/// Service powering the Personal / Home Dashboard (SCR-HOME-01).
/// Provides operational KPI progress card metrics for employee roles.
/// Contract: docs/api/MY_DASHBOARD_PROGRESS_CARD_CONTRACT.md.
/// </summary>
public interface IMyDashboardService
{
    Task<MyProgressCardDto> GetMyProgressCardAsync(
        Guid accountId,
        MyProgressCardQueryDto query,
        CancellationToken cancellationToken = default);

    Task<MySalesDashboardDto> GetSalesAsync(
        Guid accountId, Guid? periodId, CancellationToken cancellationToken = default);

    Task<MySalesExportDto> ExportSalesAsync(
        Guid accountId, Guid? periodId, CancellationToken cancellationToken = default);

    Task<MySalesKpiDetailDto> GetSalesKpiAsync(
        Guid accountId, Guid? periodId, Guid kpiId, CancellationToken cancellationToken = default);
}

