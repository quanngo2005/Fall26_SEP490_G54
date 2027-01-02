using G54.DAL;
using G54.DAL.Entities;
using Microsoft.EntityFrameworkCore;

namespace G54.BLL.Services;

/// <summary>The shared customer behind a campaign customer or a Work, known by CIF or else by phone (CUSTOMER_CARE_CONTRACT.md §2.1).</summary>
internal static class CustomerIdentity
{
    /// <summary>Finds or creates the customer; null when neither a CIF nor a phone is given.</summary>
    public static async Task<Customer?> ResolveAsync(
        AppDbContext db, string? cif, string? phone, string? name, CancellationToken cancellationToken)
    {
        var key = cif?.Trim().ToUpperInvariant() ?? phone;
        if (key is null)
        {
            return null;
        }

        var names = new Dictionary<string, string?> { [key] = name };
        var found = cif is null
            ? await CustomerKpiCreditService.ResolvePhonesAsync(db, names, cancellationToken)
            : await CustomerKpiCreditService.ResolveCustomersAsync(db, names, cancellationToken);
        found[key].Phone ??= phone;
        return found[key];
    }

    /// <summary>
    /// The customer once the CIF is known. One known by phone so far gets the CIF; when another customer already has it, the
    /// contacts, invitations and Works move to that customer. Saved by the caller.
    /// </summary>
    public static async Task<Customer> AssignCifAsync(
        AppDbContext db, Guid? currentId, string cif, string? name, CancellationToken cancellationToken)
    {
        var current = await db.Customers.FirstOrDefaultAsync(c => c.Id == currentId && c.Cif == null, cancellationToken);
        if (current is null)
        {
            return (await ResolveAsync(db, cif, null, name, cancellationToken))!;
        }

        if (await db.Customers.FirstOrDefaultAsync(c => c.Cif == cif, cancellationToken) is not { } known)
        {
            current.Cif = cif;
            return current;
        }

        (await db.CustomerContacts.Where(c => c.CustomerId == current.Id).ToListAsync(cancellationToken)).ForEach(c => c.CustomerId = known.Id);
        (await db.CampaignCustomers.Where(l => l.CustomerId == current.Id).ToListAsync(cancellationToken)).ForEach(l => l.CustomerId = known.Id);
        (await db.Works.Where(w => w.CustomerId == current.Id).ToListAsync(cancellationToken)).ForEach(w => w.CustomerId = known.Id);
        known.OwnerEmployeeId ??= current.OwnerEmployeeId;
        current.OwnerEmployeeId = null;
        return known;
    }

    /// <summary>§3: the first employee to hold the customer looks after them, or the next one when that employee has left.</summary>
    public static async Task EnsureOwnerAsync(
        AppDbContext db, IReadOnlyDictionary<Guid, Guid> employeeByCustomer, CancellationToken cancellationToken)
    {
        var ids = employeeByCustomer.Keys.ToList();
        var customers = await db.Customers
            .Where(c => ids.Contains(c.Id) && (c.OwnerEmployeeId == null || c.OwnerEmployee!.Status != EmployeeStatus.Active))
            .ToListAsync(cancellationToken);
        customers.ForEach(c => c.OwnerEmployeeId = employeeByCustomer[c.Id]);
    }
}
