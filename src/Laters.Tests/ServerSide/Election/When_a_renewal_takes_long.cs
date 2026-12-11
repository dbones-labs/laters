namespace Laters.Tests.ServerSide.Election;

using Infrastructure;
using Machine.Specifications;
using PowerAssert;

/// <summary>
/// the leader acts for 80% of its lease counted from BEFORE the renewal was sent: a renewal which took 3.5 seconds (a busy
/// database) has 0.5 seconds of acting left once it has been written, not 4 (the lease was taken by the other nodes
/// from when it started, so counting from the end would let this node act beyond it)
/// </summary>
[Tags("correctness")]
[Subject("election")]
class When_a_renewal_takes_long
{
    static DefaultTestServer _testServer = null!;
    static readonly LeaseStore _store = new();
    static TimeSpan _actedAfterTheRenewal;

    Establish context = async () =>
    {
        _testServer = new DefaultTestServer();
        _testServer.OverrideServices(_store.Apply);
        await _testServer.Setup();
        await Rig.Wait(() => _testServer.Leader.IsLeader);
    };

    Because of = async () =>
    {
        var lastSave = _store.LastLeaderSave;
        _store.StallNextRead(TimeSpan.FromSeconds(3.5));
        await Rig.Wait(() => _store.LastLeaderSave > lastSave, TimeSpan.FromSeconds(15));

        //the renewal has been written; nothing else is (the next check cannot confirm anything)
        _store.Partitioned = true;
        var written = DateTime.UtcNow;
        await Rig.Wait(() => !_testServer.Leader.IsLeader, TimeSpan.FromSeconds(10));
        _actedAfterTheRenewal = DateTime.UtcNow - written;
    };

    It should_act_for_what_is_left_of_the_lease_from_when_the_renewal_started = () =>
        PAssert.IsTrue(() => _actedAfterTheRenewal < TimeSpan.FromSeconds(1.5));

    Cleanup after = () => _testServer?.Dispose();
}
