namespace Laters.Tests.ServerSide.Windows;

using Laters.Configuration;
using Laters.Infrastructure;
using Laters.ServerProcessing.Windows;
using Machine.Specifications;
using PowerAssert;

/// <summary>
/// a host which is stopped and started again starts the clean up of its windows again: there must still be one loop for each
/// window, not one more for every start (they were never stopped, so a window which was started three times cleaned up three times
/// as often, for good)
/// </summary>
[Tags("correctness")]
[Subject("window")]
class When_a_window_is_started_again
{
    static CancellationTokenSource _cancellation = null!;
    static int _calls;
    static double _onceAWhile;
    static double _startedAgain;
    static double _startedAThirdTime;
    static int _afterAStop;
    static DefaultTumbler _tumbler = null!;

    //the clean up reads the time once each time it runs
    static int Count() => Volatile.Read(ref _calls);

    static async Task<double> CleanUpsInASecond()
    {
        var before = Count();
        await Task.Delay(TimeSpan.FromSeconds(1));
        return Count() - before;
    }

    Establish context = () =>
    {
        _cancellation = new CancellationTokenSource();
        SystemDateTime.Set(() =>
        {
            Interlocked.Increment(ref _calls);
            return DateTime.UtcNow;
        });

        var configuration = new LatersConfiguration();
        configuration.Windows.Add(Laters.Infrastructure.LatersConstants.GlobalTumbler, new RateWindow { Max = 100, SizeInSeconds = 1 });
        configuration.Windows.Add("named", new RateWindow { Max = 100, SizeInSeconds = 1 });
        _tumbler = new DefaultTumbler(configuration);
    };

    Because of = async () =>
    {
        //(the loops run every second: a window is cleaned up once a second, two windows twice)
        _tumbler.Initialize(_cancellation.Token);
        await Task.Delay(TimeSpan.FromMilliseconds(300));
        _onceAWhile = await CleanUpsInASecond();

        //(a loop cleans up as soon as it starts, so what is counted begins when they have)
        _tumbler.Initialize(_cancellation.Token);
        _tumbler.Initialize(_cancellation.Token);
        await Task.Delay(TimeSpan.FromMilliseconds(300));
        _startedAThirdTime = await CleanUpsInASecond();

        _tumbler.Stop();
        await Task.Delay(TimeSpan.FromMilliseconds(300));
        var stopped = Count();
        await Task.Delay(TimeSpan.FromSeconds(2.2));
        _afterAStop = Count() - stopped;

        _tumbler.Initialize(_cancellation.Token);
        await Task.Delay(TimeSpan.FromMilliseconds(300));
        _startedAgain = await CleanUpsInASecond();
    };

    It should_clean_up_each_window_once_a_second = () =>
        PAssert.IsTrue(() => _onceAWhile >= 1 && _onceAWhile <= 3);

    It should_not_clean_up_more_often_when_it_is_started_again = () =>
        PAssert.IsTrue(() => _startedAThirdTime >= 1 && _startedAThirdTime <= 3);

    It should_stop_cleaning_up_when_it_is_stopped = () =>
        PAssert.IsTrue(() => _afterAStop == 0);

    It should_start_again_after_a_stop = () =>
        PAssert.IsTrue(() => _startedAgain >= 1 && _startedAgain <= 3);

    Cleanup after = () =>
    {
        _cancellation.Cancel();
        _tumbler.Dispose();
    };
}
