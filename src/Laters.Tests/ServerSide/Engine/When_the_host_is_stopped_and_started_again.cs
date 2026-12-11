namespace Laters.Tests.ServerSide.Engine;

using Contexts.Simple;
using Laters.Background;
using Laters.Infrastructure;
using Laters.ServerProcessing.Windows;
using Machine.Specifications;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using PowerAssert;
using Laters.Tests.Infrastructure;

/// <summary>
/// stopping the host stops the clean up of the windows of the throttle, with the other loops (it was the one thing a stop left
/// running), and starting it again works
/// </summary>
[Tags("correctness")]
[Subject("leader")]
class When_the_host_is_stopped_and_started_again
{
    static DefaultTestServer _testServer = null!;
    static DefaultHostedService _hosted = null!;
    static CountingTumbler _tumbler = null!;
    static bool _processedAfterTheRestart;
    static StorageFailures _storage = null!;
    static int _pollsBefore;
    static int _pollsAfter;

    class CountingTumbler : ITumbler
    {
        readonly ITumbler _inner;
        public int Initialized;
        public int Stopped;

        public CountingTumbler(ITumbler inner) => _inner = inner;

        public void Initialize(CancellationToken cancellationToken)
        {
            Interlocked.Increment(ref Initialized);
            _inner.Initialize(cancellationToken);
        }

        public void Stop()
        {
            Interlocked.Increment(ref Stopped);
            _inner.Stop();
        }

        public bool AreWeOkToProcessThisWindow(string windowName) => _inner.AreWeOkToProcessThisWindow(windowName);

        [Obsolete("not used", true)]
        public List<string> GetWindowsWhichAreWithinLimits() => throw new NotSupportedException();

        public List<string> GetWindowsWhichHaveReachedTheirLimits() => _inner.GetWindowsWhichHaveReachedTheirLimits();

        public void RecordJobQueue(string rateName) => _inner.RecordJobQueue(rateName);
    }

    Establish context = async () =>
    {
        _storage = new StorageFailures();
        _testServer = new DefaultTestServer();
        _testServer.OverrideServices(services =>
        {
            _storage.Apply(services);
            services.AddSingleton<DefaultTumbler>();
            services.AddSingleton<ITumbler>(sp => _tumbler = new CountingTumbler(sp.GetRequiredService<DefaultTumbler>()));
        });
        await _testServer.Setup();
        await Rig.Wait(() => _testServer.Leader.IsLeader);
        await _testServer.InScope(services =>
        {
            _hosted = services.GetServices<IHostedService>().OfType<DefaultHostedService>().Single();
            return Task.CompletedTask;
        });
    };

    Because of = async () =>
    {
        //the polls in 4 seconds (one a second)
        var before = _storage.Polls;
        await Task.Delay(TimeSpan.FromSeconds(4));
        _pollsBefore = _storage.Polls - before;

        await _hosted.StopAsync(CancellationToken.None);
        await _hosted.StartAsync(CancellationToken.None);
        await Rig.Wait(() => _testServer.Leader.IsLeader, TimeSpan.FromSeconds(15));

        //(a loop which was not stopped is still there, and the one which was started is a second one)
        before = _storage.Polls;
        await Task.Delay(TimeSpan.FromSeconds(4));
        _pollsAfter = _storage.Polls - before;

        await _testServer.InScope(schedule => schedule.ForLater(new Hello { Name = "after the restart" }));
        _processedAfterTheRestart = await Rig.TryWait(() => _testServer.Monitor.NumberOfCallTicksFor<HelloJobHandler>() == 1, TimeSpan.FromSeconds(15)) == null;
    };

    It should_stop_the_tumbler_once = () =>
        PAssert.IsTrue(() => _tumbler.Stopped == 1);

    It should_start_it_again = () =>
        PAssert.IsTrue(() => _tumbler.Initialized == 2);

    It should_poll_as_often_after_the_restart_as_before = () =>
        PAssert.IsTrue(() => _pollsBefore >= 2 && _pollsAfter <= _pollsBefore + 2);

    It should_process_jobs_after_the_restart = () =>
        PAssert.IsTrue(() => _processedAfterTheRestart);

    Cleanup after = () => _testServer?.Dispose();
}
