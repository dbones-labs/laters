namespace Laters.Tests.ServerSide.Windows;

using Laters.ServerProcessing.Windows;
using Laters.Tests.Infrastructure;
using Machine.Specifications;
using Microsoft.Extensions.Logging;
using PowerAssert;

/// <summary>
/// the clean up of a window runs in a loop: its failures were silent (the loop backs off and carries on, but nobody was told)
/// </summary>
[Tags("correctness")]
[Subject("window")]
class When_a_window_clean_up_fails
{
    static Window _sut = null!;
    static CapturingLogger _logger = null!;
    static CancellationTokenSource _cancellation = null!;

    Establish context = () =>
    {
        _logger = new CapturingLogger();
        _cancellation = new CancellationTokenSource();
        //the time which the window looks back is before the beginning of time
        _sut = new Window { Span = TimeSpan.MaxValue, CleanUpInterval = TimeSpan.FromMilliseconds(20) };
    };

    Because of = async () =>
    {
        _sut.Initialize(_cancellation.Token, _logger);
        await Rig.TryWait(() => _logger.Errors >= 1, TimeSpan.FromSeconds(5));
    };

    It should_log_the_failure = () =>
        PAssert.IsTrue(() => _logger.Entries.Any(e => e.Level == LogLevel.Error && e.Exception is ArgumentOutOfRangeException));

    Cleanup after = () =>
    {
        _cancellation.Cancel();
        _sut.Dispose();
    };
}
