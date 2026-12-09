namespace Laters.Tests.Telemetry;

using Laters.Infrastructure.Telemetry;
using Laters.Tests.Infrastructure;
using Machine.Specifications;
using Microsoft.Extensions.DependencyInjection;
using PowerAssert;

/// <summary>
/// the leader does not read the job table for the gauges when they are turned off
/// </summary>
[Tags("correctness")]
[Subject("telemetry")]
class When_the_storage_metrics_are_turned_off
{
    static DefaultTestServer _testServer = null!;
    static StorageFailures _storage = null!;
    static StorageMetricsRunner _runner = null!;

    Establish context = async () =>
    {
        _storage = new StorageFailures();
        _testServer = new DefaultTestServer();
        _testServer.OverrideServices(_storage.Apply);
        _testServer.AdditionalOverrideLaters((_, setup) => setup.Configuration.EnableStorageMetrics = false);
        await _testServer.Setup();
        await Rig.Wait(() => _testServer.Leader.IsLeader);
    };

    Because of = async () =>
    {
        //more than enough time for the first scan, which is run at once when it is on
        await Task.Delay(TimeSpan.FromSeconds(4));
        await _testServer.InScope(services =>
        {
            _runner = services.GetRequiredService<StorageMetricsRunner>();
            return Task.CompletedTask;
        });
        await _runner.Scan(); //even when asked
    };

    It should_not_read_the_storage = () =>
        PAssert.IsTrue(() => _storage.MetricScans == 0);

    It should_report_nothing = () =>
        PAssert.IsTrue(() => _runner.Ready.Count == 0 && _runner.Scheduled.Count == 0 && _runner.Deadlettered.Count == 0);

    Cleanup after = () => _testServer?.Dispose();
}
