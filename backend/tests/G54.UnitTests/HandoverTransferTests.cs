using G54.BLL.Common;
using G54.BLL.Common.Constants;
using G54.BLL.Common.Exceptions;
using G54.BLL.Dtos.Handover;
using G54.BLL.Dtos.Permission;
using G54.BLL.Services;
using G54.DAL;
using G54.DAL.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace G54.UnitTests;

/// <summary>
/// Only the assignee's direct manager hands a work over, and the targets of the work's KPIs are asked to go with it by its
/// expected result (<c>Work.TargetValue</c>), in the handover month and the next one (<see cref="WorkTargetMoveTests"/>).
/// </summary>
public sealed class HandoverTransferTests : IDisposable
{
    /// <summary>27 Oct 2026, 15:00 in Vietnam: the handover month is October and the next one November.</summary>
    private static readonly DateTimeOffset Now = new(2026, 10, 27, 8, 0, 0, TimeSpan.Zero);

    private readonly AppDbContext _db = new(new DbContextOptionsBuilder<AppDbContext>()
        .UseInMemoryDatabase(Guid.NewGuid().ToString())
        .Options);

    private readonly RecordingNotifier _notifier = new();
    private readonly RecordingWorkTargets _targets = new();
    private readonly WorkType _workType;
    private Employee _manager = null!;
    private Employee _giver = null!;
    private Employee _recipient = null!;

    public HandoverTransferTests()
    {
        _workType = new WorkType { Id = Guid.NewGuid(), Code = "WT", Name = "Work type", Status = RecordStatus.Active, UpdatedAt = Now };
        _db.WorkTypes.Add(_workType);
    }

    public void Dispose() => _db.Dispose();

    private async Task ArrangeEmployeesAsync()
    {
        _manager = AddEmployee("MGR");
        _giver = AddEmployee("A", _manager.Id);
        _recipient = AddEmployee("B", _manager.Id);
        await _db.SaveChangesAsync();
    }

    private Employee AddEmployee(string code, Guid? managerId = null, EmployeeStatus status = EmployeeStatus.Active)
    {
        var employee = new Employee
        {
            Id = Guid.NewGuid(),
            EmployeeCode = code,
            FullName = $"Name {code}",
            Email = $"{code}@bank.test",
            DepartmentId = Guid.NewGuid(),
            JobPositionId = Guid.NewGuid(),
            ManagerId = managerId,
            Status = status,
            LastSyncAt = Now,
            UpdatedAt = Now,
        };
        _db.Employees.Add(employee);
        _db.Accounts.Add(new Account { Id = Guid.NewGuid(), EmployeeId = employee.Id, Username = code, PasswordHash = "hash", LastSyncAt = Now, UpdatedAt = Now });
        return employee;
    }

    private KpiDefinition AddKpi(DateOnly? until = null)
    {
        var group = new KpiGroup { Id = Guid.NewGuid(), Code = "G", Name = "Group", Status = KpiStatus.Active, UpdatedAt = Now };
        var kpi = new KpiDefinition
        {
            Id = Guid.NewGuid(),
            KpiGroupId = group.Id,
            Code = "KPI",
            Name = "KPI",
            Unit = "unit",
            AggregationType = KpiAggregationType.Sum,
            Direction = KpiDirection.HigherBetter,
            Status = KpiStatus.Active,
            UpdatedAt = Now,
        };
        _db.KpiGroups.Add(group);
        _db.KpiDefinitions.Add(kpi);
        _db.WorkTypeKpis.Add(new WorkTypeKpi
        {
            Id = Guid.NewGuid(),
            WorkTypeId = _workType.Id,
            KpiDefinitionId = kpi.Id,
            IsRequired = true,
            EffectiveFrom = new DateOnly(2026, 1, 1),
            EffectiveTo = until,
            UpdatedAt = Now,
        });
        return kpi;
    }

