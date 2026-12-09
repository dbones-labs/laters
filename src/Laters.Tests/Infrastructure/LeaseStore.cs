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

    public void Apply(IServiceCollection services)
    {
        services.RemoveAll<ISession>();
        services.AddScoped<Laters.Data.Marten.Session>();
        services.AddScoped<ISession>(sp => new LeaseStoreSession(sp.GetRequiredService<Laters.Data.Marten.Session>(), this));
    }

    class LeaseStoreSession : ISession
    {
        readonly ISession _inner;
        readonly LeaseStore _store;

        public LeaseStoreSession(ISession inner, LeaseStore store)
        {
            _inner = inner;
            _store = store;
        }

        public Task<T?> GetById<T>(string id, CancellationToken cancellationToken = default) where T : Entity
        {
            if (_store.Partitioned && typeof(T) == typeof(Leader))
                throw new InvalidOperationException("simulated partition: the leader record cannot be reached");

            return _inner.GetById<T>(id, cancellationToken);
        }

        public Task<IEnumerable<CronJob>> GetGlobalCronJobs(int skip = 0, int take = 50, CancellationToken cancellationToken = default) =>
            _inner.GetGlobalCronJobs(skip, take, cancellationToken);

        public Task<IEnumerable<CronJob>> GetGlobalCronJobsWithOutJob(int skip = 0, int take = 50, CancellationToken cancellationToken = default) =>
            _inner.GetGlobalCronJobsWithOutJob(skip, take, cancellationToken);

        public Task<IEnumerable<CronJob>> GetCronJobsWithoutLiveJob(int skip = 0, int take = 50, CancellationToken cancellationToken = default) =>
            _inner.GetCronJobsWithoutLiveJob(skip, take, cancellationToken);

        public Task<List<Candidate>> GetJobsToProcess(List<string> rateLimitNames, int skip = 0, int take = 50, CancellationToken cancellationToken = default) =>
            _inner.GetJobsToProcess(rateLimitNames, skip, take, cancellationToken);

        public void Store<T>(T entity) where T : Entity => _inner.Store(entity);

        public void Delete<T>(string id) where T : Entity => _inner.Delete<T>(id);

        public void DeleteOrphan(string cronName) => _inner.DeleteOrphan(cronName);

        public Task SaveChanges(CancellationToken cancellationToken = default) => _inner.SaveChanges(cancellationToken);
    }
}
