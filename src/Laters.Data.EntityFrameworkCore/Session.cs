namespace Laters.Data.EntityFrameworkCore;

using System.Data;
using Infrastructure;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Models;
using ServerProcessing;

/// <summary>
/// The session for the entity framework core
/// </summary>
public class Session : ISession
{
    readonly LatersDbContext _dbContext;
    readonly LatersQueryDbContext _queryDbContext;
    readonly TransactionCoordinator _transactionCoordinator;

    /// <summary>
    /// create the session
    /// </summary>
    /// <param name="dbContext">laters db context</param>
    /// <param name="queryDbContext">the query only db context</param>
    /// <param name="transactionCoordinator">the transaction coordinator which will</param>
    public Session(
        LatersDbContext dbContext, 
        LatersQueryDbContext queryDbContext, 
        TransactionCoordinator transactionCoordinator)
    {
        _dbContext = dbContext;
        _queryDbContext = queryDbContext;
        _transactionCoordinator = transactionCoordinator;
    }
    
    /// <inheritdoc/>
    public async Task<T?> GetById<T>(string id, CancellationToken cancellationToken = default) where T : Entity
    {
        var entity = await _dbContext
            .GetDbSet<T>()
            .FirstOrDefaultAsync(x=> x.Id == id, cancellationToken);

        return entity;
    }

    /// <inheritdoc/>
    public async Task<IEnumerable<CronJob>> GetGlobalCronJobs(int skip = 0, int take = 50, CancellationToken cancellationToken = default)
    {
        var items = await _dbContext.CronJobs
            .Where(x => x.IsGlobal)
            .Skip(skip)
            .Take(take)
            .ToListAsync(cancellationToken);

        return items;
    }

    /// <inheritdoc/>
    public async Task<List<Candidate>> GetJobsToProcess(List<string> rateLimitNames, int skip = 0, int take = 50, CancellationToken cancellationToken = default)
    {
        var items = await _queryDbContext.Jobs
            .Where(x => x.ScheduledFor <= SystemDateTime.UtcNow)
            .Where(x => !x.DeadLettered)
            .Where(x => !rateLimitNames.Contains(x.WindowName))
            .OrderBy(x => x.ScheduledFor) // oldest due first, so a backlog does not starve its oldest jobs
            .Skip(skip)
            .Take(take)
            .Select(x => new Candidate()
            {
                WindowName = x.WindowName,
                Id = x.Id,
                JobType = x.JobType,
                TraceId = x.TraceId
            })
            .ToListAsync(cancellationToken);

        return items;
    }

    /// <inheritdoc/>
    public async Task<DateTime> GetStorageTime(CancellationToken cancellationToken = default)
    {
        var sql = _dbContext.Database.ProviderName switch
        {
            { } name when name.Contains("Npgsql", StringComparison.OrdinalIgnoreCase) => "select clock_timestamp()",
            { } name when name.Contains("SqlServer", StringComparison.OrdinalIgnoreCase) => "select sysutcdatetime()",
            { } name when name.Contains("MySql", StringComparison.OrdinalIgnoreCase) => "select utc_timestamp(6)",
            { } name when name.Contains("Sqlite", StringComparison.OrdinalIgnoreCase) => "select strftime('%Y-%m-%d %H:%M:%f', 'now')",
            _ => null
        };

        //a database which is not known here has no clock we can read: the clock of this node, as before
        if (sql is null) return SystemDateTime.UtcNow;

        var connection = _dbContext.Database.GetDbConnection();
        var opened = connection.State != ConnectionState.Open;
        if (opened) await connection.OpenAsync(cancellationToken);
        try
        {
            await using var command = connection.CreateCommand();
            command.CommandText = sql;
            command.Transaction = _dbContext.Database.CurrentTransaction?.GetDbTransaction();
            var value = await command.ExecuteScalarAsync(cancellationToken);

            return value switch
            {
                DateTimeOffset offset => offset.UtcDateTime,
                DateTime dateTime => dateTime.Kind == DateTimeKind.Local ? dateTime.ToUniversalTime() : DateTime.SpecifyKind(dateTime, DateTimeKind.Utc),
                string text => DateTime.SpecifyKind(DateTime.Parse(text, System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.AssumeUniversal | System.Globalization.DateTimeStyles.AdjustToUniversal), DateTimeKind.Utc),
                _ => throw new InvalidOperationException($"the storage did not return its time, it returned {value ?? "nothing"}")
            };
        }
        finally
        {
            if (opened) await connection.CloseAsync();
        }
    }

