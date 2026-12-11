namespace Laters.Tests.ServerSide.Engine;

using Laters.Configuration;
using Laters.Tests.Infrastructure;
using Machine.Specifications;
using PowerAssert;

/// <summary>
/// the leader's loop which reads the metrics from the storage: one failed query must not end it for good
/// </summary>
[Tags("correctness")]
[Subject("leader")]
class When_the_metrics_scan_fails
{
    static DefaultTestServer _testServer = null!;
    static StorageFailures _failures = null!;

    Establish context = async () =>
    {
        _failures = new StorageFailures();
        _testServer = new DefaultTestServer();
        _testServer.OverrideServices(_failures.Apply);
        _testServer.AdditionalOverrideLaters((_, setup) => setup.Configuration.CheckTelemetryInSeconds = LatersConfiguration.MinimumCheckTelemetryInSeconds);
        await _testServer.Setup();
        await Rig.Wait(() => _failures.MetricScans >= 1);
    };

    Because of = async () =>
    {
        _failures.FailMetricScans(1);
        await Rig.Wait(() => _failures.MetricScansFailed == 1);
        await Rig.TryWait(() => _failures.MetricScansAfterTheLastFailure >= 1, TimeSpan.FromSeconds(30));
    };

    It should_scan_again = () =>
        PAssert.IsTrue(() => _failures.MetricScansAfterTheLastFailure >= 1);

    Cleanup after = () => _testServer?.Dispose();
}
