using G54.DAL;
using G54.DAL.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using static G54.UnitTests.KpiCalcPhase3LedgerTests;

namespace G54.UnitTests;

/// <summary>CUSTOMER_CARE_CONTRACT.md §2 and §7: the shared customer, its contacts, and the move of the old data.</summary>
public sealed class CustomerCarePostgresTests : IAsyncLifetime
{
    private const string BeforeCustomerCare = "20261229194216_AddCustomerContact";
    private const string AfterCustomerCare = "20270102024305_AddCustomerCare";
    private const string Phone = "0901234567";
    private static readonly DateTimeOffset Now = new(2027, 1, 5, 3, 0, 0, TimeSpan.Zero);
    private static readonly DateTimeOffset Appointment = new(2027, 1, 6, 2, 0, 0, TimeSpan.Zero);

    private readonly string _database = $"g54_care_{Guid.NewGuid():N}";
    private ServiceProvider? _provider;

    public async Task InitializeAsync()
    {
        if (TestPostgres.AdminConnectionString is not { } admin)
        {
            return;
        }

        await TestPostgres.CreateMigratedDatabaseAsync(_database);
        _provider = new ServiceCollection()
            .AddFixtureDataAccess(new NpgsqlConnectionStringBuilder(admin) { Database = _database, Pooling = false }.ConnectionString, audit: false)
            .BuildServiceProvider();
    }

    public async Task DisposeAsync()
    {
        if (_provider is null)
        {
            return;
        }

        await _provider.DisposeAsync();
        await using var connection = new NpgsqlConnection(TestPostgres.AdminConnectionString);
        await connection.OpenAsync();
        await using var drop = new NpgsqlCommand($"DROP DATABASE IF EXISTS \"{_database}\" WITH (FORCE)", connection);
        await drop.ExecuteNonQueryAsync();
    }

    // §7 steps 1-3 · a lead known by phone only gets a customer, an owner, its contact and its appointment; twice changes nothing.
    [PostgresFact]
    public async Task Migration_MovesPhoneOnlyLeadToItsCustomer_AndCanRunAgain()
    {
        await using var scope = _provider!.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var (work, other) = await SeedAsync(db);
        var lead = await WorkReopenTests.AddLeadAsync(db, work, CampaignContactStatus.AppointmentSet, WorkStatus.InProgress);
        await db.CampaignCustomers.Where(c => c.Id == lead.Id).ExecuteUpdateAsync(s => s
            .SetProperty(c => c.CustomerCif, (string?)null).SetProperty(c => c.Phone, Phone).SetProperty(c => c.AppointmentAt, Appointment));
        await db.Works.Where(w => w.Id == work.Id).ExecuteUpdateAsync(s => s
            .SetProperty(w => w.CustomerCif, (string?)null).SetProperty(w => w.CustomerPhone, Phone));
        await db.Works.Where(w => w.Id == other.Id).ExecuteUpdateAsync(s => s
            .SetProperty(w => w.CustomerCif, "cif-new ").SetProperty(w => w.CustomerName, "Khách 2")
            .SetProperty(w => w.NextStepType, ContactNextStep.CallBack).SetProperty(w => w.NextStepAt, Appointment));
        var contact = new WorkActivity
        {
            Id = Guid.NewGuid(),
            WorkId = work.Id,
            ActorEmployeeId = work.AssigneeEmployeeId,
            Action = "CONTACTED",
            Message = "Gọi điện: đã trao đổi",
            Channel = ContactChannel.Call,
            ContactResult = ContactResult.Talked,
            NextAppointmentAt = Appointment,
            CreatedAt = Now,
        };
        db.Add(contact);
        await db.SaveChangesAsync();
        var updatedAt = await db.Works.Where(w => w.Id == work.Id).Select(w => w.UpdatedAt).SingleAsync();

        var migrator = db.GetService<IMigrator>();
        await migrator.MigrateAsync(BeforeCustomerCare);
        await migrator.MigrateAsync(AfterCustomerCare);
        var customers = await db.Customers.CountAsync();
        await db.Database.ExecuteSqlRawAsync(CustomerCareBackfill.Sql);

        db.ChangeTracker.Clear();
        Assert.Equal(customers, await db.Customers.CountAsync());
        var byPhone = await db.Customers.SingleAsync(c => c.Phone == Phone);
        Assert.Equal((null, "Khách 1", work.AssigneeEmployeeId), (byPhone.Cif, byPhone.FullName, byPhone.OwnerEmployeeId));
        Assert.Equal((CustomerEventStatus.Pending, null), (byPhone.EventStatus, byPhone.CifOpenedOn));
        var movedLead = await db.CampaignCustomers.SingleAsync(c => c.Id == lead.Id);
        Assert.Equal((byPhone.Id, ContactNextStep.Appointment, Appointment), (movedLead.CustomerId, movedLead.NextStepType, movedLead.NextStepAt));
        var linkedWork = await db.Works.SingleAsync(w => w.Id == work.Id);
        Assert.Equal((byPhone.Id, updatedAt), (linkedWork.CustomerId, linkedWork.UpdatedAt));

        var moved = await db.CustomerContacts.Include(c => c.Results).SingleAsync();
        Assert.Equal((contact.Id, byPhone.Id, ContactChannel.Call, Now), (moved.Id, moved.CustomerId, moved.Channel, moved.ContactedAt));
        var result = Assert.Single(moved.Results);
        Assert.Equal((lead.Id, ContactResult.Talked), (result.CampaignCustomerId, result.Result));

        var byCif = await db.Customers.SingleAsync(c => c.Cif == "CIF-NEW");
        Assert.Equal((ContactNextStep.CallBack, Appointment), (byCif.NextStepType, byCif.NextStepAt));
        Assert.Equal(byCif.Id, await db.Works.Where(w => w.Id == other.Id).Select(w => w.CustomerId).SingleAsync());
    }

