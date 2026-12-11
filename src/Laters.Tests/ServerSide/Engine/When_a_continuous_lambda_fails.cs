namespace Laters.Tests.ServerSide.Engine;

using Laters.ServerProcessing;
using Laters.ServerProcessing.Triggers;
using Laters.Tests.Infrastructure;
using Machine.Specifications;
using Microsoft.Extensions.Logging;
using PowerAssert;

/// <summary>
/// the function of a continuous lambda fails 3 times, then works: the loop logs each failure, waits longer after
/// each failure in a row, and carries on.
/// </summary>
[Tags("correctness")]
[Subject(typeof(ContinuousLambda))]
class When_a_continuous_lambda_fails
{
    static readonly List<DateTime> _calls = new();
    static CapturingLogger _logger = null!;
    static ContinuousLambda _sut = null!;
    static CancellationTokenSource _cancellation = null!;

    Establish context = () =>
    {
        _logger = new CapturingLogger();
        _cancellation = new CancellationTokenSource();
        _calls.Clear();
        _sut = new ContinuousLambda(
            "failing",
            () =>
            {
                lock (_calls) _calls.Add(DateTime.UtcNow);
                if (_calls.Count <= 3) throw new InvalidOperationException("the database is down");
                return Task.CompletedTask;
            },
            new TimeTrigger(TimeSpan.FromMilliseconds(20)),
            logger: _logger,
            errorDelay: TimeSpan.FromMilliseconds(100),
            maxErrorDelay: TimeSpan.FromSeconds(5));
    };

    Because of = async () =>
    {
        _sut.Start(_cancellation.Token);
        await Rig.Wait(() => _calls.Count >= 8);
    };

    It should_call_the_function_again_after_each_failure = () =>
        PAssert.IsTrue(() => _calls.Count >= 8);

    // 3 failures in a row are one outage: one error, with the exception. (see When_a_continuous_lambda_keeps_failing)
    It should_log_the_first_failure_with_its_exception = () =>
        PAssert.IsTrue(() => _logger.Entries.Count(e => e.Level == LogLevel.Error && e.Exception is InvalidOperationException) == 1);

    It should_say_when_it_works_again = () =>
        PAssert.IsTrue(() => _logger.Entries.Count(e => e.Level == LogLevel.Information && e.Message.Contains("works again after 3 failures")) == 1);

    // the delays are 100 ms, 200 ms (then the function works)
    It should_wait_after_the_first_failure = () =>
        PAssert.IsTrue(() => _calls[1] - _calls[0] >= TimeSpan.FromMilliseconds(95));

    It should_wait_longer_after_the_second_failure_in_a_row = () =>
        PAssert.IsTrue(() => _calls[2] - _calls[1] >= TimeSpan.FromMilliseconds(195));

    // a working call resets the back off to the trigger
    It should_not_wait_for_the_back_off_when_it_works_again = () =>
        PAssert.IsTrue(() => _calls[5] - _calls[4] < TimeSpan.FromMilliseconds(150));

    It should_keep_running = () =>
        PAssert.IsTrue(() => !_sut.Completion!.IsCompleted);

    Cleanup after = () =>
    {
        _cancellation.Cancel();
        _sut.Dispose();
    };
}
