using System.Globalization;
using G54.BLL.Common.Constants;
using G54.BLL.Common.Exceptions;
using G54.BLL.Dtos.TargetAllocation;
using G54.BLL.Services;
using G54.DAL;
using G54.DAL.Entities;
using G54.DAL.Uow;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Xunit;

namespace G54.UnitTests;

public sealed class TargetPlanDraftServiceTests
{
    private static readonly Guid UserId = Guid.NewGuid();

    private static async Task<(AppDbContext Db, TargetPlanDraftService Service, Guid BranchId)> CreateAsync()
    {
        var options = new DbContextOptionsBuilder<AppDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .ConfigureWarnings(w => w.Ignore(InMemoryEventId.TransactionIgnoredWarning))
            .Options;
        var db = new AppDbContext(options);
        var branch = new Department { Id = Guid.NewGuid(), Code = "BRANCH-DRAFT", Name = "Branch", LevelType = DepartmentLevelType.Branch };
        db.Departments.Add(branch);
        db.EvaluationPeriods.Add(YearPeriod(2027, PeriodStatus.Open));
        await db.SaveChangesAsync();
        var service = new TargetPlanDraftService(new UnitOfWork(db), db, new AllocationPermissions(admin: true));
        return (db, service, branch.Id);
    }

    private static EvaluationPeriod YearPeriod(int year, PeriodStatus status) => new()
    {
        Id = Guid.NewGuid(),
        Code = year.ToString(System.Globalization.CultureInfo.InvariantCulture),
        Name = $"Year {year}",
        PeriodType = PeriodType.Year,
        StartDate = new DateOnly(year, 1, 1),
        EndDate = new DateOnly(year, 12, 31),
        Status = status,
    };

    [Fact]
    public async Task Create_YearBefore2000_IsRejected()
    {
        var (_, service, branchId) = await CreateAsync();

        await Assert.ThrowsAsync<ValidationException>(() =>
            service.CreateAsync(new CreateTargetPlanDraftRequest(branchId, 1999, "x", null), UserId, CancellationToken.None));
    }

    [Fact]
    public async Task Create_YearWithoutOpenPeriod_Is409()
    {
        var (db, service, branchId) = await CreateAsync();
        db.EvaluationPeriods.Add(YearPeriod(2026, PeriodStatus.Closed));
        await db.SaveChangesAsync();

        foreach (var year in new[] { 2026, 2030 })
        {
            var ex = await Assert.ThrowsAsync<ConflictException>(() =>
                service.CreateAsync(new CreateTargetPlanDraftRequest(branchId, year, "x", null), UserId, CancellationToken.None));
            Assert.Equal(ErrorCodes.TargetPeriodNotOpen, ex.ErrorCode);
        }
    }

    [Fact]
    public async Task Create_PublishedYear_Is409()
    {
        var (db, service, branchId) = await CreateAsync();
        var period = await db.EvaluationPeriods.SingleAsync(p => p.Code == "2027");
        db.TargetAssignments.Add(new TargetAssignment
        {
            Id = Guid.NewGuid(),
            DepartmentId = branchId,
            KpiDefinitionId = Guid.NewGuid(),
            EvaluationPeriodId = period.Id,
            TargetValue = 10m,
            ValueSource = "USER",
            Version = 1,
            Status = TargetAssignmentStatus.Active,
            CreatedAt = DateTimeOffset.UtcNow,
            AssignedAt = DateTimeOffset.UtcNow,
            EffectiveFrom = period.StartDate,
        });
        await db.SaveChangesAsync();

        var ex = await Assert.ThrowsAsync<ConflictException>(() =>
            service.CreateAsync(new CreateTargetPlanDraftRequest(branchId, 2027, "x", null), UserId, CancellationToken.None));
        Assert.Equal(ErrorCodes.TargetInvalidState, ex.ErrorCode);
    }

