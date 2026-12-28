using System.Text.Json;
using G54.BLL.Common.Constants;
using G54.BLL.Common.Exceptions;
using G54.BLL.Dtos.Campaign;
using G54.BLL.Services;
using G54.DAL;
using G54.DAL.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Npgsql;

namespace G54.UnitTests;

/// <summary>The checks before a campaign plan is approved (CAMPAIGN_CONTRACT.md §3.4), in memory and on PostgreSQL.</summary>
public sealed class CampaignApprovalTests
{
    private readonly RecordingNotifier _notifier = new();

    [Theory]
    [InlineData("none", null, true)]
    [InlineData("kpi without mapping", "KPI_MISSING", true)]
    [InlineData("kpi effective after the start date", "KPI_MISSING", true)]
    [InlineData("kpi expired before the start date", "KPI_MISSING", true)]
    [InlineData("kpi not SUM", "KPI_MISSING", true)]
    [InlineData("no target", "TARGET_MISSING", true)]
    [InlineData("inactive participant", "NO_ACTIVE_PARTICIPANT", true)]
    [InlineData("position not linked", "POSITION_MISMATCH", true)]
    [InlineData("personal target still draft", "PARTICIPANT_NO_KPI_TARGET", false)]
    [InlineData("personal target of an earlier period", "PARTICIPANT_NO_KPI_TARGET", false)]
    public async Task EachCheckIsReportedCountedAndEnforced(string broken, string? code, bool blocking)
    {
        await using var db = InMemory();
        var (campaign, manager, rm, reviewer) = await AddPlanAsync(db);
        await BreakAsync(db, broken);
        var service = Service(db);

        var issues = (await service.GetCampaignByIdAsync(campaign.Id, reviewer.Id)).ApprovalIssues!;
        var row = Assert.Single((await service.GetCampaignsAsync(null, "PLANNED", null, 1, 10, reviewer.Id)).Campaigns.Items);
        Assert.Equal((code is not null && blocking ? 1 : 0, code is not null && !blocking ? 1 : 0), (row.BlockingIssueCount, row.WarningIssueCount));
        if (code is null)
        {
            Assert.Empty(issues);
        }
        else
        {
            var issue = Assert.Single(issues);
            Assert.Equal((code, blocking), (issue.Code, issue.IsBlocking));
            var perPerson = code is "POSITION_MISMATCH" or "PARTICIPANT_NO_KPI_TARGET";
            Assert.Equal(perPerson ? (rm.Id, rm.FullName, "RM") : (null, null, null), (issue.EmployeeId, issue.EmployeeName, issue.JobPositionTitle));
        }

        if (code is not null && blocking)
        {
            var refused = await Assert.ThrowsAsync<BusinessRuleException>(() => Decide(service, campaign, "APPROVE", reviewer));
            Assert.Equal((ErrorCodes.CampaignNotReady, 409), (refused.ErrorCode, refused.StatusCode));
            Assert.Equal(BusinessCampaignStatus.Planned, (await db.BusinessCampaigns.AsNoTracking().SingleAsync()).Status);
            Assert.Empty(db.AuditLogs);
            Assert.Empty(_notifier.Drafts);

            // Rejecting does not need a ready plan.
            Assert.Equal("CANCELLED", (await Decide(service, campaign, "REJECT", reviewer)).Status);
            return;
        }

        Assert.Equal("RUNNING", (await Decide(service, campaign, "APPROVE", reviewer)).Status);
        Assert.Empty((await service.GetCampaignByIdAsync(campaign.Id, reviewer.Id)).ApprovalIssues!);
        row = Assert.Single((await service.GetCampaignsAsync(null, null, null, 1, 10, reviewer.Id)).Campaigns.Items);
        Assert.Equal((0, 0), (row.BlockingIssueCount, row.WarningIssueCount));
        Assert.Equal([manager.Id, rm.Id], _notifier.Drafts.Select(d => d.RecipientEmployeeId).OrderBy(id => id == rm.Id));
    }

    [Fact]
    public async Task IssuesAreCountedByKindNotByPerson()
    {
        await using var db = InMemory();
        var (campaign, manager, _, reviewer) = await AddPlanAsync(db);
        db.Participants.Add(new Participant { Id = Guid.NewGuid(), BusinessCampaignId = campaign.Id, EmployeeId = manager.Id });
        await BreakAsync(db, "position not linked");
        var service = Service(db);

        Assert.Equal(2, (await service.GetCampaignByIdAsync(campaign.Id, reviewer.Id)).ApprovalIssues!.Count(i => i.Code == "POSITION_MISMATCH"));
        var row = Assert.Single((await service.GetCampaignsAsync(null, null, null, 1, 10, reviewer.Id)).Campaigns.Items);
        Assert.Equal((1, 1), (row.BlockingIssueCount, row.WarningIssueCount));
    }

