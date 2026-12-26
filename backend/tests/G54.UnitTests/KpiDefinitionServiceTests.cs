using G54.BLL.Common.Constants;
using G54.BLL.Common.Exceptions;
using G54.BLL.Common.Models;
using G54.BLL.Dtos.KpiDefinition;
using G54.BLL.Services;
using G54.DAL;
using G54.DAL.Entities;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace G54.UnitTests;

public sealed class KpiDefinitionServiceTests
{
    private static AppDbContext CreateInMemoryDbContext()
    {
        var options = new DbContextOptionsBuilder<AppDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .Options;
        return new AppDbContext(options);
    }

    [Fact]
    public async Task GetKpisAsync_WithFilterAndPagination_ReturnsExpectedResults()
    {
        using var context = CreateInMemoryDbContext();
        var group = new KpiGroup
        {
            Id = Guid.NewGuid(),
            Code = "FIN",
            Name = "Finance",
            Status = KpiStatus.Active,
            UpdatedAt = DateTimeOffset.UtcNow,
        };
        await context.KpiGroups.AddAsync(group);

        var kpi1 = new KpiDefinition
        {
            Id = Guid.NewGuid(),
            KpiGroupId = group.Id,
            Code = "KPI-REV",
            Name = "Revenue",
            Unit = "VND",
            AggregationType = KpiAggregationType.Sum,
            Direction = KpiDirection.HigherBetter,
            Status = KpiStatus.Active,
            UpdatedAt = DateTimeOffset.UtcNow,
        };
        var kpi2 = new KpiDefinition
        {
            Id = Guid.NewGuid(),
            KpiGroupId = group.Id,
            Code = "KPI-COST",
            Name = "Operating Cost",
            Unit = "VND",
            AggregationType = KpiAggregationType.Sum,
            Direction = KpiDirection.LowerBetter,
            Status = KpiStatus.Draft,
            UpdatedAt = DateTimeOffset.UtcNow,
        };
        await context.KpiDefinitions.AddRangeAsync(kpi1, kpi2);
        await context.SaveChangesAsync();

        var service = new KpiDefinitionService(context);

        var filter = new KpiFilterDto
        {
            Status = "ACTIVE",
            Page = 1,
            PageSize = 10,
        };

        var result = await service.GetKpisAsync(filter);

        Assert.Equal(1, result.TotalCount);
        Assert.Single(result.Items);
        Assert.Equal("KPI-REV", result.Items[0].Code);
    }

    [Fact]
    public async Task GetKpiByIdAsync_ExistingId_ReturnsDto()
    {
        using var context = CreateInMemoryDbContext();
        var group = new KpiGroup
        {
            Id = Guid.NewGuid(),
            Code = "SALES",
            Name = "Sales",
            Status = KpiStatus.Active,
            UpdatedAt = DateTimeOffset.UtcNow,
        };
        await context.KpiGroups.AddAsync(group);

        var kpi = new KpiDefinition
        {
            Id = Guid.NewGuid(),
            KpiGroupId = group.Id,
            Code = "KPI-DEAL",
            Name = "Closed Deals",
            Unit = "Deals",
            AggregationType = KpiAggregationType.Sum,
            Direction = KpiDirection.HigherBetter,
            Status = KpiStatus.Active,
            UpdatedAt = DateTimeOffset.UtcNow,
        };
        await context.KpiDefinitions.AddAsync(kpi);
        await context.SaveChangesAsync();

        var service = new KpiDefinitionService(context);
        var result = await service.GetKpiByIdAsync(kpi.Id);

        Assert.NotNull(result);
        Assert.Equal(kpi.Id, result.Id);
        Assert.Equal("Sales", result.KpiGroupName);
    }

    [Fact]
    public async Task GetKpiByIdAsync_NonExistingId_ReturnsNull()
    {
        using var context = CreateInMemoryDbContext();
        var service = new KpiDefinitionService(context);

        var result = await service.GetKpiByIdAsync(Guid.NewGuid());
        Assert.Null(result);
    }

    [Fact]
    public async Task GetGroupOptionsAsync_ReturnsOnlyActiveGroups()
    {
        using var context = CreateInMemoryDbContext();
        var activeGroup = new KpiGroup
        {
            Id = Guid.NewGuid(),
            Code = "ACT",
            Name = "Active Group",
            Status = KpiStatus.Active,
            UpdatedAt = DateTimeOffset.UtcNow,
        };
        var inactiveGroup = new KpiGroup
        {
            Id = Guid.NewGuid(),
            Code = "INACT",
            Name = "Inactive Group",
            Status = KpiStatus.Inactive,
            UpdatedAt = DateTimeOffset.UtcNow,
        };
        await context.KpiGroups.AddRangeAsync(activeGroup, inactiveGroup);
        await context.SaveChangesAsync();

        var service = new KpiDefinitionService(context);
        var options = await service.GetGroupOptionsAsync();

        Assert.Single(options);
        Assert.Equal("ACT", options[0].Code);
    }

    [Fact]
    public async Task CreateKpiAsync_ValidData_CreatesAsDraft()
    {
        using var context = CreateInMemoryDbContext();
        var group = new KpiGroup
        {
            Id = Guid.NewGuid(),
            Code = "OPS",
            Name = "Operations",
            Status = KpiStatus.Active,
            UpdatedAt = DateTimeOffset.UtcNow,
        };
        await context.KpiGroups.AddAsync(group);
        await context.SaveChangesAsync();

        var service = new KpiDefinitionService(context);
        var dto = new KpiDefinitionSaveDto
        {
            KpiGroupId = group.Id,
            Code = "KPI-SLA",
            Name = "SLA Compliance",
            Description = "Percentage of requests handled within SLA",
            Unit = "%",
            AggregationType = "AVG",
            Direction = "HIGHER_BETTER",
            MaxAchievementPercent = 110,
        };

        var created = await service.CreateKpiAsync(dto);

        Assert.NotNull(created);
        Assert.Equal("KPI-SLA", created.Code);
        Assert.Equal("DRAFT", created.Status);
    }

    [Fact]
    public async Task CreateKpiAsync_DuplicateCode_ThrowsConflictException()
    {
        using var context = CreateInMemoryDbContext();
        var group = new KpiGroup
        {
            Id = Guid.NewGuid(),
            Code = "OPS",
            Name = "Operations",
            Status = KpiStatus.Active,
            UpdatedAt = DateTimeOffset.UtcNow,
        };
        var existingKpi = new KpiDefinition
        {
            Id = Guid.NewGuid(),
            KpiGroupId = group.Id,
            Code = "KPI-DUP",
            Name = "Duplicate Test",
            Unit = "%",
            AggregationType = KpiAggregationType.Sum,
            Direction = KpiDirection.HigherBetter,
            Status = KpiStatus.Draft,
            UpdatedAt = DateTimeOffset.UtcNow,
        };
        await context.KpiGroups.AddAsync(group);
        await context.KpiDefinitions.AddAsync(existingKpi);
        await context.SaveChangesAsync();

        var service = new KpiDefinitionService(context);
        var dto = new KpiDefinitionSaveDto
        {
            KpiGroupId = group.Id,
            Code = "KPI-DUP",
            Name = "Another Duplicate",
            Unit = "%",
            AggregationType = "SUM",
            Direction = "HIGHER_BETTER",
        };

        await Assert.ThrowsAsync<ConflictException>(() => service.CreateKpiAsync(dto));
    }

