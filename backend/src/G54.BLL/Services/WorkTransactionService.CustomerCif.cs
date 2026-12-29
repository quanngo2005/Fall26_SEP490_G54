using G54.BLL.Common.Constants;
using G54.BLL.Common.Exceptions;
using G54.BLL.Dtos.WorkTransaction;
using G54.DAL.Entities;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace G54.BLL.Services;

public sealed partial class WorkTransactionService
{
    private const int MaxCifLength = 50;
    private const int MaxCifReasonLength = 500;

    /// <inheritdoc/>
    public async Task<WorkTransactionsDto> CorrectCustomerCifAsync(
        Guid workId, Guid userId, CorrectCustomerCifRequestDto request, CancellationToken ct = default)
    {
        var cif = request.CustomerCif?.Trim().ToUpperInvariant();
        if (cif is null or { Length: 0 or > MaxCifLength })
        {
            throw new ValidationException($"customerCif is required, at most {MaxCifLength} characters.");
        }

        var reason = request.Reason?.Trim();
        if (reason is null or { Length: 0 or > MaxCifReasonLength })
        {
            throw new ValidationException($"reason is required, at most {MaxCifReasonLength} characters.");
        }

        // Customer row before work row, the order closing a customer takes them in.
        await using var transaction = await RowLock.BeginAsync(
            db, $"SELECT 1 FROM campaign_customer WHERE work_id = {workId} FOR UPDATE", ct);
        if (transaction is not null)
        {
            await db.Database.ExecuteSqlAsync($"SELECT 1 FROM work WHERE id = {workId} FOR UPDATE", ct);
        }

        var work = await LoadOwnWorkAsync(workId, userId, ct);
        var codes = await db.WorkTransactions.Where(t => t.WorkId == workId).OrderBy(t => t.CreatedAt).ToListAsync(ct);
        if (work.CustomerCif is not { } previous
            || work.Status is WorkStatus.Verified or WorkStatus.Done or WorkStatus.Cancelled
            || codes.Any(t => t.Status == WorkTransactionStatus.Matched))
        {
            throw new BusinessRuleException(ErrorCodes.WorkCustomerCifLocked, statusCode: StatusCodes.Status409Conflict);
        }

        if (string.Equals(previous.Trim(), cif, StringComparison.OrdinalIgnoreCase))
        {
            throw new ValidationException("customerCif is the CIF the work already has.");
        }

        var now = time.GetUtcNow();
        var customer = await db.CampaignCustomers.FirstOrDefaultAsync(c => c.WorkId == workId, ct);
        if (customer is not null)
        {
            if (await db.CampaignCustomers.AnyAsync(
                c => c.BusinessCampaignId == customer.BusinessCampaignId && c.Id != customer.Id && c.CustomerCif == cif, ct))
            {
                throw CifOfAnotherCustomer();
            }

            var identities = await CustomerKpiCreditService.ResolveCustomersAsync(db, new() { [cif] = customer.CustomerName }, ct);
            customer.CustomerId = identities[cif].Id;
            customer.CustomerCif = cif;
            customer.UpdatedAt = now;
            customer.UpdatedBy = userId;
            // The description of a lead Work names the CIF (CampaignLeadWork.Description).
            work.Description = work.Description?.Replace($"Mã KH: {previous},", $"Mã KH: {cif},", StringComparison.Ordinal);
        }

        work.CustomerCif = cif;
        work.CustomerId = customer?.CustomerId
            ?? await db.Customers.Where(c => c.Cif == cif).Select(c => (Guid?)c.Id).FirstOrDefaultAsync(ct);
        work.UpdatedAt = now;
        db.WorkActivities.Add(new WorkActivity
        {
            Id = Guid.NewGuid(),
            WorkId = workId,
            ActorEmployeeId = work.AssigneeEmployeeId,
            Action = "CIF_CORRECTED",
            Message = $"Sửa CIF từ {previous} sang {cif}. Lý do: {reason}",
            CreatedAt = now,
        });

        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException ex) when (ex.InnerException is PostgresException { ConstraintName: "uq_campaign_customer_cif" })
        {
            throw CifOfAnotherCustomer();
        }

        // A wrong customer is otherwise final; codes still in review were checked against the old CIF.
        var retried = codes
            .Where(t => t.Status == WorkTransactionStatus.InReview || t.Reason == ReasonCustomerMismatch)
            .ToList();
        var importedByCode = await LoadImportedByCodeAsync(db, retried.Select(t => t.TransactionCode), ct);
        foreach (var item in retried)
        {
            await ReconcileAndSaveAsync(item, work, importedByCode.GetValueOrDefault(NormalizeCode(item.TransactionCode)), ct);
        }

        await CompleteIfAllMatchedAsync(work, ct);
        var result = await ToDtoAsync(work, ct);
        if (transaction is not null)
        {
            await transaction.CommitAsync(ct);
        }

        await NotifyMismatchedAsync([(work, retried)], ct);
        return result;
    }

    private static ConflictException CifOfAnotherCustomer() => new(
        "CIF này đã thuộc khách khác trong cùng chiến dịch. Hãy chuyển trưởng phòng xử lý.", ErrorCodes.CampaignCustomerCifTaken);
}
