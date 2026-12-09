namespace Laters.Tests.Storage;

using Contexts.Simple;
using Laters.Configuration;
using Laters.Data;
using Laters.Data.Marten;
using Laters.Models;
using Laters.Tests.Infrastructure;
using Machine.Specifications;
using Marten;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using PowerAssert;

/// <summary>
/// the numbers behind the ready / scheduled / dead-lettered gauges: Marten 9 only supports asynchronous
/// data access (the query which enumerated synchronously threw, so the gauges were never filled), and
/// every query reads the whole job table, so the three numbers are read with one query.
/// </summary>
[Tags("correctness")]
[Subject("telemetry")]
class When_reading_the_metrics_from_marten
{
    static DefaultTestServer _testServer = null!;
    static CountingTelemetrySession _counting = null!;
    static Exception? _exception;
    static JobCounts _counts = null!;
    static int _queriesForTheCounts;
    static List<JobCounter> _ready = null!;
    static List<JobCounter> _scheduled = null!;
    static List<JobCounter> _deadLettered = null!;

    static string Hello = typeof(Hello).FullName!;
    static string Bye = typeof(Bye).FullName!;
    static string Dead = "Only.Dead.Type";

    Establish context = async () =>
    {
        //a worker does not process jobs, so the jobs stay as they are stored
        _testServer = new DefaultTestServer(role: Roles.Worker);
        _testServer.OverrideServices(services =>
        {
            services.RemoveAll<ITelemetrySession>();
            services.AddScoped<ITelemetrySession>(sp => new CountingTelemetrySession(sp.GetRequiredService<IQuerySession>()));
        });
        await _testServer.Setup();
    };

    Because of = async () =>
    {
        var now = DateTime.UtcNow;
        await _testServer.InScope(async services =>
        {
            var session = services.GetRequiredService<IDocumentSession>();
            Job Make(string type, DateTime scheduledFor, bool dead = false) => new()
            {
                Id = Guid.NewGuid().ToString("N"), JobType = type, Payload = "{}", ScheduledFor = scheduledFor, DeadLettered = dead
            };

            //hello: 2 due, 1 not due, 1 dead lettered. bye: 1 not due. a type which only has a dead lettered job.
            session.Store(Make(Hello, now.AddHours(-2)), Make(Hello, now.AddMinutes(-1)), Make(Hello, now.AddDays(30)), Make(Hello, now.AddHours(-3), dead: true));
            session.Store(Make(Bye, now.AddDays(30)));
            session.Store(Make(Dead, now.AddHours(-3), dead: true));
            await session.SaveChangesAsync();
        });

        try
        {
            await _testServer.InScope(async services =>
            {
                var telemetry = (CountingTelemetrySession)services.GetRequiredService<ITelemetrySession>();

                _counts = await telemetry.GetJobCounts();
                _queriesForTheCounts = telemetry.Reads;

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

    static long Of(List<JobCounter> counters, string type) => counters.Single(x => x.JobType == type).Count;

    It should_read_the_metrics = () =>
        PAssert.IsTrue(() => _exception == null);

    It should_count_the_ready_jobs_for_each_job_type = () =>
        PAssert.IsTrue(() => Of(_counts.Ready, Hello) == 2 && Of(_counts.Ready, Bye) == 0 && Of(_counts.Ready, Dead) == 0);

    It should_count_the_scheduled_jobs_for_each_job_type = () =>
        PAssert.IsTrue(() => Of(_counts.Scheduled, Hello) == 3 && Of(_counts.Scheduled, Bye) == 1 && Of(_counts.Scheduled, Dead) == 0);

    It should_count_the_dead_lettered_jobs_for_each_job_type = () =>
        PAssert.IsTrue(() => Of(_counts.Deadlettered, Hello) == 1 && Of(_counts.Deadlettered, Bye) == 0 && Of(_counts.Deadlettered, Dead) == 1);

    It should_read_the_storage_once_for_all_three = () =>
        PAssert.IsTrue(() => _queriesForTheCounts == 1);

    It should_give_the_same_numbers_to_the_single_gauge_methods = () =>
        PAssert.IsTrue(() =>
            Of(_ready, Hello) == 2 && Of(_scheduled, Hello) == 3 && Of(_deadLettered, Hello) == 1);

    Cleanup after = () => _testServer?.Dispose();
}

/// <summary>
/// counts how often the job table is read
/// </summary>
class CountingTelemetrySession : TelemetrySession
{
    public CountingTelemetrySession(IQuerySession querySession) : base(querySession) { }

    public int Reads;

    protected override Task<List<(string? JobType, int State, long Count)>> ReadCounts(string sql, DateTime now)
    {
        Reads++;
        return base.ReadCounts(sql, now);
    }
}
