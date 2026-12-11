namespace Laters.Data;

/// <summary>
/// the number of jobs in each state, for each job type, read together (see <see cref="ITelemetrySession.GetJobCounts"/>).
/// every job type which has a job has an entry in each list (0 when it has none in that state), so a gauge goes
/// to 0 instead of vanishing.
/// </summary>
public class JobCounts
{
    /// <summary>
    /// the jobs which are due and not dead lettered
    /// </summary>
    public List<JobCounter> Ready { get; set; } = new();

    /// <summary>
    /// the jobs which are not dead lettered (due or not)
    /// </summary>
    public List<JobCounter> Scheduled { get; set; } = new();

    /// <summary>
    /// the jobs which are dead lettered
    /// </summary>
    public List<JobCounter> Deadlettered { get; set; } = new();
}
