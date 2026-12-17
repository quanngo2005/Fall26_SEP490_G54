using System.Globalization;
using G54.BLL.Services;
using G54.DAL;
using G54.DAL.Entities;
using Microsoft.EntityFrameworkCore;

namespace G54.UnitTests;

public sealed class AdminDashboardServiceTests : IDisposable
{
    private static readonly DateTimeOffset FixedNow = new(2026, 12, 17, 13, 0, 0, TimeSpan.Zero);

    private readonly AppDbContext _db = new(new DbContextOptionsBuilder<AppDbContext>()
        .UseInMemoryDatabase(Guid.NewGuid().ToString())
        .Options);

    private readonly FixedTimeProvider _time = new(FixedNow);

    public void Dispose() => _db.Dispose();

    [Fact]
    public async Task GetSummaryAsync_EmptyDatabase_ReturnsZeroedOverview()
    {
        var service = new AdminDashboardService(_db, _time);

        var result = await service.GetSummaryAsync();

        Assert.Equal(FixedNow, result.AsOf);
        Assert.Equal(0, result.Accounts.TotalCount);
        Assert.Equal(0, result.Accounts.ActiveCount);
        Assert.Equal(0, result.Accounts.LockedCount);
        Assert.Equal(0, result.Accounts.TerminatedCount);
        Assert.Equal(0, result.Accounts.EmployeesWithoutAccountCount);
        Assert.Empty(result.Accounts.ByBranch);
        Assert.Empty(result.Accounts.ByRole);
        Assert.Equal(0, result.Catalog.Kpis.TotalCount);
        Assert.Equal(0, result.Catalog.EvaluationProfiles.TotalCount);
        Assert.Equal(0, result.Catalog.WorkTypes.TotalCount);
        Assert.Equal(0, result.Imports.TotalBatches);
        Assert.Equal(0, result.Imports.BatchesWithErrors);
        Assert.Equal(0, result.Imports.TotalErrorRows);
        Assert.Null(result.Imports.LatestBatch);
        Assert.Empty(result.RecentAuditLogs);
    }

