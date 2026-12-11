namespace Laters.Tests.ServerSide.Engine;

using Contexts.Failing;
using Contexts.Simple;
using Laters.ServerProcessing.Engine;
using Laters.Tests.Infrastructure;
using Machine.Specifications;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using PowerAssert;

/// <summary>
/// with the in process client the leader runs the jobs itself. A job which fails again and again must not be seen by the
/// poll loop as a failed poll: it raised the back off of the loop (up to 30 s between polls) while the database was
/// healthy, and the jobs behind it in the batch waited.
/// </summary>
[Tags("correctness")]
[Subject("leader")]
class When_a_job_keeps_failing_with_the_in_process_client
{
    static DefaultTestServer _testServer = null!;
    static CapturingLogger<JobWorkerQueue> _pollLog = null!;
    static StorageFailures _storage = null!;
    static int _pollsBefore;
    static int _pollsAfter;
    static TimeSpan _window;

    Establish context = async () =>
    {
        _pollLog = new CapturingLogger<JobWorkerQueue>();
        _storage = new StorageFailures();
        _testServer = new DefaultTestServer();
        _testServer.SetInProcessClient();
        _testServer.OverrideServices(services =>
        {
            services.AddHttpClient();
            _storage.Apply(services);
            services.AddSingleton<ILogger<JobWorkerQueue>>(_pollLog);
        });
        //the failing job is due again a second after each failure, every poll finds it
        _testServer.AdditionalOverrideLaters((_, setup) =>
        {
            setup.Configuration.Retry.InitialDelayInSeconds = 1;
            setup.Configuration.Retry.MaxDelayInSeconds = 1;
            setup.Configuration.Retry.JitterFactor = 0;
            setup.Configuration.Retry.MinDelayInSeconds = 1;
        });
        await _testServer.Setup();
    };

    Because of = async () =>
    {
        //a failing job first (the oldest is fetched first), good jobs behind it in the same batch
        await _testServer.InScope(schedule =>
        {
            schedule.ForLater(
                new AlwaysFail { Name = "dave" },
                DateTime.UtcNow.AddSeconds(-30),
                new OnceOptions { Delivery = new QualityDelivery { MaxRetries = 100 } });
            for (var i = 0; i < 3; i++) schedule.ForLater(new Hello { Name = $"behind the failure {i}" });
        });

        await Rig.Wait(() => _testServer.Monitor.NumberOfCallTicksFor<AlwaysFailJobHandler>() >= 1);

        //the failing job keeps coming back, for a while
        _pollsBefore = _storage.Polls;
        var started = DateTime.UtcNow;
        await Rig.Wait(() => _testServer.Monitor.NumberOfCallTicksFor<AlwaysFailJobHandler>() >= 5, TimeSpan.FromSeconds(60));
        _window = DateTime.UtcNow - started;
        _pollsAfter = _storage.Polls;
    };

    It should_not_report_a_failed_poll = () =>
        PAssert.IsTrue(() => _pollLog.Entries.All(e => !(e.Level == LogLevel.Error)));

    It should_run_the_jobs_behind_the_failing_one = () =>
        PAssert.IsTrue(() => _testServer.Monitor.NumberOfCallTicksFor<HelloJobHandler>() == 3);

    It should_poll_at_its_normal_pace = () =>
        //4 more failures take about 4 s, a poll a second (the loop backing off would have polled 2 or 3 times)
        PAssert.IsTrue(() => _pollsAfter - _pollsBefore >= (int)_window.TotalSeconds - 1);

    Cleanup after = () => _testServer?.Dispose();
}