    private async Task<Work> AddWorkAsync(decimal? targetValue = 30m, WorkStatus status = WorkStatus.InProgress)
    {
        var work = new Work
        {
            Id = Guid.NewGuid(),
            Code = $"W-{Guid.NewGuid():N}"[..10],
            Title = "A1",
            WorkTypeId = _workType.Id,
            AssigneeEmployeeId = _giver.Id,
            TargetValue = targetValue,
            Status = status,
            Priority = WorkPriority.Medium,
            UpdatedAt = Now,
        };
        _db.Works.Add(work);
        await _db.SaveChangesAsync();
        return work;
    }

    private HandoverService ServiceAt(DateTimeOffset now, bool canSetShare = true) => new(
        _db,
        new SetSharePermission(canSetShare),
        _notifier,
        _targets,
        Options.Create(new SystemParametersOptions()),
        NullLogger<HandoverService>.Instance,
        new FixedTime(now));

    private Task<HandoverDetailDto> HandOverAsync(Work work, Guid callerId, bool canSetShare = true, DateTimeOffset? now = null) =>
        ServiceAt(now ?? Now, canSetShare).CreateHandoverAsync(
            work.Id,
            callerId,
            new CreateHandoverRequestDto { ToEmployeeId = _recipient.Id, Reason = "Giu tien do KPI", Amount = 1_000m });

    // ----- Who may hand over ------------------------------------------------------------------

    [Fact]
    public async Task Create_ByTheAssignee_AsksForApproval_AndMovesNeitherTheWorkNorAnyTarget()
    {
        await ArrangeEmployeesAsync();
        AddKpi();
        var work = await AddWorkAsync();

        var result = await HandOverAsync(work, _giver.Id, canSetShare: false);

        Assert.Equal("PENDING", result.Status);
        Assert.Equal(_giver.Id, (await _db.Works.SingleAsync()).AssigneeEmployeeId);
        Assert.Equal(HandoverStatus.Pending, (await _db.TaskHandovers.SingleAsync()).Status);
        Assert.Empty(_targets.Moves);
    }

    [Fact]
    public async Task Create_ByTheAssignee_TellsTheirManager_AndTheRecipientOnlyAfterTheDecision()
    {
        await ArrangeEmployeesAsync();
        var work = await AddWorkAsync();

        await HandOverAsync(work, _giver.Id, canSetShare: false);

        Assert.Equal(_manager.Id, Assert.Single(_notifier.Drafts, d => d.Type == NotificationType.HandoverRequested && d.RecipientEmployeeId == _manager.Id).RecipientEmployeeId);
        Assert.DoesNotContain(_notifier.Drafts, d => d.RecipientEmployeeId == _recipient.Id);
    }

    [Fact]
    public async Task Create_ByAnEmployeeWhoIsNotTheAssigneeOrTheirManager_IsForbidden()
    {
        await ArrangeEmployeesAsync();
        var stranger = AddEmployee("OTHER");
        await _db.SaveChangesAsync();
        var work = await AddWorkAsync();

        await Assert.ThrowsAsync<ForbiddenException>(() => HandOverAsync(work, stranger.Id, canSetShare: false));
        await Assert.ThrowsAsync<ForbiddenException>(() => HandOverAsync(work, stranger.Id, canSetShare: true));

        Assert.Empty(await _db.TaskHandovers.ToListAsync());
    }

    [Fact]
    public async Task Create_ByTheDirectManagerWithoutTheManagerPermission_IsForbidden()
    {
        await ArrangeEmployeesAsync();
        var work = await AddWorkAsync();

        await Assert.ThrowsAsync<ForbiddenException>(() => HandOverAsync(work, _manager.Id, canSetShare: false));

        Assert.Empty(await _db.TaskHandovers.ToListAsync());
    }

