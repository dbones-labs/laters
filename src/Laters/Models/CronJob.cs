namespace Laters.Models;

using System.ComponentModel.DataAnnotations;
using Infrastructure;
using Infrastructure.Cron;

/// <summary>
/// this is a cron job, which will create a job when the cron is met. 
/// <br />- the ID has to be set by the user, and should be meaningful.
/// </summary>
public class CronJob : JobBase
{
    /// <summary>
    /// when to create a job instance.
    /// </summary>
    [Required(AllowEmptyStrings = false)]
    public virtual string Cron { get; set; } = string.Empty;
    
    /// <summary>
    /// this was setup via the global mechanism, and will be managed via this.
    /// </summary>
    public virtual bool IsGlobal { get; set; }

    /// <summary>
    /// this is the <see cref="DateTime"/> that we last confirmed if there was an active job for this cron.
    /// </summary>
    public virtual DateTime LastTimeJobSynced { get; set; } = DateTime.MinValue.ToUniversalTime();

    /// <summary>
    /// creates a new instance of a <see cref="Job"/> for the <see cref="CronJob"/>
    /// </summary>
    /// <param name="crontab">the instance of the Crontab to use</param>
    /// <returns>the next job to run</returns>
    public virtual Job GetNextJob(ICrontab crontab)
    {
        return GetNextJob(crontab, EntityIdGenerator.NewId());
    }

    /// <summary>
    /// creates the job which follows a job of this <see cref="CronJob"/> which has completed (or was dead lettered). Its id comes
    /// from the cron and the completed job: when the same job is run twice (a dispatch which was repeated, see the lease in the
    /// architecture) both runs store the SAME next job, so there is one next job for each occurrence, not two chains.
    /// </summary>
    /// <param name="crontab">the instance of the Crontab to use</param>
    /// <param name="completedJobId">the id of the job which is done</param>
    /// <returns>the next job to run</returns>
    public virtual Job GetNextJobAfter(ICrontab crontab, string completedJobId)
    {
        return GetNextJob(crontab, NextJobIdAfter(completedJobId));
    }

    /// <summary>
    /// the id of the job which follows <paramref name="completedJobId"/> (see <see cref="GetNextJobAfter"/>)
    /// </summary>
    internal string NextJobIdAfter(string completedJobId) => EntityIdGenerator.IdFor($"{Id}\n{completedJobId}");

    Job GetNextJob(ICrontab crontab, string id)
    {
        return new Job()
        {
            Id = id,
            ScheduledFor = crontab.Next(Cron),
            JobType = JobType,
            Payload = Payload,
            Headers = Headers,
            ParentCron = Id,
            MaxRetries = MaxRetries,
            TimeToLiveInSeconds = TimeToLiveInSeconds,
            RetryInitialDelayInSeconds = RetryInitialDelayInSeconds,
            RetryMaxDelayInSeconds = RetryMaxDelayInSeconds,
            WindowName = WindowName
        };
    }
}

