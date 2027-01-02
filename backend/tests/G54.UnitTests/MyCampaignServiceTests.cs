using G54.BLL.Common.Constants;
using G54.BLL.Common.Exceptions;
using G54.BLL.Common.Extensions;
using G54.BLL.Dtos.CampaignCustomer;
using G54.BLL.Dtos.WorkTransaction;
using G54.BLL.Services;
using G54.DAL;
using G54.DAL.Entities;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace G54.UnitTests;

/// <summary>
/// Employee-side "My campaigns" (docs/api/CAMPAIGN_CONTRACT.md §5): my campaigns summary, my customers list
/// (needs-action-first ordering), and the contact-update action, including the Work created on CLOSED.
/// </summary>
public sealed class MyCampaignServiceTests
{
    private static readonly string[] ExpectedNeedsActionThenClosedOrder =
        ["CUST-E-NEW1", "CUST-F-NEW2", "CUST-D-CALLED", "CUST-C-APPT", "CUST-B-MET", "CUST-A-CLOSED", "CUST-A-LOST"];

    private static AppDbContext CreateInMemoryDbContext()
    {
        var options = new DbContextOptionsBuilder<AppDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .Options;
        return new AppDbContext(options);
    }

    private sealed record Fixture(
        AppDbContext Db,
        MyCampaignService Service,
        BusinessCampaign Campaign,
        Employee Emp1,
        Employee Emp2,
        WorkType WorkType);

    private static async Task<Fixture> CreateAsync(
        BusinessCampaignStatus campaignStatus = BusinessCampaignStatus.Running,
        bool linkWorkType = true,
        DateOnly? endDate = null)
    {
        var db = CreateInMemoryDbContext();

        var objective = new BusinessObjective
        {
            Id = Guid.NewGuid(),
            Code = "OBJ-MC-01",
            Name = "Mục tiêu thử nghiệm",
            StartDate = new DateOnly(2026, 1, 1),
            EndDate = new DateOnly(2026, 12, 31),
            Status = BusinessObjectiveStatus.Active,
            UpdatedAt = DateTimeOffset.UtcNow,
        };

        var dept = new Department { Id = Guid.NewGuid(), Code = "DEPT-MC", Name = "Phòng thử nghiệm", UpdatedAt = DateTimeOffset.UtcNow };
        var pos = new JobPosition { Id = Guid.NewGuid(), Code = "POS-MC", Title = "Chuyên viên", Status = RecordStatus.Active, UpdatedAt = DateTimeOffset.UtcNow };

        var emp1 = new Employee
        {
            Id = Guid.NewGuid(),
            EmployeeCode = "NV-MC-01",
            FullName = "Nguyễn Văn A",
            Email = "mc-a@g54.test",
            DepartmentId = dept.Id,
            JobPositionId = pos.Id,
            Status = EmployeeStatus.Active,
            UpdatedAt = DateTimeOffset.UtcNow,
        };
        var emp2 = new Employee
        {
            Id = Guid.NewGuid(),
            EmployeeCode = "NV-MC-02",
            FullName = "Trần Thị B",
            Email = "mc-b@g54.test",
            DepartmentId = dept.Id,
            JobPositionId = pos.Id,
            Status = EmployeeStatus.Active,
            UpdatedAt = DateTimeOffset.UtcNow,
        };

        var workType = new WorkType { Id = Guid.NewGuid(), Code = "WT-MC", Name = "Tiết kiệm", Status = RecordStatus.Active, UpdatedAt = DateTimeOffset.UtcNow };

        var campaign = new BusinessCampaign
        {
            Id = Guid.NewGuid(),
            BusinessObjectiveId = objective.Id,
            Code = "CMP-MC-01",
            Name = "Chiến dịch khách hàng của tôi",
            StartDate = new DateOnly(2026, 1, 1),
            EndDate = endDate ?? new DateOnly(2026, 6, 30),
            Status = campaignStatus,
            UpdatedAt = DateTimeOffset.UtcNow,
        };

        db.Departments.Add(dept);
        db.JobPositions.Add(pos);
        db.Employees.AddRange(emp1, emp2);
        db.WorkTypes.Add(workType);
        db.BusinessObjectives.Add(objective);
        db.BusinessCampaigns.Add(campaign);

        db.Participants.AddRange(
            new Participant { Id = Guid.NewGuid(), BusinessCampaignId = campaign.Id, EmployeeId = emp1.Id, UpdatedAt = DateTimeOffset.UtcNow },
            new Participant { Id = Guid.NewGuid(), BusinessCampaignId = campaign.Id, EmployeeId = emp2.Id, UpdatedAt = DateTimeOffset.UtcNow });

        if (linkWorkType)
        {
            db.CampaignWorkTypes.Add(new CampaignWorkType
            {
                Id = Guid.NewGuid(),
                BusinessCampaignId = campaign.Id,
                WorkTypeId = workType.Id,
                UpdatedAt = DateTimeOffset.UtcNow,
            });
        }

        await db.SaveChangesAsync();

        return new Fixture(
            db,
            new MyCampaignService(db, new WorkTransactionService(db, TimeProvider.System)),
            campaign,
            emp1,
            emp2,
            workType);
    }

