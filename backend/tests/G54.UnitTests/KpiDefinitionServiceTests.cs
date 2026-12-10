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
}
