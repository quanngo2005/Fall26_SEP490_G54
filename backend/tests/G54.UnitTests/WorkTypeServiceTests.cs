using G54.BLL.Common.Exceptions;
using G54.BLL.Dtos.WorkType;
using G54.BLL.Services;
using G54.DAL;
using G54.DAL.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;
using DataAnnotationsValidationContext = System.ComponentModel.DataAnnotations.ValidationContext;
using DataAnnotationsValidationResult = System.ComponentModel.DataAnnotations.ValidationResult;
using DataAnnotationsValidator = System.ComponentModel.DataAnnotations.Validator;

namespace G54.UnitTests;

public sealed class WorkTypeServiceTests
{
    private static AppDbContext CreateInMemoryDbContext()
    {
        var options = new DbContextOptionsBuilder<AppDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .Options;
        return new AppDbContext(options);
    }

    private static (AppDbContext Context, WorkTypeService Service) CreateTestEnvironment()
    {
        var context = CreateInMemoryDbContext();
        var service = new WorkTypeService(context, NullLogger<WorkTypeService>.Instance);
        return (context, service);
    }

    [Fact]
    public async Task GetActiveKpisAsync_ReturnsOnlyActiveKpis()
    {
        var (context, service) = CreateTestEnvironment();
        using (context)
        {
            var group = new KpiGroup
            {
                Id = Guid.NewGuid(),
                Code = "GRP-01",
                Name = "Group 1",
                Status = KpiStatus.Active,
                UpdatedAt = DateTimeOffset.UtcNow,
            };
            var activeKpi = new KpiDefinition
            {
                Id = Guid.NewGuid(),
                KpiGroupId = group.Id,
                Code = "KPI-ACT",
                Name = "Active KPI",
                Unit = "pts",
                AggregationType = KpiAggregationType.Sum,
                Direction = KpiDirection.HigherBetter,
                Status = KpiStatus.Active,
                UpdatedAt = DateTimeOffset.UtcNow,
            };
            var draftKpi = new KpiDefinition
            {
                Id = Guid.NewGuid(),
                KpiGroupId = group.Id,
                Code = "KPI-DFT",
                Name = "Draft KPI",
                Unit = "pts",
                AggregationType = KpiAggregationType.Sum,
                Direction = KpiDirection.HigherBetter,
                Status = KpiStatus.Draft,
                UpdatedAt = DateTimeOffset.UtcNow,
            };
            await context.KpiGroups.AddAsync(group);
            await context.KpiDefinitions.AddRangeAsync(activeKpi, draftKpi);
            await context.SaveChangesAsync();

            var result = await service.GetActiveKpisAsync();

            Assert.Single(result);
            Assert.Equal("KPI-ACT", result[0].Code);
        }
    }

    [Fact]
    public async Task CreateWorkTypeAsync_ValidData_CreatesSuccessfullyWithKpis()
    {
        var (context, service) = CreateTestEnvironment();
        using (context)
        {
            var group = new KpiGroup
            {
                Id = Guid.NewGuid(),
                Code = "GRP-02",
                Name = "Group 2",
                Status = KpiStatus.Active,
                UpdatedAt = DateTimeOffset.UtcNow,
            };
            var kpi = new KpiDefinition
            {
                Id = Guid.NewGuid(),
                KpiGroupId = group.Id,
                Code = "KPI-REVENUE",
                Name = "Revenue",
                Unit = "VND",
                AggregationType = KpiAggregationType.Sum,
                Direction = KpiDirection.HigherBetter,
                Status = KpiStatus.Active,
                UpdatedAt = DateTimeOffset.UtcNow,
            };
            await context.KpiGroups.AddAsync(group);
            await context.KpiDefinitions.AddAsync(kpi);
            await context.SaveChangesAsync();

            var dto = new CreateWorkTypeDto
            {
                Code = "WT-CARD-01",
                Name = "Credit Card Issuance",
                Description = "Process of issuing new credit cards",
                Kpis =
                [
                    new WorkTypeKpiItemDto
                    {
                        KpiDefinitionId = kpi.Id,
                        IsRequired = true,
                        EffectiveFrom = DateOnly.FromDateTime(DateTime.UtcNow),
                        EffectiveTo = DateOnly.FromDateTime(DateTime.UtcNow.AddMonths(12)),
                    }
                ],
            };

            var created = await service.CreateWorkTypeAsync(dto);

            Assert.NotNull(created);
            Assert.Equal("WT-CARD-01", created.Code);
            Assert.Equal("Credit Card Issuance", created.Name);
            Assert.Equal("ACTIVE", created.Status);
            Assert.Single(created.Kpis);
            Assert.Equal("KPI-REVENUE", created.Kpis[0].KpiCode);
            Assert.True(created.Kpis[0].IsRequired);
        }
    }

