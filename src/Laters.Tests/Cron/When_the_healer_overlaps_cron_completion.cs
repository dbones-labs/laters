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

// Gate the real completion middleware after it reads the live successor and before it saves the deletion of the due job.
[Tags("correctness")]
[Subject("cron")]
class When_the_healer_overlaps_cron_completion
{
    const string CronId = "completion-healing";
    const string DueId = "completion-healing-a";
    static DefaultTestServer _server = null!;
    static TaskCompletionSource _successorRead = null!;
    static TaskCompletionSource _allowCompletion = null!;
    static Task _worker = null!;
    static Exception? _completionFailure;
    static List<Job> _jobs = null!;

    class HealNow : EnsureJobInstancesForCron
    {
        public HealNow(LeaderContext leader, IServiceProvider provider)
            : base(leader, provider, provider.GetRequiredService<LatersConfiguration>(), NullLogger<EnsureJobInstancesForCron>.Instance)
        {
        }

        public Task Run() => EnsureJobInstances();
    }

    Establish context = async () =>
    {
        _successorRead = new(TaskCreationOptions.RunContinuationsAsynchronously);
        _allowCompletion = new(TaskCreationOptions.RunContinuationsAsynchronously);
        _server = new DefaultTestServer(role: Roles.Worker);
        await _server.Setup();
        await _server.Seed(Cron(CronId), Job(DueId, CronId, DateTime.UtcNow.AddMinutes(-1)),
            Job(NextId(CronId, DueId), CronId, Tomorrow));
    };

    Because of = async () =>
    {
        _worker = _server.InScope(async services =>
        {
            var session = services.GetRequiredService<ISession>();
            var persistence = new PersistenceAction<object>(session, NullLogger<PersistenceAction<object>>.Instance);
            var cron = new CronAction<object>(session, new DefaultCrontab(), NullLogger<CronAction<object>>.Instance);
            var context = new JobContext<object> { ServerRequested = new ProcessJob { Id = DueId } };
            _completionFailure = await Catch.ExceptionAsync(() => persistence.Execute(context, async job =>
            {
                await cron.Execute(job, _ => Task.CompletedTask);
                _successorRead.SetResult();
                await _allowCompletion.Task.WaitAsync(TimeSpan.FromSeconds(20));
            }));
        });

        try
        {
            await _successorRead.Task.WaitAsync(TimeSpan.FromSeconds(20));
            await _server.InScope(async services =>
            {
                var leader = new LeaderContext();
                leader.Leader = new Leader { Id = "leader", ServerId = leader.ServerId, Updated = DateTime.UtcNow };
                using var healer = new HealNow(leader, services);
                await healer.Run();
            });
        }
        finally
        {
            _allowCompletion.TrySetResult();
            await _worker;
        }

        _jobs = await _server.JobsOf(CronId);
    };

    It should_complete_the_due_job = () => PAssert.IsTrue(() => _completionFailure == null);
    It should_remove_the_completed_job = () => PAssert.IsTrue(() => _jobs.All(x => x.Id != DueId));
    It should_leave_the_cron_with_its_live_successor = () =>
        PAssert.IsTrue(() => _jobs.Count == 1 && _jobs.Single().Id == NextId(CronId, DueId) && !_jobs.Single().DeadLettered);

    Cleanup after = async () =>
    {
        _allowCompletion?.TrySetResult();
        if (_worker is not null) await _worker;
        _server?.Dispose();
    };
}
