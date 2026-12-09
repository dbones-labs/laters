namespace Laters.Tests.ServerSide.Election;

using System.Collections.Concurrent;
using ClientProcessing;
using Contexts.Minimal;
using Infrastructure;
using Laters.Configuration;
using Laters.Minimal.Application;
using Machine.Specifications;
using PowerAssert;
using Hello = Contexts.Minimal.Hello;

/// <summary>
/// a leader which cannot confirm its lease (it can still read and dispatch the jobs) must stop leading before the lease can be
/// taken by another server, which takes over: otherwise both poll, and the same job is sent twice
/// </summary>
[Tags("correctness")]
[Subject("election")]
class When_the_leader_cannot_reach_its_lease
{
    static DefaultTestServer _worker = null!;
    static DefaultTestServer _one = null!;
    static DefaultTestServer _two = null!;
    static readonly LeaseStore _oneStore = new();
    static readonly LeaseStore _twoStore = new();

    //(job, who dispatched it, when it arrived)
    static readonly ConcurrentQueue<(string Job, string Leader, DateTime At)> _handled = new();

    static DefaultTestServer _old = null!;
    static DefaultTestServer _new = null!;
    static DateTime _partitionedAt;
    static DateTime _theNewLeaderLedAt;
    static bool _oldStoppedLeading;
    static bool _oneLeaderAgain;
    static int _leaseSeconds;

    Establish context = async () =>
    {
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
        await Task.WhenAll(_one.Setup(), _two.Setup());
        await Rig.Wait(() => _one.Leader.IsLeader != _two.Leader.IsLeader);
    };

    Because of = async () =>
    {
        var oneLeads = _one.Leader.IsLeader;
        _old = oneLeads ? _one : _two;
        _new = oneLeads ? _two : _one;
        var oldStore = oneLeads ? _oneStore : _twoStore;
        var settings = (LatersConfiguration)null!;
        await _old.InScope(services =>
        {
            settings = (LatersConfiguration)services.GetService(typeof(LatersConfiguration))!;
            return Task.CompletedTask;
        });
        _leaseSeconds = settings.LeaderTimeToLiveInSeconds;

        //a job every 200 ms, for the whole time
        using var stop = new CancellationTokenSource();
        var producer = Task.Run(async () =>
        {
            while (!stop.IsCancellationRequested)
            {
                await _worker.InScope(schedule => schedule.ForLater(new Hello { Name = "dave" }));
                await Task.Delay(200);
            }
        });

        await Rig.Wait(() => _handled.Count(x => x.Leader == _old.Leader.ServerId) >= 3);

        _partitionedAt = DateTime.UtcNow;
        oldStore.Partitioned = true;

        //the other server takes the lease over, and dispatches
        await Rig.Wait(() => _new.Leader.IsLeader, TimeSpan.FromSeconds(30));
        await Rig.Wait(() => _handled.Any(x => x.Leader == _new.Leader.ServerId), TimeSpan.FromSeconds(30));
        _theNewLeaderLedAt = _handled.Where(x => x.Leader == _new.Leader.ServerId).Min(x => x.At);
        _oldStoppedLeading = !_old.Leader.IsLeader;

        //the partition is over: the old leader is a standby, there is one leader
        oldStore.Partitioned = false;
        await Task.Delay(TimeSpan.FromSeconds(4));
        _oneLeaderAgain = _one.Leader.IsLeader != _two.Leader.IsLeader && _new.Leader.IsLeader;

        stop.Cancel();
        await producer;
        await Task.Delay(1000);
    };

    It should_stop_leading = () =>
        PAssert.IsTrue(() => _oldStoppedLeading);

    It should_not_dispatch_once_the_lease_can_be_taken = () =>
        PAssert.IsTrue(() =>
            _handled.Where(x => x.Leader == _old.Leader.ServerId).All(x => x.At < _partitionedAt.AddSeconds(_leaseSeconds)));

    It should_not_dispatch_after_the_new_leader_did = () =>
        PAssert.IsTrue(() =>
            _handled.Where(x => x.Leader == _old.Leader.ServerId).All(x => x.At < _theNewLeaderLedAt));

    It should_let_the_other_server_take_over = () =>
        PAssert.IsTrue(() => _handled.Count(x => x.Leader == _new.Leader.ServerId) >= 3);

    It should_not_send_a_job_twice = () =>
        PAssert.IsTrue(() => _handled.Select(x => x.Job).Distinct().Count() == _handled.Count);

    It should_have_one_leader_when_the_partition_is_over = () =>
        PAssert.IsTrue(() => _oneLeaderAgain);

    Cleanup after = () =>
    {
        _one?.Dispose();
        _two?.Dispose();
        _worker?.Dispose();
    };
}
