using System.Globalization;
using G54.BLL.Common.Constants;
using G54.BLL.Common.Exceptions;
using G54.BLL.Dtos.Campaign;
using G54.BLL.Services;
using G54.DAL;
using G54.DAL.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace G54.UnitTests;

public sealed class CampaignServiceTests
{
    private static AppDbContext CreateInMemoryDbContext()
    {
        var options = new DbContextOptionsBuilder<AppDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .Options;
        return new AppDbContext(options);
    }

    private static (AppDbContext Context, CampaignService Service) CreateTestEnvironment()
    {
        var context = CreateInMemoryDbContext();
        var service = new CampaignService(context, NullLogger<CampaignService>.Instance, TimeProvider.System, CampaignTestAccess.All(context));
        return (context, service);
    }

    private static async Task<(BusinessObjective Objective, WorkType WorkType, Employee Emp1, Employee Emp2)> SeedBasicTestDataAsync(AppDbContext context)
    {
        var objective = new BusinessObjective
        {
            Id = Guid.NewGuid(),
            Code = "OBJ-2026-TEST",
            Name = "Mục tiêu Kinh doanh 2026",
            StartDate = new DateOnly(2026, 1, 1),
            EndDate = new DateOnly(2026, 12, 31),
            Status = BusinessObjectiveStatus.Active,
            UpdatedAt = DateTimeOffset.UtcNow
        };

        var dept = new Department
        {
            Id = Guid.NewGuid(),
            Code = "DEPT-KHCN",
            Name = "Phòng Khách hàng Cá nhân",
            UpdatedAt = DateTimeOffset.UtcNow
        };

        var pos = new JobPosition
        {
            Id = Guid.NewGuid(),
            Code = "POS-SALES",
            Title = "RM Khách hàng cá nhân",
            Status = RecordStatus.Active,
            UpdatedAt = DateTimeOffset.UtcNow
        };

        var emp1 = new Employee
        {
            Id = Guid.NewGuid(),
            EmployeeCode = "NV-0001",
            FullName = "Nguyễn Văn A",
            Email = "nva@g54.test",
            DepartmentId = dept.Id,
            JobPositionId = pos.Id,
            Status = EmployeeStatus.Active,
            UpdatedAt = DateTimeOffset.UtcNow
        };

        var emp2 = new Employee
        {
            Id = Guid.NewGuid(),
            EmployeeCode = "NV-0002",
            FullName = "Trần Thị B",
            Email = "ttb@g54.test",
            DepartmentId = dept.Id,
            JobPositionId = pos.Id,
            Status = EmployeeStatus.Active,
            UpdatedAt = DateTimeOffset.UtcNow
        };

        var workType = new WorkType
        {
            Id = Guid.NewGuid(),
            Code = "WT-CALL",
            Name = "Tư vấn Tiết kiệm",
            Status = RecordStatus.Active,
            UpdatedAt = DateTimeOffset.UtcNow
        };

        await context.Departments.AddAsync(dept);
        await context.JobPositions.AddAsync(pos);
        await context.Employees.AddRangeAsync(emp1, emp2);
        await context.WorkTypes.AddAsync(workType);
        await context.BusinessObjectives.AddAsync(objective);
        await context.SaveChangesAsync();

        return (objective, workType, emp1, emp2);
    }

    [Fact]
    public async Task GetCampaignsAsync_ReturnsMetricsAndPagedCampaigns()
    {
        var (context, service) = CreateTestEnvironment();
        using (context)
        {
            var (objective, workType, emp1, emp2) = await SeedBasicTestDataAsync(context);

            var c1 = new BusinessCampaign
            {
                Id = Guid.NewGuid(),
                BusinessObjectiveId = objective.Id,
                Code = "CMP-AUTUMN-01",
                Name = "Chiến dịch Mùa thu",
                StartDate = new DateOnly(2026, 8, 1),
                EndDate = new DateOnly(2026, 10, 31),
                Status = BusinessCampaignStatus.Running,
                UpdatedAt = DateTimeOffset.UtcNow
            };

            var c2 = new BusinessCampaign
            {
                Id = Guid.NewGuid(),
                BusinessObjectiveId = objective.Id,
                Code = "CMP-WINTER-02",
                Name = "Chiến dịch Mùa đông",
                StartDate = new DateOnly(2026, 11, 1),
                EndDate = new DateOnly(2026, 12, 31),
                Status = BusinessCampaignStatus.Planned,
                UpdatedAt = DateTimeOffset.UtcNow
            };

            await context.BusinessCampaigns.AddRangeAsync(c1, c2);
            await context.SaveChangesAsync();

            var result = await service.GetCampaignsAsync(null, null, null, 1, 10, Guid.NewGuid());

            Assert.NotNull(result);
            Assert.Equal(2, result.Metrics.TotalCampaigns);
            Assert.Equal(1, result.Metrics.RunningCampaigns);
            Assert.Equal(1, result.Metrics.PlannedCampaigns);
            Assert.Equal(2, result.Campaigns.TotalCount);
            Assert.Equal(2, result.Campaigns.Items.Count);
        }
    }

    [Fact]
    public async Task GetCampaignsAsync_FiltersBySearchAndStatus()
    {
        var (context, service) = CreateTestEnvironment();
        using (context)
        {
            var (objective, _, _, _) = await SeedBasicTestDataAsync(context);

            var c1 = new BusinessCampaign
            {
                Id = Guid.NewGuid(),
                BusinessObjectiveId = objective.Id,
                Code = "CMP-DEPOSIT",
                Name = "Huy động tiền gửi",
                StartDate = new DateOnly(2026, 8, 1),
                EndDate = new DateOnly(2026, 10, 31),
                Status = BusinessCampaignStatus.Running,
                UpdatedAt = DateTimeOffset.UtcNow
            };

            var c2 = new BusinessCampaign
            {
                Id = Guid.NewGuid(),
                BusinessObjectiveId = objective.Id,
                Code = "CMP-LOAN",
                Name = "Gói vay tiêu dùng",
                StartDate = new DateOnly(2026, 11, 1),
                EndDate = new DateOnly(2026, 12, 31),
                Status = BusinessCampaignStatus.Planned,
                UpdatedAt = DateTimeOffset.UtcNow
            };

            await context.BusinessCampaigns.AddRangeAsync(c1, c2);
            await context.SaveChangesAsync();

            var searchResult = await service.GetCampaignsAsync("tiền gửi", null, null, 1, 10, Guid.NewGuid());
            Assert.Single(searchResult.Campaigns.Items);
            Assert.Equal("CMP-DEPOSIT", searchResult.Campaigns.Items[0].Code);

            var statusResult = await service.GetCampaignsAsync(null, "PLANNED", null, 1, 10, Guid.NewGuid());
            Assert.Single(statusResult.Campaigns.Items);
            Assert.Equal("CMP-LOAN", statusResult.Campaigns.Items[0].Code);
        }
    }

    [Fact]
    public async Task GetCampaignByIdAsync_ReturnsDetailsAndCalculatesMetrics()
    {
        var (context, service) = CreateTestEnvironment();
        using (context)
        {
            var (objective, workType, emp1, emp2) = await SeedBasicTestDataAsync(context);

            var campaign = new BusinessCampaign
            {
                Id = Guid.NewGuid(),
                BusinessObjectiveId = objective.Id,
                Code = "CMP-DETAIL-01",
                Name = "Chiến dịch Xem chi tiết",
                StartDate = new DateOnly(2026, 8, 1),
                EndDate = new DateOnly(2026, 10, 31),
                Status = BusinessCampaignStatus.Running,
                UpdatedAt = DateTimeOffset.UtcNow
            };

            var p1 = new Participant
            {
                Id = Guid.NewGuid(),
                BusinessCampaignId = campaign.Id,
                EmployeeId = emp1.Id,
                UpdatedAt = DateTimeOffset.UtcNow
            };

            var cwt = new CampaignWorkType
            {
                Id = Guid.NewGuid(),
                BusinessCampaignId = campaign.Id,
                WorkTypeId = workType.Id,
                UpdatedAt = DateTimeOffset.UtcNow
            };

            var w1 = new Work
            {
                Id = Guid.NewGuid(),
                Code = "TSK-001",
                Title = "Nhiệm vụ 1",
                BusinessCampaignId = campaign.Id,
                AssigneeEmployeeId = emp1.Id,
                CreatedBy = emp1.Id,
                WorkTypeId = workType.Id,
                Status = WorkStatus.Done,
                UpdatedAt = DateTimeOffset.UtcNow
            };

            var w2 = new Work
            {
                Id = Guid.NewGuid(),
                Code = "TSK-002",
                Title = "Nhiệm vụ 2",
                BusinessCampaignId = campaign.Id,
                AssigneeEmployeeId = emp1.Id,
                CreatedBy = emp1.Id,
                WorkTypeId = workType.Id,
                Status = WorkStatus.InProgress,
                UpdatedAt = DateTimeOffset.UtcNow
            };

            var cust1 = new CampaignCustomer
            {
                Id = Guid.NewGuid(),
                BusinessCampaignId = campaign.Id,
                CustomerCif = "CUST-D01",
                CustomerName = "Khách hàng 1",
                AssigneeEmployeeId = emp1.Id,
                ContactStatus = CampaignContactStatus.Closed,
                ClosedWorkTypeId = workType.Id,
                UpdatedAt = DateTimeOffset.UtcNow,
            };
            var cust2 = new CampaignCustomer
            {
                Id = Guid.NewGuid(),
                BusinessCampaignId = campaign.Id,
                CustomerCif = "CUST-D02",
                CustomerName = "Khách hàng 2",
                ContactStatus = CampaignContactStatus.NotContacted,
                UpdatedAt = DateTimeOffset.UtcNow,
            };

            await context.BusinessCampaigns.AddAsync(campaign);
            await context.Participants.AddAsync(p1);
            await context.CampaignWorkTypes.AddAsync(cwt);
            await context.Works.AddRangeAsync(w1, w2);
            await context.CampaignCustomers.AddRangeAsync(cust1, cust2);
            await context.SaveChangesAsync();

            var detail = await service.GetCampaignByIdAsync(campaign.Id, Guid.NewGuid());

            Assert.NotNull(detail);
            Assert.Equal("CMP-DETAIL-01", detail.Code);
            Assert.Single(detail.WorkTypes);
            Assert.Single(detail.Participants);
            Assert.Equal(2, detail.Metrics.TotalWorksCount);
            Assert.Equal(1, detail.Metrics.CompletedWorksCount);
            Assert.Equal(1, detail.Metrics.InExecutionWorksCount);
            Assert.Equal(50.0m, detail.Metrics.ProgressPercent);
            Assert.Equal(2, detail.Metrics.CustomerTotal);
            Assert.Equal(1, detail.Metrics.CustomerUnassigned);
            Assert.Equal(1, detail.Metrics.CustomerClosed);
            Assert.Equal(1, detail.Metrics.CustomerHandled);
            Assert.Equal(0, detail.Metrics.CustomerVerified); // closed without a verified work
            Assert.True(detail.CanGenerateBatchWork);
            Assert.False(detail.CanApprove); // Running status cannot be approved again
        }
    }

