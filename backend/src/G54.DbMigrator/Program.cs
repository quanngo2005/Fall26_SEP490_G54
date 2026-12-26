using G54.BLL.Services;
using G54.DAL;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;

var connectionString = Environment.GetEnvironmentVariable("ConnectionStrings__Postgres");
if (string.IsNullOrWhiteSpace(connectionString))
{
    var connectionStringBuilder = new NpgsqlConnectionStringBuilder
    {
        Host = "localhost",
        Port = 5432,
        Database = Environment.GetEnvironmentVariable("POSTGRES_DB") ?? "bpms_db",
        Username = Environment.GetEnvironmentVariable("POSTGRES_USER") ?? "postgres",
        Password = Environment.GetEnvironmentVariable("POSTGRES_PASSWORD") ?? "postgres",
    };
    connectionString = connectionStringBuilder.ConnectionString;
}

var bootstrapAdminEnabled = string.Equals(
    Environment.GetEnvironmentVariable("BootstrapAdmin__Enabled"),
    "true",
    StringComparison.OrdinalIgnoreCase);
var environment = Environment.GetEnvironmentVariable("ASPNETCORE_ENVIRONMENT");
if (bootstrapAdminEnabled && !string.Equals(environment, "Development", StringComparison.OrdinalIgnoreCase))
{
    throw new InvalidOperationException("Bootstrap admin seeding is allowed only in the Development environment.");
}

var bootstrapAdminEmail = Environment.GetEnvironmentVariable("BootstrapAdmin__Email");
var bootstrapAdminPassword = Environment.GetEnvironmentVariable("BootstrapAdmin__Password");
if (bootstrapAdminEnabled
    && (string.IsNullOrWhiteSpace(bootstrapAdminEmail) || string.IsNullOrEmpty(bootstrapAdminPassword)))
{
    throw new InvalidOperationException(
        "BootstrapAdmin__Email and BootstrapAdmin__Password are required when BootstrapAdmin__Enabled is true.");
}

var services = new ServiceCollection();
var businessDateSetting = Environment.GetEnvironmentVariable("SeedData__BusinessDate");
var randomSeedSetting = Environment.GetEnvironmentVariable("SeedData__RandomSeed");
DateOnly? businessDate = string.IsNullOrWhiteSpace(businessDateSetting)
    ? null
    : DateOnly.TryParseExact(businessDateSetting, "yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture,
        System.Globalization.DateTimeStyles.None, out var parsedBusinessDate)
        ? parsedBusinessDate
        : throw new InvalidOperationException("SeedData__BusinessDate must use the yyyy-MM-dd format.");
var randomSeed = string.IsNullOrWhiteSpace(randomSeedSetting)
    ? 49054
    : int.TryParse(randomSeedSetting, System.Globalization.NumberStyles.Integer, System.Globalization.CultureInfo.InvariantCulture, out var parsedSeed)
        ? parsedSeed
        : throw new InvalidOperationException("SeedData__RandomSeed must be an integer.");
var seedOptions = new SeedDataOptions(
    string.Equals(Environment.GetEnvironmentVariable("SeedData__AcceptanceFixtures"), "true", StringComparison.OrdinalIgnoreCase),
    businessDate,
    randomSeed);
services.AddSingleton(seedOptions);
Console.WriteLine($"Seed settings: BusinessDate={seedOptions.EffectiveBusinessDate:yyyy-MM-dd} (Asia/Ho_Chi_Minh), RandomSeed={seedOptions.RandomSeed}, AcceptanceFixtures={seedOptions.AcceptanceFixtures}.");
services.AddDataAccess(connectionString);
services.AddSingleton<IPasswordEncoder, PasswordEncoder>();
await using var serviceProvider = services.BuildServiceProvider();
await using var scope = serviceProvider.CreateAsyncScope();
var dbContext = scope.ServiceProvider.GetRequiredService<AppDbContext>();

Console.WriteLine("Applying database migrations...");
await dbContext.Database.MigrateAsync();
var seeder = scope.ServiceProvider.GetRequiredService<DatabaseSeeder>();
if (string.Equals(environment, "Development", StringComparison.OrdinalIgnoreCase))
{
    var demoPassword = Environment.GetEnvironmentVariable("SeedData__DemoPassword");
    var demoPasswordHash = string.IsNullOrEmpty(demoPassword)
        ? null
        : scope.ServiceProvider.GetRequiredService<IPasswordEncoder>().Encode(demoPassword);
    await seeder.SeedAsync(demoPasswordHash);
    Console.WriteLine(demoPasswordHash is null
        ? "Development seed data applied (no demo accounts: SeedData__DemoPassword not set)."
        : "Development seed data and demo accounts applied.");

    // Post-seed runs the business services over the committed SQL seed; any failure ends the run with an error and
    // the next run resumes each tagged Work from the status it reached.
    // Default: the demo month (File 07 hand-over) whenever the operational seed has demo accounts; 'off' skips it and
    // 'probe' runs the benchmark set instead.
    var postSeed = Environment.GetEnvironmentVariable("SeedData__PostSeed")?.Trim().ToLowerInvariant();
    if (postSeed is not (null or "" or "demo" or "probe" or "off"))
    {
        throw new InvalidOperationException("SeedData__PostSeed accepts only 'demo', 'probe' or 'off'.");
    }

    var explicitPostSeed = postSeed is "demo" or "probe";
    var canPostSeed = demoPasswordHash is not null && !seedOptions.AcceptanceFixtures;
    if (explicitPostSeed && !canPostSeed)
    {
        throw new InvalidOperationException("SeedData__PostSeed needs demo accounts (SeedData__DemoPassword) and no acceptance fixtures.");
    }

    if (postSeed != "off" && canPostSeed)
    {
        await using var postSeedProvider = G54.DbMigrator.PostSeed.PostSeedHost.Build(connectionString, seedOptions);
        await G54.DbMigrator.PostSeed.PostSeedHost.RunAsync(
            postSeedProvider,
            postSeed == "probe"
                ? G54.DbMigrator.PostSeed.PostSeedHost.ProbePlansAsync
                : G54.DbMigrator.PostSeed.DemoMonthPlanner.PlansAsync);
    }
    else
    {
        if (postSeed != "off")
        {
            Console.WriteLine("Demo-month post-seed skipped: it needs demo accounts and no acceptance fixtures. The 2026 CIF events and evaluation lock still run.");
        }

        // The 2026 evaluations read the CIF events, so they are built after the SQL seed in every mode, and the 2026 periods
        // lock; the CIF events and the evaluations need demo accounts to act.
        await using var postSeedProvider = G54.DbMigrator.PostSeed.PostSeedHost.Build(connectionString, seedOptions);
        if (demoPasswordHash is not null)
        {
            await G54.DbMigrator.PostSeed.PostSeedHost.RunCifEventsAndEvaluation2026Async(postSeedProvider);
        }
        else
        {
            await G54.DbMigrator.PostSeed.PostSeedHost.EvaluateAndLock2026Async(postSeedProvider);
        }
    }
}
if (bootstrapAdminEnabled)
{
    var passwordEncoder = scope.ServiceProvider.GetRequiredService<IPasswordEncoder>();
    await seeder.SeedDevelopmentAdminAsync(
        bootstrapAdminEmail!,
        passwordEncoder.Encode(bootstrapAdminPassword!));
    Console.WriteLine($"Development admin is ready for {bootstrapAdminEmail}.");
}
Console.WriteLine("Database migration and seed completed.");