    // §2.1 · a phone number is unique among the customers without a CIF only; one of the two is required.
    [PostgresFact]
    public async Task Customer_NeedsCifOrPhone_AndPhoneIsUniqueWithoutCif()
    {
        await using var scope = _provider!.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();

        Assert.Null(await AddAsync(db, new Customer { Phone = Phone }));
        Assert.Null(await AddAsync(db, new Customer { Cif = "CIF-A", Phone = Phone }));
        Assert.Null(await AddAsync(db, new Customer { Cif = "CIF-B", Phone = Phone }));
        Assert.Equal("uq_customer_phone_without_cif", await AddAsync(db, new Customer { Phone = Phone }));
        Assert.Equal("ck_customer_cif_or_phone", await AddAsync(db, new Customer { FullName = "Khách" }));
        Assert.Equal("ck_customer_next_step", await AddAsync(db, new Customer { Cif = "CIF-C", NextStepType = ContactNextStep.CallBack }));
    }

    // §7 step 4 · a Work nobody agreed to is closed and hidden after its contact and appointment moved to the customer.
    [PostgresTheory]
    [InlineData(CampaignContactStatus.AppointmentSet, WorkStatus.InProgress)]
    [InlineData(CampaignContactStatus.Lost, WorkStatus.Cancelled)]
    public async Task Cleanup_ClosesTheWorkOfACustomerWhoHasNotAgreed(CampaignContactStatus status, WorkStatus workStatus)
    {
        await using var scope = _provider!.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var (work, _) = await SeedAsync(db);
        var lead = await WorkReopenTests.AddLeadAsync(db, work, status, workStatus);
        if (status == CampaignContactStatus.AppointmentSet)
        {
            await db.Works.Where(w => w.Id == work.Id).ExecuteUpdateAsync(s => s
                .SetProperty(w => w.NextStepType, ContactNextStep.CallBack).SetProperty(w => w.NextStepAt, Appointment));
        }

        await CleanUpAsync(db);
        await CleanUpAsync(db);

        var closed = await db.Works.SingleAsync(w => w.Id == work.Id);
        Assert.Equal((WorkStatus.Cancelled, WorkOutcome.CreatedByMistake, null), (closed.Status, closed.Outcome, closed.NextStepType));
        Assert.Equal(1, await db.WorkActivities.CountAsync(a => a.WorkId == work.Id && a.Message.StartsWith("Đổi cách tạo việc")));
        var kept = await db.CampaignCustomers.SingleAsync(c => c.Id == lead.Id);
        Assert.Equal((null, status), (kept.WorkId, kept.ContactStatus));
        Assert.Equal(status == CampaignContactStatus.AppointmentSet ? ContactNextStep.CallBack : null, kept.NextStepType);
    }

