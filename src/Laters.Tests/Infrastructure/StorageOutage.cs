namespace Laters.Tests.Infrastructure;

using Laters.Data;
using Laters.Models;
using Laters.ServerProcessing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Npgsql;

/// <summary>
/// an outage of the storage which lasts: <see cref="Everything"/> fails (the database is down, or refuses every connection with
/// <c>53300 too many clients</c>), or only the <see cref="JobTable"/> (the leader record can still be written)
/// </summary>
public class StorageOutage
{
    public volatile bool Everything;
    public volatile bool JobTable;

    static Exception TooManyClients() =>
        new PostgresException("sorry, too many clients already (simulated)", "FATAL", "FATAL", "53300");

    public void Apply(IServiceCollection services)
    {
        services.RemoveAll<ISession>();
        services.AddScoped<Laters.Data.Marten.Session>();
        services.AddScoped<ISession>(sp => new OutageSession(sp.GetRequiredService<Laters.Data.Marten.Session>(), this));

        services.RemoveAll<ITelemetrySession>();
        services.AddScoped<Laters.Data.Marten.TelemetrySession>();
        services.AddScoped<ITelemetrySession>(sp => new OutageTelemetrySession(sp.GetRequiredService<Laters.Data.Marten.TelemetrySession>(), this));
    }

    class OutageSession : ISession
    {
        readonly ISession _inner;
        readonly StorageOutage _outage;

        public OutageSession(ISession inner, StorageOutage outage)
        {
            _inner = inner;
            _outage = outage;
        }

        void Gate(bool jobTable)
        {
            if (_outage.Everything || (jobTable && _outage.JobTable)) throw TooManyClients();
        }

        public Task<DateTime> GetStorageTime(CancellationToken cancellationToken = default)
        {
            Gate(false);
            return _inner.GetStorageTime(cancellationToken);
        }

        public Task<T?> GetById<T>(string id, CancellationToken cancellationToken = default) where T : Entity
        {
            Gate(typeof(T) != typeof(Leader));
            return _inner.GetById<T>(id, cancellationToken);
        }

        public Task<IEnumerable<CronJob>> GetGlobalCronJobs(int skip = 0, int take = 50, CancellationToken cancellationToken = default)
        {
            Gate(true);
            return _inner.GetGlobalCronJobs(skip, take, cancellationToken);
        }

        public Task<IEnumerable<CronJob>> GetGlobalCronJobsWithOutJob(int skip = 0, int take = 50, CancellationToken cancellationToken = default)
        {
            Gate(true);
            return _inner.GetGlobalCronJobsWithOutJob(skip, take, cancellationToken);
        }

        public Task<IEnumerable<CronJob>> GetCronJobsWithDuplicateLiveJobs(int skip = 0, int take = 50, CancellationToken cancellationToken = default)
        {
            Gate(true);
            return _inner.GetCronJobsWithDuplicateLiveJobs(skip, take, cancellationToken);
        }

        public Task<List<Job>> GetLiveJobsOfCron(string cronJobId, CancellationToken cancellationToken = default)
        {
            Gate(true);
            return _inner.GetLiveJobsOfCron(cronJobId, cancellationToken);
        }

        public Task<IEnumerable<CronJob>> GetCronJobsWithoutLiveJob(int skip = 0, int take = 50, CancellationToken cancellationToken = default)
        {
            Gate(true);
            return _inner.GetCronJobsWithoutLiveJob(skip, take, cancellationToken);
        }

        public Task<List<Candidate>> GetJobsToProcess(List<string> rateLimitNames, int skip = 0, int take = 50, CancellationToken cancellationToken = default)
        {
            Gate(true);
            return _inner.GetJobsToProcess(rateLimitNames, skip, take, cancellationToken);
        }

        public void Store<T>(T entity) where T : Entity => _inner.Store(entity);

        public void Delete<T>(string id) where T : Entity => _inner.Delete<T>(id);

        public void DeleteOrphan(string cronName) => _inner.DeleteOrphan(cronName);

        public Task SaveChanges(CancellationToken cancellationToken = default)
        {
            Gate(false);
            return _inner.SaveChanges(cancellationToken);
        }
    }

    class OutageTelemetrySession : ITelemetrySession
    {
        readonly ITelemetrySession _inner;
        readonly StorageOutage _outage;

        public OutageTelemetrySession(ITelemetrySession inner, StorageOutage outage)
        {
            _inner = inner;
            _outage = outage;
        }

        void Gate()
        {
            if (_outage.Everything || _outage.JobTable) throw TooManyClients();
        }

        public Task<List<JobCounter>> GetReadyJobs() { Gate(); return _inner.GetReadyJobs(); }

        public Task<List<JobCounter>> GetScheduledJobs() { Gate(); return _inner.GetScheduledJobs(); }

        public Task<List<JobCounter>> GetDeadletterJobs() { Gate(); return _inner.GetDeadletterJobs(); }

        public Task<JobCounts> GetJobCounts() { Gate(); return _inner.GetJobCounts(); }
    }
}
