namespace Laters.Tests.Telemetry;

using Contexts.Simple;
using Laters.Data;
using Laters.Data.Marten;
using Laters.Infrastructure.Telemetry;
using Laters.Tests.Infrastructure;
using Machine.Specifications;
using Marten;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using PowerAssert;

/// <summary>
/// one scan of the leader reads the job table once for the three gauges. (Each read is a scan of the whole table: the runner
/// asking for the ready, scheduled and dead lettered jobs one gauge at a time reads it three times, and no other spec noticed:
/// they test the storage session, not what the runner asks of it.)
/// </summary>
[Tags("correctness")]
[Subject("telemetry")]
class When_the_metrics_runner_scans
{
    static DefaultTestServer _testServer = null!;
    static int _reads;
    static StorageMetricsRunner _runner = null!;

    class CountingReads : TelemetrySession
    {
        public CountingReads(IQuerySession querySession) : base(querySession) { }

        protected override Task<List<(string? JobType, int State, long Count)>> ReadCounts(string sql, DateTime now)
        {
            Interlocked.Increment(ref _reads);
            return base.ReadCounts(sql, now);
        }
    }

    Establish context = async () =>
    {
        _reads = 0;
        _testServer = new DefaultTestServer();
        _testServer.OverrideServices(services =>
        {
            services.RemoveAll<ITelemetrySession>();
            services.AddScoped<ITelemetrySession>(sp => new CountingReads(sp.GetRequiredService<IQuerySession>()));
        });
        //(the loop does not scan again within the spec, it is the scan below which is counted)
        _testServer.AdditionalOverrideLaters((_, setup) => setup.Configuration.CheckTelemetryInSeconds = 3600);
        await _testServer.Setup();
        await Rig.Wait(() => _testServer.Leader.IsLeader);
        await _testServer.InScope(schedule => schedule.ForLater(new Hello { Name = "a job to count" }, DateTime.UtcNow.AddDays(1)));
        await Task.Delay(TimeSpan.FromSeconds(2));
    };

    Because of = async () =>
    {
        var before = Volatile.Read(ref _reads);
        await _testServer.InScope(async services =>
        {
            _runner = services.GetRequiredService<StorageMetricsRunner>();
            await _runner.Scan();
        });
        _reads = Volatile.Read(ref _reads) - before;
    };

    It should_read_the_job_table_once = () =>
        PAssert.IsTrue(() => _reads == 1);

    It should_fill_the_three_gauges = () =>
        PAssert.IsTrue(() => _runner.Scheduled.Sum(x => x.Value) >= 1 && _runner.Ready != null && _runner.Deadlettered != null);

    Cleanup after = () => _testServer?.Dispose();
}
