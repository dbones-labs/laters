namespace Laters.Tests.Telemetry;

using Contexts.Simple;
using Laters.Configuration;
using Laters.Infrastructure.Telemetry;
using Laters.Tests.Infrastructure;
using Machine.Specifications;
using Microsoft.Extensions.DependencyInjection;
using PowerAssert;

/// <summary>
/// the metrics have their own loop: a slow read of the storage never holds back the poll for jobs, and two reads
/// never run at once
/// </summary>
[Tags("correctness")]
[Subject("telemetry")]
class When_a_metrics_scan_is_slow
{
    static DefaultTestServer _testServer = null!;
    static StorageFailures _storage = null!;
    static StorageMetricsRunner _runner = null!;
    static Exception? _jobDidNotRun;

    Establish context = async () =>
    {
        _storage = new StorageFailures { MetricScanTakes = TimeSpan.FromSeconds(8) };
        _testServer = new DefaultTestServer();
        _testServer.OverrideServices(_storage.Apply);
        _testServer.AdditionalOverrideLaters((_, setup) => setup.Configuration.CheckTelemetryInSeconds = LatersConfiguration.MinimumCheckTelemetryInSeconds);
        await _testServer.Setup();

        //the first (slow) scan has started
        await Rig.Wait(() => _storage.MetricScansInFlight == 1);
        await _testServer.InScope(services =>
        {
            _runner = services.GetRequiredService<StorageMetricsRunner>();
            return Task.CompletedTask;
        });
    };

    Because of = async () =>
    {
        //asked for another scan while one is running
        var another = _runner.Scan();
        await another;

        await _testServer.InScope(schedule => schedule.ForLater(new Hello { Name = "while the scan is slow" }));
        _jobDidNotRun = await Rig.TryWait(
            () => _testServer.Monitor.NumberOfCallTicksFor<HelloJobHandler>() == 1,
            TimeSpan.FromSeconds(5));
    };

    It should_process_jobs_while_the_scan_is_running = () =>
        PAssert.IsTrue(() => _jobDidNotRun == null && _storage.MetricScansInFlight == 1);

    It should_not_run_two_scans_at_once = () =>
        PAssert.IsTrue(() => _storage.MostMetricScansInFlight == 1);

    Cleanup after = () => _testServer?.Dispose();
}
