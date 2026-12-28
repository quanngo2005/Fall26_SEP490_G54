using G54.BLL.Common;
using G54.BLL.Common.Constants;
using G54.BLL.Dtos.TargetAllocation;
using G54.BLL.Services;
using G54.DAL.Entities;
using G54.DAL.Uow;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace G54.UnitTests;

/// <summary>The feedback of an employee who works in a team reaches the manager of the department, and the reply comes back.</summary>
public sealed class MyTargetsFeedbackTests : SentYearTests
{
    private readonly Guid managerAccount = Guid.NewGuid();
    private readonly Employee manager;
    private readonly MyTargetsService mine;

    public MyTargetsFeedbackTests()
    {
        var team = new Department { Id = Guid.NewGuid(), Code = "PGD-T1", Name = "Team 1", LevelType = DepartmentLevelType.Team, ParentDepartmentId = department.Id, Status = RecordStatus.Active };
        manager = Person("NV031", department.Id, new JobPosition { Id = Guid.NewGuid(), Code = "PGD_DIRECTOR", Title = "DM" });
        db.AddRange(
            team, manager,
            new Account { Id = managerAccount, EmployeeId = manager.Id, Username = "dm", PasswordHash = "x" },
            new UserRole { Id = Guid.NewGuid(), AccountId = managerAccount, Role = new Role { Id = Guid.NewGuid(), Code = RoleCodes.DeptManager, Name = "DM", Status = RecordStatus.Active } });
        db.Employees.Single(e => e.Id == giver.Id).DepartmentId = team.Id;
        db.SaveChanges();
        db.ChangeTracker.Clear();
        mine = new MyTargetsService(
            new UnitOfWork(db), new AllocationPermissions(admin: true), new TargetChangeLogService(db, new FixedTime()), new FixedTime(),
            new WeekdayWorkingDayCalendar(), Options.Create(new SystemParametersOptions()), notifier);
    }

    [Fact]
    public async Task AFeedback_ReachesTheManager_AndTheReplyComesBack()
    {
        await mine.SubmitFeedbackAsync(giver.Id, 2026, new SubmitTargetFeedbackRequest(customers.Id, "Dời 4 khách sang quý 4", 96m, 24m, 24m, 20m, 28m), Ct);

        var asked = Assert.Single(notifier.Drafts);
        Assert.Equal((manager.Id, NotificationType.TargetFeedbackSent, department.Id), (asked.RecipientEmployeeId, asked.Type, asked.RelatedId));
        var feedback = Assert.Single(await mine.GetFeedbackAsync(managerAccount, department.Id, Ct));
        Assert.Equal((2026, "NV034", "KPI_NEW_CUST", 96m), (feedback.Year, feedback.EmployeeCode, feedback.KpiCode, feedback.CurrentYear));
        Assert.Equal([24m, 24m, 24m, 24m], feedback.CurrentQuarters);
        Assert.Equal([24m, 24m, 20m, 28m], feedback.ProposedQuarters);
        var row = await RowAsync();
        Assert.Equal((true, false, false), (row.HasFeedback, row.FeedbackAnswered, row.Changed));

        await mine.ReplyFeedbackAsync(managerAccount, feedback.Id, new ReplyTargetFeedbackRequest("Đồng ý, tôi sẽ đổi."), Ct);

        var told = notifier.Drafts[^1];
        Assert.Equal((giver.Id, NotificationType.TargetFeedbackReplied), (told.RecipientEmployeeId, told.Type));
        var answered = Assert.Single(await mine.GetMyFeedbackAsync(giver.Id, 2026, customers.Id, Ct));
        Assert.Equal(("Đồng ý, tôi sẽ đổi.", "NV031"), (answered.Reply, answered.RepliedByName));
        row = await RowAsync();
        Assert.Equal((true, false), (row.FeedbackAnswered, row.Changed));
    }

    [Fact]
    public async Task OnlyComments_AreListed()
    {
        var own = await db.TargetAssignments.FirstAsync(t => t.EmployeeId == giver.Id && t.EvaluationPeriodId == year.Id);
        db.Add(new TargetAssignmentFeedback { Id = Guid.NewGuid(), TargetAssignmentId = own.Id, EmployeeId = giver.Id, Type = TargetAssignmentFeedbackType.Confirm });
        await db.SaveChangesAsync();
        db.ChangeTracker.Clear();

        Assert.Empty(await mine.GetFeedbackAsync(managerAccount, department.Id, Ct));
        Assert.Empty(await mine.GetMyFeedbackAsync(giver.Id, 2026, null, Ct));
        Assert.False((await RowAsync()).HasFeedback);
    }

    [Fact]
    public async Task ASecondaryTarget_IsShownNextToThePrimaryOne()
    {
        Assert.Null((await RowAsync()).Secondary);
        await AddSecondaryAsync(giver, 4m);

        var row = await RowAsync();
        Assert.Equal((96m, 24m, 4m), (row.Year, row.Q4, row.Secondary!.Year));
        Assert.Equal([0m, 0m, 0m, 4m], row.Secondary.Quarters);
    }

    private async Task<MyTargetKpiRowDto> RowAsync() => (await mine.GetMyTargetsAsync(giver.Id, 2026, Ct)).Kpis.Single(k => k.KpiId == customers.Id);
}
