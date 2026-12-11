namespace Laters.Configuration;

using Exceptions;

/// <summary>
/// the leader election settings of <see cref="LatersConfiguration"/> cannot be used, thrown when the application starts
/// (as with <see cref="InvalidRetryConfigurationException"/> and <see cref="InvalidTelemetryConfigurationException"/>)
/// </summary>
public class InvalidLeaderConfigurationException : LatersException
{
    /// <summary>
    /// create the exception
    /// </summary>
    /// <param name="problems">what is wrong, one entry for each problem; each names the settings, their values and a valid pair</param>
    public InvalidLeaderConfigurationException(IReadOnlyList<string> problems)
        : base($"the Laters leader settings are not valid: {string.Join("; ", problems)}")
    {
        Problems = problems;
    }

    /// <summary>
    /// what is wrong, one entry for each problem
    /// </summary>
    public IReadOnlyList<string> Problems { get; }
}