    [Theory]
    [InlineData("APPROVE", "Approve", "RUNNING")]
    [InlineData("REJECT", "Reject", "CANCELLED")]
    public async Task ADecisionIsAuditedAndNotSentToTheCreatorWhoMadeIt(string decision, string action, string status)
    {
        await using var db = InMemory();
        var (campaign, manager, rm, _) = await AddPlanAsync(db);

        await Decide(Service(db), campaign, decision, manager);

        var log = Assert.Single(db.AuditLogs);
        Assert.Equal((action, "BusinessCampaign", campaign.Id.ToString(), manager.Id), (log.Action, log.EntityName, log.EntityId, log.ActorId));
        using var values = JsonDocument.Parse(log.NewValues!);
        Assert.Equal((status, "Ghi chú"), (values.RootElement.GetProperty("status").GetString(), values.RootElement.GetProperty("reason").GetString()));
        Assert.Equal(rm.Id, Assert.Single(_notifier.Drafts).RecipientEmployeeId);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("  ")]
    public async Task ARejectionNeedsAReason(string? note)
    {
        await using var db = InMemory();
        var (campaign, _, _, reviewer) = await AddPlanAsync(db);

        var refused = await Assert.ThrowsAsync<ValidationException>(() => Service(db).DecideCampaignAsync(
            campaign.Id, new CampaignDecisionRequestDto("REJECT", note), reviewer.Id));

        Assert.Equal("Vui lòng nhập lý do từ chối.", refused.Message);
        Assert.Equal(BusinessCampaignStatus.Planned, (await db.BusinessCampaigns.AsNoTracking().SingleAsync()).Status);
        Assert.Empty(db.AuditLogs);
    }

    [Fact]
    public async Task ParticipantsWhoLeftAreNamed()
    {
        await using var db = InMemory();
        var (campaign, manager, rm, reviewer) = await AddPlanAsync(db);
        rm.Status = EmployeeStatus.Inactive;
        await db.SaveChangesAsync();
        Task<ValidationException> SaveAsync(params Guid[] people) => Assert.ThrowsAsync<ValidationException>(() => Service(db).UpdateCampaignAsync(
            campaign.Id, new UpdateCampaignRequestDto("Plan", null, campaign.StartDate, campaign.EndDate, ParticipantEmployeeIds: [.. people]), reviewer.Id));

        Assert.Equal("Nhân sự không còn hoạt động: Name E2. Hãy bỏ khỏi danh sách tham gia.", (await SaveAsync(manager.Id, rm.Id)).Message);
        Assert.Equal("Một hoặc nhiều nhân sự tham gia không tồn tại.", (await SaveAsync(manager.Id, Guid.NewGuid())).Message);
    }

    [Fact]
    public async Task APlannedCampaignGeneratesNoWork()
    {
        await using var db = InMemory();
        var (campaign, _, _, reviewer) = await AddPlanAsync(db);
        var service = Service(db);
        var workTypeId = db.WorkTypes.Single().Id;

        Assert.False((await service.GetCampaignByIdAsync(campaign.Id, reviewer.Id)).CanGenerateBatchWork);
        var refused = await Assert.ThrowsAsync<BusinessRuleException>(() => service.BatchGenerateWorkAsync(
            campaign.Id, new BatchWorkGeneratorRequestDto(workTypeId, "Pool", "ROUND_ROBIN", 1), reviewer.Id));
        Assert.Equal((ErrorCodes.Conflict, 409), (refused.ErrorCode, refused.StatusCode));
        Assert.Empty(db.Works);
    }

