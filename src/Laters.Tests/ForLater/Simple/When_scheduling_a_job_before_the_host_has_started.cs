namespace Laters.Tests.ForLater.Simple;

using Contexts.Simple;
using Laters.Tests.Infrastructure;
using Machine.Specifications;
using Marten;
using Microsoft.Extensions.DependencyInjection;
using PowerAssert;

/// <summary>
/// an application can schedule work before the host (and the Laters hosted services) has started,
/// i.e. seeding in Program.cs between Build() and Run(). The job id must not depend on start-up order.
/// </summary>
[Tags("correctness")]
[Subject("for-later")]
class When_scheduling_a_job_before_the_host_has_started
{
    static DefaultTestServer _testServer = null!;
    static string? _jobId;
    static Exception? _exception;

    Establish context = () =>
    {
        _jobId = null;
        // keep the data: the reset on start up would delete the job we schedule before start up
        _testServer = new DefaultTestServer(data: TestData.Keep);
        _testServer.BeforeStart(async services =>
        {
            await services.GetRequiredService<IDocumentStore>().Advanced.Clean.DeleteAllDocumentsAsync();

            using var scope = services.CreateScope();
            var session = scope.ServiceProvider.GetRequiredService<IDocumentSession>();
            var schedule = scope.ServiceProvider.GetRequiredService<ISchedule>();
            _jobId = schedule.ForLater(new Hello { Name = "dave" });
            await session.SaveChangesAsync();
        });
    };

    Because of = async () =>
    {
        _exception = await Catch.ExceptionAsync(() => _testServer.Setup());
        if (_exception is null)
        {
            await Rig.Wait(() => _testServer.Monitor.NumberOfCallTicksFor<HelloJobHandler>() > 0);
        }
    };

    It should_schedule_the_job_without_an_error = () =>
        PAssert.IsTrue(() => _exception == null);

    It should_return_the_id_of_the_job = () =>
        PAssert.IsTrue(() => !string.IsNullOrEmpty(_jobId));

    It should_process_the_job_once_the_host_has_started = () =>
        PAssert.IsTrue(() => _testServer.Monitor.NumberOfCallTicksFor<HelloJobHandler>() == 1);

    Cleanup after = () =>
    {
        _testServer?.Dispose();
    };
}
