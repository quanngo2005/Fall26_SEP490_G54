namespace G54.UnitTests;

/// <summary>
/// Work module defects confirmed in Phase 0 and not fixed yet (28/12/2026). Each scenario records two values: what the code does
/// today and what the approved rule requires. By default a test locks today's value, so CI stays green and the fix cannot land
/// without updating it. With <c>G54_WORK_EXPECTED=1</c> the same test checks the approved value and must fail until the fix:
/// <c>dotnet test --filter "FullyQualifiedName~WorkBaseline"</c>.
/// When a phase fixes a scenario, replace <see cref="Gap{T}"/> with a plain assertion on the approved value.
/// </summary>
internal static class WorkBaseline
{
    private static readonly bool CheckExpected = Environment.GetEnvironmentVariable("G54_WORK_EXPECTED") == "1";

    public static void Gap<T>(string id, T today, T expected, T actual)
    {
        Assert.NotEqual(today, expected);
        var required = CheckExpected ? expected : today;
        Assert.True(
            EqualityComparer<T>.Default.Equals(required, actual),
            $"{id}: actual {actual}, today {today}, approved rule {expected}.");
    }
}

/// <summary>A clock the scenario moves by hand.</summary>
internal sealed class WorkBaselineClock(DateTimeOffset now) : TimeProvider
{
    public DateTimeOffset Now { get; set; } = now;

    public override DateTimeOffset GetUtcNow() => Now;
}
