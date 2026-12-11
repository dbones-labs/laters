namespace Laters.Configuration;

using System.ComponentModel.DataAnnotations;

/// <summary>
/// setup
/// </summary>
public class LatersConfiguration
{
    /// <summary>
    /// the length of time a leader has before it checks in
    /// letting all other potential leaders its still alive. The leader acts for 80% of it (see
    /// <see cref="CheckLeaderInSeconds"/>); must be more than 0 (the application does not start otherwise).
    /// </summary>
    public int LeaderTimeToLiveInSeconds { get; set; } = 5;

    /// <summary>
    /// How often every instance reads the leader record to check if the leader is still alive or elect a new one, and how often
    /// the leader renews its lease (one write of the leader record each time, so 1 write a second by the leader with the default,
    /// and 1 read a second by every instance; with 3 it was one write every 3 seconds). It must be more than 0 and shorter than
    /// 80% of <see cref="LeaderTimeToLiveInSeconds"/>, otherwise the leader could not renew its lease in time and would not lead
    /// (the application does not start otherwise, see <see cref="ValidateLeader"/>). The shorter it is, the less a slow
    /// renewal (a busy database, a long garbage collection) costs: with 5 seconds to live, a check every 3 seconds makes a
    /// healthy single instance pause when one renewal takes more than about a second, a check every second does not.
    /// </summary>
    public int CheckLeaderInSeconds {get; set;} = 1;
    
    /// <summary>
    /// how often a loop of Laters (the election, the poll, the crons, the metrics) which keeps failing says so (default 60): the
    /// first failure is logged with its exception, then one line (an error, no stack trace) each this many seconds while it goes on,
    /// then one line when it works again
    /// </summary>
    public int FailureSummaryIntervalInSeconds { get; set; } = 60;

    /// <summary>
    /// <see cref="FailureSummaryIntervalInSeconds"/> as a time (never less than a second)
    /// </summary>
    public TimeSpan FailureSummaryInterval => TimeSpan.FromSeconds(Math.Max(FailureSummaryIntervalInSeconds, 1));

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
    /// check the leader election settings, Laters does this when the application starts: <see cref="LeaderTimeToLiveInSeconds"/>
    /// and <see cref="CheckLeaderInSeconds"/> must be more than 0, and the check must be shorter than 80% of the time to live
    /// (the leader acts for 80% of its lease, and renews it on every check). Settings which are not, stop or starve the processing
    /// without an error (a time to live of 0: nothing is ever processed; 5 and 30: the leader leads 14% of the time).
    /// </summary>
    /// <exception cref="InvalidLeaderConfigurationException">a setting cannot be used (the message says which, their values and a valid pair)</exception>
    public void ValidateLeader()
    {
        var problems = new List<string>();
        var valid = $"for example {nameof(LeaderTimeToLiveInSeconds)} 5 and {nameof(CheckLeaderInSeconds)} 1 (the defaults)";
        //the check must be shorter than 80% of the time to live: 5 * check < 4 * time to live (whole seconds, no rounding)
        var longest = (int)Math.Max((4L * LeaderTimeToLiveInSeconds - 1) / 5, 0);

        if (LeaderTimeToLiveInSeconds <= 0)
        {
            problems.Add($"{nameof(LeaderTimeToLiveInSeconds)} must be more than 0 (was {LeaderTimeToLiveInSeconds}, with {nameof(CheckLeaderInSeconds)} {CheckLeaderInSeconds}): the leader would never lead; {valid}");
        }

        if (CheckLeaderInSeconds <= 0)
        {
            problems.Add($"{nameof(CheckLeaderInSeconds)} must be more than 0 (was {CheckLeaderInSeconds}, with {nameof(LeaderTimeToLiveInSeconds)} {LeaderTimeToLiveInSeconds}): {valid}");
        }

        if (LeaderTimeToLiveInSeconds > 0 && CheckLeaderInSeconds > 0
            && 5L * CheckLeaderInSeconds >= 4L * LeaderTimeToLiveInSeconds)
        {
            var pair = longest >= 1
                ? $"{nameof(LeaderTimeToLiveInSeconds)} {LeaderTimeToLiveInSeconds} needs {nameof(CheckLeaderInSeconds)} between 1 and {longest}"
                : $"{nameof(LeaderTimeToLiveInSeconds)} {LeaderTimeToLiveInSeconds} is too short for any check, use at least 2";
            problems.Add(
                $"{nameof(CheckLeaderInSeconds)} ({CheckLeaderInSeconds}) must be shorter than 80% of {nameof(LeaderTimeToLiveInSeconds)} " +
                $"({LeaderTimeToLiveInSeconds}, so shorter than {LeaderTimeToLiveInSeconds * ServerProcessing.LeaderContext.ActingFractionOfTheLease:0.#} seconds): " +
                $"the leader could not renew its lease in time and would not lead; {pair}, {valid}");
        }

        if (problems.Count > 0) throw new InvalidLeaderConfigurationException(problems);
    }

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