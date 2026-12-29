using G54.BLL.Common.Exceptions;
using G54.BLL.Dtos.Sidebar;
using G54.BLL.Services;
using G54.DAL;
using G54.DAL.Entities;
using Microsoft.EntityFrameworkCore;

namespace G54.UnitTests;

public sealed class SidebarConfigurationServiceTests
{
    private static AppDbContext CreateContext() => new(new DbContextOptionsBuilder<AppDbContext>()
        .UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);

    private static async Task<Guid> AddAccountAsync(AppDbContext db, string roleCode)
    {
        var account = new Account
        {
            Id = Guid.NewGuid(),
            Username = Guid.NewGuid().ToString(),
            PasswordHash = "test-hash",
            Employee = new Employee { Id = Guid.NewGuid(), FullName = "Test", Email = "test@example.test", EmployeeCode = Guid.NewGuid().ToString(), Status = EmployeeStatus.Active },
        };
        account.UserRoles.Add(new UserRole
        {
            Id = Guid.NewGuid(),
            Account = account,
            Role = new Role { Id = Guid.NewGuid(), Code = roleCode, Name = roleCode },
        });
        db.Accounts.Add(account);
        await db.SaveChangesAsync();
        return account.Id;
    }

    [Fact]
    public async Task OnlyAdminCanListAllOrSaveConfigurations()
    {
        await using var db = CreateContext();
        var employee = await AddAccountAsync(db, "EMPLOYEE");
        var service = new SidebarConfigurationService(db);
        var own = await service.GetAsync(employee, false, CancellationToken.None);
        Assert.Equal("employee", Assert.Single(own).Role);
        await Assert.ThrowsAsync<ForbiddenException>(() => service.GetAsync(employee, true, CancellationToken.None));
        await Assert.ThrowsAsync<ForbiddenException>(() => service.SaveAsync(employee, "employee", new SaveSidebarConfigurationDto { ItemIds = ["overview"] }, CancellationToken.None));
    }

    [Fact]
    public async Task SavedOrderIsSharedWithRoleAndStaleSaveFails()
    {
        await using var db = CreateContext();
        var admin = await AddAccountAsync(db, "SYSTEM_ADMIN");
        var employee = await AddAccountAsync(db, "EMPLOYEE");
        var service = new SidebarConfigurationService(db);
        var saved = await service.SaveAsync(admin, "employee", new SaveSidebarConfigurationDto { ItemIds = ["myProfile", "overview"] }, CancellationToken.None);
        Assert.Equal(1, saved.Version);
        Assert.Equal(saved.ItemIds, Assert.Single(await service.GetAsync(employee, false, CancellationToken.None)).ItemIds);
        await Assert.ThrowsAsync<ConflictException>(() => service.SaveAsync(admin, "employee", new SaveSidebarConfigurationDto { ItemIds = ["overview"], Version = 0 }, CancellationToken.None));
    }

    [Fact]
    public async Task TheRetiredComplaintsItemIsNotInTheCatalogOrTheDefaultsAndCannotBeSaved()
    {
        Assert.DoesNotContain("reportsComplaints", SidebarCatalog.ItemIds);
        Assert.All(SidebarCatalog.Defaults.Values, ids => Assert.DoesNotContain("reportsComplaints", ids));
        Assert.DoesNotContain("hr", SidebarCatalog.Defaults.Keys);
        foreach (var role in new[] { "employee", "departmentManager", "branchManager", "qa" })
        {
            Assert.Contains("appeals", SidebarCatalog.Defaults[role]);
        }

        await using var db = CreateContext();
        var admin = await AddAccountAsync(db, "SYSTEM_ADMIN");
        var service = new SidebarConfigurationService(db);
        await Assert.ThrowsAsync<ValidationException>(() => service.SaveAsync(admin, "employee", new SaveSidebarConfigurationDto { ItemIds = ["overview", "reportsComplaints"] }, CancellationToken.None));
        Assert.Empty(db.SidebarConfigurations);
    }

    [Fact]
    public void BranchManagerOpensTheYearPlan_DepartmentManagerTheEmployeeTargets()
    {
        Assert.Contains("targetPlan", SidebarCatalog.Defaults["branchManager"]);
        Assert.DoesNotContain("targetAllocation", SidebarCatalog.Defaults["branchManager"]);
        Assert.Contains("targetAllocation", SidebarCatalog.Defaults["departmentManager"]);
        Assert.Contains("/target-allocation", SidebarCatalog.Routes);
        Assert.DoesNotContain("targetOverview", SidebarCatalog.ItemIds);
        Assert.DoesNotContain("targetPlan", SidebarCatalog.Defaults["departmentManager"]);
        Assert.Contains("targetPlan", SidebarCatalog.ItemIds);
        Assert.Contains("/target-setup", SidebarCatalog.Routes);
    }

