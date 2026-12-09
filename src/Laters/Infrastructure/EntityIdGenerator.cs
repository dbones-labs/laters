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
        return Encode(Guid.NewGuid().ToByteArray());
    }

    /// <summary>
    /// create the id which always comes from the same seed: the same seed gives the same id, whoever asks and whenever
    /// </summary>
    /// <param name="seed">what the id stands for (e.g. the cron and the job it follows)</param>
    /// <returns>a 22 character, url safe id (the first 16 bytes of the SHA-256 of the seed)</returns>
    public static string IdFor(string seed)
    {
        return Encode(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(seed)).AsSpan(0, 16).ToArray());
    }

    static string Encode(byte[] bytes)
    {
        var encoded = Convert.ToBase64String(bytes)
            .Replace("/", "_")
            .Replace("+", "-");

        return encoded.Substring(0, 22);
    }
}