    [Fact]
    public async Task CreateCampaignAsync_Success_CreatesPlannedCampaign()
    {
        var (context, service) = CreateTestEnvironment();
        using (context)
        {
            var (objective, workType, emp1, emp2) = await SeedBasicTestDataAsync(context);

            var request = new CreateCampaignRequestDto(
                BusinessObjectiveId: objective.Id,
                Name: "Chiến dịch Mới Tạo",
                Description: "Mô tả chiến dịch",
                StartDate: new DateOnly(2026, 9, 1),
                EndDate: new DateOnly(2026, 11, 30),
                WorkTypeIds: [workType.Id],
                ParticipantEmployeeIds: [emp1.Id, emp2.Id]);

            var result = await service.CreateCampaignAsync(request, Guid.NewGuid());

            Assert.NotNull(result);
            Assert.Equal("CMP-2026-001", result.Code);
            Assert.Equal("PLANNED", result.Status);
            Assert.Equal(2, result.Participants.Count);
            Assert.Single(result.WorkTypes);
            Assert.True(result.CanApprove);
        }
    }

    [Fact]
    public async Task CreateCampaignAsync_TakesTheNextNumberOfTheYear_AndIgnoresOtherCodeForms()
    {
        var (context, service) = CreateTestEnvironment();
        using (context)
        {
            var (objective, workType, _, _) = await SeedBasicTestDataAsync(context);
            Task<CampaignDetailDto> CreateAsync(int year) => service.CreateCampaignAsync(
                new CreateCampaignRequestDto(objective.Id, "Chiến dịch", null, new DateOnly(year, 1, 4), new DateOnly(year, 3, 31), [workType.Id]),
                Guid.NewGuid());

            Assert.Equal("CMP-2027-001", (await CreateAsync(2027)).Code);

            string[] existing = ["CMP-2027-041", "CMP-2027-Q4-HDV", "CMP-HN-TS-2027Q1", "CMP-2028-090"];
            context.BusinessCampaigns.AddRange(existing.Select(code => new BusinessCampaign
            {
                Id = Guid.NewGuid(),
                BusinessObjectiveId = objective.Id,
                Code = code,
                Name = code,
                UpdatedAt = DateTimeOffset.UtcNow,
            }));
            await context.SaveChangesAsync();

            Assert.Equal("CMP-2027-042", (await CreateAsync(2027)).Code);
        }
    }

    [Theory]
    [InlineData("0")]
    [InlineData("-1")]
    [InlineData("0.00001")]
    [InlineData("10000000000000")]
    public async Task CreateCampaignAsync_RejectsATargetOutOfRange(string target)
    {
        var (context, service) = CreateTestEnvironment();
        using (context)
        {
            var (objective, workType, _, _) = await SeedBasicTestDataAsync(context);
            var request = new CreateCampaignRequestDto(
                objective.Id, "Chiến dịch", null, new DateOnly(2027, 1, 4), new DateOnly(2027, 3, 31), [workType.Id],
                TargetValue: decimal.Parse(target, CultureInfo.InvariantCulture));

            await Assert.ThrowsAsync<ValidationException>(() => service.CreateCampaignAsync(request, Guid.NewGuid()));
            Assert.Empty(context.BusinessCampaigns);
        }
    }

    [Fact]
    public async Task UpdateCampaignAsync_LocksAStoredTargetOnceTheCampaignLeftPlanned()
    {
        var (context, service) = CreateTestEnvironment();
        using (context)
        {
            var (objective, workType, _, _) = await SeedBasicTestDataAsync(context);
            var created = await service.CreateCampaignAsync(
                new CreateCampaignRequestDto(objective.Id, "Chiến dịch", null, new DateOnly(2027, 1, 4), new DateOnly(2027, 3, 31), [workType.Id]),
                Guid.NewGuid());
            Assert.Null(created.TargetValue);
            var campaign = await context.BusinessCampaigns.SingleAsync();
            async Task<decimal?> SaveAsync(decimal? target) => (await service.UpdateCampaignAsync(
                campaign.Id,
                new UpdateCampaignRequestDto("Chiến dịch", null, campaign.StartDate, campaign.EndDate, TargetValue: target),
                Guid.NewGuid())).TargetValue;

            Assert.Equal(50m, await SaveAsync(50m));
            Assert.Equal(60m, await SaveAsync(60m)); // still PLANNED
            campaign.Status = BusinessCampaignStatus.Running;
            Assert.Equal(60m, await SaveAsync(null)); // omitted keeps it
            Assert.Equal(60m, await SaveAsync(60m));
            Assert.Equal(409, (await Assert.ThrowsAsync<ConflictException>(() => SaveAsync(61m))).StatusCode);

            campaign.TargetValue = null; // an older running campaign gets its target once
            Assert.Equal(70m, await SaveAsync(70m));
            await Assert.ThrowsAsync<ConflictException>(() => SaveAsync(71m));
        }
    }

    [Fact]
    public async Task CreateCampaignAsync_ThrowsValidation_WhenDatesInvalid()
    {
        var (context, service) = CreateTestEnvironment();
        using (context)
        {
            var (objective, _, _, _) = await SeedBasicTestDataAsync(context);

            var request = new CreateCampaignRequestDto(
                BusinessObjectiveId: objective.Id,
                Name: "Sai ngày",
                Description: null,
                StartDate: new DateOnly(2026, 11, 30),
                EndDate: new DateOnly(2026, 9, 1)); // End < Start

            await Assert.ThrowsAsync<ValidationException>(() =>
                service.CreateCampaignAsync(request, Guid.NewGuid()));
        }
    }

    [Fact]
    public async Task UpdateCampaignAsync_Success_UpdatesFieldsAndRelations()
    {
        var (context, service) = CreateTestEnvironment();
        using (context)
        {
            var (objective, workType, emp1, emp2) = await SeedBasicTestDataAsync(context);

            var campaign = new BusinessCampaign
            {
                Id = Guid.NewGuid(),
                BusinessObjectiveId = objective.Id,
                Code = "CMP-EDIT-01",
                Name = "Chiến dịch Ban đầu",
                StartDate = new DateOnly(2026, 9, 1),
                EndDate = DateOnly.FromDateTime(DateTime.UtcNow.AddDays(30)),
                Status = BusinessCampaignStatus.Planned,
                UpdatedAt = DateTimeOffset.UtcNow
            };
            await context.BusinessCampaigns.AddAsync(campaign);
            await context.SaveChangesAsync();

            var updateReq = new UpdateCampaignRequestDto(
                Name: "Chiến dịch Đã Cập Nhật",
                Description: "Cập nhật mô tả mới",
                StartDate: new DateOnly(2026, 9, 5),
                EndDate: new DateOnly(2026, 12, 15),
                WorkTypeIds: [workType.Id],
                ParticipantEmployeeIds: [emp1.Id]);

            var updated = await service.UpdateCampaignAsync(campaign.Id, updateReq, Guid.NewGuid());

            Assert.Equal("Chiến dịch Đã Cập Nhật", updated.Name);
            Assert.Equal(new DateOnly(2026, 9, 5), updated.StartDate);
            Assert.Equal(new DateOnly(2026, 12, 15), updated.EndDate);
            Assert.Single(updated.Participants);
            Assert.Equal(emp1.Id, updated.Participants[0].EmployeeId);
        }
    }

    [Fact]
    public async Task UpdateCampaignAsync_ThrowsValidationError_WhenEndDateEarlierThanTasks()
    {
        var (context, service) = CreateTestEnvironment();
        using (context)
        {
            var (objective, workType, emp1, _) = await SeedBasicTestDataAsync(context);

            var campaign = new BusinessCampaign
            {
                Id = Guid.NewGuid(),
                BusinessObjectiveId = objective.Id,
                Code = "CMP-BOUND-01",
                Name = "Chiến dịch Giới hạn Ngày",
                StartDate = new DateOnly(2026, 9, 1),
                EndDate = DateOnly.FromDateTime(DateTime.UtcNow.AddDays(30)),
                Status = BusinessCampaignStatus.Running,
                UpdatedAt = DateTimeOffset.UtcNow
            };

            var work = new Work
            {
                Id = Guid.NewGuid(),
                Code = "TSK-BOUND-01",
                Title = "Nhiệm vụ có hạn 25/11",
                BusinessCampaignId = campaign.Id,
                AssigneeEmployeeId = emp1.Id,
                CreatedBy = emp1.Id,
                PlannedEndDate = new DateOnly(2026, 11, 25),
                UpdatedAt = DateTimeOffset.UtcNow
            };

            await context.BusinessCampaigns.AddAsync(campaign);
            await context.Works.AddAsync(work);
            await context.SaveChangesAsync();

            // Try to set campaign end date to 20/11 (< 25/11)
            var updateReq = new UpdateCampaignRequestDto(
                Name: "Sửa ngày kết thúc quá sớm",
                Description: null,
                StartDate: new DateOnly(2026, 9, 1),
                EndDate: new DateOnly(2026, 11, 20));

            var ex = await Assert.ThrowsAsync<ValidationException>(() =>
                service.UpdateCampaignAsync(campaign.Id, updateReq, Guid.NewGuid()));

            Assert.Equal(ErrorCodes.ValidationError, ex.ErrorCode);
        }
    }

    [Fact]
    public async Task DeleteCampaignAsync_Success_WhenNoWorksGenerated()
    {
        var (context, service) = CreateTestEnvironment();
        using (context)
        {
            var (objective, _, _, _) = await SeedBasicTestDataAsync(context);

            var campaign = new BusinessCampaign
            {
                Id = Guid.NewGuid(),
                BusinessObjectiveId = objective.Id,
                Code = "CMP-DEL-01",
                Name = "Chiến dịch Chưa chạy",
                StartDate = new DateOnly(2026, 9, 1),
                EndDate = DateOnly.FromDateTime(DateTime.UtcNow.AddDays(30)),
                Status = BusinessCampaignStatus.Planned,
                UpdatedAt = DateTimeOffset.UtcNow
            };
            await context.BusinessCampaigns.AddAsync(campaign);
            await context.SaveChangesAsync();

            await service.DeleteCampaignAsync(campaign.Id, Guid.NewGuid());

            var deleted = await context.BusinessCampaigns.FindAsync(campaign.Id);
            Assert.Null(deleted);
        }
    }

    [Fact]
    public async Task DeleteCampaignAsync_ThrowsConflict_WhenWorksAlreadyGenerated()
    {
        var (context, service) = CreateTestEnvironment();
        using (context)
        {
            var (objective, _, emp1, _) = await SeedBasicTestDataAsync(context);

            var campaign = new BusinessCampaign
            {
                Id = Guid.NewGuid(),
                BusinessObjectiveId = objective.Id,
                Code = "CMP-HAS-WORKS",
                Name = "Chiến dịch đã có task",
                StartDate = new DateOnly(2026, 9, 1),
                EndDate = DateOnly.FromDateTime(DateTime.UtcNow.AddDays(30)),
                Status = BusinessCampaignStatus.Planned,
                UpdatedAt = DateTimeOffset.UtcNow
            };

            var work = new Work
            {
                Id = Guid.NewGuid(),
                Code = "TSK-01",
                Title = "Task 1",
                BusinessCampaignId = campaign.Id,
                AssigneeEmployeeId = emp1.Id,
                CreatedBy = emp1.Id,
                UpdatedAt = DateTimeOffset.UtcNow
            };

            await context.BusinessCampaigns.AddAsync(campaign);
            await context.Works.AddAsync(work);
            await context.SaveChangesAsync();

            var ex = await Assert.ThrowsAsync<BusinessRuleException>(() =>
                service.DeleteCampaignAsync(campaign.Id, Guid.NewGuid()));

            Assert.Equal(ErrorCodes.Conflict, ex.ErrorCode);
        }
    }

