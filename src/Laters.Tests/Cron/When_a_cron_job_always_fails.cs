namespace Laters.Tests.Cron;

using Contexts.Failing;
using Laters.Models;
using Laters.Tests.Infrastructure;
using Machine.Specifications;
using PowerAssert;

/// <summary>
/// a cron must always produce its next occurrence, whatever became of the previous one: a job which runs out of retries is
/// dead lettered, and its cron used to stop for good (Hookd's billing safety check and clean up are crons)
/// </summary>
[Tags("correctness")]
[Subject("cron")]
class When_a_cron_job_always_fails
{
    static DefaultTestServer _testServer = null!;
    static List<Job> _jobs = null!;

    Establish context = async () =>
    {
        CronJobs.RunTheClockAMinuteASecond();
        _testServer = new DefaultTestServer();
        _testServer.AdditionalOverrideLaters((_, setup) =>
        {
            //the clock runs a minute a second: a lease of 20 minutes is a lease of 20 seconds
            setup.Configuration.LeaderTimeToLiveInSeconds = 1200;
            setup.Configuration.Retry.InitialDelayInSeconds = 1; //a second of the clock above
            setup.Configuration.Retry.MinDelayInSeconds = 1;
            setup.Configuration.Retry.MaxDelayInSeconds = 1;
        });
        await _testServer.Setup();
    };

    Because of = async () =>
    {
        await _testServer.InScope(schedule => schedule.ManyForLater(
            "always-fails",
            new CronAlwaysFails { Name = "dave" },
            "* * * * *",
            new CronOptions { Delivery = new QualityDelivery { MaxRetries = 1 } },
            false));

        //each occurrence is run twice (one retry), then dead lettered
        await Rig.Wait(() => _testServer.Monitor.NumberOfCallTicksFor<CronAlwaysFailsJobHandler>() >= 8, TimeSpan.FromSeconds(60));
        _jobs = await _testServer.JobsOf("always-fails");
    };

    It should_keep_running_the_cron = () =>
        PAssert.IsTrue(() => _testServer.Monitor.NumberOfCallTicksFor<CronAlwaysFailsJobHandler>() >= 8);

    It should_dead_letter_each_occurrence_which_ran_out_of_retries = () =>
        PAssert.IsTrue(() => _jobs.Dead() >= 3);

    It should_have_one_job_waiting_for_the_next_occurrence = () =>
        PAssert.IsTrue(() => _jobs.Live() == 1);

    Cleanup after = () => _testServer?.Dispose();
}