    [Fact]
    public async Task CreateKpiAsync_NonExistentGroup_ThrowsNotFoundException()
    {
        using var context = CreateInMemoryDbContext();
        var service = new KpiDefinitionService(context);

        var dto = new KpiDefinitionSaveDto
        {
            KpiGroupId = Guid.NewGuid(),
            Code = "KPI-NOGROUP",
            Name = "No Group",
            Unit = "%",
            AggregationType = "SUM",
            Direction = "HIGHER_BETTER",
        };

        await Assert.ThrowsAsync<NotFoundException>(() => service.CreateKpiAsync(dto));
    }

    [Fact]
    public async Task CreateKpiAsync_InvalidInput_ThrowsValidationException()
    {
        using var context = CreateInMemoryDbContext();
        var service = new KpiDefinitionService(context);

        var dto = new KpiDefinitionSaveDto
        {
            KpiGroupId = Guid.Empty,
            Code = "",
            Name = "",
            Unit = "",
        };

        await Assert.ThrowsAsync<ValidationException>(() => service.CreateKpiAsync(dto));
    }

    [Fact]
    public async Task UpdateKpiAsync_ValidData_UpdatesSuccessfully()
    {
        using var context = CreateInMemoryDbContext();
        var group = new KpiGroup
        {
            Id = Guid.NewGuid(),
            Code = "HR",
            Name = "Human Resources",
            Status = KpiStatus.Active,
            UpdatedAt = DateTimeOffset.UtcNow,
        };
        var kpi = new KpiDefinition
        {
            Id = Guid.NewGuid(),
            KpiGroupId = group.Id,
            Code = "KPI-HR-OLD",
            Name = "Old Name",
            Unit = "Persons",
            AggregationType = KpiAggregationType.Sum,
            Direction = KpiDirection.HigherBetter,
            Status = KpiStatus.Draft,
            UpdatedAt = DateTimeOffset.UtcNow,
        };
        await context.KpiGroups.AddAsync(group);
        await context.KpiDefinitions.AddAsync(kpi);
        await context.SaveChangesAsync();

        var service = new KpiDefinitionService(context);
        var updateDto = new KpiDefinitionSaveDto
        {
            KpiGroupId = group.Id,
            Code = "KPI-HR-NEW",
            Name = "New Name",
            Unit = "Persons",
            AggregationType = "SUM",
            Direction = "HIGHER_BETTER",
            MaxAchievementPercent = 105,
        };

        var updated = await service.UpdateKpiAsync(kpi.Id, updateDto);

        Assert.Equal("KPI-HR-NEW", updated.Code);
        Assert.Equal("New Name", updated.Name);
    }

    private static async Task<(KpiDefinitionService Service, KpiGroup Group)> SeedGroupAsync(AppDbContext context)
    {
        var group = new KpiGroup
        {
            Id = Guid.NewGuid(),
            Code = "CONV",
            Name = "Conversion",
            Status = KpiStatus.Active,
            UpdatedAt = DateTimeOffset.UtcNow,
        };
        await context.KpiGroups.AddAsync(group);
        await context.SaveChangesAsync();
        return (new KpiDefinitionService(context), group);
    }

    private static KpiDefinitionSaveDto ConversionDto(Guid groupId, string code, string? basis, decimal? unitSize, decimal? pointsPerUnit) => new()
    {
        KpiGroupId = groupId,
        Code = code,
        Name = code,
        Unit = "VND",
        AggregationType = "SUM",
        Direction = "HIGHER_BETTER",
        ConversionBasis = basis,
        UnitSize = unitSize,
        PointsPerUnit = pointsPerUnit,
    };

    [Fact]
    public async Task CreateKpiAsync_ConversionOmitted_DefaultsToCountUnitSizeOne()
    {
        using var context = CreateInMemoryDbContext();
        var (service, group) = await SeedGroupAsync(context);

        var created = await service.CreateKpiAsync(ConversionDto(group.Id, "KPI-DEF", null, null, null));

        Assert.Equal("COUNT", created.ConversionBasis);
        Assert.Equal(1m, created.UnitSize);
        Assert.Equal(1m, created.PointsPerUnit);
    }

    [Fact]
    public async Task CreateKpiAsync_AmountWithUnitSize_PersistsAndReturnsValues()
    {
        using var context = CreateInMemoryDbContext();
        var (service, group) = await SeedGroupAsync(context);

        var created = await service.CreateKpiAsync(ConversionDto(group.Id, "KPI-AMT", " amount ", 500_000_000m, 10m));

        Assert.Equal("AMOUNT", created.ConversionBasis);
        Assert.Equal(500_000_000m, created.UnitSize);
        Assert.Equal(10m, created.PointsPerUnit);
        var stored = await context.KpiDefinitions.SingleAsync(k => k.Id == created.Id);
        Assert.Equal(KpiValueSource.Amount, stored.ConversionBasis);
        Assert.Equal(500_000_000m, stored.UnitSize);
        Assert.Equal(10m, stored.PointsPerUnit);
    }

    [Fact]
    public async Task CreateKpiAsync_UnknownConversionBasis_ThrowsValidationException()
    {
        using var context = CreateInMemoryDbContext();
        var (service, group) = await SeedGroupAsync(context);

        await Assert.ThrowsAsync<ValidationException>(
            () => service.CreateKpiAsync(ConversionDto(group.Id, "KPI-BAD", "WEIGHT", 1m, 1m)));
        Assert.Empty(context.KpiDefinitions);
    }

    [Fact]
    public async Task UpdateKpiAsync_ConversionProvided_ReplacesStoredValues()
    {
        using var context = CreateInMemoryDbContext();
        var (service, group) = await SeedGroupAsync(context);
        var created = await service.CreateKpiAsync(ConversionDto(group.Id, "KPI-UPD", "COUNT", 1m, 30m));

        var updated = await service.UpdateKpiAsync(
            created.Id, ConversionDto(group.Id, "KPI-UPD", "AMOUNT", 1_000_000m, 2m));

        Assert.Equal("AMOUNT", updated.ConversionBasis);
        Assert.Equal(1_000_000m, updated.UnitSize);
        Assert.Equal(2m, updated.PointsPerUnit);
    }

