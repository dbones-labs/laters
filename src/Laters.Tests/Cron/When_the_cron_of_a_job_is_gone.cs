namespace Laters.Tests.Cron;

using Contexts.Simple;
using Laters.ClientProcessing.Middleware;
using Laters.Models;
using Laters.Tests.Infrastructure;
using Machine.Specifications;
using Marten;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using PowerAssert;

/// <summary>
/// a job whose cron was removed (<c>ForgetAboutAllOfIt</c> without removing the jobs) runs its handler once and completes: the
/// missing cron means there is no next job. (It used to throw after the handler had succeeded, so the handler ran for every
/// retry: <c>MaxRetries + 1</c> times, then the job was dead lettered.)
/// </summary>
[Tags("correctness")]
[Subject("cron")]
class When_the_cron_of_a_job_is_gone
{
    static DefaultTestServer _testServer = null!;
    static CapturingLogger<CronAction<Hello>> _log = null!;
    static List<Job> _jobs = null!;

    Establish context = async () =>
    {
        _log = new CapturingLogger<CronAction<Hello>>();
        _testServer = new DefaultTestServer();
        _testServer.OverrideServices(services => services.AddSingleton<ILogger<CronAction<Hello>>>(_log));
        //a retry would come after a second
        _testServer.AdditionalOverrideLaters((_, setup) =>
        {
            setup.Configuration.Retry.InitialDelayInSeconds = 1;
            setup.Configuration.Retry.MaxDelayInSeconds = 1;
            setup.Configuration.Retry.MinDelayInSeconds = 1;
            setup.Configuration.Retry.JitterFactor = 0;
        });
        await _testServer.Setup();
        await Rig.Wait(() => _testServer.Leader.IsLeader);
    };

    Because of = async () =>
    {
        await _testServer.InScope(async services =>
        {
            var session = services.GetRequiredService<IDocumentSession>();
            session.Store(new Job
            {
                Id = "orphan", JobType = typeof(Hello).FullName!, Payload = "{\"Name\":\"orphan\"}", ParentCron = "a cron which is gone",
                ScheduledFor = DateTime.UtcNow.AddSeconds(-1), MaxRetries = 2
            });
            await session.SaveChangesAsync();
        });

        await Rig.Wait(() => _testServer.Monitor.NumberOfCallTicksFor<HelloJobHandler>() >= 1);

        //(two retries would have run by now)
        await Task.Delay(TimeSpan.FromSeconds(6));
        _jobs = await _testServer.JobsOf("a cron which is gone");
    };

    It should_run_the_handler_once = () =>
        PAssert.IsTrue(() => _testServer.Monitor.NumberOfCallTicksFor<HelloJobHandler>() == 1);

    It should_complete_the_job = () =>
        PAssert.IsTrue(() => _jobs.Count == 0);

    It should_say_so_once = () =>
        PAssert.IsTrue(() => _log.Entries.Count(e => e.Level == LogLevel.Warning && e.Message.Contains("is gone")) == 1);

    Cleanup after = () => _testServer?.Dispose();
}