    private static CampaignCustomer NewCustomer(
        Guid campaignId, string cif, Guid? assigneeId, CampaignContactStatus status = CampaignContactStatus.NotContacted, string name = "Khách hàng") => new()
        {
            Id = Guid.NewGuid(),
            BusinessCampaignId = campaignId,
            CustomerCif = cif,
            CustomerName = name,
            ContactStatus = status,
            AssigneeEmployeeId = assigneeId,
            UpdatedAt = DateTimeOffset.UtcNow,
        };

    /// <summary>A customer that already has a lead Work (as allocate/the migration would have created it).</summary>
    private static (CampaignCustomer Customer, Work Work) NewCustomerWithWork(
        BusinessCampaign campaign, WorkType workType, string? cif, Guid assigneeId, string name = "Khách hàng",
        CampaignContactStatus status = CampaignContactStatus.NotContacted, string? note = null)
    {
        var now = DateTimeOffset.UtcNow;
        var customer = new CampaignCustomer
        {
            Id = Guid.NewGuid(),
            BusinessCampaignId = campaign.Id,
            CustomerCif = cif,
            CustomerName = name,
            Note = note,
            ContactStatus = status,
            AssigneeEmployeeId = assigneeId,
            AssignedAt = now,
            UpdatedAt = now,
        };
        var workCodePrefix = $"TSK-{campaign.Code}-LEAD-";
        var workCode = (workCodePrefix + Guid.NewGuid().ToString("N"))[..(workCodePrefix.Length + 8)];
        var work = new Work
        {
            Id = Guid.NewGuid(),
            Code = workCode,
            Title = $"[Chiến dịch {campaign.Code}] {name}",
            Description = $"Nguồn: chiến dịch {campaign.Code} - {campaign.Name}. Mã KH: {cif}, Tên KH: {name}. Sản phẩm: {workType.Name}.",
            BusinessCampaignId = campaign.Id,
            WorkTypeId = workType.Id,
            AssigneeEmployeeId = assigneeId,
            CreatedBy = assigneeId,
            CustomerCif = cif,
            CustomerName = name,
            Status = WorkStatus.New,
            Priority = WorkPriority.Medium,
            PlannedStartDate = DateOnly.FromDateTime(now.UtcDateTime),
            PlannedEndDate = null,
            AssignedAt = now,
            UpdatedAt = now,
        };
        customer.WorkId = work.Id;
        return (customer, work);
    }

    // ---- a customer without a Work ----------------------------------------------------------------------------

    private static async Task<CampaignCustomer> AddCustomerWithoutWorkAsync(
        Fixture f, string? cif = null, CampaignContactStatus status = CampaignContactStatus.NotContacted)
    {
        var shared = new Customer { Id = Guid.NewGuid(), Cif = cif, Phone = "0900000001", FullName = "Khách hàng", OwnerEmployeeId = f.Emp1.Id };
        var lead = NewCustomer(f.Campaign.Id, null!, f.Emp1.Id, status);
        (lead.CustomerCif, lead.Phone, lead.CustomerId) = (cif, shared.Phone, shared.Id);
        f.Db.Customers.Add(shared);
        f.Db.CampaignCustomers.Add(lead);
        await f.Db.SaveChangesAsync();
        return lead;
    }

    [Fact]
    public async Task UpdateContactAsync_WithoutAWork_RecordsTheContactOnTheCustomer()
    {
        var f = await CreateAsync();
        var lead = await AddCustomerWithoutWorkAsync(f);
        var tomorrow = TimeProvider.System.GetBusinessToday().AddDays(1).ToDateTime(new TimeOnly(9, 0));
        var at = new DateTimeOffset(tomorrow, TimeSpan.FromHours(7));

        var called = await f.Service.UpdateContactAsync(f.Campaign.Id, lead.Id, f.Emp1.Id, new("CALLED", true, null, null, null));
        var booked = await f.Service.UpdateContactAsync(f.Campaign.Id, lead.Id, f.Emp1.Id, new("APPOINTMENT_SET", null, at, null, null));
        var metAt = DateTimeOffset.UtcNow.AddHours(-2);
        var met = await f.Service.UpdateContactAsync(f.Campaign.Id, lead.Id, f.Emp1.Id, new("MET", null, null, metAt, null));

        Assert.Equal(("CALLED", "APPOINTMENT_SET", "MET"), (called.ContactStatus, booked.ContactStatus, met.ContactStatus));
        Assert.Equal((ContactNextStep.Appointment, at), (booked.NextStepType, booked.NextStepAt!.Value));
        Assert.Equal(metAt, met.MetAt);
        Assert.Equal(3, await f.Db.CustomerContacts.CountAsync(c => c.CustomerId == lead.CustomerId));
        Assert.Empty(f.Db.Works);
    }

    [Fact]
    public async Task UpdateContactAsync_WithoutAWork_Agreed_CreatesTheWorkDueWhenTheCampaignEnds()
    {
        var end = TimeProvider.System.GetBusinessToday().AddDays(20);
        var f = await CreateAsync(endDate: end);
        var lead = await AddCustomerWithoutWorkAsync(f);

        var result = await f.Service.UpdateContactAsync(f.Campaign.Id, lead.Id, f.Emp1.Id, new("CLOSED", null, null, null, null));

        var work = await f.Db.Works.SingleAsync();
        Assert.Equal(("CLOSED", work.Id, f.WorkType.Id), (result.ContactStatus, result.WorkId, result.ClosedWorkTypeId));
        Assert.Equal((WorkStatus.InProgress, end, lead.CustomerId), (work.Status, work.PlannedEndDate, work.CustomerId));
    }

