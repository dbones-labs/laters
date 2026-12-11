namespace Laters.Data.EntityFrameworkCore;

using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

/// <summary>
/// the statement which reads the clock of the database, for each provider Laters knows. The lease of the leader is written and judged
/// on that one clock: a provider which is not known is refused (when the application starts), not given the clock of the node, which
/// would bring back the leaders which take a lease from a healthy leader when node clocks differ
/// </summary>
internal static class StorageClock
{
    /// <summary>
    /// the statement which reads the time of the database (UTC)
    /// </summary>
    /// <param name="providerName">the name of the Entity Framework provider (<c>Database.ProviderName</c>)</param>
    /// <exception cref="NotSupportedException">the provider is not one of Npgsql, SqlServer, MySql (Pomelo, Oracle) and Sqlite</exception>
    public static string SqlFor(string? providerName) => providerName switch
    {
        { } name when name.Contains("Npgsql", StringComparison.OrdinalIgnoreCase) => "select clock_timestamp()",
        { } name when name.Contains("SqlServer", StringComparison.OrdinalIgnoreCase) => "select sysutcdatetime()",
        { } name when name.Contains("MySql", StringComparison.OrdinalIgnoreCase) => "select utc_timestamp(6)",
        { } name when name.Contains("Sqlite", StringComparison.OrdinalIgnoreCase) => "select strftime('%Y-%m-%d %H:%M:%f', 'now')",
        _ => throw new NotSupportedException(
            $"Laters cannot read the clock of the database for the Entity Framework provider '{providerName ?? "(none)"}'. " +
            "The leader's lease is written and judged on the clock of the database, never on the clocks of the nodes, and Laters " +
            "knows how to read it for Npgsql, SqlServer, MySql (Pomelo or Oracle) and Sqlite only. " +
            "Use one of those providers, or register an ISession which implements GetStorageTime for yours.")
    };
}

/// <summary>
/// refuses to start the application when the default session uses a provider whose clock Laters cannot read (see <see cref="StorageClock"/>),
/// instead of failing at every check of the election
/// </summary>
internal sealed class StorageClockCheck : IHostedService
{
    readonly IServiceProvider _provider;

    public StorageClockCheck(IServiceProvider provider)
    {
        _provider = provider;
    }

    public Task StartAsync(CancellationToken cancellationToken)
    {
        using var scope = _provider.CreateScope();
        //(a session which the application registered instead of ours reads the clock its own way: the provider is not ours to judge)
        if (scope.ServiceProvider.GetRequiredService<Data.ISession>().GetType() != typeof(Session)) return Task.CompletedTask;
        var context = scope.ServiceProvider.GetRequiredService<LatersDbContext>();
        //(the provider name is known from the options: nothing is read from the database)
        StorageClock.SqlFor(context.Database.ProviderName);
        return Task.CompletedTask;
    }

    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;
}
