using G54.BLL.Common.Constants;
using G54.BLL.Common.Exceptions;
using G54.BLL.Dtos.Admin;
using G54.BLL.Dtos.BusinessObjective;
using G54.BLL.Dtos.Permission;
using G54.BLL.Services;
using G54.DAL;
using G54.DAL.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Npgsql;

namespace G54.UnitTests;

/// <summary>
/// Verifies multi-branch Account creation/filtering (including PostgreSQL <c>ILike</c> uniqueness checks) and
/// <c>business_objective.branch_id</c> persistence + cross-branch read isolation against a real migrated PostgreSQL DB.
/// </summary>
public sealed class MultiBranchPostgresTests : IAsyncLifetime
{
    private static readonly DateTimeOffset Now = new(2026, 12, 17, 8, 0, 0, TimeSpan.Zero);

    private string _database = null!;
    private ServiceProvider _provider = null!;
    private Guid _branchPhoCoId;
    private Guid _branchHoaLacId;
    private Guid _deptHoaLacId;
    private Guid _bmRoleId;
    private Guid _employeeRoleId;
    private Guid _bmPhoCoAccountId;
    private Guid _bmHoaLacAccountId;

    public async Task InitializeAsync()
    {
        if (TestPostgres.AdminConnectionString is not { } admin)
        {
            return;
        }

        _database = $"g54_multibranch_{Guid.NewGuid():N}";
        await using (var connection = new NpgsqlConnection(admin))
        {
            await connection.OpenAsync();
            await using var create = new NpgsqlCommand($"CREATE DATABASE \"{_database}\"", connection);
            await create.ExecuteNonQueryAsync();
        }

        var services = new ServiceCollection();
        services.AddDataAccess(new NpgsqlConnectionStringBuilder(admin) { Database = _database, Pooling = false }.ConnectionString);
        services.RemoveAll<DbContextOptions<AppDbContext>>();
        services.AddScoped(provider => new DbContextOptionsBuilder<AppDbContext>()
            .UseNpgsql(provider.GetRequiredService<NpgsqlDataSource>())
            .EnableServiceProviderCaching(false).Options);
        _provider = services.BuildServiceProvider();

        await using var scope = _provider.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        await db.Database.MigrateAsync();
        await SeedAsync(db);
    }

    public async Task DisposeAsync()
    {
        if (_provider is null)
        {
            return;
        }

        await _provider.DisposeAsync();
        NpgsqlConnection.ClearAllPools();
        await using var connection = new NpgsqlConnection(TestPostgres.AdminConnectionString);
        await connection.OpenAsync();
        await using var drop = new NpgsqlCommand($"DROP DATABASE IF EXISTS \"{_database}\" WITH (FORCE)", connection);
        await drop.ExecuteNonQueryAsync();
    }