    [Fact]
    public async Task UpdateContactAsync_WithoutAWork_AgreedWithACode_NeedsACif_AndSubmitsTheWork()
    {
        var f = await CreateAsync();
        var lead = await AddCustomerWithoutWorkAsync(f);

        await Assert.ThrowsAsync<ValidationException>(
            () => f.Service.UpdateContactAsync(f.Campaign.Id, lead.Id, f.Emp1.Id, new("CLOSED", null, null, null, ["TXN-001"])));
        Assert.Empty(f.Db.Works);
        await f.Service.UpdateContactAsync(f.Campaign.Id, lead.Id, f.Emp1.Id, new("CLOSED", null, null, null, ["TXN-001"]) { CustomerCif = "CUST-NEW-1" });

        Assert.Equal("TXN-001", (await f.Db.WorkTransactions.SingleAsync()).TransactionCode);
        Assert.Equal((WorkStatus.Submitted, "CUST-NEW-1"), await f.Db.Works.Select(w => ValueTuple.Create(w.Status, w.CustomerCif)).SingleAsync());
    }

    [Fact]
    public async Task UpdateContactAsync_WithoutAWork_Lost_CanBeReopened()
    {
        var f = await CreateAsync();
        var lead = await AddCustomerWithoutWorkAsync(f);

        var lost = await f.Service.UpdateContactAsync(f.Campaign.Id, lead.Id, f.Emp1.Id, new("LOST", null, null, null, null) { LostReason = "REFUSED" });
        var reopened = await f.Service.ReopenAsync(f.Campaign.Id, lead.Id, f.Emp1.Id, new("CLOSED_BY_MISTAKE", "Bấm nhầm"));

        Assert.Equal(("LOST", "REFUSED"), (lost.ContactStatus, lost.LostReason));
        Assert.Equal("NOT_CONTACTED", reopened.ContactStatus);
        Assert.Empty(f.Db.Works);
    }

    [Fact]
    public async Task UpdateContactAsync_WithoutAWork_AnotherEmployeesCustomer_ThrowsNotFound()
    {
        var f = await CreateAsync();
        var lead = await AddCustomerWithoutWorkAsync(f);

        await Assert.ThrowsAsync<NotFoundException>(
            () => f.Service.UpdateContactAsync(f.Campaign.Id, lead.Id, f.Emp2.Id, new("CALLED", true, null, null, null)));
        Assert.Empty(f.Db.CustomerContacts);
    }

    // ---- GetMyCampaignsAsync --------------------------------------------------------------------------------

    [Fact]
    public async Task GetMyCampaignsAsync_OnlyReturnsCampaignsWhereIHaveAssignedCustomers_WithMyCounts()
    {
        var f = await CreateAsync();
        var mine1 = NewCustomer(f.Campaign.Id, "CUST-001", f.Emp1.Id, CampaignContactStatus.Called);
        var mine2 = NewCustomer(f.Campaign.Id, "CUST-002", f.Emp1.Id, CampaignContactStatus.Closed);
        var mine3 = NewCustomer(f.Campaign.Id, "CUST-004", f.Emp1.Id, CampaignContactStatus.Lost);
        var others = NewCustomer(f.Campaign.Id, "CUST-003", f.Emp2.Id);
        f.Db.CampaignCustomers.AddRange(mine1, mine2, mine3, others);
        await f.Db.SaveChangesAsync();

        var result = await f.Service.GetMyCampaignsAsync(f.Emp1.Id);

        var summary = Assert.Single(result);
        Assert.Equal(f.Campaign.Id, summary.CampaignId);
        Assert.Equal(3, summary.TotalAssigned);
        Assert.Equal(2, summary.Handled); // the CALLED row was not answered
        Assert.Equal(1, summary.Closed);
        Assert.Equal(1, summary.ByStatus.Single(s => s.Status == "CALLED").Count);
        Assert.Equal(1, summary.ByStatus.Single(s => s.Status == "CLOSED").Count);
        Assert.Equal(1, summary.ByStatus.Single(s => s.Status == "LOST").Count);
    }

    [Fact]
    public async Task GetMyCampaignsAsync_NoAssignedCustomers_ReturnsEmptyList()
    {
        var f = await CreateAsync();
        var result = await f.Service.GetMyCampaignsAsync(f.Emp1.Id);
        Assert.Empty(result);
    }

    // ---- GetMyCustomersAsync ---------------------------------------------------------------------------------

    [Fact]
    public async Task GetMyCustomersAsync_UnknownCampaign_ThrowsNotFound()
    {
        var f = await CreateAsync();
        await Assert.ThrowsAsync<NotFoundException>(() => f.Service.GetMyCustomersAsync(Guid.NewGuid(), f.Emp1.Id, null, null, 1, 20));
    }