    [Fact]
    public async Task ManagerApprove_MovesTheWork_AndItsTargetsThisMonthAndTheNext()
    {
        await ArrangeEmployeesAsync();
        var kpi = AddKpi();
        var work = await AddWorkAsync(30m);
        var pending = await HandOverAsync(work, _giver.Id, canSetShare: false);
        _targets.Answer = m => m.Month.Month == 10 ? new([], ["KPI"]) : new(["KPI"], []);

        var result = await ServiceAt(Now).ApproveByManagerAsync(pending.Id, _manager.Id);

        Assert.Equal("ACCEPTED", result.Status);
        Assert.Equal((["KPI"], ["KPI"]), (result.Targets!.Applied, result.Targets.Requested), SameCodes);
        Assert.Equal(_recipient.Id, (await _db.Works.SingleAsync()).AssigneeEmployeeId);
        Assert.Equal(_manager.Id, (await _db.TaskHandovers.SingleAsync()).ApprovedBy);
        var account = (await _db.Accounts.SingleAsync(a => a.EmployeeId == _manager.Id)).Id;
        Assert.Equal([new DateOnly(2026, 10, 27), new DateOnly(2026, 11, 1)], _targets.Moves.Select(m => m.Move.Month));
        Assert.All(_targets.Moves, m =>
        {
            Assert.Equal((_giver.DepartmentId, _giver.Id, _recipient.Id, 30m, account), (m.Move.DepartmentId, m.Move.FromEmployeeId, m.Move.ToEmployeeId, m.Move.Amount, m.User));
            Assert.Equal([kpi.Id], m.Move.KpiIds);
            Assert.Contains($"Bàn giao công việc {work.Code}", m.Move.Reason, StringComparison.Ordinal);
        });
    }

    private static readonly IEqualityComparer<(IReadOnlyList<string>, IReadOnlyList<string>)> SameCodes =
        EqualityComparer<(IReadOnlyList<string>, IReadOnlyList<string>)>.Create((a, b) => a.Item1.SequenceEqual(b.Item1) && a.Item2.SequenceEqual(b.Item2));

    [Fact]
    public async Task ManagerReassign_MovesTheTargetsToTheNewRecipient_NotTheRequestedOne()
    {
        await ArrangeEmployeesAsync();
        AddKpi();
        var newRecipient = AddEmployee("NEW", _manager.Id);
        var work = await AddWorkAsync(30m);
        var pending = await HandOverAsync(work, _giver.Id, canSetShare: false);

        await ServiceAt(Now).ReassignByManagerAsync(pending.Id, _manager.Id, new ReassignHandoverRequestDto { ToEmployeeId = newRecipient.Id });

        Assert.Equal(newRecipient.Id, (await _db.Works.SingleAsync()).AssigneeEmployeeId);
        Assert.Equal([newRecipient.Id, newRecipient.Id], _targets.Moves.Select(m => m.Move.ToEmployeeId));
    }

    [Fact]
    public async Task ManagerReject_LeavesTheWorkAndEveryTargetAlone()
    {
        await ArrangeEmployeesAsync();
        AddKpi();
        var work = await AddWorkAsync(30m);
        var pending = await HandOverAsync(work, _giver.Id, canSetShare: false);

        var result = await ServiceAt(Now).RejectByManagerAsync(pending.Id, _manager.Id);

        Assert.Equal(("REJECTED", null), (result.Status, result.Targets));
        Assert.Equal(_giver.Id, (await _db.Works.SingleAsync()).AssigneeEmployeeId);
        Assert.Empty(_targets.Moves);
    }

    [Fact]
    public async Task ManagerApprove_WhenTheWorkMeanwhileCannotBeHandedOver_Conflicts_AndMovesNoTarget()
    {
        await ArrangeEmployeesAsync();
        AddKpi();
        var work = await AddWorkAsync(30m);
        var pending = await HandOverAsync(work, _giver.Id, canSetShare: false);
        (await _db.Works.SingleAsync()).Status = WorkStatus.Cancelled;
        await _db.SaveChangesAsync();

        var ex = await Assert.ThrowsAsync<ConflictException>(() => ServiceAt(Now).ApproveByManagerAsync(pending.Id, _manager.Id));

        Assert.Equal(ErrorCodes.WorkInvalidState, ex.ErrorCode);
        Assert.Equal(HandoverStatus.Pending, (await _db.TaskHandovers.SingleAsync()).Status);
        Assert.Empty(_targets.Moves);
    }

