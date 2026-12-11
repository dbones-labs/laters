namespace Laters.Tests.Cron;

using System.Text;
using System.Text.Json;
using Contexts.Twice;
using Laters.ClientProcessing;
using Laters.Configuration;
using Laters.Infrastructure;
using Laters.Infrastructure.Cron;
using Laters.Models;
using Laters.Tests.Infrastructure;
using Machine.Specifications;
using Marten;
using Microsoft.Extensions.DependencyInjection;
using PowerAssert;

/// <summary>
/// the same job of a cron is run twice at once (a dispatch which was repeated when the lease moved): each run deleted the job and
/// stored a next job under a new id, so the cron had two chains of jobs for good. The id of the next job comes from the cron and
/// the job which is done: both runs store the same one
/// </summary>
[Tags("correctness")]
[Subject("cron")]
class When_a_cron_job_is_run_twice_at_the_same_time
{
    static DefaultTestServer _testServer = null!;
    static List<Job> _jobs = null!;
    static string _id1 = null!;
    static string _id2 = null!;
    static string _id3 = null!;
    static string _idOfAnotherCron = null!;

    Establish context = async () =>
    {
        TwiceJobHandler.Meeting = new Barrier(2);
        TwiceJobHandler.Runs = 0;

        //a worker only processes what it is told to
        _testServer = new DefaultTestServer(role: Roles.Worker);
        await _testServer.Setup();
        await _testServer.InScope(async services =>
        {
            var session = services.GetRequiredService<IDocumentSession>();
            session.Store(new CronJob
            {
                Id = "twice", JobType = typeof(Twice).FullName!, Payload = "{\"Name\":\"twice\"}", Cron = "0 3 * * *",
                IsGlobal = false, LastTimeJobSynced = DateTime.UtcNow, MaxRetries = 3
            });
            session.Store(new Job
            {
                Id = "the-job", JobType = typeof(Twice).FullName!, Payload = "{\"Name\":\"twice\"}", ParentCron = "twice",
                ScheduledFor = DateTime.UtcNow.AddSeconds(-1), MaxRetries = 3
            });
            await session.SaveChangesAsync();
        });
    };

    Because of = async () =>
    {
        using var client = new HttpClient { BaseAddress = new Uri($"http://localhost:{_testServer.Port}/") };
        var request = new ProcessJob("the-job", typeof(Twice).FullName!, LatersConstants.GlobalTumbler, "a leader");
        //(the way the leader sends it: the json of the job, as a json string)
        HttpContent Body() => new StringContent(
            JsonSerializer.Serialize(JsonSerializer.Serialize(request)), Encoding.UTF8, "application/json");
        var both = await Task.WhenAll(
            Task.Run(() => client.PostAsync("laters/process-job", Body())),
            Task.Run(() => client.PostAsync("laters/process-job", Body())));
        foreach (var response in both) response.Dispose();

        await Rig.Wait(() => TwiceJobHandler.Runs == 2);
        await Task.Delay(TimeSpan.FromSeconds(1));
        _jobs = await _testServer.JobsOf("twice");

        var cron = new CronJob { Id = "twice", Cron = "0 3 * * *" };
        var crontab = new DefaultCrontab();
        _id1 = cron.GetNextJobAfter(crontab, "the-job").Id;
        _id2 = cron.GetNextJobAfter(crontab, "the-job").Id;
        _id3 = cron.GetNextJobAfter(crontab, "another job").Id;
        _idOfAnotherCron = new CronJob { Id = "another", Cron = "0 3 * * *" }.GetNextJobAfter(crontab, "the-job").Id;
    };

    It should_have_run_the_handler_in_both = () =>
        PAssert.IsTrue(() => TwiceJobHandler.Runs == 2);

    It should_have_one_next_job_not_two = () =>
        PAssert.IsTrue(() => _jobs.Live() == 1);

    It should_have_removed_the_job_which_was_done = () =>
        PAssert.IsTrue(() => _jobs.All(x => x.Id != "the-job"));

    It should_give_the_same_next_job_the_same_id = () =>
        PAssert.IsTrue(() => _id1 == _id2 && _id1.Length == 22 && _jobs.Single().Id == _id1);

    It should_give_another_job_or_another_cron_another_id = () =>
        PAssert.IsTrue(() => _id3 != _id1 && _idOfAnotherCron != _id1);

    Cleanup after = () => _testServer?.Dispose();
}
