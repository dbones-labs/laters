namespace Laters.Tests.ServerSide.Election;

using System.Collections.Concurrent;
using ClientProcessing;
using Infrastructure;
using Laters.Configuration;
using Laters.Minimal.Application;
using Machine.Specifications;
using PowerAssert;
using Hello = Contexts.Minimal.Hello;

/// <summary>
/// the time of the lease is the time of the database: a node whose clock is ahead of the leader's (or behind, or stepped by
/// 30 seconds) must not take the lease of a healthy leader, and when the leader really is cut off from its lease the takeover
/// must not overlap with it, at any skew. (With each node judging the lease on its own clock, a standby 5 seconds ahead took a
/// healthy leader's lease, both acted for 3 seconds and 11 jobs were handled twice.)
/// </summary>
[Tags("correctness")]
[Subject("election")]
class When_node_clocks_are_skewed
{
    record Row(double Skew, bool Partitioned, double BothMs, bool StandbyLed, bool StandbyLedBeforeTheLease, int JobsTwice,
        int OldDispatchesAfterTheNewLeaderDid);

    static DefaultTestServer _worker = null!;
    static DefaultTestServer _one = null!;
    static DefaultTestServer _two = null!;
    static readonly LeaseStore _oneStore = new();
    static readonly LeaseStore _twoStore = new();
    static LeaderSampler _sampler = null!;
    static readonly ConcurrentQueue<(string Job, string Leader, DateTime At)> _handled = new();
    static readonly List<Row> _rows = new();

    Establish context = async () =>
    {
        NodeClock.Install();

        _worker = new DefaultTestServer(role: Roles.Worker);
        _worker.MinimalApi(app =>
        {
            app.MapHandler<Hello>((JobContext<Hello> ctx) =>
            {
                _handled.Enqueue((ctx.JobId, ctx.ServerRequested!.LeaderId, DateTime.UtcNow));
                return Task.CompletedTask;
            });
        });
        await _worker.Setup();

        var port = _worker.Port;
        DefaultTestServer Leader(LeaseStore store)
        {
            var server = new DefaultTestServer(role: Roles.Leader, data: TestData.Keep);
            server.OverrideServices(store.Apply);
            server.AdditionalOverrideLaters((_, setup) => setup.Configuration.WorkerEndpoint = $"http://localhost:{port}/");
            return server;
        }

        _one = Leader(_oneStore);
        _two = Leader(_twoStore);
        await NodeClock.Run("one", () => _one.Setup());
        await NodeClock.Run("two", () => _two.Setup());
        await Rig.Wait(() => _one.Leader.IsLeader != _two.Leader.IsLeader);
        _sampler = new LeaderSampler(() => _one.Leader.IsLeader, () => _two.Leader.IsLeader);
    };

    //the standby's clock is set to the skew, the leader's stays right
    static async Task Scenario(double skew, bool partitioned)
    {
        NodeClock.Skew("one", 0);
        NodeClock.Skew("two", 0);
        await Rig.Wait(() => _one.Leader.IsLeader != _two.Leader.IsLeader, TimeSpan.FromSeconds(30));
        await Task.Delay(TimeSpan.FromSeconds(2));

        var oneLeads = _one.Leader.IsLeader;
        var old = oneLeads ? _one : _two;
        var standby = oneLeads ? _two : _one;
        var oldStore = oneLeads ? _oneStore : _twoStore;
        var standbyIndex = oneLeads ? 1 : 0;
        NodeClock.Skew(oneLeads ? "two" : "one", skew);

        var from = DateTime.UtcNow;
        DateTime? theLeaseCanBeTaken = null;
        DateTime partitionedAt = from;
        if (partitioned)
        {
            //(just after a renewal, as the worst case for a standby which is ahead is the least time since it)
            await Task.Delay(TimeSpan.FromMilliseconds(300));
            oldStore.Partitioned = true;
            partitionedAt = DateTime.UtcNow;
            //(a check which was past its read of the leader record may still write it)
            await Task.Delay(TimeSpan.FromMilliseconds(300));
            theLeaseCanBeTaken = oldStore.LastLeaderSave.AddSeconds(5);
            await Task.Delay(TimeSpan.FromSeconds(7.2));
            oldStore.Partitioned = false;
            await Task.Delay(TimeSpan.FromSeconds(2));
        }
        else
        {
            await Task.Delay(TimeSpan.FromSeconds(6));
        }

        var to = DateTime.UtcNow;
        var standbyLed = _sampler.Led(standbyIndex, from, to);
        var firstOfTheStandby = _handled.Where(x => x.Leader == standby.Leader.ServerId && x.At >= from).Select(x => (DateTime?)x.At).Min();
        var standbyLedEarly = theLeaseCanBeTaken is { } can && _sampler.Led(standbyIndex, from, can.AddSeconds(-0.3));
        var oldAfter = firstOfTheStandby is { } first ? _handled.Count(x => x.Leader == old.Leader.ServerId && x.At > first) : 0;
        var twice = _handled.Where(x => x.At >= from && x.At <= to).GroupBy(x => x.Job).Count(g => g.Count() > 1);

        _rows.Add(new Row(skew, partitioned, _sampler.MillisecondsWithMoreThanOneLeader(from, to), standbyLed,
            !partitioned && standbyLed || standbyLedEarly, twice, oldAfter));

        NodeClock.Skew("one", 0);
        NodeClock.Skew("two", 0);
    }

    Because of = async () =>
    {
        //a job every 50 ms, for the whole time
        using var stop = new CancellationTokenSource();
        var producer = Task.Run(async () =>
        {
            while (!stop.IsCancellationRequested)
            {
                await _worker.InScope(schedule => schedule.ForLater(new Hello { Name = "dave" }));
                await Task.Delay(50);
            }
        });

        foreach (var skew in new[] { 1.5, 3, 5, 30, -30 })
        {
            await Scenario(skew, partitioned: false);
            await Scenario(skew, partitioned: true);
        }

        stop.Cancel();
        await producer;
        await Task.Delay(1000);
    };

    It should_have_run_every_scenario = () =>
        PAssert.IsTrue(() => _rows.Count == 10);

    It should_never_have_two_leaders = () =>
        PAssert.IsTrue(() => _rows.All(x => x.BothMs == 0));

    It should_not_take_the_lease_of_a_healthy_leader = () =>
        PAssert.IsTrue(() => _rows.Where(x => !x.Partitioned).All(x => !x.StandbyLed));

    It should_not_take_the_lease_before_it_can_be_taken = () =>
        PAssert.IsTrue(() => _rows.Where(x => x.Partitioned).All(x => !x.StandbyLedBeforeTheLease));

    It should_take_over_when_the_leader_is_cut_off = () =>
        PAssert.IsTrue(() => _rows.Where(x => x.Partitioned).All(x => x.StandbyLed));

    It should_not_dispatch_from_the_old_leader_once_the_new_one_did = () =>
        PAssert.IsTrue(() => _rows.All(x => x.OldDispatchesAfterTheNewLeaderDid == 0));

    It should_not_send_a_job_twice = () =>
        PAssert.IsTrue(() => _rows.All(x => x.JobsTwice == 0));

    Cleanup after = () =>
    {
        _sampler?.Dispose();
        _one?.Dispose();
        _two?.Dispose();
        _worker?.Dispose();
    };
}
