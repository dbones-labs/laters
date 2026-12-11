namespace Laters.Tests.ForLater.Simple;

using Contexts.Ordered;
using Laters.Infrastructure;
using Laters.Tests.Infrastructure;
using Machine.Specifications;
using Marten;
using Microsoft.Extensions.DependencyInjection;
using PowerAssert;

/// <summary>
/// a backlog is processed oldest first (by when the job was due), so the oldest jobs do not starve.
/// </summary>
[Tags("correctness")]
[Subject("for-later")]
class When_processing_a_backlog_of_jobs
{
    static DefaultTestServer _testServer = null!;
    static string[] _processed = null!;

    Establish context = () =>
    {
        while (OrderedJobHandler.Processed.TryDequeue(out _)) { }

        // keep the data: the reset on start up would delete the backlog we create before start up
        _testServer = new DefaultTestServer(data: TestData.Keep);
        _testServer.BeforeStart(async services =>
        {
            await services.GetRequiredService<IDocumentStore>().Advanced.Clean.DeleteAllDocumentsAsync();

            using var scope = services.CreateScope();
            var session = scope.ServiceProvider.GetRequiredService<IDocumentSession>();
            var schedule = scope.ServiceProvider.GetRequiredService<ISchedule>();
            var now = SystemDateTime.UtcNow;

            // scheduled in a mixed order, all due before the host starts
            schedule.ForLater(new Ordered { Name = "second" }, now.AddMinutes(-2));
            schedule.ForLater(new Ordered { Name = "third" }, now.AddMinutes(-1));
            schedule.ForLater(new Ordered { Name = "first" }, now.AddMinutes(-3));
            await session.SaveChangesAsync();
        });
    };

    Because of = async () =>
    {
        await _testServer.Setup();
        await Rig.Wait(() => OrderedJobHandler.Processed.Count == 3);
        _processed = OrderedJobHandler.Processed.ToArray();
    };

    It should_process_the_oldest_due_job_first = () =>
        PAssert.IsTrue(() => string.Join(",", _processed) == "first,second,third");

    Cleanup after = () =>
    {
        _testServer?.Dispose();
    };
}
