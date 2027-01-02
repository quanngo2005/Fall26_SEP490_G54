using G54.BLL.Services;
using G54.DAL;
using G54.DAL.Entities;
using Microsoft.EntityFrameworkCore;

namespace G54.UnitTests;

/// <summary>The shared customer by CIF or phone (docs/api/CUSTOMER_CARE_CONTRACT.md §2.1, §3).</summary>
public sealed class CustomerIdentityTests : IDisposable
{
    private readonly AppDbContext _db = new(new DbContextOptionsBuilder<AppDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);

    public void Dispose() => _db.Dispose();

    [Fact]
    public async Task Resolve_FindsOrCreatesByCifThenByPhone()
    {
        var byPhone = (await CustomerIdentity.ResolveAsync(_db, null, "0901234567", "Khách A", default))!;
        var byCif = (await CustomerIdentity.ResolveAsync(_db, " cif-1 ", "0901234567", "Khách B", default))!;

        Assert.Equal((null, "0901234567"), (byPhone.Cif, byPhone.Phone));
        Assert.Equal(("CIF-1", "0901234567", "Khách B"), (byCif.Cif, byCif.Phone, byCif.FullName));
        Assert.Same(byPhone, await CustomerIdentity.ResolveAsync(_db, null, "0901234567", null, default));
        Assert.Null(await CustomerIdentity.ResolveAsync(_db, null, null, "Khách C", default));
        Assert.Equal(2, await _db.Customers.CountAsync());
    }

    [Fact]
    public async Task AssignCif_KeepsTheCustomer_OrMovesEverythingToTheOneWhoHasTheCif()
    {
        var owner = Guid.NewGuid();
        var first = new Customer { Id = Guid.NewGuid(), Phone = "0901", OwnerEmployeeId = owner };
        var second = new Customer { Id = Guid.NewGuid(), Phone = "0902", OwnerEmployeeId = owner };
        var contact = new CustomerContact { Id = Guid.NewGuid(), CustomerId = second.Id, EmployeeId = owner };
        _db.AddRange(first, second, contact);
        await _db.SaveChangesAsync();

        Assert.Same(first, await CustomerIdentity.AssignCifAsync(_db, first.Id, "CIF-1", null, default));
        await _db.SaveChangesAsync();
        Assert.Same(first, await CustomerIdentity.AssignCifAsync(_db, second.Id, "CIF-1", null, default));

        Assert.Equal("CIF-1", first.Cif);
        Assert.Equal(first.Id, contact.CustomerId);
        Assert.Null(second.OwnerEmployeeId);
    }

    [Fact]
    public async Task EnsureOwner_OnlyReplacesNobodyOrSomeoneWhoLeft()
    {
        Employee NewEmployee(EmployeeStatus status) => new() { Id = Guid.NewGuid(), EmployeeCode = "NV", FullName = "NV", Email = "nv@g54.test", Status = status };
        var (here, left) = (NewEmployee(EmployeeStatus.Active), NewEmployee(EmployeeStatus.Inactive));
        var customers = new[] { here.Id, left.Id, (Guid?)null }.Select(o => new Customer { Id = Guid.NewGuid(), OwnerEmployeeId = o }).ToList();
        _db.AddRange(here, left);
        _db.AddRange(customers);
        await _db.SaveChangesAsync();
        var next = Guid.NewGuid();

        await CustomerIdentity.EnsureOwnerAsync(_db, customers.ToDictionary(c => c.Id, _ => next), default);

        Assert.Equal([here.Id, next, next], customers.Select(c => c.OwnerEmployeeId!.Value));
    }
}
