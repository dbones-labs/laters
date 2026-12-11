---
outline: deep
---

# Job Handler.

This is the mechanism in which we apply logic for Job Types (the logic which handles the Job)

> [!NOTE]
> `Laters` uses the Job Type in order to select the correct handler. And you should consider using 1 Handler per Job Type.

## Implementing.

If a job of Type `Hello`, has been queued up to be processed

each action has a few things you need to consider to apply logic while processing jobs.

- 1️⃣ - implement the `IJobHandler<T>` interface, where `<T>` is the Job Type
- 2️⃣ - dependency injection
- 3️⃣ - implement `Execute`, which takes in 2 objects
  - `context` - this is the job that is being processed any any additional context.

```csharp
using Laters.ClientProcessing;

public class HelloJobHandler : IJobHandler<Hello> // 1️⃣
{
    private readonly ILogger<HelloJobHandler> _logger;

    // 2️⃣
    public HelloJobHandler(ILogger<HelloJobHandler> logger)
    {
        _logger = logger;
    }
    
    // 3️⃣
    public async Task Execute(JobContext<Hello> jobContext)
    {
        var name = jobContext.Payload.Name;
        _logger.LogInformation("hello {Name}", name);
        
        await Task.CompletedTask;
    }
}
```


## Configuring.

> [!NOTE]
> Handlers are registered under `Scoped` with the IoC container.


there are 2 ways to register Handlers

- AutoScanning - Recommended (it's just simpler)
- Manual 


### AutoScanning.

> [!NOTE]
> Annotate any handler with `[Ignore]`, which you do not want to auto scan

This will scan the currently running Application for all the Handlers.

- 1️⃣ - Apply the `ConfigureLaters` located on the `HostBuilder`
- 2️⃣ - `ScanForJobHandlers` will auto-wire any `IJobHandler<T>` in the running application, you can provide the assembly to scan.

```csharp

//1️⃣
builder.WebHost.ConfigureLaters((context, setup) =>
{
    //2️⃣
    setup.ScanForJobHandlers();

    //....
});
```

### Inform the pipeline of this action.

If you prefer you can wire up Handler manually, one by one.

- 1️⃣ - Apply the `ConfigureLaters` located on the `HostBuilder`
- 2️⃣ - `AddJobHandler` against any `JobHandler` you would like to register.

```csharp
//1️⃣
builder.WebHost.ConfigureLaters((context, setup) =>
{
    //2️⃣
   setup.AddJobHandler<HelloJobHandler>();;

    //....
});
```

## Dispatching a Pipes request

Laters supports Dbones.Pipes 2.0 requests through `DispatcherJobHandler<TRequest, TResult>`.
This raises the minimum Pipes dependency from 1.0.5 to 2.0.0. Applications pinning
Pipes 1.x must upgrade and check compatibility before consuming this release.
Register the dispatcher and its request handlers in the application, then register the
adapter as the Laters job handler:

```csharp
using Dbones.Pipes;
using Dbones.Pipes.Dispatch;
using Laters;
using Laters.ClientProcessing;

builder.Services.AddScoped<IHandler<SendGreeting, Unit>, SendGreetingHandler>();

builder.WebHost.ConfigureLaters((context, setup) =>
{
    setup.AddJobHandler<DispatcherJobHandler<SendGreeting, Unit>>();
    setup.Dispatcher.Actions.Add(typeof(TraceDispatch<,>));
    // Configure storage and the worker endpoint as usual.
});

public sealed class TraceDispatch<TInput, TResult>(ILogger<TraceDispatch<TInput, TResult>> logger)
    : IAction<Invocation<TInput, TResult>>
{
    public async Task Execute(Invocation<TInput, TResult> invocation, Next<Invocation<TInput, TResult>> next)
    {
        logger.LogInformation("Dispatching {Target}", invocation.Target);
        await next(invocation);
    }
}

public sealed record SendGreeting(string Name) : IRequest<Unit>;

public sealed class SendGreetingHandler(ILogger<SendGreetingHandler> logger)
    : IHandler<SendGreeting, Unit>
{
    public Task<Unit> Handle(SendGreeting request, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        logger.LogInformation("Hello {Name}", request.Name);
        return Task.FromResult(default(Unit));
    }
}
```

Schedule the request payload with `schedule.ForLater(new SendGreeting("Dave"))`.
The request must be serializable with `System.Text.Json`. Register the adapter explicitly
for each request type; it is excluded from assembly scanning because it is an open generic.
Use one Laters job handler per payload type. Do not also register or scan an
`IJobHandler<TRequest>` for the same payload: duplicate registrations can override
one another according to registration order.

The adapter resolves the dispatcher in the job's scope and forwards the job cancellation
token. Laters still applies its tracing, failure handling, persistence, cron and custom
actions around dispatch. Only the actions in `setup.Dispatcher.Actions` run inside that pipeline.
Handler exceptions propagate to Laters' [retry handling](./retries.md). Request results are discarded;
use `Unit` for commands without a result.

Laters registers its own scoped `LatersDispatcher`, with a separate pipeline configuration.
It does not register or replace the application's `IDispatcher`, `PipelineOptions`, or
Pipes pipelines. An application that already uses `AddDispatcher` keeps its own actions;
those actions do not run on Laters requests. Inject `LatersDispatcher` when explicitly
sending through the Laters pipeline, or `IDispatcher` for the application's pipeline.

Configure dispatcher actions with `setup.Dispatcher.Actions` and job middleware with
`setup.ClientActions.CustomActions` inside `ConfigureLaters`. Both lists run in insertion
order and configured custom action types are registered as scoped services unless the
application has already registered them with another lifetime. Dispatcher configuration
is copied when Laters is configured; later edits to the list have no effect.

Request handlers still resolve from the ordinary job scope. Register them directly as
above or use `AddHandlersFrom` from the
[Pipes dispatcher documentation](https://dbones-labs.github.io/dbones.pipes/quick-examples/dispatcher.html).
