namespace Laters.Tests.ServerSide.Engine;

using Laters.ServerProcessing;
using Laters.ServerProcessing.Triggers;
using Laters.Tests.Infrastructure;
using Machine.Specifications;
using PowerAssert;

/// <summary>
/// a cancellation which is the shutdown ends the loop (and is not a failure), a cancellation which is not
/// (a timeout of an http call, a cancelled token of some other operation) is a failure like any other:
/// logged, and the loop carries on.
/// </summary>
[Tags("correctness")]
[Subject(typeof(ContinuousLambda))]
class When_a_continuous_lambda_is_cancelled
{
    static CapturingLogger _shutdownLogger = null!;
    static ContinuousLambda _shutdown = null!;
    static bool _shutdownStopped;

    static CapturingLogger _timeoutLogger = null!;
    static ContinuousLambda _timeout = null!;
    static int _timeoutCalls;
    static CancellationTokenSource _timeoutCancellation = null!;

    Establish context = () =>
    {
        _shutdownLogger = new CapturingLogger();
        _timeoutLogger = new CapturingLogger();
        _timeoutCancellation = new CancellationTokenSource();
    };

    Because of = async () =>
    {
        // the function throws the cancellation of the shutdown
        using var cancellation = new CancellationTokenSource();
        _shutdown = new ContinuousLambda(
            "shutdown",
            async () =>
            {
                await Task.Delay(Timeout.Infinite, cancellation.Token);
            },
            new TimeTrigger(TimeSpan.FromMilliseconds(20)),
            logger: _shutdownLogger,
            errorDelay: TimeSpan.FromMilliseconds(20));
        _shutdown.Start(cancellation.Token);
        await Task.Delay(100);
        cancellation.Cancel();
        _shutdownStopped = _shutdown.Completion!.Wait(TimeSpan.FromSeconds(5));

        // the function throws a cancellation, but nobody asked the loop to stop
        _timeout = new ContinuousLambda(
            "timeout",
            () =>
            {
                Interlocked.Increment(ref _timeoutCalls);
                throw new TaskCanceledException("the http call timed out");
            },
            new TimeTrigger(TimeSpan.FromMilliseconds(20)),
            logger: _timeoutLogger,
            errorDelay: TimeSpan.FromMilliseconds(20));
        _timeout.Start(_timeoutCancellation.Token);
        await Rig.Wait(() => _timeoutCalls >= 3);
    };

    It should_stop_when_the_shutdown_cancels_the_function = () =>
        PAssert.IsTrue(() => _shutdownStopped);

    It should_not_report_the_shutdown_as_a_failure = () =>
        PAssert.IsTrue(() => _shutdownLogger.Errors == 0);

    It should_keep_running_when_something_else_was_cancelled = () =>
        PAssert.IsTrue(() => _timeoutCalls >= 3 && !_timeout.Completion!.IsCompleted);

    // (a failure which goes on is one error, then a summary: see When_a_continuous_lambda_keeps_failing)
    It should_report_the_cancellation_which_is_not_the_shutdown = () =>
        PAssert.IsTrue(() => _timeoutLogger.Entries.Count(e => e.Level == Microsoft.Extensions.Logging.LogLevel.Error && e.Exception is TaskCanceledException) == 1);

    Cleanup after = () =>
    {
        _timeoutCancellation.Cancel();
        _shutdown?.Dispose();
        _timeout?.Dispose();
    };
}
