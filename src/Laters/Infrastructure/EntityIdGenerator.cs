namespace Laters.Infrastructure;

/// <summary>
/// creates the string ids Laters gives its own documents (22 url safe characters from a <see cref="Guid"/>,
/// the same format the storage providers generate)
/// </summary>
/// <remarks>
/// Laters assigns the id when it creates a <see cref="Models.Job"/>, so the id never depends on the
/// storage provider having registered its id strategy first (i.e. a job scheduled before the host has started).
/// </remarks>
public static class EntityIdGenerator
{
    /// <summary>
    /// create a new unique id
    /// </summary>
    /// <returns>a 22 character, url safe, unique id</returns>
    public static string NewId()
    {
        var encoded = Convert.ToBase64String(Guid.NewGuid().ToByteArray())
            .Replace("/", "_")
            .Replace("+", "-");

        return encoded.Substring(0, 22);
    }
}
