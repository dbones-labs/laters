namespace Laters.Tests.ServerSide.Windows;

using Laters.Configuration;
using Laters.Infrastructure;
using Laters.ServerProcessing.Windows;
using Laters.Tests.Infrastructure;
using Machine.Specifications;
using Microsoft.Extensions.Logging;
using PowerAssert;

/// <summary>
/// the tumbler gives its logger to the clean up loops of its windows: a failure of one of them is told (they were silent)
/// </summary>
[Tags("correctness")]
[Subject("window")]
class When_a_tumbler_clean_up_fails
{
    static CapturingLogger<DefaultTumbler> _logger = null!;
    static DefaultTumbler _tumbler = null!;
    static CancellationTokenSource _cancellation = null!;

    Establish context = () =>
    {
        _logger = new CapturingLogger<DefaultTumbler>();
        _cancellation = new CancellationTokenSource();
        var configuration = new LatersConfiguration();
        configuration.Windows.Add(LatersConstants.GlobalTumbler, new RateWindow { Max = 100, SizeInSeconds = 1 });
        configuration.Windows.Add("named", new RateWindow { Max = 100, SizeInSeconds = 1 });
        _tumbler = new DefaultTumbler(configuration, _logger);

        //the clean up reads the clock
        SystemDateTime.Set(() => throw new InvalidOperationException("the clock does not work"));
    };

    Because of = async () =>
    {
        _tumbler.Initialize(_cancellation.Token);
        await Rig.TryWait(() => _logger.Errors >= 2, TimeSpan.FromSeconds(5));
    };

    It should_log_the_failure_of_each_window = () =>
        PAssert.IsTrue(() => _logger.Entries.Count(e => e.Level == LogLevel.Error && e.Exception is InvalidOperationException) == 2);

    Cleanup after = () =>
    {
        _cancellation.Cancel();
        _tumbler.Dispose();
    };
}
