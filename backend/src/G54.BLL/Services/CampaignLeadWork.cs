using G54.BLL.Common.Constants;
using G54.BLL.Common.Exceptions;
using G54.DAL;
using G54.DAL.Entities;
using Microsoft.EntityFrameworkCore;

namespace G54.BLL.Services;

/// <summary>
/// Shared lead-Work helpers (CAMPAIGN_CONTRACT.md §5.6). A lead Work is a Work referenced by
/// <c>campaign_customer.work_id</c>. Used by allocate/reassign (Step 3), contact update (Step 4) and the lock
/// checks on the generic Work endpoints (Step 5).
/// </summary>
internal static class CampaignLeadWork
{
    private const string NoCif = "chưa có CIF";

    /// <summary>
    /// Returns the contact status of the customer that references <paramref name="workId"/> as its lead Work, or
    /// null when <paramref name="workId"/> is not a lead Work. One indexed lookup on <c>uq_campaign_customer_work</c>.
    /// </summary>
    public static async Task<CampaignContactStatus?> LeadStatusAsync(
        IQueryable<CampaignCustomer> customers, Guid workId, CancellationToken cancellationToken)
    {
        return await customers
            .Where(c => c.WorkId == workId)
            .Select(c => (CampaignContactStatus?)c.ContactStatus)
            .FirstOrDefaultAsync(cancellationToken);
    }

    /// <summary>Whether the Work carries something to show for the customer's agreement: a transaction code or a submitted result.</summary>
    public static async Task<bool> HasResultAsync(AppDbContext db, Guid workId, CancellationToken cancellationToken) =>
        await db.WorkTransactions.AnyAsync(t => t.WorkId == workId && t.Reason != WorkTransactionReason.EnteredByMistake, cancellationToken)
        || await db.ResultSubmissions.AnyAsync(s => s.WorkId == workId && s.Status != SubmissionStatus.Withdrawn, cancellationToken);

    /// <summary>Builds a new lead Work for <paramref name="customer"/> at allocation time (CAMPAIGN_CONTRACT.md §5.6).</summary>
    public static Work Build(
        BusinessCampaign campaign,
        WorkType workType,
        CampaignCustomer customer,
        Guid creatorId,
        string code,
        DateOnly today,
        DateTimeOffset now)
    {
        return new Work
        {
            Id = Guid.NewGuid(),
            Code = code,
            Title = $"[Chiến dịch {campaign.Code}] {customer.CustomerName}",
            Description = Description(campaign, customer, workType, null),
            BusinessCampaignId = campaign.Id,
            WorkTypeId = workType.Id,
            AssigneeEmployeeId = customer.AssigneeEmployeeId
                ?? throw new InvalidOperationException("Customer must be assigned before a lead Work can be built."),
            CreatedBy = creatorId,
            CustomerCif = customer.CustomerCif,
            CustomerId = customer.CustomerId,
            CustomerName = customer.CustomerName,
            CustomerPhone = customer.Phone,
            Status = WorkStatus.New,
            Priority = WorkPriority.Medium,
            PlannedStartDate = today,
            PlannedEndDate = null,
            AssignedAt = now,
            CreationSource = WorkCreationSource.Campaign,
            UpdatedAt = now,
        };
    }

    /// <summary>
    /// Gives a customer without a CIF, and its Work, the one it was opened with. Called before the first code is reconciled,
    /// which compares the Work's CIF with the imported transaction. Saved by the caller.
    /// </summary>
    public static async Task AssignCifAsync(
        AppDbContext db, CampaignCustomer customer, Work work, string? requestedCif, CancellationToken cancellationToken)
    {
        var cif = requestedCif?.Trim().ToUpperInvariant();
        if (cif is null or { Length: 0 or > 50 })
        {
            throw new ValidationException("Trường customerCif là bắt buộc, tối đa 50 ký tự, khi nhập mã giao dịch cho khách hàng chưa có CIF.");
        }

        if (await db.CampaignCustomers.AnyAsync(
            c => c.BusinessCampaignId == customer.BusinessCampaignId && c.CustomerCif == cif, cancellationToken))
        {
            throw CifTaken();
        }

        var identities = await CustomerKpiCreditService.ResolveCustomersAsync(db, new() { [cif] = customer.CustomerName }, cancellationToken);
        customer.CustomerId = identities[cif].Id;
        customer.CustomerCif = cif;
        work.CustomerId = customer.CustomerId;
        work.CustomerCif = cif;
        work.Description = work.Description?.Replace($"Mã KH: {NoCif},", $"Mã KH: {cif},", StringComparison.Ordinal);
    }

    public static ConflictException CifTaken() => new(
        ErrorCodes.GetDefaultMessage(ErrorCodes.CampaignCustomerCifTaken), ErrorCodes.CampaignCustomerCifTaken);

    /// <summary>
    /// The lead Work description (CAMPAIGN_CONTRACT.md §5.5): "Nguồn: chiến dịch {code} - {name}. Mã KH: {cif},
    /// Tên KH: {customerName}. Sản phẩm: {workTypeName}." followed by " Ghi chú: {note}" from the customer note or,
    /// when given, <paramref name="closeNote"/> (the note typed when closing). Replaces the former
    /// <c>MyCampaignService.BuildClosedWorkDescription</c>.
    /// </summary>
    public static string Description(BusinessCampaign campaign, CampaignCustomer customer, WorkType workType, string? closeNote)
    {
        var description = $"Nguồn: chiến dịch {campaign.Code} - {campaign.Name}. Mã KH: {customer.CustomerCif ?? NoCif}, Tên KH: {customer.CustomerName}. Sản phẩm: {workType.Name}.";
        var note = closeNote ?? customer.Note;
        return string.IsNullOrWhiteSpace(note) ? description : $"{description} Ghi chú: {note}";
    }
}
