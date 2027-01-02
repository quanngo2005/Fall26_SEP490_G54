using G54.BLL.Common.Models;
using G54.BLL.Dtos.Customer;
using G54.BLL.Dtos.Work;

namespace G54.BLL.Services;

/// <summary>Reading customers (docs/api/CUSTOMER_CARE_CONTRACT.md §4.1-§4.3, §4.7). A customer outside the caller's scope is a 404.</summary>
public interface ICustomerCareService
{
    Task<CustomerCareListDto> GetMyCustomersAsync(Guid userId, CustomerCareFilterDto filter, CancellationToken cancellationToken = default);

    Task<CustomerDetailDto> GetAsync(Guid customerId, Guid userId, CancellationToken cancellationToken = default);

    Task<PagedResult<CustomerTimelineItemDto>> GetTimelineAsync(
        Guid customerId, Guid userId, int page, int pageSize, CancellationToken cancellationToken = default);

    Task<ServiceHistoryDto> GetServiceHistoryAsync(Guid customerId, Guid userId, CancellationToken cancellationToken = default);

    /// <summary>Only for the caller's own customers, like the contact it prepares.</summary>
    Task<CustomerContactFormDto> GetContactFormAsync(Guid customerId, Guid userId, CancellationToken cancellationToken = default);

    Task<CustomerLookupResultDto> LookupAsync(Guid userId, CustomerLookupDto dto, CancellationToken cancellationToken = default);
}
