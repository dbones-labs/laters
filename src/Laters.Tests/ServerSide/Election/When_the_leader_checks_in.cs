namespace Laters.Tests.ServerSide.Election;

using Infrastructure;
using Machine.Specifications;
using PowerAssert;

/// <summary>
/// the leader writes its lease on every check, not only when it is about to run out: a lease which is renewed late is a lease
/// which a slow renewal lets lapse (the check is 1 second, the lease 5)
/// </summary>
[Tags("correctness")]
[Subject("election")]
class When_the_leader_checks_in
{
    static DefaultTestServer _testServer = null!;
    static readonly LeaseStore _store = new();
    static int _writes;

    Establish context = async () =>
    {
        _testServer = new DefaultTestServer();
        _testServer.OverrideServices(_store.Apply);
        await _testServer.Setup();
        await Rig.Wait(() => _testServer.Leader.IsLeader);
    };

    Because of = async () =>
    {
        var before = _store.LeaderSaves;
        await Task.Delay(TimeSpan.FromSeconds(8));
        _writes = _store.LeaderSaves - before;
    };

    It should_renew_the_lease_at_every_check = () =>
        PAssert.IsTrue(() => _writes >= 6 && _writes <= 10);

    Cleanup after = () => _testServer?.Dispose();
}
