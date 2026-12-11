namespace Laters.Tests.Retries;

using Laters.ClientProcessing;
using Laters.Configuration;
using Machine.Specifications;
using PowerAssert;

[Tags("correctness")]
[Subject(typeof(RetryBackoff))]
class When_calculating_the_retry_delay_with_the_most_jitter
{
    static double[] _delays = null!;

    Because of = () =>
    {
        var backoff = new RetryBackoff(() => 0.999999);
        _delays = Enumerable.Range(1, 16)
            .Select(attempt => backoff.NextDelay(attempt, new RetryConfiguration()).TotalSeconds)
            .ToArray();
    };

    It should_take_at_most_20_percent_off_the_first_delay = () =>
        PAssert.IsTrue(() => _delays[0] >= 4 && _delays[0] < 5);

    It should_take_at_most_20_percent_off_the_cap = () =>
        PAssert.IsTrue(() => _delays[15] >= 2880 && _delays[15] < 3600);

    It should_still_grow_with_each_attempt_until_the_cap = () =>
        PAssert.IsTrue(() => _delays.Take(11).Zip(_delays.Skip(1).Take(10)).All(pair => pair.Second > pair.First));
}
