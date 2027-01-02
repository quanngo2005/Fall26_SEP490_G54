using G54.BLL.Common;
using G54.BLL.Common.Constants;
using G54.BLL.Common.Exceptions;
using G54.BLL.Dtos.CampaignCustomer;
using G54.BLL.Services;
using G54.DAL;
using G54.DAL.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Xunit;

namespace G54.UnitTests;

public sealed class CampaignCustomerServiceTests
{
    private static AppDbContext CreateInMemoryDbContext()
    {
        var options = new DbContextOptionsBuilder<AppDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .Options;
        return new AppDbContext(options);
    }

    private sealed record Fixture(
        AppDbContext Db,
        CampaignCustomerService Service,
        BusinessCampaign Campaign,
        Employee Emp1,
        Employee Emp2,
        WorkType WorkType,
        Guid ManagerAccountId);

    private static async Task<Fixture> CreateAsync(
        BusinessCampaignStatus campaignStatus = BusinessCampaignStatus.Running,
        bool withParticipants = true)
    {
        var db = CreateInMemoryDbContext();

        var objective = new BusinessObjective
        {
            Id = Guid.NewGuid(),
            Code = "OBJ-CC-01",
            Name = "Mục tiêu thử nghiệm",
            StartDate = new DateOnly(2026, 1, 1),
            EndDate = new DateOnly(2026, 12, 31),
            Status = BusinessObjectiveStatus.Active,
            UpdatedAt = DateTimeOffset.UtcNow,
        };

        var dept = new Department { Id = Guid.NewGuid(), Code = "DEPT-CC", Name = "Phòng thử nghiệm", UpdatedAt = DateTimeOffset.UtcNow };
        var pos = new JobPosition { Id = Guid.NewGuid(), Code = "POS-CC", Title = "Chuyên viên", Status = RecordStatus.Active, UpdatedAt = DateTimeOffset.UtcNow };

        var emp1 = new Employee
        {
            Id = Guid.NewGuid(),
            EmployeeCode = "NV-CC-01",
            FullName = "Nguyễn Văn A",
            Email = "a@g54.test",
            DepartmentId = dept.Id,
            JobPositionId = pos.Id,
            Status = EmployeeStatus.Active,
            UpdatedAt = DateTimeOffset.UtcNow,
        };
        var emp2 = new Employee
        {
            Id = Guid.NewGuid(),
            EmployeeCode = "NV-CC-02",
            FullName = "Trần Thị B",
            Email = "b@g54.test",
            DepartmentId = dept.Id,
            JobPositionId = pos.Id,
            Status = EmployeeStatus.Active,
            UpdatedAt = DateTimeOffset.UtcNow,
        };
        var inactiveEmp = new Employee
        {
            Id = Guid.NewGuid(),
            EmployeeCode = "NV-CC-03",
            FullName = "Lê Văn C",
            Email = "c@g54.test",
            DepartmentId = dept.Id,
            JobPositionId = pos.Id,
            Status = EmployeeStatus.Inactive,
            UpdatedAt = DateTimeOffset.UtcNow,
        };

        // The JWT subject is an account id, so the acting manager is resolved through its account.
        var manager = new Employee
        {
            Id = Guid.NewGuid(),
            EmployeeCode = "NV-CC-QL",
            FullName = "Phạm Quản Lý",
            Email = "ql@g54.test",
            DepartmentId = dept.Id,
            JobPositionId = pos.Id,
            Status = EmployeeStatus.Active,
            UpdatedAt = DateTimeOffset.UtcNow,
        };
        var managerAccount = new Account
        {
            Id = Guid.NewGuid(),
            EmployeeId = manager.Id,
            Username = "ql@g54.test",
            PasswordHash = "x",
            UpdatedAt = DateTimeOffset.UtcNow,
        };

        var workType = new WorkType { Id = Guid.NewGuid(), Code = "WT-CC", Name = "Tiết kiệm", Status = RecordStatus.Active, UpdatedAt = DateTimeOffset.UtcNow };

        var campaign = new BusinessCampaign
        {
            Id = Guid.NewGuid(),
            BusinessObjectiveId = objective.Id,
            Code = "CMP-CC-01",
            Name = "Chiến dịch khách hàng",
            StartDate = new DateOnly(2026, 1, 1),
            EndDate = new DateOnly(2026, 6, 30),
            Status = campaignStatus,
            UpdatedAt = DateTimeOffset.UtcNow,
        };

        db.Departments.Add(dept);
        db.JobPositions.Add(pos);
        db.Employees.AddRange(emp1, emp2, inactiveEmp, manager);
        db.Accounts.Add(managerAccount);
        db.WorkTypes.Add(workType);
        db.BusinessObjectives.Add(objective);
        db.BusinessCampaigns.Add(campaign);
        db.CampaignWorkTypes.Add(new CampaignWorkType
        {
            Id = Guid.NewGuid(),
            BusinessCampaignId = campaign.Id,
            WorkTypeId = workType.Id,
            UpdatedAt = DateTimeOffset.UtcNow,
        });

        if (withParticipants)
        {
            db.Participants.AddRange(
                new Participant { Id = Guid.NewGuid(), BusinessCampaignId = campaign.Id, EmployeeId = emp1.Id, UpdatedAt = DateTimeOffset.UtcNow },
                new Participant { Id = Guid.NewGuid(), BusinessCampaignId = campaign.Id, EmployeeId = emp2.Id, UpdatedAt = DateTimeOffset.UtcNow },
                new Participant { Id = Guid.NewGuid(), BusinessCampaignId = campaign.Id, EmployeeId = inactiveEmp.Id, UpdatedAt = DateTimeOffset.UtcNow });
        }

        await db.SaveChangesAsync();

        return new Fixture(db, new CampaignCustomerService(db, CampaignTestAccess.All(db), TimeProvider.System, Options.Create(new SystemParametersOptions())), campaign, emp1, emp2, workType, managerAccount.Id);
    }