    private async Task SeedAsync(AppDbContext db)
    {
        var phoCo = new Department { Id = Guid.NewGuid(), Code = "CN-PC", Name = "Chi nhánh Phố Cổ", LevelType = DepartmentLevelType.Branch, Status = RecordStatus.Active, LastSyncAt = Now, UpdatedAt = Now };
        var hoaLac = new Department { Id = Guid.NewGuid(), Code = "CN-HL", Name = "Chi nhánh Hoà Lạc", LevelType = DepartmentLevelType.Branch, Status = RecordStatus.Active, LastSyncAt = Now, UpdatedAt = Now };
        var deptHl = new Department { Id = Guid.NewGuid(), Code = "CN-HL-TS", Name = "Phòng KD Hoà Lạc", ParentDepartmentId = hoaLac.Id, LevelType = DepartmentLevelType.Department, Status = RecordStatus.Active, LastSyncAt = Now, UpdatedAt = Now };
        var salesPos = await db.JobPositions.FirstOrDefaultAsync(p => p.Code == "SALES")
            ?? new JobPosition { Id = Guid.NewGuid(), Code = "SALES", Title = "Chuyên viên KD", Status = RecordStatus.Active, LastSyncAt = Now, UpdatedAt = Now };
        var bmPos = await db.JobPositions.FirstOrDefaultAsync(p => p.Code == "BRANCH_MANAGER")
            ?? new JobPosition { Id = Guid.NewGuid(), Code = "BRANCH_MANAGER", Title = "Giám đốc chi nhánh", Status = RecordStatus.Active, LastSyncAt = Now, UpdatedAt = Now };
        var bmRole = await db.Roles.FirstOrDefaultAsync(r => r.Code == RoleCodes.BranchManager)
            ?? new Role { Id = Guid.NewGuid(), Code = RoleCodes.BranchManager, Name = "Giám đốc chi nhánh", Status = RecordStatus.Active, UpdatedAt = Now };
        var empRole = await db.Roles.FirstOrDefaultAsync(r => r.Code == RoleCodes.Employee)
            ?? new Role { Id = Guid.NewGuid(), Code = RoleCodes.Employee, Name = "Nhân viên", Status = RecordStatus.Active, UpdatedAt = Now };

        if (db.Entry(salesPos).State == EntityState.Detached) db.JobPositions.Add(salesPos);
        if (db.Entry(bmPos).State == EntityState.Detached) db.JobPositions.Add(bmPos);
        if (db.Entry(bmRole).State == EntityState.Detached) db.Roles.Add(bmRole);
        if (db.Entry(empRole).State == EntityState.Detached) db.Roles.Add(empRole);

        var empBmPc = new Employee { Id = Guid.NewGuid(), EmployeeCode = "NV001", FullName = "GĐ Phố Cổ", Email = "bm.phoco@bpms.com", DepartmentId = phoCo.Id, JobPositionId = bmPos.Id, Status = EmployeeStatus.Active, LastSyncAt = Now, UpdatedAt = Now };
        var empBmHl = new Employee { Id = Guid.NewGuid(), EmployeeCode = "NV036", FullName = "GĐ Hoà Lạc", Email = "bm.hola@bpms.com", DepartmentId = hoaLac.Id, JobPositionId = bmPos.Id, Status = EmployeeStatus.Active, LastSyncAt = Now, UpdatedAt = Now };
        var accBmPc = new Account { Id = Guid.NewGuid(), EmployeeId = empBmPc.Id, Username = "bm.phoco@bpms.com", PasswordHash = "hash", LastSyncAt = Now, UpdatedAt = Now };
        var accBmHl = new Account { Id = Guid.NewGuid(), EmployeeId = empBmHl.Id, Username = "bm.hola@bpms.com", PasswordHash = "hash", LastSyncAt = Now, UpdatedAt = Now };

        db.AddRange(
            phoCo,
            hoaLac,
            deptHl,
            empBmPc,
            empBmHl,
            accBmPc,
            accBmHl,
            new UserRole { Id = Guid.NewGuid(), AccountId = accBmPc.Id, RoleId = bmRole.Id },
            new UserRole { Id = Guid.NewGuid(), AccountId = accBmHl.Id, RoleId = bmRole.Id });
        await db.SaveChangesAsync();

        _branchPhoCoId = phoCo.Id;
        _branchHoaLacId = hoaLac.Id;
        _deptHoaLacId = deptHl.Id;
        _bmRoleId = bmRole.Id;
        _employeeRoleId = empRole.Id;
        _bmPhoCoAccountId = accBmPc.Id;
        _bmHoaLacAccountId = accBmHl.Id;
    }

    [PostgresFact]
    public async Task CreateAccount_ValidatesBranchDepartmentMembershipAndAssignsBranchManagerToBranch()
    {
        await using var scope = _provider.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var service = new AdminAccountService(db, new FixedPasswordEncoder(), new RecordingAuthSessionStore());

        // Mismatched branchId + departmentId is rejected
        await Assert.ThrowsAsync<ValidationException>(() => service.CreateAccountAsync(new CreateUserAccountRequestDto(
            EmployeeId: null,
            Username: "mismatch.hl@bpms.com",
            RoleId: _employeeRoleId,
            FullName: "Mismatch Staff",
            Email: "mismatch.hl@bpms.com",
            DepartmentId: _deptHoaLacId,
            BranchId: _branchPhoCoId)));

        // BRANCH_MANAGER with BranchId and no explicit DepartmentId is assigned directly to the Branch
        var bmCreated = await service.CreateAccountAsync(new CreateUserAccountRequestDto(
            EmployeeId: null,
            Username: "bm2.hola@bpms.com",
            RoleId: _bmRoleId,
            FullName: "Phó GĐ Hoà Lạc",
            Email: "bm2.hola@bpms.com",
            BranchId: _branchHoaLacId));
        Assert.Equal(_branchHoaLacId, bmCreated.Account.BranchId);
        Assert.Equal("Chi nhánh Hoà Lạc", bmCreated.Account.BranchName);
        Assert.Equal("CN-HL", bmCreated.Account.DepartmentCode);

        // Staff inside child department under Hoà Lạc resolves BranchId = Hoà Lạc
        var staffCreated = await service.CreateAccountAsync(new CreateUserAccountRequestDto(
            EmployeeId: null,
            Username: "staff.hola@bpms.com",
            RoleId: _employeeRoleId,
            FullName: "Nhân viên Hoà Lạc",
            Email: "staff.hola@bpms.com",
            DepartmentId: _deptHoaLacId,
            BranchId: _branchHoaLacId));
        Assert.Equal(_branchHoaLacId, staffCreated.Account.BranchId);

        // Filtering by Hoà Lạc returns all 3 Hoà Lạc accounts (seeded BM + new BM + new staff) and excludes Phố Cổ
        var filtered = await service.GetAccountsAsync(new UserAccountFilterDto(BranchId: _branchHoaLacId));
        Assert.Equal(3, filtered.TotalCount);
        Assert.DoesNotContain(filtered.Items, item => item.Username == "bm.phoco@bpms.com");
    }

