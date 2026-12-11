namespace Laters.Tests.ServerSide.Engine;

using Contexts.Simple;
using Laters.Tests.Infrastructure;
using Machine.Specifications;
using PowerAssert;

/// <summary>
/// one failed query for the jobs to process (a failover, 53300 too many clients ...) must not stop the leader
/// from processing jobs: it is logged, the leader backs off and polls again.
/// </summary>
[Tags("correctness")]
[Subject("leader")]
class When_the_poll_fails_once
{
    static DefaultTestServer _testServer = null!;
    static StorageFailures _failures = null!;

    Establish context = async () =>
    {
        _failures = new StorageFailures();
        _testServer = new DefaultTestServer();
        _testServer.OverrideServices(_failures.Apply);
        await _testServer.Setup();

        // the leader is up and polling
        await _testServer.InScope(schedule => { schedule.ForLater(new Hello { Name = "warm up" }); });
        await Rig.Wait(() => _testServer.Monitor.NumberOfCallTicksFor<HelloJobHandler>() == 1);
    };

    Because of = async () =>
    {
        _failures.FailPolls(1);
        await Rig.Wait(() => _failures.PollsFailed == 1);

        await _testServer.InScope(schedule => { schedule.ForLater(new Hello { Name = "after the failed poll" }); });
        await Rig.TryWait(() => _testServer.Monitor.NumberOfCallTicksFor<HelloJobHandler>() == 2, TimeSpan.FromSeconds(20));
        await Rig.TryWait(() => _failures.PollsAfterTheLastFailure >= 3, TimeSpan.FromSeconds(10));
    };

    It should_poll_again = () =>
        PAssert.IsTrue(() => _failures.PollsAfterTheLastFailure >= 3);

    It should_process_a_job_scheduled_after_the_failed_poll = () =>
        PAssert.IsTrue(() => _testServer.Monitor.NumberOfCallTicksFor<HelloJobHandler>() == 2);

    Cleanup after = () => _testServer?.Dispose();
}