    // §7 step 4 · an agreed Work gets the end of the campaign as its deadline; a code, or an ended campaign, leaves the Work alone.
    [PostgresTheory]
    [InlineData(CampaignContactStatus.Closed, false, BusinessCampaignStatus.Running, true)]
    [InlineData(CampaignContactStatus.Met, true, BusinessCampaignStatus.Running, false)]
    [InlineData(CampaignContactStatus.Met, false, BusinessCampaignStatus.Completed, false)]
    public async Task Cleanup_KeepsTheOtherWorks(
        CampaignContactStatus status, bool hasCode, BusinessCampaignStatus campaignStatus, bool getsDeadline)
    {
        await using var scope = _provider!.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var (work, _) = await SeedAsync(db);
        var lead = await WorkReopenTests.AddLeadAsync(db, work, status, WorkStatus.InProgress);
        await db.Works.Where(w => w.Id == work.Id).ExecuteUpdateAsync(s => s.SetProperty(w => w.PlannedEndDate, (DateOnly?)null));
        await db.BusinessCampaigns.Where(c => c.Id == lead.BusinessCampaignId).ExecuteUpdateAsync(s => s.SetProperty(c => c.Status, campaignStatus));
        if (hasCode)
        {
            db.WorkTransactions.Add(new WorkTransaction { Id = Guid.NewGuid(), WorkId = work.Id, TransactionCode = "TX1", CreatedAt = Now, UpdatedAt = Now });
            await db.SaveChangesAsync();
        }

        await CleanUpAsync(db);

        var kept = await db.Works.SingleAsync(w => w.Id == work.Id);
        Assert.Equal((WorkStatus.InProgress, null), (kept.Status, kept.Outcome));
        Assert.Equal(getsDeadline ? new DateOnly(2027, 3, 31) : null, kept.PlannedEndDate);
        Assert.Equal(work.Id, await db.CampaignCustomers.Where(c => c.Id == lead.Id).Select(c => c.WorkId).SingleAsync());
    }

    private static async Task CleanUpAsync(AppDbContext db)
    {
        await db.Database.ExecuteSqlRawAsync(CustomerCareBackfill.Sql);
        await db.Database.ExecuteSqlRawAsync(LeadWorkCleanup.Sql);
        db.ChangeTracker.Clear();
    }

    // §2.2 · one result per invitation and one for the services in use; an invitation never takes a service result.
    [PostgresFact]
    public async Task ContactResult_IsUniquePerInvitation_AndServiceResultsStayOutsideCampaigns()
    {
        await using var scope = _provider!.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var (work, _) = await SeedAsync(db);
        var lead = await WorkReopenTests.AddLeadAsync(db, work);
        var customer = new Customer { Id = Guid.NewGuid(), Phone = Phone, CreatedAt = Now };
        var contact = new CustomerContact
        {
            Id = Guid.NewGuid(),
            CustomerId = customer.Id,
            EmployeeId = work.AssigneeEmployeeId,
            Channel = ContactChannel.Call,
            ContactedAt = Now,
        };
        db.AddRange(customer, contact);
        await db.SaveChangesAsync();

        Assert.Null(await AddAsync(db, Result(lead.Id, ContactResult.Talked)));
        Assert.Null(await AddAsync(db, Result(null, ContactResult.Complaint)));
        Assert.Equal("uq_customer_contact_result_invitation", await AddAsync(db, Result(null, ContactResult.Talked)));
        Assert.Equal("uq_customer_contact_result_invitation", await AddAsync(db, Result(lead.Id, ContactResult.Lost)));
        Assert.Equal("ck_customer_contact_result_result", await AddAsync(db, Result(lead.Id, ContactResult.Complaint)));

        CustomerContactResult Result(Guid? leadId, string result) => new() { ContactId = contact.Id, CampaignCustomerId = leadId, Result = result };
    }

    /// <summary>The name of the constraint that refused the row, or null when it was saved.</summary>
    private static async Task<string?> AddAsync<T>(AppDbContext db, T row)
        where T : class
    {
        db.ChangeTracker.Clear();
        db.Add(row);
        try
        {
            await db.SaveChangesAsync();
            return null;
        }
        catch (DbUpdateException ex) when (ex.InnerException is PostgresException postgres)
        {
            return postgres.ConstraintName;
        }
    }
}