    [PostgresFact]
    public async Task BusinessObjective_BranchIdPersistsAndIsolatesBranchManagersOnPostgres()
    {
        await using var scope = _provider.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var adminService = new BusinessObjectiveService(db, new FakePermissionService(null, new UserPermissionDto("objective", "read", "All", "OBJECTIVE_READ")), new FixedTime(Now));
        var phoCoService = new BusinessObjectiveService(db, new FakePermissionService(null, new UserPermissionDto("objective", "read", "Branch", "OBJECTIVE_READ")), new FixedTime(Now));
        var hoaLacService = new BusinessObjectiveService(db, new FakePermissionService(null, new UserPermissionDto("objective", "read", "Branch", "OBJECTIVE_READ")), new FixedTime(Now));

        var hq = await adminService.CreateObjectiveAsync(new BusinessObjectiveSaveDto
        {
            Code = "OBJ-HQ-PG",
            Name = "Mục tiêu Hội sở",
            StartDate = new DateOnly(2026, 1, 1),
            EndDate = new DateOnly(2026, 12, 31),
        });
        var pc = await adminService.CreateObjectiveAsync(new BusinessObjectiveSaveDto
        {
            Code = "OBJ-PC-PG",
            Name = "Mục tiêu Phố Cổ",
            BranchId = _branchPhoCoId,
            StartDate = new DateOnly(2026, 1, 1),
            EndDate = new DateOnly(2026, 12, 31),
        });
        var hl = await adminService.CreateObjectiveAsync(new BusinessObjectiveSaveDto
        {
            Code = "OBJ-HL-PG",
            Name = "Mục tiêu Hoà Lạc",
            BranchId = _branchHoaLacId,
            StartDate = new DateOnly(2026, 1, 1),
            EndDate = new DateOnly(2026, 12, 31),
        });

        Assert.Null(hq.BranchId);
        Assert.Equal(_branchPhoCoId, pc.BranchId);
        Assert.Equal("Chi nhánh Phố Cổ", pc.BranchName);
        Assert.Equal(_branchHoaLacId, hl.BranchId);
        Assert.Equal("Chi nhánh Hoà Lạc", hl.BranchName);

        var phoCoVisible = await phoCoService.GetObjectivesAsync(_bmPhoCoAccountId, new BusinessObjectiveFilterDto());
        Assert.Equal(["OBJ-HQ-PG", "OBJ-PC-PG"], phoCoVisible.Select(item => item.Code).Order(StringComparer.Ordinal));

        var hoaLacVisible = await hoaLacService.GetObjectivesAsync(_bmHoaLacAccountId, new BusinessObjectiveFilterDto());
        Assert.Equal(["OBJ-HL-PG", "OBJ-HQ-PG"], hoaLacVisible.Select(item => item.Code).Order(StringComparer.Ordinal));

        await Assert.ThrowsAsync<ForbiddenException>(() => phoCoService.GetObjectiveAsync(_bmPhoCoAccountId, hl.Id));
        await Assert.ThrowsAsync<ForbiddenException>(() => hoaLacService.GetObjectiveAsync(_bmHoaLacAccountId, pc.Id));
    }

    private sealed class FixedPasswordEncoder : IPasswordEncoder
    {
        public string Encode(string password) => $"encoded:{password}";
        public bool Verify(string password, string encodedPassword) => encodedPassword == $"encoded:{password}";
    }

    private sealed class FixedTime(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now;
    }
}
