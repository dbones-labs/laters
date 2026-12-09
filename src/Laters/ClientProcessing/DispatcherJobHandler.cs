namespace Laters.ClientProcessing;

using Dbones.Pipes.Dispatch;

/// <summary>
/// Dispatches a scheduled request through the Pipes dispatcher configured in Laters.
/// </summary>
/// <typeparam name="TRequest">The serializable request used as the job payload.</typeparam>
/// <typeparam name="TResult">The request result, which is discarded after processing.</typeparam>
[Configuration.Ignore]
public sealed class DispatcherJobHandler<TRequest, TResult> : IJobHandler<TRequest>
    where TRequest : IRequest<TResult>
{
    readonly LatersDispatcher _dispatcher;

    /// <summary>
    /// Creates a handler using the dispatcher from the job's service scope.
    /// </summary>
    public DispatcherJobHandler(LatersDispatcher dispatcher)
    {
        _dispatcher = dispatcher;
    }

    /// <inheritdoc />
    public async Task Execute(JobContext<TRequest> jobContext)
    {
        jobContext.CancellationToken.ThrowIfCancellationRequested();
        await _dispatcher.Send(jobContext.Payload, jobContext.CancellationToken);
    }
}
