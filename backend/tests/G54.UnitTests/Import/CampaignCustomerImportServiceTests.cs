using ClosedXML.Excel;
using G54.BLL.Common;
using G54.BLL.Common.Constants;
using G54.BLL.Common.Exceptions;
using G54.BLL.Common.Import.Reading;
using G54.BLL.Services;
using G54.DAL;
using G54.DAL.Entities;
using G54.DAL.Uow;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.Options;

namespace G54.UnitTests.Import;

public sealed class CampaignCustomerImportServiceTests
{
    // The header row of the template before phase 5: files made from it must keep importing.
    private static readonly string[] Headers = ["Customer CIF*", "Tên khách hàng*", "Số điện thoại", "Ghi chú"];

    private static (AppDbContext Db, CampaignCustomerImportService Service, Guid CampaignId) Create(
        BusinessCampaignStatus status = BusinessCampaignStatus.Running)
    {
        var options = new DbContextOptionsBuilder<AppDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .ConfigureWarnings(w => w.Ignore(InMemoryEventId.TransactionIgnoredWarning))
            .Options;
        var db = new AppDbContext(options);

        var objective = new BusinessObjective
        {
            Id = Guid.NewGuid(),
            Code = "OBJ-01",
            Name = "Mục tiêu thử nghiệm",
            StartDate = DateOnly.FromDateTime(DateTime.UtcNow),
            EndDate = DateOnly.FromDateTime(DateTime.UtcNow.AddMonths(3)),
            Status = BusinessObjectiveStatus.Active,
        };
        db.BusinessObjectives.Add(objective);

        var campaign = new BusinessCampaign
        {
            Id = Guid.NewGuid(),
            BusinessObjectiveId = objective.Id,
            Code = "CMP-01",
            Name = "Chiến dịch thử nghiệm",
            StartDate = DateOnly.FromDateTime(DateTime.UtcNow),
            EndDate = DateOnly.FromDateTime(DateTime.UtcNow.AddMonths(1)),
            Status = status,
        };
        db.BusinessCampaigns.Add(campaign);
        db.SaveChanges();

        var service = new CampaignCustomerImportService(
            new UnitOfWork(db),
            db,
            new ClosedXmlSheetReader(),
            Options.Create(new SystemParametersOptions()),
            CampaignTestAccess.All(db));
        return (db, service, campaign.Id);
    }

    private static MemoryStream Workbook(params (string Cif, string Name, string Phone, string Note)[] rows)
    {
        using var workbook = new XLWorkbook();
        var sheet = workbook.Worksheets.Add("Data");
        for (var c = 0; c < Headers.Length; c++)
        {
            sheet.Cell(1, c + 1).Value = Headers[c];
        }

        for (var i = 0; i < rows.Length; i++)
        {
            var r = rows[i];
            sheet.Cell(i + 2, 1).Value = r.Cif;
            sheet.Cell(i + 2, 2).Value = r.Name;
            sheet.Cell(i + 2, 3).Value = r.Phone;
            sheet.Cell(i + 2, 4).Value = r.Note;
        }

        var stream = new MemoryStream();
        workbook.SaveAs(stream);
        stream.Position = 0;
        return stream;
    }

    [Fact]
    public void GetTemplate_HasTheFourColumns()
    {
        var (_, service, _) = Create();

        var sheet = new ClosedXmlSheetReader().Read(new MemoryStream(service.GetTemplate()), 10);

        Assert.Equal(["Customer CIF", .. Headers[1..]], sheet.Headers);
    }

    [Fact]
    public async Task PreviewAsync_ValidFile_AllRowsCreate()
    {
        var (_, service, campaignId) = Create();

        var preview = await service.PreviewAsync(
            campaignId,
            "f.xlsx",
            Workbook(
                ("CIF-001", "Trần Văn An", "0901234567", "Khách VIP"),
                ("CIF-002", "Nguyễn Thị Bình", "", "")),
            Guid.NewGuid(), CancellationToken.None);

        Assert.Equal(2, preview.Summary.TotalRows);
        Assert.Equal(2, preview.Summary.Valid);
        Assert.Equal(0, preview.Summary.Invalid);
        Assert.Equal(2, preview.Summary.Create);
        Assert.All(preview.Rows, r => Assert.Equal("CREATE", r.Action));
    }

