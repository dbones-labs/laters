namespace Laters.Tests.Cron;

using Contexts.Simple;
using Laters.Configuration;
using Laters.Models;
using Laters.Tests.Infrastructure;
using Machine.Specifications;
using Marten;
using Microsoft.Extensions.DependencyInjection;
using PowerAssert;

/// <summary>
/// a cron which has two live jobs (a second chain: a dispatch which was repeated, two leaders which both gave it a job) keeps both
/// for good, and runs both at every occurrence: the leader keeps the job which is due first and removes the others
/// </summary>
[Tags("correctness")]
[Subject("cron")]
class When_a_cron_has_two_live_jobs
{
    static DefaultTestServer _seed = null!;
    static DefaultTestServer _testServer = null!;
    static List<Job> _two = null!;
    static List<Job> _three = null!;
    static List<Job> _one = null!;
    static List<Job> _deadAndLive = null!;

    Establish context = async () =>
    {
        //a worker does not process, so it stays as it is
        _seed = new DefaultTestServer(role: Roles.Worker);
        await _seed.Setup();
        await _seed.InScope(async services =>
        {
            var session = services.GetRequiredService<IDocumentSession>();
            var tomorrow = DateTime.UtcNow.Date.AddDays(1);

            CronJob MakeCron(string name) => new()
            {
                Id = name, JobType = typeof(Hello).FullName!, Payload = "{\"Name\":\"" + name + "\"}", Cron = "0 3 * * *",
                IsGlobal = false, LastTimeJobSynced = DateTime.UtcNow.AddDays(-1), MaxRetries = 3
            };

            Job MakeJob(string id, string cron, DateTime scheduledFor, bool dead = false) => new()
            {
                Id = id, JobType = typeof(Hello).FullName!, Payload = "{}", ParentCron = cron, ScheduledFor = scheduledFor,
                DeadLettered = dead, Attempts = dead ? 4 : 0
            };

            //two live jobs: the one which is due first stays
            session.Store(MakeCron("two"));
            session.Store(MakeJob("two-b", "two", tomorrow.AddHours(3)), MakeJob("two-a", "two", tomorrow.AddHours(2)));
            //three, two of them due together: the lowest id stays
            session.Store(MakeCron("three"));
            session.Store(MakeJob("three-c", "three", tomorrow.AddHours(5)), MakeJob("three-b", "three", tomorrow.AddHours(2)), MakeJob("three-a", "three", tomorrow.AddHours(2)));
            //one, which is as it should be
            session.Store(MakeCron("one"));
            session.Store(MakeJob("one-a", "one", tomorrow.AddHours(2)));
            //a dead lettered job is not a live job
            session.Store(MakeCron("deadAndLive"));
            session.Store(MakeJob("deadAndLive-dead", "deadAndLive", tomorrow.AddDays(-3), dead: true), MakeJob("deadAndLive-a", "deadAndLive", tomorrow.AddHours(2)));
            await session.SaveChangesAsync();
        });

        _testServer = new DefaultTestServer(data: TestData.Keep);
    };

    Because of = async () =>
    {
        await _testServer.Setup();
        await Rig.Wait(() => _testServer.Leader.IsLeader);
        await Task.Delay(TimeSpan.FromSeconds(4));

        _two = await _testServer.JobsOf("two");
        _three = await _testServer.JobsOf("three");
        _one = await _testServer.JobsOf("one");
        _deadAndLive = await _testServer.JobsOf("deadAndLive");
    };

    It should_keep_the_job_which_is_due_first = () =>
        PAssert.IsTrue(() => _two.Live() == 1 && _two.Single(x => !x.DeadLettered).Id == "two-a");

    It should_keep_the_lowest_id_of_jobs_which_are_due_together = () =>
        PAssert.IsTrue(() => _three.Live() == 1 && _three.Single(x => !x.DeadLettered).Id == "three-a");

    It should_leave_a_cron_with_one_job_alone = () =>
        PAssert.IsTrue(() => _one.Live() == 1 && _one.Single().Id == "one-a");

    It should_not_count_a_dead_lettered_job = () =>
        PAssert.IsTrue(() => _deadAndLive.Live() == 1 && _deadAndLive.Dead() == 1);

    Cleanup after = () =>
    {
        _testServer?.Dispose();
        _seed?.Dispose();
    };
}
