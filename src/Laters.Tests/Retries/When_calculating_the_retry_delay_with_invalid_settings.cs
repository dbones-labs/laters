namespace Laters.Tests.Retries;

using Laters.ClientProcessing;
using Laters.Configuration;
using Machine.Specifications;
using PowerAssert;

/// <summary>
/// the delay is calculated while a failure is being recorded, it must never throw, or the failed attempt is not recorded
/// </summary>
[Tags("correctness")]
[Subject(typeof(RetryBackoff))]
class When_calculating_the_retry_delay_with_invalid_settings
{
    static Exception? _exception;
    static List<TimeSpan> _delays = null!;

    Because of = () =>
    {
        _delays = new List<TimeSpan>();
        _exception = Catch.Exception(() =>
        {
            var invalid = new[]
            {
                new RetryConfiguration { InitialDelayInSeconds = double.NaN, MaxDelayInSeconds = double.NaN, MinDelayInSeconds = double.NaN, Multiplier = double.NaN, JitterFactor = double.NaN },
                new RetryConfiguration { InitialDelayInSeconds = -5, MaxDelayInSeconds = -1, MinDelayInSeconds = -1, Multiplier = -2, JitterFactor = -1 },
                new RetryConfiguration { InitialDelayInSeconds = double.PositiveInfinity, MaxDelayInSeconds = double.PositiveInfinity, Multiplier = double.PositiveInfinity, JitterFactor = 5 },
                new RetryConfiguration { InitialDelayInSeconds = 0, MinDelayInSeconds = 0, Multiplier = 1000 },
                new RetryConfiguration { MinDelayInSeconds = 100, MaxDelayInSeconds = 10 }
            };

            foreach (var configuration in invalid)
            foreach (var attempt in new[] { int.MinValue, 0, 1, 2, 1000, int.MaxValue })
            foreach (var random in new[] { double.NaN, -1, 0, 0.5, 2 })
            {
                _delays.Add(new RetryBackoff(() => random).NextDelay(attempt, configuration));
            }
        });
    };

    It should_not_throw = () =>
        PAssert.IsTrue(() => _exception == null);

    It should_never_return_a_negative_delay = () =>
        PAssert.IsTrue(() => _delays.All(delay => delay >= TimeSpan.Zero));

    It should_never_return_more_than_the_supported_max = () =>
        PAssert.IsTrue(() => _delays.All(delay => delay <= TimeSpan.FromSeconds(RetryBackoff.MaxSupportedDelayInSeconds)));
}