    [Fact]
    public async Task GetMyCustomersAsync_OnlyReturnsMyRows_AndEmptyPageWhenNone()
    {
        var f = await CreateAsync();
        var mine = NewCustomer(f.Campaign.Id, "CUST-001", f.Emp1.Id);
        f.Db.CampaignCustomers.Add(mine);
        await f.Db.SaveChangesAsync();

        var myPage = await f.Service.GetMyCustomersAsync(f.Campaign.Id, f.Emp1.Id, null, null, 1, 20);
        Assert.Equal(1, myPage.TotalCount);
        Assert.Equal("CUST-001", myPage.Items[0].CustomerCif);

        await Assert.ThrowsAsync<NotFoundException>(() =>
            f.Service.GetMyCustomersAsync(f.Campaign.Id, f.Emp2.Id, null, null, 1, 20));
    }

    [Fact]
    public async Task GetMyCustomersAsync_OrdersNeedsActionFirstThenClosedLast_ThenByCif()
    {
        var f = await CreateAsync();
        var closed = NewCustomer(f.Campaign.Id, "CUST-A-CLOSED", f.Emp1.Id, CampaignContactStatus.Closed);
        var met = NewCustomer(f.Campaign.Id, "CUST-B-MET", f.Emp1.Id, CampaignContactStatus.Met);
        var appt = NewCustomer(f.Campaign.Id, "CUST-C-APPT", f.Emp1.Id, CampaignContactStatus.AppointmentSet);
        var called = NewCustomer(f.Campaign.Id, "CUST-D-CALLED", f.Emp1.Id, CampaignContactStatus.Called);
        var notContacted2 = NewCustomer(f.Campaign.Id, "CUST-F-NEW2", f.Emp1.Id, CampaignContactStatus.NotContacted);
        var notContacted1 = NewCustomer(f.Campaign.Id, "CUST-E-NEW1", f.Emp1.Id, CampaignContactStatus.NotContacted);
        var lost = NewCustomer(f.Campaign.Id, "CUST-A-LOST", f.Emp1.Id, CampaignContactStatus.Lost);
        f.Db.CampaignCustomers.AddRange(lost, closed, met, appt, called, notContacted2, notContacted1);
        await f.Db.SaveChangesAsync();

        var page = await f.Service.GetMyCustomersAsync(f.Campaign.Id, f.Emp1.Id, null, null, 1, 20);

        Assert.Equal(ExpectedNeedsActionThenClosedOrder, page.Items.Select(i => i.CustomerCif).ToArray());
    }

    // ---- UpdateContactAsync ----------------------------------------------------------------------------------

    [Fact]
    public async Task UpdateContactAsync_AnotherEmployeesRow_ThrowsNotFound()
    {
        var f = await CreateAsync();
        var row = NewCustomer(f.Campaign.Id, "CUST-001", f.Emp2.Id); // belongs to Emp2
        f.Db.CampaignCustomers.Add(row);
        await f.Db.SaveChangesAsync();

        var dto = new UpdateCampaignCustomerContactRequestDto("CALLED", true, null, null, null);
        await Assert.ThrowsAsync<NotFoundException>(() => f.Service.UpdateContactAsync(f.Campaign.Id, row.Id, f.Emp1.Id, dto));
    }

    [Fact]
    public async Task UpdateContactAsync_CampaignNotRunning_ThrowsConflict409()
    {
        var f = await CreateAsync(campaignStatus: BusinessCampaignStatus.Planned);
        var row = NewCustomer(f.Campaign.Id, "CUST-001", f.Emp1.Id);
        f.Db.CampaignCustomers.Add(row);
        await f.Db.SaveChangesAsync();

        var dto = new UpdateCampaignCustomerContactRequestDto("CALLED", true, null, null, null);
        var ex = await Assert.ThrowsAsync<BusinessRuleException>(() => f.Service.UpdateContactAsync(f.Campaign.Id, row.Id, f.Emp1.Id, dto));
        Assert.Equal(ErrorCodes.CampaignNotRunning, ex.ErrorCode);
        Assert.Equal(409, ex.StatusCode);
    }

    [Theory]
    [InlineData(CampaignContactStatus.Closed, "MET")]
    [InlineData(CampaignContactStatus.Closed, "LOST")]
    [InlineData(CampaignContactStatus.Lost, "LOST")]
    [InlineData(CampaignContactStatus.Lost, "CLOSED")]
    [InlineData(CampaignContactStatus.Lost, "CALLED")]
    public async Task UpdateContactAsync_FinalCustomer_ThrowsConflict409(CampaignContactStatus current, string requested)
    {
        var f = await CreateAsync();
        var row = NewCustomer(f.Campaign.Id, "CUST-001", f.Emp1.Id, current);
        f.Db.CampaignCustomers.Add(row);
        await f.Db.SaveChangesAsync();

        var dto = new UpdateCampaignCustomerContactRequestDto(requested, true, null, DateTimeOffset.UtcNow, ["TXN-001"], null, "REFUSED");
        var ex = await Assert.ThrowsAsync<BusinessRuleException>(() => f.Service.UpdateContactAsync(f.Campaign.Id, row.Id, f.Emp1.Id, dto));
        Assert.Equal(ErrorCodes.CampaignCustomerClosed, ex.ErrorCode);
        Assert.Equal(409, ex.StatusCode);
    }

    [Fact]
    public async Task UpdateContactAsync_Called_WithoutCallAnswered_ThrowsValidation()
    {
        var f = await CreateAsync();
        var row = NewCustomer(f.Campaign.Id, "CUST-001", f.Emp1.Id);
        f.Db.CampaignCustomers.Add(row);
        await f.Db.SaveChangesAsync();

        var dto = new UpdateCampaignCustomerContactRequestDto("CALLED", null, null, null, null);
        await Assert.ThrowsAsync<ValidationException>(() => f.Service.UpdateContactAsync(f.Campaign.Id, row.Id, f.Emp1.Id, dto));
    }