    [Fact]
    public async Task UpdateKpiAsync_ConversionOmitted_KeepsStoredValues()
    {
        using var context = CreateInMemoryDbContext();
        var (service, group) = await SeedGroupAsync(context);
        var created = await service.CreateKpiAsync(ConversionDto(group.Id, "KPI-KEEP", "AMOUNT", 1_000_000m, 3m));

        var updated = await service.UpdateKpiAsync(created.Id, ConversionDto(group.Id, "KPI-KEEP", null, null, null));

        Assert.Equal("AMOUNT", updated.ConversionBasis);
        Assert.Equal(1_000_000m, updated.UnitSize);
        Assert.Equal(3m, updated.PointsPerUnit);
    }

    [Fact]
    public async Task UpdateKpiAsync_UnknownConversionBasis_ThrowsAndKeepsStoredValues()
    {
        using var context = CreateInMemoryDbContext();
        var (service, group) = await SeedGroupAsync(context);
        var created = await service.CreateKpiAsync(ConversionDto(group.Id, "KPI-BAD2", "COUNT", 1m, 1m));

        await Assert.ThrowsAsync<ValidationException>(
            () => service.UpdateKpiAsync(created.Id, ConversionDto(group.Id, "KPI-BAD2", "X", 5m, 5m)));

        var stored = await context.KpiDefinitions.AsNoTracking().SingleAsync(k => k.Id == created.Id);
        Assert.Equal(KpiValueSource.Count, stored.ConversionBasis);
        Assert.Equal(1m, stored.UnitSize);
    }

    [Theory]
    [InlineData(EvaluationProfileStatus.Draft, true)]
    [InlineData(EvaluationProfileStatus.Active, true)]
    [InlineData(EvaluationProfileStatus.PendingApproval, true)]
    [InlineData(EvaluationProfileStatus.Inactive, false)]
    public async Task UpdateKpiAsync_RemovingPositionChecksProfilesUsingTheKpi(
        EvaluationProfileStatus status, bool blocksRemoval)
    {
        using var context = CreateInMemoryDbContext();
        var group = new KpiGroup
        {
            Id = Guid.NewGuid(),
            Code = "SALES",
            Name = "Sales",
            Status = KpiStatus.Active,
        };
        var position = new JobPosition
        {
            Id = Guid.NewGuid(),
            Code = "SALES",
            Title = "Sales",
            Status = RecordStatus.Active,
        };
        var kpi = new KpiDefinition
        {
            Id = Guid.NewGuid(),
            KpiGroupId = group.Id,
            Code = "KPI-SALES",
            Name = "Sales KPI",
            Unit = "VND",
            AggregationType = KpiAggregationType.Sum,
            Direction = KpiDirection.HigherBetter,
            Status = KpiStatus.Active,
            JobPositions = [position],
        };
        var profile = new EvaluationProfile
        {
            Id = Guid.NewGuid(),
            JobPositionId = position.Id,
            Code = "EP-SALES",
            Name = "Sales profile",
            Status = status,
        };
        context.AddRange(group, kpi, profile, new EvaluationProfileItem
        {
            Id = Guid.NewGuid(),
            EvaluationProfileId = profile.Id,
            KpiDefinitionId = kpi.Id,
            WeightPercent = 100m,
        });
        await context.SaveChangesAsync();
        context.ChangeTracker.Clear();
        var service = new KpiDefinitionService(context);
        var dto = new KpiDefinitionSaveDto
        {
            KpiGroupId = group.Id,
            Code = kpi.Code,
            Name = kpi.Name,
            Unit = kpi.Unit,
            AggregationType = "SUM",
            Direction = "HIGHER_BETTER",
            JobPositionIds = [],
        };

        if (blocksRemoval)
        {
            var exception = await Assert.ThrowsAsync<ConflictException>(() => service.UpdateKpiAsync(kpi.Id, dto));
            Assert.Equal(409, exception.StatusCode);
            Assert.Equal(ErrorCodes.KpiPositionInUse, exception.ErrorCode);
            Assert.Contains(profile.Code, exception.Message, StringComparison.Ordinal);
            var stored = await service.GetKpiByIdAsync(kpi.Id);
            Assert.NotNull(stored?.JobPositions);
            Assert.Equal(position.Id, Assert.Single(stored.JobPositions).Id);
        }
        else
        {
            var updated = await service.UpdateKpiAsync(kpi.Id, dto);
            Assert.NotNull(updated.JobPositions);
            Assert.Empty(updated.JobPositions);
        }
    }

    [Fact]
    public async Task ChangeStatusAsync_ValidStatus_UpdatesStatus()
    {
        using var context = CreateInMemoryDbContext();
        var group = new KpiGroup
        {
            Id = Guid.NewGuid(),
            Code = "GRP",
            Name = "Group",
            Status = KpiStatus.Active,
            UpdatedAt = DateTimeOffset.UtcNow,
        };
        var kpi = new KpiDefinition
        {
            Id = Guid.NewGuid(),
            KpiGroupId = group.Id,
            Code = "KPI-STATUS",
            Name = "Status Test",
            Unit = "pts",
            AggregationType = KpiAggregationType.Sum,
            Direction = KpiDirection.HigherBetter,
            Status = KpiStatus.Active,
            UpdatedAt = DateTimeOffset.UtcNow,
        };
        await context.KpiGroups.AddAsync(group);
        await context.KpiDefinitions.AddAsync(kpi);
        await context.SaveChangesAsync();

        var service = new KpiDefinitionService(context);
        await service.ChangeStatusAsync(Guid.NewGuid(), kpi.Id, new KpiStatusDto { Status = "INACTIVE" });

        var updated = await context.KpiDefinitions.FindAsync(kpi.Id);
        Assert.NotNull(updated);
        Assert.Equal(KpiStatus.Inactive, updated.Status);
    }

