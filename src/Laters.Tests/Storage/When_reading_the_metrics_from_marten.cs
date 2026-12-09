namespace Laters.Tests.Storage;

using Contexts.Simple;
using Laters.Data;
using Laters.Tests.Infrastructure;
using Machine.Specifications;
using Microsoft.Extensions.DependencyInjection;
using PowerAssert;

/// <summary>
/// the numbers behind the ready / scheduled / dead-lettered gauges: Marten 9 only supports asynchronous
/// data access, the query which enumerated synchronously threw (so the gauges were never filled)
/// </summary>
[Tags("correctness")]
[Subject("telemetry")]
class When_reading_the_metrics_from_marten
{
    static DefaultTestServer _testServer = null!;
    static Exception? _exception;
    static List<JobCounter> _ready = null!;
    static List<JobCounter> _scheduled = null!;
    static List<JobCounter> _deadLettered = null!;

    Establish context = async () =>
    {
        _testServer = new DefaultTestServer();
        await _testServer.Setup();
    };

    Because of = async () =>
    {
        // far in the future, the leader does not process them while we count
        var later = DateTime.UtcNow.AddDays(30);
        await _testServer.InScope(schedule =>
        {
            schedule.ForLater(new Hello { Name = "a" }, later);
            schedule.ForLater(new Hello { Name = "b" }, later);
            schedule.ForLater(new Bye { Name = "c" }, later);
        });

        try
        {
            await _testServer.InScope(async services =>
            {
                var telemetry = services.GetRequiredService<ITelemetrySession>();
                _ready = await telemetry.GetReadyJobs();
                _scheduled = await telemetry.GetScheduledJobs();
                _deadLettered = await telemetry.GetDeadletterJobs();
            });
        }
        catch (Exception exception)
        {
            _exception = exception;
        }
    };

    It should_read_the_metrics = () =>
        PAssert.IsTrue(() => _exception == null);

    It should_count_the_scheduled_jobs_for_each_job_type = () =>
        PAssert.IsTrue(() =>
            _scheduled.Single(x => x.JobType == typeof(Hello).FullName).Count == 2
            && _scheduled.Single(x => x.JobType == typeof(Bye).FullName).Count == 1);

    It should_not_count_the_jobs_which_are_not_due_as_ready = () =>
        PAssert.IsTrue(() => _ready.All(x => x.Count == 0));

    It should_not_count_dead_lettered_jobs_when_there_are_none = () =>
        PAssert.IsTrue(() => _deadLettered.All(x => x.Count == 0));

    Cleanup after = () => _testServer?.Dispose();
}
