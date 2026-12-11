namespace Laters.Tests.ForLater;

using ClientProcessing;
using ClientProcessing.Middleware;
using Dbones.Pipes;
using Dbones.Pipes.Dispatch;
using Infrastructure;
using Laters.Data;
using Laters.Models;
using Machine.Specifications;
using Microsoft.Extensions.DependencyInjection;
using PowerAssert;

[Subject("dispatcher")]
class When_scheduling_a_dispatcher_request
{
    static DefaultTestServer _server = null!;
    static DispatchObservations _observations = null!;
    static bool _removed;

    Establish context = async () =>
    {
        _observations = new DispatchObservations();
        _server = new DefaultTestServer();
        _server.OverrideServices(services =>
        {
            services.AddSingleton(_observations);
            services.AddScoped<IHandler<ScheduledRequest, int>, ScheduledRequestHandler>();
        });
        _server.AdditionalOverrideLaters((_, setup) =>
        {
            setup.AddJobHandler<DispatcherJobHandler<ScheduledRequest, int>>();
            setup.ClientActions.CustomActions.Add(typeof(ObserveLatersJob<>));
            setup.Dispatcher.Actions.Add(typeof(ObserveDispatch<,>));
        });
        await _server.Setup();
    };

    Because of = async () =>
    {
        var jobId = string.Empty;
        await _server.InScope(schedule =>
        {
            jobId = schedule.ForLater(new ScheduledRequest { Value = 21 });
        });
        await _observations.Completed.Task.WaitAsync(TimeSpan.FromSeconds(10));
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        while (!_removed)
        {
            await _server.InScope(async services =>
            {
                var session = services.GetRequiredService<ISession>();
                _removed = await session.GetById<Job>(jobId, timeout.Token) is null;
            });
            if (!_removed) await Task.Delay(25, timeout.Token);
        }
    };

    It should_dispatch_the_deserialized_payload = () =>
        PAssert.IsTrue(() => _observations.Value == 21);

    It should_run_the_configured_laters_dispatcher_actions = () =>
        PAssert.IsTrue(() => (int)_observations.Result! == 42);

    It should_resolve_actions_and_handlers_in_the_job_scope = () =>
        PAssert.IsTrue(() => _observations.LatersSession != null &&
                            ReferenceEquals(_observations.LatersSession, _observations.ActionSession) &&
                            ReferenceEquals(_observations.LatersSession, _observations.HandlerSession));

    It should_remove_the_successfully_processed_job = () =>
        PAssert.IsTrue(() => _removed);

    It should_forward_the_job_cancellation_token = () =>
        PAssert.IsTrue(() => _observations.HandlerToken.CanBeCanceled &&
                            _observations.ActionToken == _observations.HandlerToken);

    Cleanup after = () => _server?.Dispose();
}

public sealed class ScheduledRequest : IRequest<int>
{
    public int Value { get; set; }
}

public sealed class DispatchObservations
{
    public TaskCompletionSource Completed { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
    public int Value;
    public object? Result;
    public ISession? ActionSession;
    public ISession? LatersSession;
    public ISession? HandlerSession;
    public CancellationToken ActionToken;
    public CancellationToken HandlerToken;
}

public sealed class ObserveLatersJob<T>(ISession session, DispatchObservations observations) : IProcessAction<T>
{
    public async Task Execute(JobContext<T> context, Next<JobContext<T>> next)
    {
        observations.LatersSession = session;
        await next(context);
    }
}

public sealed class ScheduledRequestHandler(ISession session, DispatchObservations observations)
    : IHandler<ScheduledRequest, int>
{
    public Task<int> Handle(ScheduledRequest request, CancellationToken ct)
    {
        observations.Value = request.Value;
        observations.HandlerSession = session;
        observations.HandlerToken = ct;
        return Task.FromResult(request.Value * 2);
    }
}

public sealed class ObserveDispatch<TInput, TResult>(ISession session, DispatchObservations observations)
    : IAction<Invocation<TInput, TResult>>
{
    public async Task Execute(Invocation<TInput, TResult> invocation, Next<Invocation<TInput, TResult>> next)
    {
        observations.ActionSession = session;
        observations.ActionToken = invocation.Ct;
        await next(invocation);
        observations.Result = invocation.Result;
        observations.Completed.TrySetResult();
    }
}
