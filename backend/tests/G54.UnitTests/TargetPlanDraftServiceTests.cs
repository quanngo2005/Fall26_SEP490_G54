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
        await db.SaveChangesAsync();
        var service = new TargetPlanDraftService(new UnitOfWork(db), db, new AllocationPermissions(admin: true));
        return (db, service, branch.Id);
    }

    [Fact]
    public async Task Create_WithoutName_UsesDefaultNameAndEmptyPlan()
    {
        var (_, service, branchId) = await CreateAsync();

        var created = await service.CreateAsync(new CreateTargetPlanDraftRequest(branchId, 2027, null, null), UserId, CancellationToken.None);

        Assert.StartsWith("Bản nháp ", created.Name);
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
