namespace Laters.Tests.ServerSide.Engine;

using Laters.Tests.Infrastructure;
using Machine.Specifications;
using PowerAssert;

/// <summary>
/// the leader's loop which makes sure every cron has a job: one failed query must not end it for good
/// </summary>
[Tags("correctness")]
[Subject("leader")]
class When_the_cron_scan_fails
{
    static DefaultTestServer _testServer = null!;
    static StorageFailures _failures = null!;

    Establish context = async () =>
    {
        _failures = new StorageFailures();
        _testServer = new DefaultTestServer();
        _testServer.OverrideServices(_failures.Apply);
        await _testServer.Setup();
        await Rig.Wait(() => _failures.CronScans >= 2);
    };

    Because of = async () =>
    {
        _failures.FailCronScans(1);
        await Rig.Wait(() => _failures.CronScansFailed == 1);
        await Rig.TryWait(() => _failures.CronScansAfterTheLastFailure >= 3, TimeSpan.FromSeconds(20));
    };

    It should_scan_again = () =>
        PAssert.IsTrue(() => _failures.CronScansAfterTheLastFailure >= 3);

    Cleanup after = () => _testServer?.Dispose();
}