    [Fact]
    public async Task SubmitBatchAsync_SubmitsDraftAndRejected_SkipsIneligible_AndSendsOneSummaryNotification()
    {
        using var context = CreateInMemoryDbContext();
        var dept = new Department
        {
            Id = Guid.NewGuid(),
            Code = "BRANCH",
            Name = "Branch",
            Status = RecordStatus.Active,
            UpdatedAt = DateTimeOffset.UtcNow,
        };
        var pos = new JobPosition
        {
            Id = Guid.NewGuid(),
            Code = "POS1",
            Title = "Pos 1",
            Status = RecordStatus.Active,
            UpdatedAt = DateTimeOffset.UtcNow,
        };
        var adminEmp = new Employee
        {
            Id = Guid.NewGuid(),
            EmployeeCode = "ADM01",
            FullName = "Admin User",
            Email = "adm@local",
            DepartmentId = dept.Id,
            JobPositionId = pos.Id,
            HireDate = new DateOnly(2026, 1, 1),
            Status = EmployeeStatus.Active,
            UpdatedAt = DateTimeOffset.UtcNow,
        };
        var bmEmp = new Employee
        {
            Id = Guid.NewGuid(),
            EmployeeCode = "BM01",
            FullName = "Branch Manager",
            Email = "bm@local",
            DepartmentId = dept.Id,
            JobPositionId = pos.Id,
            HireDate = new DateOnly(2026, 1, 1),
            Status = EmployeeStatus.Active,
            UpdatedAt = DateTimeOffset.UtcNow,
        };
        var adminAcc = new Account
        {
            Id = Guid.NewGuid(),
            EmployeeId = adminEmp.Id,
            Username = "adm@local",
            PasswordHash = "x",
            UpdatedAt = DateTimeOffset.UtcNow,
        };
        var bmAcc = new Account
        {
            Id = Guid.NewGuid(),
            EmployeeId = bmEmp.Id,
            Username = "bm@local",
            PasswordHash = "x",
            UpdatedAt = DateTimeOffset.UtcNow,
        };
        var bmRole = new Role
        {
            Id = Guid.NewGuid(),
            Code = RoleCodes.BranchManager,
            Name = "Branch Manager",
            Status = RecordStatus.Active,
            UpdatedAt = DateTimeOffset.UtcNow,
        };
        var group = new KpiGroup
        {
            Id = Guid.NewGuid(),
            Code = "GRP",
            Name = "Group",
            Status = KpiStatus.Active,
            UpdatedAt = DateTimeOffset.UtcNow,
        };
        var draftKpi = new KpiDefinition
        {
            Id = Guid.NewGuid(),
            KpiGroupId = group.Id,
            Code = "KPI-DRAFT",
            Name = "Draft KPI",
            Unit = "VND",
            AggregationType = KpiAggregationType.Sum,
            Direction = KpiDirection.HigherBetter,
            Status = KpiStatus.Draft,
            UpdatedAt = DateTimeOffset.UtcNow,
        };
        var rejectedKpi = new KpiDefinition
        {
            Id = Guid.NewGuid(),
            KpiGroupId = group.Id,
            Code = "KPI-REJ",
            Name = "Rejected KPI",
            Unit = "VND",
            AggregationType = KpiAggregationType.Sum,
            Direction = KpiDirection.HigherBetter,
            Status = KpiStatus.Rejected,
            RejectReason = "Need fix",
            UpdatedAt = DateTimeOffset.UtcNow,
        };
        var activeKpi = new KpiDefinition
        {
            Id = Guid.NewGuid(),
            KpiGroupId = group.Id,
            Code = "KPI-ACT",
            Name = "Active KPI",
            Unit = "VND",
            AggregationType = KpiAggregationType.Sum,
            Direction = KpiDirection.HigherBetter,
            Status = KpiStatus.Active,
            UpdatedAt = DateTimeOffset.UtcNow,
        };

        await context.Departments.AddAsync(dept);
        await context.JobPositions.AddAsync(pos);
        await context.Employees.AddRangeAsync(adminEmp, bmEmp);
        await context.Accounts.AddRangeAsync(adminAcc, bmAcc);
        await context.Roles.AddAsync(bmRole);
        await context.UserRoles.AddAsync(new UserRole { AccountId = bmAcc.Id, RoleId = bmRole.Id, UpdatedAt = DateTimeOffset.UtcNow });
        await context.KpiGroups.AddAsync(group);
        await context.KpiDefinitions.AddRangeAsync(draftKpi, rejectedKpi, activeKpi);
        await context.SaveChangesAsync();

        var notifier = new RecordingNotifier();
        var service = new KpiDefinitionService(context, notifier: notifier);
        var missingId = Guid.NewGuid();

        var result = await service.SubmitBatchAsync(
            adminAcc.Id,
            new SubmitBatchRequestDto { Ids = [draftKpi.Id, draftKpi.Id, rejectedKpi.Id, activeKpi.Id, missingId] });

        Assert.Equal(2, result.SucceededCount);
        Assert.Equal(2, result.FailedCount);
        Assert.Equal([draftKpi.Id, rejectedKpi.Id], result.SucceededIds);
        Assert.Contains(result.Failed, f => f.Id == activeKpi.Id && f.Code == "KPI-ACT");
        Assert.Contains(result.Failed, f => f.Id == missingId && f.Code is null);

        var reloadedDraft = await context.KpiDefinitions.FindAsync(draftKpi.Id);
        var reloadedRejected = await context.KpiDefinitions.FindAsync(rejectedKpi.Id);
        Assert.Equal(KpiStatus.PendingApproval, reloadedDraft!.Status);
        Assert.Equal(adminEmp.Id, reloadedDraft.SubmittedBy);
        Assert.Equal(KpiStatus.PendingApproval, reloadedRejected!.Status);
        Assert.Null(reloadedRejected.RejectReason);

        var draftNote = Assert.Single(notifier.Drafts);
        Assert.Equal(bmEmp.Id, draftNote.RecipientEmployeeId);
        Assert.Contains("2 KPI", draftNote.Title);
    }

    [Fact]
    public async Task SubmitBatchAsync_EmptyOrTooManyIds_ThrowsValidationException()
    {
        using var context = CreateInMemoryDbContext();
        var service = new KpiDefinitionService(context);

        await Assert.ThrowsAsync<ValidationException>(
            () => service.SubmitBatchAsync(Guid.NewGuid(), new SubmitBatchRequestDto { Ids = [] }));

        var tooMany = Enumerable.Range(0, 101).Select(_ => Guid.NewGuid()).ToList();
        await Assert.ThrowsAsync<ValidationException>(
            () => service.SubmitBatchAsync(Guid.NewGuid(), new SubmitBatchRequestDto { Ids = tooMany }));
    }

    private sealed class FixedTime(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now;
    }