    [Fact]
    public async Task GetSummaryAsync_AggregatesAccountsCatalogImportsAndRecentAuditLogs()
    {
        var hq = new Department
        {
            Id = Guid.NewGuid(),
            Code = "HO",
            Name = "Hội sở",
            LevelType = DepartmentLevelType.Department,
            Status = RecordStatus.Active,
            LastSyncAt = FixedNow,
            UpdatedAt = FixedNow,
        };
        var branchA = new Department
        {
            Id = Guid.NewGuid(),
            Code = "CN-HN",
            Name = "Chi nhánh Phố Cổ",
            LevelType = DepartmentLevelType.Branch,
            ParentDepartmentId = hq.Id,
            Status = RecordStatus.Active,
            LastSyncAt = FixedNow,
            UpdatedAt = FixedNow,
        };
        var branchB = new Department
        {
            Id = Guid.NewGuid(),
            Code = "CN-HL",
            Name = "Chi nhánh Hoà Lạc",
            LevelType = DepartmentLevelType.Branch,
            ParentDepartmentId = hq.Id,
            Status = RecordStatus.Active,
            LastSyncAt = FixedNow,
            UpdatedAt = FixedNow,
        };
        var deptA = new Department
        {
            Id = Guid.NewGuid(),
            Code = "CN-HN-TS",
            Name = "Phòng Trụ sở",
            LevelType = DepartmentLevelType.Department,
            ParentDepartmentId = branchA.Id,
            Status = RecordStatus.Active,
            LastSyncAt = FixedNow,
            UpdatedAt = FixedNow,
        };

        var pos = new JobPosition
        {
            Id = Guid.NewGuid(),
            Code = "SALES",
            Title = "Chuyên viên QHKH",
            Status = RecordStatus.Active,
            LastSyncAt = FixedNow,
            UpdatedAt = FixedNow,
        };

        var roleEmp = new Role { Id = Guid.NewGuid(), Code = "EMPLOYEE", Name = "Nhân viên", Status = RecordStatus.Active, UpdatedAt = FixedNow };
        var roleAdmin = new Role { Id = Guid.NewGuid(), Code = "SYSTEM_ADMIN", Name = "Quản trị hệ thống", Status = RecordStatus.Active, UpdatedAt = FixedNow };
        var roleInactive = new Role { Id = Guid.NewGuid(), Code = "LEGACY", Name = "Legacy", Status = RecordStatus.Inactive, UpdatedAt = FixedNow };

        var empActiveBranch = NewEmployee("NV001", deptA.Id, pos.Id, EmployeeStatus.Active);
        var empLockedBranch = NewEmployee("NV002", deptA.Id, pos.Id, EmployeeStatus.Active);
        var empTerminated = NewEmployee("NV003", deptA.Id, pos.Id, EmployeeStatus.Terminated);
        var empHeadOffice = NewEmployee("NV004", hq.Id, pos.Id, EmployeeStatus.Active);
        var empNoAccount = NewEmployee("NV005", branchB.Id, pos.Id, EmployeeStatus.Active);
        var empTerminatedNoAccount = NewEmployee("NV006", branchB.Id, pos.Id, EmployeeStatus.Terminated);

        var accActive = NewAccount(empActiveBranch.Id, "nv001@bpms.com", isLocked: false);
        var accLocked = NewAccount(empLockedBranch.Id, "nv002@bpms.com", isLocked: true);
        var accTerminated = NewAccount(empTerminated.Id, "nv003@bpms.com", isLocked: true);
        var accHq = NewAccount(empHeadOffice.Id, "admin@bpms.com", isLocked: false);

        var kpiGroup = new KpiGroup { Id = Guid.NewGuid(), Code = "BIZ", Name = "Kinh doanh", Status = KpiStatus.Active, UpdatedAt = FixedNow };
        var kpis = new[]
        {
            NewKpi(kpiGroup.Id, "KPI_1", KpiStatus.Active),
            NewKpi(kpiGroup.Id, "KPI_2", KpiStatus.Active),
            NewKpi(kpiGroup.Id, "KPI_3", KpiStatus.Draft),
            NewKpi(kpiGroup.Id, "KPI_4", KpiStatus.PendingApproval),
            NewKpi(kpiGroup.Id, "KPI_5", KpiStatus.Rejected),
            NewKpi(kpiGroup.Id, "KPI_6", KpiStatus.Inactive),
        };

        var profiles = new[]
        {
            NewProfile(pos.Id, "EP-1", EvaluationProfileStatus.Active),
            NewProfile(pos.Id, "EP-2", EvaluationProfileStatus.Draft),
            NewProfile(pos.Id, "EP-3", EvaluationProfileStatus.PendingApproval),
            NewProfile(pos.Id, "EP-4", EvaluationProfileStatus.Rejected),
        };

        var wtAssigned = new WorkType { Id = Guid.NewGuid(), Code = "WT-1", Name = "Assigned", Status = RecordStatus.Active, UpdatedAt = FixedNow };
        var wtUnassigned = new WorkType { Id = Guid.NewGuid(), Code = "WT-2", Name = "Unassigned", Status = RecordStatus.Active, UpdatedAt = FixedNow };
        var wtInactive = new WorkType { Id = Guid.NewGuid(), Code = "WT-3", Name = "Inactive", Status = RecordStatus.Inactive, UpdatedAt = FixedNow };

        var batchOlder = new ImportBatch
        {
            Id = Guid.NewGuid(),
            FileType = ImportFileType.Transaction,
            FileName = "old.xlsx",
            TotalRows = 10,
            ImportedRows = 8,
            DuplicateRows = 0,
            ErrorRows = 2,
            ImportedBy = empHeadOffice.Id,
            ImportedAt = FixedNow.AddDays(-2),
        };
        var batchLatest = new ImportBatch
        {
            Id = Guid.NewGuid(),
            FileType = ImportFileType.ServiceRating,
            FileName = "ratings.xlsx",
            TotalRows = 15,
            ImportedRows = 15,
            DuplicateRows = 0,
            ErrorRows = 0,
            ImportedBy = empHeadOffice.Id,
            ImportedAt = FixedNow.AddHours(-3),
        };

        var auditLogs = Enumerable.Range(1, 10)
            .Select(index => new AuditLog
            {
                Id = Guid.NewGuid(),
                EntityName = $"Entity{index}",
                EntityId = index.ToString(CultureInfo.InvariantCulture),
                Action = index % 2 == 0 ? "Update" : "Create",
                ActorName = "Admin",
                OccurredAt = FixedNow.AddMinutes(-index * 5),
                ChangedColumns = index == 1 ? "[\"Status\"]" : index == 2 ? "{bad-json" : null,
            })
            .ToArray();

        _db.Departments.AddRange(hq, branchA, branchB, deptA);
        _db.JobPositions.Add(pos);
        _db.Roles.AddRange(roleEmp, roleAdmin, roleInactive);
        _db.Employees.AddRange(empActiveBranch, empLockedBranch, empTerminated, empHeadOffice, empNoAccount, empTerminatedNoAccount);
        _db.Accounts.AddRange(accActive, accLocked, accTerminated, accHq);
        _db.UserRoles.AddRange(
            new UserRole { AccountId = accActive.Id, RoleId = roleEmp.Id },
            new UserRole { AccountId = accLocked.Id, RoleId = roleEmp.Id },
            new UserRole { AccountId = accHq.Id, RoleId = roleAdmin.Id });
        _db.KpiGroups.Add(kpiGroup);
        _db.KpiDefinitions.AddRange(kpis);
        _db.EvaluationProfiles.AddRange(profiles);
        _db.WorkTypes.AddRange(wtAssigned, wtUnassigned, wtInactive);
        _db.JobPositionWorkTypes.Add(new JobPositionWorkType { JobPositionId = pos.Id, WorkTypeId = wtAssigned.Id });
        _db.ImportBatches.AddRange(batchOlder, batchLatest);
        _db.AuditLogs.AddRange(auditLogs);
        await _db.SaveChangesAsync();

        var service = new AdminDashboardService(_db, _time);
        var result = await service.GetSummaryAsync();

        Assert.Equal(4, result.Accounts.TotalCount);
        Assert.Equal(2, result.Accounts.ActiveCount);
        Assert.Equal(1, result.Accounts.LockedCount);
        Assert.Equal(1, result.Accounts.TerminatedCount);
        Assert.Equal(1, result.Accounts.EmployeesWithoutAccountCount);

        // 2 branches ordered by name + 1 trailing Head Office bucket
        Assert.Equal(3, result.Accounts.ByBranch.Count);
        Assert.Equal("CN-HL", result.Accounts.ByBranch[0].BranchCode);
        Assert.Equal(0, result.Accounts.ByBranch[0].ActiveCount);
        Assert.Equal("CN-HN", result.Accounts.ByBranch[1].BranchCode);
        Assert.Equal(1, result.Accounts.ByBranch[1].ActiveCount);
        Assert.Equal(1, result.Accounts.ByBranch[1].LockedCount);
        Assert.Null(result.Accounts.ByBranch[2].BranchId);
        Assert.Equal(1, result.Accounts.ByBranch[2].ActiveCount);

        // Active roles only, ordered by accountCount desc, with per-branch counts
        Assert.Equal(2, result.Accounts.ByRole.Count);
        Assert.Equal("EMPLOYEE", result.Accounts.ByRole[0].RoleCode);
        Assert.Equal(2, result.Accounts.ByRole[0].AccountCount);
        Assert.Equal(2, result.Accounts.ByRole[0].ByBranch.Count);
        Assert.Equal(0, result.Accounts.ByRole[0].ByBranch.Single(b => b.BranchId == branchB.Id).AccountCount);
        Assert.Equal(2, result.Accounts.ByRole[0].ByBranch.Single(b => b.BranchId == branchA.Id).AccountCount);
        Assert.Equal("SYSTEM_ADMIN", result.Accounts.ByRole[1].RoleCode);
        Assert.Equal(1, result.Accounts.ByRole[1].AccountCount);
        Assert.All(result.Accounts.ByRole[1].ByBranch, b => Assert.Equal(0, b.AccountCount));

        Assert.Equal(6, result.Catalog.Kpis.TotalCount);
        Assert.Equal(2, result.Catalog.Kpis.ActiveCount);
        Assert.Equal(1, result.Catalog.Kpis.DraftCount);
        Assert.Equal(1, result.Catalog.Kpis.PendingApprovalCount);
        Assert.Equal(1, result.Catalog.Kpis.RejectedCount);

        Assert.Equal(4, result.Catalog.EvaluationProfiles.TotalCount);
        Assert.Equal(1, result.Catalog.EvaluationProfiles.ActiveCount);
        Assert.Equal(1, result.Catalog.EvaluationProfiles.DraftCount);
        Assert.Equal(1, result.Catalog.EvaluationProfiles.PendingApprovalCount);
        Assert.Equal(1, result.Catalog.EvaluationProfiles.RejectedCount);

        Assert.Equal(3, result.Catalog.WorkTypes.TotalCount);
        Assert.Equal(2, result.Catalog.WorkTypes.ActiveCount);
        Assert.Equal(1, result.Catalog.WorkTypes.UnassignedPositionCount);

        Assert.Equal(2, result.Imports.TotalBatches);
        Assert.Equal(1, result.Imports.BatchesWithErrors);
        Assert.Equal(2, result.Imports.TotalErrorRows);
        Assert.NotNull(result.Imports.LatestBatch);
        Assert.Equal(batchLatest.Id, result.Imports.LatestBatch!.Id);
        Assert.Equal("SERVICE_RATING", result.Imports.LatestBatch.FileType);

        Assert.Equal(8, result.RecentAuditLogs.Count);
        Assert.Equal("Entity1", result.RecentAuditLogs[0].EntityName);
        Assert.Equal(["Status"], result.RecentAuditLogs[0].ChangedColumns);
        Assert.Null(result.RecentAuditLogs[1].ChangedColumns); // malformed JSON safely falls back to null
    }

