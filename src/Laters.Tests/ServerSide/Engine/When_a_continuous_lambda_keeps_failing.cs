namespace Laters.Tests.ServerSide.Engine;

using Laters.ServerProcessing;
using Laters.ServerProcessing.Triggers;
using Laters.Tests.Infrastructure;
using Machine.Specifications;
using Microsoft.Extensions.Logging;
using PowerAssert;

/// <summary>
/// the database is down for an hour: the leader logged about 360 errors (each with a stack trace). The first failure is an error
/// with its exception, a failure which goes on is one line each summary interval (a minute in production), and one line says how
/// long it lasted when it is over. A new failure after that is a first failure again.
/// </summary>
[Tags("correctness")]
[Subject(typeof(ContinuousLambda))]
class When_a_continuous_lambda_keeps_failing
{
    static CapturingLogger _logger = null!;
    static ContinuousLambda _sut = null!;
    static CancellationTokenSource _cancellation = null!;
    static volatile bool _down;
    static int _calls;
    static int _callsWhileDown;

    Establish context = () =>
    {
        _logger = new CapturingLogger();
        _cancellation = new CancellationTokenSource();
        _down = true;
        _sut = new ContinuousLambda(
            "outage",
            () =>
            {
                Interlocked.Increment(ref _calls);
                if (_down)
                {
                    Interlocked.Increment(ref _callsWhileDown);
                    throw new InvalidOperationException("the database is down");
                }

                return Task.CompletedTask;
            },
            new TimeTrigger(TimeSpan.FromMilliseconds(20)),
            logger: _logger,
            errorDelay: TimeSpan.FromMilliseconds(10),
            maxErrorDelay: TimeSpan.FromMilliseconds(20),
            summaryInterval: TimeSpan.FromMilliseconds(400));
    };

    Because of = async () =>
    {
        _sut.Start(_cancellation.Token);

        //an outage of about 2 seconds, with a call every 20 ms
        await Task.Delay(TimeSpan.FromSeconds(2));
        _down = false;
        await Rig.Wait(() => _logger.Entries.Any(e => e.Message.Contains("works again")));

        //and another one
        _down = true;
        await Rig.Wait(() => _logger.Entries.Count(e => e.Exception != null) == 2);
    };

    It should_fail_many_times = () =>
        PAssert.IsTrue(() => _callsWhileDown > 40);

    It should_log_the_first_failure_of_an_outage_with_its_exception = () =>
        PAssert.IsTrue(() => _logger.Entries.Count(e => e.Exception is InvalidOperationException) == 2);

    It should_log_a_line_for_each_summary_interval_while_it_goes_on = () =>
    {
        var still = _logger.Entries.Where(e => e.Level == LogLevel.Error && e.Message.Contains("is still failing")).ToList();
        //an outage of 2 seconds, a line each 400 ms (and none without the exception: it is in the first line)
        PAssert.IsTrue(() => still.Count >= 3 && still.Count <= 6 && still.All(e => e.Exception == null && e.Message.Contains("the database is down")));
    };

    It should_not_log_each_failure = () =>
        PAssert.IsTrue(() => _logger.Errors < _callsWhileDown / 5);

    It should_say_how_long_it_lasted_when_it_works_again = () =>
    {
        var works = _logger.Entries.Single(e => e.Message.Contains("works again"));
        PAssert.IsTrue(() => works.Level == LogLevel.Information && works.Message.Contains("failures in a row over 00:00:0"));
    };

    Cleanup after = () =>
    {
        _cancellation.Cancel();
        _sut.Dispose();
    };
}
