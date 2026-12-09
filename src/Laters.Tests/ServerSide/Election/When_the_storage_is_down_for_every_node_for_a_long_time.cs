namespace Laters.Tests.ServerSide.Election;

using Contexts.Simple;
using Infrastructure;
using Laters.ServerProcessing;
using Machine.Specifications;
using PowerAssert;

/// <summary>
/// the storage is down for everything (a full outage, the case an alert has to catch): the leader steps down after 4 seconds, and
/// from then on its loops return at once because it is not the leader, which is not a success: they must not log that they work
/// again. The election is the loop which fails: it logs its first failure with the exception, a line each summary interval, and
/// that it works again; "No longer leader" and "Promoted to leader" once each. (It used to log a warning with a stack trace on
/// every check, about 100 in 5 minutes, and the loops logged "works again" 3 seconds into the outage.)
/// <br />The time is scaled: the outage lasts 5 summary intervals as a 5 minute outage does with the default of a minute
/// (<c>LATERS_SPEC_OUTAGE_SECONDS</c>, default 15 seconds with an interval of 3).
/// </summary>
[Tags("correctness")]
[Subject("election")]
class When_the_storage_is_down_for_every_node_for_a_long_time
{
    static DefaultTestServer _testServer = null!;
    static readonly StorageOutage _outage = new();
    static readonly LoopLogs _logs = new();
    static int _worksAgainWhileDown;
    static int _noLongerLeaderWhileDown;
    static int _electionLinesWhileDown;
    static int _warningsAndErrorsWhileDown;
    static int _withExceptionWhileDown;
    static int _intervals;

    Establish context = async () =>
    {
        var seconds = int.TryParse(Environment.GetEnvironmentVariable("LATERS_SPEC_OUTAGE_SECONDS"), out var s) ? s : 15;
        _intervals = 5;
        var interval = seconds / _intervals;

        _testServer = new DefaultTestServer();
        _testServer.OverrideServices(services =>
        {
            _outage.Apply(services);
            _logs.Apply(services);
        });
        _testServer.AdditionalOverrideLaters((_, setup) =>
        {
            setup.Configuration.FailureSummaryIntervalInSeconds = interval;
            setup.Configuration.CheckTelemetryInSeconds = 5;
        });
        await _testServer.Setup();
        await Rig.Wait(() => _testServer.Leader.IsLeader);
        await _testServer.InScope(schedule => schedule.ForLater(new Hello { Name = "before the outage" }));
        await Rig.Wait(() => _testServer.Monitor.NumberOfCallTicksFor<HelloJobHandler>() == 1);
        _outageSeconds = seconds;
    };

    static int _outageSeconds;

    Because of = async () =>
    {
        _outage.Everything = true;
        await Task.Delay(TimeSpan.FromSeconds(_outageSeconds));

        _worksAgainWhileDown = _logs.All.Sum(LoopLogs.WorksAgain);
        _noLongerLeaderWhileDown = LoopLogs.Count(_logs.Election, m => m.StartsWith("No longer leader"));
        _electionLinesWhileDown = _logs.Election.Entries.Count(e => e.Level >= Microsoft.Extensions.Logging.LogLevel.Warning);
        _warningsAndErrorsWhileDown = _logs.WarningsAndErrors;
        _withExceptionWhileDown = _logs.WithAnException;

        _outage.Everything = false;
        await Rig.Wait(() => _testServer.Leader.IsLeader, TimeSpan.FromSeconds(30));
        await Task.Delay(TimeSpan.FromSeconds(3));

        //(what an operator would count; the numbers of a 5 minute outage are in the notes)
        Console.WriteLine($"OUTAGE-COUNTS full outage of {_outageSeconds}s: warnings+errors while down={_warningsAndErrorsWhileDown}, with an exception={_withExceptionWhileDown}, " +
            $"election: failed={LoopLogs.Failed(_logs.Election)} still-failing={LoopLogs.StillFailing(_logs.Election)} works-again={LoopLogs.WorksAgain(_logs.Election)} no-longer-leader={_noLongerLeaderWhileDown}; " +
            $"worksAgainWhileDown={_worksAgainWhileDown}; all lines at the end: {_logs.All.Sum(x => x.Entries.Count(e => e.Level >= Microsoft.Extensions.Logging.LogLevel.Warning))} warnings+errors");
    };

    It should_have_stepped_down_once = () =>
        PAssert.IsTrue(() => _noLongerLeaderWhileDown == 1);

    It should_not_say_a_loop_works_again_while_the_storage_is_down = () =>
        PAssert.IsTrue(() => _worksAgainWhileDown == 0);

    It should_log_the_first_failure_of_the_election_with_its_exception_once = () =>
        PAssert.IsTrue(() => LoopLogs.Failed(_logs.Election) == 1 && _logs.Election.Entries.Count(e => e.Exception != null) == 1);

    It should_go_on_saying_the_election_fails_each_summary_interval = () =>
        PAssert.IsTrue(() => LoopLogs.StillFailing(_logs.Election) >= _intervals - 2 && LoopLogs.StillFailing(_logs.Election) <= _intervals);

    It should_not_log_a_line_with_a_stack_trace_for_each_check = () =>
        PAssert.IsTrue(() => _withExceptionWhileDown <= 4);

    It should_log_few_warnings_and_errors_in_all = () =>
        PAssert.IsTrue(() => _warningsAndErrorsWhileDown <= 4 + 4 * _intervals);

    It should_say_the_election_works_again_once_the_storage_is_back = () =>
        PAssert.IsTrue(() => LoopLogs.WorksAgain(_logs.Election) == 1);

    It should_promote_the_node_again_once = () =>
        PAssert.IsTrue(() => LoopLogs.Count(_logs.Election, m => m == "Promoted to leader") == 2);

    It should_lead_again = () =>
        PAssert.IsTrue(() => _testServer.Leader.IsLeader);

    Cleanup after = () => _testServer?.Dispose();
}