    [Fact]
    public async Task DeactivateBatchAsync_SetsCurrentQuarterForEligibleKpis_BlocksFutureActiveSameYear_AndNotifiesBm()
    {
        using var context = CreateInMemoryDbContext();
        var dept = new Department { Id = Guid.NewGuid(), Code = "OPS", Name = "Ops", Status = RecordStatus.Active, UpdatedAt = DateTimeOffset.UtcNow };
        var pos = new JobPosition { Id = Guid.NewGuid(), Code = "TL", Title = "Teller", Status = RecordStatus.Active, UpdatedAt = DateTimeOffset.UtcNow };
        var adminEmp = new Employee { Id = Guid.NewGuid(), EmployeeCode = "ADM", FullName = "Admin", Email = "adm@g54.test", DepartmentId = dept.Id, JobPositionId = pos.Id, Status = EmployeeStatus.Active, UpdatedAt = DateTimeOffset.UtcNow };
        var bmEmp = new Employee { Id = Guid.NewGuid(), EmployeeCode = "BM", FullName = "Manager", Email = "bm@g54.test", DepartmentId = dept.Id, JobPositionId = pos.Id, Status = EmployeeStatus.Active, UpdatedAt = DateTimeOffset.UtcNow };
        var adminAcc = new Account { Id = Guid.NewGuid(), EmployeeId = adminEmp.Id, Username = "adm", PasswordHash = "hash", UpdatedAt = DateTimeOffset.UtcNow };
        var bmAcc = new Account { Id = Guid.NewGuid(), EmployeeId = bmEmp.Id, Username = "bm", PasswordHash = "hash", UpdatedAt = DateTimeOffset.UtcNow };
        var bmRole = new Role { Id = Guid.NewGuid(), Code = "BRANCH_MANAGER", Name = "BM", UpdatedAt = DateTimeOffset.UtcNow };
        var group = new KpiGroup { Id = Guid.NewGuid(), Code = "GRP", Name = "Group", Status = KpiStatus.Active, UpdatedAt = DateTimeOffset.UtcNow };

        var q1 = new EvaluationPeriod { Id = Guid.NewGuid(), Code = "2027-Q1", Name = "Q1/2027", PeriodType = PeriodType.Quarter, StartDate = new DateOnly(2027, 1, 1), EndDate = new DateOnly(2027, 3, 31), Status = PeriodStatus.Open, UpdatedAt = DateTimeOffset.UtcNow };
        var q2 = new EvaluationPeriod { Id = Guid.NewGuid(), Code = "2027-Q2", Name = "Q2/2027", PeriodType = PeriodType.Quarter, StartDate = new DateOnly(2027, 4, 1), EndDate = new DateOnly(2027, 6, 30), Status = PeriodStatus.Open, UpdatedAt = DateTimeOffset.UtcNow };
        var nextYearQ1 = new EvaluationPeriod { Id = Guid.NewGuid(), Code = "2028-Q1", Name = "Q1/2028", PeriodType = PeriodType.Quarter, StartDate = new DateOnly(2028, 1, 1), EndDate = new DateOnly(2028, 3, 31), Status = PeriodStatus.Open, UpdatedAt = DateTimeOffset.UtcNow };

        KpiDefinition MakeKpi(string code, KpiStatus status = KpiStatus.Active, Guid? effectiveTo = null) => new()
        {
            Id = Guid.NewGuid(),
            KpiGroupId = group.Id,
            Code = code,
            Name = code,
            Unit = "VND",
            AggregationType = KpiAggregationType.Sum,
            Direction = KpiDirection.HigherBetter,
            Status = status,
            EffectiveToPeriodId = effectiveTo,
            UpdatedAt = DateTimeOffset.UtcNow,
        };

        var eligibleDraftAndNextYear = MakeKpi("KPI-OK");
        var blockedFutureActive = MakeKpi("KPI-BLK");
        var alreadyStopping = MakeKpi("KPI-STOP", effectiveTo: q1.Id);
        var draftKpi = MakeKpi("KPI-DRF", KpiStatus.Draft);

        await context.Departments.AddAsync(dept);
        await context.JobPositions.AddAsync(pos);
        await context.Employees.AddRangeAsync(adminEmp, bmEmp);
        await context.Accounts.AddRangeAsync(adminAcc, bmAcc);
        await context.Roles.AddAsync(bmRole);
        await context.UserRoles.AddAsync(new UserRole { AccountId = bmAcc.Id, RoleId = bmRole.Id, UpdatedAt = DateTimeOffset.UtcNow });
        await context.KpiGroups.AddAsync(group);
        await context.EvaluationPeriods.AddRangeAsync(q1, q2, nextYearQ1);
        await context.KpiDefinitions.AddRangeAsync(eligibleDraftAndNextYear, blockedFutureActive, alreadyStopping, draftKpi);
        await context.TargetAssignments.AddRangeAsync(
            new TargetAssignment { Id = Guid.NewGuid(), KpiDefinitionId = eligibleDraftAndNextYear.Id, EvaluationPeriodId = q2.Id, TargetValue = 10, Status = TargetAssignmentStatus.Draft, Version = 1, TargetKind = TargetKinds.Primary, UpdatedAt = DateTimeOffset.UtcNow },
            new TargetAssignment { Id = Guid.NewGuid(), KpiDefinitionId = eligibleDraftAndNextYear.Id, EvaluationPeriodId = nextYearQ1.Id, TargetValue = 10, Status = TargetAssignmentStatus.Active, Version = 1, TargetKind = TargetKinds.Primary, UpdatedAt = DateTimeOffset.UtcNow },
            new TargetAssignment { Id = Guid.NewGuid(), KpiDefinitionId = blockedFutureActive.Id, EvaluationPeriodId = q2.Id, TargetValue = 10, Status = TargetAssignmentStatus.Active, Version = 1, TargetKind = TargetKinds.Primary, UpdatedAt = DateTimeOffset.UtcNow });
        await context.SaveChangesAsync();

        var notifier = new RecordingNotifier();
        var service = new KpiDefinitionService(context, new FixedTime(new DateTimeOffset(2027, 2, 15, 0, 0, 0, TimeSpan.Zero)), notifier);

        var page = await service.GetKpisAsync(new KpiFilterDto { Page = 1, PageSize = 20 });
        var okDto = Assert.Single(page.Items, x => x.Code == "KPI-OK");
        var blkDto = Assert.Single(page.Items, x => x.Code == "KPI-BLK");
        var stopDto = Assert.Single(page.Items, x => x.Code == "KPI-STOP");
        Assert.True(okDto.CanDeactivateFromNextPeriod);
        Assert.Equal("2027-Q1", okDto.CurrentQuarterCode);
        Assert.False(blkDto.CanDeactivateFromNextPeriod);
        Assert.Equal(["2027-Q2"], blkDto.FutureActiveTargetPeriods);
        Assert.False(stopDto.CanDeactivateFromNextPeriod);

        var result = await service.DeactivateBatchAsync(
            adminAcc.Id,
            new DeactivateKpiBatchRequestDto
            {
                Ids = [eligibleDraftAndNextYear.Id, blockedFutureActive.Id, alreadyStopping.Id, draftKpi.Id],
                Reason = "Ngừng theo định hướng quý tới",
            });

        Assert.Equal(1, result.SucceededCount);
        Assert.Equal(3, result.FailedCount);
        Assert.Equal([eligibleDraftAndNextYear.Id], result.SucceededIds);
        Assert.Contains(result.Failed, f => f.Code == "KPI-BLK" && f.Message.Contains("2027-Q2"));
        Assert.Contains(result.Failed, f => f.Code == "KPI-STOP");
        Assert.Contains(result.Failed, f => f.Code == "KPI-DRF");

        var reloadedOk = await context.KpiDefinitions.FindAsync(eligibleDraftAndNextYear.Id);
        Assert.Equal(KpiStatus.Active, reloadedOk!.Status);
        Assert.Equal(q1.Id, reloadedOk.EffectiveToPeriodId);

        var note = Assert.Single(notifier.Drafts);
        Assert.Equal(bmEmp.Id, note.RecipientEmployeeId);
        Assert.Contains("2027-Q1", note.Title);
        Assert.Contains("Ngừng theo định hướng quý tới", note.Body);
    }