    [Fact]
    public async Task UpdateContactAsync_Called_MissedCall_IncrementsMissedCallCount()
    {
        var f = await CreateAsync();
        var row = NewCustomer(f.Campaign.Id, "CUST-001", f.Emp1.Id);
        f.Db.CampaignCustomers.Add(row);
        await f.Db.SaveChangesAsync();

        var dto = new UpdateCampaignCustomerContactRequestDto("CALLED", false, null, null, null);
        var result1 = await f.Service.UpdateContactAsync(f.Campaign.Id, row.Id, f.Emp1.Id, dto);
        Assert.Equal(1, result1.MissedCallCount);

        var result2 = await f.Service.UpdateContactAsync(f.Campaign.Id, row.Id, f.Emp1.Id, dto);
        Assert.Equal(2, result2.MissedCallCount);
        Assert.False(result2.CallAnswered);
    }

    [Fact]
    public async Task UpdateContactAsync_AppointmentSet_WithoutAppointmentAt_ThrowsValidation()
    {
        var f = await CreateAsync();
        var row = NewCustomer(f.Campaign.Id, "CUST-001", f.Emp1.Id);
        f.Db.CampaignCustomers.Add(row);
        await f.Db.SaveChangesAsync();

        var dto = new UpdateCampaignCustomerContactRequestDto("APPOINTMENT_SET", null, null, null, null);
        await Assert.ThrowsAsync<ValidationException>(() => f.Service.UpdateContactAsync(f.Campaign.Id, row.Id, f.Emp1.Id, dto));
    }

    [Fact]
    public async Task UpdateContactAsync_Met_WithoutMetAt_ThrowsValidation()
    {
        var f = await CreateAsync();
        var row = NewCustomer(f.Campaign.Id, "CUST-001", f.Emp1.Id);
        f.Db.CampaignCustomers.Add(row);
        await f.Db.SaveChangesAsync();

        var dto = new UpdateCampaignCustomerContactRequestDto("MET", null, null, null, null);
        await Assert.ThrowsAsync<ValidationException>(() => f.Service.UpdateContactAsync(f.Campaign.Id, row.Id, f.Emp1.Id, dto));
    }

    [Fact]
    public async Task UpdateContactAsync_Closed_WithoutTransactionCodes_KeepsTheWorkInProgress()
    {
        var f = await CreateAsync();
        var (customer, work) = NewCustomerWithWork(f.Campaign, f.WorkType, "CUST-001", f.Emp1.Id);
        f.Db.CampaignCustomers.Add(customer);
        f.Db.Works.Add(work);
        await f.Db.SaveChangesAsync();

        var dto = new UpdateCampaignCustomerContactRequestDto("CLOSED", null, null, null, null);
        var result = await f.Service.UpdateContactAsync(f.Campaign.Id, customer.Id, f.Emp1.Id, dto);
        Assert.Equal(("CLOSED", "IN_PROGRESS", f.WorkType.Id), (result.ContactStatus, result.WorkStatus, result.ClosedWorkTypeId));
    }

    [Fact]
    public async Task UpdateContactAsync_Closed_WorkTypeNotLinkedToCampaign_ThrowsWorkTypeNotInCampaign()
    {
        // No CampaignWorkType row for this campaign: the campaign has no product configured.
        var f = await CreateAsync(linkWorkType: false);
        var (customer, work) = NewCustomerWithWork(f.Campaign, f.WorkType, "CUST-001", f.Emp1.Id);
        f.Db.CampaignCustomers.Add(customer);
        f.Db.Works.Add(work);
        await f.Db.SaveChangesAsync();

        var dto = new UpdateCampaignCustomerContactRequestDto("CLOSED", null, null, null, ["TXN-001"]);
        var ex = await Assert.ThrowsAsync<BusinessRuleException>(() => f.Service.UpdateContactAsync(f.Campaign.Id, customer.Id, f.Emp1.Id, dto));
        Assert.Equal(ErrorCodes.WorkTypeNotInCampaign, ex.ErrorCode);
        Assert.Equal(400, ex.StatusCode);
    }