    [PostgresFact]
    public async Task TheChecksRunOnPostgres()
    {
        var admin = TestPostgres.AdminConnectionString!;
        var database = $"g54_campaign_{Guid.NewGuid():N}";
        await ExecuteAsync(admin, $"CREATE DATABASE \"{database}\"");
        var connection = new NpgsqlConnectionStringBuilder(admin) { Database = database, Pooling = false }.ConnectionString;
        try
        {
            await using var provider = new ServiceCollection().AddFixtureDataAccess(connection, audit: false).BuildServiceProvider();
            await using var scope = provider.CreateAsyncScope();
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            await db.Database.MigrateAsync();
            var (campaign, _, _, reviewer) = await AddPlanAsync(db);
            var service = Service(db);

            Assert.Empty((await service.GetCampaignByIdAsync(campaign.Id, reviewer.Id)).ApprovalIssues!);
            await ExecuteAsync(connection, """
                DELETE FROM job_position_work_type;
                UPDATE target_assignment SET status = 'CLOSED';
                UPDATE business_campaign SET target_value = NULL;
                """);
            Assert.Equal(["TARGET_MISSING", "POSITION_MISMATCH", "PARTICIPANT_NO_KPI_TARGET"],
                (await service.GetCampaignByIdAsync(campaign.Id, reviewer.Id)).ApprovalIssues!.Select(i => i.Code));
            await ExecuteAsync(connection, "UPDATE work_type_kpi SET effective_from = '2027-02-01'; UPDATE employee SET status = 'INACTIVE' WHERE employee_code = 'E2';");
            db.ChangeTracker.Clear();
            Assert.Equal(["KPI_MISSING", "TARGET_MISSING", "NO_ACTIVE_PARTICIPANT"],
                (await service.GetCampaignByIdAsync(campaign.Id, reviewer.Id)).ApprovalIssues!.Select(i => i.Code));
            var row = Assert.Single((await service.GetCampaignsAsync(null, null, null, 1, 10, reviewer.Id)).Campaigns.Items);
            Assert.Equal((3, 0), (row.BlockingIssueCount, row.WarningIssueCount));
            Assert.Equal(ErrorCodes.CampaignNotReady,
                (await Assert.ThrowsAsync<BusinessRuleException>(() => Decide(service, campaign, "APPROVE", reviewer))).ErrorCode);

            await Decide(service, campaign, "REJECT", reviewer);
            Assert.Equal("Reject", (await db.AuditLogs.AsNoTracking().SingleAsync()).Action);
        }
        finally
        {
            await ExecuteAsync(admin, $"DROP DATABASE IF EXISTS \"{database}\" WITH (FORCE)");
        }
    }

    /// <summary>Gives an existing plan everything approval needs: KPI, target, a participant, the position link and a personal target.</summary>
    internal static async Task MakeReadyAsync(AppDbContext db, BusinessCampaign campaign, WorkType workType, Employee participant)
    {
        var kpi = new KpiDefinition { Id = Guid.NewGuid(), KpiGroupId = Guid.NewGuid(), Code = "KPI-READY", Name = "KPI", Unit = "TK", AggregationType = KpiAggregationType.Sum };
        var period = new EvaluationPeriod
        {
            Id = Guid.NewGuid(),
            Code = "PLAN",
            Name = "PLAN",
            PeriodType = PeriodType.Year,
            StartDate = campaign.StartDate,
            EndDate = campaign.EndDate,
        };
        campaign.TargetValue = 60;
        db.KpiGroups.Add(new KpiGroup { Id = kpi.KpiGroupId, Code = "G", Name = "G" });
        db.AddRange(kpi, period);
        db.WorkTypeKpis.Add(new WorkTypeKpi { Id = Guid.NewGuid(), WorkTypeId = workType.Id, KpiDefinitionId = kpi.Id, IsRequired = true, EffectiveFrom = campaign.StartDate });
        db.JobPositionWorkTypes.Add(new JobPositionWorkType { Id = Guid.NewGuid(), JobPositionId = participant.JobPositionId, WorkTypeId = workType.Id });
        db.CampaignWorkTypes.Add(new CampaignWorkType { Id = Guid.NewGuid(), BusinessCampaignId = campaign.Id, WorkTypeId = workType.Id });
        db.Participants.Add(new Participant { Id = Guid.NewGuid(), BusinessCampaignId = campaign.Id, EmployeeId = participant.Id });
        db.TargetAssignments.Add(new TargetAssignment
        {
            Id = Guid.NewGuid(),
            KpiDefinitionId = kpi.Id,
            EmployeeId = participant.Id,
            EvaluationPeriodId = period.Id,
            Version = 1,
            TargetValue = 10,
            Status = TargetAssignmentStatus.Active,
            EffectiveFrom = campaign.StartDate,
            CreatedAt = DateTimeOffset.UtcNow,
            ApprovedAt = DateTimeOffset.UtcNow.AddMinutes(1),
        });
        await db.SaveChangesAsync();
    }

