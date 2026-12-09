namespace Laters.Data.Postgres.Notification;

using Laters.Configuration;
using Microsoft.Extensions.DependencyInjection;

/// <summary>
/// Configures PostgreSQL LISTEN/NOTIFY support for Laters job inserts.
/// </summary>
public class UsePostgresNotification : SetupBase
{
    /// <summary>
    /// Supplies the connection string used by the dedicated notification connection.
    /// The service creates and owns the connection so it can enforce keepalive behavior.
    /// </summary>
    public Func<IServiceProvider, string>? ConnectionStringFactory { get; set; }

    /// <summary>
    /// The keepalive interval applied when the connection string does not configure one.
    /// </summary>
    public int KeepAliveSeconds { get; set; } = 30;

    /// <summary>
    /// Whether the hosted service should create the PostgreSQL function and trigger.
    /// Disable this when database objects are provisioned outside the application.
    /// </summary>
    public bool EnsureDatabaseObjects { get; set; } = true;

    /// <summary>
    /// Initial delay before reconnecting after a notification connection failure.
    /// </summary>
    public int InitialRetryDelaySeconds { get; set; } = 5;

    /// <summary>
    /// Maximum delay between notification connection retries.
    /// </summary>
    public int MaxRetryDelaySeconds { get; set; } = 60;

    /// <summary>
    /// How long to wait after a notification before waking the leader to look for jobs. The default is 0 (wake immediately).
    /// Set this (for example 50 to 250) when jobs are read from a streaming replica, so the replica has
    /// replayed the insert before the leader looks; a job the replica still does not have is picked up by the next poll.
    /// </summary>
    public int WakeDelayMilliseconds { get; set; }

    protected internal override void Apply(IServiceCollection collection)
    {
        if (ConnectionStringFactory is null)
        {
            throw new InvalidOperationException($"You must supply {nameof(ConnectionStringFactory)}.");
        }

        if (KeepAliveSeconds <= 0)
        {
            throw new InvalidOperationException($"{nameof(KeepAliveSeconds)} must be greater than zero.");
        }

        if (InitialRetryDelaySeconds <= 0 || MaxRetryDelaySeconds < InitialRetryDelaySeconds)
        {
            throw new InvalidOperationException(
                $"{nameof(MaxRetryDelaySeconds)} must be greater than or equal to a positive {nameof(InitialRetryDelaySeconds)}.");
        }

        if (WakeDelayMilliseconds < 0)
        {
            throw new InvalidOperationException($"{nameof(WakeDelayMilliseconds)} must be zero or greater.");
        }

        collection.AddSingleton(this);
        collection.AddHostedService<PostgresNotificationHostedService>();
    }
}

/// <summary>
/// Laters setup helpers for PostgreSQL job insert notifications.
/// </summary>
public static class UsePostgresNotificationExtensions
{
    /// <summary>
    /// Adds PostgreSQL LISTEN/NOTIFY support for Laters job inserts.
    /// Polling remains enabled as a fallback.
    /// </summary>
    public static void UseNotification(this Setup setup, Action<UsePostgresNotification>? configure = null)
    {
        var notificationSetup = new UsePostgresNotification();
        configure?.Invoke(notificationSetup);
        setup.SetupBases.Add(notificationSetup);
    }
}
