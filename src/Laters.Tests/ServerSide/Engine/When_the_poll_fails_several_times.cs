namespace Laters.Tests.ServerSide.Engine;

using Contexts.Simple;
using Laters.Tests.Infrastructure;
using Machine.Specifications;
using PowerAssert;

/// <summary>
/// the database is down for a few polls in a row, then comes back: the leader backs off between the failures
/// (it does not hammer a database which is down) and carries on once it is back.
/// </summary>
[Tags("correctness")]
[Subject("leader")]
class When_the_poll_fails_several_times
{
    static DefaultTestServer _testServer = null!;
    static StorageFailures _failures = null!;
    static DateTime _firstFailure;
    static DateTime _lastFailure;

    Establish context = async () =>
    {
        _failures = new StorageFailures();
        _testServer = new DefaultTestServer();
        _testServer.OverrideServices(_failures.Apply);
        await _testServer.Setup();

        await _testServer.InScope(schedule => { schedule.ForLater(new Hello { Name = "warm up" }); });
        await Rig.Wait(() => _testServer.Monitor.NumberOfCallTicksFor<HelloJobHandler>() == 1);
    };

    Because of = async () =>
    {
        _failures.FailPolls(3);
        await Rig.Wait(() => _failures.PollsFailed >= 1);
        _firstFailure = DateTime.UtcNow;
        await _testServer.InScope(schedule => { schedule.ForLater(new Hello { Name = "while the database is down" }); });

        await Rig.Wait(() => _failures.PollsFailed == 3, TimeSpan.FromSeconds(30));
        _lastFailure = DateTime.UtcNow;
        await Rig.TryWait(() => _testServer.Monitor.NumberOfCallTicksFor<HelloJobHandler>() == 2, TimeSpan.FromSeconds(30));
    };

    It should_have_hit_all_the_failures = () =>
        PAssert.IsTrue(() => _failures.PollsFailed == 3);

    // the failures are 1 s (the back off) + 2 s apart, a poll every second would have failed them within 2 s
    It should_back_off_between_the_failures = () =>
        PAssert.IsTrue(() => _lastFailure - _firstFailure >= TimeSpan.FromSeconds(2.5));

    It should_process_the_job_scheduled_while_it_was_down = () =>
        PAssert.IsTrue(() => _testServer.Monitor.NumberOfCallTicksFor<HelloJobHandler>() == 2);

    It should_poll_again_after_the_last_failure = () =>
        PAssert.IsTrue(() => _failures.PollsAfterTheLastFailure >= 1);

    It should_dispose_the_session_of_every_failed_poll = () =>
        PAssert.IsTrue(() => _failures.SessionsWhichFailedAndWereDisposed == 3);

    Cleanup after = () => _testServer?.Dispose();
}