    private static Employee NewEmployee(string code, Guid deptId, Guid posId, EmployeeStatus status) => new()
    {
        Id = Guid.NewGuid(),
        EmployeeCode = code,
        FullName = $"Employee {code}",
        Email = $"{code.ToLowerInvariant()}@bpms.com",
        DepartmentId = deptId,
        JobPositionId = posId,
        Status = status,
        LastSyncAt = FixedNow,
        UpdatedAt = FixedNow,
    };

    private static Account NewAccount(Guid employeeId, string username, bool isLocked) => new()
    {
        Id = Guid.NewGuid(),
        EmployeeId = employeeId,
        Username = username,
        PasswordHash = "hash",
        IsLocked = isLocked,
        UpdatedAt = FixedNow,
    };

    private static KpiDefinition NewKpi(Guid groupId, string code, KpiStatus status) => new()
    {
        Id = Guid.NewGuid(),
        KpiGroupId = groupId,
        Code = code,
        Name = $"Name {code}",
        Unit = "GD",
        Status = status,
        UpdatedAt = FixedNow,
    };

    private static EvaluationProfile NewProfile(Guid posId, string code, EvaluationProfileStatus status) => new()
    {
        Id = Guid.NewGuid(),
        JobPositionId = posId,
        Code = code,
        Name = $"Profile {code}",
        Version = 1,
        EffectiveFrom = new DateOnly(2026, 1, 1),
        Status = status,
        UpdatedAt = FixedNow,
    };

    private sealed class FixedTimeProvider(DateTimeOffset utcNow) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => utcNow;
    }
}
