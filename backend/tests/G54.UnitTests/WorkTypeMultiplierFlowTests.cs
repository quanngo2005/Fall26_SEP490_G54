using G54.BLL.Common.Exceptions;
using G54.BLL.Dtos.WorkType;
using G54.BLL.Services;
using G54.DAL;
using G54.DAL.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;

namespace G54.UnitTests;

public sealed class WorkTypeMultiplierFlowTests
{
    private sealed class FixedTime : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => new(2026, 11, 28, 17, 0, 0, TimeSpan.Zero);
    }

    private sealed class FixedAt(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now;
    }

    private static async Task<(AppDbContext Db, WorkTypeService Service, WorkType WorkType, WorkTypeKpi Mapping)> CreateAsync(string? productCode = null)
    {
        var db = new AppDbContext(new DbContextOptionsBuilder<AppDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
        var group = new KpiGroup { Id = Guid.NewGuid(), Code = "GROUP", Name = "Group" };
        var kpi = new KpiDefinition { Id = Guid.NewGuid(), Code = "KPI", Name = "KPI", Unit = "count", KpiGroupId = group.Id, Status = KpiStatus.Active };
        var workType = new WorkType { Id = Guid.NewGuid(), Code = "WT", Name = "Work", ProductCode = productCode, Status = RecordStatus.Active, UpdatedAt = DateTimeOffset.UtcNow };
        var mapping = new WorkTypeKpi { Id = Guid.NewGuid(), WorkTypeId = workType.Id, KpiDefinitionId = kpi.Id, Multiplier = 2m, EffectiveFrom = new DateOnly(2026, 1, 1) };
        db.AddRange(group, kpi, workType, mapping);
        await db.SaveChangesAsync();
        return (db, new WorkTypeService(db, NullLogger<WorkTypeService>.Instance, new FixedTime()), workType, mapping);
    }

    private static UpdateWorkTypeDto Update(WorkType workType, WorkTypeKpi mapping, string? productCode, decimal multiplier = 2m) => new()
    {
        Code = workType.Code,
        Name = "Renamed",
        ProductCode = productCode,
        ExpectedUpdatedAt = workType.UpdatedAt,
        Kpis = [new WorkTypeKpiItemDto { KpiDefinitionId = mapping.KpiDefinitionId, EffectiveFrom = mapping.EffectiveFrom, EffectiveTo = mapping.EffectiveTo, IsRequired = mapping.IsRequired, Multiplier = multiplier }],
    };

    [Fact]
    public async Task RenamePreservesMappingIdAndStaleUpdateFails()
    {
        var (db, service, workType, mapping) = await CreateAsync();
        await using (db)
        {
            var stale = Update(workType, mapping, null);
            await service.UpdateWorkTypeAsync(workType.Id, stale);
            Assert.Equal(mapping.Id, (await db.WorkTypeKpis.SingleAsync()).Id);
            await Assert.ThrowsAsync<ConflictException>(() => service.UpdateWorkTypeAsync(workType.Id, stale));
        }
    }

    [Fact]
    public async Task AssigningProductPreservesOldHistoryAndStartsOneAtBusinessToday()
    {
        var (db, service, workType, mapping) = await CreateAsync();
        await using (db)
        {
            await service.UpdateWorkTypeAsync(workType.Id, Update(workType, mapping, "PRODUCT"));
            var rows = await db.WorkTypeKpis.OrderBy(x => x.EffectiveFrom).ToListAsync();
            Assert.Equal(2, rows.Count);
            Assert.Equal(mapping.Id, rows[0].Id);
            Assert.Equal(new DateOnly(2026, 11, 28), rows[0].EffectiveTo);
            Assert.Equal(2m, rows[0].Multiplier);
            Assert.Equal(new DateOnly(2026, 11, 29), rows[1].EffectiveFrom);
            Assert.Equal(1m, rows[1].Multiplier);
        }
    }

    [Fact]
    public async Task ApprovingProposalSplitsExistingIntervalAtBusinessToday()
    {
        var (db, _, workType, mapping) = await CreateAsync("PRODUCT");
        await using (db)
        {
            var requests = new WorkTypeMultiplierRequestService(db, null!, new FixedTime());
            var actor = Guid.NewGuid();
            var submitted = await requests.CreateAsync(workType.Id, actor, new CreateMultiplierRequestDto
            {
                KpiDefinitionId = mapping.KpiDefinitionId,
                EffectiveFrom = mapping.EffectiveFrom,
                ProposedMultiplier = 3m,
            }, CancellationToken.None);
            var approved = await requests.DecideAsync(workType.Id, submitted.Id, actor, true, null, CancellationToken.None);
            Assert.Equal("APPROVED", approved.Status);
            var rows = await db.WorkTypeKpis.OrderBy(x => x.EffectiveFrom).ToListAsync();
            Assert.Equal(2, rows.Count);
            Assert.Equal(2m, rows[0].Multiplier);
            Assert.Equal(new DateOnly(2026, 11, 28), rows[0].EffectiveTo);
            Assert.Equal(3m, rows[1].Multiplier);
            Assert.Equal(new DateOnly(2026, 11, 29), rows[1].EffectiveFrom);
        }
    }

    [Fact]
    public async Task ChangingProductCancelsPendingRequestAndStaleApprovalConflicts()
    {
        var (db, service, workType, mapping) = await CreateAsync("OLD");
        await using (db)
        {
            var requests = new WorkTypeMultiplierRequestService(db, null!, new FixedTime());
            var actor = Guid.NewGuid();
            var pending = await requests.CreateAsync(workType.Id, actor, new CreateMultiplierRequestDto
            {
                KpiDefinitionId = mapping.KpiDefinitionId,
                EffectiveFrom = mapping.EffectiveFrom,
                ProposedMultiplier = 3m,
            }, CancellationToken.None);
            await service.UpdateWorkTypeAsync(workType.Id, Update(workType, mapping, "NEW"));
            var saved = await db.WorkTypeMultiplierRequests.SingleAsync();
            Assert.Equal("CANCELLED", saved.Status);
            Assert.Equal("Mã sản phẩm đã đổi", saved.Reason);
            await Assert.ThrowsAsync<ConflictException>(() => requests.DecideAsync(workType.Id, pending.Id, actor, true, null, CancellationToken.None));
            Assert.Equal(1m, (await db.WorkTypeKpis.OrderBy(x => x.EffectiveFrom).LastAsync()).Multiplier);
        }
    }

    [Theory]
    [InlineData("2026-11-28T16:59:59Z", 28)]
    [InlineData("2026-11-28T17:00:00Z", 29)]
    public async Task ApprovalUsesVietnamBusinessDateOnBothSidesOfMidnight(string timestamp, int day)
    {
        var (db, _, workType, mapping) = await CreateAsync("PRODUCT");
        await using (db)
        {
            var clock = new FixedAt(DateTimeOffset.Parse(timestamp, System.Globalization.CultureInfo.InvariantCulture));
            var service = new WorkTypeMultiplierRequestService(db, null!, clock);
            var actor = Guid.NewGuid();
            var request = await service.CreateAsync(workType.Id, actor, new CreateMultiplierRequestDto
            {
                KpiDefinitionId = mapping.KpiDefinitionId,
                EffectiveFrom = mapping.EffectiveFrom,
                ProposedMultiplier = 3m,
            }, CancellationToken.None);
            await service.DecideAsync(workType.Id, request.Id, actor, true, null, CancellationToken.None);
            var newest = await db.WorkTypeKpis.OrderByDescending(k => k.EffectiveFrom).FirstAsync();
            Assert.Equal(new DateOnly(2026, 11, day), newest.EffectiveFrom);
        }
    }
}