    [Fact]
    public async Task DecideCampaignAsync_ApproveAsCreator_TransitionsToRunning()
    {
        var (context, service) = CreateTestEnvironment();
        using (context)
        {
            var (objective, workType, creator, participant) = await SeedBasicTestDataAsync(context);

            var campaign = new BusinessCampaign
            {
                Id = Guid.NewGuid(),
                BusinessObjectiveId = objective.Id,
                Code = "CMP-APPROVE-01",
                Name = "Chiến dịch Chờ duyệt",
                StartDate = DateOnly.FromDateTime(DateTime.UtcNow),
                EndDate = DateOnly.FromDateTime(DateTime.UtcNow.AddDays(30)),
                CreatedBy = creator.Id,
                Status = BusinessCampaignStatus.Planned,
                UpdatedAt = DateTimeOffset.UtcNow
            };
            await context.BusinessCampaigns.AddAsync(campaign);
            await context.SaveChangesAsync();
            await CampaignApprovalTests.MakeReadyAsync(context, campaign, workType, participant);

            var detail = await service.GetCampaignByIdAsync(campaign.Id, creator.Id);
            Assert.True(detail.CanApprove);

            var req = new CampaignDecisionRequestDto("APPROVE", "Đồng ý phê duyệt");
            var result = await service.DecideCampaignAsync(campaign.Id, req, creator.Id);

            Assert.Equal("RUNNING", result.Status);
            var updated = await context.BusinessCampaigns.FindAsync(campaign.Id);
            Assert.Equal(BusinessCampaignStatus.Running, updated!.Status);
        }
    }

    [Fact]
    public async Task DecideCampaignAsync_ThrowsMakerCannotBeChecker_WhenApproverIsParticipant_BR02()
    {
        var (context, service) = CreateTestEnvironment();
        using (context)
        {
            var (objective, _, emp1, _) = await SeedBasicTestDataAsync(context);

            var campaign = new BusinessCampaign
            {
                Id = Guid.NewGuid(),
                BusinessObjectiveId = objective.Id,
                Code = "CMP-MAKER-CHECKER",
                Name = "Chiến dịch BR-02",
                StartDate = DateOnly.FromDateTime(DateTime.UtcNow),
                EndDate = DateOnly.FromDateTime(DateTime.UtcNow.AddDays(30)),
                Status = BusinessCampaignStatus.Planned,
                UpdatedAt = DateTimeOffset.UtcNow
            };

            var part = new Participant
            {
                Id = Guid.NewGuid(),
                BusinessCampaignId = campaign.Id,
                EmployeeId = emp1.Id,
                UpdatedAt = DateTimeOffset.UtcNow
            };

            await context.BusinessCampaigns.AddAsync(campaign);
            await context.Participants.AddAsync(part);
            await context.SaveChangesAsync();

            // Employee 1 attempts to approve own campaign plan
            var req = new CampaignDecisionRequestDto("APPROVE");
            var ex = await Assert.ThrowsAsync<BusinessRuleException>(() =>
                service.DecideCampaignAsync(campaign.Id, req, emp1.Id));

            Assert.Equal(ErrorCodes.MakerCannotBeChecker, ex.ErrorCode);
        }
    }

    [Fact]
    public async Task BatchGenerateWorkAsync_RoundRobin_GeneratesTasksEvenlyWithBR25()
    {
        var (context, service) = CreateTestEnvironment();
        using (context)
        {
            var (objective, workType, emp1, emp2) = await SeedBasicTestDataAsync(context);

            var campaign = new BusinessCampaign
            {
                Id = Guid.NewGuid(),
                BusinessObjectiveId = objective.Id,
                Code = "CMP-BATCH-RR",
                Name = "Chiến dịch Batch Round Robin",
                StartDate = new DateOnly(2026, 10, 1),
                EndDate = new DateOnly(2026, 10, 31),
                Status = BusinessCampaignStatus.Running,
                UpdatedAt = DateTimeOffset.UtcNow
            };

            var p1 = new Participant
            {
                Id = Guid.NewGuid(),
                BusinessCampaignId = campaign.Id,
                EmployeeId = emp1.Id,
                UpdatedAt = DateTimeOffset.UtcNow
            };

            var p2 = new Participant
            {
                Id = Guid.NewGuid(),
                BusinessCampaignId = campaign.Id,
                EmployeeId = emp2.Id,
                UpdatedAt = DateTimeOffset.UtcNow
            };

            await context.BusinessCampaigns.AddAsync(campaign);
            await context.Participants.AddRangeAsync(p1, p2);
            await context.CampaignWorkTypes.AddAsync(new CampaignWorkType
            {
                Id = Guid.NewGuid(),
                BusinessCampaignId = campaign.Id,
                WorkTypeId = workType.Id,
                UpdatedAt = DateTimeOffset.UtcNow
            });
            await context.SaveChangesAsync();

            var req = new BatchWorkGeneratorRequestDto(
                WorkTypeId: workType.Id,
                LeadPoolSource: "Pool KH Đáo hạn tháng 10",
                AllocationRule: "ROUND_ROBIN",
                TotalLeadsCount: 6,
                WorkTitleTemplate: "Tiếp cận khách hàng {CustomerName} - {CampaignCode}",
                EstimatedHours: 1.5m,
                PlannedStartDate: new DateOnly(2026, 10, 2),
                PlannedEndDate: new DateOnly(2026, 10, 20),
                Priority: "HIGH",
                Leads:
                [
                    new BatchLeadItemDto("CUST-001", "Nguyễn An", "Khách hàng thân thiết"),
                    new BatchLeadItemDto("CUST-002", "Trần Bình", "Tiền gửi 300tr")
                ]);

            var result = await service.BatchGenerateWorkAsync(campaign.Id, req, emp1.Id);

            Assert.Equal(6, result.TotalGenerated);
            Assert.Equal(2, result.ParticipantCount);
            Assert.Equal(3.0m, result.TasksPerParticipantAverage);
            Assert.Equal(6, result.GeneratedTaskCodes.Count);

            var generatedWorks = await context.Works.Where(w => w.BusinessCampaignId == campaign.Id).ToListAsync();
            Assert.Equal(6, generatedWorks.Count);

            // Verify BR-25 7-day exclusivity note is present
            foreach (var w in generatedWorks)
            {
                Assert.Contains("Khóa độc quyền 7 ngày", w.Description);
                Assert.StartsWith("TSK-CMP-BATCH-RR-", w.Code);
            }

            // Verify Round-Robin alternation
            var emp1WorksCount = generatedWorks.Count(w => w.AssigneeEmployeeId == emp1.Id);
            var emp2WorksCount = generatedWorks.Count(w => w.AssigneeEmployeeId == emp2.Id);
            Assert.Equal(3, emp1WorksCount);
            Assert.Equal(3, emp2WorksCount);
        }
    }

    [Fact]
    public async Task BatchGenerateWorkAsync_LoadBalancing_AssignsToParticipantWithLowestLoad()
    {
        var (context, service) = CreateTestEnvironment();
        using (context)
        {
            var (objective, workType, emp1, emp2) = await SeedBasicTestDataAsync(context);

            var campaign = new BusinessCampaign
            {
                Id = Guid.NewGuid(),
                BusinessObjectiveId = objective.Id,
                Code = "CMP-LOAD-BAL",
                Name = "Chiến dịch Cân bằng tải",
                StartDate = new DateOnly(2026, 10, 1),
                EndDate = new DateOnly(2026, 10, 31),
                Status = BusinessCampaignStatus.Running,
                UpdatedAt = DateTimeOffset.UtcNow
            };

            var p1 = new Participant
            {
                Id = Guid.NewGuid(),
                BusinessCampaignId = campaign.Id,
                EmployeeId = emp1.Id,
                UpdatedAt = DateTimeOffset.UtcNow
            };

            var p2 = new Participant
            {
                Id = Guid.NewGuid(),
                BusinessCampaignId = campaign.Id,
                EmployeeId = emp2.Id,
                UpdatedAt = DateTimeOffset.UtcNow
            };

            // Pre-seed emp1 with 2 active tasks, emp2 with 0 tasks
            var existingWork1 = new Work
            {
                Id = Guid.NewGuid(),
                Code = "TSK-PRE-01",
                Title = "Việc cũ 1",
                AssigneeEmployeeId = emp1.Id,
                CreatedBy = emp1.Id,
                Status = WorkStatus.InProgress,
                UpdatedAt = DateTimeOffset.UtcNow
            };

            var existingWork2 = new Work
            {
                Id = Guid.NewGuid(),
                Code = "TSK-PRE-02",
                Title = "Việc cũ 2",
                AssigneeEmployeeId = emp1.Id,
                CreatedBy = emp1.Id,
                Status = WorkStatus.New,
                UpdatedAt = DateTimeOffset.UtcNow
            };

            await context.BusinessCampaigns.AddAsync(campaign);
            await context.Participants.AddRangeAsync(p1, p2);
            await context.Works.AddRangeAsync(existingWork1, existingWork2);
            await context.CampaignWorkTypes.AddAsync(new CampaignWorkType
            {
                Id = Guid.NewGuid(),
                BusinessCampaignId = campaign.Id,
                WorkTypeId = workType.Id,
                UpdatedAt = DateTimeOffset.UtcNow
            });
            await context.SaveChangesAsync();

            // Generate 3 tasks with LOAD_BALANCING:
            // Initial: emp1 has 2, emp2 has 0
            // Task 1 -> emp2 (emp2 now 1)
            // Task 2 -> emp2 (emp2 now 2)
            // Task 3 -> emp1 or emp2 (both at 2)
            var req = new BatchWorkGeneratorRequestDto(
                WorkTypeId: workType.Id,
                LeadPoolSource: "Pool Tải",
                AllocationRule: "LOAD_BALANCING",
                TotalLeadsCount: 3);

            var result = await service.BatchGenerateWorkAsync(campaign.Id, req, emp1.Id);
            Assert.Equal(3, result.TotalGenerated);

            var campaignTasks = await context.Works.Where(w => w.BusinessCampaignId == campaign.Id).ToListAsync();
            var emp2CampaignTasks = campaignTasks.Count(w => w.AssigneeEmployeeId == emp2.Id);
            // Emp2 started with 0 so must have received at least 2 of the 3 tasks
            Assert.True(emp2CampaignTasks >= 2);
        }
    }

