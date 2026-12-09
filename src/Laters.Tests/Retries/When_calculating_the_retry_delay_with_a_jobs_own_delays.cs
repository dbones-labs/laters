namespace Laters.Tests.Retries;

using Laters.ClientProcessing;
using Laters.Configuration;
using Machine.Specifications;
using PowerAssert;

[Tags("correctness")]
[Subject(typeof(RetryBackoff))]
class When_calculating_the_retry_delay_with_a_jobs_own_delays
{
    static TimeSpan _first;
    static TimeSpan _second;
    static TimeSpan _third;

    Because of = () =>
    {
        var backoff = new RetryBackoff(() => 0);
        var configuration = new RetryConfiguration();
        _first = backoff.NextDelay(1, configuration, initialDelayInSeconds: 30, maxDelayInSeconds: 60);
        _second = backoff.NextDelay(2, configuration, initialDelayInSeconds: 30, maxDelayInSeconds: 60);
        _third = backoff.NextDelay(3, configuration, initialDelayInSeconds: 30, maxDelayInSeconds: 60);
    };

    It should_start_from_the_jobs_initial_delay = () =>
        PAssert.IsTrue(() => _first == TimeSpan.FromSeconds(30));

    It should_grow_from_the_jobs_initial_delay = () =>
        PAssert.IsTrue(() => _second == TimeSpan.FromSeconds(60));

    It should_cap_at_the_jobs_max_delay = () =>
        PAssert.IsTrue(() => _third == TimeSpan.FromSeconds(60));
}