    [Fact]
    public async Task CommitAsync_ValidFile_CreatesRows()
    {
        var (db, service, campaignId) = Create();

        var result = await service.CommitAsync(
            campaignId,
            Workbook(("CIF-001", "Trần Văn An", "0901234567", "Khách VIP")),
            Guid.NewGuid(),
            CancellationToken.None);

        Assert.Equal(1, result.Created);
        Assert.Equal(0, result.Updated);
        Assert.Equal(0, result.Skipped);

        var customer = await db.CampaignCustomers.SingleAsync(c => c.CustomerCif == "CIF-001");
        Assert.Equal("Trần Văn An", customer.CustomerName);
        Assert.Equal("0901234567", customer.Phone);
        Assert.Equal("Khách VIP", customer.Note);
        Assert.Equal(campaignId, customer.BusinessCampaignId);
    }

    [Fact]
    public async Task PreviewAsync_MissingCifAndPhoneOrName_GivesRequiredFieldErrors()
    {
        var (_, service, campaignId) = Create();

        var preview = await service.PreviewAsync(
            campaignId,
            "f.xlsx",
            Workbook(
                ("", "Thiếu CIF", "", ""),
                ("CIF-010", "", "", "")),
            Guid.NewGuid(), CancellationToken.None);

        Assert.Equal(2, preview.Summary.Invalid);
        Assert.Contains(preview.Rows[0].Errors, e => e.Column == "Customer CIF" && e.Code == ErrorCodes.RequiredField);
        Assert.Contains(preview.Rows[1].Errors, e => e.Column == "Tên khách hàng*" && e.Code == ErrorCodes.RequiredField);
    }

    [Theory]
    [InlineData("abc-123")]
    [InlineData("123")] // only 3 digits, below the 9-digit minimum
    [InlineData("1234567890123456")] // 16 digits, above the 15-digit maximum
    public async Task PreviewAsync_BadPhone_GivesInvalidValueError(string phone)
    {
        var (_, service, campaignId) = Create();

        var preview = await service.PreviewAsync(
            campaignId, "f.xlsx", Workbook(("CIF-020", "Khách hàng", phone, "")), Guid.NewGuid(), CancellationToken.None);

        Assert.Contains(preview.Rows[0].Errors, e => e.Column == "Số điện thoại" && e.Code == ErrorCodes.DataImportInvalidValue);
    }

    [Fact]
    public async Task PreviewAsync_DuplicateCifInFile_FlagsSecondRow()
    {
        var (_, service, campaignId) = Create();

        var preview = await service.PreviewAsync(
            campaignId,
            "f.xlsx",
            Workbook(
                ("CIF-030", "Khách hàng A", "", ""),
                ("cif-030", "Khách hàng B", "", "")),
            Guid.NewGuid(), CancellationToken.None);

        Assert.Equal(1, preview.Summary.Valid);
        Assert.Equal(1, preview.Summary.Invalid);
        Assert.Contains(
            preview.Rows[1].Errors,
            e => e.Column == "Customer CIF" && e.Code == ErrorCodes.DataImportDuplicate && e.Message.Contains("dòng 2", StringComparison.Ordinal));
    }

    [Fact]
    public async Task CommitAsync_ExistingCif_UpdatesFieldsButKeepsAssigneeAndStatus()
    {
        var (db, service, campaignId) = Create();
        var assigneeId = Guid.NewGuid();
        db.CampaignCustomers.Add(new CampaignCustomer
        {
            Id = Guid.NewGuid(),
            BusinessCampaignId = campaignId,
            CustomerCif = "CIF-040",
            CustomerName = "Tên cũ",
            AssigneeEmployeeId = assigneeId,
            AssignedAt = DateTimeOffset.UtcNow,
            ContactStatus = CampaignContactStatus.Called,
            UpdatedAt = DateTimeOffset.UtcNow,
        });
        await db.SaveChangesAsync();

        var result = await service.CommitAsync(
            campaignId,
            Workbook(("CIF-040", "Tên mới", "0909999999", "Ghi chú mới")),
            Guid.NewGuid(),
            CancellationToken.None);

        Assert.Equal(0, result.Created);
        Assert.Equal(1, result.Updated);

        var customer = await db.CampaignCustomers.SingleAsync(c => c.CustomerCif == "CIF-040");
        Assert.Equal("Tên mới", customer.CustomerName);
        Assert.Equal("0909999999", customer.Phone);
        Assert.Equal("Ghi chú mới", customer.Note);
        Assert.Equal(assigneeId, customer.AssigneeEmployeeId);
        Assert.Equal(CampaignContactStatus.Called, customer.ContactStatus);
    }