    private static CampaignCustomer NewCustomer(Guid campaignId, string cif, string name = "Khách hàng", Guid? assigneeId = null) => new()
    {
        Id = Guid.NewGuid(),
        BusinessCampaignId = campaignId,
        CustomerCif = cif,
        CustomerName = name,
        ContactStatus = CampaignContactStatus.NotContacted,
        AssigneeEmployeeId = assigneeId,
        UpdatedAt = DateTimeOffset.UtcNow,
    };

    // ---- ListAsync -----------------------------------------------------------------------------------------

    [Fact]
    public async Task ListAsync_UnknownCampaign_ThrowsNotFound()
    {
        var f = await CreateAsync();
        await Assert.ThrowsAsync<NotFoundException>(() => f.Service.ListAsync(Guid.NewGuid(), null, null, null, false, 1, 20, f.ManagerAccountId));
    }

    [Fact]
    public async Task ListAsync_FiltersByStatusAssigneeAndUnassigned_AndPages()
    {
        // Search uses PostgreSQL ILike (EF.Functions.ILike), which the InMemory provider cannot translate, so it
        // is not covered here; same convention as EmployeeServiceTests (covered against a real database instead).
        var f = await CreateAsync();
        var c1 = NewCustomer(f.Campaign.Id, "CUST-001", "Nguyễn An", f.Emp1.Id);
        c1.ContactStatus = CampaignContactStatus.Called;
        c1.CallAnswered = true;
        var c2 = NewCustomer(f.Campaign.Id, "CUST-002", "Trần Bình", f.Emp2.Id);
        c2.ContactStatus = CampaignContactStatus.Closed;
        c2.ClosedWorkTypeId = f.WorkType.Id;
        var c3 = NewCustomer(f.Campaign.Id, "CUST-003", "Phạm Cường"); // unassigned
        var c4 = NewCustomer(f.Campaign.Id, "CUST-004", "Lê Dũng", f.Emp2.Id);
        c4.ContactStatus = CampaignContactStatus.Lost;
        c4.LostReason = "UNREACHABLE";
        f.Db.CampaignCustomers.AddRange(c1, c2, c3, c4);
        await f.Db.SaveChangesAsync();

        // status
        var byStatus = await f.Service.ListAsync(f.Campaign.Id, null, "CLOSED", null, false, 1, 20, f.ManagerAccountId);
        Assert.Equal(1, byStatus.Page.TotalCount);
        Assert.Equal("CUST-002", byStatus.Page.Items[0].CustomerCif);

        // assignee
        var byAssignee = await f.Service.ListAsync(f.Campaign.Id, null, null, f.Emp1.Id, false, 1, 20, f.ManagerAccountId);
        Assert.Equal(1, byAssignee.Page.TotalCount);

        // unassigned only
        var unassigned = await f.Service.ListAsync(f.Campaign.Id, null, null, null, true, 1, 20, f.ManagerAccountId);
        Assert.Equal(1, unassigned.Page.TotalCount);
        Assert.Equal("CUST-003", unassigned.Page.Items[0].CustomerCif);

        // paging
        var page1 = await f.Service.ListAsync(f.Campaign.Id, null, null, null, false, 1, 2, f.ManagerAccountId);
        Assert.Equal(4, page1.Page.TotalCount);
        Assert.Equal(2, page1.Page.Items.Count);

        // summary: computed over the whole campaign, not the filtered page
        var summary = unassigned.Summary;
        Assert.Equal(4, summary.Total);
        Assert.Equal(1, summary.Unassigned);
        Assert.Equal(1, summary.ByStatus.Single(s => s.Status == "CLOSED").Count);
        Assert.Equal(1, summary.ByStatus.Single(s => s.Status == "CALLED").Count);
        Assert.Equal(1, summary.ByStatus.Single(s => s.Status == "LOST").Count);
        Assert.Equal(
            [("REFUSED", 0), ("UNREACHABLE", 1), ("NOT_ELIGIBLE", 0), ("ALREADY_HAS_PRODUCT", 0), ("OTHER", 0)],
            summary.ByLostReason.Select(r => (r.Status, r.Count)));
        var emp2Summary = summary.ByAssignee.Single(a => a.EmployeeId == f.Emp2.Id);
        Assert.Equal(2, emp2Summary.Assigned);
        Assert.Equal(2, emp2Summary.Handled);
        Assert.Equal(1, emp2Summary.Closed);
    }