    [Theory]
    [InlineData("CARD", WorkTransactionStatus.Matched, null)]
    [InlineData("LOAN", WorkTransactionStatus.NotMatched, "PRODUCT_MISMATCH")]
    public async Task UpdateContactAsync_Closed_ReconcilesACodeThatIsAlreadyImported(
        string importedProduct, string expected, string? reason)
    {
        var f = await CreateAsync(linkWorkType: false, endDate: new DateOnly(2099, 12, 31));
        f.WorkType.ProductCode = "CARD";
        await CampaignApprovalTests.MakeReadyAsync(f.Db, f.Campaign, f.WorkType, f.Emp1);
        (await f.Db.EvaluationPeriods.SingleAsync()).Status = PeriodStatus.Open;
        var (customer, work) = NewCustomerWithWork(f.Campaign, f.WorkType, "CUST-IMPORTED", f.Emp1.Id);
        f.Db.AddRange(customer, work, new ImportedTransaction
        {
            Id = Guid.NewGuid(),
            ImportBatch = new ImportBatch { Id = Guid.NewGuid(), FileName = "f.xlsx", ImportedBy = f.Emp2.Id },
            TransactionCode = "TXN-IMPORTED",
            EmployeeId = f.Emp1.Id,
            ProductCode = importedProduct,
            TransactionDate = f.Campaign.StartDate,
            Amount = 1,
        });
        await f.Db.SaveChangesAsync();
        f.Db.ChangeTracker.Clear(); // a request starts with nothing loaded

        await f.Service.UpdateContactAsync(f.Campaign.Id, customer.Id, f.Emp1.Id,
            new UpdateCampaignCustomerContactRequestDto("CLOSED", null, null, null, ["TXN-IMPORTED"]));

        var item = await f.Db.WorkTransactions.AsNoTracking().SingleAsync();
        Assert.Equal((expected, reason), (item.Status, item.Reason));
        Assert.Equal(expected == WorkTransactionStatus.Matched ? 1 : 0, await f.Db.ActualProgresses.CountAsync());
    }

    [Fact]
    public async Task UpdateContactAsync_Closed_RecordsCodesAndSubmitsTheExistingLeadWork()
    {
        var f = await CreateAsync();
        var (customer, work) = NewCustomerWithWork(f.Campaign, f.WorkType, "CUST-CLOSE-01", f.Emp1.Id, name: "Nguyễn Văn Chốt");
        f.Db.CampaignCustomers.Add(customer);
        f.Db.Works.Add(work);
        await f.Db.SaveChangesAsync();
        var workId = work.Id;

        var dto = new UpdateCampaignCustomerContactRequestDto("CLOSED", null, null, null, ["TXN-001"]);
        var result = await f.Service.UpdateContactAsync(f.Campaign.Id, customer.Id, f.Emp1.Id, dto);

        Assert.Equal("CLOSED", result.ContactStatus);
        Assert.Equal(f.WorkType.Id, result.ClosedWorkTypeId);
        Assert.Equal(workId, result.WorkId);
        Assert.Equal("Tiết kiệm", result.ClosedWorkTypeName);

        // No second Work is created: the lead Work from allocation is reused.
        Assert.Equal(1, await f.Db.Works.CountAsync());
        var reloadedWork = await f.Db.Works.SingleAsync(w => w.Id == workId);
        Assert.Equal(WorkStatus.Submitted, reloadedWork.Status);
        Assert.Equal(1, await f.Db.WorkTransactions.CountAsync(t => t.WorkId == workId));
        Assert.Equal(
            "Nguồn: chiến dịch CMP-MC-01 - Chiến dịch khách hàng của tôi. Mã KH: CUST-CLOSE-01, Tên KH: Nguyễn Văn Chốt. Sản phẩm: Tiết kiệm.",
            reloadedWork.Description);
    }

    [Fact]
    public async Task UpdateContactAsync_Closed_WithNote_AppendsNoteToWorkDescription()
    {
        var f = await CreateAsync();
        var (customer, work) = NewCustomerWithWork(f.Campaign, f.WorkType, "CUST-NOTE-01", f.Emp1.Id, note: "Ghi chú gốc bị thay bởi ghi chú chốt");
        f.Db.CampaignCustomers.Add(customer);
        f.Db.Works.Add(work);
        await f.Db.SaveChangesAsync();

        var dto = new UpdateCampaignCustomerContactRequestDto("CLOSED", null, null, null, ["TXN-002"], "Sổ 500 triệu đáo hạn 25/10");
        var result = await f.Service.UpdateContactAsync(f.Campaign.Id, customer.Id, f.Emp1.Id, dto);

        var reloadedWork = await f.Db.Works.SingleAsync(w => w.Id == result.WorkId);
        Assert.EndsWith("Sản phẩm: Tiết kiệm. Ghi chú: Sổ 500 triệu đáo hạn 25/10", reloadedWork.Description);
    }

    [Fact]
    public async Task UpdateContactAsync_Closed_WithoutCif_TakesTheCifOfTheRequest()
    {
        var f = await CreateAsync();
        var (customer, work) = NewCustomerWithWork(f.Campaign, f.WorkType, null, f.Emp1.Id, name: "Khách chỉ có SĐT");
        f.Db.AddRange(customer, work);
        await f.Db.SaveChangesAsync();

        var dto = new UpdateCampaignCustomerContactRequestDto("CLOSED", null, null, null, ["TXN-010"], CustomerCif: " new-01 ");
        var result = await f.Service.UpdateContactAsync(f.Campaign.Id, customer.Id, f.Emp1.Id, dto);

        Assert.Equal(("CLOSED", "NEW-01"), (result.ContactStatus, result.CustomerCif));
        var reloadedWork = await f.Db.Works.SingleAsync();
        Assert.Equal(("NEW-01", WorkStatus.Submitted), (reloadedWork.CustomerCif, reloadedWork.Status));
        Assert.Contains("Mã KH: NEW-01,", reloadedWork.Description, StringComparison.Ordinal);
        Assert.Equal((await f.Db.Customers.SingleAsync(c => c.Cif == "NEW-01")).Id, customer.CustomerId);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("  ")]
    [InlineData("123456789012345678901234567890123456789012345678901")] // 51 characters
    public async Task UpdateContactAsync_Closed_WithoutCif_RequiresAValidCif(string? cif)
    {
        var f = await CreateAsync();
        var (customer, work) = NewCustomerWithWork(f.Campaign, f.WorkType, null, f.Emp1.Id);
        f.Db.AddRange(customer, work);
        await f.Db.SaveChangesAsync();

        var dto = new UpdateCampaignCustomerContactRequestDto("CLOSED", null, null, null, ["TXN-011"], CustomerCif: cif);
        await Assert.ThrowsAsync<ValidationException>(() => f.Service.UpdateContactAsync(f.Campaign.Id, customer.Id, f.Emp1.Id, dto));
        Assert.Equal(CampaignContactStatus.NotContacted, customer.ContactStatus);
    }