    [Theory]
    [InlineData(BusinessCampaignStatus.Completed)]
    [InlineData(BusinessCampaignStatus.Cancelled)]
    [InlineData(BusinessCampaignStatus.Paused)]
    public async Task PreviewAsync_CampaignNotPlannedOrRunning_ThrowsCampaignNotRunning(BusinessCampaignStatus status)
    {
        var (_, service, campaignId) = Create(status);

        var exception = await Assert.ThrowsAsync<BusinessRuleException>(
            () => service.PreviewAsync(campaignId, "f.xlsx", Workbook(("CIF-050", "Khách hàng", "", "")), Guid.NewGuid(), CancellationToken.None));

        Assert.Equal(ErrorCodes.CampaignNotRunning, exception.ErrorCode);
    }

    [Fact]
    public async Task CommitAsync_PlannedCampaign_ImportsBeforeApproval()
    {
        var (db, service, campaignId) = Create(BusinessCampaignStatus.Planned);

        var result = await service.CommitAsync(campaignId, Workbook(("CIF-055", "Khách hàng", "", "")), Guid.NewGuid(), CancellationToken.None);

        Assert.Equal(1, result.Created);
        var customer = await db.CampaignCustomers.SingleAsync();
        Assert.Null(customer.AssigneeEmployeeId);
        Assert.Null(customer.WorkId);
    }

    [Fact]
    public async Task PreviewAsync_UnknownCampaign_ThrowsNotFound()
    {
        var (_, service, _) = Create();

        await Assert.ThrowsAsync<NotFoundException>(
            () => service.PreviewAsync(Guid.NewGuid(), "f.xlsx", Workbook(("CIF-060", "Khách hàng", "", "")), Guid.NewGuid(), CancellationToken.None));
    }

    [Fact]
    public async Task CommitAsync_MixOfValidAndInvalidRows_CommitsValidAndSkipsInvalid()
    {
        var (db, service, campaignId) = Create();

        var result = await service.CommitAsync(
            campaignId,
            Workbook(
                ("CIF-070", "Khách hàng hợp lệ", "", ""),
                ("", "Thiếu CIF", "", "")),
            Guid.NewGuid(),
            CancellationToken.None);

        Assert.Equal(1, result.Created);
        Assert.Equal(1, result.Skipped);
        Assert.Single(await db.CampaignCustomers.ToListAsync());
    }

    [Fact]
    public async Task CommitAsync_WhenZeroRowsAreValid_Throws422AndWritesNothing()
    {
        var (db, service, campaignId) = Create();

        var exception = await Assert.ThrowsAsync<BusinessRuleException>(
            () => service.CommitAsync(campaignId, Workbook(("", "", "", "Chỉ có ghi chú")), Guid.NewGuid(), CancellationToken.None));

        Assert.Equal("DATA_IMPORT_HAS_ERRORS", exception.ErrorCode);
        Assert.Empty(db.CampaignCustomers);
    }

    [Fact]
    public async Task CommitAsync_ExistingOpenLead_SyncsItsWork()
    {
        var (db, service, campaignId) = Create();
        var campaign = await db.BusinessCampaigns.SingleAsync(c => c.Id == campaignId);
        var workType = new WorkType { Id = Guid.NewGuid(), Code = "WT-01", Name = "Tiết kiệm", Status = RecordStatus.Active };
        db.WorkTypes.Add(workType);
        db.CampaignWorkTypes.Add(new CampaignWorkType { Id = Guid.NewGuid(), BusinessCampaignId = campaignId, WorkTypeId = workType.Id, UpdatedAt = DateTimeOffset.UtcNow });
        var assigneeId = Guid.NewGuid();
        var work = new Work
        {
            Id = Guid.NewGuid(),
            Code = "TSK-CMP-01-LEAD-0001",
            Title = "[Chiến dịch CMP-01] Tên cũ",
            Description = "Nguồn: chiến dịch CMP-01 - Chiến dịch thử nghiệm. Mã KH: CIF-080, Tên KH: Tên cũ. Sản phẩm: Tiết kiệm.",
            BusinessCampaignId = campaignId,
            WorkTypeId = workType.Id,
            AssigneeEmployeeId = assigneeId,
            CreatedBy = assigneeId,
            CustomerCif = "CIF-080",
            CustomerName = "Tên cũ",
            Status = WorkStatus.New,
            Priority = WorkPriority.Medium,
            PlannedStartDate = DateOnly.FromDateTime(DateTime.UtcNow),
            AssignedAt = DateTimeOffset.UtcNow,
            UpdatedAt = DateTimeOffset.UtcNow,
        };
        db.Works.Add(work);
        db.CampaignCustomers.Add(new CampaignCustomer
        {
            Id = Guid.NewGuid(),
            BusinessCampaignId = campaignId,
            CustomerCif = "CIF-080",
            CustomerName = "Tên cũ",
            AssigneeEmployeeId = assigneeId,
            AssignedAt = DateTimeOffset.UtcNow,
            ContactStatus = CampaignContactStatus.NotContacted,
            WorkId = work.Id,
            UpdatedAt = DateTimeOffset.UtcNow,
        });
        await db.SaveChangesAsync();

        var result = await service.CommitAsync(
            campaignId,
            Workbook(("CIF-080", "Tên mới", "0909999999", "Ghi chú mới")),
            Guid.NewGuid(),
            CancellationToken.None);

        Assert.Equal(1, result.Updated);
        var reloadedWork = await db.Works.SingleAsync(w => w.Id == work.Id);
        Assert.Equal("Tên mới", reloadedWork.CustomerName);
        Assert.Equal("[Chiến dịch CMP-01] Tên mới", reloadedWork.Title);
        Assert.Equal(
            "Nguồn: chiến dịch CMP-01 - Chiến dịch thử nghiệm. Mã KH: CIF-080, Tên KH: Tên mới. Sản phẩm: Tiết kiệm. Ghi chú: Ghi chú mới",
            reloadedWork.Description);
    }

