using System.Globalization;
using G54.BLL.Common.Extensions;

namespace G54.Api.Services;

public static class BusinessClockRegistration
{
    public const string BusinessDateHeader = "X-Business-Date";

    /// <summary>
    /// Sends the pinned day with every answer, so the web app counts from the same day as the API. Nothing is sent on the
    /// system clock, the only one allowed in Production.
    /// </summary>
    public static IApplicationBuilder UseBusinessDateHeader(this IApplicationBuilder app)
    {
        if (app.ApplicationServices.GetRequiredService<TimeProvider>() is not BusinessClockTimeProvider clock)
        {
            return app;
        }

        var day = clock.BusinessDate.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        return app.Use(async (context, next) =>
        {
            context.Response.Headers[BusinessDateHeader] = day;
            await next();
        });
    }

    public static IServiceCollection AddBusinessClock(
        this IServiceCollection services, IConfiguration configuration, IHostEnvironment environment)
    {
        var section = configuration.GetSection("BusinessClock");
        if (section.Value is not null)
        {
            throw new InvalidOperationException("BusinessClock must be a configuration section.");
        }

        var mode = ReadSetting(section, "Mode") ?? "System";
        var fixedMode = string.Equals(mode, "Fixed", StringComparison.OrdinalIgnoreCase);
        if (!fixedMode && !string.Equals(mode, "System", StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException("BusinessClock:Mode must be System or Fixed.");
        }

        ValidateTimeZone(ReadSetting(section, "TimeZone") ?? "Asia/Ho_Chi_Minh");
        var setting = ReadSetting(section, "BusinessDate");
        if (!fixedMode)
        {
            if (setting is not null)
            {
                throw new InvalidOperationException("BusinessClock:BusinessDate must be omitted in System mode.");
            }

            return services.AddSingleton(TimeProvider.System);
        }

        if (environment.IsProduction())
        {
            throw new InvalidOperationException("BusinessClock:Mode Fixed is forbidden in Production.");
        }

        if (!DateOnly.TryParseExact(setting, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var date))
        {
            throw new InvalidOperationException("BusinessClock:BusinessDate is required in Fixed mode and must use yyyy-MM-dd.");
        }

        return services.AddSingleton<TimeProvider>(new BusinessClockTimeProvider(date));
    }

    private static string? ReadSetting(IConfigurationSection section, string key)
    {
        var setting = section.GetSection(key);
        if (setting.GetChildren().Any())
        {
            throw new InvalidOperationException($"BusinessClock:{key} must be a single value.");
        }

        return setting.Value;
    }

    private static void ValidateTimeZone(string id)
    {
        TimeZoneInfo timeZone;
        try
        {
            timeZone = TimeZoneInfo.FindSystemTimeZoneById(id);
        }
        catch (Exception exception) when (exception is TimeZoneNotFoundException or InvalidTimeZoneException)
        {
            throw new InvalidOperationException($"BusinessClock:TimeZone '{id}' could not be resolved.", exception);
        }

        // SupportsDaylightSavingTime is also true on Linux, whose zone data keeps Vietnam's offset changes before 1975.
        var start = new DateTimeOffset(2000, 1, 1, 0, 0, 0, TimeSpan.Zero);
        if (Enumerable.Range(0, 1200).Any(month => timeZone.GetUtcOffset(start.AddMonths(month)) != TimeProviderExtensions.BusinessUtcOffset))
        {
            throw new InvalidOperationException($"BusinessClock:TimeZone '{id}' must use UTC+07:00 with no daylight saving time.");
        }
    }
}
