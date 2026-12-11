namespace Laters.ClientProcessing.Middleware;

using Data;
using Infrastructure.Cron;
using Models;
using Dbones.Pipes;

/// <summary>
/// this will create a new job based on the parent cron job
/// </summary>
/// <typeparam name="T">the type of the job</typeparam>
public class CronAction<T> : IProcessAction<T>
{
    readonly ISession _session;
    readonly ICrontab _crontab;
    readonly ILogger<CronAction<T>> _logger;

    /// <summary>
    ///  this will create a new job based on the parent cron job
    /// </summary>
    /// <param name="session">database session</param>
    /// <param name="crontab">the crontab implementation</param>
    /// <param name="logger">logger</param>
    public CronAction(
        ISession session, 
        ICrontab crontab,
        ILogger<CronAction<T>> logger)
    {
        _session = session;
        _crontab = crontab;
        _logger = logger;
    }
    
    /// <inheritdoc />
    public async Task Execute(JobContext<T> context, Next<JobContext<T>> next)
    {
        context.CancellationToken.ThrowIfCancellationRequested();       

        await next(context);
        
        var job = context.Job;

        //not part of a cron job
        if(job?.ParentCron is null) 
        { 
            return; 
        }

        var cronJob = await _session.GetById<CronJob>(job.ParentCron);
        if(cronJob is null) 
        {
            //the cron was removed (forgotten) while this job was waiting or running. The handler has run, and its result stands:
            //throwing now would run it again for every retry. No cron, no next job.
            _logger.LogWarning(
                "Completed job {completedJob}, its parent cron job {parentCronJob} is gone: no new job",
                context.JobId,
                job.ParentCron);
            return;
        }

        //(the next job can already be there: that is not an error, the handler has run and this job completes)
        var (nextJob, outcome) = await NextJobOfCron.Ensure(_session, cronJob, _crontab, job.Id, context.CancellationToken);

        if (outcome == NextJobOutcome.AlreadyThere)
        {
            _logger.LogInformation("Completed job {completedJob}, parent cron job {parentCronJob}, its next job {newJob} already exists: nothing to store",
                context.JobId,
                cronJob.Id,
                nextJob.Id);
            return;
        }

        _logger.LogInformation("Completed job {completedJob}, parent cron job {parentCronJob}, new job {newJob}",
            context.JobId,
            cronJob.Id,
            nextJob.Id);
    }
}
