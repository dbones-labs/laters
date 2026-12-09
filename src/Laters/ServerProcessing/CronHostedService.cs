namespace Laters.ServerProcessing;

using Laters.Configuration;
using Laters.ServerProcessing.Triggers;
using Laters.Models;
using Laters.Infrastructure;
using Laters.Data;

/// <summary>
/// this is to ensure that the CronJobs have and instance of a job.
/// </summary>
/// <remarks>
/// a cron which was just set up is given its first job. A cron which has no job left to run (its last job was dead lettered by a
/// version which did not queue the next one, or the job was deleted) is given its next job, when this instance becomes the leader and
/// then every <see cref="HealInterval"/>: the cron would otherwise never run again.
/// </remarks>
public class EnsureJobInstancesForCron : IDisposable
{
    readonly LeaderContext _leaderContext;
    readonly IServiceProvider _serviceProvider;
    readonly LatersConfiguration _configuration;
    readonly ILogger<EnsureJobInstancesForCron> _logger;
    readonly ContinuousLambda _populateLambda;
    DateTime? _lastLookForCronsWithoutAJob;

    /// <summary>
    /// how often the leader looks for crons which have no job left to run (it also does when it becomes the leader)
    /// </summary>
    public static readonly TimeSpan HealInterval = TimeSpan.FromMinutes(5);

    /// <summary>
    /// create a new instance of the EnsureJobInstancesForCron
    /// </summary>
    /// <param name="leaderContext"></param>
    /// <param name="serviceProvider"></param>
    /// <param name="configuration"></param>
    /// <param name="logger"></param>
    public EnsureJobInstancesForCron(
        LeaderContext leaderContext,
        IServiceProvider serviceProvider,
        LatersConfiguration configuration,
        ILogger<EnsureJobInstancesForCron> logger)
    {
        _leaderContext = leaderContext;
        _serviceProvider = serviceProvider;
        _configuration = configuration;
        _logger = logger;

        var trigger = new TimeTrigger(TimeSpan.FromSeconds(_configuration.CheckDatabaseInSeconds));

        _populateLambda =
            new ContinuousLambda(nameof(EnsureJobInstances), async () => await EnsureJobInstances(), trigger, logger: _logger,
                summaryInterval: _configuration.FailureSummaryInterval, isActive: () => _leaderContext.IsLeader);
    }


    /// <summary>
    /// start the EnsureJobInstancesForCron
    /// </summary>
    /// <param name="cancellationToken"></param>
    public void Initialize(CancellationToken cancellationToken)
    {
        _logger.LogInformation("Initialize the CronJob Sync component");
        _populateLambda.Start(cancellationToken);
    }

    /// <summary>
    /// ensure that CronJobs have an instance of a job.
    /// </summary>
    /// <param name="cancellationToken">dis</param>
    protected virtual async Task EnsureJobInstances(CancellationToken cancellationToken = default)
    {
        if (!_leaderContext.IsLeader)
        {
            //the next time we lead, look at all the crons again
            _lastLookForCronsWithoutAJob = null;
            return;
        }

        await EnsureJobInstancesForNewCrons();

        var now = SystemDateTime.UtcNow;
        if (_lastLookForCronsWithoutAJob is { } last && now - last < HealInterval) return;
        _lastLookForCronsWithoutAJob = now;

        await EnsureJobInstancesForCronsWithoutAJobLeft();
        await RemoveDuplicateJobsOfCrons();
    }

    async Task EnsureJobInstancesForNewCrons()
    {
        List<CronJob> cronJobs = new();
        do
        {

            using var scope = _serviceProvider.CreateScope();
            var session = scope.ServiceProvider.GetRequiredService<Data.ISession>();
            var schedule = scope.ServiceProvider.GetRequiredService<IAdvancedSchedule>();
            cronJobs = (await session.GetGlobalCronJobsWithOutJob(0, 50)).ToList();
            
            foreach (var cronJob in cronJobs)
            {
                schedule.ForLaterNext(cronJob);
                cronJob.LastTimeJobSynced = SystemDateTime.UtcNow;
            }

            await session.SaveChanges();

        } while (cronJobs.Count != 0);

    }

    /// <summary>
    /// give the crons which have no job left to run their next job. Two instances doing this at once (a leader which has not
    /// noticed yet that it lost the lease) cannot both succeed: the second save fails with a <see cref="ConcurrencyException"/>.
    /// </summary>
    async Task EnsureJobInstancesForCronsWithoutAJobLeft()
    {
        List<CronJob> cronJobs;
        do
        {
            using var scope = _serviceProvider.CreateScope();
            var session = scope.ServiceProvider.GetRequiredService<Data.ISession>();
            var schedule = scope.ServiceProvider.GetRequiredService<IAdvancedSchedule>();
            cronJobs = (await session.GetCronJobsWithoutLiveJob(0, 50)).ToList();

            foreach (var cronJob in cronJobs)
            {
                _logger.LogWarning("cron {CronJob} has no job left to run, queueing its next job", cronJob.Id);
                schedule.ForLaterNext(cronJob);
                cronJob.LastTimeJobSynced = SystemDateTime.UtcNow; //(also the version check)
            }

            try
            {
                await session.SaveChanges();
            }
            catch (ConcurrencyException)
            {
                _logger.LogInformation("another instance has queued the next job of the crons, nothing to do");
                return;
            }
        } while (cronJobs.Count != 0);
    }

    /// <summary>
    /// a cron which has more than one live job (a second chain, from a dispatch which was repeated or two leaders which both gave
    /// it a job) keeps only the job which is due first: the others are removed. Two instances doing this at once cannot both
    /// succeed (the cron is saved with the jobs: the second save fails with a <see cref="ConcurrencyException"/>).
    /// </summary>
    async Task RemoveDuplicateJobsOfCrons()
    {
        //(a page is empty once its crons are repaired; the number of rounds is bounded in case a storage never repairs them)
        for (var round = 0; round < 100; round++)
        {
            using var scope = _serviceProvider.CreateScope();
            var session = scope.ServiceProvider.GetRequiredService<Data.ISession>();
            var cronJobs = (await session.GetCronJobsWithDuplicateLiveJobs(0, 50)).ToList();
            if (cronJobs.Count == 0) return;

            foreach (var cronJob in cronJobs)
            {
                var live = await session.GetLiveJobsOfCron(cronJob.Id);
                if (live.Count < 2) continue;

                var keep = live[0];
                var remove = live.Skip(1).ToList();
                _logger.LogWarning(
                    "cron {CronJob} has {Count} live jobs, keeping {Kept} (due {Due}) and removing {Removed}",
                    cronJob.Id, live.Count, keep.Id, keep.ScheduledFor, string.Join(", ", remove.Select(x => x.Id)));

                foreach (var job in remove) session.Delete<Job>(job.Id);
                cronJob.LastTimeJobSynced = SystemDateTime.UtcNow; //(also the version check)
            }

            try
            {
                await session.SaveChanges();
            }
            catch (ConcurrencyException)
            {
                _logger.LogInformation("another instance has repaired the jobs of the crons, nothing to do");
                return;
            }
        }
    }

    /// <summary>
    /// stops the loop (it would otherwise outlive a disposed host)
    /// </summary>
    public void Dispose()
    {
        _populateLambda.Dispose();
    }
}