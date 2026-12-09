namespace Laters.Tests.Infrastructure;

using Laters.Data;
using Laters.Models;
using Laters.ServerProcessing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

/// <summary>
/// the way one server reaches the leader record. <see cref="Partitioned"/> cuts it off from it (a network partition, a pool
/// which is out of connections, a lock), while the rest of the storage (the jobs) stays reachable: the worst case for a leader
/// which would carry on leading without its lease.
/// </summary>
public class LeaseStore
{
    public volatile bool Partitioned;

    long _lastLeaderSaveTicks;
    int _leaderSaves;

    /// <summary>
    /// how often this node has written the leader record
    /// </summary>
    public int LeaderSaves => Volatile.Read(ref _leaderSaves);

    /// <summary>
    /// when (the clock of this process) the last write of the leader record from this node ended
    /// </summary>
    public DateTime LastLeaderSave => new(Interlocked.Read(ref _lastLeaderSaveTicks), DateTimeKind.Utc);

    int _stallNextReadInMilliseconds;
    int _stallAfterTheNextCheckInMilliseconds;

    /// <summary>
    /// the next read of the leader record takes this long (once): a busy database, a long pause
    /// </summary>
    public void StallNextRead(TimeSpan time) => Interlocked.Exchange(ref _stallNextReadInMilliseconds, (int)time.TotalMilliseconds);

    /// <summary>
    /// the election is held up for this long (once) after the next check has ended, before the following one starts: a long
    /// garbage collection, a process which is not scheduled. Nothing is read or written meanwhile.
    /// </summary>
    public void StallAfterTheNextCheck(TimeSpan time) => Interlocked.Exchange(ref _stallAfterTheNextCheckInMilliseconds, (int)time.TotalMilliseconds);

    public void Apply(IServiceCollection services)
    {
        services.RemoveAll<ISession>();
        services.AddScoped<Laters.Data.Marten.Session>();
        services.AddScoped<ISession>(sp => new LeaseStoreSession(sp.GetRequiredService<Laters.Data.Marten.Session>(), this));
    }

    class LeaseStoreSession : ISession, IDisposable
    {
        readonly ISession _inner;
        readonly LeaseStore _store;
        bool _readTheLeader;

        public LeaseStoreSession(ISession inner, LeaseStore store)
        {
            _inner = inner;
            _store = store;
        }

        public async Task<T?> GetById<T>(string id, CancellationToken cancellationToken = default) where T : Entity
        {
            if (_store.Partitioned && typeof(T) == typeof(Leader))
                throw new InvalidOperationException("simulated partition: the leader record cannot be reached");

            if (typeof(T) == typeof(Leader))
            {
                _readTheLeader = true;
                var stall = Interlocked.Exchange(ref _store._stallNextReadInMilliseconds, 0);
                if (stall > 0) await Task.Delay(stall, cancellationToken);
            }

            return await _inner.GetById<T>(id, cancellationToken);
        }

        public Task<DateTime> GetStorageTime(CancellationToken cancellationToken = default) =>
            _inner.GetStorageTime(cancellationToken);

        public Task<IEnumerable<CronJob>> GetGlobalCronJobs(int skip = 0, int take = 50, CancellationToken cancellationToken = default) =>
            _inner.GetGlobalCronJobs(skip, take, cancellationToken);

        public Task<IEnumerable<CronJob>> GetGlobalCronJobsWithOutJob(int skip = 0, int take = 50, CancellationToken cancellationToken = default) =>
            _inner.GetGlobalCronJobsWithOutJob(skip, take, cancellationToken);

        public Task<IEnumerable<CronJob>> GetCronJobsWithDuplicateLiveJobs(int skip = 0, int take = 50, CancellationToken cancellationToken = default) =>
            _inner.GetCronJobsWithDuplicateLiveJobs(skip, take, cancellationToken);

        public Task<List<Job>> GetLiveJobsOfCron(string cronJobId, CancellationToken cancellationToken = default) =>
            _inner.GetLiveJobsOfCron(cronJobId, cancellationToken);

        public Task<IEnumerable<CronJob>> GetCronJobsWithoutLiveJob(int skip = 0, int take = 50, CancellationToken cancellationToken = default) =>
            _inner.GetCronJobsWithoutLiveJob(skip, take, cancellationToken);

        public Task<List<Candidate>> GetJobsToProcess(List<string> rateLimitNames, int skip = 0, int take = 50, CancellationToken cancellationToken = default) =>
            _inner.GetJobsToProcess(rateLimitNames, skip, take, cancellationToken);

        public void Store<T>(T entity) where T : Entity => _inner.Store(entity);

        public void Delete<T>(string id) where T : Entity => _inner.Delete<T>(id);

        public void DeleteOrphan(string cronName) => _inner.DeleteOrphan(cronName);

        public async Task SaveChanges(CancellationToken cancellationToken = default)
        {
            await _inner.SaveChanges(cancellationToken);
            if (_readTheLeader)
            {
                Interlocked.Exchange(ref _store._lastLeaderSaveTicks, DateTime.UtcNow.Ticks);
                Interlocked.Increment(ref _store._leaderSaves);
            }
        }

        public void Dispose()
        {
            //(the election's scope is disposed when its check has ended)
            if (!_readTheLeader) return;
            var stall = Interlocked.Exchange(ref _store._stallAfterTheNextCheckInMilliseconds, 0);
            if (stall > 0) Thread.Sleep(stall);
        }
    }
}
