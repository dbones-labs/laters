namespace Laters.Data.Marten;

using global::Marten;
using Infrastructure;
using Models;
using Npgsql;
using NpgsqlTypes;

/// <summary>
/// get telemetry data from the storage
/// </summary>
/// <remarks>
/// one query reads the whole job table once, whichever gauge is asked for (there is no index on the job type, the
/// dead letter flag or the scheduled time, so every query is a scan). The column expressions are the ones Marten
/// uses for its own queries, so they follow the serializer settings of the application.
/// </remarks>
public class TelemetrySession : ITelemetrySession
{
    const int Ready = 1;
    const int Waiting = 2;
    const int Dead = 3;

    readonly IQuerySession _querySession;

    /// <summary>
    /// create a new instance of <see cref="TelemetrySession"/>
    /// </summary>
    /// <param name="querySession">read sessions</param>
    public TelemetrySession(IQuerySession querySession)
    {
        _querySession = querySession;
    }

    ///<inheritdoc/>
    public async Task<List<JobCounter>> GetDeadletterJobs() => (await GetJobCounts()).Deadlettered;

    ///<inheritdoc/>
    public async Task<List<JobCounter>> GetReadyJobs() => (await GetJobCounts()).Ready;

    ///<inheritdoc/>
    public async Task<List<JobCounter>> GetScheduledJobs() => (await GetJobCounts()).Scheduled;

    ///<inheritdoc/>
    public async Task<JobCounts> GetJobCounts()
    {
        var store = _querySession.DocumentStore;
        var table = store.Options.Schema.For<Job>();
        var schema = store.Options.DatabaseSchemaName;

        //the names of the members in the json follow the serializer of the application
        string Json(string property) => $"d.data ->> '{JsonName(property)}'";

        //a single scan: each job is put in one state, and the states are added up below.
        //the time is compared in the way Marten does for its own queries (the immutable function is what an index would use)
        var sql =
            $"select {Json(nameof(Job.JobType))}, " +
            $"case when coalesce(cast({Json(nameof(Job.DeadLettered))} as boolean), false) then {Dead} " +
            $"when {schema}.mt_immutable_timestamp({Json(nameof(Job.ScheduledFor))}) <= @now then {Ready} " +
            $"else {Waiting} end, " +
            "count(*) " +
            $"from {table} as d " +
            "group by 1, 2";

        var rows = await ReadCounts(sql, SystemDateTime.UtcNow);

        var ready = new Dictionary<string, long>();
        var scheduled = new Dictionary<string, long>();
        var dead = new Dictionary<string, long>();
        foreach (var row in rows)
        {
            var (jobType, state, count) = row;
            var type = jobType ?? string.Empty;
            ready.TryAdd(type, 0);
            scheduled.TryAdd(type, 0);
            dead.TryAdd(type, 0);

            if (state == Dead) dead[type] += count;
            else
            {
                scheduled[type] += count;
                if (state == Ready) ready[type] += count;
            }
        }

        return new JobCounts
        {
            Ready = ToCounters(ready),
            Scheduled = ToCounters(scheduled),
            Deadlettered = ToCounters(dead)
        };
    }

    /// <summary>
    /// the connection the job table is read on: the one Marten gives its read (query) sessions, so a read preference of the
    /// application (<c>MultiHostSettings.ReadSessionPreference</c>, for example a standby) is respected. (The connection of a
    /// store without a usage, and the <c>Connection</c> of a query session, are the primary's.)
    /// </summary>
    protected virtual NpgsqlConnection CreateReadConnection() =>
        _querySession.DocumentStore.Storage.Database.CreateConnection(global::Marten.Storage.ConnectionUsage.Read);

    /// <summary>
    /// run the query which reads the job table (once for each call of <see cref="GetJobCounts"/>)
    /// </summary>
    /// <param name="sql">the query, its parameter is <c>@now</c></param>
    /// <param name="now">the time to compare the scheduled time with</param>
    /// <returns>the job type, the state (1 ready, 2 waiting, 3 dead lettered) and the number of jobs, for each group</returns>
    protected virtual async Task<List<(string? JobType, int State, long Count)>> ReadCounts(string sql, DateTime now)
    {
        //(Marten's advanced sql reads a text column as a document, so this is plain Npgsql on a connection of the store)
        await using var connection = CreateReadConnection();
        await connection.OpenAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = sql;
        command.Parameters.Add(new NpgsqlParameter("now", NpgsqlDbType.Timestamp)
        {
            Value = DateTime.SpecifyKind(now, DateTimeKind.Unspecified)
        });

        var rows = new List<(string? JobType, int State, long Count)>();
        await using var reader = await command.ExecuteReaderAsync();
        while (await reader.ReadAsync())
        {
            rows.Add((reader.IsDBNull(0) ? null : reader.GetString(0), reader.GetInt32(1), reader.GetInt64(2)));
        }

        return rows;
    }

    static List<JobCounter> ToCounters(Dictionary<string, long> counts) =>
        counts.Select(x => new JobCounter { JobType = x.Key, Count = x.Value }).ToList();

    string JsonName(string property)
    {
        var casing = _querySession.DocumentStore.Advanced.Serializer.Casing;
        if (casing == Weasel.Core.Casing.CamelCase) return char.ToLowerInvariant(property[0]) + property.Substring(1);
        if (casing == Weasel.Core.Casing.SnakeCase)
        {
            return string.Concat(property.Select((c, i) => i > 0 && char.IsUpper(c) ? "_" + char.ToLowerInvariant(c) : char.ToLowerInvariant(c).ToString()));
        }

        return property;
    }
}
