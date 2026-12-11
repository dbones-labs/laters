namespace Laters.Tests.Cron;

using System.Text;
using System.Text.Json;
using Contexts.Twice;
using Laters.ClientProcessing;
using Laters.Configuration;
using Laters.Infrastructure;
using Laters.Models;
using Laters.Tests.Infrastructure;
using Machine.Specifications;
using PowerAssert;
using static TakenNextJob;

/// <summary>
/// two nodes run the same occurrence of a cron and finish at the same time (a repeated dispatch): both work out the same next job.
/// One of them stores it; the other is told the job is gone. Nothing is run again after that: the job completes, the cron has
/// one live job, and a node which is the leader (it polls every second, and retries a failed job after a second) finds nothing to send
/// </summary>
[Tags("correctness")]
[Subject("cron")]
class When_two_nodes_finish_the_same_cron_job
{
    static DefaultTestServer _testServer = null!;
    static List<Job> _jobs = null!;
    static string _nextId = null!;

    Establish context = async () =>
    {
        TwiceJobHandler.Meeting = new Barrier(2);
        TwiceJobHandler.Runs = 0;
        _nextId = NextId("both", "both-job");
        _testServer = Server();
        await _testServer.Settle();
        //(not due: the leader does not send it, the two requests below do)
        var cron = Cron("both");
        cron.JobType = typeof(Twice).FullName!;
        var job = Job("both-job", "both", DateTime.UtcNow.AddHours(1));
        job.JobType = typeof(Twice).FullName!;
        await _testServer.Seed(cron, job);
    };

    Because of = async () =>
    {
        using var client = new HttpClient { BaseAddress = new Uri($"http://localhost:{_testServer.Port}/") };
        var request = new ProcessJob("both-job", typeof(Twice).FullName!, LatersConstants.GlobalTumbler, "a leader");
        HttpContent Body() => new StringContent(
            JsonSerializer.Serialize(JsonSerializer.Serialize(request)), Encoding.UTF8, "application/json");
        var both = await Task.WhenAll(
            Task.Run(() => client.PostAsync("laters/process-job", Body())),
            Task.Run(() => client.PostAsync("laters/process-job", Body())));
        foreach (var response in both) response.Dispose();

        await Rig.Wait(() => TwiceJobHandler.Runs == 2);
        await Task.Delay(Watch);
        _jobs = await _testServer.JobsOf("both");
    };

    It should_not_run_the_handler_again = () =>
        PAssert.IsTrue(() => TwiceJobHandler.Runs == 2);

    It should_complete_the_job = () =>
        PAssert.IsTrue(() => _jobs.All(x => x.Id != "both-job"));

    It should_have_one_live_job_with_the_id_of_the_next = () =>
        PAssert.IsTrue(() => _jobs.Count == 1 && _jobs[0].Id == _nextId && !_jobs[0].DeadLettered);

    Cleanup after = () => _testServer?.Dispose();
}
