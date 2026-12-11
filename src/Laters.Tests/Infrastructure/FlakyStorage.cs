namespace Laters.Tests.Infrastructure;

using Laters.Data;
using Laters.Models;
using Laters.ServerProcessing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

/// <summary>
/// what the leader's loops should hit, and what they did: a storage which fails on demand (a failover,
/// <c>53300: too many clients</c> ...) and counts what the loops do with it.
/// </summary>
public class StorageFailures
{
    int _failPolls;
    int _failCronScans;
    int _failMetricScans;

    /// <summary>the next n queries for the jobs to process throw</summary>
    public void FailPolls(int count) => Volatile.Write(ref _failPolls, count);

    /// <summary>the next n queries for the cron jobs without a job throw</summary>
    public void FailCronScans(int count) => Volatile.Write(ref _failCronScans, count);

    /// <summary>the next n queries for the metrics throw</summary>
    public void FailMetricScans(int count) => Volatile.Write(ref _failMetricScans, count);

    public int Polls;
    public int PollsFailed;
    public int PollsAfterTheLastFailure;
    public int CronScans;
    public int CronScansFailed;
    public int CronScansAfterTheLastFailure;
    public int MetricScans;
    public int MetricScansInFlight;
    public int MostMetricScansInFlight;

    /// <summary>how long each metrics scan takes (a slow database)</summary>
    public TimeSpan MetricScanTakes = TimeSpan.Zero;
    public int MetricScansFailed;
    public int MetricScansAfterTheLastFailure;
    public int SessionsCreated;
    public int SessionsDisposed;
    public int SessionsWhichFailedAndWereDisposed;

    internal static bool ShouldFail(ref int remaining) => Interlocked.Decrement(ref remaining) >= 0;

    internal void Poll()
    {
        Interlocked.Increment(ref Polls);
        if (ShouldFail(ref _failPolls))
        {
            Interlocked.Increment(ref PollsFailed);
            Volatile.Write(ref PollsAfterTheLastFailure, 0);
            throw new InvalidOperationException("simulated database error (53300: too many clients) in the poll");
        }

        Interlocked.Increment(ref PollsAfterTheLastFailure);
    }

    internal void CronScan()
    {
        Interlocked.Increment(ref CronScans);
        if (ShouldFail(ref _failCronScans))
        {
            Interlocked.Increment(ref CronScansFailed);
            Volatile.Write(ref CronScansAfterTheLastFailure, 0);
            throw new InvalidOperationException("simulated database error (53300: too many clients) in the cron scan");
        }

        Interlocked.Increment(ref CronScansAfterTheLastFailure);
    }

    internal void MetricScan()
    {
        Interlocked.Increment(ref MetricScans);
        if (ShouldFail(ref _failMetricScans))
        {
            Interlocked.Increment(ref MetricScansFailed);
            Volatile.Write(ref MetricScansAfterTheLastFailure, 0);
            throw new InvalidOperationException("simulated database error (53300: too many clients) in the metrics scan");
        }

        Interlocked.Increment(ref MetricScansAfterTheLastFailure);
    }

    /// <summary>
    /// decorate the storage sessions of the test server (use inside <see cref="DefaultTestServer.OverrideServices"/>)
    /// </summary>
    public void Apply(IServiceCollection services)
    {
        services.AddSingleton(this);
        services.RemoveAll<ISession>();
        services.AddScoped<Laters.Data.Marten.Session>();
        services.AddScoped<ISession>(sp =>
            new FlakySession(sp.GetRequiredService<Laters.Data.Marten.Session>(), this));

        services.RemoveAll<ITelemetrySession>();
        services.AddScoped<ITelemetrySession>(_ => new FlakyTelemetrySession(this));
    }
}

/// <summary>
/// wraps the storage session, counts how many are created and disposed (a failed query must not leak its session)
/// </summary>
public class FlakySession : ISession, IDisposable
{
    readonly ISession _inner;
    readonly StorageFailures _failures;
    bool _failed;

    public FlakySession(ISession inner, StorageFailures failures)
    {
        _inner = inner;
        _failures = failures;
        Interlocked.Increment(ref failures.SessionsCreated);
    }

