namespace Laters.Tests.ServerSide.Engine;

using Laters.ServerProcessing;
using Laters.ServerProcessing.Triggers;
using Laters.Tests.Infrastructure;
using Machine.Specifications;
using PowerAssert;

/// <summary>
/// a wait of more than about 49.7 days is more than <c>Task.Delay</c> accepts: it threw out of the catch block, and the loop
/// died (against its own promise that it never does)
/// </summary>
[Tags("correctness")]
[Subject(typeof(ContinuousLambda))]
class When_a_continuous_lambda_has_a_huge_error_delay
{
    static ContinuousLambda _sut = null!;
    static CapturingLogger _logger = null!;
    static TimeSpan _delay;

    Because of = async () =>
    {
        _logger = new CapturingLogger();
        _delay = ContinuousLambda.ErrorDelay(1, TimeSpan.FromDays(90), TimeSpan.FromDays(365));

        _sut = new ContinuousLambda(
            "huge",
            () => throw new InvalidOperationException("down"),
            new TimeTrigger(TimeSpan.FromMilliseconds(1)),
            logger: _logger,
            errorDelay: TimeSpan.FromDays(60),
            maxErrorDelay: TimeSpan.FromDays(60));
        _sut.Start(CancellationToken.None);
        await Rig.Wait(() => _logger.Errors >= 1);
        await Task.Delay(300);
    };

    It should_not_wait_longer_than_a_delay_can_be = () =>
        PAssert.IsTrue(() => _delay < TimeSpan.FromDays(50));

    It should_keep_the_loop_running = () =>
        PAssert.IsTrue(() => !_sut.Completion!.IsCompleted);

    Cleanup after = () => _sut?.Dispose();
}
