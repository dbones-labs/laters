namespace Laters.Tests.ForLater;

using ClientProcessing;
using Dbones.Pipes;
using Dbones.Pipes.Dispatch;
using Laters.Configuration;
using Laters.Data.InMemory;
using Machine.Specifications;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using PowerAssert;

[Subject("dispatcher")]
class When_configuring_an_isolated_laters_dispatcher
{
    static readonly List<Outcome> Outcomes = new();

    Because of = async () =>
    {
        Outcomes.Add(await Run(appFirst: true));
        Outcomes.Add(await Run(appFirst: false));
    };

    It should_preserve_the_applications_dispatcher_in_either_registration_order = () =>
        PAssert.IsTrue(() => Outcomes.All(result => result.AppPath == "app-before,handler,app-after"));

    It should_run_only_laters_actions_in_the_configured_order = () =>
        PAssert.IsTrue(() => Outcomes.All(result =>
            result.LatersPath == "first-before,second-before,handler,second-after,first-after"));

    It should_use_the_existing_scope_for_actions_and_handlers = () =>
        PAssert.IsTrue(() => Outcomes.All(result => result.SharedScope && result.InjectedAppDispatcher));

    It should_snapshot_configuration_for_lazily_created_service_pipelines = () =>
        PAssert.IsTrue(() => Outcomes.All(result => result.ServiceCallsIsolated));

    static async Task<Outcome> Run(bool appFirst)
    {
        var trace = new Trace();
        PipelineOptions configured = null!;
        var builder = Host.CreateDefaultBuilder()
            .UseDefaultServiceProvider(options => options.ValidateScopes = true);
        if (appFirst) builder.ConfigureServices(AddAppDispatcher);

        builder.ConfigureLaters((_, setup) =>
        {
            setup.Configuration.Role = Roles.Worker;
            setup.UseStorage<UseMemory>();
            setup.Dispatcher.Actions.Add(typeof(FirstAction<,>));
            setup.Dispatcher.Actions.Add(typeof(SecondAction<,>));
            configured = setup.Dispatcher;
        });
        if (!appFirst) builder.ConfigureServices(AddAppDispatcher);
        builder.ConfigureServices(services =>
        {
            services.AddSingleton(trace);
            services.AddScoped<ScopeStamp>();
            services.AddScoped<IHandler<Request, int>, RequestHandler>();
            services.AddScoped<EchoService>();
        });
        using var host = builder.Build();
        // These edits must not affect either an existing or a later closed pipeline.
        configured.Actions.Clear();
        configured.Actions.Add(typeof(object));
        await using var scope = host.Services.CreateAsyncScope();
        var app = scope.ServiceProvider.GetRequiredService<IDispatcher>();
        var laters = scope.ServiceProvider.GetRequiredService<LatersDispatcher>();
        var stamp = scope.ServiceProvider.GetRequiredService<ScopeStamp>();

        await app.Send(new Request());
        var appPath = string.Join(",", trace.Events);
        trace.Events.Clear();
        await laters.Send(new Request());
        var latersPath = string.Join(",", trace.Events);
        var injectedAppDispatcher = ReferenceEquals(trace.HandlerDispatcher, app);

        const string servicePath = "first-before,second-before,service,second-after,first-after";
        trace.Events.Clear();
        var direct = await laters.ServiceCall<EchoService, string, string>("direct", (service, input) => service.Echo(input));
        var isolated = direct == "direct" && string.Join(",", trace.Events) == servicePath;
        trace.Events.Clear();
        var selected = await laters.ServiceCall<EchoService, string, string>("selected", service => service.Echo);
        isolated &= selected == "selected" && string.Join(",", trace.Events) == servicePath;
        trace.Events.Clear();
        await laters.ServiceCall<EchoService, string>("notify", (service, input) => service.Notify(input));
        isolated &= string.Join(",", trace.Events) == servicePath;

        return new Outcome(appPath, latersPath, trace.Stamps.All(value => ReferenceEquals(value, stamp)),
            injectedAppDispatcher, isolated);
    }

    static void AddAppDispatcher(IServiceCollection services) =>
        services.AddDispatcher(options => options.Actions.Add(typeof(AppAction<,>)));

    sealed record Outcome(string AppPath, string LatersPath, bool SharedScope,
        bool InjectedAppDispatcher, bool ServiceCallsIsolated);

    public sealed record Request : IRequest<int>;
    public sealed class ScopeStamp;
    public sealed class Trace
    {
        public List<string> Events { get; } = new();
        public List<ScopeStamp> Stamps { get; } = new();
        public IDispatcher? HandlerDispatcher;
    }

    public sealed class RequestHandler(Trace trace, ScopeStamp stamp, IDispatcher dispatcher) : IHandler<Request, int>
    {
        public Task<int> Handle(Request request, CancellationToken ct)
        {
            trace.Events.Add("handler");
            trace.Stamps.Add(stamp);
            trace.HandlerDispatcher = dispatcher;
            return Task.FromResult(42);
        }
    }

    public sealed class EchoService(Trace trace, ScopeStamp stamp)
    {
        public Task<string> Echo(string input)
        {
            trace.Events.Add("service");
            trace.Stamps.Add(stamp);
            return Task.FromResult(input);
        }

        public async Task Notify(string input) => await Echo(input);
    }

    public abstract class TrackAction<TInput, TResult>(Trace trace, ScopeStamp stamp, string name)
        : IAction<Invocation<TInput, TResult>>
    {
        public async Task Execute(Invocation<TInput, TResult> invocation, Next<Invocation<TInput, TResult>> next)
        {
            trace.Events.Add(name + "-before");
            trace.Stamps.Add(stamp);
            await next(invocation);
            trace.Events.Add(name + "-after");
        }
    }

    public sealed class AppAction<TInput, TResult>(Trace trace, ScopeStamp stamp)
        : TrackAction<TInput, TResult>(trace, stamp, "app");
    public sealed class FirstAction<TInput, TResult>(Trace trace, ScopeStamp stamp)
        : TrackAction<TInput, TResult>(trace, stamp, "first");
    public sealed class SecondAction<TInput, TResult>(Trace trace, ScopeStamp stamp)
        : TrackAction<TInput, TResult>(trace, stamp, "second");
}
