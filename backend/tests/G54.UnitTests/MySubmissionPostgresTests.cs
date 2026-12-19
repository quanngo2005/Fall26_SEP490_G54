using G54.BLL.Common;
using G54.BLL.Dtos.Submission;
using G54.BLL.Services;
using G54.DAL;
using G54.DAL.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;
using Npgsql;
using Xunit;

namespace G54.UnitTests;

/// <summary>
/// Runs <see cref="MySubmissionService.GetMineAsync"/> on migrated PostgreSQL so the <c>ILike</c> keyword search
/// (including <c>Work.CustomerCif</c>) is translated and executed by Npgsql rather than the in-memory provider.
/// </summary>
public sealed class MySubmissionPostgresTests : IAsyncLifetime
{
    private string _database = null!;
    private ServiceProvider? _provider;

    public async Task InitializeAsync()
    {
        if (TestPostgres.AdminConnectionString is not { } admin)
        {
            return;
        }

        _database = $"g54_mysub_{Guid.NewGuid():N}";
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
        await scope.ServiceProvider.GetRequiredService<AppDbContext>().Database.MigrateAsync();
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

    [Fact]
    public async Task GetMine_KeywordMatchesCustomerCifCaseInsensitivelyOnPostgres()
    {
        if (_provider is null)
        {
            return;
        }

        var now = DateTimeOffset.UtcNow;
        var tag = Guid.NewGuid().ToString("N")[..8].ToUpperInvariant();
        Guid accountId;

        await using (var seedScope = _provider.CreateAsyncScope())
        {
            var db = seedScope.ServiceProvider.GetRequiredService<AppDbContext>();
            var department = new Department
            {
                Id = Guid.NewGuid(),
                Code = $"D{tag}",
                Name = $"Phòng {tag}",
                LevelType = DepartmentLevelType.Department,
                Status = RecordStatus.Active,
                LastSyncAt = now,
                UpdatedAt = now,
            };
            var position = new JobPosition
            {
                Id = Guid.NewGuid(),
                Code = $"P{tag}",
                Title = "Chuyên viên",
                Status = RecordStatus.Active,
                UpdatedAt = now,
            };
            var employee = new Employee
            {
                Id = Guid.NewGuid(),
                EmployeeCode = $"E{tag}",
                FullName = $"Nhân viên {tag}",
                Email = $"e{tag.ToLowerInvariant()}@mysub.test",
                DepartmentId = department.Id,
                JobPositionId = position.Id,
                Status = EmployeeStatus.Active,
                LastSyncAt = now,
                UpdatedAt = now,
            };
            var account = new Account
            {
                Id = Guid.NewGuid(),
                EmployeeId = employee.Id,
                Username = employee.Email,
                PasswordHash = "hash",
                LastSyncAt = now,
                UpdatedAt = now,
            };
            accountId = account.Id;

            var withCif = new Work
            {
                Id = Guid.NewGuid(),
                Code = $"WK-{tag}-1",
                Title = "Mở sổ tiết kiệm",
                CustomerCif = $"CIF-{tag}-88",
                AssigneeEmployeeId = employee.Id,
                CreatedBy = employee.Id,
                Status = WorkStatus.Submitted,
                Priority = WorkPriority.Medium,
                AssignedAt = now,
                UpdatedAt = now,
            };
            var withoutCif = new Work
            {
                Id = Guid.NewGuid(),
                Code = $"WK-{tag}-2",
                Title = "Hồ sơ không có CIF",
                CustomerCif = null,
                AssigneeEmployeeId = employee.Id,
                CreatedBy = employee.Id,
                Status = WorkStatus.Submitted,
                Priority = WorkPriority.Medium,
                AssignedAt = now,
                UpdatedAt = now,
            };

            db.Departments.Add(department);
            db.JobPositions.Add(position);
            db.Employees.Add(employee);
            db.Accounts.Add(account);
            db.Works.AddRange(withCif, withoutCif);
            db.ResultSubmissions.AddRange(
                new ResultSubmission
                {
                    Id = Guid.NewGuid(),
                    WorkId = withCif.Id,
                    SubmitterEmployeeId = employee.Id,
                    SubmissionNo = 1,
                    Status = SubmissionStatus.Submitted,
                    SubmittedAt = now,
                    UpdatedAt = now,
                },
                new ResultSubmission
                {
                    Id = Guid.NewGuid(),
                    WorkId = withoutCif.Id,
                    SubmitterEmployeeId = employee.Id,
                    SubmissionNo = 1,
                    Status = SubmissionStatus.Submitted,
                    SubmittedAt = now.AddMinutes(-1),
                    UpdatedAt = now,
                });
            await db.SaveChangesAsync();
        }

        await using var queryScope = _provider.CreateAsyncScope();
        var service = new MySubmissionService(
            queryScope.ServiceProvider.GetRequiredService<AppDbContext>(),
            TimeProvider.System,
            Options.Create(new SystemParametersOptions()));

        var found = await service.GetMineAsync(accountId, new MySubmissionFilterDto { Keyword = $"cif-{tag.ToLowerInvariant()}-88" });

        var row = Assert.Single(found.Items);
        Assert.Equal($"WK-{tag}-1", row.WorkCode);
        Assert.Equal($"CIF-{tag}-88", row.CustomerCif);
    }
}