    // ---- AllocateAsync --------------------------------------------------------------------------------------

    [Fact]
    public async Task AllocateAsync_RoundRobin_AssignsOnlyUnassignedInCifOrder()
    {
        var f = await CreateAsync();
        var c1 = NewCustomer(f.Campaign.Id, "CUST-003");
        var c2 = NewCustomer(f.Campaign.Id, "CUST-001");
        var c3 = NewCustomer(f.Campaign.Id, "CUST-002", assigneeId: f.Emp1.Id); // already assigned
        f.Db.CampaignCustomers.AddRange(c1, c2, c3);
        await f.Db.SaveChangesAsync();

        var result = await f.Service.AllocateAsync(f.Campaign.Id, "ROUND_ROBIN", null, f.ManagerAccountId);

        Assert.Equal(2, result.AssignedCount);
        Assert.Equal(1, result.ByEmployee.Single(e => e.EmployeeId == f.Emp1.Id).Count);
        Assert.Equal(1, result.ByEmployee.Single(e => e.EmployeeId == f.Emp2.Id).Count);

        var reloaded = await f.Db.CampaignCustomers.OrderBy(c => c.CustomerCif).ToListAsync();
        // CIF order: CUST-001, CUST-002 (already assigned), CUST-003 -> unassigned in CIF order are CUST-001 then CUST-003
        Assert.Equal(f.Emp1.Id, reloaded.First(c => c.CustomerCif == "CUST-001").AssigneeEmployeeId);
        Assert.Equal(f.Emp2.Id, reloaded.First(c => c.CustomerCif == "CUST-003").AssigneeEmployeeId);
        Assert.Equal(f.Emp1.Id, reloaded.First(c => c.CustomerCif == "CUST-002").AssigneeEmployeeId); // untouched
        Assert.All(reloaded.Where(c => c.CustomerCif != "CUST-002"), c => Assert.NotNull(c.AssignedAt));
    }

    [Fact]
    public async Task AllocateAsync_EqualSplit_GivesRemainderToFirstParticipants()
    {
        var f = await CreateAsync();
        for (var i = 0; i < 5; i++)
        {
            f.Db.CampaignCustomers.Add(NewCustomer(f.Campaign.Id, $"CUST-{i:D3}"));
        }
        await f.Db.SaveChangesAsync();

        var result = await f.Service.AllocateAsync(f.Campaign.Id, "EQUAL_SPLIT", null, f.ManagerAccountId);

        Assert.Equal(5, result.AssignedCount);
        // 5 split over 2 active participants -> 3/2, remainder to the first (emp1, ordered by EmployeeCode)
        Assert.Equal(3, result.ByEmployee.Single(e => e.EmployeeId == f.Emp1.Id).Count);
        Assert.Equal(2, result.ByEmployee.Single(e => e.EmployeeId == f.Emp2.Id).Count);
    }

    [Fact]
    public async Task AllocateAsync_LoadBalancing_PrefersParticipantWithFewerOpenCustomers()
    {
        var f = await CreateAsync();
        // emp1 already has 2 open customers, emp2 only finished ones -> next pick should go to emp2 first
        var finished = Enumerable.Range(1, 4).Select(n => NewCustomer(f.Campaign.Id, $"CUST-FINAL-{n}", assigneeId: f.Emp2.Id)).ToList();
        finished.ForEach(c => c.ContactStatus = c.CustomerCif == "CUST-FINAL-1" ? CampaignContactStatus.Closed : CampaignContactStatus.Lost);
        f.Db.CampaignCustomers.AddRange(finished);
        f.Db.CampaignCustomers.AddRange(
            NewCustomer(f.Campaign.Id, "CUST-OLD-1", assigneeId: f.Emp1.Id),
            NewCustomer(f.Campaign.Id, "CUST-OLD-2", assigneeId: f.Emp1.Id),
            NewCustomer(f.Campaign.Id, "CUST-NEW-1"));
        await f.Db.SaveChangesAsync();

        var result = await f.Service.AllocateAsync(f.Campaign.Id, "LOAD_BALANCING", null, f.ManagerAccountId);

        Assert.Equal(1, result.AssignedCount);
        Assert.Equal(f.Emp2.Id, result.ByEmployee.Single().EmployeeId);
    }

