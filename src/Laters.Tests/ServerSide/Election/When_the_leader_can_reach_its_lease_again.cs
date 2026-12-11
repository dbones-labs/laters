namespace Laters.Tests.ServerSide.Election;

using Contexts.Simple;
using Infrastructure;
using Machine.Specifications;
using PowerAssert;

/// <summary>
/// a leader which cannot confirm its lease stops leading and dispatching, and leads again through the normal election when the
/// storage is back (nobody else took the lease): nothing is stuck
/// </summary>
[Tags("correctness")]
[Subject("election")]
class When_the_leader_can_reach_its_lease_again
{
    static DefaultTestServer _testServer = null!;
    static readonly LeaseStore _store = new();
    static bool _steppedDown;
    static int _processedWhileSteppedDown;
    static bool _leadsAgain;

    Establish context = async () =>
    {
        _testServer = new DefaultTestServer();
        _testServer.OverrideServices(_store.Apply);
        await _testServer.Setup();
        await Rig.Wait(() => _testServer.Leader.IsLeader);
    };

    Because of = async () =>
    {
        _store.Partitioned = true;

        //it steps down on its own, before the lease (5 seconds) has run out
        _steppedDown = await Rig.TryWait(() => !_testServer.Leader.IsLeader, TimeSpan.FromSeconds(10)) == null;

        await _testServer.InScope(schedule => schedule.ForLater(new Hello { Name = "while the lease is out of reach" }));
        await Task.Delay(TimeSpan.FromSeconds(3));
        _processedWhileSteppedDown = _testServer.Monitor.NumberOfCallTicksFor<HelloJobHandler>();

        _store.Partitioned = false;
        _leadsAgain = await Rig.TryWait(() => _testServer.Leader.IsLeader, TimeSpan.FromSeconds(10)) == null;
        await Rig.TryWait(() => _testServer.Monitor.NumberOfCallTicksFor<HelloJobHandler>() == 1, TimeSpan.FromSeconds(10));
    };

    It should_step_down = () =>
        PAssert.IsTrue(() => _steppedDown);

    It should_not_process_jobs_while_it_cannot_confirm_its_lease = () =>
        PAssert.IsTrue(() => _processedWhileSteppedDown == 0);

    It should_lead_again_when_the_storage_is_back = () =>
        PAssert.IsTrue(() => _leadsAgain);

    It should_process_the_job_which_waited = () =>
        PAssert.IsTrue(() => _testServer.Monitor.NumberOfCallTicksFor<HelloJobHandler>() == 1);

    Cleanup after = () => _testServer?.Dispose();
}