    [Fact]
    public async Task ManagerApprove_ByAnyoneButTheRequestersDirectManager_IsForbidden()
    {
        await ArrangeEmployeesAsync();
        var work = await AddWorkAsync();
        var pending = await HandOverAsync(work, _giver.Id, canSetShare: false);

        await Assert.ThrowsAsync<ForbiddenException>(() => ServiceAt(Now).ApproveByManagerAsync(pending.Id, _giver.Id));
        await Assert.ThrowsAsync<ForbiddenException>(() => ServiceAt(Now).ApproveByManagerAsync(pending.Id, _recipient.Id));

        Assert.Equal(HandoverStatus.Pending, (await _db.TaskHandovers.SingleAsync()).Status);
    }
    [Fact]
    public async Task Create_ByTheDirectManager_MovesTheWorkAtOnceWithNothingLeftToAccept()
    {
        await ArrangeEmployeesAsync();
        var work = await AddWorkAsync();

        var result = await HandOverAsync(work, _manager.Id);

        Assert.Equal("ACCEPTED", result.Status);
        Assert.Equal(_giver.Id, result.FromEmployeeId);
        Assert.Equal(_recipient.Id, result.ToEmployeeId);
        var stored = await _db.Works.SingleAsync();
        Assert.Equal(_recipient.Id, stored.AssigneeEmployeeId);
        Assert.Equal(WorkStatus.HandedOver, stored.Status);
        var handover = await _db.TaskHandovers.SingleAsync();
        Assert.Equal(HandoverStatus.Accepted, handover.Status);
        Assert.Equal(_manager.Id, handover.ApprovedBy);
        Assert.DoesNotContain(await _db.TaskHandovers.ToListAsync(), h => h.Status == HandoverStatus.Pending);
    }

    // ----- What goes with the work ------------------------------------------------------------

    [Fact]
    public async Task Create_AsksForTheKpisInEffectInEachMonth_AlsoOverTheEndOfTheYear()
    {
        await ArrangeEmployeesAsync();
        var kept = AddKpi();
        var ending = AddKpi(until: new DateOnly(2026, 12, 31));
        var work = await AddWorkAsync(10m);

        await HandOverAsync(work, _manager.Id, now: new DateTimeOffset(2026, 12, 20, 8, 0, 0, TimeSpan.Zero));

        Assert.Equal([new DateOnly(2026, 12, 20), new DateOnly(2027, 1, 1)], _targets.Moves.Select(m => m.Move.Month));
        Assert.Equal(new[] { kept.Id, ending.Id }.Order(), _targets.Moves[0].Move.KpiIds.Order());
        Assert.Equal([kept.Id], _targets.Moves[1].Move.KpiIds);
    }