    [Fact]
    public async Task BatchGenerateWorkAsync_LoadBalancing_CountsOverdueWorkAsLoad()
    {
        var (context, service) = CreateTestEnvironment();
        using (context)
        {
            var (objective, workType, emp1, emp2) = await SeedBasicTestDataAsync(context);

            var campaign = new BusinessCampaign
            {
                Id = Guid.NewGuid(),
                BusinessObjectiveId = objective.Id,
                Code = "CMP-LOAD-OVD",
                Name = "Campaign overdue load",
                StartDate = new DateOnly(2026, 10, 1),
                EndDate = new DateOnly(2026, 10, 31),
                Status = BusinessCampaignStatus.Running,
                UpdatedAt = DateTimeOffset.UtcNow,
            };

            await context.BusinessCampaigns.AddAsync(campaign);
            await context.Participants.AddRangeAsync(
                new Participant { Id = Guid.NewGuid(), BusinessCampaignId = campaign.Id, EmployeeId = emp1.Id, UpdatedAt = DateTimeOffset.UtcNow },
                new Participant { Id = Guid.NewGuid(), BusinessCampaignId = campaign.Id, EmployeeId = emp2.Id, UpdatedAt = DateTimeOffset.UtcNow });
            await context.CampaignWorkTypes.AddAsync(new CampaignWorkType
            {
                Id = Guid.NewGuid(),
                BusinessCampaignId = campaign.Id,
                WorkTypeId = workType.Id,
                UpdatedAt = DateTimeOffset.UtcNow
            });

            // emp1 is buried in overdue work; emp2 is idle. Overdue work must still count as load.
            for (var i = 0; i < 3; i++)
            {
                await context.Works.AddAsync(new Work
                {
                    Id = Guid.NewGuid(),
                    Code = $"TSK-OVD-{i}",
                    Title = $"Overdue {i}",
                    AssigneeEmployeeId = emp1.Id,
                    Status = WorkStatus.Overdue,
                    UpdatedAt = DateTimeOffset.UtcNow,
                });
            }

            await context.SaveChangesAsync();

            var req = new BatchWorkGeneratorRequestDto(
                WorkTypeId: workType.Id,
                LeadPoolSource: "Pool",
                AllocationRule: "LOAD_BALANCING",
                TotalLeadsCount: 3);

            await service.BatchGenerateWorkAsync(campaign.Id, req, emp1.Id);

            var generated = await context.Works.Where(w => w.BusinessCampaignId == campaign.Id).ToListAsync();
            Assert.Equal(3, generated.Count(w => w.AssigneeEmployeeId == emp2.Id));
        }
    }

    [Fact]
    public async Task GetCampaignByIdAsync_OverdueWorkCountsAsInExecution()
    {
        var (context, service) = CreateTestEnvironment();
        using (context)
        {
            var (objective, _, emp1, _) = await SeedBasicTestDataAsync(context);

            var campaign = new BusinessCampaign
            {
                Id = Guid.NewGuid(),
                BusinessObjectiveId = objective.Id,
                Code = "CMP-OVD-DETAIL",
                Name = "Campaign overdue detail",
                StartDate = new DateOnly(2026, 10, 1),
                EndDate = new DateOnly(2026, 10, 31),
                Status = BusinessCampaignStatus.Running,
                UpdatedAt = DateTimeOffset.UtcNow,
            };

            await context.BusinessCampaigns.AddAsync(campaign);
            await context.Works.AddAsync(new Work
            {
                Id = Guid.NewGuid(),
                Code = "TSK-OVD-D1",
                Title = "Overdue",
                BusinessCampaignId = campaign.Id,
                AssigneeEmployeeId = emp1.Id,
                Status = WorkStatus.Overdue,
                UpdatedAt = DateTimeOffset.UtcNow,
            });
            await context.SaveChangesAsync();

            var detail = await service.GetCampaignByIdAsync(campaign.Id, Guid.NewGuid());

            Assert.Equal(1, detail.Metrics.InExecutionWorksCount);
            Assert.Equal(0, detail.Metrics.PendingWorksCount);
        }
    }
    [Fact]
    public async Task BatchGenerateWorkAsync_ThrowsValidationError_WhenDeadlineExceedsCampaignEndDate()
    {
        var (context, service) = CreateTestEnvironment();
        using (context)
        {
            var (objective, workType, emp1, _) = await SeedBasicTestDataAsync(context);

            var campaign = new BusinessCampaign
            {
                Id = Guid.NewGuid(),
                BusinessObjectiveId = objective.Id,
                Code = "CMP-WORK-DEADLINE",
                Name = "Chiến dịch Hạn chót",
                StartDate = new DateOnly(2026, 10, 1),
                EndDate = new DateOnly(2026, 10, 15),
                Status = BusinessCampaignStatus.Running,
                UpdatedAt = DateTimeOffset.UtcNow
            };

            var p1 = new Participant
            {
                Id = Guid.NewGuid(),
                BusinessCampaignId = campaign.Id,
                EmployeeId = emp1.Id,
                UpdatedAt = DateTimeOffset.UtcNow
            };

            await context.BusinessCampaigns.AddAsync(campaign);
            await context.Participants.AddAsync(p1);
            await context.CampaignWorkTypes.AddAsync(new CampaignWorkType
            {
                Id = Guid.NewGuid(),
                BusinessCampaignId = campaign.Id,
                WorkTypeId = workType.Id,
                UpdatedAt = DateTimeOffset.UtcNow
            });
            await context.SaveChangesAsync();

            // Work planned end date 2026-10-20 exceeds campaign end date 2026-10-15
            var req = new BatchWorkGeneratorRequestDto(
                WorkTypeId: workType.Id,
                LeadPoolSource: "Test Pool",
                AllocationRule: "ROUND_ROBIN",
                TotalLeadsCount: 1,
                PlannedEndDate: new DateOnly(2026, 10, 20));

            var ex = await Assert.ThrowsAsync<ValidationException>(() =>
                service.BatchGenerateWorkAsync(campaign.Id, req, Guid.NewGuid()));

            Assert.Equal(ErrorCodes.ValidationError, ex.ErrorCode);
        }
    }

    [Fact]
    public async Task BatchGenerateWorkAsync_ThrowsValidationError_WhenNoActiveParticipants_BR41()
    {
        var (context, service) = CreateTestEnvironment();
        using (context)
        {
            var (objective, workType, _, _) = await SeedBasicTestDataAsync(context);

            var dept = await context.Departments.FirstAsync();
            var pos = await context.JobPositions.FirstAsync();

            // Inactive employee
            var inactiveEmp = new Employee
            {
                Id = Guid.NewGuid(),
                EmployeeCode = "NV-INACTIVE",
                FullName = "Nhân viên đã nghỉ việc",
                Email = "inactive@g54.test",
                DepartmentId = dept.Id,
                JobPositionId = pos.Id,
                Status = EmployeeStatus.Inactive,
                UpdatedAt = DateTimeOffset.UtcNow
            };
            await context.Employees.AddAsync(inactiveEmp);

            var campaign = new BusinessCampaign
            {
                Id = Guid.NewGuid(),
                BusinessObjectiveId = objective.Id,
                Code = "CMP-BR41",
                Name = "Chiến dịch chỉ có nhân sự Inactive",
                StartDate = new DateOnly(2026, 10, 1),
                EndDate = new DateOnly(2026, 10, 31),
                Status = BusinessCampaignStatus.Running,
                UpdatedAt = DateTimeOffset.UtcNow
            };

            var p1 = new Participant
            {
                Id = Guid.NewGuid(),
                BusinessCampaignId = campaign.Id,
                EmployeeId = inactiveEmp.Id,
                UpdatedAt = DateTimeOffset.UtcNow
            };

            await context.BusinessCampaigns.AddAsync(campaign);
            await context.Participants.AddAsync(p1);
            await context.CampaignWorkTypes.AddAsync(new CampaignWorkType
            {
                Id = Guid.NewGuid(),
                BusinessCampaignId = campaign.Id,
                WorkTypeId = workType.Id,
                UpdatedAt = DateTimeOffset.UtcNow
            });
            await context.SaveChangesAsync();

            var req = new BatchWorkGeneratorRequestDto(
                WorkTypeId: workType.Id,
                LeadPoolSource: "Test Pool",
                AllocationRule: "ROUND_ROBIN",
                TotalLeadsCount: 5);

            var ex = await Assert.ThrowsAsync<BusinessRuleException>(() =>
                service.BatchGenerateWorkAsync(campaign.Id, req, Guid.NewGuid()));

            Assert.Equal(ErrorCodes.ValidationError, ex.ErrorCode);
            Assert.Contains("trạng thái hoạt động", ex.Message);
        }
    }

    // =========================================================================
    // GB-333: Campaign Plan Review & Approval Tests (SCR-CMP-02 / UC70)
    // =========================================================================

    [Fact]
    public async Task DecideCampaignAsync_ApprovesPlannedCampaign_TransitionsToRunning()
    {
        var (context, service) = CreateTestEnvironment();
        using (context)
        {
            var (objective, workType, emp1, _) = await SeedBasicTestDataAsync(context);

            var campaign = new BusinessCampaign
            {
                Id = Guid.NewGuid(),
                BusinessObjectiveId = objective.Id,
                Code = "CMP-APPROVE-01",
                Name = "Chiến dịch Phê duyệt",
                StartDate = DateOnly.FromDateTime(DateTime.UtcNow),
                EndDate = DateOnly.FromDateTime(DateTime.UtcNow.AddDays(30)),
                Status = BusinessCampaignStatus.Planned,
                UpdatedAt = DateTimeOffset.UtcNow.AddHours(-1)
            };

            await context.BusinessCampaigns.AddAsync(campaign);
            await context.SaveChangesAsync();
            await CampaignApprovalTests.MakeReadyAsync(context, campaign, workType, emp1);

            var branchManagerId = Guid.NewGuid();
            var request = new CampaignDecisionRequestDto("APPROVE");

            var result = await service.DecideCampaignAsync(campaign.Id, request, branchManagerId);

            Assert.NotNull(result);
            Assert.Equal(campaign.Id, result.CampaignId);
            Assert.Equal("RUNNING", result.Status);
            Assert.Contains("thành công", result.Message);

            var updated = await context.BusinessCampaigns.FirstAsync(c => c.Id == campaign.Id);
            Assert.Equal(BusinessCampaignStatus.Running, updated.Status);
        }
    }

    [Fact]
    public async Task DecideCampaignAsync_RejectsPlannedCampaign_TransitionsToCancelled()
    {
        var (context, service) = CreateTestEnvironment();
        using (context)
        {
            var (objective, _, _, _) = await SeedBasicTestDataAsync(context);

            var campaign = new BusinessCampaign
            {
                Id = Guid.NewGuid(),
                BusinessObjectiveId = objective.Id,
                Code = "CMP-REJECT-01",
                Name = "Chiến dịch Từ chối",
                StartDate = DateOnly.FromDateTime(DateTime.UtcNow),
                EndDate = DateOnly.FromDateTime(DateTime.UtcNow.AddDays(30)),
                Status = BusinessCampaignStatus.Planned,
                UpdatedAt = DateTimeOffset.UtcNow.AddHours(-1)
            };

            await context.BusinessCampaigns.AddAsync(campaign);
            await context.SaveChangesAsync();

            var branchManagerId = Guid.NewGuid();
            var request = new CampaignDecisionRequestDto("REJECT", "Kế hoạch chưa đáp ứng mục tiêu huy động vốn quý 4");

            var result = await service.DecideCampaignAsync(campaign.Id, request, branchManagerId);

            Assert.NotNull(result);
            Assert.Equal(campaign.Id, result.CampaignId);
            Assert.Equal("CANCELLED", result.Status);
            Assert.Contains("từ chối", result.Message);
            Assert.Contains("chưa đáp ứng mục tiêu", result.Message);

            var updated = await context.BusinessCampaigns.FirstAsync(c => c.Id == campaign.Id);
            Assert.Equal(BusinessCampaignStatus.Cancelled, updated.Status);
        }
    }

