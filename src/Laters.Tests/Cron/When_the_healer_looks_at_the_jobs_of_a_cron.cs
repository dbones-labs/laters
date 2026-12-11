namespace Laters.Tests.Cron;

using Contexts.Counted;
using Laters.Configuration;
using Laters.Data;
using Laters.Infrastructure.Cron;
using Laters.Models;
using Laters.ServerProcessing;
using Laters.Tests.Infrastructure;
using Machine.Specifications;
using Marten;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;
using PowerAssert;
using static TakenNextJob;

/// <summary>
/// nothing marks a job as sent to a worker, so a cron's job which is DUE may be running right now. The healer (which removes the
/// extra live jobs of a cron when a node starts to lead, then every 5 minutes) never removes one: it would not stop it, and its
/// completion would store another next job. It removes only the jobs which are not due yet. (Before: both jobs of a cron which were
/// due were reduced to one while a worker ran them, and that occurrence ran twice.)
/// </summary>
[Tags("correctness")]
[Subject("cron")]
class When_the_healer_finds_a_cron_job_which_is_running
{
    static DefaultTestServer _seed = null!;
    static DefaultTestServer _testServer = null!;
    static List<Job> _bothDue = null!;
    static List<Job> _oneDue = null!;

    Establish context = async () =>
    {
        CountedJobHandler.Reset();
        _seed = new DefaultTestServer(role: Roles.Worker);
        await _seed.Setup();
        var due = DateTime.UtcNow.AddMinutes(-5);
        //(the jobs are due and their handler does not end: they are sent or waiting to be sent when the healer looks)
        await _seed.Seed(Cron("hold-both"),
            Job("hold-both-a", "hold-both", due), Job("hold-both-b", "hold-both", due.AddMinutes(1)));
        await _seed.Seed(Cron("hold-one"),
            Job("hold-one-a", "hold-one", due), Job("hold-one-b", "hold-one", Tomorrow));
        _testServer = new DefaultTestServer(data: TestData.Keep);
    };

    Because of = async () =>
    {
        await _testServer.Setup();
        await Rig.Wait(() => _testServer.Leader.IsLeader);
        //(the healer looks when the node starts to lead; the first job is running, the others wait for a worker: all are due)
        await Rig.Wait(() => CountedJobHandler.RunsOf("hold-both") >= 1 || CountedJobHandler.RunsOf("hold-one") >= 1, TimeSpan.FromSeconds(20));
        await Task.Delay(TimeSpan.FromSeconds(4));
        _bothDue = await _testServer.JobsOf("hold-both");
        _oneDue = await _testServer.JobsOf("hold-one");
        CountedJobHandler.Release();
    };

    It should_not_remove_a_job_which_is_due_and_running = () =>
        PAssert.IsTrue(() => _bothDue.Live() == 2);

    It should_remove_the_job_which_is_not_due_yet = () =>
        PAssert.IsTrue(() => _oneDue.Live() == 1 && _oneDue.Single().Id == "hold-one-a");

    Cleanup after = () =>
    {
        CountedJobHandler.Release();
        _testServer?.Dispose();
        _seed?.Dispose();
    };
}

/// <summary>
/// a cron which was given a dead letter (it is due first, being the oldest) and two live jobs keeps the live job which is due first.
/// The query for the live jobs of a cron must not return the dead letter: it would be the one "kept", and BOTH live jobs removed,
/// which leaves the cron without a job for 5 minutes (and with an old dead letter, for ever if nothing else heals it)
/// </summary>
[Tags("correctness")]
[Subject("cron")]
class When_a_cron_has_an_old_dead_letter_and_two_live_jobs
{
    static DefaultTestServer _seed = null!;
    static DefaultTestServer _testServer = null!;
    static List<Job> _jobs = null!;

    Establish context = async () =>
    {
        _seed = new DefaultTestServer(role: Roles.Worker);
        await _seed.Setup();
        await _seed.Seed(Cron("old-dead"),
            Job("old-dead-0", "old-dead", DateTime.UtcNow.AddDays(-30), dead: true, attempts: 4),
            Job("old-dead-b", "old-dead", Tomorrow.AddHours(1)),
            Job("old-dead-a", "old-dead", Tomorrow));
        _testServer = new DefaultTestServer(data: TestData.Keep);
    };

    Because of = async () =>
    {
        await _testServer.Setup();
        await Rig.Wait(() => _testServer.Leader.IsLeader);
        await Task.Delay(TimeSpan.FromSeconds(4));
        _jobs = await _testServer.JobsOf("old-dead");
    };

    It should_keep_the_live_job_which_is_due_first = () =>
        PAssert.IsTrue(() => _jobs.Live() == 1 && _jobs.Single(x => !x.DeadLettered).Id == "old-dead-a");

    It should_leave_the_dead_letter_alone = () =>
        PAssert.IsTrue(() => _jobs.Dead() == 1);

    Cleanup after = () =>
    {
        _testServer?.Dispose();
        _seed?.Dispose();
    };
}

