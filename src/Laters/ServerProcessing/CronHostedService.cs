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

    /// <summary>
    /// the crons which could not be given a job (their expression cannot be worked out), and when this was last tried: they are
    /// left alone (and not logged again) for <see cref="HealInterval"/>, the other crons are not held up by them
    /// </summary>
    readonly Dictionary<string, DateTime> _cronsWhichFailed = new();

    /// <summary>
    /// give the cron its next job. A cron which cannot be given one (for example its expression is not valid, or the crontab
    /// cannot work out when it is due) is logged once, and does not stop the others from being given theirs.
    /// </summary>
    /// <returns>if the cron was given its next job; false: it was not, and stays as it was</returns>
    bool TryQueueNextJob(IAdvancedSchedule schedule, CronJob cronJob)
    {
        var now = SystemDateTime.UtcNow;
        if (_cronsWhichFailed.TryGetValue(cronJob.Id, out var failedAt) && now - failedAt < HealInterval) return false;

        try
        {
            schedule.ForLaterNext(cronJob);
            _cronsWhichFailed.Remove(cronJob.Id);
            return true;
        }
        catch (Exception exception)
        {
            _cronsWhichFailed[cronJob.Id] = now;
            _logger.LogError(exception,
                "cron {CronJob} ({Cron}) cannot be given its next job, it is left as it is and tried again in {Minutes} minutes: {Message}",
                cronJob.Id, cronJob.Cron, HealInterval.TotalMinutes, exception.Message);
            return false;
        }
    }

    async Task EnsureJobInstancesForNewCrons()
    {
        List<CronJob> cronJobs;
        var skip = 0; //(a cron which failed is still in the list, the others are not once they are saved)
        do
        {
            using var scope = _serviceProvider.CreateScope();
            var session = scope.ServiceProvider.GetRequiredService<Data.ISession>();
            var schedule = scope.ServiceProvider.GetRequiredService<IAdvancedSchedule>();
            cronJobs = (await session.GetGlobalCronJobsWithOutJob(skip, 50)).ToList();

            foreach (var cronJob in cronJobs)
            {
                if (TryQueueNextJob(schedule, cronJob))
                {
                    cronJob.LastTimeJobSynced = SystemDateTime.UtcNow;
                }
                else
                {
                    skip++;
                }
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
        var skip = 0; //(a cron which failed is still in the list, the others are not once they are saved)
        do
        {
            using var scope = _serviceProvider.CreateScope();
            var session = scope.ServiceProvider.GetRequiredService<Data.ISession>();
            var schedule = scope.ServiceProvider.GetRequiredService<IAdvancedSchedule>();
            cronJobs = (await session.GetCronJobsWithoutLiveJob(skip, 50)).ToList();

            foreach (var cronJob in cronJobs)
            {
                if (TryQueueNextJob(schedule, cronJob))
                {
                    _logger.LogWarning("cron {CronJob} has no job left to run, queued its next job", cronJob.Id);
                    cronJob.LastTimeJobSynced = SystemDateTime.UtcNow; //(also the version check)
                }
                else
                {
                    skip++;
                }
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
    /// it a job) keeps only the job which is due first: the others are removed, if they are not due yet (see below). Two instances doing this at once cannot both
    /// succeed (the cron is saved with the jobs: the second save fails with a <see cref="ConcurrencyException"/>).
    /// </summary>
    async Task RemoveDuplicateJobsOfCrons()
    {
        //(a page is empty once its crons are repaired; the number of rounds is bounded in case a storage never repairs them;
        //a cron which was left alone, because its extra jobs are due, is still in the list: it is skipped)
        var skip = 0;
        for (var round = 0; round < 100; round++)
        {
            using var scope = _serviceProvider.CreateScope();
            var session = scope.ServiceProvider.GetRequiredService<Data.ISession>();
            var cronJobs = (await session.GetCronJobsWithDuplicateLiveJobs(skip, 50)).ToList();
            if (cronJobs.Count == 0) return;

            foreach (var cronJob in cronJobs)
            {
                var live = await session.GetLiveJobsOfCron(cronJob.Id);
                if (live.Count < 2) continue;

                //Nothing marks a job as sent to a worker, so a job which is DUE may be running right now: it is never removed
                //(removing it would not stop it, and its completion would store a second next job). Only a job which is not due yet
                //cannot have been sent. Two jobs which are both due are both kept: each stores its own next job when it completes,
                //and the next pass removes the later of those, which is not due.
                var now = SystemDateTime.UtcNow;
                var keep = live[0];
                //the job which follows a live job is not a second chain: that job, when it completes (or is dead lettered), finds it
                //and stores nothing. It may be doing so now, having read it: removing it would let both saves succeed and leave the
                //cron without a job. Whether that job is due does not matter (a worker may have been sent it since it was read)
                var nextOfLiveJobs = live.Select(x => cronJob.NextJobIdAfter(x.Id)).ToHashSet();
                var remove = live.Skip(1).Where(x => x.ScheduledFor > now && !nextOfLiveJobs.Contains(x.Id)).ToList();
                if (remove.Count == 0)
                {
                    skip++;
                    continue;
                }

                _logger.LogWarning(
                    "cron {CronJob} has {Count} live jobs, keeping {Kept} (due {Due}) and removing {Removed} (not due yet)",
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