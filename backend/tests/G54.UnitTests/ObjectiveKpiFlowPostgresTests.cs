using G54.BLL.Common.Constants;
using G54.BLL.Common.Exceptions;
using G54.BLL.Dtos.KpiDefinition;
using G54.BLL.Services;
using G54.DAL;
using G54.DAL.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace G54.UnitTests;

[Trait("CiPart", "Seed")]
public sealed class ObjectiveKpiFlowPostgresTests(DemoSeedDatabaseFixture fixture) : IClassFixture<DemoSeedDatabaseFixture>
{
    private sealed class FixedTime : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => new(2026, 11, 28, 17, 0, 0, TimeSpan.Zero);
    }

    [PostgresFact]
    public async Task ConcurrentLinkAndRunningCampaignProtectOnlyTheUsedKpi()
    {
        var objectiveId = Guid.NewGuid();
        var workTypeId = Guid.NewGuid();
        var campaignId = Guid.NewGuid();
        Guid usedKpi;
        Guid otherKpi;
        await using (var scope = fixture.Provider!.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var ids = await db.KpiDefinitions.Where(k => k.Status == KpiStatus.Active).OrderBy(k => k.Code).Select(k => k.Id).Take(2).ToListAsync();
            usedKpi = ids[0];
            otherKpi = ids[1];
            db.BusinessObjectives.Add(new BusinessObjective { Id = objectiveId, Code = $"F1-{objectiveId:N}"[..25], Name = "F1 objective", StartDate = new DateOnly(2026, 1, 1), EndDate = new DateOnly(2027, 12, 31), Status = BusinessObjectiveStatus.Active });
            db.WorkTypes.Add(new WorkType { Id = workTypeId, Code = $"F1-{workTypeId:N}"[..25], Name = "F1 work type", Status = RecordStatus.Active });
            db.BusinessCampaigns.Add(new BusinessCampaign { Id = campaignId, BusinessObjectiveId = objectiveId, Code = $"F1-{campaignId:N}"[..25], Name = "F1 campaign", StartDate = new DateOnly(2026, 1, 1), EndDate = new DateOnly(2027, 12, 31), Status = BusinessCampaignStatus.Running });
            db.CampaignWorkTypes.Add(new CampaignWorkType { Id = Guid.NewGuid(), BusinessCampaignId = campaignId, WorkTypeId = workTypeId });
            db.WorkTypeKpis.Add(new WorkTypeKpi { Id = Guid.NewGuid(), WorkTypeId = workTypeId, KpiDefinitionId = usedKpi, EffectiveFrom = new DateOnly(2026, 11, 29), Multiplier = 1m });
            await db.SaveChangesAsync();
        }

        async Task<bool> LinkAsync()
        {
            await using var scope = fixture.Provider!.CreateAsyncScope();
            var service = new KpiMappingService(scope.ServiceProvider.GetRequiredService<AppDbContext>(), new FixedTime());
            try { await service.AddObjectiveKpiAsync(objectiveId, new ObjectiveKpiSaveDto { KpiDefinitionId = usedKpi }); return true; }
            catch (ConflictException) { return false; }
        }

        var results = await Task.WhenAll(LinkAsync(), LinkAsync());
        Assert.Single(results, succeeded => succeeded);
        await using (var scope = fixture.Provider!.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var service = new KpiMappingService(db, new FixedTime());
            await service.AddObjectiveKpiAsync(objectiveId, new ObjectiveKpiSaveDto { KpiDefinitionId = otherKpi });
            var conflict = await Assert.ThrowsAsync<ConflictException>(() => service.RemoveObjectiveKpiAsync(objectiveId, usedKpi));
            Assert.Equal(ErrorCodes.ObjectiveKpiInUseByRunningCampaign, conflict.ErrorCode);
            await service.RemoveObjectiveKpiAsync(objectiveId, otherKpi);
            var campaign = await db.BusinessCampaigns.SingleAsync(c => c.Id == campaignId);
            campaign.Status = BusinessCampaignStatus.Completed;
            await db.SaveChangesAsync();
            await service.RemoveObjectiveKpiAsync(objectiveId, usedKpi);
            Assert.False(await db.ObjectiveKpis.AnyAsync(k => k.BusinessObjectiveId == objectiveId));
        }
    }
}