    /// <inheritdoc/>
    public void Store<T>(T entity) where T : Entity
    {
        if (string.IsNullOrEmpty(entity.Id) || _dbContext.GetDbSet<T>().Count(x => x.Id == entity.Id) == 0)
        {
            _dbContext.GetDbSet<T>().Add(entity);
        }
        else
        {
            //this should not be called, as the entity should already be in the unit of work.
            _dbContext.GetDbSet<T>().Update(entity);
        }
    }

    /// <inheritdoc/>
    public void Delete<T>(string id) where T : Entity
    {
        var set = _dbContext.GetDbSet<T>();
        var entity = set.FirstOrDefault(x => x.Id == id);
        if (entity is not null)
        {
            set.Remove(entity);
        }
    }

    /// <inheritdoc/>
    public void DeleteOrphan(string cronName)
    {
        var set = _dbContext.Jobs;
        var entities = set.Where(x => x.ParentCron == cronName);
        if (entities.Any())
        {
            set.RemoveRange(entities);
        }
    }

    /// <inheritdoc/>
    public async Task SaveChanges(CancellationToken cancellationToken = default)
    {
        try
        {
            await _transactionCoordinator.Commit(cancellationToken);
        }
        catch (DbUpdateConcurrencyException ex)
        {
            throw new ConcurrencyException(ex);
        }
    }

    /// <inheritdoc/>
    public async Task<IEnumerable<CronJob>> GetCronJobsWithoutLiveJob(int skip = 0, int take = 50, CancellationToken cancellationToken = default)
    {
        //the cron jobs first (tracked with the version they have now, see ISession)
        var cronJobs = await _dbContext.CronJobs
            .OrderBy(x => x.Id)
            .ToListAsync(cancellationToken);

        var withoutLiveJob = new List<CronJob>();
        foreach (var batch in cronJobs.Chunk(500))
        {
            var ids = batch.Select(x => x.Id).ToList();
            //(the primary, not a replica: a stale answer would put a second job in)
            var live = (await _dbContext.Jobs
                .Where(x => x.ParentCron != null && ids.Contains(x.ParentCron))
                .Where(x => !x.DeadLettered)
                .Select(x => x.ParentCron)
                .Distinct()
                .ToListAsync(cancellationToken)).ToHashSet();

            withoutLiveJob.AddRange(batch.Where(x => !live.Contains(x.Id)));
        }

        return withoutLiveJob.Skip(skip).Take(take).ToList();
    }

    /// <inheritdoc/>
    public async Task<IEnumerable<CronJob>> GetCronJobsWithDuplicateLiveJobs(int skip = 0, int take = 50, CancellationToken cancellationToken = default)
    {
        //the cron jobs first (tracked with the version they have now, see ISession)
        var cronJobs = await _dbContext.CronJobs
            .OrderBy(x => x.Id)
            .ToListAsync(cancellationToken);

        var withDuplicates = new List<CronJob>();
        foreach (var batch in cronJobs.Chunk(500))
        {
            var ids = batch.Select(x => x.Id).ToList();
            var parents = await _dbContext.Jobs
                .Where(x => x.ParentCron != null && ids.Contains(x.ParentCron))
                .Where(x => !x.DeadLettered)
                .Select(x => x.ParentCron)
                .ToListAsync(cancellationToken);

            var duplicated = parents.GroupBy(x => x).Where(x => x.Count() > 1).Select(x => x!.Key).ToHashSet();
            withDuplicates.AddRange(batch.Where(x => duplicated.Contains(x.Id)));
        }

        return withDuplicates.Skip(skip).Take(take).ToList();
    }

    /// <inheritdoc/>
    public async Task<List<Job>> GetLiveJobsOfCron(string cronJobId, CancellationToken cancellationToken = default)
    {
        return await _dbContext.Jobs
            .Where(x => x.ParentCron == cronJobId)
            .Where(x => !x.DeadLettered)
            .OrderBy(x => x.ScheduledFor)
            .ThenBy(x => x.Id)
            .ToListAsync(cancellationToken);
    }

    /// <inheritdoc/>
    public async Task<IEnumerable<CronJob>> GetGlobalCronJobsWithOutJob(int skip = 0, int take = 50, CancellationToken cancellationToken = default)
    {
        var items = await _dbContext.CronJobs
            .Where(x=> x.LastTimeJobSynced <= DateTime.MinValue)
            .OrderBy(x => x.Id)
            .Skip(skip)
            .Take(take)
            .ToListAsync(cancellationToken);

        return items;
    }
}