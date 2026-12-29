using G54.BLL.Dtos.Work;

namespace G54.BLL.Services;

/// <summary>Contacts with the customer of a work (docs/api/WORK_CONTRACT.md §3.7).</summary>
public interface IWorkContactService
{
    Task<WorkContactDto> RecordAsync(Guid workId, Guid userId, RecordWorkContactDto dto, CancellationToken cancellationToken = default);

    /// <summary>Takes back the caller's own latest contact, within <see cref="WorkContactService.UndoWindow"/>.</summary>
    Task<WorkContactDto> UndoAsync(Guid workId, Guid contactId, Guid userId, CancellationToken cancellationToken = default);
}
