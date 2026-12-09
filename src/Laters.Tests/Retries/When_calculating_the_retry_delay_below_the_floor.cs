namespace Laters.Tests.Retries;

using Laters.ClientProcessing;
using Laters.Configuration;
using Machine.Specifications;
using PowerAssert;

[Tags("correctness")]
[Subject(typeof(RetryBackoff))]
class When_calculating_the_retry_delay_below_the_floor
{
    static TimeSpan _delay;

    Because of = () =>
        _delay = new RetryBackoff(() => 0.5).NextDelay(1, new RetryConfiguration { InitialDelayInSeconds = 0.1 });

    It should_wait_for_the_floor = () =>
        PAssert.IsTrue(() => _delay == TimeSpan.FromSeconds(1));
}
