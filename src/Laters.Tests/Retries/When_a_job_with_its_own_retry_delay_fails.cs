namespace Laters.Tests.Retries;

using Contexts.Failing;
using Laters.Models;
using Laters.Tests.Infrastructure;
using Machine.Specifications;
using Marten;
using Microsoft.Extensions.DependencyInjection;
using PowerAssert;

/// <summary>
/// the retry delay can be set per job (<see cref="QualityDelivery"/>), it is stored with the job and used
/// instead of the configuration.
/// </summary>
[Tags("correctness")]
[Subject("retry")]
class When_a_job_with_its_own_retry_delay_fails
{
    static DefaultTestServer _testServer = null!;
    static string _jobId = null!;
    static Job? _failedJob;

    Establish context = async () =>
    {
        _testServer = new DefaultTestServer();
        await _testServer.Setup();
    };

    Because of = async () =>
    {
        await _testServer.InScope(schedule =>
        {
            _jobId = schedule.ForLater(new FailOnce { Name = "dave" }, new OnceOptions
            {
                Delivery = new QualityDelivery
                {
                    RetryInitialDelayInSeconds = 600,
                    RetryMaxDelayInSeconds = 900
                }
            });
        });

        await Rig.Wait(() => LoadJob() != null && LoadJob()!.Attempts == 1);
        _failedJob = LoadJob();
    };

    It should_store_the_initial_delay_with_the_job = () =>
        PAssert.IsTrue(() => _failedJob!.RetryInitialDelayInSeconds == 600);

    It should_store_the_max_delay_with_the_job = () =>
        PAssert.IsTrue(() => _failedJob!.RetryMaxDelayInSeconds == 900);

    It should_schedule_the_retry_using_the_jobs_initial_delay = () =>
        PAssert.IsTrue(() =>
            (_failedJob!.ScheduledFor - _failedJob.LastAttempted) >= TimeSpan.FromSeconds(480) &&
            (_failedJob.ScheduledFor - _failedJob.LastAttempted) <= TimeSpan.FromSeconds(600));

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