    [Theory]
    [InlineData(null)]
    [InlineData(0)]
    public async Task Create_WorkWithoutAnExpectedResult_MovesTheWorkButNoTarget(int? expected)
    {
        await ArrangeEmployeesAsync();
        AddKpi();
        var work = await AddWorkAsync(expected);

        var result = await HandOverAsync(work, _manager.Id);

        Assert.Equal("ACCEPTED", result.Status);
        Assert.Equal(_recipient.Id, (await _db.Works.SingleAsync()).AssigneeEmployeeId);
        Assert.Empty(_targets.Moves);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Create_WorkWithoutAKpi_MovesTheWorkButNoTarget(bool typed)
    {
        await ArrangeEmployeesAsync();
        var work = await AddWorkAsync();
        if (!typed)
        {
            work.WorkTypeId = null;
            await _db.SaveChangesAsync();
        }

        await HandOverAsync(work, _manager.Id);

        Assert.Equal(_recipient.Id, (await _db.Works.SingleAsync()).AssigneeEmployeeId);
        Assert.Empty(_targets.Moves);
    }

    [Fact]
    public async Task Create_WhenTheTargetsOfAMonthAreRefused_StillMovesTheWorkAndTheOtherMonth()
    {
        await ArrangeEmployeesAsync();
        AddKpi();
        var work = await AddWorkAsync();
        _targets.Answer = m => m.Month.Month == 10 ? throw new ConflictException("Năm chưa gửi nhân viên.", ErrorCodes.TargetInvalidState) : new(["KPI"], []);

        var result = await HandOverAsync(work, _manager.Id);

        Assert.Equal(["KPI"], result.Targets!.Applied);
        Assert.Equal(2, _targets.Moves.Count);
        Assert.Equal(_recipient.Id, (await _db.Works.AsNoTracking().SingleAsync()).AssigneeEmployeeId);
        Assert.Equal(HandoverStatus.Accepted, (await _db.TaskHandovers.AsNoTracking().SingleAsync()).Status);
    }

    // ----- Rules that stay -------------------------------------------------------------------

    [Fact]
    public async Task Create_WorkThatCannotBeHandedOver_Conflicts_AndMovesNoTarget()
    {
        await ArrangeEmployeesAsync();
        AddKpi();
        var work = await AddWorkAsync(status: WorkStatus.Done);

        var ex = await Assert.ThrowsAsync<ConflictException>(() => HandOverAsync(work, _manager.Id));

        Assert.Equal(ErrorCodes.WorkInvalidState, ex.ErrorCode);
        Assert.Empty(_targets.Moves);
    }

    [Fact]
    public async Task Create_ToAnInactiveRecipient_IsRejected_AndMovesNoTarget()
    {
        await ArrangeEmployeesAsync();
        AddKpi();
        var work = await AddWorkAsync();
        _recipient.Status = EmployeeStatus.Inactive;
        await _db.SaveChangesAsync();

        await Assert.ThrowsAsync<ValidationException>(() => HandOverAsync(work, _manager.Id));

        Assert.Empty(_targets.Moves);
        Assert.Equal(_giver.Id, (await _db.Works.SingleAsync()).AssigneeEmployeeId);
    }

    [Fact]
    public async Task Create_TellsBothEmployeesButNotTheManager()
    {
        await ArrangeEmployeesAsync();
        var work = await AddWorkAsync();

        await HandOverAsync(work, _manager.Id);

        Assert.Equivalent(new[] { _giver.Id, _recipient.Id }, _notifier.Drafts.Select(d => d.RecipientEmployeeId).ToArray());
        Assert.DoesNotContain(_notifier.Drafts, d => d.RecipientEmployeeId == _manager.Id);
    }

    private sealed class FixedTime(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now;
    }

    private sealed class SetSharePermission(bool allowed) : IPermissionService
    {
        public Task<UserPermissionsResponseDto?> GetUserPermissionsAsync(Guid accountId, CancellationToken cancellationToken) =>
            Task.FromResult<UserPermissionsResponseDto?>(null);

        public Task<IReadOnlyList<UserPermissionDto>> GetEffectivePermissionsAsync(Guid accountId, CancellationToken cancellationToken)
        {
            IReadOnlyList<UserPermissionDto> none = [];
            return Task.FromResult(none);
        }

        public Task<bool> HasPermissionAsync(Guid accountId, string resource, string action, string requiredScope, CancellationToken cancellationToken) =>
            Task.FromResult(allowed && resource == "handover" && action == "set_share");

        public Task InvalidateUserPermissionsAsync(Guid accountId, CancellationToken cancellationToken) => Task.CompletedTask;

        public Task InvalidateRolePermissionsAsync(Guid roleId, CancellationToken cancellationToken) => Task.CompletedTask;
    }
}
