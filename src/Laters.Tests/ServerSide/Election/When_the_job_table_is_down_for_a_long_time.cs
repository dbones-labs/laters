namespace Laters.Tests.ServerSide.Election;

using Contexts.Simple;
using Infrastructure;
using Machine.Specifications;
using PowerAssert;

/// <summary>
/// the job table cannot be read, the leader record can (a partial outage): the node keeps the lease, so its loops are active and
/// each says it fails: the first failure with its exception, a line each summary interval, and one line when it works again.
/// The election has nothing to say.
/// <br />The time is scaled as in <see cref="When_the_storage_is_down_for_every_node_for_a_long_time"/>.
/// </summary>
[Tags("correctness")]
[Subject("leader")]
class When_the_job_table_is_down_for_a_long_time
{
    static DefaultTestServer _testServer = null!;
    static readonly StorageOutage _outage = new();
    static readonly LoopLogs _logs = new();
    static int _intervals;
    static int _outageSeconds;
    static int _worksAgainWhileDown;
    static int _withExceptionWhileDown;
    static int _warningsAndErrorsWhileDown;

    Establish context = async () =>
    {
        _outageSeconds = int.TryParse(Environment.GetEnvironmentVariable("LATERS_SPEC_OUTAGE_SECONDS"), out var s) ? s : 15;
        _intervals = 5;

        _testServer = new DefaultTestServer();
        _testServer.OverrideServices(services =>
        {
            _outage.Apply(services);
            _logs.Apply(services);
        });
        _testServer.AdditionalOverrideLaters((_, setup) =>
        {
            setup.Configuration.FailureSummaryIntervalInSeconds = _outageSeconds / _intervals;
            setup.Configuration.CheckTelemetryInSeconds = 5;
        });
        await _testServer.Setup();
        await Rig.Wait(() => _testServer.Leader.IsLeader);
        await _testServer.InScope(schedule => schedule.ForLater(new Hello { Name = "before the outage" }));
        await Rig.Wait(() => _testServer.Monitor.NumberOfCallTicksFor<HelloJobHandler>() == 1);
    };

    Because of = async () =>
    {
        _outage.JobTable = true;
        await Task.Delay(TimeSpan.FromSeconds(_outageSeconds));

        _worksAgainWhileDown = _logs.All.Sum(LoopLogs.WorksAgain);
        _withExceptionWhileDown = _logs.WithAnException;
        _warningsAndErrorsWhileDown = _logs.WarningsAndErrors;

        _outage.JobTable = false;
        await Rig.Wait(() => LoopLogs.WorksAgain(_logs.Poll) == 1 && LoopLogs.WorksAgain(_logs.Cron) == 1 && LoopLogs.WorksAgain(_logs.Metrics) == 1, TimeSpan.FromSeconds(40));

        Console.WriteLine($"OUTAGE-COUNTS partial outage of {_outageSeconds}s: warnings+errors while down={_warningsAndErrorsWhileDown}, with an exception={_withExceptionWhileDown}, " +
            $"poll failed={LoopLogs.Failed(_logs.Poll)} still-failing={LoopLogs.StillFailing(_logs.Poll)}, cron failed={LoopLogs.Failed(_logs.Cron)} still-failing={LoopLogs.StillFailing(_logs.Cron)}, " +
            $"metrics failed={LoopLogs.Failed(_logs.Metrics)} still-failing={LoopLogs.StillFailing(_logs.Metrics)}; worksAgainWhileDown={_worksAgainWhileDown}");
    };

    It should_stay_the_leader = () =>
        PAssert.IsTrue(() => _testServer.Leader.IsLeader && LoopLogs.Count(_logs.Election, m => m.StartsWith("No longer leader")) == 0);

    It should_say_nothing_about_the_election = () =>
        PAssert.IsTrue(() => _logs.Election.Entries.Count(e => e.Level >= Microsoft.Extensions.Logging.LogLevel.Warning) == 0);

    It should_log_the_first_failure_of_each_loop_with_its_exception_once = () =>
        PAssert.IsTrue(() => LoopLogs.Failed(_logs.Poll) == 1 && LoopLogs.Failed(_logs.Cron) == 1 && LoopLogs.Failed(_logs.Metrics) == 1 && _withExceptionWhileDown == 3);

    It should_not_say_a_loop_works_again_while_it_fails = () =>
        PAssert.IsTrue(() => _worksAgainWhileDown == 0);

    It should_go_on_saying_the_poll_fails_but_not_each_time = () =>
        PAssert.IsTrue(() => LoopLogs.StillFailing(_logs.Poll) >= 1 && LoopLogs.StillFailing(_logs.Poll) <= _intervals);

    It should_log_few_warnings_and_errors_in_all = () =>
        PAssert.IsTrue(() => _warningsAndErrorsWhileDown <= 3 * (1 + _intervals));

    It should_say_each_loop_works_again_once_the_table_is_back = () =>
        PAssert.IsTrue(() => LoopLogs.WorksAgain(_logs.Poll) == 1 && LoopLogs.WorksAgain(_logs.Cron) == 1 && LoopLogs.WorksAgain(_logs.Metrics) == 1);

    Cleanup after = () => _testServer?.Dispose();
}