    [Fact]
    public async Task AllocateAsync_LoadBalancing_CountsEveryRunningCampaignAndCustomersPickedByHand()
    {
        var f = await CreateAsync();
        BusinessCampaign Other(string code, BusinessCampaignStatus status) => new()
        {
            Id = Guid.NewGuid(),
            BusinessObjectiveId = f.Campaign.BusinessObjectiveId,
            Code = code,
            Name = code,
            StartDate = f.Campaign.StartDate,
            EndDate = f.Campaign.EndDate,
            Status = status,
            UpdatedAt = DateTimeOffset.UtcNow,
        };
        var running = Other("CMP-RUN", BusinessCampaignStatus.Running);
        var ended = Other("CMP-END", BusinessCampaignStatus.Completed);
        f.Db.BusinessCampaigns.AddRange(running, ended);
        f.Db.CampaignCustomers.AddRange(
            NewCustomer(running.Id, "CUST-R1", assigneeId: f.Emp1.Id),
            NewCustomer(running.Id, "CUST-R2", assigneeId: f.Emp1.Id),
            NewCustomer(running.Id, "CUST-R3", assigneeId: f.Emp1.Id),
            NewCustomer(ended.Id, "CUST-E1", assigneeId: f.Emp2.Id));
        var customers = Enumerable.Range(1, 4).Select(n => NewCustomer(f.Campaign.Id, $"CUST-{n}")).ToList();
        f.Db.CampaignCustomers.AddRange(customers);
        await f.Db.SaveChangesAsync();

        var receivers = await f.Service.ListReceiversAsync(f.Campaign.Id, f.ManagerAccountId);
        Assert.Equal([(f.Emp1.Id, 3, true), (f.Emp2.Id, 0, true)], receivers.Where(r => r.CanReceive).Select(r => (r.EmployeeId, r.Inviting, r.CanReceive)));
        Assert.Single(receivers, r => !r.CanReceive);

        // 3 and 0 held; one picked by hand for emp2, so the two others also go to emp2; the fourth is left out.
        var result = await f.Service.AllocateAsync(
            f.Campaign.Id,
            "LOAD_BALANCING",
            null,
            f.ManagerAccountId,
            customers.Take(3).Select(c => c.Id).ToList(),
            [new CampaignCustomerAssignmentDto(customers[2].Id, f.Emp2.Id)]);

        Assert.Equal((f.Emp2.Id, 3), (Assert.Single(result.ByEmployee).EmployeeId, result.AssignedCount));
        Assert.Null((await f.Db.CampaignCustomers.AsNoTracking().SingleAsync(c => c.Id == customers[3].Id)).AssigneeEmployeeId);
    }

    [Fact]
    public async Task AllocateAsync_ChosenCustomers_AreCheckedBeforeAnythingIsSaved()
    {
        var f = await CreateAsync();
        var free = NewCustomer(f.Campaign.Id, "CUST-1");
        var taken = NewCustomer(f.Campaign.Id, "CUST-2", assigneeId: f.Emp1.Id);
        f.Db.CampaignCustomers.AddRange(free, taken);
        await f.Db.SaveChangesAsync();
        Task<AllocateCampaignCustomersResultDto> AllocateAsync(Guid[]? ids, params CampaignCustomerAssignmentDto[] picks) =>
            f.Service.AllocateAsync(f.Campaign.Id, null, null, f.ManagerAccountId, ids, picks);

        var conflict = await Assert.ThrowsAsync<BusinessRuleException>(() => AllocateAsync([free.Id, taken.Id]));
        Assert.Equal((ErrorCodes.CampaignCustomerAlreadyAssigned, 409), (conflict.ErrorCode, conflict.StatusCode));
        await Assert.ThrowsAsync<NotFoundException>(() => AllocateAsync([free.Id, Guid.NewGuid()]));
        var stranger = await Assert.ThrowsAsync<BusinessRuleException>(() => AllocateAsync(null, new CampaignCustomerAssignmentDto(free.Id, Guid.NewGuid())));
        Assert.Equal(ErrorCodes.EmployeeNotParticipant, stranger.ErrorCode);
        await Assert.ThrowsAsync<ValidationException>(() => AllocateAsync([taken.Id], new CampaignCustomerAssignmentDto(free.Id, f.Emp1.Id)));
        await Assert.ThrowsAsync<ValidationException>(
            () => AllocateAsync(null, new CampaignCustomerAssignmentDto(free.Id, f.Emp1.Id), new CampaignCustomerAssignmentDto(free.Id, f.Emp2.Id)));
        Assert.Null((await f.Db.CampaignCustomers.AsNoTracking().SingleAsync(c => c.Id == free.Id)).AssigneeEmployeeId);
    }