    [Fact]
    public async Task CreateWorkTypeAsync_DuplicateCode_ThrowsConflictException()
    {
        var (context, service) = CreateTestEnvironment();
        using (context)
        {
            var existing = new WorkType
            {
                Id = Guid.NewGuid(),
                Code = "WT-DUP",
                Name = "Existing",
                Status = RecordStatus.Active,
                UpdatedAt = DateTimeOffset.UtcNow,
            };
            await context.WorkTypes.AddAsync(existing);
            await context.SaveChangesAsync();

            var dto = new CreateWorkTypeDto
            {
                Code = "WT-DUP",
                Name = "New with duplicate code",
            };

            await Assert.ThrowsAsync<ConflictException>(() => service.CreateWorkTypeAsync(dto));
        }
    }

    [Fact]
    public async Task CreateWorkTypeAsync_ProductCodeAndMultiplier_RoundTrip()
    {
        var (context, service) = CreateTestEnvironment();
        using (context)
        {
            var group = new KpiGroup
            {
                Id = Guid.NewGuid(),
                Code = "GRP-CARD",
                Name = "Card group",
                Status = KpiStatus.Active,
                UpdatedAt = DateTimeOffset.UtcNow,
            };
            var kpi = new KpiDefinition
            {
                Id = Guid.NewGuid(),
                KpiGroupId = group.Id,
                Code = "THE_TD",
                Name = "Thẻ tín dụng",
                Unit = "thẻ",
                AggregationType = KpiAggregationType.Sum,
                Direction = KpiDirection.HigherBetter,
                Status = KpiStatus.Active,
                UpdatedAt = DateTimeOffset.UtcNow,
            };
            await context.KpiGroups.AddAsync(group);
            await context.KpiDefinitions.AddAsync(kpi);
            await context.SaveChangesAsync();

            var dto = new CreateWorkTypeDto
            {
                Code = "THE_TD_PLATINUM",
                Name = "Mở thẻ tín dụng Platinum",
                ProductCode = "TD_PLATINUM",
                Kpis =
                [
                    new WorkTypeKpiItemDto
                    {
                        KpiDefinitionId = kpi.Id,
                        IsRequired = true,
                        Multiplier = 1.5m,
                        EffectiveFrom = DateOnly.FromDateTime(DateTime.UtcNow),
                    }
                ],
            };

            var created = await service.CreateWorkTypeAsync(dto);

            Assert.Equal("TD_PLATINUM", created.ProductCode);
            Assert.Equal(1m, created.Kpis[0].Multiplier);

            var fetched = await service.GetWorkTypeByIdAsync(created.Id);
            Assert.Equal("TD_PLATINUM", fetched!.ProductCode);
            Assert.Equal(1m, fetched.Kpis[0].Multiplier);
        }
    }

    [Fact]
    public async Task CreateWorkTypeAsync_BlankProductCode_IsSavedAsNull()
    {
        var (context, service) = CreateTestEnvironment();
        using (context)
        {
            var dto = new CreateWorkTypeDto
            {
                Code = "WT-NOPRODUCT",
                Name = "No product",
                ProductCode = "   ",
            };

            var created = await service.CreateWorkTypeAsync(dto);

            Assert.Null(created.ProductCode);
        }
    }

    [Fact]
    public async Task CreateWorkTypeAsync_DuplicateProductCode_ThrowsConflictException()
    {
        var (context, service) = CreateTestEnvironment();
        using (context)
        {
            var existing = new WorkType
            {
                Id = Guid.NewGuid(),
                Code = "THE_TD_GOLD",
                Name = "Existing gold",
                ProductCode = "TD_GOLD",
                Status = RecordStatus.Active,
                UpdatedAt = DateTimeOffset.UtcNow,
            };
            await context.WorkTypes.AddAsync(existing);
            await context.SaveChangesAsync();

            var dto = new CreateWorkTypeDto
            {
                Code = "THE_TD_GOLD_2",
                Name = "Another gold work type",
                ProductCode = "TD_GOLD",
            };

            await Assert.ThrowsAsync<ConflictException>(() => service.CreateWorkTypeAsync(dto));
        }
    }

