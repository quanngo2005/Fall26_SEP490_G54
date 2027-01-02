using G54.BLL.Dtos.Customer;

namespace G54.BLL.Services;

/// <summary>Contacts with the caller's own customers (docs/api/CUSTOMER_CARE_CONTRACT.md §4.4-§4.6). Any other customer is a 404.</summary>
public interface ICustomerContactService
{
    Task<CustomerContactDto> RecordAsync(Guid customerId, Guid userId, RecordCustomerContactDto dto, CancellationToken cancellationToken = default);

    Task<CustomerContactDto> UndoAsync(Guid customerId, Guid contactId, Guid userId, CancellationToken cancellationToken = default);

    Task<CustomerNextStepDto> SetNextStepAsync(Guid customerId, Guid userId, SetCustomerNextStepDto dto, CancellationToken cancellationToken = default);
}