    [Fact]
    public async Task UpdateContactAsync_Closed_CifOfAnotherCampaignCustomer_ThrowsConflict409()
    {
        var f = await CreateAsync();
        var (customer, work) = NewCustomerWithWork(f.Campaign, f.WorkType, null, f.Emp1.Id);
        f.Db.AddRange(customer, work, NewCustomer(f.Campaign.Id, "CUST-TAKEN", f.Emp2.Id));
        await f.Db.SaveChangesAsync();

        var dto = new UpdateCampaignCustomerContactRequestDto("CLOSED", null, null, null, ["TXN-012"], CustomerCif: "cust-taken");
        var ex = await Assert.ThrowsAsync<ConflictException>(() => f.Service.UpdateContactAsync(f.Campaign.Id, customer.Id, f.Emp1.Id, dto));

        Assert.Equal((ErrorCodes.CampaignCustomerCifTaken, 409), (ex.ErrorCode, ex.StatusCode));
        Assert.Null(customer.CustomerCif);
        Assert.Empty(f.Db.WorkTransactions);
    }

    [Fact]
    public async Task UpdateContactAsync_Closed_CustomerWithACif_KeepsIt()
    {
        var f = await CreateAsync();
        var (customer, work) = NewCustomerWithWork(f.Campaign, f.WorkType, "CUST-OWN", f.Emp1.Id);
        f.Db.AddRange(customer, work);
        await f.Db.SaveChangesAsync();

        var dto = new UpdateCampaignCustomerContactRequestDto("CLOSED", null, null, null, ["TXN-013"], CustomerCif: "OTHER");
        Assert.Equal("CUST-OWN", (await f.Service.UpdateContactAsync(f.Campaign.Id, customer.Id, f.Emp1.Id, dto)).CustomerCif);
        Assert.Equal("CUST-OWN", work.CustomerCif);
    }

    [Theory]
    [InlineData(CampaignContactStatus.NotContacted, WorkStatus.New)]
    [InlineData(CampaignContactStatus.Called, WorkStatus.InProgress)]
    [InlineData(CampaignContactStatus.AppointmentSet, WorkStatus.InProgress)]
    [InlineData(CampaignContactStatus.Met, WorkStatus.InProgress)]
    public async Task UpdateContactAsync_Lost_StoresTheReason_ClosesTheWork_AndLocksItsResults(
        CampaignContactStatus from, WorkStatus workStatus)
    {
        var f = await CreateAsync();
        var (customer, work) = NewCustomerWithWork(f.Campaign, f.WorkType, "CUST-LOST-01", f.Emp1.Id, status: from, note: "Ghi chú nhập từ file");
        work.Status = workStatus;
        f.Db.CampaignCustomers.Add(customer);
        f.Db.Works.Add(work);
        await f.Db.SaveChangesAsync();

        var dto = new UpdateCampaignCustomerContactRequestDto("LOST", null, null, null, null, "  Đang dùng ngân hàng khác ", "REFUSED");
        var result = await f.Service.UpdateContactAsync(f.Campaign.Id, customer.Id, f.Emp1.Id, dto);

        Assert.Equal(("LOST", "REFUSED", "DONE"), (result.ContactStatus, result.LostReason, result.WorkStatus));
        Assert.Equal("Đang dùng ngân hàng khác", result.LostNote);
        Assert.Equal("Ghi chú nhập từ file", result.Note);
        var activity = Assert.Single(await f.Db.WorkActivities.Where(a => a.WorkId == work.Id).ToListAsync());
        Assert.Equal((f.Emp1.Id, "CLOSED", "Đóng công việc: Khách từ chối. Đang dùng ngân hàng khác"),
            (activity.ActorEmployeeId, activity.Action, activity.Message));

        var locked = await Assert.ThrowsAsync<BusinessRuleException>(() => new WorkTransactionService(f.Db, TimeProvider.System)
            .AddAsync(work.Id, f.Emp1.Id, new AddWorkTransactionsRequestDto(["TXN-LOST"])));
        Assert.Equal((ErrorCodes.CampaignWorkLocked, 409), (locked.ErrorCode, locked.StatusCode));
    }