    private static async Task<(BusinessCampaign Campaign, Employee Manager, Employee Rm, Employee Reviewer)> AddPlanAsync(AppDbContext db)
    {
        var department = new Department { Id = Guid.NewGuid(), Code = "D", Name = "D" };
        var position = new JobPosition { Id = Guid.NewGuid(), Code = "SALES", Title = "RM", Status = RecordStatus.Active };
        var people = Enumerable.Range(1, 3).Select(n => $"E{n}").Select(code => new Employee
        {
            Id = Guid.NewGuid(),
            EmployeeCode = code,
            FullName = $"Name {code}",
            Email = $"{code}@g54.test",
            DepartmentId = department.Id,
            JobPositionId = position.Id,
            Status = EmployeeStatus.Active,
        }).ToArray();
        var workType = new WorkType { Id = Guid.NewGuid(), Code = "WT", Name = "WT", Status = RecordStatus.Active };
        var objective = new BusinessObjective
        {
            Id = Guid.NewGuid(),
            Code = "O",
            Name = "O",
            StartDate = new DateOnly(2027, 1, 1),
            EndDate = new DateOnly(2027, 12, 31),
            Status = BusinessObjectiveStatus.Active,
        };
        var campaign = new BusinessCampaign
        {
            Id = Guid.NewGuid(),
            BusinessObjectiveId = objective.Id,
            Code = "CMP-2027-001",
            Name = "Plan",
            CreatedBy = people[0].Id,
            OwnerDepartmentId = department.Id,
            StartDate = new DateOnly(2027, 1, 5),
            EndDate = new DateOnly(2027, 3, 31),
            Status = BusinessCampaignStatus.Planned,
        };
        db.AddRange(department, position, workType, objective);
        db.AddRange(people);
        db.Add(campaign);
        await MakeReadyAsync(db, campaign, workType, people[1]);
        return (campaign, people[0], people[1], people[2]);
    }

    private static async Task BreakAsync(AppDbContext db, string broken)
    {
        var mapping = await db.WorkTypeKpis.SingleAsync();
        var target = await db.TargetAssignments.SingleAsync();
        switch (broken)
        {
            case "kpi without mapping": db.Remove(mapping); break;
            case "kpi effective after the start date": mapping.EffectiveFrom = new DateOnly(2027, 1, 6); break;
            case "kpi expired before the start date": (mapping.EffectiveFrom, mapping.EffectiveTo) = (new DateOnly(2026, 1, 1), new DateOnly(2027, 1, 4)); break;
            case "kpi not SUM": (await db.KpiDefinitions.SingleAsync()).AggregationType = KpiAggregationType.Avg; break;
            case "no target": (await db.BusinessCampaigns.SingleAsync()).TargetValue = null; break;
            case "inactive participant": (await db.Employees.SingleAsync(e => e.EmployeeCode == "E2")).Status = EmployeeStatus.Inactive; break;
            case "position not linked": db.RemoveRange(db.JobPositionWorkTypes); break;
            case "personal target still draft": target.Status = TargetAssignmentStatus.Draft; break;
            case "personal target of an earlier period":
                (await db.EvaluationPeriods.SingleAsync()).StartDate = new DateOnly(2026, 10, 1);
                (await db.EvaluationPeriods.SingleAsync()).EndDate = new DateOnly(2027, 1, 4);
                break;
        }

        await db.SaveChangesAsync();
    }

    private static Task<CampaignDecisionResultDto> Decide(CampaignService service, BusinessCampaign campaign, string decision, Employee by) =>
        service.DecideCampaignAsync(campaign.Id, new CampaignDecisionRequestDto(decision, " Ghi chú "), by.Id);

    private CampaignService Service(AppDbContext db) =>
        new(db, NullLogger<CampaignService>.Instance, new FixedClock(), CampaignTestAccess.All(db), notifier: _notifier);

    private static AppDbContext InMemory() =>
        new(new DbContextOptionsBuilder<AppDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);

    private static async Task ExecuteAsync(string connection, string sql)
    {
        await using var db = new NpgsqlConnection(connection);
        await db.OpenAsync();
        await using var command = new NpgsqlCommand(sql, db);
        await command.ExecuteNonQueryAsync();
    }

    private sealed class FixedClock : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => new(2026, 12, 25, 3, 0, 0, TimeSpan.Zero);
    }
}