    [Fact]
    public void QaOpensDataImportAndImportHistoryAndHasNoItemsWithoutAScreen()
    {
        var qa = SidebarCatalog.Defaults["qa"];
        Assert.Equal(["overview", "dataImport", "importHistory", "reconciliation"], qa.Take(4));
        foreach (var dead in new[] { "escalatedCases", "auditReview", "reportsAnalytics" })
        {
            Assert.DoesNotContain(dead, qa);
        }
        Assert.Contains("dataImport", SidebarCatalog.ItemIds);
        Assert.Contains("/data-import", SidebarCatalog.Routes);
        Assert.Contains("/work-monitor", SidebarCatalog.Routes);
        Assert.Contains("/submissions", SidebarCatalog.Routes);
        Assert.Contains("/my-campaigns", SidebarCatalog.Routes);
        Assert.Contains("/import-history", SidebarCatalog.Routes);
        Assert.Contains("/evaluations", SidebarCatalog.Routes);
        Assert.Contains("/branch-performance/evaluations", SidebarCatalog.Routes);
        Assert.DoesNotContain("/data-import", SidebarCatalog.AdminOnlyRoutes);
    }

    [Theory]
    [InlineData("employee", "unknown")]
    [InlineData("employee", "departments")]
    [InlineData("admin", "myProfile")]
    public async Task InvalidMenusCannotBeSaved(string role, string extra)
    {
        await using var db = CreateContext();
        var admin = await AddAccountAsync(db, "SYSTEM_ADMIN");
        var service = new SidebarConfigurationService(db);
        await Assert.ThrowsAsync<ValidationException>(() => service.SaveAsync(admin, role, new SaveSidebarConfigurationDto { ItemIds = ["overview", extra] }, CancellationToken.None));
        Assert.Empty(db.SidebarConfigurations);
    }

    [Fact]
    public async Task LockedAccountCannotReadOrSave()
    {
        await using var db = CreateContext();
        var admin = await AddAccountAsync(db, "SYSTEM_ADMIN");
        (await db.Accounts.SingleAsync()).IsLocked = true;
        await db.SaveChangesAsync();
        var service = new SidebarConfigurationService(db);
        await Assert.ThrowsAsync<ForbiddenException>(() => service.GetAsync(admin, true, CancellationToken.None));
    }

    [Fact]
    public async Task RoutesAreSharedAndPreservedByOlderClients()
    {
        await using var db = CreateContext();
        var admin = await AddAccountAsync(db, "SYSTEM_ADMIN");
        var employee = await AddAccountAsync(db, "EMPLOYEE");
        var service = new SidebarConfigurationService(db);
        var request = new SaveSidebarConfigurationDto
        {
            ItemIds = ["overview", "myProfile"],
            Routes = new() { ["myProfile"] = "/kpi-definitions" },
        };
        await service.SaveAsync(admin, "employee", request, CancellationToken.None);
        var shared = Assert.Single(await service.GetAsync(employee, false, CancellationToken.None));
        Assert.Equal("/kpi-definitions", shared.Routes!["myProfile"]);
        var saved = await service.SaveAsync(admin, "employee", new SaveSidebarConfigurationDto { ItemIds = ["myProfile", "overview"], Version = 1 }, CancellationToken.None);
        Assert.Equal("/kpi-definitions", saved.Routes!["myProfile"]);
        saved = await service.SaveAsync(admin, "employee", new SaveSidebarConfigurationDto { ItemIds = ["overview"], Version = 2 }, CancellationToken.None);
        Assert.Empty(saved.Routes!);
    }

    [Fact]
    public async Task TheAdminMenuOffersWorkTypesAndAcceptsItsListRoute()
    {
        await using var db = CreateContext();
        var admin = await AddAccountAsync(db, "SYSTEM_ADMIN");
        var service = new SidebarConfigurationService(db);

        var defaults = Assert.Single(await service.GetAsync(admin, false, CancellationToken.None));
        Assert.Contains("workTypes", defaults.ItemIds);

        var saved = await service.SaveAsync(admin, "admin", new SaveSidebarConfigurationDto
        {
            ItemIds = ["overview", "workTypes", "systemConfiguration"],
            Routes = new() { ["workTypes"] = "/work-types" },
        }, CancellationToken.None);
        Assert.Equal("/work-types", saved.Routes!["workTypes"]);
    }

    [Fact]
    public async Task ManagersAndAdminOfferBusinessObjectivesAndAcceptItsRoute()
    {
        Assert.Contains("businessObjectives", SidebarCatalog.ItemIds);
        Assert.Contains("/business-objectives", SidebarCatalog.Routes);
        Assert.DoesNotContain("/business-objectives", SidebarCatalog.AdminOnlyRoutes);
        foreach (var role in new[] { "branchManager", "departmentManager", "admin" })
        {
            Assert.Contains("businessObjectives", SidebarCatalog.Defaults[role]);
        }
        foreach (var role in new[] { "employee", "qa" })
        {
            Assert.DoesNotContain("businessObjectives", SidebarCatalog.Defaults[role]);
        }

        await using var db = CreateContext();
        var admin = await AddAccountAsync(db, "SYSTEM_ADMIN");
        var service = new SidebarConfigurationService(db);
        var saved = await service.SaveAsync(admin, "branchManager", new SaveSidebarConfigurationDto
        {
            ItemIds = ["overview", "businessObjectives"],
            Routes = new() { ["businessObjectives"] = "/business-objectives" },
        }, CancellationToken.None);
        Assert.Equal("/business-objectives", saved.Routes!["businessObjectives"]);
    }