    [Fact]
    public async Task Create_AfterFiftyVersions_Is409()
    {
        var (db, service, branchId) = await CreateAsync();
        for (var i = 0; i < 50; i++)
        {
            db.TargetPlanDrafts.Add(new TargetPlanDraft { BranchId = branchId, Year = 2027, Name = $"Bản {i}", Payload = "{}" });
        }

        await db.SaveChangesAsync();

        await Assert.ThrowsAsync<ConflictException>(() =>
            service.CreateAsync(new CreateTargetPlanDraftRequest(branchId, 2027, "x", null), UserId, CancellationToken.None));
    }

    [Fact]
    public async Task Create_WithoutName_UsesDefaultNameAndEmptyPlan()
    {
        var (_, service, branchId) = await CreateAsync();

        var created = await service.CreateAsync(new CreateTargetPlanDraftRequest(branchId, 2027, null, null), UserId, CancellationToken.None);

        // named after the moment in Vietnam time
        var named = DateTime.ParseExact(created.Name["Bản nháp ".Length..], "HH:mm dd/MM/yyyy", CultureInfo.InvariantCulture);
        Assert.InRange(DateTimeOffset.UtcNow.ToOffset(TimeSpan.FromHours(7)).DateTime - named, TimeSpan.Zero, TimeSpan.FromMinutes(2));
        Assert.Equal("{}", created.Payload);
        Assert.Equal(2027, created.Year);
    }

    [Theory]
    [InlineData("not json")]
    [InlineData("[1,2,3]")]
    public async Task Create_NonObjectPayload_IsRejected(string payload)
    {
        var (_, service, branchId) = await CreateAsync();

        await Assert.ThrowsAsync<ValidationException>(() =>
            service.CreateAsync(new CreateTargetPlanDraftRequest(branchId, 2027, "x", payload), UserId, CancellationToken.None));
    }

    [Fact]
    public async Task Create_UnknownBranch_IsNotFound()
    {
        var (_, service, _) = await CreateAsync();

        await Assert.ThrowsAsync<NotFoundException>(() =>
            service.CreateAsync(new CreateTargetPlanDraftRequest(Guid.NewGuid(), 2027, "x", null), UserId, CancellationToken.None));
    }

    [Fact]
    public async Task HasStarted_IsFalseUntilAVersionIsSaved()
    {
        var (_, service, branchId) = await CreateAsync();
        Assert.False(await service.HasStartedAsync(branchId, 2027, CancellationToken.None));

        await service.CreateAsync(new CreateTargetPlanDraftRequest(branchId, 2027, "Bản A", null), UserId, CancellationToken.None);

        Assert.True(await service.HasStartedAsync(branchId, 2027, CancellationToken.None));
        Assert.False(await service.HasStartedAsync(branchId, 2026, CancellationToken.None));
    }

    [Fact]
    public async Task Versions_CanBeListedUpdatedAndDeleted()
    {
        var (_, service, branchId) = await CreateAsync();
        var first = await service.CreateAsync(new CreateTargetPlanDraftRequest(branchId, 2027, "Bản A", "{\"kpis\":[]}"), UserId, CancellationToken.None);
        var second = await service.CreateAsync(new CreateTargetPlanDraftRequest(branchId, 2027, "Bản B", null), UserId, CancellationToken.None);

        var list = await service.ListAsync(branchId, 2027, UserId, CancellationToken.None);
        Assert.Equal(2, list.Count);

        var updated = await service.UpdateAsync(first.Id, new UpdateTargetPlanDraftRequest("Bản A đã sửa", "{\"kpis\":[\"DU_NO\"]}"), UserId, CancellationToken.None);
        Assert.Equal("Bản A đã sửa", updated.Name);
        Assert.Equal("{\"kpis\":[\"DU_NO\"]}", updated.Payload);

        await service.DeleteAsync(second.Id, UserId, CancellationToken.None);
        var afterDelete = await service.ListAsync(branchId, 2027, UserId, CancellationToken.None);
        Assert.Single(afterDelete);
        await Assert.ThrowsAsync<NotFoundException>(() => service.GetAsync(second.Id, UserId, CancellationToken.None));
    }
}
