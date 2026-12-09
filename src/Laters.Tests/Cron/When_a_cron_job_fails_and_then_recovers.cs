namespace Laters.Tests.Cron;

using Contexts.Failing;
using Laters.Models;
using Laters.Tests.Infrastructure;
using Machine.Specifications;
using PowerAssert;

/// <summary>
/// an outage which is longer than the retries of the first occurrence: that occurrence is dead lettered, and the cron works
/// again as soon as the outage is over
/// </summary>
[Tags("correctness")]
[Subject("cron")]
class When_a_cron_job_fails_and_then_recovers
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
            setup.Configuration.Retry.InitialDelayInSeconds = 1;
            setup.Configuration.Retry.MinDelayInSeconds = 1;
            setup.Configuration.Retry.MaxDelayInSeconds = 1;
        });
        await _testServer.Setup();
    };

    Because of = async () =>
    {
        await _testServer.InScope(schedule => schedule.ManyForLater(
            "recovers",
            new CronRecovers { Name = "dave" },
            "* * * * *",
            new CronOptions { Delivery = new QualityDelivery { MaxRetries = 1 } },
            false));

        //calls 1 and 2: the first occurrence, dead lettered. call 3: the second occurrence fails, call 4 works. then it goes on.
        await Rig.Wait(() => _testServer.Monitor.NumberOfCallTicksFor<CronRecoveredCall>() >= 3, TimeSpan.FromSeconds(60));
        _jobs = await _testServer.JobsOf("recovers");
    };

    It should_run_the_cron_again_after_the_outage = () =>
        PAssert.IsTrue(() => _testServer.Monitor.NumberOfCallTicksFor<CronRecoveredCall>() >= 3);

    It should_keep_the_occurrence_which_ran_out_of_retries_dead_lettered = () =>
        PAssert.IsTrue(() => _jobs.Dead() == 1);

    It should_have_one_job_waiting_for_the_next_occurrence = () =>
        PAssert.IsTrue(() => _jobs.Live() == 1);

    Cleanup after = () => _testServer?.Dispose();
}
