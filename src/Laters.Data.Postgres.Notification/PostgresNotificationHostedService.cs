namespace Laters.Data.Postgres.Notification;

using Laters.Configuration;
using Laters.Data;
using Laters.ServerProcessing;
using Laters.ServerProcessing.Engine;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Npgsql;

internal sealed class PostgresNotificationHostedService : BackgroundService
{
    const string ChannelName = "laters_job_inserted";
    const string FunctionName = "laters_notify_job_inserted";
    const string TriggerName = "laters_notify_job_inserted_trigger";

    readonly IServiceProvider _serviceProvider;
    readonly UsePostgresNotification _setup;
    readonly JobMeta _jobMeta;
    readonly CandidatePopulateTrigger _populateTrigger;
    readonly LeaderContext _leaderContext;
    readonly LatersConfiguration _configuration;
    readonly ILogger<PostgresNotificationHostedService> _logger;

    public PostgresNotificationHostedService(
        IServiceProvider serviceProvider,
        UsePostgresNotification setup,
        JobMeta jobMeta,
        CandidatePopulateTrigger populateTrigger,
        LeaderContext leaderContext,
        LatersConfiguration configuration,
        ILogger<PostgresNotificationHostedService> logger)
    {
        _serviceProvider = serviceProvider;
        _setup = setup;
        _jobMeta = jobMeta;
        _populateTrigger = populateTrigger;
        _leaderContext = leaderContext;
        _configuration = configuration;
        _logger = logger;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var retryDelay = TimeSpan.FromSeconds(_setup.InitialRetryDelaySeconds);
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await WaitUntilLeader(stoppingToken);
                await Listen(stoppingToken);
                retryDelay = TimeSpan.FromSeconds(_setup.InitialRetryDelaySeconds);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception exception)
            {
                _logger.LogWarning(exception,
                    "PostgreSQL job notifications are unavailable; polling remains active. Retrying in {RetryDelay}",
                    retryDelay);
                await Task.Delay(retryDelay, stoppingToken);
                retryDelay = TimeSpan.FromSeconds(Math.Min(
                    retryDelay.TotalSeconds * 2, _setup.MaxRetryDelaySeconds));
            }
        }
    }

    async Task WaitUntilLeader(CancellationToken cancellationToken)
    {
        if (_leaderContext.IsLeader)
        {
            return;
        }

        _logger.LogDebug("Waiting to become leader before listening for PostgreSQL job notifications");
        var checkInterval = TimeSpan.FromSeconds(_configuration.CheckLeaderInSeconds);
        while (!_leaderContext.IsLeader)
        {
            await Task.Delay(checkInterval, cancellationToken);
        }
    }

    async Task Listen(CancellationToken cancellationToken)
    {
        if (!_leaderContext.IsLeader)
        {
            return;
        }

        var connectionString = BuildConnectionString(
            _setup.ConnectionStringFactory!(_serviceProvider), _setup.KeepAliveSeconds);

        await using var connection = new NpgsqlConnection(connectionString.ConnectionString);
        await connection.OpenAsync(cancellationToken);

        while (_setup.EnsureDatabaseObjects &&
               !await EnsureNotificationTrigger(connection, cancellationToken))
        {
            if (!_leaderContext.IsLeader)
            {
                return;
            }

            _logger.LogDebug("PostgreSQL job table {JobTable} does not exist yet; polling remains active",
                QualifiedTableName());
            await Task.Delay(TimeSpan.FromSeconds(_setup.InitialRetryDelaySeconds), cancellationToken);
        }

        if (!_leaderContext.IsLeader)
        {
            return;
        }

        // the delayed wake stops with this listener (shutdown, lost leadership or a failed connection)
        using var listening = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        var wake = new DelayedWake(_setup.WakeDelayMilliseconds, () =>
        {
            if (_leaderContext.IsLeader)
            {
                _populateTrigger.Notify();
            }
        });

        try
        {
            await ListenUntilNotLeader(connection, wake, listening.Token);
        }
        finally
        {
            listening.Cancel();
        }
    }

    async Task ListenUntilNotLeader(NpgsqlConnection connection, DelayedWake wake, CancellationToken cancellationToken)
    {
        connection.Notification += (_, _) =>
        {
            if (_leaderContext.IsLeader)
            {
                wake.Request(cancellationToken);
            }
        };

        await using (var command = new NpgsqlCommand($"LISTEN {QuoteIdentifier(ChannelName)}", connection))
        {
            await command.ExecuteNonQueryAsync(cancellationToken);
        }

        // Close the connection/setup gap by forcing one scan after LISTEN is active.
        _populateTrigger.Notify();
        _logger.LogInformation("Listening for inserts on PostgreSQL table {JobTable}", QualifiedTableName());

        var leadershipCheck = TimeSpan.FromSeconds(_configuration.CheckLeaderInSeconds);
        while (!cancellationToken.IsCancellationRequested)
        {
            if (!_leaderContext.IsLeader)
            {
                _logger.LogInformation(
                    "No longer leader; stopping PostgreSQL job notification listener");
                return;
            }

            await connection.WaitAsync(leadershipCheck, cancellationToken);
        }
    }

    async Task<bool> EnsureNotificationTrigger(NpgsqlConnection connection, CancellationToken cancellationToken)
    {
        var tableName = QualifiedTableName();
        var functionName = QualifiedFunctionName();

        await using (var tableCommand = new NpgsqlCommand(
                         "SELECT to_regclass(@tableName) IS NOT NULL", connection))
        {
            tableCommand.Parameters.AddWithValue("tableName", tableName);
            if (!(bool)(await tableCommand.ExecuteScalarAsync(cancellationToken))!)
            {
                return false;
            }
        }

        await using var transaction = await connection.BeginTransactionAsync(cancellationToken);

        await using (var lockCommand = new NpgsqlCommand(
                         "SELECT pg_advisory_xact_lock(hashtext(@lockName))", connection, transaction))
        {
            lockCommand.Parameters.AddWithValue("lockName", $"laters-notify:{_jobMeta.Schema}:{_jobMeta.Name}");
            await lockCommand.ExecuteNonQueryAsync(cancellationToken);
        }

        var functionSql = $@"
CREATE OR REPLACE FUNCTION {functionName}()
RETURNS trigger
LANGUAGE plpgsql
AS $laters$
BEGIN
    PERFORM pg_notify('{ChannelName}', '');
    RETURN NEW;
END;
$laters$;";
        await using (var functionCommand = new NpgsqlCommand(functionSql, connection, transaction))
        {
            await functionCommand.ExecuteNonQueryAsync(cancellationToken);
        }

        bool triggerIsRowLevel;
        await using (var existsCommand = new NpgsqlCommand(@"
SELECT COALESCE((
    SELECT (tgtype::int & 1) = 1
    FROM pg_trigger
    WHERE tgname = @triggerName
      AND tgrelid = to_regclass(@tableName)
      AND NOT tgisinternal
), FALSE)", connection, transaction))
        {
            existsCommand.Parameters.AddWithValue("triggerName", TriggerName);
            existsCommand.Parameters.AddWithValue("tableName", tableName);
            triggerIsRowLevel = (bool)(await existsCommand.ExecuteScalarAsync(cancellationToken))!;
        }

        if (!triggerIsRowLevel)
        {
            await using (var dropCommand = new NpgsqlCommand(
                             $"DROP TRIGGER IF EXISTS {QuoteIdentifier(TriggerName)} ON {tableName}",
                             connection, transaction))
            {
                await dropCommand.ExecuteNonQueryAsync(cancellationToken);
            }

            var triggerSql = BuildCreateTriggerSql(tableName, functionName);
            await using var triggerCommand = new NpgsqlCommand(triggerSql, connection, transaction);
            await triggerCommand.ExecuteNonQueryAsync(cancellationToken);
        }

        await transaction.CommitAsync(cancellationToken);
        return true;
    }

    string QualifiedTableName() => Qualify(_jobMeta.Schema, _jobMeta.Name);

    string QualifiedFunctionName() => Qualify(_jobMeta.Schema, FunctionName);

    static string Qualify(string? schema, string name) => string.IsNullOrWhiteSpace(schema)
        ? QuoteIdentifier(name)
        : $"{QuoteIdentifier(schema)}.{QuoteIdentifier(name)}";

    static string QuoteIdentifier(string identifier) => $"\"{identifier.Replace("\"", "\"\"")}\"";

    internal static NpgsqlConnectionStringBuilder BuildConnectionString(string connectionString, int keepAliveSeconds)
    {
        var builder = new NpgsqlConnectionStringBuilder(connectionString);
        if (builder.KeepAlive == 0)
        {
            builder.KeepAlive = keepAliveSeconds;
        }

        return builder;
    }

    internal static string BuildCreateTriggerSql(string tableName, string functionName) => $@"
CREATE TRIGGER {QuoteIdentifier(TriggerName)}
AFTER INSERT ON {tableName}
FOR EACH ROW
EXECUTE FUNCTION {functionName}();";
}
