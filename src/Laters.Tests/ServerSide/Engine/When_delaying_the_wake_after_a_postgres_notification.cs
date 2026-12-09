namespace Laters.Tests.ServerSide.Engine;

using System.Diagnostics;
using Laters.Data.Postgres.Notification;
using Machine.Specifications;
using PowerAssert;

[Subject(typeof(DelayedWake))]
class When_delaying_the_wake_after_a_postgres_notification
{
    const int Delay = 200;

    static int _wakes;
    static int _wakesStraightAfterTheBurst;
    static long _firstWakeAfterMilliseconds;
    static int _wakesWithoutADelay;
    static int _wakesAfterCancellation;

    Because of = async () =>
    {
        // a burst of notifications
        var timer = Stopwatch.StartNew();
        var wake = new DelayedWake(Delay, () =>
        {
            if (Interlocked.Increment(ref _wakes) == 1) _firstWakeAfterMilliseconds = timer.ElapsedMilliseconds;
        });

        for (var i = 0; i < 25; i++) wake.Request(CancellationToken.None);
        _wakesStraightAfterTheBurst = Volatile.Read(ref _wakes);

        await Task.Delay(Delay * 5);

        // no delay configured
        var immediate = new DelayedWake(0, () => _wakesWithoutADelay++);
        immediate.Request(CancellationToken.None);

        // the listener stops before the delay has passed
        using var stopping = new CancellationTokenSource();
        var cancelled = new DelayedWake(Delay, () => Interlocked.Increment(ref _wakesAfterCancellation));
        cancelled.Request(stopping.Token);
        stopping.Cancel();
        await Task.Delay(Delay * 2);
    };

    It should_not_wake_before_the_delay = () =>
    {
        PAssert.IsTrue(() => _wakesStraightAfterTheBurst == 0);
        PAssert.IsTrue(() => _firstWakeAfterMilliseconds >= Delay - 20);
    };

    It should_fold_a_burst_into_one_wake_and_one_trailing_wake = () => PAssert.IsTrue(() => _wakes == 2);

    It should_wake_immediately_when_no_delay_is_configured = () => PAssert.IsTrue(() => _wakesWithoutADelay == 1);

    It should_not_wake_once_the_listener_has_stopped = () => PAssert.IsTrue(() => _wakesAfterCancellation == 0);
}