    [Fact]
    public async Task DeactivateBatchAsync_MissingReason_OrNoCurrentQuarter_ThrowsExpectedException()
    {
        using var context = CreateInMemoryDbContext();
        var dept = new Department { Id = Guid.NewGuid(), Code = "OPS", Name = "Ops", Status = RecordStatus.Active, UpdatedAt = DateTimeOffset.UtcNow };
        var pos = new JobPosition { Id = Guid.NewGuid(), Code = "TL", Title = "Teller", Status = RecordStatus.Active, UpdatedAt = DateTimeOffset.UtcNow };
        var adminEmp = new Employee { Id = Guid.NewGuid(), EmployeeCode = "ADM", FullName = "Admin", Email = "adm@g54.test", DepartmentId = dept.Id, JobPositionId = pos.Id, Status = EmployeeStatus.Active, UpdatedAt = DateTimeOffset.UtcNow };
        var adminAcc = new Account { Id = Guid.NewGuid(), EmployeeId = adminEmp.Id, Username = "adm", PasswordHash = "hash", UpdatedAt = DateTimeOffset.UtcNow };
        await context.Departments.AddAsync(dept);
        await context.JobPositions.AddAsync(pos);
        await context.Employees.AddAsync(adminEmp);
        await context.Accounts.AddAsync(adminAcc);
        await context.SaveChangesAsync();

        var service = new KpiDefinitionService(context, new FixedTime(new DateTimeOffset(2027, 2, 15, 0, 0, 0, TimeSpan.Zero)));

        await Assert.ThrowsAsync<ValidationException>(
            () => service.DeactivateBatchAsync(adminAcc.Id, new DeactivateKpiBatchRequestDto { Ids = [Guid.NewGuid()], Reason = "   " }));

        await Assert.ThrowsAsync<ConflictException>(
            () => service.DeactivateBatchAsync(adminAcc.Id, new DeactivateKpiBatchRequestDto { Ids = [Guid.NewGuid()], Reason = "Stop" }));
    }

    [Fact]
    public async Task DirectCreateAndUpdate_CreatesActive_AutoApprovesPending_BlocksArchived_AndPreservesInactive()
    {
        using var context = CreateInMemoryDbContext();
        var dept = new Department { Id = Guid.NewGuid(), Code = "OPS", Name = "Ops", Status = RecordStatus.Active, UpdatedAt = DateTimeOffset.UtcNow };
        var pos = new JobPosition { Id = Guid.NewGuid(), Code = "TL", Title = "Teller", Status = RecordStatus.Active, UpdatedAt = DateTimeOffset.UtcNow };
        var adminEmp = new Employee { Id = Guid.NewGuid(), EmployeeCode = "ADM", FullName = "Admin", Email = "adm@g54.test", DepartmentId = dept.Id, JobPositionId = pos.Id, Status = EmployeeStatus.Active, UpdatedAt = DateTimeOffset.UtcNow };
        var bmEmp = new Employee { Id = Guid.NewGuid(), EmployeeCode = "BM", FullName = "Manager", Email = "bm@g54.test", DepartmentId = dept.Id, JobPositionId = pos.Id, Status = EmployeeStatus.Active, UpdatedAt = DateTimeOffset.UtcNow };
        var bmAcc = new Account { Id = Guid.NewGuid(), EmployeeId = bmEmp.Id, Username = "bm", PasswordHash = "hash", UpdatedAt = DateTimeOffset.UtcNow };
        var group = new KpiGroup { Id = Guid.NewGuid(), Code = "GRP", Name = "Group", Status = KpiStatus.Active, UpdatedAt = DateTimeOffset.UtcNow };
        var archived = new KpiDefinition
        {
            Id = Guid.NewGuid(),
            KpiGroupId = group.Id,
            Code = "KPI-ARC",
            Name = "Archived",
            Unit = "VND",
            AggregationType = KpiAggregationType.Sum,
            Direction = KpiDirection.HigherBetter,
            Status = KpiStatus.Archived,
            UpdatedAt = DateTimeOffset.UtcNow,
        };
        var inactive = new KpiDefinition
        {
            Id = Guid.NewGuid(),
            KpiGroupId = group.Id,
            Code = "KPI-INACT",
            Name = "Inactive",
            Unit = "VND",
            AggregationType = KpiAggregationType.Sum,
            Direction = KpiDirection.HigherBetter,
            Status = KpiStatus.Inactive,
            UpdatedAt = DateTimeOffset.UtcNow,
        };
        var pending = new KpiDefinition
        {
            Id = Guid.NewGuid(),
            KpiGroupId = group.Id,
            Code = "KPI-PEND",
            Name = "Pending",
            Unit = "VND",
            AggregationType = KpiAggregationType.Sum,
            Direction = KpiDirection.HigherBetter,
            Status = KpiStatus.PendingApproval,
            SubmittedBy = adminEmp.Id,
            RejectReason = "Old note",
            UpdatedAt = DateTimeOffset.UtcNow,
        };

        await context.Departments.AddAsync(dept);
        await context.JobPositions.AddAsync(pos);
        await context.Employees.AddRangeAsync(adminEmp, bmEmp);
        await context.Accounts.AddAsync(bmAcc);
        await context.KpiGroups.AddAsync(group);
        await context.KpiDefinitions.AddRangeAsync(archived, inactive, pending);
        await context.SaveChangesAsync();

        var notifier = new RecordingNotifier();
        var service = new KpiDefinitionService(context, notifier: notifier);

        KpiDefinitionSaveDto MakeSave(string code, string name) => new()
        {
            KpiGroupId = group.Id,
            Code = code,
            Name = name,
            Unit = "VND",
            AggregationType = "SUM",
            Direction = "HIGHER_BETTER",
            JobPositionIds = [pos.Id],
        };

        var created = await service.CreateDirectAsync(bmAcc.Id, MakeSave("KPI-BM-NEW", "Direct KPI"));
        Assert.Equal("ACTIVE", created.Status);

        var updatedPending = await service.UpdateDirectAsync(bmAcc.Id, pending.Id, MakeSave("KPI-PEND", "Pending Updated"));
        Assert.Equal("ACTIVE", updatedPending.Status);
        Assert.Null(updatedPending.RejectReason);
        Assert.Single(notifier.Drafts, n => n.RecipientEmployeeId == adminEmp.Id && n.Type == NotificationType.KpiApproved);

        var updatedInactive = await service.UpdateDirectAsync(bmAcc.Id, inactive.Id, MakeSave("KPI-INACT", "Inactive Updated"));
        Assert.Equal("INACTIVE", updatedInactive.Status);

        await Assert.ThrowsAsync<ConflictException>(
            () => service.UpdateDirectAsync(bmAcc.Id, archived.Id, MakeSave("KPI-ARC", "Archived Updated")));
    }

