namespace Laters.ClientProcessing;

using System.Runtime.CompilerServices;
using Dbones.Pipes.Dispatch;

/// <summary>
/// The job-scoped Pipes dispatcher configured through Laters, independently of the application's dispatcher.
/// </summary>
public sealed class LatersDispatcher : IDispatcher
{
    readonly IDispatcher _dispatcher;

    /// <summary>
    /// Creates a dispatcher using the current job scope.
    /// </summary>
    public LatersDispatcher(IServiceProvider scope)
    {
        _dispatcher = new Dispatcher(new PipelineServices(scope));
    }

    /// <inheritdoc />
    public Task<TResult> Send<TResult>(IRequest<TResult> request, CancellationToken ct = default) =>
        _dispatcher.Send(request, ct);

    /// <inheritdoc />
    public Task<TResult> ServiceCall<TService, TInput, TResult>(TInput input,
        Func<TService, TInput, Task<TResult>> call, CancellationToken ct = default,
        [CallerArgumentExpression("call")] string? operation = null) where TService : notnull =>
        _dispatcher.ServiceCall(input, call, ct, operation);

    /// <inheritdoc />
    public Task<TResult> ServiceCall<TService, TInput, TResult>(TInput input,
        Func<TService, Func<TInput, Task<TResult>>> select, CancellationToken ct = default,
        [CallerArgumentExpression("select")] string? operation = null) where TService : notnull =>
        _dispatcher.ServiceCall(input, select, ct, operation);

    /// <inheritdoc />
    public Task ServiceCall<TService, TInput>(TInput input, Func<TService, TInput, Task> call,
        CancellationToken ct = default, [CallerArgumentExpression("call")] string? operation = null)
        where TService : notnull => _dispatcher.ServiceCall(input, call, ct, operation);

    // Pipes 2.0 resolves pipelines by their unkeyed type. Redirect just those lookups;
    // action and handler dependencies continue to resolve from the caller's real scope.
    sealed class PipelineServices : IServiceProvider
    {
        readonly IServiceProvider _scope;

        public PipelineServices(IServiceProvider scope)
        {
            _scope = scope;
        }

        public object? GetService(Type serviceType)
        {
            if (serviceType.IsGenericType)
            {
                var definition = serviceType.GetGenericTypeDefinition();
                if (definition == typeof(InvocationPipeline<,>))
                {
                    var pipelineType = typeof(LatersInvocationPipeline<,>)
                        .MakeGenericType(serviceType.GenericTypeArguments);
                    return ((ILatersInvocationPipeline)_scope.GetRequiredService(pipelineType)).Pipeline;
                }

                if (definition == typeof(InvokeAction<,>))
                {
                    return ActivatorUtilities.CreateInstance(_scope, serviceType);
                }
            }

            return _scope.GetService(serviceType);
        }
    }
}

internal sealed class LatersDispatcherConfiguration
{
    public LatersDispatcherConfiguration(PipelineOptions options)
    {
        Options.Actions.AddRange(options.Actions);
    }

    public PipelineOptions Options { get; } = new();
}

internal interface ILatersInvocationPipeline
{
    object Pipeline { get; }
}

internal sealed class LatersInvocationPipeline<TInput, TResult> : ILatersInvocationPipeline
{
    public LatersInvocationPipeline(LatersDispatcherConfiguration configuration)
    {
        Pipeline = new InvocationPipeline<TInput, TResult>(configuration.Options);
    }

    public object Pipeline { get; }
}