    [Fact]
    public async Task TheAdminMenuOffersSystemParametersAndRankingStudioAndAcceptsTheirRoutes()
    {
        await using var db = CreateContext();
        var admin = await AddAccountAsync(db, "SYSTEM_ADMIN");
        var service = new SidebarConfigurationService(db);

        var defaults = Assert.Single(await service.GetAsync(admin, false, CancellationToken.None));
        Assert.Contains("systemParameters", defaults.ItemIds);
        Assert.Contains("rankingStudio", defaults.ItemIds);

        var saved = await service.SaveAsync(admin, "admin", new SaveSidebarConfigurationDto
        {
            ItemIds = ["overview", "systemConfiguration", "systemParameters", "rankingStudio"],
            Routes = new()
            {
                ["systemParameters"] = "/system-parameters",
                ["rankingStudio"] = "/ranking-studio",
            },
        }, CancellationToken.None);
        Assert.Equal("/system-parameters", saved.Routes!["systemParameters"]);
        Assert.Equal("/ranking-studio", saved.Routes!["rankingStudio"]);
    }

    [Theory]
    [InlineData("employee", "myProfile", "https://example.test")]
    [InlineData("employee", "myProfile", "//example.test")]
    [InlineData("employee", "myProfile", "/not-a-page")]
    [InlineData("employee", "myProfile", "/sidebar-settings")]
    [InlineData("employee", "myProfile", "/system-parameters")]
    [InlineData("employee", "myProfile", "/ranking-studio")]
    [InlineData("employee", "organization", "/home")]
    [InlineData("employee", "notifications", "/home")]
    [InlineData("admin", "systemConfiguration", "")]
    public async Task InvalidOrUnreachableRoutesAreRejected(string role, string item, string route)
    {
        await using var db = CreateContext();
        var admin = await AddAccountAsync(db, "SYSTEM_ADMIN");
        var service = new SidebarConfigurationService(db);
        var request = new SaveSidebarConfigurationDto
        {
            ItemIds = ["overview", "myProfile", "organization", "systemConfiguration"],
            Routes = new() { [item] = route },
        };
        await Assert.ThrowsAsync<ValidationException>(() => service.SaveAsync(admin, role, request, CancellationToken.None));
        Assert.Empty(db.SidebarConfigurations);
    }

    [Fact]
    public void DepartmentManagerDefaultSidebarIncludesMyPerformance()
    {
        var deptManagerMenu = SidebarCatalog.Defaults["departmentManager"];
        Assert.Contains("myPerformance", deptManagerMenu);
        Assert.Contains("departmentPerformance", deptManagerMenu);
    }

    [Fact]
    public async Task TheAdminAndBranchManagerMenusOfferEvaluationProfilesAndAcceptItsRoute()
    {
        await using var db = CreateContext();
        var admin = await AddAccountAsync(db, "SYSTEM_ADMIN");
        var service = new SidebarConfigurationService(db);

        var defaults = Assert.Single(await service.GetAsync(admin, false, CancellationToken.None));
        Assert.Contains("evaluationProfiles", defaults.ItemIds);
        Assert.Contains("evaluationProfiles", SidebarCatalog.Defaults["branchManager"]);

        var saved = await service.SaveAsync(admin, "admin", new SaveSidebarConfigurationDto
        {
            ItemIds = ["overview", "evaluationProfiles", "systemConfiguration"],
            Routes = new() { ["evaluationProfiles"] = "/evaluation-profiles" },
        }, CancellationToken.None);
        Assert.Equal("/evaluation-profiles", saved.Routes!["evaluationProfiles"]);
    }

    [Fact]
    public void AdminSidebarHasDedicatedPermissionSetupItemRightAfterRolesPermissions()
    {
        var admin = SidebarCatalog.Defaults["admin"].ToList();
        Assert.Equal(admin.IndexOf("rolesPermissions") + 1, admin.IndexOf("permissionSetup"));
        Assert.Contains("permissionSetup", SidebarCatalog.ItemIds);
        Assert.Contains("/role-permissions", SidebarCatalog.Routes);
        Assert.Contains("/role-permissions", SidebarCatalog.AdminOnlyRoutes);
        foreach (var role in new[] { "employee", "departmentManager", "branchManager", "qa" })
        {
            Assert.DoesNotContain("permissionSetup", SidebarCatalog.Defaults[role]);
        }
    }
}
