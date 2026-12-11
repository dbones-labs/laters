namespace Laters.Tests.ServerSide.Engine;

using Laters.ServerProcessing;
using Laters.ServerProcessing.Triggers;
using Laters.Tests.Infrastructure;
using Machine.Specifications;
using PowerAssert;

/// <summary>
/// shutdown (the cancellation token) while the loop waits out the back off: it stops at once, it does not wait for
/// the back off (here 1 hour) to finish, and the shutdown is not reported as a failure.
/// </summary>
[Tags("correctness")]
[Subject(typeof(ContinuousLambda))]
class When_a_continuous_lambda_is_stopped_while_backing_off
{
    static int _calls;
    static CapturingLogger _logger = null!;
    static ContinuousLambda _sut = null!;
    static bool _stopped;

    Establish context = () =>
    {
        _logger = new CapturingLogger();
        _sut = new ContinuousLambda(
            "failing",
            () =>
            {
                Interlocked.Increment(ref _calls);
                throw new InvalidOperationException("the database is down");
            },
            new TimeTrigger(TimeSpan.FromMilliseconds(20)),
            logger: _logger,
            errorDelay: TimeSpan.FromHours(1),
            maxErrorDelay: TimeSpan.FromHours(1));
    };

    Because of = async () =>
    {
        using var cancellation = new CancellationTokenSource();
        _sut.Start(cancellation.Token);
        await Rig.Wait(() => _logger.Errors == 1); // now in the 1 hour back off
        cancellation.Cancel();
        _stopped = _sut.Completion!.Wait(TimeSpan.FromSeconds(5));
    };

    It should_stop_promptly = () =>
        PAssert.IsTrue(() => _stopped);

    It should_end_without_a_fault = () =>
        PAssert.IsTrue(() => _sut.Completion!.Status == TaskStatus.RanToCompletion);

    It should_not_call_the_function_again = () =>
        PAssert.IsTrue(() => _calls == 1);

    It should_not_report_the_shutdown_as_a_failure = () =>
        PAssert.IsTrue(() => _logger.Errors == 1);

    Cleanup after = () => _sut.Dispose();
}