    [Fact]
    public async Task UpdateWorkTypeAsync_DuplicateProductCodeOfAnotherWorkType_ThrowsConflictException()
    {
        var (context, service) = CreateTestEnvironment();
        using (context)
        {
            var existing = new WorkType
            {
                Id = Guid.NewGuid(),
                Code = "THE_TD_GOLD",
                Name = "Gold",
                ProductCode = "TD_GOLD",
                Status = RecordStatus.Active,
                UpdatedAt = DateTimeOffset.UtcNow,
            };
            var other = new WorkType
            {
                Id = Guid.NewGuid(),
                Code = "THE_TD_PLATINUM",
                Name = "Platinum",
                ProductCode = "TD_PLATINUM",
                Status = RecordStatus.Active,
                UpdatedAt = DateTimeOffset.UtcNow,
            };
            await context.WorkTypes.AddRangeAsync(existing, other);
            await context.SaveChangesAsync();

            var dto = new UpdateWorkTypeDto
            {
                Code = other.Code,
                Name = other.Name,
                ProductCode = "TD_GOLD", // already used by `existing`
            };

            await Assert.ThrowsAsync<ConflictException>(() => service.UpdateWorkTypeAsync(other.Id, dto));
        }
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    [InlineData(10.0001)]
    public void WorkTypeKpiItemDto_MultiplierOutOfRange_FailsValidation(double multiplier)
    {
        var dto = new WorkTypeKpiItemDto
        {
            KpiDefinitionId = Guid.NewGuid(),
            Multiplier = (decimal)multiplier,
            EffectiveFrom = DateOnly.FromDateTime(DateTime.UtcNow),
        };

        var results = new List<DataAnnotationsValidationResult>();
        var isValid = DataAnnotationsValidator.TryValidateObject(dto, new DataAnnotationsValidationContext(dto), results, validateAllProperties: true);

        Assert.False(isValid);
        Assert.Contains(results, r => r.MemberNames.Contains(nameof(WorkTypeKpiItemDto.Multiplier)));
    }

    [Theory]
    [InlineData(0.0001)]
    [InlineData(1)]
    [InlineData(10)]
    public void WorkTypeKpiItemDto_MultiplierWithinRange_PassesValidation(double multiplier)
    {
        var dto = new WorkTypeKpiItemDto
        {
            KpiDefinitionId = Guid.NewGuid(),
            Multiplier = (decimal)multiplier,
            EffectiveFrom = DateOnly.FromDateTime(DateTime.UtcNow),
        };

        var results = new List<DataAnnotationsValidationResult>();
        var isValid = DataAnnotationsValidator.TryValidateObject(dto, new DataAnnotationsValidationContext(dto), results, validateAllProperties: true);

        Assert.True(isValid, string.Join("; ", results.Select(r => r.ErrorMessage)));
    }

    [Fact]
    public async Task CreateWorkTypeAsync_InactiveKpi_ThrowsBusinessRuleException()
    {
        var (context, service) = CreateTestEnvironment();
        using (context)
        {
            var group = new KpiGroup
            {
                Id = Guid.NewGuid(),
                Code = "GRP-03",
                Name = "Group 3",
                Status = KpiStatus.Active,
                UpdatedAt = DateTimeOffset.UtcNow,
            };
            var inactiveKpi = new KpiDefinition
            {
                Id = Guid.NewGuid(),
                KpiGroupId = group.Id,
                Code = "KPI-INACT",
                Name = "Inactive KPI",
                Unit = "pts",
                AggregationType = KpiAggregationType.Sum,
                Direction = KpiDirection.HigherBetter,
                Status = KpiStatus.Inactive,
                UpdatedAt = DateTimeOffset.UtcNow,
            };
            await context.KpiGroups.AddAsync(group);
            await context.KpiDefinitions.AddAsync(inactiveKpi);
            await context.SaveChangesAsync();

            var dto = new CreateWorkTypeDto
            {
                Code = "WT-TEST-KPI",
                Name = "Test Inactive KPI",
                Kpis =
                [
                    new WorkTypeKpiItemDto
                    {
                        KpiDefinitionId = inactiveKpi.Id,
                        IsRequired = true,
                        EffectiveFrom = DateOnly.FromDateTime(DateTime.UtcNow),
                    }
                ],
            };

            await Assert.ThrowsAsync<BusinessRuleException>(() => service.CreateWorkTypeAsync(dto));
        }
    }

    [Fact]
    public async Task CreateWorkTypeAsync_InvalidDateRange_ThrowsValidationException()
    {
        var (context, service) = CreateTestEnvironment();
        using (context)
        {
            await context.SaveChangesAsync();

            var today = DateOnly.FromDateTime(DateTime.UtcNow);
            var dto = new CreateWorkTypeDto
            {
                Code = "WT-DATES",
                Name = "Invalid Dates",
                Kpis =
                [
                    new WorkTypeKpiItemDto
                    {
                        KpiDefinitionId = Guid.NewGuid(),
                        IsRequired = false,
                        EffectiveFrom = today,
                        EffectiveTo = today.AddDays(-5),
                    }
                ],
            };

            await Assert.ThrowsAsync<ValidationException>(() => service.CreateWorkTypeAsync(dto));
        }
    }

    [Fact]
    public async Task CreateWorkTypeAsync_DuplicateKpisInList_ThrowsValidationException()
    {
        var (context, service) = CreateTestEnvironment();
        using (context)
        {
            await context.SaveChangesAsync();

            var kpiId = Guid.NewGuid();
            var today = DateOnly.FromDateTime(DateTime.UtcNow);
            var dto = new CreateWorkTypeDto
            {
                Code = "WT-DUP-KPIS",
                Name = "Duplicate KPIs",
                Kpis =
                [
                    new WorkTypeKpiItemDto { KpiDefinitionId = kpiId, EffectiveFrom = today },
                    new WorkTypeKpiItemDto { KpiDefinitionId = kpiId, EffectiveFrom = today },
                ],
            };

            await Assert.ThrowsAsync<ValidationException>(() => service.CreateWorkTypeAsync(dto));
        }
    }

    // The keyword filter uses PostgreSQL ILike, so it is covered against a real database in WorkTypeHttpTests (UC83_02).
    [Fact]
    public async Task GetWorkTypesAsync_FiltersByStatus()
    {
        var (context, service) = CreateTestEnvironment();
        using (context)
        {
            var wt1 = new WorkType
            {
                Id = Guid.NewGuid(),
                Code = "WT-LOAN-01",
                Name = "Consumer Loan",
                Status = RecordStatus.Active,
                UpdatedAt = DateTimeOffset.UtcNow,
            };
            var wt2 = new WorkType
            {
                Id = Guid.NewGuid(),
                Code = "WT-LOAN-02",
                Name = "Mortgage Loan",
                Status = RecordStatus.Inactive,
                UpdatedAt = DateTimeOffset.UtcNow,
            };
            await context.WorkTypes.AddRangeAsync(wt1, wt2);
            await context.SaveChangesAsync();

            var filter = new WorkTypeFilterDto
            {
                Status = "ACTIVE",
            };

            var result = await service.GetWorkTypesAsync(filter);

            Assert.Equal(1, result.TotalCount);
            Assert.Single(result.Items);
            Assert.Equal("WT-LOAN-01", result.Items[0].Code);
        }
    }

    [Fact]
    public async Task GetWorkTypeByIdAsync_ExistingId_ReturnsDetailDto()
    {
        var (context, service) = CreateTestEnvironment();
        using (context)
        {
            var wt = new WorkType
            {
                Id = Guid.NewGuid(),
                Code = "WT-GET-01",
                Name = "Get Test",
                Status = RecordStatus.Active,
                UpdatedAt = DateTimeOffset.UtcNow,
            };
            await context.WorkTypes.AddAsync(wt);
            await context.SaveChangesAsync();

            var result = await service.GetWorkTypeByIdAsync(wt.Id);

            Assert.NotNull(result);
            Assert.Equal("WT-GET-01", result.Code);
        }
    }

    [Fact]
    public async Task UpdateWorkTypeAsync_ValidData_UpdatesWorkTypeAndKpis()
    {
        var (context, service) = CreateTestEnvironment();
        using (context)
        {
            var group = new KpiGroup
            {
                Id = Guid.NewGuid(),
                Code = "GRP-04",
                Name = "Group 4",
                Status = KpiStatus.Active,
                UpdatedAt = DateTimeOffset.UtcNow,
            };
            var kpi = new KpiDefinition
            {
                Id = Guid.NewGuid(),
                KpiGroupId = group.Id,
                Code = "KPI-UPDATE",
                Name = "KPI Update",
                Unit = "pts",
                AggregationType = KpiAggregationType.Sum,
                Direction = KpiDirection.HigherBetter,
                Status = KpiStatus.Active,
                UpdatedAt = DateTimeOffset.UtcNow,
            };
            var wt = new WorkType
            {
                Id = Guid.NewGuid(),
                Code = "WT-OLD",
                Name = "Old Name",
                Status = RecordStatus.Active,
                UpdatedAt = DateTimeOffset.UtcNow,
            };

            await context.KpiGroups.AddAsync(group);
            await context.KpiDefinitions.AddAsync(kpi);
            await context.WorkTypes.AddAsync(wt);
            await context.SaveChangesAsync();

            var updateDto = new UpdateWorkTypeDto
            {
                Code = "WT-NEW",
                Name = "New Name",
                Description = "Updated Description",
                Kpis =
                [
                    new WorkTypeKpiItemDto
                    {
                        KpiDefinitionId = kpi.Id,
                        IsRequired = true,
                        EffectiveFrom = DateOnly.FromDateTime(DateTime.UtcNow),
                    }
                ],
            };

            var updated = await service.UpdateWorkTypeAsync(wt.Id, updateDto);

            Assert.Equal("WT-NEW", updated.Code);
            Assert.Equal("New Name", updated.Name);
            Assert.Single(updated.Kpis);
            Assert.Equal("KPI-UPDATE", updated.Kpis[0].KpiCode);
        }
    }

    [Fact]
    public async Task ChangeStatusAsync_ValidStatus_UpdatesStatus()
    {
        var (context, service) = CreateTestEnvironment();
        using (context)
        {
            var wt = new WorkType
            {
                Id = Guid.NewGuid(),
                Code = "WT-STATUS",
                Name = "Status Test",
                Status = RecordStatus.Active,
                UpdatedAt = DateTimeOffset.UtcNow,
            };
            await context.WorkTypes.AddAsync(wt);
            await context.SaveChangesAsync();

            await service.ChangeStatusAsync(wt.Id, new WorkTypeStatusDto { Status = "ARCHIVED" });

            var dbWt = await context.WorkTypes.FindAsync(wt.Id);
            Assert.NotNull(dbWt);
            Assert.Equal(RecordStatus.Archived, dbWt.Status);
        }
    }

    [Fact]
    public async Task DeleteWorkTypeAsync_NoRelatedWorks_DeletesSuccessfully()
    {
        var (context, service) = CreateTestEnvironment();
        using (context)
        {
            var wt = new WorkType
            {
                Id = Guid.NewGuid(),
                Code = "WT-DEL",
                Name = "Delete Test",
                Status = RecordStatus.Active,
                UpdatedAt = DateTimeOffset.UtcNow,
            };
            await context.WorkTypes.AddAsync(wt);
            await context.SaveChangesAsync();

            await service.DeleteWorkTypeAsync(wt.Id);

            var dbWt = await context.WorkTypes.FindAsync(wt.Id);
            Assert.Null(dbWt);
        }
    }

    [Fact]
    public async Task DeleteWorkTypeAsync_HasRelatedWorks_ThrowsConflictException()
    {
        var (context, service) = CreateTestEnvironment();
        using (context)
        {
            var employee = new Employee
            {
                Id = Guid.NewGuid(),
                EmployeeCode = "EMP999",
                FullName = "Tester",
                Email = "test@bank.com",
                Status = EmployeeStatus.Active,
            };
            var wt = new WorkType
            {
                Id = Guid.NewGuid(),
                Code = "WT-HAS-WORKS",
                Name = "Has Works Test",
                Status = RecordStatus.Active,
                UpdatedAt = DateTimeOffset.UtcNow,
            };
            var work = new Work
            {
                Id = Guid.NewGuid(),
                Code = "W-0001",
                Title = "Test Work",
                WorkTypeId = wt.Id,
                AssigneeEmployeeId = employee.Id,
                CreatedBy = employee.Id,
                Priority = WorkPriority.Medium,
                Status = WorkStatus.New,
                PlannedStartDate = DateOnly.FromDateTime(DateTime.UtcNow),
                PlannedEndDate = DateOnly.FromDateTime(DateTime.UtcNow.AddDays(7)),
                UpdatedAt = DateTimeOffset.UtcNow,
            };

            await context.Employees.AddAsync(employee);
            await context.WorkTypes.AddAsync(wt);
            await context.Works.AddAsync(work);
            await context.SaveChangesAsync();

            await Assert.ThrowsAsync<ConflictException>(() => service.DeleteWorkTypeAsync(wt.Id));
        }
    }

    [Fact]
    public async Task GetWorkTypesAsync_ProjectsOpenWorksAndActiveNonBootstrapPositions()
    {
        var (context, service) = CreateTestEnvironment();
        using (context)
        {
            var employee = new Employee
            {
                Id = Guid.NewGuid(),
                EmployeeCode = "EMP100",
                FullName = "Owner",
                Email = "owner@bank.com",
                Status = EmployeeStatus.Active,
            };
            var posB = new JobPosition { Id = Guid.NewGuid(), Code = "POS_B", Title = "B Position", Status = RecordStatus.Active, UpdatedAt = DateTimeOffset.UtcNow };
            var posA = new JobPosition { Id = Guid.NewGuid(), Code = "POS_A", Title = "A Position", Status = RecordStatus.Active, UpdatedAt = DateTimeOffset.UtcNow };
            var posInactive = new JobPosition { Id = Guid.NewGuid(), Code = "POS_OFF", Title = "Inactive Position", Status = RecordStatus.Inactive, UpdatedAt = DateTimeOffset.UtcNow };
            var posBootstrap = new JobPosition { Id = Guid.NewGuid(), Code = JobPositionService.DevelopmentBootstrapCode, Title = "Bootstrap", Status = RecordStatus.Active, UpdatedAt = DateTimeOffset.UtcNow };
            var wt = new WorkType { Id = Guid.NewGuid(), Code = "WT-PROJ", Name = "Projected", Status = RecordStatus.Active, UpdatedAt = DateTimeOffset.UtcNow };

            await context.Employees.AddAsync(employee);
            await context.JobPositions.AddRangeAsync(posB, posA, posInactive, posBootstrap);
            await context.WorkTypes.AddAsync(wt);
            await context.JobPositionWorkTypes.AddRangeAsync(
                new JobPositionWorkType { Id = Guid.NewGuid(), JobPositionId = posB.Id, WorkTypeId = wt.Id, UpdatedAt = DateTimeOffset.UtcNow },
                new JobPositionWorkType { Id = Guid.NewGuid(), JobPositionId = posA.Id, WorkTypeId = wt.Id, UpdatedAt = DateTimeOffset.UtcNow },
                new JobPositionWorkType { Id = Guid.NewGuid(), JobPositionId = posInactive.Id, WorkTypeId = wt.Id, UpdatedAt = DateTimeOffset.UtcNow },
                new JobPositionWorkType { Id = Guid.NewGuid(), JobPositionId = posBootstrap.Id, WorkTypeId = wt.Id, UpdatedAt = DateTimeOffset.UtcNow });
            await context.Works.AddRangeAsync(
                NewWork(wt.Id, employee.Id, "W1", WorkStatus.New),
                NewWork(wt.Id, employee.Id, "W2", WorkStatus.InProgress),
                NewWork(wt.Id, employee.Id, "W3", WorkStatus.Overdue),
                NewWork(wt.Id, employee.Id, "W4", WorkStatus.Done),
                NewWork(wt.Id, employee.Id, "W5", WorkStatus.Verified),
                NewWork(wt.Id, employee.Id, "W6", WorkStatus.Cancelled));
            await context.SaveChangesAsync();

            var list = await service.GetWorkTypesAsync(new WorkTypeFilterDto());
            var row = Assert.Single(list.Items);
            Assert.Equal(3, row.OpenWorksCount);
            Assert.Equal(["POS_A", "POS_B"], row.Positions.Select(p => p.Code).ToArray());

            var detail = await service.GetWorkTypeByIdAsync(wt.Id);
            Assert.NotNull(detail);
            Assert.Equal(3, detail.OpenWorksCount);
            Assert.Equal(["POS_A", "POS_B"], detail.Positions.Select(p => p.Code).ToArray());
        }
    }

    [Fact]
    public async Task GetWorkTypesAsync_FiltersByKpiPositionUnassignedAndRejectsConflict()
    {
        var (context, service) = CreateTestEnvironment();
        using (context)
        {
            var group = new KpiGroup { Id = Guid.NewGuid(), Code = "GRP-FLT", Name = "Filter Group", Status = KpiStatus.Active, UpdatedAt = DateTimeOffset.UtcNow };
            var kpi1 = new KpiDefinition { Id = Guid.NewGuid(), KpiGroupId = group.Id, Code = "KPI-1", Name = "One", Unit = "u", AggregationType = KpiAggregationType.Sum, Direction = KpiDirection.HigherBetter, Status = KpiStatus.Active, UpdatedAt = DateTimeOffset.UtcNow };
            var pos = new JobPosition { Id = Guid.NewGuid(), Code = "SALES", Title = "Sales", Status = RecordStatus.Active, UpdatedAt = DateTimeOffset.UtcNow };
            var posInactive = new JobPosition { Id = Guid.NewGuid(), Code = "OLD", Title = "Old", Status = RecordStatus.Inactive, UpdatedAt = DateTimeOffset.UtcNow };
            var wtAssigned = new WorkType { Id = Guid.NewGuid(), Code = "WT-A", Name = "Assigned", Status = RecordStatus.Active, UpdatedAt = DateTimeOffset.UtcNow };
            var wtUnassigned = new WorkType { Id = Guid.NewGuid(), Code = "WT-U", Name = "Unassigned", Status = RecordStatus.Active, UpdatedAt = DateTimeOffset.UtcNow };

            await context.KpiGroups.AddAsync(group);
            await context.KpiDefinitions.AddAsync(kpi1);
            await context.JobPositions.AddRangeAsync(pos, posInactive);
            await context.WorkTypes.AddRangeAsync(wtAssigned, wtUnassigned);
            await context.WorkTypeKpis.AddAsync(new WorkTypeKpi { Id = Guid.NewGuid(), WorkTypeId = wtAssigned.Id, KpiDefinitionId = kpi1.Id, EffectiveFrom = new DateOnly(2026, 1, 1), Multiplier = 1m, UpdatedAt = DateTimeOffset.UtcNow });
            await context.JobPositionWorkTypes.AddRangeAsync(
                new JobPositionWorkType { Id = Guid.NewGuid(), JobPositionId = pos.Id, WorkTypeId = wtAssigned.Id, UpdatedAt = DateTimeOffset.UtcNow },
                new JobPositionWorkType { Id = Guid.NewGuid(), JobPositionId = posInactive.Id, WorkTypeId = wtUnassigned.Id, UpdatedAt = DateTimeOffset.UtcNow });
            await context.SaveChangesAsync();

            var byKpi = await service.GetWorkTypesAsync(new WorkTypeFilterDto { KpiDefinitionId = kpi1.Id });
            Assert.Equal(["WT-A"], byKpi.Items.Select(i => i.Code).ToArray());

            var byPos = await service.GetWorkTypesAsync(new WorkTypeFilterDto { JobPositionId = pos.Id });
            Assert.Equal(["WT-A"], byPos.Items.Select(i => i.Code).ToArray());

            var unassigned = await service.GetWorkTypesAsync(new WorkTypeFilterDto { UnassignedOnly = true });
            Assert.Equal(["WT-U"], unassigned.Items.Select(i => i.Code).ToArray());

            await Assert.ThrowsAsync<ValidationException>(() =>
                service.GetWorkTypesAsync(new WorkTypeFilterDto { JobPositionId = pos.Id, UnassignedOnly = true }));
        }
    }

    [Fact]
    public async Task GetWorkTypesAsync_SortsBySupportedFieldsAndRejectsInvalidSort()
    {
        var (context, service) = CreateTestEnvironment();
        using (context)
        {
            var employee = new Employee
            {
                Id = Guid.NewGuid(),
                EmployeeCode = "EMP101",
                FullName = "Sorter",
                Email = "sorter@bank.com",
                Status = EmployeeStatus.Active,
            };
            var wt1 = new WorkType { Id = Guid.NewGuid(), Code = "WT-1", Name = "Zebra", Status = RecordStatus.Active, UpdatedAt = DateTimeOffset.UtcNow };
            var wt2 = new WorkType { Id = Guid.NewGuid(), Code = "WT-2", Name = "Alpha", Status = RecordStatus.Inactive, UpdatedAt = DateTimeOffset.UtcNow };
            await context.Employees.AddAsync(employee);
            await context.WorkTypes.AddRangeAsync(wt1, wt2);
            await context.Works.AddRangeAsync(
                NewWork(wt1.Id, employee.Id, "SW1", WorkStatus.New),
                NewWork(wt1.Id, employee.Id, "SW2", WorkStatus.InProgress),
                NewWork(wt2.Id, employee.Id, "SW3", WorkStatus.New));
            await context.SaveChangesAsync();

            var byNameAsc = await service.GetWorkTypesAsync(new WorkTypeFilterDto { SortBy = "name", SortDir = "asc" });
            Assert.Equal(["WT-2", "WT-1"], byNameAsc.Items.Select(i => i.Code).ToArray());

            var byNameDesc = await service.GetWorkTypesAsync(new WorkTypeFilterDto { SortBy = "name", SortDir = "desc" });
            Assert.Equal(["WT-1", "WT-2"], byNameDesc.Items.Select(i => i.Code).ToArray());

            var byOpenDesc = await service.GetWorkTypesAsync(new WorkTypeFilterDto { SortBy = "openWorksCount", SortDir = "desc" });
            Assert.Equal(["WT-1", "WT-2"], byOpenDesc.Items.Select(i => i.Code).ToArray());

            var byOpenAsc = await service.GetWorkTypesAsync(new WorkTypeFilterDto { SortBy = "openWorksCount", SortDir = "asc" });
            Assert.Equal(["WT-2", "WT-1"], byOpenAsc.Items.Select(i => i.Code).ToArray());

            var byStatusDesc = await service.GetWorkTypesAsync(new WorkTypeFilterDto { SortBy = "status", SortDir = "desc" });
            Assert.Equal(2, byStatusDesc.Items.Count);

            var byCodeDesc = await service.GetWorkTypesAsync(new WorkTypeFilterDto { SortBy = "code", SortDir = "desc" });
            Assert.Equal(["WT-2", "WT-1"], byCodeDesc.Items.Select(i => i.Code).ToArray());

            await Assert.ThrowsAsync<ValidationException>(() =>
                service.GetWorkTypesAsync(new WorkTypeFilterDto { SortBy = "unknown" }));
            await Assert.ThrowsAsync<ValidationException>(() =>
                service.GetWorkTypesAsync(new WorkTypeFilterDto { SortDir = "sideways" }));
        }
    }

    [Fact]
    public async Task GetSummaryAsync_ComputesGlobalAndFilteredCountsExcludingBootstrapAndInactivePositions()
    {
        var (context, service) = CreateTestEnvironment();
        using (context)
        {
            var activePos = new JobPosition { Id = Guid.NewGuid(), Code = "RM", Title = "RM", Status = RecordStatus.Active, UpdatedAt = DateTimeOffset.UtcNow };
            var inactivePos = new JobPosition { Id = Guid.NewGuid(), Code = "OLD", Title = "Old", Status = RecordStatus.Inactive, UpdatedAt = DateTimeOffset.UtcNow };
            var bootstrapPos = new JobPosition { Id = Guid.NewGuid(), Code = JobPositionService.DevelopmentBootstrapCode, Title = "Dev", Status = RecordStatus.Active, UpdatedAt = DateTimeOffset.UtcNow };

            var wtActiveAssigned = new WorkType { Id = Guid.NewGuid(), Code = "WT-1", Name = "One", Status = RecordStatus.Active, UpdatedAt = DateTimeOffset.UtcNow };
            var wtActiveUnassigned = new WorkType { Id = Guid.NewGuid(), Code = "WT-2", Name = "Two", Status = RecordStatus.Active, UpdatedAt = DateTimeOffset.UtcNow };
            var wtInactiveUnassigned = new WorkType { Id = Guid.NewGuid(), Code = "WT-3", Name = "Three", Status = RecordStatus.Inactive, UpdatedAt = DateTimeOffset.UtcNow };

            await context.JobPositions.AddRangeAsync(activePos, inactivePos, bootstrapPos);
            await context.WorkTypes.AddRangeAsync(wtActiveAssigned, wtActiveUnassigned, wtInactiveUnassigned);
            await context.JobPositionWorkTypes.AddRangeAsync(
                new JobPositionWorkType { Id = Guid.NewGuid(), JobPositionId = activePos.Id, WorkTypeId = wtActiveAssigned.Id, UpdatedAt = DateTimeOffset.UtcNow },
                new JobPositionWorkType { Id = Guid.NewGuid(), JobPositionId = inactivePos.Id, WorkTypeId = wtActiveUnassigned.Id, UpdatedAt = DateTimeOffset.UtcNow },
                new JobPositionWorkType { Id = Guid.NewGuid(), JobPositionId = bootstrapPos.Id, WorkTypeId = wtInactiveUnassigned.Id, UpdatedAt = DateTimeOffset.UtcNow });
            await context.SaveChangesAsync();

            var all = await service.GetSummaryAsync();
            Assert.Equal(new WorkTypeSummaryDto(3, 2, 2, 3, 2), all);

            var active = await service.GetSummaryAsync("ACTIVE");
            Assert.Equal(new WorkTypeSummaryDto(3, 2, 2, 2, 1), active);

            var inactive = await service.GetSummaryAsync("INACTIVE");
            Assert.Equal(new WorkTypeSummaryDto(3, 2, 2, 1, 1), inactive);

            await Assert.ThrowsAsync<ValidationException>(() => service.GetSummaryAsync("BOGUS"));
        }
    }

    private static Work NewWork(Guid workTypeId, Guid employeeId, string code, WorkStatus status) => new()
    {
        Id = Guid.NewGuid(),
        Code = code,
        Title = $"Work {code}",
        WorkTypeId = workTypeId,
        AssigneeEmployeeId = employeeId,
        CreatedBy = employeeId,
        Priority = WorkPriority.Medium,
        Status = status,
        PlannedStartDate = DateOnly.FromDateTime(DateTime.UtcNow),
        PlannedEndDate = DateOnly.FromDateTime(DateTime.UtcNow.AddDays(5)),
        UpdatedAt = DateTimeOffset.UtcNow,
    };
}
