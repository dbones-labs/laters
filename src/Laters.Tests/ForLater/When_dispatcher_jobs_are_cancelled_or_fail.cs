namespace Laters.Tests.ForLater;

using ClientProcessing;
using Dbones.Pipes;
using Dbones.Pipes.Dispatch;
using Laters.Configuration;
using Laters.Data.InMemory;
using Machine.Specifications;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.DependencyInjection;
using PowerAssert;

[Subject("dispatcher")]
class When_dispatcher_jobs_are_cancelled_or_fail
{
    static readonly InvalidOperationException Failure = new("request failed");
    static Exception? _cancelled;
    static Exception? _failed;
    static int _callsAfterCancellation;
    static int _calls;

    Because of = async () =>
    {
        using var host = Host.CreateDefaultBuilder()
            .UseDefaultServiceProvider(options => options.ValidateScopes = true)
            .ConfigureLaters((_, setup) =>
            {
                setup.Configuration.Role = Roles.Worker;
                setup.UseStorage<UseMemory>();
                setup.AddJobHandler<DispatcherJobHandler<ScheduledRequest, int>>();
            })
            .ConfigureServices(services =>
                services.AddScoped<IHandler<ScheduledRequest, int>, ThrowingHandler>())
            .Build();
        await using var scope = host.Services.CreateAsyncScope();
        var handler = scope.ServiceProvider.GetRequiredService<IJobHandler<ScheduledRequest>>();
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();

        try
        {
            await handler.Execute(new JobContext<ScheduledRequest>
            {
                Payload = new ScheduledRequest(),
                CancellationToken = cancellation.Token
            });
        }
        catch (Exception exception)
        {
            _cancelled = exception;
        }
        _callsAfterCancellation = _calls;

        try
        {
            await handler.Execute(new JobContext<ScheduledRequest> { Payload = new ScheduledRequest() });
        }
        catch (Exception exception)
        {
            _failed = exception;
        }
    };

    It should_observe_cancellation_before_dispatch = () =>
        PAssert.IsTrue(() => _cancelled is OperationCanceledException && _callsAfterCancellation == 0);

    It should_propagate_handler_failures_to_the_job_pipeline = () =>
        PAssert.IsTrue(() => ReferenceEquals(_failed, Failure) && _calls == 1);

    public sealed class ThrowingHandler : IHandler<ScheduledRequest, int>
    {
        public Task<int> Handle(ScheduledRequest request, CancellationToken ct)
        {
            _calls++;
            throw Failure;
        }
    }
}
