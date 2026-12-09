namespace Laters.Configuration;

using Exceptions;

/// <summary>
/// the <see cref="LatersConfiguration.Retry"/> settings cannot be used, thrown when the application starts
/// (as with <see cref="MissingStorageConfigurationException"/>), so a retry which waits a different time
/// than the one written in the configuration is never found out in production.
/// </summary>
public class InvalidRetryConfigurationException : LatersException
{
    /// <summary>
    /// create the exception
    /// </summary>
    /// <param name="problems">what is wrong, one entry for each setting</param>
    public InvalidRetryConfigurationException(IReadOnlyList<string> problems)
        : base($"the Laters retry settings are not valid: {string.Join("; ", problems)}")
    {
        Problems = problems;
    }

    /// <summary>
    /// what is wrong, one entry for each setting
    /// </summary>
    public IReadOnlyList<string> Problems { get; }
}
