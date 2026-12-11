namespace Laters.Data;

/// <summary>
/// get telemetry data from the storage
/// </summary>
public interface ITelemetrySession
{
    /// <summary>
    /// get the number of jobs which are waiting to be processed
    /// </summary>
    /// <returns>Counters</returns>
    Task<List<JobCounter>> GetReadyJobs();

    /// <summary>
    /// get the total number of jobs which are scheduled
    /// </summary>
    /// <returns>Counters</returns>
    Task<List<JobCounter>> GetScheduledJobs();

    /// <summary>
    /// the the number of jobs which have been deadlettered
    /// </summary>
    /// <returns>Counters</returns>
    Task<List<JobCounter>> GetDeadletterJobs();

    /// <summary>
    /// the number of jobs in each state, for each job type. This is what the metrics runner calls: an implementation
    /// should read the storage once (every query reads the whole job table, there is no index on these columns), the
    /// default calls the three methods above.
    /// </summary>
    /// <returns>the counters</returns>
    async Task<JobCounts> GetJobCounts() =>
        new()
        {
            Ready = await GetReadyJobs(),
            Scheduled = await GetScheduledJobs(),
            Deadlettered = await GetDeadletterJobs()
        };
}