    [Fact]
    public async Task DecideCampaignAsync_ApproveWithNote_IncludesNoteInMessage()
    {
        var (context, service) = CreateTestEnvironment();
        using (context)
        {
            var (objective, workType, emp1, _) = await SeedBasicTestDataAsync(context);

            var campaign = new BusinessCampaign
            {
                Id = Guid.NewGuid(),
                BusinessObjectiveId = objective.Id,
                Code = "CMP-BUDGET-01",
                Name = "Chiến dịch Ngân sách",
                StartDate = DateOnly.FromDateTime(DateTime.UtcNow),
                EndDate = DateOnly.FromDateTime(DateTime.UtcNow.AddDays(30)),
                Status = BusinessCampaignStatus.Planned,
                UpdatedAt = DateTimeOffset.UtcNow.AddHours(-1)
            };

            await context.BusinessCampaigns.AddAsync(campaign);
            await context.SaveChangesAsync();
            await CampaignApprovalTests.MakeReadyAsync(context, campaign, workType, emp1);

            var branchManagerId = Guid.NewGuid();
            var request = new CampaignDecisionRequestDto("APPROVE", "Duyệt ngân sách 150 triệu");

            var result = await service.DecideCampaignAsync(campaign.Id, request, branchManagerId);

            Assert.Equal("RUNNING", result.Status);
            Assert.Contains("150 triệu", result.Message);
        }
    }

    [Fact]
    public async Task DecideCampaignAsync_ThrowsValidationException_WhenDecisionIsNullOrWhitespace()
    {
        var (context, service) = CreateTestEnvironment();
        using (context)
        {
            var requestNull = new CampaignDecisionRequestDto(null!);
            await Assert.ThrowsAsync<ValidationException>(() =>
                service.DecideCampaignAsync(Guid.NewGuid(), requestNull, Guid.NewGuid()));

            var requestEmpty = new CampaignDecisionRequestDto("   ");
            await Assert.ThrowsAsync<ValidationException>(() =>
                service.DecideCampaignAsync(Guid.NewGuid(), requestEmpty, Guid.NewGuid()));
        }
    }

    [Fact]
    public async Task DecideCampaignAsync_ThrowsValidationException_WhenDecisionIsInvalid()
    {
        var (context, service) = CreateTestEnvironment();
        using (context)
        {
            var (objective, _, _, _) = await SeedBasicTestDataAsync(context);

            var campaign = new BusinessCampaign
            {
                Id = Guid.NewGuid(),
                BusinessObjectiveId = objective.Id,
                Code = "CMP-INVALID-DECISION",
                Name = "Chiến dịch Quyết định sai",
                StartDate = DateOnly.FromDateTime(DateTime.UtcNow),
                EndDate = DateOnly.FromDateTime(DateTime.UtcNow.AddDays(30)),
                Status = BusinessCampaignStatus.Planned,
                UpdatedAt = DateTimeOffset.UtcNow
            };

            await context.BusinessCampaigns.AddAsync(campaign);
            await context.SaveChangesAsync();

            var request = new CampaignDecisionRequestDto("PENDING");
            var ex = await Assert.ThrowsAsync<ValidationException>(() =>
                service.DecideCampaignAsync(campaign.Id, request, Guid.NewGuid()));

            Assert.Contains("APPROVE hoặc REJECT", ex.Message);
        }
    }

    [Fact]
    public async Task DecideCampaignAsync_ThrowsNotFoundException_WhenCampaignDoesNotExist()
    {
        var (context, service) = CreateTestEnvironment();
        using (context)
        {
            var request = new CampaignDecisionRequestDto("APPROVE");
            await Assert.ThrowsAsync<NotFoundException>(() =>
                service.DecideCampaignAsync(Guid.NewGuid(), request, Guid.NewGuid()));
        }
    }

    [Fact]
    public async Task DecideCampaignAsync_ThrowsMakerCannotBeChecker_WhenUserIsParticipant_BR02()
    {
        var (context, service) = CreateTestEnvironment();
        using (context)
        {
            var (objective, _, emp1, _) = await SeedBasicTestDataAsync(context);

            var campaign = new BusinessCampaign
            {
                Id = Guid.NewGuid(),
                BusinessObjectiveId = objective.Id,
                Code = "CMP-MAKER-CHECKER",
                Name = "Chiến dịch Maker-Checker",
                StartDate = DateOnly.FromDateTime(DateTime.UtcNow),
                EndDate = DateOnly.FromDateTime(DateTime.UtcNow.AddDays(30)),
                Status = BusinessCampaignStatus.Planned,
                UpdatedAt = DateTimeOffset.UtcNow
            };

            var participant = new Participant
            {
                Id = Guid.NewGuid(),
                BusinessCampaignId = campaign.Id,
                EmployeeId = emp1.Id,
                UpdatedAt = DateTimeOffset.UtcNow
            };

            await context.BusinessCampaigns.AddAsync(campaign);
            await context.Participants.AddAsync(participant);
            await context.SaveChangesAsync();

            // Direct EmployeeId as user ID
            var request = new CampaignDecisionRequestDto("APPROVE");
            var ex = await Assert.ThrowsAsync<BusinessRuleException>(() =>
                service.DecideCampaignAsync(campaign.Id, request, emp1.Id));

            Assert.Equal(ErrorCodes.MakerCannotBeChecker, ex.ErrorCode);
            Assert.Contains("không được tự duyệt hoặc từ chối", ex.Message);
        }
    }

    [Fact]
    public async Task DecideCampaignAsync_ThrowsMakerCannotBeChecker_WhenUserAccountLinkedEmployeeIsParticipant_BR02()
    {
        var (context, service) = CreateTestEnvironment();
        using (context)
        {
            var (objective, _, emp1, _) = await SeedBasicTestDataAsync(context);

            var accountId = Guid.NewGuid();
            var account = new Account
            {
                Id = accountId,
                EmployeeId = emp1.Id,
                Username = "sales_emp1",
                PasswordHash = "hash",
                UpdatedAt = DateTimeOffset.UtcNow
            };
            await context.Accounts.AddAsync(account);
            await context.SaveChangesAsync();

            var campaign = new BusinessCampaign
            {
                Id = Guid.NewGuid(),
                BusinessObjectiveId = objective.Id,
                Code = "CMP-BR02-ACCOUNT",
                Name = "Chiến dịch Phê duyệt Tài khoản Liên kết",
                StartDate = DateOnly.FromDateTime(DateTime.UtcNow),
                EndDate = DateOnly.FromDateTime(DateTime.UtcNow.AddDays(30)),
                Status = BusinessCampaignStatus.Planned,
                UpdatedAt = DateTimeOffset.UtcNow
            };

            var participant = new Participant
            {
                Id = Guid.NewGuid(),
                BusinessCampaignId = campaign.Id,
                EmployeeId = emp1.Id,
                UpdatedAt = DateTimeOffset.UtcNow
            };

            await context.BusinessCampaigns.AddAsync(campaign);
            await context.Participants.AddAsync(participant);
            await context.SaveChangesAsync();

            var request = new CampaignDecisionRequestDto("APPROVE");
            var ex = await Assert.ThrowsAsync<BusinessRuleException>(() =>
                service.DecideCampaignAsync(campaign.Id, request, accountId));

            Assert.Equal(ErrorCodes.MakerCannotBeChecker, ex.ErrorCode);
            Assert.Contains("không được tự duyệt hoặc từ chối", ex.Message);
        }
    }

    [Theory]
    [InlineData(BusinessCampaignStatus.Running)]
    [InlineData(BusinessCampaignStatus.Completed)]
    [InlineData(BusinessCampaignStatus.Cancelled)]
    [InlineData(BusinessCampaignStatus.Paused)]
    public async Task DecideCampaignAsync_ThrowsConflict_WhenCampaignNotPlanned(BusinessCampaignStatus status)
    {
        var (context, service) = CreateTestEnvironment();
        using (context)
        {
            var (objective, _, _, _) = await SeedBasicTestDataAsync(context);

            var campaign = new BusinessCampaign
            {
                Id = Guid.NewGuid(),
                BusinessObjectiveId = objective.Id,
                Code = $"CMP-CONFLICT-{status}",
                Name = $"Chiến dịch {status}",
                StartDate = DateOnly.FromDateTime(DateTime.UtcNow),
                EndDate = DateOnly.FromDateTime(DateTime.UtcNow.AddDays(30)),
                Status = status,
                UpdatedAt = DateTimeOffset.UtcNow
            };

            await context.BusinessCampaigns.AddAsync(campaign);
            await context.SaveChangesAsync();

            var request = new CampaignDecisionRequestDto("APPROVE");
            var ex = await Assert.ThrowsAsync<BusinessRuleException>(() =>
                service.DecideCampaignAsync(campaign.Id, request, Guid.NewGuid()));

            Assert.Equal(ErrorCodes.Conflict, ex.ErrorCode);
            Assert.Contains("PLANNED", ex.Message);
        }
    }

    [Fact]
    public async Task DecideCampaignAsync_ThrowsValidationError_WhenCampaignEndDateIsInThePast_BR11_BR12()
    {
        var (context, service) = CreateTestEnvironment();
        using (context)
        {
            var (objective, _, _, _) = await SeedBasicTestDataAsync(context);

            var campaign = new BusinessCampaign
            {
                Id = Guid.NewGuid(),
                BusinessObjectiveId = objective.Id,
                Code = "CMP-EXPIRED-PLAN",
                Name = "Chiến dịch Đã quá hạn",
                StartDate = DateOnly.FromDateTime(DateTime.UtcNow.AddDays(-60)),
                EndDate = DateOnly.FromDateTime(DateTime.UtcNow.AddDays(-1)),
                Status = BusinessCampaignStatus.Planned,
                UpdatedAt = DateTimeOffset.UtcNow
            };

            await context.BusinessCampaigns.AddAsync(campaign);
            await context.SaveChangesAsync();

            var request = new CampaignDecisionRequestDto("APPROVE");
            var ex = await Assert.ThrowsAsync<BusinessRuleException>(() =>
                service.DecideCampaignAsync(campaign.Id, request, Guid.NewGuid()));

            Assert.Equal(ErrorCodes.ValidationError, ex.ErrorCode);
            Assert.Contains("quá hạn", ex.Message);
        }
    }

