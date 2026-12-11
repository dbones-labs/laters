namespace Laters.Data;

using Models;
using ServerProcessing;

/// <summary>
/// datastore interactions
/// </summary>
public interface ISession
{
    /// <summary>
    /// the an entity by its ID
    /// </summary>
    /// <typeparam name="T">the type</typeparam>
    /// <param name="id">the id of the entity</param>
    /// <param name="cancellationToken">cancellation token</param>
    /// <returns>the instance of the entity</returns>
    public Task<T?> GetById<T>(string id, CancellationToken cancellationToken = default) where T : Entity;

    /// <summary>
    /// get the Cron Jobs which are setup globally
    /// </summary>
    /// <param name="skip">the number of rows to skip</param>
    /// <param name="take">the number of rows to take</param>
    /// <param name="cancellationToken">cancellation token</param>
    public Task<IEnumerable<CronJob>> GetGlobalCronJobs(int skip = 0, int take = 50, CancellationToken cancellationToken = default);

    /// <summary>
    /// get the jobs assigned to a cron
    /// </summary>
    /// <param name="skip">the number of rows to skip</param>
    /// <param name="take">the number of rows to take</param>
    /// <param name="cancellationToken">cancellation token</param>
    public Task<IEnumerable<CronJob>> GetGlobalCronJobsWithOutJob(int skip = 0, int take = 50, CancellationToken cancellationToken = default);

    /// <summary>
    /// get the cron jobs which have no job left to run: nothing which is waiting, retrying or being processed (a job which
    /// was dead lettered does not count). Such a cron would never run again. The cron jobs are loaded by the session,
    /// before the jobs are looked at, so saving a change to one of them fails with a <see cref="ConcurrencyException"/>
    /// when another instance has put a job in its place meanwhile.
    /// </summary>
    /// <param name="skip">the number of rows to skip</param>
    /// <param name="take">the number of rows to take</param>
    /// <param name="cancellationToken">cancellation token</param>
    public Task<IEnumerable<CronJob>> GetCronJobsWithoutLiveJob(int skip = 0, int take = 50, CancellationToken cancellationToken = default);

    /// <summary>
    /// get the cron jobs which have more than one live job (waiting, retrying or being processed): a cron which was given a second
    /// chain of jobs (a dispatch which was repeated, two leaders which both gave it a job). Each one would run on every occurrence for
    /// good. As with <see cref="GetCronJobsWithoutLiveJob"/> the cron jobs are loaded by the session before the jobs are looked
    /// at, so saving a change to one of them fails with a <see cref="ConcurrencyException"/> when another instance has changed it.
    /// </summary>
    /// <remarks>
    /// the default implementation finds none (a third-party session which does not implement it never repairs a cron)
    /// </remarks>
    /// <param name="skip">the number of rows to skip</param>
    /// <param name="take">the number of rows to take</param>
    /// <param name="cancellationToken">cancellation token</param>
    public Task<IEnumerable<CronJob>> GetCronJobsWithDuplicateLiveJobs(int skip = 0, int take = 50, CancellationToken cancellationToken = default) =>
        Task.FromResult(Enumerable.Empty<CronJob>());

    /// <summary>
    /// get the live jobs of a cron job (not dead lettered), the one which is due first first (then by id)
    /// </summary>
    /// <remarks>
    /// the default implementation finds none
    /// </remarks>
    /// <param name="cronJobId">the id of the cron job</param>
    /// <param name="cancellationToken">cancellation token</param>
    public Task<List<Job>> GetLiveJobsOfCron(string cronJobId, CancellationToken cancellationToken = default) =>
        Task.FromResult(new List<Job>());

    /// <summary>
    /// gets next set the jobs to be processed
    /// </summary>
    /// <param name="rateLimitNames">the window names which are open to process, to filter for</param>
    /// <param name="skip">the number rows to skip</param>
    /// <param name="take">the number of jobs to load in</param>
    /// <param name="cancellationToken">cancellation token</param>
    /// <returns>all the jobs which meet our criteria, and which have not been dead lettered</returns>
    public Task<List<Candidate>> GetJobsToProcess(List<string> rateLimitNames, int skip = 0, int take = 50, CancellationToken cancellationToken = default);
    

    /// <summary>
    /// the time of the storage (the database clock), in UTC. The leader election takes the time from here, never from the clock
    /// of the node: the lease is written (<see cref="Leader.Updated"/>) and judged on the clock of the one database which all the
    /// nodes share, so nodes whose clocks differ cannot take a lease which is still valid. Read from the same database the
    /// leader record is written to (the primary, not a replica).
    /// </summary>
    /// <remarks>
    /// the default implementation is the clock of this node (<see cref="Infrastructure.SystemDateTime"/>), for a storage which
    /// has no clock of its own (in memory, one process): a third-party <see cref="ISession"/> over a database should implement it.
    /// </remarks>
    /// <param name="cancellationToken">cancellation token</param>
    public Task<DateTime> GetStorageTime(CancellationToken cancellationToken = default) =>
        Task.FromResult(Infrastructure.SystemDateTime.UtcNow);

    /// <summary>
    /// adds an item to be stored
    /// </summary>
    /// <typeparam name="T">the type of the item</typeparam>
    /// <param name="entity">the item to add</param>
    public void Store<T>(T entity) where T: Entity;

    /// <summary>
    /// deletes an <see cref="Entity"/>
    /// </summary>
    /// <typeparam name="T">the type to remove</typeparam>
    /// <param name="id">id of the entity to remove</param> 
    public void Delete<T>(string id) where T : Entity;


    /// <summary>
    /// this will delete any jobs which belong to a cronJob
    /// </summary>
    /// <param name="cronName">name of the cronJob</param>
    public void DeleteOrphan(string cronName);

    /// <summary>
    /// unit of work pattern, this will comment any dirty objects, should only be called by Laters
    /// </summary>
    /// <param name="cancellationToken">cancellation token</param>
    /// <exception cref="ConcurrencyException"></exception>
    /// <returns>async</returns>
    public Task SaveChanges(CancellationToken cancellationToken = default);
    
}