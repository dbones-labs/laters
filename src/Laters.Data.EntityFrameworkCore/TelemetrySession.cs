namespace Laters.Data.EntityFrameworkCore;

using System.Data;
using Infrastructure;

/// <summary>
/// get telemetry data from the storage
/// </summary>
public class TelemetrySession : ITelemetrySession
{
    readonly LatersQueryDbContext _queryDbContext;

    /// <summary>
    /// create a new instance of <see cref="TelemetrySession"/>
    /// </summary>
    /// <param name="queryDbContext">read sessions</param>
    public TelemetrySession(LatersQueryDbContext queryDbContext)
    {
        _queryDbContext = queryDbContext;
    }

    ///<inheritdoc/>
    public async Task<List<JobCounter>> GetDeadletterJobs() => (await GetJobCounts()).Deadlettered;

    ///<inheritdoc/>
    public async Task<List<JobCounter>> GetReadyJobs() => (await GetJobCounts()).Ready;

    ///<inheritdoc/>
    public async Task<List<JobCounter>> GetScheduledJobs() => (await GetJobCounts()).Scheduled;

    ///<inheritdoc/>
    public Task<JobCounts> GetJobCounts()
    {
        var now = SystemDateTime.UtcNow;

        //one query (one scan of the table), every job type has the three counts
        var rows = _queryDbContext.Jobs
            .GroupBy(x => x.JobType)
            .Select(x => new
            {
                JobType = x.Key,
                Ready = x.Count(j => !j.DeadLettered && j.ScheduledFor <= now),
                Scheduled = x.Count(j => !j.DeadLettered),
                Dead = x.Count(j => j.DeadLettered)
            }).ToList();

        var counts = new JobCounts
        {
            Ready = rows.Select(x => new JobCounter { JobType = x.JobType, Count = x.Ready }).ToList(),
            Scheduled = rows.Select(x => new JobCounter { JobType = x.JobType, Count = x.Scheduled }).ToList(),
            Deadlettered = rows.Select(x => new JobCounter { JobType = x.JobType, Count = x.Dead }).ToList()
        };

        return Task.FromResult(counts);
    }
}
