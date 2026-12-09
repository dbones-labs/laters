namespace Laters.Tests.Retries;

using Contexts.Failing;
using Laters.Models;
using Laters.Tests.Infrastructure;
using Machine.Specifications;
using Marten;
using Microsoft.Extensions.DependencyInjection;
using PowerAssert;

/// <summary>
/// a failed job is retried after the back off (default first delay: 5 seconds, up to 20% shorter),
/// not on the next poll.
/// </summary>
[Tags("correctness")]
[Subject("retry")]
class When_a_job_fails
{
    static DefaultTestServer _testServer = null!;
    static string _jobId = null!;
    static Job? _failedJob;
    static int _callsShortlyAfterTheFailure;

    Establish context = async () =>
    {
        _testServer = new DefaultTestServer();
        await _testServer.Setup();
    };

    Because of = async () =>
    {
        await _testServer.InScope(schedule => { _jobId = schedule.ForLater(new FailOnce { Name = "dave" }); });

        await Rig.Wait(() => _testServer.Monitor.NumberOfCallTicksFor<FailOnceJobHandler>() > 0);
        await Rig.Wait(() => LoadJob() != null && LoadJob()!.Attempts == 1);
        _failedJob = LoadJob();

        // the test server polls every second, so a retry without a back off would have happened by now
        await Task.Delay(TimeSpan.FromSeconds(2.5));
        _callsShortlyAfterTheFailure = _testServer.Monitor.NumberOfCallTicksFor<FailOnceJobHandler>();

        await Rig.Wait(() => _testServer.Monitor.NumberOfCallTicksFor<FailOnceJobHandler>() == 2, TimeSpan.FromSeconds(20));
    };

    It should_record_the_failed_attempt = () =>
        PAssert.IsTrue(() => _failedJob!.Attempts == 1);

    It should_schedule_the_retry_no_sooner_than_the_first_delay_less_the_jitter = () =>
        PAssert.IsTrue(() => (_failedJob!.ScheduledFor - _failedJob.LastAttempted) >= TimeSpan.FromSeconds(4));

    It should_schedule_the_retry_no_later_than_the_first_delay = () =>
        PAssert.IsTrue(() => (_failedJob!.ScheduledFor - _failedJob.LastAttempted) <= TimeSpan.FromSeconds(5));

    It should_not_retry_on_the_next_poll = () =>
        PAssert.IsTrue(() => _callsShortlyAfterTheFailure == 1);

    It should_retry_after_the_delay = () =>
        PAssert.IsTrue(() => _testServer.Monitor.NumberOfCallTicksFor<FailOnceJobHandler>() == 2);

    Cleanup after = () =>
    {
        _testServer?.Dispose();
    };

    static Job? LoadJob()
    {
        Job? job = null;
        _testServer.InScope(async services =>
        {
            await using var session = services.GetRequiredService<IDocumentStore>().QuerySession();
            job = await session.LoadAsync<Job>(_jobId);
        }).GetAwaiter().GetResult();
        return job;
    }
}
