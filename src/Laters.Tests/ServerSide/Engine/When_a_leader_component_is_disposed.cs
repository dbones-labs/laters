namespace Laters.Tests.ServerSide.Engine;

using Laters.Configuration;
using Laters.Infrastructure.Telemetry;
using Laters.Models;
using Laters.ServerProcessing;
using Laters.Tests.Infrastructure;
using Machine.Specifications;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using PowerAssert;

/// <summary>
/// the loops of the cron and the metrics components stop when the component is disposed (the host is disposed),
/// a loop which now outlives its host would fail on the disposed container, and be logged, again and again
/// </summary>
[Tags("correctness")]
[Subject("leader")]
class When_a_leader_component_is_disposed
{
    static CountingCron _cron = null!;
    static StorageMetricsRunner _metrics = null!;
    static ServiceProvider _provider = null!;
    static StorageFailures _failures = null!;
    static int _cronCallsAtDispose;
    static int _cronCallsLater;
    static int _metricScansAtDispose;
    static int _metricScansLater;

    Because of = async () =>
    {
        var configuration = new LatersConfiguration { CheckDatabaseInSeconds = 1, CheckTelemetryInSeconds = 1 };
        var leader = new LeaderContext();
        leader.Leader = new Leader { Id = "leader", ServerId = leader.ServerId };

        _failures = new StorageFailures();
        _provider = new ServiceCollection()
            .AddScoped<Laters.Data.ITelemetrySession>(_ => new FlakyTelemetrySession(_failures))
            .BuildServiceProvider();

        _cron = new CountingCron(leader, _provider, configuration);
        _metrics = new StorageMetricsRunner(_provider, configuration, leader, NullLogger<StorageMetricsRunner>.Instance);
        _cron.Initialize(CancellationToken.None);
        _metrics.Initialize(CancellationToken.None);

        await Rig.Wait(() => _cron.Calls >= 2 && _failures.MetricScans >= 2);
        _cronCallsAtDispose = _cron.Calls;
        _metricScansAtDispose = _failures.MetricScans;

        (_cron as IDisposable)?.Dispose();
        (_metrics as IDisposable)?.Dispose();
        await Task.Delay(TimeSpan.FromSeconds(3)); // a loop which is still going would have called 2 or 3 times more

        _cronCallsLater = _cron.Calls;
        _metricScansLater = _failures.MetricScans;
    };

    It should_stop_the_cron_loop = () =>
        PAssert.IsTrue(() => _cronCallsLater <= _cronCallsAtDispose + 1);

    It should_stop_the_metrics_loop = () =>
        PAssert.IsTrue(() => _metricScansLater <= _metricScansAtDispose + 1);

    Cleanup after = () => _provider.Dispose();

    class CountingCron : EnsureJobInstancesForCron
    {
        int _calls;

        public CountingCron(LeaderContext leader, IServiceProvider provider, LatersConfiguration configuration)
            : base(leader, provider, configuration, NullLogger<EnsureJobInstancesForCron>.Instance)
        {
        }

        public int Calls => Volatile.Read(ref _calls);

        protected override Task EnsureJobInstances(CancellationToken cancellationToken = default)
        {
            Interlocked.Increment(ref _calls);
            return Task.CompletedTask;
        }
    }
}