    [Theory]
    [InlineData(CampaignContactStatus.Closed, WorkStatus.Submitted)]
    [InlineData(CampaignContactStatus.Lost, WorkStatus.Cancelled)]
    public async Task CommitAsync_ExistingFinalLead_IsSkipped_AndItsWorkIsUntouched(CampaignContactStatus status, WorkStatus workStatus)
    {
        var (db, service, campaignId) = Create();
        var workType = new WorkType { Id = Guid.NewGuid(), Code = "WT-02", Name = "Tiết kiệm", Status = RecordStatus.Active };
        db.WorkTypes.Add(workType);
        var assigneeId = Guid.NewGuid();
        var work = new Work
        {
            Id = Guid.NewGuid(),
            Code = "TSK-CMP-01-LEAD-0002",
            Title = "[Chiến dịch CMP-01] Tên gốc",
            Description = "Mô tả gốc",
            BusinessCampaignId = campaignId,
            WorkTypeId = workType.Id,
            AssigneeEmployeeId = assigneeId,
            CreatedBy = assigneeId,
            CustomerCif = "CIF-090",
            CustomerName = "Tên gốc",
            Status = workStatus,
            Priority = WorkPriority.Medium,
            PlannedStartDate = DateOnly.FromDateTime(DateTime.UtcNow),
            AssignedAt = DateTimeOffset.UtcNow,
            UpdatedAt = DateTimeOffset.UtcNow,
        };
        db.Works.Add(work);
        db.CampaignCustomers.Add(new CampaignCustomer
        {
            Id = Guid.NewGuid(),
            BusinessCampaignId = campaignId,
            CustomerCif = "CIF-090",
            CustomerName = "Tên gốc",
            AssigneeEmployeeId = assigneeId,
            AssignedAt = DateTimeOffset.UtcNow,
            ContactStatus = status,
            ClosedWorkTypeId = workType.Id,
            WorkId = work.Id,
            UpdatedAt = DateTimeOffset.UtcNow,
        });
        await db.SaveChangesAsync();

        var result = await service.CommitAsync(
            campaignId,
            Workbook(("CIF-090", "Tên mới bị bỏ qua", "0909999999", "Ghi chú mới")),
            Guid.NewGuid(),
            CancellationToken.None);

        Assert.Equal(0, result.Created);
        Assert.Equal(0, result.Updated);

        var reloadedCustomer = await db.CampaignCustomers.SingleAsync(c => c.CustomerCif == "CIF-090");
        Assert.Equal("Tên gốc", reloadedCustomer.CustomerName);
        var reloadedWork = await db.Works.SingleAsync(w => w.Id == work.Id);
        Assert.Equal("Tên gốc", reloadedWork.CustomerName);
        Assert.Equal("Mô tả gốc", reloadedWork.Description);
    }

    private static CampaignCustomer PhoneCustomer(Guid campaignId, string phone, CampaignContactStatus status = CampaignContactStatus.Called) => new()
    {
        Id = Guid.NewGuid(),
        BusinessCampaignId = campaignId,
        CustomerName = "Tên cũ",
        Phone = phone,
        AssigneeEmployeeId = Guid.NewGuid(),
        ContactStatus = status,
        UpdatedAt = DateTimeOffset.UtcNow,
    };