/// <summary>
/// the next job of a cron whose job ran out of retries has the id the cron and the job give it (the same as after a success), so two
/// nodes which dead letter the same job store the same next job, and a repeated run finds it
/// </summary>
[Tags("correctness")]
[Subject("cron")]
class When_a_cron_job_runs_out_of_retries
{
    static DefaultTestServer _testServer = null!;
    static List<Job> _jobs = null!;

    Establish context = async () =>
    {
        CountedJobHandler.Reset();
        _testServer = Server();
        await _testServer.Settle();
        await _testServer.Seed(Cron("fail-id", 1), Job("fail-id-job", "fail-id", DateTime.UtcNow.AddSeconds(-1), maxRetries: 1));
    };

    Because of = async () =>
    {
        await Rig.Wait(() => CountedJobHandler.RunsOf("fail-id") == 2, TimeSpan.FromSeconds(20));
        await Task.Delay(TimeSpan.FromSeconds(3));
        _jobs = await _testServer.JobsOf("fail-id");
    };

    It should_dead_letter_the_job = () =>
        PAssert.IsTrue(() => _jobs.Dead() == 1);

    It should_give_the_next_job_the_id_which_comes_from_the_cron_and_the_job = () =>
        PAssert.IsTrue(() => _jobs.Live() == 1 && _jobs.Single(x => !x.DeadLettered).Id == NextId("fail-id", "fail-id-job"));

    Cleanup after = () => _testServer?.Dispose();
}

/// <summary>
/// two leaders (the old one has not noticed that it lost the lease) which both remove the extra jobs of a cron: the cron is saved with
/// the removal, so the second save fails and that instance carries on (as when two give a cron its job). Without the cron in the
/// save nothing tells the second leader, and both go on to remove jobs from a view of the cron which is out of date
/// </summary>
[Tags("correctness")]
[Subject("cron")]
class When_two_instances_remove_the_extra_jobs_of_the_same_cron
{
    static DefaultTestServer _testServer = null!;
    static CapturingLogger<EnsureJobInstancesForCron> _log = null!;
    static Exception? _first;
    static Exception? _second;
    static List<Job> _jobs = null!;
    static int _meetings;

    class MeetAfterLooking : FlakySession
    {
        readonly Barrier _barrier;

        public MeetAfterLooking(ISession inner, Barrier barrier) : base(inner, new StorageFailures())
        {
            _barrier = barrier;
        }

        public override async Task<List<Job>> GetLiveJobsOfCron(string cronJobId, CancellationToken cancellationToken = default)
        {
            var jobs = await base.GetLiveJobsOfCron(cronJobId, cancellationToken);
            //Both healers must see the jobs too: a gate on the cron query alone lets one finish before the other reads them.
            if (jobs.Count > 1 && _barrier.SignalAndWait(TimeSpan.FromSeconds(10))) Interlocked.Increment(ref _meetings);
            return jobs;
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
        _testServer = new DefaultTestServer(role: Roles.Worker);
        _testServer.OverrideServices(services =>
        {
            services.RemoveAll<ISession>();
            services.AddScoped<Laters.Data.Marten.Session>();
            services.AddScoped<ISession>(sp => new MeetAfterLooking(sp.GetRequiredService<Laters.Data.Marten.Session>(), barrier));
        });
        await _testServer.Setup();
        await _testServer.Seed(Cron("two-healers"),
            Job("two-healers-a", "two-healers", Tomorrow), Job("two-healers-b", "two-healers", Tomorrow.AddHours(1)));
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

        _jobs = await _testServer.JobsOf("two-healers");
    };

    It should_find_the_cron_in_both_instances = () =>
        PAssert.IsTrue(() => _meetings >= 1);

    It should_not_stop_either_instance = () =>
        PAssert.IsTrue(() => _first == null && _second == null);

    It should_refuse_the_second_save = () =>
        PAssert.IsTrue(() => _log.Entries.Count(e => e.Message.Contains("another instance has repaired the jobs")) == 1);

    It should_keep_one_job = () =>
        PAssert.IsTrue(() => _jobs.Live() == 1 && _jobs.Single().Id == "two-healers-a");

    Cleanup after = () => _testServer?.Dispose();
}

/// <summary>
/// a cron whose expression cannot be worked out stays in the lists of the crons which need a job (new crons, crons without a live
/// job) and the crons which have extra jobs which cannot be removed (they are due): the pass over them goes on to the next page and
/// to the next step instead of asking for the same page for ever. (Before the paging fix one broken new cron kept the pass in its
/// first step for good: one query after another, nothing healed, nothing removed.)
/// </summary>
[Tags("correctness")]
[Subject("cron")]
class When_a_broken_cron_stays_in_the_lists_of_the_cron_pass
{
    const string Broken = "this is not a cron";

    static DefaultTestServer _seed = null!;
    static DefaultTestServer _testServer = null!;
    static readonly Dictionary<string, List<Job>> _jobs = new();
    static int _withoutLiveJobScans;
    static int _duplicateScans;
    static readonly StorageFailures _storage = new();

