using System.Reflection;
using G54.BLL.Services;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;

namespace G54.UnitTests;

public sealed class PeriodAutoLockBackgroundServiceTests
{
    [Fact]
    public async Task ExecuteAsync_DoesNotSweep_WhenDisabled()
    {
        var (service, evaluations) = Create(new() { ["PeriodAutoLock:Enabled"] = "false" });

        await service.StartAsync(CancellationToken.None);
        await service.StopAsync(CancellationToken.None);

        Assert.Empty(evaluations.Calls);
    }

    [Theory]
    [InlineData("60")]
    [InlineData("0")] // not a usable interval: the default applies instead of a busy loop
    public async Task ExecuteAsync_LocksThenReminds_OnStartup(string minutes)
    {
        var (service, evaluations) = Create(new() { ["PeriodAutoLock:IntervalMinutes"] = minutes });

        await service.StartAsync(CancellationToken.None);
        await evaluations.Reminded.Task.WaitAsync(TimeSpan.FromSeconds(10));
        await service.StopAsync(CancellationToken.None);

        Assert.Equal([nameof(IEvaluationService.LockDuePeriodsAsync), nameof(IEvaluationService.SendPreCloseRemindersAsync)], evaluations.Calls);
    }

    [Fact]
    public async Task SweepAsync_KeepsTheHostHealthy_WhenLockingFails()
    {
        var (service, evaluations) = Create([]);
        evaluations.Fail = true;

        await service.SweepAsync(CancellationToken.None);

        Assert.Equal([nameof(IEvaluationService.LockDuePeriodsAsync)], evaluations.Calls);
    }

    private static (PeriodAutoLockBackgroundService Service, FakeEvaluations Evaluations) Create(Dictionary<string, string?> settings)
    {
        var proxy = DispatchProxy.Create<IEvaluationService, FakeEvaluations>();
        var provider = new ServiceCollection().AddScoped(_ => proxy).BuildServiceProvider();
        return (new PeriodAutoLockBackgroundService(
            provider.GetRequiredService<IServiceScopeFactory>(),
            new ConfigurationBuilder().AddInMemoryCollection(settings).Build(),
            NullLogger<PeriodAutoLockBackgroundService>.Instance), (FakeEvaluations)(object)proxy);
    }

    /// <summary>Answers the two sweep calls with one period id and records them in order.</summary>
    public class FakeEvaluations : DispatchProxy
    {
        public List<string> Calls { get; } = [];

        public TaskCompletionSource Reminded { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public bool Fail { get; set; }

        protected override object? Invoke(MethodInfo? targetMethod, object?[]? args)
        {
            Calls.Add(targetMethod!.Name);
            if (Fail)
            {
                throw new InvalidOperationException("sweep failed");
            }

            if (targetMethod.Name == nameof(IEvaluationService.SendPreCloseRemindersAsync))
            {
                Reminded.TrySetResult();
            }

            return Task.FromResult<IReadOnlyList<Guid>>([Guid.NewGuid()]);
        }
    }
}