    [Fact]
    public async Task AllocateAsync_EmployeeIdsSubset_RestrictsParticipants()
    {
        var f = await CreateAsync();
        f.Db.CampaignCustomers.AddRange(
            NewCustomer(f.Campaign.Id, "CUST-001"),
            NewCustomer(f.Campaign.Id, "CUST-002"));
        await f.Db.SaveChangesAsync();

        var result = await f.Service.AllocateAsync(f.Campaign.Id, "ROUND_ROBIN", [f.Emp2.Id], f.ManagerAccountId);

        Assert.Equal(2, result.AssignedCount);
        Assert.Equal(2, result.ByEmployee.Single(e => e.EmployeeId == f.Emp2.Id).Count);
        Assert.DoesNotContain(result.ByEmployee, e => e.EmployeeId == f.Emp1.Id);
    }

    [Fact]
    public async Task AllocateAsync_InactiveParticipant_IsExcludedFromAllocation()
    {
        var f = await CreateAsync();
        var inactive = await f.Db.Employees.FirstAsync(e => e.Status == EmployeeStatus.Inactive);
        f.Db.CampaignCustomers.Add(NewCustomer(f.Campaign.Id, "CUST-001"));
        await f.Db.SaveChangesAsync();

        var result = await f.Service.AllocateAsync(f.Campaign.Id, "ROUND_ROBIN", null, f.ManagerAccountId);

        Assert.DoesNotContain(result.ByEmployee, e => e.EmployeeId == inactive.Id);
    }

    [Fact]
    public async Task AllocateAsync_NoActiveParticipants_ThrowsValidationError()
    {
        var f = await CreateAsync(withParticipants: false);
        f.Db.CampaignCustomers.Add(NewCustomer(f.Campaign.Id, "CUST-001"));
        await f.Db.SaveChangesAsync();

        var ex = await Assert.ThrowsAsync<BusinessRuleException>(
            () => f.Service.AllocateAsync(f.Campaign.Id, "ROUND_ROBIN", null, f.ManagerAccountId));
        Assert.Equal(ErrorCodes.ValidationError, ex.ErrorCode);
    }

    [Fact]
    public async Task AllocateAsync_NoUnassignedCustomers_ReturnsZero_NotAnError()
    {
        var f = await CreateAsync();
        f.Db.CampaignCustomers.Add(NewCustomer(f.Campaign.Id, "CUST-001", assigneeId: f.Emp1.Id));
        await f.Db.SaveChangesAsync();

        var result = await f.Service.AllocateAsync(f.Campaign.Id, "ROUND_ROBIN", null, f.ManagerAccountId);

        Assert.Equal(0, result.AssignedCount);
        Assert.Empty(result.ByEmployee);
    }

    [Theory]
    [InlineData(BusinessCampaignStatus.Planned)]
    [InlineData(BusinessCampaignStatus.Completed)]
    public async Task AllocateAsync_CampaignNotRunning_ThrowsCampaignNotRunning(BusinessCampaignStatus status)
    {
        var f = await CreateAsync(campaignStatus: status);
        f.Db.CampaignCustomers.Add(NewCustomer(f.Campaign.Id, "CUST-001"));
        await f.Db.SaveChangesAsync();

        var ex = await Assert.ThrowsAsync<BusinessRuleException>(
            () => f.Service.AllocateAsync(f.Campaign.Id, "ROUND_ROBIN", null, f.ManagerAccountId));
        Assert.Equal(ErrorCodes.CampaignNotRunning, ex.ErrorCode);
    }

    [Fact]
    public async Task AllocateAsync_UnknownCampaign_ThrowsNotFound()
    {
        var f = await CreateAsync();
        await Assert.ThrowsAsync<NotFoundException>(
            () => f.Service.AllocateAsync(Guid.NewGuid(), "ROUND_ROBIN", null, f.ManagerAccountId));
    }