    [Fact]
    public async Task CommitAsync_RowWithoutCif_IsIdentifiedByItsNormalizedPhone()
    {
        var (db, service, campaignId) = Create();

        await service.CommitAsync(campaignId, Workbook(("", "Khách A", "+84 936 552 018", "")), Guid.NewGuid(), CancellationToken.None);
        var result = await service.CommitAsync(campaignId, Workbook(("", "Khách A mới", "0936 552 018", "")), Guid.NewGuid(), CancellationToken.None);

        Assert.Equal((0, 1), (result.Created, result.Updated));
        var customer = await db.CampaignCustomers.SingleAsync();
        Assert.Equal((null, "0936552018", "Khách A mới"), (customer.CustomerCif, customer.Phone, customer.CustomerName));
        Assert.Equal((customer.CustomerId!.Value, (string?)null, "0936552018"), (Assert.Single(db.Customers).Id, db.Customers.Single().Cif, db.Customers.Single().Phone));
    }

    [Fact]
    public async Task CommitAsync_RowWithCif_MatchedByPhone_GivesTheCustomerItsCif()
    {
        var (db, service, campaignId) = Create();
        var existing = PhoneCustomer(campaignId, "0901234567");
        var work = new Work { Id = Guid.NewGuid(), Code = "W", Title = "W", Status = WorkStatus.InProgress };
        existing.WorkId = work.Id;
        db.AddRange(existing, work);
        await db.SaveChangesAsync();

        var result = await service.CommitAsync(campaignId, Workbook(("cif-100", "Tên mới", "0901234567", "")), Guid.NewGuid(), CancellationToken.None);

        Assert.Equal((0, 1), (result.Created, result.Updated));
        var customer = await db.CampaignCustomers.Include(c => c.Work).SingleAsync();
        Assert.Equal(("CIF-100", "CIF-100", CampaignContactStatus.Called), (customer.CustomerCif, customer.Work!.CustomerCif, customer.ContactStatus));
        Assert.Equal((await db.Customers.SingleAsync(c => c.Cif == "CIF-100")).Id, customer.CustomerId);
    }

    [Fact]
    public async Task CommitAsync_PhoneOfACustomerWithACif_IsNotAMatch()
    {
        var (db, service, campaignId) = Create();
        var existing = PhoneCustomer(campaignId, "0901234567");
        existing.CustomerCif = "CIF-110";
        db.CampaignCustomers.Add(existing);
        await db.SaveChangesAsync();

        var result = await service.CommitAsync(campaignId, Workbook(("", "Khách khác", "0901234567", "")), Guid.NewGuid(), CancellationToken.None);

        Assert.Equal((1, 0), (result.Created, result.Updated));
    }

    [Fact]
    public async Task CommitAsync_TwoRowsWithTheSamePhone_TheRowWithoutCifTakesTheExistingCustomer()
    {
        var (db, service, campaignId) = Create();
        db.CampaignCustomers.Add(PhoneCustomer(campaignId, "0901234567"));
        await db.SaveChangesAsync();

        var result = await service.CommitAsync(
            campaignId,
            Workbook(("CIF-120", "Có CIF", "0901234567", ""), ("", "Không CIF", "0901234567", "")),
            Guid.NewGuid(), CancellationToken.None);

        Assert.Equal((1, 1), (result.Created, result.Updated));
        Assert.Equal("Không CIF", (await db.CampaignCustomers.SingleAsync(c => c.CustomerCif == null)).CustomerName);
    }

    [Fact]
    public async Task CommitAsync_LostCustomerMatchedByPhone_IsUntouched()
    {
        var (db, service, campaignId) = Create();
        db.CampaignCustomers.Add(PhoneCustomer(campaignId, "0901234567", CampaignContactStatus.Lost));
        await db.SaveChangesAsync();

        var result = await service.CommitAsync(campaignId, Workbook(("", "Tên mới", "0901234567", "")), Guid.NewGuid(), CancellationToken.None);

        Assert.Equal((0, 0), (result.Created, result.Updated));
        Assert.Equal("Tên cũ", (await db.CampaignCustomers.SingleAsync()).CustomerName);
    }

    [Fact]
    public async Task PreviewAsync_SamePhoneTwiceWithoutCif_FlagsSecondRow()
    {
        var (_, service, campaignId) = Create();

        var preview = await service.PreviewAsync(
            campaignId, "f.xlsx",
            Workbook(("", "Khách A", "0901234567", ""), ("", "Khách B", "+84901234567", ""), ("CIF-130", "Khách C", "0901234567", "")),
            Guid.NewGuid(), CancellationToken.None);

        Assert.Equal(["CREATE", "INVALID", "CREATE"], preview.Rows.Select(r => r.Action));
        Assert.Equal("Số điện thoại '0901234567' trùng với dòng 2.", Assert.Single(preview.Rows[1].Errors).Message);
    }
}
