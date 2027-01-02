using G54.BLL.Common;
using G54.BLL.Common.Constants;
using G54.BLL.Common.Exceptions;
using G54.BLL.Dtos.Campaign;
using G54.BLL.Dtos.Permission;
using G54.BLL.Services;
using G54.DAL;
using G54.DAL.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace G54.UnitTests;

/// <summary>Filters, tab counts and filter options of <c>GET /campaigns</c> (CAMPAIGN_CONTRACT.md §3.1).</summary>
public sealed class CampaignListFilterTests
{
    private static readonly Guid Branch = Guid.NewGuid();
    private static readonly Guid North = Guid.NewGuid();
    private static readonly Guid South = Guid.NewGuid();
    private static readonly Guid Other = Guid.NewGuid();
    private static readonly Guid Account = Guid.NewGuid();
    private static readonly Guid Savings = Guid.NewGuid();
    private static readonly Guid Cards = Guid.NewGuid();

    [Theory]
    [InlineData("tiet KIEM", "A")]
    [InlineData("Tiết kiệm", "A")]
    [InlineData("cmp-b", "B")]
    [InlineData("the", "B,C")]
    [InlineData("   ", "A,B,C")]
    public async Task SearchIgnoresCaseAndAccents(string search, string expected)
    {
        using var db = await SeedAsync(North);
        Assert.Equal(expected, await CodesAsync(db, "Branch", search));
    }

    [Fact]
    public async Task TabCountsFollowEveryFilterButTheStatus()
    {
        using var db = await SeedAsync(North);
        var result = await Service(db, "Branch").GetCampaignsAsync(
            null, "RUNNING", null, 1, 10, Account, new CampaignListFilter(WorkTypeId: Cards));

        Assert.Equal("B", Codes(result));
        Assert.Equal((2, 1, 0, 1), (result.Metrics.TotalCampaigns, result.Metrics.RunningCampaigns,
            result.Metrics.PlannedCampaigns, result.Metrics.CompletedCampaigns));
        Assert.Equal(1, result.PendingApprovalCount);
    }

    [Fact]
    public async Task ListIsOrderedByStatusBeforeTheLastUpdate()
    {
        using var db = await SeedAsync(North);
        foreach (var campaign in db.BusinessCampaigns)
        {
            campaign.UpdatedAt = new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero).AddDays(campaign.Code[4] - 'A');
        }

        await db.SaveChangesAsync();
        var result = await Service(db, "Branch").GetCampaignsAsync(null, null, null, 1, 10, Account);