    [Fact]
    public async Task AllocateAsync_CreatesNoWork_AndGivesCustomersWithoutAnOwnerToTheirEmployee()
    {
        var f = await CreateAsync();
        var (free, owned) = (new Customer { Id = Guid.NewGuid(), Cif = "CUST-001" }, new Customer { Id = Guid.NewGuid(), Cif = "CUST-002", OwnerEmployeeId = f.Emp2.Id });
        f.Db.Customers.AddRange(free, owned);
        foreach (var customer in new[] { free, owned })
        {
            var lead = NewCustomer(f.Campaign.Id, customer.Cif!);
            lead.CustomerId = customer.Id;
            f.Db.CampaignCustomers.Add(lead);
        }

        await f.Db.SaveChangesAsync();

        var result = await f.Service.AllocateAsync(f.Campaign.Id, "ROUND_ROBIN", [f.Emp1.Id], f.ManagerAccountId);

        Assert.Equal(2, result.AssignedCount);
        Assert.Empty(f.Db.Works);
        Assert.All(f.Db.CampaignCustomers, c => Assert.Equal((f.Emp1.Id, null), (c.AssigneeEmployeeId, c.WorkId)));
        Assert.Equal((f.Emp1.Id, f.Emp2.Id), (free.OwnerEmployeeId, owned.OwnerEmployeeId));
    }

    [Fact]
    public async Task AllocateAsync_UnknownCaller_ThrowsForbidden_AndSavesNothing()
    {
        var f = await CreateAsync();
        f.Db.CampaignCustomers.Add(NewCustomer(f.Campaign.Id, "CUST-001"));
        await f.Db.SaveChangesAsync();

        await Assert.ThrowsAsync<ForbiddenException>(
            () => f.Service.AllocateAsync(f.Campaign.Id, "ROUND_ROBIN", null, Guid.NewGuid()));
        Assert.False(await f.Db.Works.AnyAsync());
    }

    [Fact]
    public async Task AllocateAsync_SendsOneAggregateNotificationPerEmployee()
    {
        var notifier = new RecordingNotifier();
        var f = await CreateAsync();
        var service = new CampaignCustomerService(f.Db, CampaignTestAccess.All(f.Db), TimeProvider.System, Options.Create(new SystemParametersOptions()), notifier);
        f.Db.CampaignCustomers.AddRange(
            NewCustomer(f.Campaign.Id, "CUST-001"),
            NewCustomer(f.Campaign.Id, "CUST-002"));
        await f.Db.SaveChangesAsync();

        await service.AllocateAsync(f.Campaign.Id, "ROUND_ROBIN", null, f.Emp1.Id);

        // Round robin over 2 participants for 2 customers assigns one each; the creator (emp1) does not notify
        // themselves, so only emp2 gets a draft.
        var draft = Assert.Single(notifier.Drafts);
        Assert.Equal(f.Emp2.Id, draft.RecipientEmployeeId);
        Assert.Contains("khách hàng", draft.Body, StringComparison.Ordinal);
    }

    [Fact]
    public async Task AllocateAsync_MoreThan2000Unassigned_ThrowsValidationError()
    {
        var f = await CreateAsync();
        for (var i = 0; i < 2001; i++)
        {
            f.Db.CampaignCustomers.Add(NewCustomer(f.Campaign.Id, $"CUST-{i:D5}"));
        }

        await f.Db.SaveChangesAsync();

        var ex = await Assert.ThrowsAsync<ValidationException>(
            () => f.Service.AllocateAsync(f.Campaign.Id, "ROUND_ROBIN", null, f.ManagerAccountId));
        Assert.Equal(ErrorCodes.ValidationError, ex.ErrorCode);
    }

    [Fact]
    public async Task AllocateAsync_WorkTypeNotLinkedToCampaign_ThrowsWorkTypeNotInCampaign()
    {
        var f = await CreateAsync();
        f.Db.CampaignWorkTypes.RemoveRange(f.Db.CampaignWorkTypes.Where(cwt => cwt.BusinessCampaignId == f.Campaign.Id));
        f.Db.CampaignCustomers.Add(NewCustomer(f.Campaign.Id, "CUST-001"));
        await f.Db.SaveChangesAsync();

        var ex = await Assert.ThrowsAsync<BusinessRuleException>(
            () => f.Service.AllocateAsync(f.Campaign.Id, "ROUND_ROBIN", null, f.ManagerAccountId));
        Assert.Equal(ErrorCodes.WorkTypeNotInCampaign, ex.ErrorCode);
        Assert.Equal(400, ex.StatusCode);
    }

    // ---- ReassignAsync --------------------------------------------------------------------------------------

