using G54.BLL.Dtos.TargetAllocation;

namespace G54.BLL.Services;

/// <summary>Period detail (year, quarter, month) and mid-year reallocation of a department's sent employee targets.</summary>
public interface IEmployeePeriodService
{
    Task<EmployeePeriodDto> GetAsync(Guid departmentId, int year, string period, Guid userId, CancellationToken cancellationToken);

    Task<EmployeePeriodDto> SaveAsync(SaveEmployeePeriodRequest request, Guid userId, CancellationToken cancellationToken);

    Task<EmployeeTransferDto> GetTransferAsync(Guid departmentId, int year, Guid? fromEmployeeId, int? fromMonth, Guid userId, CancellationToken cancellationToken);

    Task<EmployeeTransferDto> SaveTransferAsync(SaveEmployeeTransferRequest request, Guid userId, CancellationToken cancellationToken);
}
