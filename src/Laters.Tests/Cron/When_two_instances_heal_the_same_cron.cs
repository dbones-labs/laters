namespace Laters.Tests.Cron;

using Contexts.Simple;
using Laters.Configuration;
using Laters.Data;
using Laters.Models;
using Laters.ServerProcessing;
using Laters.Tests.Infrastructure;
using Machine.Specifications;
using Marten;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;
using PowerAssert;

/// <summary>
/// two leaders which have both found a cron without a job (the old leader has not noticed that it lost the lease yet) must not
/// both give it one: the second to save is refused, and carries on
/// </summary>
[Tags("correctness")]
[Subject("cron")]
class When_two_instances_heal_the_same_cron
{
    static DefaultTestServer _testServer = null!;
    static CapturingLogger<EnsureJobInstancesForCron> _log = null!;
    static Exception? _first;
    static Exception? _second;
    static List<Job> _jobs = null!;
    static int _meetings;

    /// <summary>lets both instances look at the crons before either of them saves</summary>
    class MeetAfterLooking : FlakySession
    {
        readonly Barrier _barrier;

        public MeetAfterLooking(ISession inner, Barrier barrier) : base(inner, new StorageFailures())
        {
            _barrier = barrier;
        }

        public override async Task<IEnumerable<CronJob>> GetCronJobsWithoutLiveJob(int skip = 0, int take = 50, CancellationToken cancellationToken = default)
        {
            var crons = (await base.GetCronJobsWithoutLiveJob(skip, take, cancellationToken)).ToList();
            if (crons.Count > 0 && _barrier.SignalAndWait(TimeSpan.FromSeconds(10))) Interlocked.Increment(ref _meetings);
            return crons;
        }
    }

    class HealNow : EnsureJobInstancesForCron
    {
        public HealNow(LeaderContext leader, IServiceProvider provider, LatersConfiguration configuration, ILogger<EnsureJobInstancesForCron> logger)
            : base(leader, provider, configuration, logger)
        {
        }

        public Task Run() => EnsureJobInstances();
    }

    Establish context = async () =>
    {
        _log = new CapturingLogger<EnsureJobInstancesForCron>();
        var barrier = new Barrier(2);

        //a worker does not process or elect
        _testServer = new DefaultTestServer(role: Roles.Worker);
        _testServer.OverrideServices(services =>
        {
            services.RemoveAll<ISession>();
            services.AddScoped<Laters.Data.Marten.Session>();
            services.AddScoped<ISession>(sp => new MeetAfterLooking(sp.GetRequiredService<Laters.Data.Marten.Session>(), barrier));
        });
        await _testServer.Setup();
        await _testServer.InScope(async services =>
        {
            var session = services.GetRequiredService<IDocumentSession>();
            session.Store(new CronJob
            {
                Id = "BillingSafetyCheck", JobType = typeof(Hello).FullName!, Payload = "{}", Cron = "0 3 * * *",
                IsGlobal = false, LastTimeJobSynced = DateTime.UtcNow.AddDays(-1)
            });
            session.Store(new Job
            {
                Id = "dead", JobType = typeof(Hello).FullName!, Payload = "{}", ParentCron = "BillingSafetyCheck",
                DeadLettered = true, Attempts = 4
            });
            await session.SaveChangesAsync();
        });
    };

    Because of = async () =>
    {
        HealNow Leader(IServiceProvider services)
        {
            var leaderContext = new LeaderContext();
            leaderContext.Leader = new Leader { Id = "leader", ServerId = leaderContext.ServerId, Updated = DateTime.UtcNow };
            return new HealNow(leaderContext, services, services.GetRequiredService<LatersConfiguration>(), _log);
        }

        await _testServer.InScope(async services =>
        {
            var one = Leader(services);
            var two = Leader(services);
            var firstRun = Task.Run(async () => _first = await Catch.ExceptionAsync(() => one.Run()));
            var secondRun = Task.Run(async () => _second = await Catch.ExceptionAsync(() => two.Run()));
            await Task.WhenAll(firstRun, secondRun);
        });

        _jobs = await _testServer.JobsOf("BillingSafetyCheck");
    };

    It should_find_the_cron_in_both_instances = () =>
        PAssert.IsTrue(() => _meetings >= 1);

    It should_not_stop_either_instance = () =>
        PAssert.IsTrue(() => _first == null && _second == null);

    It should_have_one_job_waiting = () =>
        PAssert.IsTrue(() => _jobs.Live() == 1 && _jobs.Dead() == 1);

    Cleanup after = () => _testServer?.Dispose();
}