    [Fact]
    public async Task ReassignAsync_Ok_UpdatesAssigneeAndReturnsDto()
    {
        var f = await CreateAsync();
        var customer = NewCustomer(f.Campaign.Id, "CUST-001", assigneeId: f.Emp1.Id);
        f.Db.CampaignCustomers.Add(customer);
        await f.Db.SaveChangesAsync();

        var dto = await f.Service.ReassignAsync(f.Campaign.Id, customer.Id, f.Emp2.Id, f.ManagerAccountId);

        Assert.Equal(f.Emp2.Id, dto.AssigneeEmployeeId);
        Assert.Equal(f.Emp2.FullName, dto.AssigneeEmployeeName);

        var reloaded = await f.Db.CampaignCustomers.FirstAsync(c => c.Id == customer.Id);
        Assert.Equal(f.Emp2.Id, reloaded.AssigneeEmployeeId);
        Assert.NotNull(reloaded.AssignedAt);
    }

    [Theory]
    [InlineData(WorkStatus.InProgress, null, true)]
    [InlineData(WorkStatus.InProgress, SubmissionStatus.Rejected, true)]
    [InlineData(WorkStatus.Submitted, SubmissionStatus.Submitted, false)]
    [InlineData(WorkStatus.Done, null, false)]
    public async Task ReassignAsync_AgreedCustomer_MovesWhileTheWorkIsOpenAndNothingWaits(
        WorkStatus workStatus, SubmissionStatus? submitted, bool moves)
    {
        var f = await CreateAsync();
        var work = new Work
        {
            Id = Guid.NewGuid(),
            Code = "W-AGREED",
            Title = "Việc",
            WorkTypeId = f.WorkType.Id,
            BusinessCampaignId = f.Campaign.Id,
            AssigneeEmployeeId = f.Emp1.Id,
            Status = workStatus,
            UpdatedAt = DateTimeOffset.UtcNow,
        };
        var customer = NewCustomer(f.Campaign.Id, "CUST-001", assigneeId: f.Emp1.Id);
        (customer.ContactStatus, customer.WorkId) = (CampaignContactStatus.Closed, work.Id);
        f.Db.AddRange(work, customer);
        if (submitted is { } status)
        {
            f.Db.ResultSubmissions.Add(new ResultSubmission { Id = Guid.NewGuid(), WorkId = work.Id, SubmitterEmployeeId = f.Emp1.Id, SubmissionNo = 1, Status = status });
        }

        await f.Db.SaveChangesAsync();

        if (moves)
        {
            await f.Service.ReassignAsync(f.Campaign.Id, customer.Id, f.Emp2.Id, f.ManagerAccountId);
        }
        else
        {
            var ex = await Assert.ThrowsAsync<BusinessRuleException>(
                () => f.Service.ReassignAsync(f.Campaign.Id, customer.Id, f.Emp2.Id, f.ManagerAccountId));
            Assert.Equal(ErrorCodes.CampaignCustomerClosed, ex.ErrorCode);
        }

        f.Db.ChangeTracker.Clear();
        var expected = moves ? f.Emp2.Id : f.Emp1.Id;
        Assert.Equal(expected, (await f.Db.CampaignCustomers.SingleAsync(c => c.Id == customer.Id)).AssigneeEmployeeId);
        Assert.Equal(expected, (await f.Db.Works.SingleAsync(w => w.Id == work.Id)).AssigneeEmployeeId);
    }

    [Theory]
    [InlineData(CampaignContactStatus.Closed)]
    [InlineData(CampaignContactStatus.Lost)]
    public async Task ReassignAsync_FinalCustomer_Throws409(CampaignContactStatus status)
    {
        var f = await CreateAsync();
        var customer = NewCustomer(f.Campaign.Id, "CUST-001", assigneeId: f.Emp1.Id);
        customer.ContactStatus = status;
        f.Db.CampaignCustomers.Add(customer);
        await f.Db.SaveChangesAsync();

        var ex = await Assert.ThrowsAsync<BusinessRuleException>(
            () => f.Service.ReassignAsync(f.Campaign.Id, customer.Id, f.Emp2.Id, f.ManagerAccountId));
        Assert.Equal(ErrorCodes.CampaignCustomerClosed, ex.ErrorCode);
        Assert.Equal(409, ex.StatusCode);
    }

