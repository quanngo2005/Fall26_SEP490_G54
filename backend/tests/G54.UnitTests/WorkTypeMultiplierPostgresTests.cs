using G54.BLL.Common.Exceptions;
using G54.BLL.Dtos.WorkType;
using G54.BLL.Services;
using G54.DAL;
using G54.DAL.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;

namespace G54.UnitTests;

[Trait("CiPart", "Seed")]
public sealed class WorkTypeMultiplierPostgresTests(DemoSeedDatabaseFixture fixture) : IClassFixture<DemoSeedDatabaseFixture>
{
    private sealed class FixedTime : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => new(2026, 11, 28, 17, 0, 0, TimeSpan.Zero);
    }

    [PostgresFact]
    public async Task ConcurrentRequestsCreateOnePendingAndApprovalSplitsWithoutOverlap()
    {
        var workTypeId = Guid.NewGuid();
        Guid kpiId;
        Guid accountId;
        await using (var scope = fixture.Provider!.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            kpiId = await db.KpiDefinitions.Where(k => k.Status == KpiStatus.Active).Select(k => k.Id).FirstAsync();
            accountId = await db.Accounts.Select(a => a.Id).FirstAsync();
            db.WorkTypes.Add(new WorkType { Id = workTypeId, Code = $"MULT-{workTypeId:N}"[..25], Name = "Multiplier test", ProductCode = $"P-{workTypeId:N}"[..25], Status = RecordStatus.Active });
            db.WorkTypeKpis.Add(new WorkTypeKpi { Id = Guid.NewGuid(), WorkTypeId = workTypeId, KpiDefinitionId = kpiId, EffectiveFrom = new DateOnly(2026, 1, 1), Multiplier = 1m });
            await db.SaveChangesAsync();
        }

        async Task<MultiplierRequestDto?> SubmitAsync()
        {
            await using var scope = fixture.Provider!.CreateAsyncScope();
            var service = new WorkTypeMultiplierRequestService(scope.ServiceProvider.GetRequiredService<AppDbContext>(), null!, new FixedTime());
            try
            {
                return await service.CreateAsync(workTypeId, accountId, new CreateMultiplierRequestDto { KpiDefinitionId = kpiId, EffectiveFrom = new DateOnly(2026, 1, 1), ProposedMultiplier = 1.5m }, CancellationToken.None);
            }
            catch (ConflictException) { return null; }
        }

        var submitted = await Task.WhenAll(SubmitAsync(), SubmitAsync());
        var request = Assert.Single(submitted, x => x is not null)!;
        await using (var scope = fixture.Provider!.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var service = new WorkTypeMultiplierRequestService(db, null!, new FixedTime());
            var approved = await service.DecideAsync(workTypeId, request.Id, accountId, true, null, CancellationToken.None);
            Assert.Equal("APPROVED", approved.Status);
            var mappings = await db.WorkTypeKpis.AsNoTracking().Where(k => k.WorkTypeId == workTypeId).OrderBy(k => k.EffectiveFrom).ToListAsync();
            Assert.Equal(2, mappings.Count);
            Assert.Equal(new DateOnly(2026, 11, 28), mappings[0].EffectiveTo);
            Assert.Equal(1m, mappings[0].Multiplier);
            Assert.Equal(new DateOnly(2026, 11, 29), mappings[1].EffectiveFrom);
            Assert.Equal(1.5m, mappings[1].Multiplier);
        }
    }

    [PostgresFact]
    public async Task ApprovalWaitsForWorkTypeEditAndPreservesTheEditedName()
    {
        var workTypeId = Guid.NewGuid();
        Guid kpiId;
        Guid accountId;
        Guid requestId;
        await using (var scope = fixture.Provider!.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            kpiId = await db.KpiDefinitions.Where(k => k.Status == KpiStatus.Active).Select(k => k.Id).FirstAsync();
            accountId = await db.Accounts.Select(a => a.Id).FirstAsync();
            db.WorkTypes.Add(new WorkType { Id = workTypeId, Code = $"LOCK-{workTypeId:N}"[..25], Name = "Before", ProductCode = $"LOCKP-{workTypeId:N}"[..25], Status = RecordStatus.Active });
            db.WorkTypeKpis.Add(new WorkTypeKpi { Id = Guid.NewGuid(), WorkTypeId = workTypeId, KpiDefinitionId = kpiId, EffectiveFrom = new DateOnly(2026, 11, 29), Multiplier = 1m });
            await db.SaveChangesAsync();
            var service = new WorkTypeMultiplierRequestService(db, null!, new FixedTime());
            requestId = (await service.CreateAsync(workTypeId, accountId, new CreateMultiplierRequestDto
            {
                KpiDefinitionId = kpiId,
                EffectiveFrom = new DateOnly(2026, 11, 29),
                ProposedMultiplier = 1.75m,
            }, CancellationToken.None)).Id;
        }

        await using var connection = new NpgsqlConnection(fixture.ConnectionString);
        await connection.OpenAsync();
        await using var transaction = await connection.BeginTransactionAsync();
        await using (var command = new NpgsqlCommand("UPDATE work_type SET name = 'Edited while pending', updated_at = now() WHERE id = @id", connection, transaction))
        {
            command.Parameters.AddWithValue("id", workTypeId);
            await command.ExecuteNonQueryAsync();
        }
        await using var approvalScope = fixture.Provider!.CreateAsyncScope();
        var approvalDb = approvalScope.ServiceProvider.GetRequiredService<AppDbContext>();
        var approvalService = new WorkTypeMultiplierRequestService(approvalDb, null!, new FixedTime());
        var approval = approvalService.DecideAsync(workTypeId, requestId, accountId, true, null, CancellationToken.None);
        await Task.Delay(200);
        Assert.False(approval.IsCompleted);
        await transaction.CommitAsync();
        Assert.Equal("APPROVED", (await approval).Status);
        Assert.Equal("Edited while pending", (await approvalDb.WorkTypes.AsNoTracking().SingleAsync(w => w.Id == workTypeId)).Name);
        Assert.Equal(1.75m, (await approvalDb.WorkTypeKpis.AsNoTracking().SingleAsync(k => k.WorkTypeId == workTypeId)).Multiplier);
    }
}