    [Theory]
    [InlineData("2026-10-21T16:59:59+00:00", true)] // 23:59:59 on 21/10 in Vietnam: the campaign still ends today
    [InlineData("2026-10-21T17:00:00+00:00", false)] // 00:00:00 on 22/10 in Vietnam: the campaign has ended
    public async Task DecideCampaignAsync_ApproveOnTheEndDate_UsesTheVietnamCalendarDay(string utcNow, bool allowed)
    {
        var context = CreateInMemoryDbContext();
        using (context)
        {
            var service = new CampaignService(
                context,
                NullLogger<CampaignService>.Instance,
                new FixedTime(DateTimeOffset.Parse(utcNow, CultureInfo.InvariantCulture)), CampaignTestAccess.All(context));
            var (objective, workType, emp1, _) = await SeedBasicTestDataAsync(context);

            var campaign = new BusinessCampaign
            {
                Id = Guid.NewGuid(),
                BusinessObjectiveId = objective.Id,
                Code = "CMP-VN-END",
                Name = "Campaign ending on 21/10",
                StartDate = new DateOnly(2026, 9, 1),
                EndDate = new DateOnly(2026, 10, 21),
                Status = BusinessCampaignStatus.Planned,
                UpdatedAt = DateTimeOffset.UtcNow,
            };
            await context.BusinessCampaigns.AddAsync(campaign);
            await context.SaveChangesAsync();
            await CampaignApprovalTests.MakeReadyAsync(context, campaign, workType, emp1);

            var request = new CampaignDecisionRequestDto("APPROVE");
            if (allowed)
            {
                var result = await service.DecideCampaignAsync(campaign.Id, request, Guid.NewGuid());
                Assert.Equal("RUNNING", result.Status);
            }
            else
            {
                var ex = await Assert.ThrowsAsync<BusinessRuleException>(() =>
                    service.DecideCampaignAsync(campaign.Id, request, Guid.NewGuid()));
                Assert.Equal(ErrorCodes.ValidationError, ex.ErrorCode);
            }
        }
    }

    [Fact]
    public async Task BatchGenerateWorkAsync_BeforeVietnamMidnight_NamesTasksWithTheVietnamDate()
    {
        // 02:00 on 22/10 in Vietnam is still 21/10 in UTC: the generated task codes must carry 20261022.
        var context = CreateInMemoryDbContext();
        using (context)
        {
            var service = new CampaignService(
                context,
                NullLogger<CampaignService>.Instance,
                new FixedTime(DateTimeOffset.Parse("2026-10-21T19:00:00+00:00", CultureInfo.InvariantCulture)), CampaignTestAccess.All(context));
            var (objective, workType, emp1, _) = await SeedBasicTestDataAsync(context);

            var campaign = new BusinessCampaign
            {
                Id = Guid.NewGuid(),
                BusinessObjectiveId = objective.Id,
                Code = "CMP-VN-CODE",
                Name = "Campaign task code date",
                StartDate = new DateOnly(2026, 10, 1),
                EndDate = new DateOnly(2026, 10, 31),
                Status = BusinessCampaignStatus.Running,
                UpdatedAt = DateTimeOffset.UtcNow,
            };
            await context.BusinessCampaigns.AddAsync(campaign);
            await context.Participants.AddAsync(new Participant
            {
                Id = Guid.NewGuid(),
                BusinessCampaignId = campaign.Id,
                EmployeeId = emp1.Id,
                UpdatedAt = DateTimeOffset.UtcNow,
            });
            await context.CampaignWorkTypes.AddAsync(new CampaignWorkType
            {
                Id = Guid.NewGuid(),
                BusinessCampaignId = campaign.Id,
                WorkTypeId = workType.Id,
                UpdatedAt = DateTimeOffset.UtcNow
            });
            await context.SaveChangesAsync();

            var request = new BatchWorkGeneratorRequestDto(
                WorkTypeId: workType.Id,
                LeadPoolSource: "Pool",
                AllocationRule: "ROUND_ROBIN",
                TotalLeadsCount: 1,
                PlannedStartDate: new DateOnly(2026, 10, 22),
                PlannedEndDate: new DateOnly(2026, 10, 30));

            await service.BatchGenerateWorkAsync(campaign.Id, request, emp1.Id);

            var code = await context.Works.Where(w => w.BusinessCampaignId == campaign.Id).Select(w => w.Code).SingleAsync();
            Assert.Contains("-20261022-", code, StringComparison.Ordinal);
        }
    }

    private sealed class FixedTime(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now;
    }

    [Fact]
    public async Task DecideCampaignAsync_ThrowsValidationError_WhenObjectiveIsCancelled()
    {
        var (context, service) = CreateTestEnvironment();
        using (context)
        {
            var (objective, _, _, _) = await SeedBasicTestDataAsync(context);
            objective.Status = BusinessObjectiveStatus.Cancelled;

            var campaign = new BusinessCampaign
            {
                Id = Guid.NewGuid(),
                BusinessObjectiveId = objective.Id,
                Code = "CMP-OBJ-CANCELLED",
                Name = "Chiến dịch Mục tiêu bị hủy",
                StartDate = DateOnly.FromDateTime(DateTime.UtcNow),
                EndDate = DateOnly.FromDateTime(DateTime.UtcNow.AddDays(30)),
                Status = BusinessCampaignStatus.Planned,
                UpdatedAt = DateTimeOffset.UtcNow
            };

            await context.BusinessCampaigns.AddAsync(campaign);
            await context.SaveChangesAsync();

            var request = new CampaignDecisionRequestDto("APPROVE");
            var ex = await Assert.ThrowsAsync<BusinessRuleException>(() =>
                service.DecideCampaignAsync(campaign.Id, request, Guid.NewGuid()));

            Assert.Equal(ErrorCodes.ValidationError, ex.ErrorCode);
            Assert.Contains("Mục tiêu kinh doanh", ex.Message);
        }
    }

    private static async Task<(BusinessCampaign Campaign, WorkType WorkType, Employee Employee)> SeedTargetCampaignAsync(
        AppDbContext context,
        string? kpiUnit = "tài khoản")
    {
        var (objective, workType, emp1, emp2) = await SeedBasicTestDataAsync(context);
        var campaign = new BusinessCampaign
        {
            Id = Guid.NewGuid(),
            BusinessObjectiveId = objective.Id,
            Code = "CMP-TARGET",
            Name = "Chiến dịch có mức mong muốn",
            StartDate = new DateOnly(2026, 10, 1),
            EndDate = new DateOnly(2026, 10, 31),
            Status = BusinessCampaignStatus.Running,
            UpdatedAt = DateTimeOffset.UtcNow
        };
        context.BusinessCampaigns.Add(campaign);
        context.CampaignWorkTypes.Add(new CampaignWorkType
        {
            Id = Guid.NewGuid(),
            BusinessCampaignId = campaign.Id,
            WorkTypeId = workType.Id,
            UpdatedAt = DateTimeOffset.UtcNow
        });
        context.Participants.AddRange(
            new Participant { Id = Guid.NewGuid(), BusinessCampaignId = campaign.Id, EmployeeId = emp1.Id, UpdatedAt = DateTimeOffset.UtcNow },
            new Participant { Id = Guid.NewGuid(), BusinessCampaignId = campaign.Id, EmployeeId = emp2.Id, UpdatedAt = DateTimeOffset.UtcNow });
        if (kpiUnit is not null)
        {
            var kpi = new KpiDefinition
            {
                Id = Guid.NewGuid(),
                KpiGroupId = Guid.NewGuid(),
                Code = "KPI-ACC",
                Name = "Số tài khoản mở mới",
                Unit = kpiUnit,
                UpdatedAt = DateTimeOffset.UtcNow
            };
            context.KpiDefinitions.Add(kpi);
            context.WorkTypeKpis.Add(new WorkTypeKpi
            {
                Id = Guid.NewGuid(),
                WorkTypeId = workType.Id,
                KpiDefinitionId = kpi.Id,
                IsRequired = true,
                EffectiveFrom = new DateOnly(2026, 1, 1),
                UpdatedAt = DateTimeOffset.UtcNow
            });
        }

        await context.SaveChangesAsync();
        return (campaign, workType, emp1);
    }

    private static BatchWorkGeneratorRequestDto TargetRequest(Guid workTypeId, int works, decimal? target) => new(
        WorkTypeId: workTypeId,
        LeadPoolSource: "Pool KH",
        AllocationRule: "ROUND_ROBIN",
        TotalLeadsCount: works,
        PlannedEndDate: new DateOnly(2026, 10, 20),
        TargetValue: target);