    [Theory]
    [InlineData(null, "Ghi chú")]
    [InlineData("NOT_A_REASON", "Ghi chú")]
    [InlineData("OTHER", null)]
    [InlineData("OTHER", "   ")]
    [InlineData("REFUSED", "TOO_LONG")]
    public async Task UpdateContactAsync_Lost_WithoutAValidReasonOrNote_ThrowsValidation_AndSavesNothing(string? reason, string? note)
    {
        var f = await CreateAsync();
        var (customer, work) = NewCustomerWithWork(f.Campaign, f.WorkType, "CUST-LOST-02", f.Emp1.Id);
        f.Db.CampaignCustomers.Add(customer);
        f.Db.Works.Add(work);
        await f.Db.SaveChangesAsync();

        var dto = new UpdateCampaignCustomerContactRequestDto(
            "LOST", null, null, null, null, note == "TOO_LONG" ? new string('a', 1001) : note, reason);
        await Assert.ThrowsAsync<ValidationException>(() => f.Service.UpdateContactAsync(f.Campaign.Id, customer.Id, f.Emp1.Id, dto));

        f.Db.ChangeTracker.Clear();
        Assert.Equal(CampaignContactStatus.NotContacted, (await f.Db.CampaignCustomers.SingleAsync()).ContactStatus);
        Assert.Equal(WorkStatus.New, (await f.Db.Works.SingleAsync()).Status);
    }

    [Fact]
    public async Task UpdateContactAsync_Lost_WorkThatCannotBeCancelled_ThrowsConflict409()
    {
        var f = await CreateAsync();
        var (customer, work) = NewCustomerWithWork(f.Campaign, f.WorkType, "CUST-LOST-03", f.Emp1.Id);
        work.Status = WorkStatus.Submitted;
        f.Db.CampaignCustomers.Add(customer);
        f.Db.Works.Add(work);
        await f.Db.SaveChangesAsync();

        var dto = new UpdateCampaignCustomerContactRequestDto("LOST", null, null, null, null, null, "REFUSED");
        var ex = await Assert.ThrowsAsync<BusinessRuleException>(() => f.Service.UpdateContactAsync(f.Campaign.Id, customer.Id, f.Emp1.Id, dto));
        Assert.Equal((ErrorCodes.WorkInvalidState, 409), (ex.ErrorCode, ex.StatusCode));
    }

    [Fact]
    public async Task UpdateContactAsync_RemovedParticipant_ThrowsEmployeeNotParticipant_AndLeavesWorkUnchanged()
    {
        var f = await CreateAsync();
        var (customer, work) = NewCustomerWithWork(f.Campaign, f.WorkType, "CUST-001", f.Emp1.Id);
        f.Db.CampaignCustomers.Add(customer);
        f.Db.Works.Add(work);
        f.Db.Participants.RemoveRange(f.Db.Participants.Where(p => p.EmployeeId == f.Emp1.Id));
        await f.Db.SaveChangesAsync();

        var dto = new UpdateCampaignCustomerContactRequestDto("CLOSED", null, null, null, ["TXN-003"]);
        var ex = await Assert.ThrowsAsync<BusinessRuleException>(() => f.Service.UpdateContactAsync(f.Campaign.Id, customer.Id, f.Emp1.Id, dto));

        Assert.Equal(ErrorCodes.EmployeeNotParticipant, ex.ErrorCode);
        Assert.Equal(400, ex.StatusCode);
        Assert.Equal(WorkStatus.New, (await f.Db.Works.SingleAsync(w => w.Id == work.Id)).Status);
    }

    [Fact]
    public async Task UpdateContactAsync_InactiveParticipant_ThrowsEmployeeNotParticipant()
    {
        var f = await CreateAsync();
        var row = NewCustomer(f.Campaign.Id, "CUST-001", f.Emp1.Id);
        f.Db.CampaignCustomers.Add(row);
        var emp1 = await f.Db.Employees.SingleAsync(e => e.Id == f.Emp1.Id);
        emp1.Status = EmployeeStatus.Inactive;
        await f.Db.SaveChangesAsync();

        var dto = new UpdateCampaignCustomerContactRequestDto("CALLED", true, null, null, null);
        var ex = await Assert.ThrowsAsync<BusinessRuleException>(() => f.Service.UpdateContactAsync(f.Campaign.Id, row.Id, f.Emp1.Id, dto));

        Assert.Equal(ErrorCodes.EmployeeNotParticipant, ex.ErrorCode);
    }

    [Fact]
    public async Task UpdateContactAsync_Called_MirrorsWorkStatusToInProgress_AndLogsEveryContact()
    {
        var f = await CreateAsync();
        var (customer, work) = NewCustomerWithWork(f.Campaign, f.WorkType, "CUST-001", f.Emp1.Id);
        f.Db.CampaignCustomers.Add(customer);
        f.Db.Works.Add(work);
        await f.Db.SaveChangesAsync();

        var dto = new UpdateCampaignCustomerContactRequestDto("CALLED", true, null, null, null);
        await f.Service.UpdateContactAsync(f.Campaign.Id, customer.Id, f.Emp1.Id, dto);

        var reloadedWork = await f.Db.Works.SingleAsync(w => w.Id == work.Id);
        Assert.Equal(WorkStatus.InProgress, reloadedWork.Status);
        Assert.Equal(1, await f.Db.WorkActivities.CountAsync(a => a.WorkId == work.Id));

        // A second CALLED update keeps the Work at IN_PROGRESS and is logged all the same.
        var dto2 = new UpdateCampaignCustomerContactRequestDto("CALLED", false, null, null, null);
        await f.Service.UpdateContactAsync(f.Campaign.Id, customer.Id, f.Emp1.Id, dto2);
        Assert.Equal(2, await f.Db.WorkActivities.CountAsync(a => a.WorkId == work.Id));
    }
}
