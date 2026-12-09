namespace Laters.Tests.ServerSide.Engine;

using Laters.ServerProcessing.Engine;
using Machine.Specifications;
using Microsoft.Extensions.Logging.Abstractions;
using PowerAssert;

[Subject(typeof(CandidatePopulateTrigger))]
class When_candidate_population_receives_no_notification
{
    static CandidatePopulateTrigger _trigger = null!;
    static Task _wait = null!;

    Establish context = () =>
    {
        _trigger = new CandidatePopulateTrigger(TimeSpan.FromMilliseconds(100), NullLogger.Instance);
        _trigger.SetWhenToFetch(FetchStrategy.Wait);
    };

    Because of = async () =>
    {
        _wait = _trigger.Wait(CancellationToken.None);
        await _wait.WaitAsync(TimeSpan.FromSeconds(1));
    };

    It should_wake_on_the_polling_timeout = () => PAssert.IsTrue(() => _wait.IsCompletedSuccessfully);
}
