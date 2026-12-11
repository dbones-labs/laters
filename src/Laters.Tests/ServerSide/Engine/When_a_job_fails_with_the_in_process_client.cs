namespace Laters.Tests.ServerSide.Engine;

using Contexts.Failing;
using Contexts.Simple;
using Laters.Tests.Infrastructure;
using Machine.Specifications;
using Microsoft.Extensions.DependencyInjection;
using PowerAssert;

/// <summary>
/// with the in process client the leader runs the jobs itself: a job which fails (its handler throws)
/// must not stop the leader from processing the jobs after it, nor its own retry.
/// </summary>
[Tags("correctness")]
[Subject("leader")]
class When_a_job_fails_with_the_in_process_client
{
    static DefaultTestServer _testServer = null!;

    Establish context = async () =>
    {
        _testServer = new DefaultTestServer();
        _testServer.SetInProcessClient();
        _testServer.OverrideServices(services => services.AddHttpClient());
        // the retry is due a second after the failure
        _testServer.AdditionalOverrideLaters((_, setup) =>
        {
            setup.Configuration.Retry.InitialDelayInSeconds = 1;
            setup.Configuration.Retry.MaxDelayInSeconds = 1;
        });
        await _testServer.Setup();
    };

    Because of = async () =>
    {
        await _testServer.InScope(schedule => { schedule.ForLater(new FailOnce { Name = "dave" }); });
        await Rig.Wait(() => _testServer.Monitor.NumberOfCallTicksFor<FailOnceJobHandler>() == 1);

        await _testServer.InScope(schedule => { schedule.ForLater(new Hello { Name = "after the failure" }); });
        await Rig.TryWait(
            () => _testServer.Monitor.NumberOfCallTicksFor<HelloJobHandler>() == 1
                  && _testServer.Monitor.NumberOfCallTicksFor<FailOnceJobHandler>() == 2,
            TimeSpan.FromSeconds(25));
    };

    It should_retry_the_failed_job = () =>
        PAssert.IsTrue(() => _testServer.Monitor.NumberOfCallTicksFor<FailOnceJobHandler>() == 2);

    It should_process_a_job_scheduled_after_the_failure = () =>
        PAssert.IsTrue(() => _testServer.Monitor.NumberOfCallTicksFor<HelloJobHandler>() == 1);

    Cleanup after = () => _testServer?.Dispose();
}
