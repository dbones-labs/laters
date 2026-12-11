namespace Laters.ServerProcessing.Workers;

using Laters.ClientProcessing;
using Microsoft.Extensions.Logging.Abstractions;

/// <summary>
/// this allows us to process the jobs within the same worker.
/// </summary>
public class InProcessClient : IWorkerClient
{
    readonly MiddlewareDelegateFactory _middlewareDelegateFactory;
    readonly IServiceProvider _serviceProvider;
    readonly ILogger _logger;
    
    /// <summary>
    /// create a new instance of <see cref="InProcessClient"/>
    /// </summary>
    /// <param name="middlewareDelegateFactory">the client middleware pipeline</param>
    /// <param name="serviceProvider">the ioc container, which will resolve dependencies from</param>
    /// <param name="logger">where a failed job is logged</param>
    public InProcessClient(
        MiddlewareDelegateFactory middlewareDelegateFactory,
        IServiceProvider serviceProvider,
        ILogger<InProcessClient>? logger = null)
    {
        _middlewareDelegateFactory = middlewareDelegateFactory;
        _serviceProvider = serviceProvider;
        _logger = (ILogger?)logger ?? NullLogger.Instance;
    }
    
    /// <summary>
    /// process the job in the same worker
    /// </summary>
    /// <remarks>
    /// a job which fails has already been recorded (and rescheduled) by the pipeline, the failure is logged and not
    /// rethrown (as <see cref="WorkerClient"/> does), so it cannot stop the leader's processing loop or the
    /// other jobs in the same batch. a cancellation of <paramref name="cancellationToken"/> is still thrown.
    /// </remarks>
    /// <param name="processJob">the job to process</param>
    /// <param name="cancellationToken">cancellation token</param>
    /// <exception cref="ArgumentNullException">Check for a null on incoming params</exception>
    public async Task DelegateJob(ProcessJob processJob, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(processJob);
        
        try
        {
            using var scope = _serviceProvider.CreateScope(); //being overly careful.
            var execute = _middlewareDelegateFactory.GetExecute(processJob.JobType);
            await execute(scope.ServiceProvider, processJob, cancellationToken);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception e)
        {
            _logger.LogError(e, "job {JobId} ({JobType}) failed: {Message}", processJob.Id, processJob.JobType, e.Message);
        }
    }
}