    class CrontabWhichThrows : ICrontab
    {
        readonly DefaultCrontab _inner = new();

        public DateTime Next(string cron)
        {
            if (cron == Broken) throw new FormatException("the crontab cannot work out when '" + cron + "' is due");
            return _inner.Next(cron);
        }
    }

    class CountingSession : FlakySession
    {
        public CountingSession(ISession inner) : base(inner, _storage)
        {
        }

        public override Task<IEnumerable<CronJob>> GetCronJobsWithDuplicateLiveJobs(int skip = 0, int take = 50, CancellationToken cancellationToken = default)
        {
            Interlocked.Increment(ref _duplicateScans);
            return base.GetCronJobsWithDuplicateLiveJobs(skip, take, cancellationToken);
        }

        public override Task<IEnumerable<CronJob>> GetCronJobsWithoutLiveJob(int skip = 0, int take = 50, CancellationToken cancellationToken = default)
        {
            Interlocked.Increment(ref _withoutLiveJobScans);
            return base.GetCronJobsWithoutLiveJob(skip, take, cancellationToken);
        }
    }

    Establish context = async () =>
    {
        CountedJobHandler.Reset();
        _seed = new DefaultTestServer(role: Roles.Worker);
        await _seed.Setup();
        //(a new cron: not synced yet. Not MinValue.ToUniversalTime(), which is a few minutes after it on a machine whose time zone is not UTC)
        var never = DateTime.SpecifyKind(DateTime.MinValue, DateTimeKind.Utc);
        var yesterday = DateTime.UtcNow.AddDays(-1);

        CronJob Cron(string name, string cron, DateTime synced)
        {
            var result = TakenNextJob.Cron(name);
            result.Cron = cron;
            result.LastTimeJobSynced = synced;
            return result;
        }

        //step 1, new crons: a broken one in front of a good one
        await _seed.Seed(Cron("a-broken-new", Broken, never));
        await _seed.Seed(Cron("b-good-new", "0 3 * * *", never));
        //step 2, crons without a live job: a broken one in front of a good one
        await _seed.Seed(Cron("c-broken", Broken, yesterday), Job("c-broken-0", "c-broken", yesterday, dead: true, attempts: 4));
        await _seed.Seed(Cron("d-good", "0 3 * * *", yesterday), Job("d-good-0", "d-good", yesterday, dead: true, attempts: 4));
        //step 3, extra jobs: a cron whose two jobs are due and running (they stay), and one whose extra job is not due
        await _seed.Seed(Cron("hold-e", "0 3 * * *", yesterday),
            Job("hold-e-a", "hold-e", DateTime.UtcNow.AddMinutes(-5)), Job("hold-e-b", "hold-e", DateTime.UtcNow.AddMinutes(-4)));
        await _seed.Seed(Cron("f-extra", "0 3 * * *", yesterday), Job("f-extra-a", "f-extra", Tomorrow), Job("f-extra-b", "f-extra", Tomorrow.AddHours(1)));

        _testServer = new DefaultTestServer(data: TestData.Keep);
        _testServer.OverrideServices(services =>
        {
            services.RemoveAll<ICrontab>();
            services.AddSingleton<ICrontab, CrontabWhichThrows>();
            services.RemoveAll<ISession>();
            services.AddScoped<Laters.Data.Marten.Session>();
            services.AddScoped<ISession>(sp => new CountingSession(sp.GetRequiredService<Laters.Data.Marten.Session>()));
        });
    };

    Because of = async () =>
    {
        await _testServer.Setup();
        await Rig.Wait(() => _testServer.Leader.IsLeader);
        await Task.Delay(TimeSpan.FromSeconds(6));

        foreach (var cron in new[] { "a-broken-new", "b-good-new", "c-broken", "d-good", "hold-e", "f-extra" })
        {
            _jobs[cron] = await _testServer.JobsOf(cron);
        }
        CountedJobHandler.Release();
    };

    It should_give_the_good_new_cron_its_job = () =>
        PAssert.IsTrue(() => _jobs["b-good-new"].Live() == 1);

    It should_heal_the_good_cron_after_the_broken_one = () =>
        PAssert.IsTrue(() => _jobs["d-good"].Live() == 1);

    It should_go_on_to_remove_the_extra_job = () =>
        PAssert.IsTrue(() => _jobs["f-extra"].Live() == 1 && _jobs["f-extra"].Single(x => !x.DeadLettered).Id == "f-extra-a");

    It should_leave_the_running_jobs_alone = () =>
        PAssert.IsTrue(() => _jobs["hold-e"].Live() == 2);

    It should_not_ask_for_the_same_page_for_ever = () =>
        PAssert.IsTrue(() => _storage.CronScans < 60 && _withoutLiveJobScans < 60 && _duplicateScans < 20);

    Cleanup after = () =>
    {
        CountedJobHandler.Release();
        _testServer?.Dispose();
        _seed?.Dispose();
    };
}
