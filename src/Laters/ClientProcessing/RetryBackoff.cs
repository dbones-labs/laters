namespace Laters.ClientProcessing;

using Configuration;

/// <summary>
/// calculates how long to wait before a failed job is processed again (see <see cref="RetryConfiguration"/>)
/// </summary>
/// <remarks>
/// a pure calculation, the only input that is not passed in is the random source (replaceable for tests).
/// it never throws: invalid settings fall back to safe values, so a failed job is always rescheduled.
/// </remarks>
public class RetryBackoff
{
    /// <summary>
    /// the longest delay supported (365 days), keeps the scheduled time a valid <see cref="DateTime"/>
    /// </summary>
    public const double MaxSupportedDelayInSeconds = 365 * 24 * 60 * 60;

    readonly Func<double> _random;

    /// <summary>
    /// create the back off with <see cref="Random.Shared"/> as the random source
    /// </summary>
    public RetryBackoff() : this(() => Random.Shared.NextDouble())
    {
    }

    /// <summary>
    /// create the back off with a given random source
    /// </summary>
    /// <param name="random">returns a value from 0 (inclusive) to 1 (exclusive)</param>
    public RetryBackoff(Func<double> random)
    {
        _random = random ?? throw new ArgumentNullException(nameof(random));
    }

    /// <summary>
    /// the delay before the next attempt
    /// </summary>
    /// <param name="attempt">the attempt that just failed (1 for the first failure)</param>
    /// <param name="configuration">the retry configuration</param>
    /// <param name="initialDelayInSeconds">overrides <see cref="RetryConfiguration.InitialDelayInSeconds"/> (i.e. from the job)</param>
    /// <param name="maxDelayInSeconds">overrides <see cref="RetryConfiguration.MaxDelayInSeconds"/> (i.e. from the job)</param>
    /// <returns>the delay, between the floor and the cap</returns>
    public virtual TimeSpan NextDelay(
        int attempt,
        RetryConfiguration configuration,
        double? initialDelayInSeconds = null,
        double? maxDelayInSeconds = null)
    {
        var defaults = new RetryConfiguration();
        var initial = Valid(initialDelayInSeconds ?? configuration.InitialDelayInSeconds, defaults.InitialDelayInSeconds);
        var max = Valid(maxDelayInSeconds ?? configuration.MaxDelayInSeconds, defaults.MaxDelayInSeconds);
        var min = Math.Min(Valid(configuration.MinDelayInSeconds, defaults.MinDelayInSeconds), max);
        var multiplier = double.IsFinite(configuration.Multiplier) ? Math.Max(1, configuration.Multiplier) : defaults.Multiplier;
        var jitter = double.IsFinite(configuration.JitterFactor) ? Math.Clamp(configuration.JitterFactor, 0, 1) : defaults.JitterFactor;

        var exponent = Math.Max(attempt, 1) - 1;
        var exponential = initial * Math.Pow(multiplier, exponent);
        var delay = double.IsNaN(exponential) ? 0 : Math.Min(exponential, max); // NaN: a 0 initial delay times an overflow

        var random = _random();
        random = double.IsFinite(random) ? Math.Clamp(random, 0, 1) : 0;
        delay *= 1 - jitter * random;

        delay = Math.Clamp(delay, min, max);
        return TimeSpan.FromSeconds(delay);
    }

    static double Valid(double value, double fallback)
    {
        if (double.IsNaN(value)) return fallback;
        return Math.Clamp(value, 0, MaxSupportedDelayInSeconds);
    }
}
