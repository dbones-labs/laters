namespace Laters.ClientProcessing.Middleware;

using Data;
using Infrastructure.Cron;
using Models;

/// <summary>
/// what became of the next job of a cron
/// </summary>
public enum NextJobOutcome
{
    /// <summary>no job had its id: it was stored</summary>
    Stored,

    /// <summary>a live job (waiting, retrying, kept) already has its id: there is nothing to store</summary>
    AlreadyThere,

    /// <summary>a dead letter had its id: the dead letter was replaced in place by the next job, so it cannot hold the cron's future</summary>
    ReplacedDeadLetter
}

/// <summary>
/// stores the next job of a cron once a job of it has run (<see cref="CronAction{T}"/>) or has run out of retries
/// (<see cref="FailureAction{T}"/>). The next job has the id <see cref="CronJob.GetNextJobAfter"/> gives it, so a row with that id can
/// already be there (the job ran twice, or a dead lettered job was revived). That must never stop the job from completing, or the
/// handler would be run again for it: the id is looked at first, and what is found decides.
/// </summary>
/// <remarks>
/// A live job with that id IS the next job: nothing to store. A dead letter is not a job which will ever run: it is replaced in
/// place (the same row, so the cron cannot end without a live job). The look and the store are in one transaction with the rest of the
/// session; two nodes which both find the id free still conflict at the commit, and the one which loses has been told by the other's
/// commit that the job is done (it deleted it).
/// </remarks>
public static class NextJobOfCron
{
    /// <summary>
    /// make sure the cron has the job which follows <paramref name="completedJobId"/>
    /// </summary>
    /// <param name="session">the session the changes are saved with</param>
    /// <param name="cronJob">the cron</param>
    /// <param name="crontab">works out when the next job is due</param>
    /// <param name="completedJobId">the job which is done</param>
    /// <param name="cancellationToken">cancellation token</param>
    /// <returns>the next job (the one stored, or the one which was there) and what was done</returns>
    public static async Task<(Job Job, NextJobOutcome Outcome)> Ensure(
        ISession session,
        CronJob cronJob,
        ICrontab crontab,
        string completedJobId,
        CancellationToken cancellationToken = default)
    {
        var next = cronJob.GetNextJobAfter(crontab, completedJobId);
        var existing = await session.GetById<Job>(next.Id, cancellationToken);

        if (existing is null)
        {
            session.Store(next);
            return (next, NextJobOutcome.Stored);
        }

        if (!existing.DeadLettered)
        {
            return (existing, NextJobOutcome.AlreadyThere);
        }

        //the row which was loaded is changed (it carries the version the save checks), not a new row with its id stored over it
        existing.DeadLettered = false;
        existing.Attempts = 0;
        existing.LastAttempted = default;
        existing.ScheduledFor = next.ScheduledFor;
        existing.JobType = next.JobType;
        existing.Payload = next.Payload;
        existing.Headers = next.Headers;
        existing.ParentCron = next.ParentCron;
        existing.MaxRetries = next.MaxRetries;
        existing.TimeToLiveInSeconds = next.TimeToLiveInSeconds;
        existing.RetryInitialDelayInSeconds = next.RetryInitialDelayInSeconds;
        existing.RetryMaxDelayInSeconds = next.RetryMaxDelayInSeconds;
        existing.WindowName = next.WindowName;
        existing.TraceId = null;
        session.Store(existing);
        return (existing, NextJobOutcome.ReplacedDeadLetter);
    }
}
