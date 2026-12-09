namespace Laters.Configuration;

/// <summary>
/// how long to wait before a failed job is processed again: an exponential back off with jitter,
/// kept between a floor (<see cref="MinDelayInSeconds"/>) and a cap (<see cref="MaxDelayInSeconds"/>).
/// <br />delay(attempt) = clamp(InitialDelay * Multiplier^(attempt - 1) * (1 - JitterFactor * random[0..1)), MinDelay, MaxDelay)
/// <br />with the defaults: 5s, 10s, 20s, 40s ... capped at 1 hour, each up to 20% shorter.
/// </summary>
/// <remarks>
/// the number of retries is set per job with <see cref="QualityDelivery.MaxRetries"/>,
/// the initial and max delay can also be overridden per job via <see cref="QualityDelivery"/>.
/// </remarks>
public class RetryConfiguration
{
    /// <summary>
    /// the delay before the first retry (before jitter), each following retry multiplies it by <see cref="Multiplier"/>
    /// </summary>
    public double InitialDelayInSeconds { get; set; } = 5;

    /// <summary>
    /// how much longer each retry waits than the one before it (2 doubles the delay), values below 1 are treated as 1
    /// </summary>
    public double Multiplier { get; set; } = 2;

    /// <summary>
    /// the cap, no retry waits longer than this
    /// </summary>
    public double MaxDelayInSeconds { get; set; } = 3600;

    /// <summary>
    /// the floor, no retry waits less than this (unless <see cref="MaxDelayInSeconds"/> is lower)
    /// </summary>
    public double MinDelayInSeconds { get; set; } = 1;

    /// <summary>
    /// the fraction (0 to 1) of each delay that is randomly taken off, so jobs that failed together
    /// (i.e. the endpoint they call was down) do not all retry at the same moment. 0 turns jitter off.
    /// </summary>
    public double JitterFactor { get; set; } = 0.2;

    /// <summary>
    /// check the settings, Laters does this when the application starts
    /// </summary>
    /// <exception cref="InvalidRetryConfigurationException">a setting cannot be used (the message says which, and why)</exception>
    public void Validate()
    {
        const double max = Laters.ClientProcessing.RetryBackoff.MaxSupportedDelayInSeconds;
        var problems = new List<string>();

        bool Finite(double value) => double.IsFinite(value);

        if (!Finite(InitialDelayInSeconds) || InitialDelayInSeconds < 0 || InitialDelayInSeconds > max)
            problems.Add($"{nameof(InitialDelayInSeconds)} must be from 0 to {max} seconds (was {InitialDelayInSeconds})");

        if (!Finite(MaxDelayInSeconds) || MaxDelayInSeconds <= 0 || MaxDelayInSeconds > max)
            problems.Add($"{nameof(MaxDelayInSeconds)} must be more than 0 and no more than {max} seconds (was {MaxDelayInSeconds})");

        if (!Finite(MinDelayInSeconds) || MinDelayInSeconds < 0)
            problems.Add($"{nameof(MinDelayInSeconds)} must be 0 or more seconds (was {MinDelayInSeconds})");
        else if (Finite(MaxDelayInSeconds) && MinDelayInSeconds > MaxDelayInSeconds)
            problems.Add($"{nameof(MinDelayInSeconds)} ({MinDelayInSeconds}) must not be more than {nameof(MaxDelayInSeconds)} ({MaxDelayInSeconds})");

        if (!Finite(Multiplier) || Multiplier < 1)
            problems.Add($"{nameof(Multiplier)} must be 1 or more (was {Multiplier})");

        if (!Finite(JitterFactor) || JitterFactor < 0 || JitterFactor > 1)
            problems.Add($"{nameof(JitterFactor)} must be from 0 to 1 (was {JitterFactor})");

        if (problems.Count > 0) throw new InvalidRetryConfigurationException(problems);
    }
}
