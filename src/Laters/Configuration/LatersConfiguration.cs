namespace Laters.Configuration;

using System.ComponentModel.DataAnnotations;

/// <summary>
/// setup
/// </summary>
public class LatersConfiguration
{
    /// <summary>
    /// the length of time a leader has before it checks in
    /// letting all other potential leaders its still alive
    /// </summary>
    public int LeaderTimeToLiveInSeconds { get; set; } = 5;

    /// <summary>
    /// How often to check if the leader is still alive or elect a new one
    /// </summary>
    public int CheckLeaderInSeconds {get; set;} = 3;
    
    /// <summary>
    /// this is the location of the lb which will point at all the workers.
    /// </summary>
    [Required(AllowEmptyStrings = false)]
    public string? WorkerEndpoint { get; set; }

    /// <summary>
    /// this is the max size of the in memory queue, for items ready to be processed
    /// </summary>
    public int InMemoryWorkerQueueMax { get; set; } = 45;

    /// <summary>
    /// the number of items to process at the same time.
    /// </summary>
    public int NumberOfProcessingThreads { get; set; } = 10;

    /// <summary>
    /// allow private certs for worker endpoints
    /// </summary>
    public bool AllowPrivateCert { get; set; }

    /// <summary>
    /// this allows you to throttle particular jobs
    /// </summary>
    public Dictionary<string, RateWindow> Windows { get; set; } = new();
    
    /// <summary>
    /// this is the role of this instance.
    /// </summary>
    public Roles Role { get; set; } = Roles.All;

    
    /// <summary>
    /// how long to wait before checking the DB for jobs
    /// </summary>
    public int CheckDatabaseInSeconds { get; set; } = 3;

    /// <summary>
    /// set how often the leader reads the job counts from the storage for the <c>laters.jobs.ready</c>, <c>laters.jobs.scheduled</c>
    /// and <c>laters.jobs.deadletter</c> gauges (at least <see cref="MinimumCheckTelemetryInSeconds"/>, the application does not
    /// start otherwise). The wait starts when the previous read has finished, so two reads never overlap. Reading costs one scan
    /// of the job table (there is no index for it): turn the gauges off with <see cref="EnableStorageMetrics"/>, or raise
    /// this, when the table is big.
    /// </summary>
    public int CheckTelemetryInSeconds { get; set; } = 15;

    /// <summary>
    /// the shortest <see cref="CheckTelemetryInSeconds"/> allowed
    /// </summary>
    public const int MinimumCheckTelemetryInSeconds = 5;

    /// <summary>
    /// if the leader reads the job counts from the storage for the ready, scheduled and dead letter gauges
    /// (default true). When false nothing is read, and the three gauges report nothing.
    /// </summary>
    public bool EnableStorageMetrics { get; set; } = true;
    
    /// <summary>
    /// how long to wait before a failed job is retried (exponential back off with jitter, a floor and a cap)
    /// </summary>
    public RetryConfiguration Retry { get; set; } = new();

    /// <summary>
    /// this will make use of the in process client, helps with testing or only hosting a single instance of your service. (Experimental)
    /// </summary>
    public bool UseInProcessClient { get; set; } = false;

    /// <summary>
    /// check the settings which are only found out when the leader runs, Laters does this when the application starts
    /// </summary>
    /// <exception cref="InvalidTelemetryConfigurationException">a setting cannot be used (the message says which, and why)</exception>
    public void ValidateTelemetry()
    {
        if (EnableStorageMetrics && CheckTelemetryInSeconds < MinimumCheckTelemetryInSeconds)
        {
            throw new InvalidTelemetryConfigurationException(new[]
            {
                $"{nameof(CheckTelemetryInSeconds)} must be at least {MinimumCheckTelemetryInSeconds} seconds, " +
                $"or turn the gauges off with {nameof(EnableStorageMetrics)} (was {CheckTelemetryInSeconds})"
            });
        }
    }
    
}