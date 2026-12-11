namespace Laters.ClientProcessing.Middleware;

using Configuration;
using Data;
using Dbones.Pipes;
using Infrastructure;
using Infrastructure.Cron;
using Models;

/// <summary>
/// this is the catch all error handler, where we handle if we requeue
/// the job
/// </summary>
/// <typeparam name="T">the job type</typeparam>
public class FailureAction<T> : IProcessAction<T>
{
    readonly IServiceProvider _serviceProvider;
    readonly LatersConfiguration _configuration;
    readonly RetryBackoff _retryBackoff;
    readonly ILogger<FailureAction<T>> _logger;

    /// <summary>
    /// this is the catch all error handler, where we handle if we requeue
    /// </summary>
    /// <param name="serviceProvider">scoped ioc provider</param>
    /// <param name="configuration">the laters configuration, for the retry back off</param>
    /// <param name="retryBackoff">calculates when the job is retried</param>
    /// <param name="logger">well its a logger that we will use</param>
    public FailureAction(
        IServiceProvider serviceProvider,
        LatersConfiguration configuration,
        RetryBackoff retryBackoff,
        ILogger<FailureAction<T>> logger)
    {
        _serviceProvider = serviceProvider;
        _configuration = configuration;
        _retryBackoff = retryBackoff;
        _logger = logger;
    }

    /// <summary>
    /// this is the catch all error handler, where we handle if we requeue
    /// (resolves the configuration and the retry back off from the provider)
    /// </summary>
    /// <param name="serviceProvider">scoped ioc provider</param>
    /// <param name="logger">well its a logger that we will use</param>
    public FailureAction(
        IServiceProvider serviceProvider,
        ILogger<FailureAction<T>> logger)
        : this(
            serviceProvider,
            serviceProvider.GetService<LatersConfiguration>() ?? new LatersConfiguration(),
            serviceProvider.GetService<RetryBackoff>() ?? new RetryBackoff(),
            logger)
    {
    }
    
    /// <inheritdoc />
    public async Task Execute(JobContext<T> context, Next<JobContext<T>> next)
    {
        try
        {
            context.CancellationToken.ThrowIfCancellationRequested();
            await next(context);
        }
        catch (JobNotFoundException)
        {
            //the job has been processed or does not exist
            //there is nothing to process
        }
        catch (Exception)
        {
            _logger.LogInformation("marking job as failed");
            // we need a clean session
            using var failureScope =  _serviceProvider.CreateScope();
            var session = failureScope.ServiceProvider.GetRequiredService<ISession>();
            var job = await session.GetById<Job>(context.JobId)
                      ?? throw new JobNotFoundException(context.JobId);
            
            var now = SystemDateTime.UtcNow;
            job.Attempts++;
            job.LastAttempted = now;
            
            if (job.Attempts > job.MaxRetries)
            {
                //we have reached our limit
                job.DeadLettered = true;
                _logger.DeadLettered();

                //a cron must always produce its next occurrence, whatever became of this one. Saved with the dead letter
                //(one transaction), so there is never a time without a job, and never two
                await QueueNextCronJob(failureScope.ServiceProvider, session, job);
            }
            else
            {
                var delay = _retryBackoff.NextDelay(
                    job.Attempts,
                    _configuration.Retry,
                    job.RetryInitialDelayInSeconds,
                    job.RetryMaxDelayInSeconds);
                job.ScheduledFor = now.Add(delay);
                
                _logger.Requeueing(job.Attempts, job.ScheduledFor);
            }
            
            //update any un saved changes.
            await session.SaveChanges();
            
            throw;
        }
    }

    async Task QueueNextCronJob(IServiceProvider provider, ISession session, Job job)
    {
        if (job.ParentCron is null) return;

        try
        {
            var crontab = provider.GetService<ICrontab>();
            var cronJob = await session.GetById<CronJob>(job.ParentCron);
            if (crontab is null || cronJob is null)
            {
                //the cron was removed (or there is nothing to work out when it is next due), nothing to carry on
                _logger.LogWarning("dead lettered job {JobId} of cron {CronJob}, which has no next job: the cron is gone", job.Id, job.ParentCron);
                return;
            }

            //(the next job can already be there: the dead letter is saved all the same)
            var (next, outcome) = await NextJobOfCron.Ensure(session, cronJob, crontab, job.Id);
            if (outcome == NextJobOutcome.AlreadyThere)
            {
                _logger.LogInformation("dead lettered job {JobId}, parent cron job {CronJob}, its next job {NewJob} already exists: nothing to store", job.Id, cronJob.Id, next.Id);
                return;
            }

            _logger.LogInformation("dead lettered job {JobId}, parent cron job {CronJob}, new job {NewJob}", job.Id, cronJob.Id, next.Id);
        }
        catch (Exception exception)
        {
            //the job must still be dead lettered. The leader finds a cron without a job and gives it one.
            _logger.LogError(exception, "dead lettered job {JobId} of cron {CronJob}: its next job could not be queued", job.Id, job.ParentCron);
        }
    }
}

[LoggerFor(Type = typeof(FailureAction<>), Registry = EventId.FailureActionLogging)]
static partial class FailureActionLogging
{
    [LoggerMessage(201, LogLevel.Warning, "Dead lettered")]
    public static partial void DeadLettered(this ILogger logger);
    
    
    [LoggerMessage(202, LogLevel.Information, "requeue for attempt {number} at {date}")]
    public static partial void Requeueing(this ILogger logger, int number, DateTime date);
}