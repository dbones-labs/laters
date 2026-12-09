namespace Laters;

public class QualityDelivery
{
    /// <summary>
    /// the total times a job instance will be retried before it is dead-lettered
    /// </summary>
    public int MaxRetries { get; set; } = 3;
    
    /// <summary>
    /// the maximum time we have in order to have completed the job
    /// (do not confuse with a timeout)
    /// </summary>
    /// <remarks>
    /// stored with the job, but not acted on: Laters does not delete or dead-letter a job when this time has passed
    /// (a job which is being retried is kept until it succeeds or is dead-lettered by <see cref="MaxRetries"/>)
    /// </remarks>
    public int? TimeToLiveInSeconds { get; set; } = 300;
    
    /// <summary>
    /// will default to the global rate limit.
    /// </summary>
    public string? WindowName { get; set; }

    /// <summary>
    /// overrides <see cref="Configuration.RetryConfiguration.InitialDelayInSeconds"/> for this job,
    /// null (the default) uses the configuration
    /// </summary>
    public double? RetryInitialDelayInSeconds { get; set; }

    /// <summary>
    /// overrides <see cref="Configuration.RetryConfiguration.MaxDelayInSeconds"/> for this job,
    /// null (the default) uses the configuration
    /// </summary>
    public double? RetryMaxDelayInSeconds { get; set; }
}