    [Fact]
    public async Task ApproveBatchAsync_ApprovesDraftRejectedAndPending_BlocksSelfSubmittedAndActive_AndNotifiesMaker()
    {
        using var context = CreateInMemoryDbContext();
        var dept = new Department { Id = Guid.NewGuid(), Code = "OPS", Name = "Ops", Status = RecordStatus.Active, UpdatedAt = DateTimeOffset.UtcNow };
        var pos = new JobPosition { Id = Guid.NewGuid(), Code = "TL", Title = "Teller", Status = RecordStatus.Active, UpdatedAt = DateTimeOffset.UtcNow };
        var adminEmp = new Employee { Id = Guid.NewGuid(), EmployeeCode = "ADM", FullName = "Admin", Email = "adm@g54.test", DepartmentId = dept.Id, JobPositionId = pos.Id, Status = EmployeeStatus.Active, UpdatedAt = DateTimeOffset.UtcNow };
        var bmEmp = new Employee { Id = Guid.NewGuid(), EmployeeCode = "BM", FullName = "Manager", Email = "bm@g54.test", DepartmentId = dept.Id, JobPositionId = pos.Id, Status = EmployeeStatus.Active, UpdatedAt = DateTimeOffset.UtcNow };
        var bmAcc = new Account { Id = Guid.NewGuid(), EmployeeId = bmEmp.Id, Username = "bm", PasswordHash = "hash", UpdatedAt = DateTimeOffset.UtcNow };
        var group = new KpiGroup { Id = Guid.NewGuid(), Code = "GRP", Name = "Group", Status = KpiStatus.Active, UpdatedAt = DateTimeOffset.UtcNow };

        KpiDefinition MakeKpi(string code, KpiStatus status, Guid? submittedBy = null, string? reason = null) => new()
        {
            Id = Guid.NewGuid(),
            KpiGroupId = group.Id,
            Code = code,
            Name = code,
            Unit = "VND",
            AggregationType = KpiAggregationType.Sum,
            Direction = KpiDirection.HigherBetter,
            Status = status,
            SubmittedBy = submittedBy,
            RejectReason = reason,
            UpdatedAt = DateTimeOffset.UtcNow,
        };

        var draft = MakeKpi("KPI-DRF", KpiStatus.Draft);
        var rejected = MakeKpi("KPI-REJ", KpiStatus.Rejected, adminEmp.Id, "Fix formula");
        var pendingOther = MakeKpi("KPI-PEND", KpiStatus.PendingApproval, adminEmp.Id);
        var pendingSelf = MakeKpi("KPI-SELF", KpiStatus.PendingApproval, bmEmp.Id);
        var active = MakeKpi("KPI-ACT", KpiStatus.Active);

        await context.Departments.AddAsync(dept);
        await context.JobPositions.AddAsync(pos);
        await context.Employees.AddRangeAsync(adminEmp, bmEmp);
        await context.Accounts.AddAsync(bmAcc);
        await context.KpiGroups.AddAsync(group);
        await context.KpiDefinitions.AddRangeAsync(draft, rejected, pendingOther, pendingSelf, active);
        await context.SaveChangesAsync();

        var notifier = new RecordingNotifier();
        var service = new KpiDefinitionService(context, notifier: notifier);

        var result = await service.ApproveBatchAsync(
            bmAcc.Id,
            new SubmitBatchRequestDto { Ids = [draft.Id, rejected.Id, pendingOther.Id, pendingSelf.Id, active.Id] });

        Assert.Equal(3, result.SucceededCount);
        Assert.Equal(2, result.FailedCount);
        Assert.Equal([draft.Id, rejected.Id, pendingOther.Id], result.SucceededIds);
        Assert.Contains(result.Failed, f => f.Code == "KPI-SELF");
        Assert.Contains(result.Failed, f => f.Code == "KPI-ACT");

        Assert.Equal(KpiStatus.Active, (await context.KpiDefinitions.FindAsync(draft.Id))!.Status);
        Assert.Equal(KpiStatus.Active, (await context.KpiDefinitions.FindAsync(rejected.Id))!.Status);
        Assert.Null((await context.KpiDefinitions.FindAsync(rejected.Id))!.RejectReason);
        Assert.Equal(KpiStatus.Active, (await context.KpiDefinitions.FindAsync(pendingOther.Id))!.Status);
        Assert.Equal(KpiStatus.PendingApproval, (await context.KpiDefinitions.FindAsync(pendingSelf.Id))!.Status);

        Assert.Equal(2, notifier.Drafts.Count(n => n.RecipientEmployeeId == adminEmp.Id && n.Type == NotificationType.KpiApproved));
    }

    [Fact]
    public async Task RejectBatchAsync_RejectsPendingOnly_BlocksSelfAndMissingReason_AndNotifiesMaker()
    {
        using var context = CreateInMemoryDbContext();
        var dept = new Department { Id = Guid.NewGuid(), Code = "OPS", Name = "Ops", Status = RecordStatus.Active, UpdatedAt = DateTimeOffset.UtcNow };
        var pos = new JobPosition { Id = Guid.NewGuid(), Code = "TL", Title = "Teller", Status = RecordStatus.Active, UpdatedAt = DateTimeOffset.UtcNow };
        var adminEmp = new Employee { Id = Guid.NewGuid(), EmployeeCode = "ADM", FullName = "Admin", Email = "adm@g54.test", DepartmentId = dept.Id, JobPositionId = pos.Id, Status = EmployeeStatus.Active, UpdatedAt = DateTimeOffset.UtcNow };
        var bmEmp = new Employee { Id = Guid.NewGuid(), EmployeeCode = "BM", FullName = "Manager", Email = "bm@g54.test", DepartmentId = dept.Id, JobPositionId = pos.Id, Status = EmployeeStatus.Active, UpdatedAt = DateTimeOffset.UtcNow };
        var bmAcc = new Account { Id = Guid.NewGuid(), EmployeeId = bmEmp.Id, Username = "bm", PasswordHash = "hash", UpdatedAt = DateTimeOffset.UtcNow };
        var group = new KpiGroup { Id = Guid.NewGuid(), Code = "GRP", Name = "Group", Status = KpiStatus.Active, UpdatedAt = DateTimeOffset.UtcNow };

        KpiDefinition MakeKpi(string code, KpiStatus status, Guid? submittedBy = null) => new()
        {
            Id = Guid.NewGuid(),
            KpiGroupId = group.Id,
            Code = code,
            Name = code,
            Unit = "VND",
            AggregationType = KpiAggregationType.Sum,
            Direction = KpiDirection.HigherBetter,
            Status = status,
            SubmittedBy = submittedBy,
            UpdatedAt = DateTimeOffset.UtcNow,
        };

        var pending = MakeKpi("KPI-P1", KpiStatus.PendingApproval, adminEmp.Id);
        var pendingSelf = MakeKpi("KPI-SELF", KpiStatus.PendingApproval, bmEmp.Id);
        var draft = MakeKpi("KPI-DRF", KpiStatus.Draft);

        await context.Departments.AddAsync(dept);
        await context.JobPositions.AddAsync(pos);
        await context.Employees.AddRangeAsync(adminEmp, bmEmp);
        await context.Accounts.AddAsync(bmAcc);
        await context.KpiGroups.AddAsync(group);
        await context.KpiDefinitions.AddRangeAsync(pending, pendingSelf, draft);
        await context.SaveChangesAsync();

        var notifier = new RecordingNotifier();
        var service = new KpiDefinitionService(context, notifier: notifier);

        await Assert.ThrowsAsync<ValidationException>(
            () => service.RejectBatchAsync(bmAcc.Id, new RejectKpiBatchRequestDto { Ids = [pending.Id], Reason = "   " }));

        var result = await service.RejectBatchAsync(
            bmAcc.Id,
            new RejectKpiBatchRequestDto { Ids = [pending.Id, pendingSelf.Id, draft.Id], Reason = "Thiếu công thức" });

        Assert.Equal(1, result.SucceededCount);
        Assert.Equal(2, result.FailedCount);
        Assert.Equal([pending.Id], result.SucceededIds);
        Assert.Contains(result.Failed, f => f.Code == "KPI-SELF");
        Assert.Contains(result.Failed, f => f.Code == "KPI-DRF");

        var reloaded = await context.KpiDefinitions.FindAsync(pending.Id);
        Assert.Equal(KpiStatus.Rejected, reloaded!.Status);
        Assert.Equal("Thiếu công thức", reloaded.RejectReason);
        Assert.Single(notifier.Drafts, n => n.RecipientEmployeeId == adminEmp.Id && n.Type == NotificationType.KpiRejected);
    }