    public void Dispose()
    {
        Interlocked.Increment(ref _failures.SessionsDisposed);
        if (_failed) Interlocked.Increment(ref _failures.SessionsWhichFailedAndWereDisposed);
    }

    public Task<T?> GetById<T>(string id, CancellationToken cancellationToken = default) where T : Entity =>
        _inner.GetById<T>(id, cancellationToken);

    public Task<DateTime> GetStorageTime(CancellationToken cancellationToken = default) =>
        _inner.GetStorageTime(cancellationToken);

    public Task<IEnumerable<CronJob>> GetGlobalCronJobs(int skip = 0, int take = 50, CancellationToken cancellationToken = default) =>
        _inner.GetGlobalCronJobs(skip, take, cancellationToken);

    public virtual Task<IEnumerable<CronJob>> GetCronJobsWithDuplicateLiveJobs(int skip = 0, int take = 50, CancellationToken cancellationToken = default) =>
        _inner.GetCronJobsWithDuplicateLiveJobs(skip, take, cancellationToken);

    public virtual Task<List<Job>> GetLiveJobsOfCron(string cronJobId, CancellationToken cancellationToken = default) =>
        _inner.GetLiveJobsOfCron(cronJobId, cancellationToken);

    public virtual Task<IEnumerable<CronJob>> GetCronJobsWithoutLiveJob(int skip = 0, int take = 50, CancellationToken cancellationToken = default) =>
        _inner.GetCronJobsWithoutLiveJob(skip, take, cancellationToken);

    public Task<IEnumerable<CronJob>> GetGlobalCronJobsWithOutJob(int skip = 0, int take = 50, CancellationToken cancellationToken = default)
    {
        _failures.CronScan();
        return _inner.GetGlobalCronJobsWithOutJob(skip, take, cancellationToken);
    }

    public Task<List<Candidate>> GetJobsToProcess(List<string> rateLimitNames, int skip = 0, int take = 50, CancellationToken cancellationToken = default)
    {
        try
        {
            _failures.Poll();
        }
        catch
        {
            _failed = true;
            throw;
        }

        return _inner.GetJobsToProcess(rateLimitNames, skip, take, cancellationToken);
    }

    public void Store<T>(T entity) where T : Entity => _inner.Store(entity);

    public void Delete<T>(string id) where T : Entity => _inner.Delete<T>(id);

    public void DeleteOrphan(string cronName) => _inner.DeleteOrphan(cronName);

    public Task SaveChanges(CancellationToken cancellationToken = default) => _inner.SaveChanges(cancellationToken);
}

/// <summary>
/// a telemetry session which has nothing to count (the specs are about the loop which calls it, not about the
/// query), and which can fail on demand
/// </summary>
public class FlakyTelemetrySession : ITelemetrySession, IDisposable
{
    readonly StorageFailures _failures;

    public FlakyTelemetrySession(StorageFailures failures)
    {
        _failures = failures;
        Interlocked.Increment(ref failures.SessionsCreated);
    }

    public void Dispose() => Interlocked.Increment(ref _failures.SessionsDisposed);

    public async Task<List<JobCounter>> GetReadyJobs()
    {
        var inFlight = Interlocked.Increment(ref _failures.MetricScansInFlight);
        try
        {
            int most;
            while (inFlight > (most = Volatile.Read(ref _failures.MostMetricScansInFlight)))
            {
                Interlocked.CompareExchange(ref _failures.MostMetricScansInFlight, inFlight, most);
            }

            _failures.MetricScan();
            if (_failures.MetricScanTakes > TimeSpan.Zero) await Task.Delay(_failures.MetricScanTakes);
            return new List<JobCounter>();
        }
        finally
        {
            Interlocked.Decrement(ref _failures.MetricScansInFlight);
        }
    }

    public Task<List<JobCounter>> GetScheduledJobs() => Task.FromResult(new List<JobCounter>());

    public Task<List<JobCounter>> GetDeadletterJobs() => Task.FromResult(new List<JobCounter>());
}
