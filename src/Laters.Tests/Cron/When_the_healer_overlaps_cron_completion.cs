namespace Laters.Tests.Cron;

using Laters.ClientProcessing;
using Laters.ClientProcessing.Middleware;
using Laters.Configuration;
using Laters.Data;
using Laters.Infrastructure.Cron;
using Laters.Models;
using Laters.ServerProcessing;
using Laters.Tests.Infrastructure;
using Machine.Specifications;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using PowerAssert;
using static TakenNextJob;

/// <summary>
/// a worker completes job A of a cron whose next job B is already there (A was revived), so it stores nothing and removes A. The
/// healer runs after the worker has read B and before its save: the worker is held there (no sleeps) by its own completion. If the
/// healer removed B, both saves would succeed and the cron would have no job until the healer's next pass, 5 minutes later
/// </summary>
static class CompletionOverlap
{
    class HealNow : EnsureJobInstancesForCron
    {
        public HealNow(LeaderContext leader, IServiceProvider provider)
            : base(leader, provider, provider.GetRequiredService<LatersConfiguration>(), NullLogger<EnsureJobInstancesForCron>.Instance)
        {
        }

        public Task Run() => EnsureJobInstances();
    }

    /// <summary>
    /// completes <paramref name="jobId"/> on a worker (the persistence and cron actions of the pipeline) and runs the healer between the
    /// worker's read of the next job and its save
    /// </summary>
    /// <returns>what the completion threw, if it did</returns>
    public static async Task<Exception?> CompleteWhileHealing(this DefaultTestServer server, string jobId)
    {
        var nextJobRead = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var save = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        Exception? failure = null;

        var worker = server.InScope(async services =>
        {
            var session = services.GetRequiredService<ISession>();
            var persistence = new PersistenceAction<object>(session, NullLogger<PersistenceAction<object>>.Instance);
            var cron = new CronAction<object>(session, new DefaultCrontab(), NullLogger<CronAction<object>>.Instance);
            var context = new JobContext<object> { ServerRequested = new ProcessJob { Id = jobId } };
            failure = await Catch.ExceptionAsync(() => persistence.Execute(context, async job =>
            {
                await cron.Execute(job, _ => Task.CompletedTask);
                nextJobRead.SetResult();
                await save.Task.WaitAsync(TimeSpan.FromSeconds(20));
            }));
        });

        try
        {
            await nextJobRead.Task.WaitAsync(TimeSpan.FromSeconds(20));
            await server.InScope(async services =>
            {
                var leader = new LeaderContext();
                leader.Leader = new Leader { Id = "leader", ServerId = leader.ServerId, Updated = DateTime.UtcNow };
                using var healer = new HealNow(leader, services);
                await healer.Run();
            });
        }
        finally
        {
            save.TrySetResult();
            await worker;
        }

        return failure;
    }
}

[Tags("correctness")]
[Subject("cron")]
class When_the_healer_overlaps_cron_completion
{
    const string CronId = "completion-healing";
    const string DueId = "completion-healing-a";
    static DefaultTestServer _server = null!;
    static Exception? _completionFailure;
    static List<Job> _jobs = null!;

    Establish context = async () =>
    {
        _server = new DefaultTestServer(role: Roles.Worker);
        await _server.Setup();
        await _server.Seed(Cron(CronId), Job(DueId, CronId, DateTime.UtcNow.AddMinutes(-1)), Job(NextId(CronId, DueId), CronId, Tomorrow));
    };

    Because of = async () =>
    {
        _completionFailure = await _server.CompleteWhileHealing(DueId);
        _jobs = await _server.JobsOf(CronId);
    };

    It should_complete_the_due_job = () => PAssert.IsTrue(() => _completionFailure == null);
    It should_remove_the_completed_job = () => PAssert.IsTrue(() => _jobs.All(x => x.Id != DueId));
    It should_leave_the_cron_with_its_live_successor = () =>
        PAssert.IsTrue(() => _jobs.Count == 1 && _jobs.Single().Id == NextId(CronId, DueId) && !_jobs.Single().DeadLettered);

    Cleanup after = () => _server?.Dispose();
}

/// <summary>
/// the job is not due yet when the healer reads it (it became due, and was sent, after the healer read the jobs of the cron; or the
/// clock of the node which sent it is ahead): its next job is kept all the same
/// </summary>
[Tags("correctness")]
[Subject("cron")]
class When_the_healer_overlaps_the_completion_of_a_cron_job_which_it_sees_as_not_due
{
    const string CronId = "completion-early";
    const string JobId = "completion-early-a";
    static DefaultTestServer _server = null!;
    static Exception? _completionFailure;
    static List<Job> _jobs = null!;

    Establish context = async () =>
    {
        _server = new DefaultTestServer(role: Roles.Worker);
        await _server.Setup();
        await _server.Seed(Cron(CronId), Job(JobId, CronId, DateTime.UtcNow.AddMinutes(1)), Job(NextId(CronId, JobId), CronId, Tomorrow));
    };

    Because of = async () =>
    {
        _completionFailure = await _server.CompleteWhileHealing(JobId);
        _jobs = await _server.JobsOf(CronId);
    };

    It should_complete_the_job = () => PAssert.IsTrue(() => _completionFailure == null);
    It should_leave_the_cron_with_its_live_successor = () =>
        PAssert.IsTrue(() => _jobs.Count == 1 && _jobs.Single().Id == NextId(CronId, JobId) && !_jobs.Single().DeadLettered);

    Cleanup after = () => _server?.Dispose();
}