    [Fact]
    public async Task ReactivateBatchAsync_SetsCurrentQuarterAndOptionalEndPeriod_AndValidatesPeriod()
    {
        using var context = CreateInMemoryDbContext();
        var dept = new Department { Id = Guid.NewGuid(), Code = "OPS", Name = "Ops", Status = RecordStatus.Active, UpdatedAt = DateTimeOffset.UtcNow };
        var pos = new JobPosition { Id = Guid.NewGuid(), Code = "TL", Title = "Teller", Status = RecordStatus.Active, UpdatedAt = DateTimeOffset.UtcNow };
        var emp = new Employee { Id = Guid.NewGuid(), EmployeeCode = "ADM", FullName = "Admin", Email = "adm@g54.test", DepartmentId = dept.Id, JobPositionId = pos.Id, Status = EmployeeStatus.Active, UpdatedAt = DateTimeOffset.UtcNow };
        var acc = new Account { Id = Guid.NewGuid(), EmployeeId = emp.Id, Username = "adm", PasswordHash = "hash", UpdatedAt = DateTimeOffset.UtcNow };
        var group = new KpiGroup { Id = Guid.NewGuid(), Code = "GRP", Name = "Group", Status = KpiStatus.Active, UpdatedAt = DateTimeOffset.UtcNow };

        var pastQ = new EvaluationPeriod { Id = Guid.NewGuid(), Code = "2026-Q4", Name = "Q4/2026", PeriodType = PeriodType.Quarter, StartDate = new DateOnly(2026, 10, 1), EndDate = new DateOnly(2026, 12, 31), Status = PeriodStatus.Open, UpdatedAt = DateTimeOffset.UtcNow };
        var currQ = new EvaluationPeriod { Id = Guid.NewGuid(), Code = "2027-Q1", Name = "Q1/2027", PeriodType = PeriodType.Quarter, StartDate = new DateOnly(2027, 1, 1), EndDate = new DateOnly(2027, 3, 31), Status = PeriodStatus.Open, UpdatedAt = DateTimeOffset.UtcNow };
        var nextQ = new EvaluationPeriod { Id = Guid.NewGuid(), Code = "2027-Q2", Name = "Q2/2027", PeriodType = PeriodType.Quarter, StartDate = new DateOnly(2027, 4, 1), EndDate = new DateOnly(2027, 6, 30), Status = PeriodStatus.Open, UpdatedAt = DateTimeOffset.UtcNow };
        var lockedQ = new EvaluationPeriod { Id = Guid.NewGuid(), Code = "2027-Q3", Name = "Q3/2027", PeriodType = PeriodType.Quarter, StartDate = new DateOnly(2027, 7, 1), EndDate = new DateOnly(2027, 9, 30), Status = PeriodStatus.Locked, UpdatedAt = DateTimeOffset.UtcNow };

        var inactiveKpi = new KpiDefinition
        {
            Id = Guid.NewGuid(),
            KpiGroupId = group.Id,
            Code = "KPI-INACT",
            Name = "Inactive",
            Unit = "VND",
            AggregationType = KpiAggregationType.Sum,
            Direction = KpiDirection.HigherBetter,
            Status = KpiStatus.Inactive,
            EffectiveFromPeriodId = pastQ.Id,
            EffectiveToPeriodId = pastQ.Id,
            UpdatedAt = DateTimeOffset.UtcNow,
        };
        var activeKpi = new KpiDefinition
        {
            Id = Guid.NewGuid(),
            KpiGroupId = group.Id,
            Code = "KPI-ACT",
            Name = "Active",
            Unit = "VND",
            AggregationType = KpiAggregationType.Sum,
            Direction = KpiDirection.HigherBetter,
            Status = KpiStatus.Active,
            UpdatedAt = DateTimeOffset.UtcNow,
        };

        await context.Departments.AddAsync(dept);
        await context.JobPositions.AddAsync(pos);
        await context.Employees.AddAsync(emp);
        await context.Accounts.AddAsync(acc);
        await context.KpiGroups.AddAsync(group);
        await context.EvaluationPeriods.AddRangeAsync(pastQ, currQ, nextQ, lockedQ);
        await context.KpiDefinitions.AddRangeAsync(inactiveKpi, activeKpi);
        await context.SaveChangesAsync();

        var service = new KpiDefinitionService(context, new FixedTime(new DateTimeOffset(2027, 2, 15, 0, 0, 0, TimeSpan.Zero)));

        await Assert.ThrowsAsync<ValidationException>(
            () => service.ReactivateBatchAsync(acc.Id, new ReactivateKpiBatchRequestDto { Ids = [inactiveKpi.Id], EffectiveToPeriodId = pastQ.Id }));
        await Assert.ThrowsAsync<ValidationException>(
            () => service.ReactivateBatchAsync(acc.Id, new ReactivateKpiBatchRequestDto { Ids = [inactiveKpi.Id], EffectiveToPeriodId = lockedQ.Id }));

        var result = await service.ReactivateBatchAsync(
            acc.Id,
            new ReactivateKpiBatchRequestDto { Ids = [inactiveKpi.Id, activeKpi.Id], EffectiveToPeriodId = nextQ.Id });

        Assert.Equal(1, result.SucceededCount);
        Assert.Equal(1, result.FailedCount);
        Assert.Equal([inactiveKpi.Id], result.SucceededIds);
        Assert.Contains(result.Failed, f => f.Code == "KPI-ACT");

        var reloaded = await context.KpiDefinitions.FindAsync(inactiveKpi.Id);
        Assert.Equal(KpiStatus.Active, reloaded!.Status);
        Assert.Equal(currQ.Id, reloaded.EffectiveFromPeriodId);
        Assert.Equal(nextQ.Id, reloaded.EffectiveToPeriodId);
    }
}
