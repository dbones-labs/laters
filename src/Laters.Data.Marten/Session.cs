namespace Laters.Data.Marten;

using global::Marten;
using Infrastructure;
using Models;
using ServerProcessing;

/// <summary>
/// The session for the Marten
/// </summary>
public class Session : ISession
{
    readonly IDocumentSession _documentSession;
    readonly IQuerySession _querySession;

    
    /// <summary>
    /// create an instance of the session
    /// </summary>
    /// <param name="documentSession">the write session from marten</param>
    /// <param name="querySession">the query session from marten</param>
    public Session(IDocumentSession documentSession, IQuerySession querySession)
    {
        _documentSession = documentSession;
        _querySession = querySession;
    }

    /// <inheritdoc/>
    public async Task<T?> GetById<T>(string id, CancellationToken cancellationToken = default) where T : Entity
    {
        var item = await _documentSession.LoadAsync<T>(id, cancellationToken);
        return item;
    }

    /// <inheritdoc/>
    public async Task<IEnumerable<CronJob>> GetGlobalCronJobs(int skip = 0, int take = 50, CancellationToken cancellationToken = default)
    {
        var items = await _documentSession.Query<CronJob>()
            .Where(x => x.IsGlobal)
            .Skip(skip)
            .Take(take)
            .ToListAsync(cancellationToken);

        return items;
    }

    /// <inheritdoc/>
    public async Task<List<Candidate>> GetJobsToProcess(List<string> rateLimitNames, int skip = 0, int take = 50, CancellationToken cancellationToken = default)
    {
        var items = await _querySession
            .Query<Job>()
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

        return items.ToList();
    }

    /// <inheritdoc/>
    public async Task<DateTime> GetStorageTime(CancellationToken cancellationToken = default)
    {
        //the connection of the write session: the database (the primary) the leader record is written to
        await using var command = _documentSession.Connection.CreateCommand();
        command.CommandText = "select clock_timestamp()";
        var value = await command.ExecuteScalarAsync(cancellationToken);

        //(timestamptz: whatever the legacy timestamp setting of Npgsql, an offset is the unambiguous way to read it)
        return value switch
        {
            DateTimeOffset offset => offset.UtcDateTime,
            DateTime dateTime => dateTime.Kind == DateTimeKind.Local ? dateTime.ToUniversalTime() : DateTime.SpecifyKind(dateTime, DateTimeKind.Utc),
            _ => throw new InvalidOperationException($"the storage did not return its time, it returned {value ?? "nothing"}")
        };
    }

    /// <inheritdoc/>
    public void Store<T>(T item) where T : Entity
    {
        _documentSession.Store(item);
    }

    /// <inheritdoc/>
    public void Delete<T>(string id) where T : Entity
    {
        _documentSession.Delete<T>(id);
    }

    /// <inheritdoc/>
    public void DeleteOrphan(string cronName)
    {
        _documentSession.DeleteWhere<Job>(x => x.ParentCron == cronName);
    }

    /// <inheritdoc/>
    public async Task SaveChanges(CancellationToken cancellationToken = default)
    {
        try
        {
            await _documentSession.SaveChangesAsync(cancellationToken);
        }
        catch (global::Marten.Exceptions.ConcurrentUpdateException e)
        {
            throw new ConcurrencyException(e);
        }
        catch (global::JasperFx.ConcurrencyException e)
        {
            //(Marten 9 reports a failed version check of a document with this one)
            throw new ConcurrencyException(e);
        }
    }

    /// <inheritdoc/>
    public async Task<IEnumerable<CronJob>> GetCronJobsWithoutLiveJob(int skip = 0, int take = 50, CancellationToken cancellationToken = default)
    {
        //the cron jobs first: they are tracked with the version they have now, so whoever saves a change to one of them
        //after another instance has replaced its job fails, and the same cron cannot be given two jobs
        var cronJobs = await _documentSession.Query<CronJob>()
            .OrderBy(x => x.Id)
            .ToListAsync(cancellationToken);

        var withoutLiveJob = new List<CronJob>();
        foreach (var batch in cronJobs.Chunk(500))
        {
            var ids = batch.Select(x => x.Id).ToList();
            //(the primary, not a replica: a stale answer would put a second job in)
            var live = (await _documentSession.Query<Job>()
                .Where(x => ids.Contains(x.ParentCron!))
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
        //(the cron jobs first and from the primary, as for GetCronJobsWithoutLiveJob)
        var cronJobs = await _documentSession.Query<CronJob>()
            .OrderBy(x => x.Id)
            .ToListAsync(cancellationToken);

        var withDuplicates = new List<CronJob>();
        foreach (var batch in cronJobs.Chunk(500))
        {
            var ids = batch.Select(x => x.Id).ToList();
            var parents = await _documentSession.Query<Job>()
                .Where(x => ids.Contains(x.ParentCron!))
                .Where(x => !x.DeadLettered)
                .Select(x => x.ParentCron)
                .ToListAsync(cancellationToken);

            var duplicated = parents.GroupBy(x => x).Where(x => x.Count() > 1).Select(x => x.Key).ToHashSet();
            withDuplicates.AddRange(batch.Where(x => duplicated.Contains(x.Id)));
        }

        return withDuplicates.Skip(skip).Take(take).ToList();
    }

    /// <inheritdoc/>
    public async Task<List<Job>> GetLiveJobsOfCron(string cronJobId, CancellationToken cancellationToken = default)
    {
        var jobs = await _documentSession.Query<Job>()
            .Where(x => x.ParentCron == cronJobId)
            .Where(x => !x.DeadLettered)
            .OrderBy(x => x.ScheduledFor)
            .ThenBy(x => x.Id)
            .ToListAsync(cancellationToken);

        return jobs.ToList();
    }

    /// <inheritdoc/>
    public async Task<IEnumerable<CronJob>> GetGlobalCronJobsWithOutJob(int skip = 0, int take = 50, CancellationToken cancellationToken = default)
    {
        var cronJobs = await _documentSession.Query<CronJob>()
            .Where(x => x.LastTimeJobSynced <= DateTime.MinValue.AddSeconds(1))
            .OrderBy(x => x.Id)
            .Skip(skip)
            .Take(take)
            .ToListAsync(cancellationToken);
            
        return cronJobs;
    }
}
