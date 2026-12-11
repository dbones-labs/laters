namespace Laters.Tests.Cron;

using Contexts.Simple;
using Laters.Infrastructure;
using Laters.Models;
using Laters.Tests.Infrastructure;
using Machine.Specifications;
using Marten;
using Microsoft.Extensions.DependencyInjection;
using PowerAssert;
using Laters.Configuration;

/// <summary>
/// the state package 0017 leaves when the last job of a cron was dead lettered: the cron is stored (and synced), its dead
/// lettered job is there, and nothing else. Hookd has four of these crons in production, and a dead billing safety check or
/// clean up is serious: the leader gives such a cron its next job when it starts.
/// </summary>
[Tags("correctness")]
[Subject("cron")]
class When_a_cron_was_left_without_a_job_by_an_older_version
{
    static DefaultTestServer _seed = null!;
    static DefaultTestServer _testServer = null!;
    static List<Job> _broken = null!;
    static List<Job> _healthy = null!;
    static List<Job> _twoDead = null!;
    static DateTime _healedAfter;

    const string Cron = "0 3 * * *";

    public class Crons : ISetupSchedule
    {
        public void Configure(IScheduleCron scheduleCron)
        {
            foreach (var name in new[] { "BillingSafetyCheck", "CleanUpEvents", "DailyMetrics" })
            {
                scheduleCron.ManyForLater(name, new Hello { Name = name }, Cron);
            }
        }
    }

    Establish context = async () =>
    {
        //what 0017 wrote. a worker does not process, so it stays as it is
        _seed = new DefaultTestServer(role: Roles.Worker);
        await _seed.Setup();
        await _seed.InScope(async services =>
        {
            var session = services.GetRequiredService<IDocumentSession>();
            var yesterday = DateTime.UtcNow.AddDays(-1);

            CronJob MakeCron(string name) => new()
            {
                Id = name, JobType = typeof(Hello).FullName!, Payload = "{\"Name\":\"" + name + "\"}", Cron = "0 3 * * *",
                IsGlobal = true, LastTimeJobSynced = yesterday, MaxRetries = 3
            };

            Job MakeJob(string cron, bool dead, int attempts, DateTime scheduledFor) => new()
            {
                Id = Guid.NewGuid().ToString("N"), JobType = typeof(Hello).FullName!, Payload = "{}", ParentCron = cron,
                DeadLettered = dead, Attempts = attempts, ScheduledFor = scheduledFor, LastAttempted = yesterday
            };

            //dead lettered after 3 retries, no job after it
            session.Store(MakeCron("BillingSafetyCheck"));
            session.Store(MakeJob("BillingSafetyCheck", true, 4, yesterday));
            //two dead lettered occurrences (an even older one), no job after them
            session.Store(MakeCron("CleanUpEvents"));
            session.Store(MakeJob("CleanUpEvents", true, 4, yesterday.AddDays(-1)), MakeJob("CleanUpEvents", true, 4, yesterday));
            //a healthy cron: its job is waiting
            session.Store(MakeCron("DailyMetrics"));
            session.Store(MakeJob("DailyMetrics", false, 0, DateTime.UtcNow.AddDays(1)));
            await session.SaveChangesAsync();
        });

        _testServer = new DefaultTestServer(data: TestData.Keep);
        _testServer.AdditionalOverrideLaters((_, setup) => setup.AddSetupSchedule<Crons>());
    };

    Because of = async () =>
    {
        await _testServer.Setup();
        _healedAfter = DateTime.UtcNow;
        await Rig.Wait(() => _testServer.Leader.IsLeader);
        await Task.Delay(TimeSpan.FromSeconds(4));

        _broken = await _testServer.JobsOf("BillingSafetyCheck");
        _healthy = await _testServer.JobsOf("DailyMetrics");
        _twoDead = await _testServer.JobsOf("CleanUpEvents");
    };

    It should_queue_the_next_job_of_the_cron_with_a_dead_lettered_job = () =>
        PAssert.IsTrue(() => _broken.Live() == 1 && _broken.Dead() == 1);

    It should_queue_the_next_job_of_the_cron_with_two_dead_lettered_jobs = () =>
        PAssert.IsTrue(() => _twoDead.Live() == 1 && _twoDead.Dead() == 2);

    It should_queue_it_for_the_next_time_the_cron_is_due = () =>
        PAssert.IsTrue(() => _broken.Single(x => !x.DeadLettered).ScheduledFor > _healedAfter);

    It should_leave_a_cron_which_has_a_job_alone = () =>
        PAssert.IsTrue(() => _healthy.Live() == 1 && _healthy.Dead() == 0);

    Cleanup after = () =>
    {
        _testServer?.Dispose();
        _seed?.Dispose();
    };
}
