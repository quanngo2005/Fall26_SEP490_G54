using G54.BLL.Dtos.Customer;

namespace G54.BLL.Services;

/// <summary>Reading customers (docs/api/CUSTOMER_CARE_CONTRACT.md §4.1-§4.3, §4.7). A customer outside the caller's scope is a 404.</summary>
public interface ICustomerCareService
{
    Task<CustomerCareListDto> GetMyCustomersAsync(Guid userId, CustomerCareFilterDto filter, CancellationToken cancellationToken = default);
}
