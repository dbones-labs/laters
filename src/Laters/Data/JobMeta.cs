namespace Laters.Data;

/// <summary>
/// Describes the database table used to persist jobs.
/// </summary>
public sealed class JobMeta
{
    public JobMeta(string name, string? schema = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        Name = name;
        Schema = schema;
    }

    /// <summary>
    /// The job table name.
    /// </summary>
    public string Name { get; }

    /// <summary>
    /// The optional database schema containing the job table.
    /// </summary>
    public string? Schema { get; }
}
