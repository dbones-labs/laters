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
/// CHARACTERISATION of what Laters does today (a known limit, see "A job which is running when the lease moves" in the notes
/// of the change and the design of the dispatch claim): a job which a worker is still running when the lease moves to another
/// node (a deploy which stops the leader, a partition) is sent again by the new leader, because the job stays in the storage
/// until the handler has finished and Laters keeps no mark on a job which was sent. The job runs twice, at the same time.
/// <br />This spec pins that, so the change which fixes it (a claim on each dispatched job) makes it fail and has to change the
/// numbers here: with a claim the handler runs once, and only a worker which crashed lets it run twice.
/// </summary>
[Tags("characterisation")]
[Subject("election")]
class When_a_job_is_running_while_the_lease_moves
{
    static DefaultTestServer _worker = null!;
    static DefaultTestServer _one = null!;
    static DefaultTestServer _two = null!;
    static readonly ConcurrentQueue<(string Job, string Leader, DateTime Start, DateTime? End)> _runs = new();
    static readonly ConcurrentDictionary<string, DateTime> _ended = new();
    static string _leaderWhichStopped = null!;
    static string _leaderWhichTookOver = null!;

    Establish context = async () =>
    {
        _worker = new DefaultTestServer(role: Roles.Worker);
        _worker.MinimalApi(app =>
        {
            app.MapHandler<Hello>(async (JobContext<Hello> ctx) =>
            {
                var start = DateTime.UtcNow;
                _runs.Enqueue((ctx.JobId, ctx.ServerRequested!.LeaderId, start, null));
                await Task.Delay(TimeSpan.FromSeconds(6));
                _ended[ctx.JobId + start.Ticks] = DateTime.UtcNow;
            });
        });
        await _worker.Setup();

        var port = _worker.Port;
        DefaultTestServer Leader()
        {
            var server = new DefaultTestServer(role: Roles.Leader, data: TestData.Keep);
            server.AdditionalOverrideLaters((_, setup) => setup.Configuration.WorkerEndpoint = $"http://localhost:{port}/");
            return server;
        }

        _one = Leader();
        _two = Leader();
        await Task.WhenAll(_one.Setup(), _two.Setup());
        await Rig.Wait(() => _one.Leader.IsLeader != _two.Leader.IsLeader);
    };

    Because of = async () =>
    {
        var leading = _one.Leader.IsLeader ? _one : _two;
        var standby = leading == _one ? _two : _one;
        _leaderWhichStopped = leading.Leader.ServerId;
        _leaderWhichTookOver = standby.Leader.ServerId;

        await _worker.InScope(schedule => schedule.ForLater(new Hello { Name = "slow" }));
        await Rig.Wait(() => _runs.Count == 1, TimeSpan.FromSeconds(15));

        //a deploy: the leader is stopped (it gives the lease up) while the job is running
        await leading.Stop();
        await Rig.Wait(() => standby.Leader.IsLeader, TimeSpan.FromSeconds(15));

        //the new leader finds the job in the storage, where it is until its handler has finished
        await Rig.TryWait(() => _runs.Count >= 2, TimeSpan.FromSeconds(10));
        await Rig.TryWait(() => _ended.Count >= 2, TimeSpan.FromSeconds(15));
    };

    It should_run_the_job_twice = () =>
        PAssert.IsTrue(() => _runs.Count == 2 && _runs.Select(x => x.Job).Distinct().Count() == 1);

    It should_send_the_second_run_from_the_node_which_took_over = () =>
        PAssert.IsTrue(() => _runs.OrderBy(x => x.Start).First().Leader == _leaderWhichStopped && _runs.OrderBy(x => x.Start).Last().Leader == _leaderWhichTookOver);

    It should_run_the_two_at_the_same_time = () =>
        PAssert.IsTrue(() => _runs.Max(x => x.Start) < _runs.Min(x => x.Start).AddSeconds(6));

    Cleanup after = () =>
    {
        _one?.Dispose();
        _two?.Dispose();
        _worker?.Dispose();
    };
}
