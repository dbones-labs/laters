namespace Laters.Tests.ServerSide.Engine;

using Contexts.Simple;
using Laters.Models;
using Laters.Tests.Infrastructure;
using Machine.Specifications;
using Marten;
using Microsoft.Extensions.DependencyInjection;
using PowerAssert;

/// <summary>
/// stopping the host stops the loops of the leader (they stopped only when the container was disposed, which a host does after it
/// has stopped): the leader gives its lease up and does not poll, send jobs or create jobs any more
/// </summary>
[Tags("correctness")]
[Subject("leader")]
class When_the_host_is_stopped
{
    static DefaultTestServer _testServer = null!;
    static StorageFailures _storage = null!;
    static int _pollsAtStop;
    static int _pollsLater;
    static int _leaderRecords;

    Establish context = async () =>
    {
        _storage = new StorageFailures();
        _testServer = new DefaultTestServer();
        _testServer.OverrideServices(_storage.Apply);
        await _testServer.Setup();
        await Rig.Wait(() => _testServer.Leader.IsLeader && _storage.Polls >= 2);
    };

    Because of = async () =>
    {
        await _testServer.Stop();
        await Task.Delay(500); //a call which was running
        _pollsAtStop = _storage.Polls;

        //the container is still there, as it is for a host which has stopped and is about to be disposed
        await _testServer.InScope(schedule => schedule.ForLater(new Hello { Name = "after the stop" }));
        await Task.Delay(TimeSpan.FromSeconds(4));
        _pollsLater = _storage.Polls;

        await _testServer.InScope(async services =>
        {
            await using var session = services.GetRequiredService<IDocumentStore>().QuerySession();
            _leaderRecords = await session.Query<Leader>().CountAsync();
        });
    };

    It should_stop_polling = () =>
        PAssert.IsTrue(() => _pollsLater == _pollsAtStop);

    It should_not_process_a_job = () =>
        PAssert.IsTrue(() => _testServer.Monitor.NumberOfCallTicksFor<HelloJobHandler>() == 0);

    It should_stop_leading = () =>
        PAssert.IsTrue(() => !_testServer.Leader.IsLeader);

    It should_give_the_lease_up = () =>
        PAssert.IsTrue(() => _leaderRecords == 0);

    Cleanup after = () => _testServer?.Dispose();
}
