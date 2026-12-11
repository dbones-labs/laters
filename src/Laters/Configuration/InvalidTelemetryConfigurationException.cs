namespace Laters.Configuration;

using Exceptions;

/// <summary>
/// the telemetry settings of <see cref="LatersConfiguration"/> cannot be used, thrown when the application starts
/// (as with <see cref="InvalidRetryConfigurationException"/>)
/// </summary>
public class InvalidTelemetryConfigurationException : LatersException
{
    /// <summary>
    /// create the exception
    /// </summary>
    /// <param name="problems">what is wrong, one entry for each setting</param>
    public InvalidTelemetryConfigurationException(IReadOnlyList<string> problems)
        : base($"the Laters telemetry settings are not valid: {string.Join("; ", problems)}")
    {
        Problems = problems;
    }

    /// <summary>
    /// what is wrong, one entry for each setting
    /// </summary>
    public IReadOnlyList<string> Problems { get; }
}