    [Fact]
    public async Task BatchGenerateWorkAsync_WithTarget_SplitsItAcrossWorksAndNamesTheKpiUnit()
    {
        var (context, service) = CreateTestEnvironment();
        using (context)
        {
            var (campaign, workType, employee) = await SeedTargetCampaignAsync(context);

            await service.BatchGenerateWorkAsync(campaign.Id, TargetRequest(workType.Id, 3, 100m), employee.Id);

            var works = await context.Works.Where(w => w.BusinessCampaignId == campaign.Id).ToListAsync();
            Assert.Equal(100m, works.Sum(w => w.TargetValue));
            Assert.Equal(2, works.Count(w => w.TargetValue == 33.3333m));
            Assert.Contains(works, w => w.TargetValue == 33.3334m);
            Assert.All(works, w => Assert.Contains($"Mức mong muốn: {w.TargetValue!.Value.ToString("0.####", CultureInfo.InvariantCulture)} tài khoản.", w.Description));
        }
    }

    [Fact]
    public async Task BatchGenerateWorkAsync_WithoutTarget_LeavesTheTargetEmpty()
    {
        var (context, service) = CreateTestEnvironment();
        using (context)
        {
            var (campaign, workType, employee) = await SeedTargetCampaignAsync(context);

            await service.BatchGenerateWorkAsync(campaign.Id, TargetRequest(workType.Id, 2, null), employee.Id);

            var works = await context.Works.Where(w => w.BusinessCampaignId == campaign.Id).ToListAsync();
            Assert.All(works, w => Assert.Null(w.TargetValue));
            Assert.All(works, w => Assert.DoesNotContain("Mức mong muốn", w.Description));
        }
    }

    [Fact]
    public async Task BatchGenerateWorkAsync_TargetWithoutKpiUnit_StillRecordsTheValue()
    {
        var (context, service) = CreateTestEnvironment();
        using (context)
        {
            var (campaign, workType, employee) = await SeedTargetCampaignAsync(context, kpiUnit: null);

            await service.BatchGenerateWorkAsync(campaign.Id, TargetRequest(workType.Id, 2, 10m), employee.Id);

            var works = await context.Works.Where(w => w.BusinessCampaignId == campaign.Id).ToListAsync();
            Assert.All(works, w => Assert.Equal(5m, w.TargetValue));
            Assert.All(works, w => Assert.Contains("Mức mong muốn: 5.", w.Description));
        }
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(10_000_000_000_000)]
    public async Task BatchGenerateWorkAsync_InvalidTarget_IsRejectedAndCreatesNothing(long target)
    {
        var (context, service) = CreateTestEnvironment();
        using (context)
        {
            var (campaign, workType, employee) = await SeedTargetCampaignAsync(context);

            await Assert.ThrowsAsync<ValidationException>(() =>
                service.BatchGenerateWorkAsync(campaign.Id, TargetRequest(workType.Id, 2, target), employee.Id));

            Assert.Empty(await context.Works.ToListAsync());
        }
    }

    [Fact]
    public async Task GetCampaignByIdAsync_ReturnsTheKpiUnitOfEachWorkType()
    {
        var (context, service) = CreateTestEnvironment();
        using (context)
        {
            var (campaign, workType, _) = await SeedTargetCampaignAsync(context);

            var detail = await service.GetCampaignByIdAsync(campaign.Id, Guid.NewGuid());

            var item = Assert.Single(detail.WorkTypes);
            Assert.Equal(workType.Id, item.WorkTypeId);
            Assert.Equal("tài khoản", item.TargetUnit);
        }
    }

    // =========================================================================
    // Slice A: one-work-type rule, lifecycle (complete/cancel), end-date reminder
    // =========================================================================

    [Theory]
    [InlineData(0)]
    [InlineData(2)]
    public async Task CreateCampaignAsync_ThrowsValidation_WhenNotExactlyOneWorkType(int workTypeCount)
    {
        var (context, service) = CreateTestEnvironment();
        using (context)
        {
            var (objective, workType, _, _) = await SeedBasicTestDataAsync(context);
            var workType2 = new WorkType { Id = Guid.NewGuid(), Code = "WT-2", Name = "WT 2", Status = RecordStatus.Active, UpdatedAt = DateTimeOffset.UtcNow };
            await context.WorkTypes.AddAsync(workType2);
            await context.SaveChangesAsync();

            var workTypeIds = workTypeCount == 0 ? new List<Guid>() : new List<Guid> { workType.Id, workType2.Id };

            var request = new CreateCampaignRequestDto(
                BusinessObjectiveId: objective.Id,
                Name: "Chiến dịch kiểm tra số sản phẩm",
                Description: null,
                StartDate: new DateOnly(2026, 9, 1),
                EndDate: new DateOnly(2026, 11, 30),
                WorkTypeIds: workTypeIds);

            var ex = await Assert.ThrowsAsync<ValidationException>(() =>
                service.CreateCampaignAsync(request, Guid.NewGuid()));
            Assert.Equal(ErrorCodes.ValidationError, ex.ErrorCode);
        }
    }

    [Theory]
    [InlineData(0)]
    [InlineData(2)]
    public async Task UpdateCampaignAsync_ThrowsValidation_WhenNotExactlyOneWorkType(int workTypeCount)
    {
        var (context, service) = CreateTestEnvironment();
        using (context)
        {
            var (objective, workType, _, _) = await SeedBasicTestDataAsync(context);
            var workType2 = new WorkType { Id = Guid.NewGuid(), Code = "WT-2", Name = "WT 2", Status = RecordStatus.Active, UpdatedAt = DateTimeOffset.UtcNow };
            await context.WorkTypes.AddAsync(workType2);

            var campaign = new BusinessCampaign
            {
                Id = Guid.NewGuid(),
                BusinessObjectiveId = objective.Id,
                Code = "CMP-WT-RULE-UPD",
                Name = "Chiến dịch",
                StartDate = new DateOnly(2026, 9, 1),
                EndDate = DateOnly.FromDateTime(DateTime.UtcNow.AddDays(30)),
                Status = BusinessCampaignStatus.Planned,
                UpdatedAt = DateTimeOffset.UtcNow
            };
            await context.BusinessCampaigns.AddAsync(campaign);
            await context.SaveChangesAsync();

            var workTypeIds = workTypeCount == 0 ? new List<Guid>() : new List<Guid> { workType.Id, workType2.Id };

            var updateReq = new UpdateCampaignRequestDto(
                Name: "Chiến dịch cập nhật",
                Description: null,
                StartDate: new DateOnly(2026, 9, 1),
                EndDate: new DateOnly(2026, 11, 30),
                WorkTypeIds: workTypeIds);

            var ex = await Assert.ThrowsAsync<ValidationException>(() =>
                service.UpdateCampaignAsync(campaign.Id, updateReq, Guid.NewGuid()));
            Assert.Equal(ErrorCodes.ValidationError, ex.ErrorCode);
        }
    }

    [Fact]
    public async Task UpdateCampaignAsync_ThrowsCampaignHasAssignments_WhenChangingProductWithAssignedCustomers()
    {
        var (context, service) = CreateTestEnvironment();
        using (context)
        {
            var (objective, workType, emp1, _) = await SeedBasicTestDataAsync(context);
            var workType2 = new WorkType { Id = Guid.NewGuid(), Code = "WT-2", Name = "WT 2", Status = RecordStatus.Active, UpdatedAt = DateTimeOffset.UtcNow };
            await context.WorkTypes.AddAsync(workType2);

            var campaign = new BusinessCampaign
            {
                Id = Guid.NewGuid(),
                BusinessObjectiveId = objective.Id,
                Code = "CMP-WT-CHANGE",
                Name = "Chiến dịch có khách đã phân bổ",
                StartDate = new DateOnly(2026, 9, 1),
                EndDate = DateOnly.FromDateTime(DateTime.UtcNow.AddDays(30)),
                Status = BusinessCampaignStatus.Running,
                UpdatedAt = DateTimeOffset.UtcNow
            };
            await context.BusinessCampaigns.AddAsync(campaign);
            await context.CampaignWorkTypes.AddAsync(new CampaignWorkType
            {
                Id = Guid.NewGuid(),
                BusinessCampaignId = campaign.Id,
                WorkTypeId = workType.Id,
                UpdatedAt = DateTimeOffset.UtcNow
            });
            await context.CampaignCustomers.AddAsync(new CampaignCustomer
            {
                Id = Guid.NewGuid(),
                BusinessCampaignId = campaign.Id,
                CustomerCif = "CUST-1",
                CustomerName = "KH 1",
                AssigneeEmployeeId = emp1.Id,
                ContactStatus = CampaignContactStatus.NotContacted,
                UpdatedAt = DateTimeOffset.UtcNow,
            });
            await context.SaveChangesAsync();

            var updateReq = new UpdateCampaignRequestDto(
                Name: "Chiến dịch",
                Description: null,
                StartDate: new DateOnly(2026, 9, 1),
                EndDate: new DateOnly(2026, 11, 30),
                WorkTypeIds: [workType2.Id]);

            var ex = await Assert.ThrowsAsync<BusinessRuleException>(() =>
                service.UpdateCampaignAsync(campaign.Id, updateReq, Guid.NewGuid()));
            Assert.Equal(ErrorCodes.CampaignHasAssignments, ex.ErrorCode);
        }
    }

    [Fact]
    public async Task UpdateCampaignAsync_ThrowsCampaignHasAssignments_WhenRemovingParticipantWithAssignedCustomers()
    {
        var (context, service) = CreateTestEnvironment();
        using (context)
        {
            var (objective, workType, emp1, emp2) = await SeedBasicTestDataAsync(context);

            var campaign = new BusinessCampaign
            {
                Id = Guid.NewGuid(),
                BusinessObjectiveId = objective.Id,
                Code = "CMP-REMOVE-PARTICIPANT",
                Name = "Chiến dịch xóa thành viên",
                StartDate = new DateOnly(2026, 9, 1),
                EndDate = DateOnly.FromDateTime(DateTime.UtcNow.AddDays(30)),
                Status = BusinessCampaignStatus.Running,
                UpdatedAt = DateTimeOffset.UtcNow
            };
            await context.BusinessCampaigns.AddAsync(campaign);
            await context.CampaignWorkTypes.AddAsync(new CampaignWorkType
            {
                Id = Guid.NewGuid(),
                BusinessCampaignId = campaign.Id,
                WorkTypeId = workType.Id,
                UpdatedAt = DateTimeOffset.UtcNow
            });
            await context.Participants.AddRangeAsync(
                new Participant { Id = Guid.NewGuid(), BusinessCampaignId = campaign.Id, EmployeeId = emp1.Id, UpdatedAt = DateTimeOffset.UtcNow },
                new Participant { Id = Guid.NewGuid(), BusinessCampaignId = campaign.Id, EmployeeId = emp2.Id, UpdatedAt = DateTimeOffset.UtcNow });
            await context.CampaignCustomers.AddAsync(new CampaignCustomer
            {
                Id = Guid.NewGuid(),
                BusinessCampaignId = campaign.Id,
                CustomerCif = "CUST-1",
                CustomerName = "KH 1",
                AssigneeEmployeeId = emp1.Id,
                ContactStatus = CampaignContactStatus.NotContacted,
                UpdatedAt = DateTimeOffset.UtcNow,
            });
            await context.SaveChangesAsync();

            var updateReq = new UpdateCampaignRequestDto(
                Name: "Chiến dịch",
                Description: null,
                StartDate: new DateOnly(2026, 9, 1),
                EndDate: new DateOnly(2026, 11, 30),
                ParticipantEmployeeIds: [emp2.Id]);

            var ex = await Assert.ThrowsAsync<BusinessRuleException>(() =>
                service.UpdateCampaignAsync(campaign.Id, updateReq, Guid.NewGuid()));
            Assert.Equal(ErrorCodes.CampaignHasAssignments, ex.ErrorCode);
        }
    }

    [Fact]
    public async Task BatchGenerateWorkAsync_ThrowsWorkTypeNotInCampaign_WhenRequestedTypeDiffersFromCampaignProduct()
    {
        var (context, service) = CreateTestEnvironment();
        using (context)
        {
            var (campaign, _, employee) = await SeedTargetCampaignAsync(context);
            var otherWorkType = new WorkType { Id = Guid.NewGuid(), Code = "WT-OTHER", Name = "WT Other", Status = RecordStatus.Active, UpdatedAt = DateTimeOffset.UtcNow };
            await context.WorkTypes.AddAsync(otherWorkType);
            await context.SaveChangesAsync();

            var req = TargetRequest(otherWorkType.Id, 1, null);

            var ex = await Assert.ThrowsAsync<BusinessRuleException>(() =>
                service.BatchGenerateWorkAsync(campaign.Id, req, employee.Id));
            Assert.Equal(ErrorCodes.WorkTypeNotInCampaign, ex.ErrorCode);
        }
    }

    [Theory]
    [InlineData(BusinessCampaignStatus.Running, true)]
    [InlineData(BusinessCampaignStatus.Planned, false)]
    [InlineData(BusinessCampaignStatus.Completed, false)]
    [InlineData(BusinessCampaignStatus.Cancelled, false)]
    public async Task CompleteAsync_OnlyAllowedFromRunning(BusinessCampaignStatus status, bool allowed)
    {
        var (context, service) = CreateTestEnvironment();
        using (context)
        {
            var (objective, _, _, _) = await SeedBasicTestDataAsync(context);
            var campaign = new BusinessCampaign
            {
                Id = Guid.NewGuid(),
                BusinessObjectiveId = objective.Id,
                Code = $"CMP-COMPLETE-{status}",
                Name = "Chiến dịch hoàn tất",
                StartDate = new DateOnly(2026, 9, 1),
                EndDate = DateOnly.FromDateTime(DateTime.UtcNow.AddDays(30)),
                Status = status,
                UpdatedAt = DateTimeOffset.UtcNow
            };
            await context.BusinessCampaigns.AddAsync(campaign);
            await context.SaveChangesAsync();

            if (allowed)
            {
                var result = await service.CompleteAsync(campaign.Id, Guid.NewGuid());
                Assert.Equal("COMPLETED", result.Status);
            }
            else
            {
                var ex = await Assert.ThrowsAsync<BusinessRuleException>(() => service.CompleteAsync(campaign.Id, Guid.NewGuid()));
                Assert.Equal(ErrorCodes.CampaignNotCompletable, ex.ErrorCode);
            }
        }
    }

    [Theory]
    [InlineData(BusinessCampaignStatus.Planned, true)]
    [InlineData(BusinessCampaignStatus.Running, true)]
    [InlineData(BusinessCampaignStatus.Completed, false)]
    [InlineData(BusinessCampaignStatus.Cancelled, false)]
    public async Task CancelAsync_OnlyAllowedFromPlannedOrRunning(BusinessCampaignStatus status, bool allowed)
    {
        var (context, service) = CreateTestEnvironment();
        using (context)
        {
            var (objective, _, _, _) = await SeedBasicTestDataAsync(context);
            var campaign = new BusinessCampaign
            {
                Id = Guid.NewGuid(),
                BusinessObjectiveId = objective.Id,
                Code = $"CMP-CANCEL-{status}",
                Name = "Chiến dịch hủy",
                StartDate = new DateOnly(2026, 9, 1),
                EndDate = DateOnly.FromDateTime(DateTime.UtcNow.AddDays(30)),
                Status = status,
                UpdatedAt = DateTimeOffset.UtcNow
            };
            await context.BusinessCampaigns.AddAsync(campaign);
            await context.SaveChangesAsync();

            var request = new CancelCampaignRequestDto("Không còn phù hợp");
            if (allowed)
            {
                var result = await service.CancelAsync(campaign.Id, request, Guid.NewGuid());
                Assert.Equal("CANCELLED", result.Status);
            }
            else
            {
                var ex = await Assert.ThrowsAsync<BusinessRuleException>(() => service.CancelAsync(campaign.Id, request, Guid.NewGuid()));
                Assert.Equal(ErrorCodes.CampaignNotCompletable, ex.ErrorCode);
            }
        }
    }

    [Fact]
    public async Task CancelAsync_ThrowsValidation_WhenReasonMissing()
    {
        var (context, service) = CreateTestEnvironment();
        using (context)
        {
            var (objective, _, _, _) = await SeedBasicTestDataAsync(context);
            var campaign = new BusinessCampaign
            {
                Id = Guid.NewGuid(),
                BusinessObjectiveId = objective.Id,
                Code = "CMP-CANCEL-NOREASON",
                Name = "Chiến dịch hủy không lý do",
                StartDate = new DateOnly(2026, 9, 1),
                EndDate = DateOnly.FromDateTime(DateTime.UtcNow.AddDays(30)),
                Status = BusinessCampaignStatus.Running,
                UpdatedAt = DateTimeOffset.UtcNow
            };
            await context.BusinessCampaigns.AddAsync(campaign);
            await context.SaveChangesAsync();

            var ex = await Assert.ThrowsAsync<ValidationException>(() =>
                service.CancelAsync(campaign.Id, new CancelCampaignRequestDto(""), Guid.NewGuid()));
            Assert.Equal(ErrorCodes.ValidationError, ex.ErrorCode);
        }
    }

    [Fact]
    public async Task CompleteAsync_CancelsOpenWorks_KeepsSubmittedAndLater_IncludingLeadWorksViaCampaignCustomers()
    {
        var (context, service) = CreateTestEnvironment();
        using (context)
        {
            var (objective, workType, emp1, _) = await SeedBasicTestDataAsync(context);
            var campaign = new BusinessCampaign
            {
                Id = Guid.NewGuid(),
                BusinessObjectiveId = objective.Id,
                Code = "CMP-COMPLETE-WORKS",
                Name = "Chiến dịch hoàn tất với công việc",
                StartDate = new DateOnly(2026, 9, 1),
                EndDate = DateOnly.FromDateTime(DateTime.UtcNow.AddDays(30)),
                Status = BusinessCampaignStatus.Running,
                UpdatedAt = DateTimeOffset.UtcNow
            };

            var openWork = new Work
            {
                Id = Guid.NewGuid(),
                Code = "TSK-OPEN-1",
                Title = "Open work",
                BusinessCampaignId = campaign.Id,
                AssigneeEmployeeId = emp1.Id,
                CreatedBy = emp1.Id,
                WorkTypeId = workType.Id,
                Status = WorkStatus.New,
                UpdatedAt = DateTimeOffset.UtcNow
            };

            var submittedWork = new Work
            {
                Id = Guid.NewGuid(),
                Code = "TSK-SUBMITTED-1",
                Title = "Submitted work",
                BusinessCampaignId = campaign.Id,
                AssigneeEmployeeId = emp1.Id,
                CreatedBy = emp1.Id,
                WorkTypeId = workType.Id,
                Status = WorkStatus.Submitted,
                UpdatedAt = DateTimeOffset.UtcNow
            };

            // A lead Work whose BusinessCampaignId is not set directly must still be found and cancelled via
            // CampaignCustomers.WorkId (defensive: Slice B's allocate is expected to always set it too).
            var leadWorkWithoutCampaignLink = new Work
            {
                Id = Guid.NewGuid(),
                Code = "TSK-LEAD-1",
                Title = "Lead work",
                AssigneeEmployeeId = emp1.Id,
                CreatedBy = emp1.Id,
                WorkTypeId = workType.Id,
                Status = WorkStatus.InProgress,
                UpdatedAt = DateTimeOffset.UtcNow
            };

            await context.BusinessCampaigns.AddAsync(campaign);
            // The customer agreed and the result was sent back: the employee still has to finish it.
            var agreedLeadWork = new Work
            {
                Id = Guid.NewGuid(),
                Code = "TSK-LEAD-2",
                Title = "Agreed lead work",
                BusinessCampaignId = campaign.Id,
                AssigneeEmployeeId = emp1.Id,
                CreatedBy = emp1.Id,
                WorkTypeId = workType.Id,
                Status = WorkStatus.InProgress,
                UpdatedAt = DateTimeOffset.UtcNow
            };
            await context.Works.AddRangeAsync(openWork, submittedWork, leadWorkWithoutCampaignLink, agreedLeadWork);
            await context.CampaignCustomers.AddAsync(new CampaignCustomer
            {
                Id = Guid.NewGuid(),
                BusinessCampaignId = campaign.Id,
                CustomerCif = "CUST-AGREED",
                CustomerName = "KH Agreed",
                AssigneeEmployeeId = emp1.Id,
                ContactStatus = CampaignContactStatus.Closed,
                WorkId = agreedLeadWork.Id,
                UpdatedAt = DateTimeOffset.UtcNow,
            });
            await context.CampaignCustomers.AddAsync(new CampaignCustomer
            {
                Id = Guid.NewGuid(),
                BusinessCampaignId = campaign.Id,
                CustomerCif = "CUST-LEAD",
                CustomerName = "KH Lead",
                AssigneeEmployeeId = emp1.Id,
                ContactStatus = CampaignContactStatus.Called,
                WorkId = leadWorkWithoutCampaignLink.Id,
                UpdatedAt = DateTimeOffset.UtcNow,
            });
            await context.SaveChangesAsync();

            await service.CompleteAsync(campaign.Id, Guid.NewGuid());

            Assert.Equal(WorkStatus.Cancelled, (await context.Works.FindAsync(openWork.Id))!.Status);
            Assert.Equal(WorkStatus.Submitted, (await context.Works.FindAsync(submittedWork.Id))!.Status);
            Assert.Equal(WorkStatus.Cancelled, (await context.Works.FindAsync(leadWorkWithoutCampaignLink.Id))!.Status);
            Assert.Equal(WorkStatus.InProgress, (await context.Works.FindAsync(agreedLeadWork.Id))!.Status);
            Assert.NotNull((await context.Works.FindAsync(openWork.Id))!.CompletedAt);

            var activities = await context.WorkActivities
                .Where(a => a.WorkId == openWork.Id || a.WorkId == leadWorkWithoutCampaignLink.Id)
                .ToListAsync();
            Assert.Equal(2, activities.Count);

            var auditLog = await context.AuditLogs.SingleAsync(a => a.EntityName == "BusinessCampaign" && a.EntityId == campaign.Id.ToString());
            Assert.Equal("Complete", auditLog.Action);
        }
    }

    [Fact]
    public async Task SendEndReminderAsync_SendsOnce_ThenSkipsAlreadyRemindedCampaign()
    {
        var (context, service) = CreateTestEnvironment();
        using (context)
        {
            var (objective, _, emp1, _) = await SeedBasicTestDataAsync(context);
            var campaign = new BusinessCampaign
            {
                Id = Guid.NewGuid(),
                BusinessObjectiveId = objective.Id,
                Code = "CMP-REMINDER",
                Name = "Chiến dịch nhắc hạn",
                StartDate = new DateOnly(2026, 1, 1),
                EndDate = new DateOnly(2026, 10, 1),
                Status = BusinessCampaignStatus.Running,
                CreatedBy = emp1.Id,
                UpdatedAt = DateTimeOffset.UtcNow
            };
            await context.BusinessCampaigns.AddAsync(campaign);
            await context.SaveChangesAsync();

            var today = new DateOnly(2026, 10, 10);
            var sentCount = await service.SendEndReminderAsync(today);
            Assert.Equal(1, sentCount);

            // The real notifier would have stored this row; simulate it directly since this test has no INotifier.
            await context.Notifications.AddAsync(new Notification
            {
                Id = Guid.NewGuid(),
                RecipientEmployeeId = emp1.Id,
                Type = NotificationType.CampaignEndReminder,
                Severity = NotificationSeverity.Important,
                Title = "Chiến dịch đã quá hạn kết thúc",
                RelatedType = NotificationRelatedType.Campaign,
                RelatedId = campaign.Id,
                CreatedAt = DateTimeOffset.UtcNow,
            });
            await context.SaveChangesAsync();

            var secondCount = await service.SendEndReminderAsync(today);
            Assert.Equal(0, secondCount);
        }
    }

    [Fact]
    public async Task SendEndReminderAsync_SkipsCampaignsWithoutCreatedBy()
    {
        var (context, service) = CreateTestEnvironment();
        using (context)
        {
            var (objective, _, _, _) = await SeedBasicTestDataAsync(context);
            var campaign = new BusinessCampaign
            {
                Id = Guid.NewGuid(),
                BusinessObjectiveId = objective.Id,
                Code = "CMP-REMINDER-LEGACY",
                Name = "Chiến dịch cũ không có người tạo",
                StartDate = new DateOnly(2026, 1, 1),
                EndDate = new DateOnly(2026, 10, 1),
                Status = BusinessCampaignStatus.Running,
                CreatedBy = null,
                UpdatedAt = DateTimeOffset.UtcNow
            };
            await context.BusinessCampaigns.AddAsync(campaign);
            await context.SaveChangesAsync();

            var count = await service.SendEndReminderAsync(new DateOnly(2026, 10, 10));
            Assert.Equal(0, count);
        }
    }
}