        Assert.Equal(["CMP-A", "CMP-B", "CMP-C"], result.Campaigns.Items.Select(c => c.Code));
    }

    [Theory]
    [InlineData("2026-03-31", "2026-04-01", "A,B")] // the last day of A and the first day of B
    [InlineData("2026-07-01", null, "C")]
    [InlineData(null, "2026-01-01", "A")]
    public async Task PeriodKeepsTheCampaignsThatOverlapIt(string? from, string? to, string expected)
    {
        using var db = await SeedAsync(North);
        Assert.Equal(expected, await CodesAsync(db, "Branch", null, new CampaignListFilter(From: Day(from), To: Day(to))));
    }

    [Fact]
    public async Task ReversedPeriodIsRefused()
    {
        using var db = await SeedAsync(North);
        await Assert.ThrowsAsync<ValidationException>(() => CodesAsync(
            db, "Branch", null, new CampaignListFilter(From: new DateOnly(2026, 2, 2), To: new DateOnly(2026, 2, 1))));
    }

    [Fact]
    public async Task BranchReaderFiltersByTheUnitsOfTheBranch()
    {
        using var db = await SeedAsync(North);
        var result = await Service(db, "Branch").GetCampaignsAsync(null, null, null, 1, 10, Account);

        Assert.Equal(["Branch:BRANCH", "North:DEPARTMENT", "South:DEPARTMENT"], result.DepartmentOptions.Select(d => $"{d.Name}:{d.Level}"));
        Assert.Equal(["Cards", "Savings"], result.WorkTypeOptions.Select(t => t.Name));
        Assert.Equal(("South", "DEPARTMENT"), result.Campaigns.Items.Where(c => c.Code == "CMP-C")
            .Select(c => (c.OwnerDepartmentName!, c.OwnerDepartmentLevel!)).Single());
        Assert.Equal("C", await CodesAsync(db, "Branch", null, new CampaignListFilter(DepartmentId: South)));
        Assert.Equal("", await CodesAsync(db, "Branch", null, new CampaignListFilter(DepartmentId: Branch)));
        Assert.Equal("", await CodesAsync(db, "Branch", null, new CampaignListFilter(DepartmentId: Other)));
    }

    [Fact]
    public async Task DepartmentReaderNeverSeesAnotherDepartment()
    {
        using var db = await SeedAsync(South);
        var result = await Service(db, "Dept").GetCampaignsAsync(null, null, null, 1, 10, Account);

        Assert.Equal("C", Codes(result));
        Assert.Equal((1, 0), (result.Metrics.TotalCampaigns, result.PendingApprovalCount));
        Assert.Empty(result.DepartmentOptions);
        Assert.Equal(["Cards"], result.WorkTypeOptions.Select(t => t.Name));
        Assert.Equal("", await CodesAsync(db, "Dept", null, new CampaignListFilter(DepartmentId: North)));
    }

    [Fact]
    public async Task OwnScopeIsForbidden()
    {
        using var db = await SeedAsync(South);
        await Assert.ThrowsAsync<ForbiddenException>(() => CodesAsync(db, "Own", null));
    }

    [Fact]
    public async Task DetailNamesTheUnitAndTheSender()
    {
        using var db = await SeedAsync(North);
        var id = await db.BusinessCampaigns.Where(c => c.Code == "CMP-C").Select(c => c.Id).SingleAsync();
        var detail = await Service(db, "Branch").GetCampaignByIdAsync(id, Account);
        Assert.Equal(("South", "DEPARTMENT", "Người gửi"), (detail.OwnerDepartmentName, detail.OwnerDepartmentLevel, detail.CreatedByName));
    }

    [Theory]
    [InlineData(" Đặng ÁNH ", "dang anh")]
    [InlineData("", "")]
    public void FoldDropsAccents(string text, string expected) => Assert.Equal(expected, TextFold.Fold(text));

    private static DateOnly? Day(string? text) =>
        text is null ? null : DateOnly.Parse(text, System.Globalization.CultureInfo.InvariantCulture);

    private static CampaignService Service(AppDbContext db, string scope) => new(
        db, NullLogger<CampaignService>.Instance, TimeProvider.System,
        new CampaignAccess(db, new FakePermissionService(null, new UserPermissionDto("campaign", "read", scope, "CAMPAIGN_READ"))));

    private static async Task<string> CodesAsync(AppDbContext db, string scope, string? search, CampaignListFilter? filter = null) =>
        Codes(await Service(db, scope).GetCampaignsAsync(search, null, null, 1, 10, Account, filter));

    private static string Codes(CampaignListOverviewDto list) =>
        string.Join(',', list.Campaigns.Items.Select(c => c.Code[4..]).Order(StringComparer.Ordinal));

    /// <summary>A (planned, North), B (running, North), C (completed, South) and X of another branch.</summary>
    private static async Task<AppDbContext> SeedAsync(Guid readerDepartment)
    {
        var db = new AppDbContext(new DbContextOptionsBuilder<AppDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
        var now = DateTimeOffset.UtcNow;
        var objective = new BusinessObjective { Id = Guid.NewGuid(), Code = "OBJ", Name = "Objective", UpdatedAt = now };
        var sender = new Employee
        {
            Id = Guid.NewGuid(),
            EmployeeCode = "NV-1",
            FullName = "Người gửi",
            Email = "a@g54.test",
            DepartmentId = readerDepartment,
            Status = EmployeeStatus.Active,
            UpdatedAt = now,
        };
        db.AddRange(
            Unit(Branch, "Branch", DepartmentLevelType.Branch, null),
            Unit(North, "North", DepartmentLevelType.Department, Branch),
            Unit(South, "South", DepartmentLevelType.Department, Branch),
            Unit(Guid.NewGuid(), "Team", DepartmentLevelType.Team, North),
            Unit(Other, "Other", DepartmentLevelType.Branch, null),
            new WorkType { Id = Savings, Code = "S", Name = "Savings", UpdatedAt = now },
            new WorkType { Id = Cards, Code = "T", Name = "Cards", UpdatedAt = now },
            objective,
            sender,
            new Account { Id = Account, EmployeeId = sender.Id, Username = "a@g54.test", PasswordHash = "x", UpdatedAt = now });
        Add("A", "Tiết kiệm đầu năm", BusinessCampaignStatus.Planned, North, Savings, new(2026, 1, 1), new(2026, 3, 31));
        Add("B", "Mở thẻ", BusinessCampaignStatus.Running, North, Cards, new(2026, 4, 1), new(2026, 6, 30));
        Add("C", "Thẻ cuối năm", BusinessCampaignStatus.Completed, South, Cards, new(2026, 7, 1), new(2026, 12, 31));
        Add("X", "Nơi khác", BusinessCampaignStatus.Running, Other, Savings, new(2026, 1, 1), new(2026, 12, 31));
        await db.SaveChangesAsync();
        return db;

        Department Unit(Guid id, string name, DepartmentLevelType level, Guid? parent) => new()
        {
            Id = id,
            Code = name,
            Name = name,
            LevelType = level,
            ParentDepartmentId = parent,
            Status = RecordStatus.Active,
            UpdatedAt = now,
        };

        void Add(string code, string name, BusinessCampaignStatus status, Guid owner, Guid workType, DateOnly start, DateOnly end)
        {
            var campaign = new BusinessCampaign
            {
                Id = Guid.NewGuid(),
                Code = $"CMP-{code}",
                Name = name,
                Status = status,
                OwnerDepartmentId = owner,
                CreatedBy = sender.Id,
                BusinessObjectiveId = objective.Id,
                StartDate = start,
                EndDate = end,
                UpdatedAt = now,
            };
            db.Add(campaign);
            db.Add(new CampaignWorkType { Id = Guid.NewGuid(), BusinessCampaignId = campaign.Id, WorkTypeId = workType, UpdatedAt = now });
        }
    }
}