    [Theory]
    [InlineData(BusinessCampaignStatus.Planned)]
    [InlineData(BusinessCampaignStatus.Completed)]
    public async Task ReassignAsync_CampaignNotRunning_Throws409_AndKeepsTheCustomerUnassigned(BusinessCampaignStatus status)
    {
        var f = await CreateAsync(campaignStatus: status);
        var customer = NewCustomer(f.Campaign.Id, "CUST-001");
        f.Db.CampaignCustomers.Add(customer);
        await f.Db.SaveChangesAsync();

        var ex = await Assert.ThrowsAsync<BusinessRuleException>(
            () => f.Service.ReassignAsync(f.Campaign.Id, customer.Id, f.Emp2.Id, f.ManagerAccountId));
        Assert.Equal(ErrorCodes.CampaignNotRunning, ex.ErrorCode);
        Assert.Equal(409, ex.StatusCode);
        Assert.Null((await f.Db.CampaignCustomers.AsNoTracking().SingleAsync()).AssigneeEmployeeId);
    }

    [Fact]
    public async Task ReassignAsync_TargetNotActiveParticipant_ThrowsEmployeeNotParticipant()
    {
        var f = await CreateAsync();
        var customer = NewCustomer(f.Campaign.Id, "CUST-001", assigneeId: f.Emp1.Id);
        f.Db.CampaignCustomers.Add(customer);
        await f.Db.SaveChangesAsync();

        var ex = await Assert.ThrowsAsync<BusinessRuleException>(
            () => f.Service.ReassignAsync(f.Campaign.Id, customer.Id, Guid.NewGuid(), f.ManagerAccountId));
        Assert.Equal(ErrorCodes.EmployeeNotParticipant, ex.ErrorCode);
    }

    [Fact]
    public async Task ReassignAsync_CustomerFromAnotherCampaign_ThrowsNotFound_NoIdor()
    {
        var f = await CreateAsync();
        // A row that belongs to a different campaign must 404 when addressed through f.Campaign.Id, even though
        // both the campaign and the row exist (IDOR check: the query must filter on both ids).
        var otherCampaignId = Guid.NewGuid();
        var customer = NewCustomer(otherCampaignId, "CUST-001", assigneeId: f.Emp1.Id);
        f.Db.CampaignCustomers.Add(customer);
        await f.Db.SaveChangesAsync();

        await Assert.ThrowsAsync<NotFoundException>(
            () => f.Service.ReassignAsync(f.Campaign.Id, customer.Id, f.Emp2.Id, f.ManagerAccountId));
    }

    [Fact]
    public async Task ReassignAsync_UnknownCampaign_ThrowsNotFound()
    {
        var f = await CreateAsync();
        await Assert.ThrowsAsync<NotFoundException>(
            () => f.Service.ReassignAsync(Guid.NewGuid(), Guid.NewGuid(), f.Emp2.Id, f.ManagerAccountId));
    }

    [Fact]
    public async Task ReassignAsync_AnUnassignedCustomer_GoesToTheEmployee_WithoutAWork()
    {
        var f = await CreateAsync();
        var customer = NewCustomer(f.Campaign.Id, "CUST-001");
        f.Db.CampaignCustomers.Add(customer);
        await f.Db.SaveChangesAsync();

        var dto = await f.Service.ReassignAsync(f.Campaign.Id, customer.Id, f.Emp2.Id, f.ManagerAccountId);

        Assert.Equal((f.Emp2.Id, null), (dto.AssigneeEmployeeId, dto.WorkId));
        Assert.Empty(f.Db.Works);

        // It now belongs to that employee: allocating the rest leaves it alone.
        Assert.Equal(0, (await f.Service.AllocateAsync(f.Campaign.Id, "ROUND_ROBIN", [f.Emp1.Id], f.ManagerAccountId)).AssignedCount);
    }

    [Fact]
    public async Task ReassignAsync_MovesTheLeadWork_AndRecordsActivity()
    {
        var f = await CreateAsync();
        var customer = NewCustomer(f.Campaign.Id, "CUST-001");
        customer.AssigneeEmployeeId = f.Emp1.Id;
        var workId = Guid.NewGuid();
        customer.WorkId = workId;
        f.Db.Works.Add(new Work { Id = workId, Code = "W-1", Title = "W-1", WorkTypeId = f.WorkType.Id, AssigneeEmployeeId = f.Emp1.Id, CreatedBy = f.Emp1.Id });
        f.Db.CampaignCustomers.Add(customer);
        await f.Db.SaveChangesAsync();

        await f.Service.ReassignAsync(f.Campaign.Id, customer.Id, f.Emp2.Id, f.ManagerAccountId);

        var work = await f.Db.Works.SingleAsync(w => w.Id == workId);
        Assert.Equal(f.Emp2.Id, work.AssigneeEmployeeId);
        Assert.Equal(1, await f.Db.WorkActivities.CountAsync(a => a.WorkId == workId && a.Action == "ASSIGNED"));
    }
}
