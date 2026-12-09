namespace Laters.Tests.Retries;

using Laters.ClientProcessing;
using Laters.Configuration;
using Machine.Specifications;
using PowerAssert;

[Tags("correctness")]
[Subject(typeof(RetryBackoff))]
class When_calculating_the_retry_delay_with_the_defaults_and_no_jitter
{
    static readonly double[] _expected =
    {
        5, 10, 20, 40, 80, 160, 320, 640, 1280, 2560, 3600, 3600, 3600, 3600, 3600, 3600
    };

    static double[] _delays = null!;

    Because of = () =>
    {
        var backoff = new RetryBackoff(() => 0);
        _delays = Enumerable.Range(1, 16)
            .Select(attempt => backoff.NextDelay(attempt, new RetryConfiguration()).TotalSeconds)
            .ToArray();
    };

    It should_double_from_5_seconds_and_cap_at_1_hour = () =>
        PAssert.IsTrue(() => string.Join(",", _delays) == string.Join(",", _expected));

    It should_wait_about_6_and_a_half_hours_over_15_retries = () =>
        PAssert.IsTrue(() => _delays.Take(15).Sum() == 23115);
}
