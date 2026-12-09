namespace Laters.Tests.ServerSide.Engine;

using Laters.ServerProcessing.Engine;
using Machine.Specifications;
using Microsoft.Extensions.Logging.Abstractions;
using PowerAssert;

[Subject(typeof(CandidatePopulateTrigger))]
class When_notifying_candidate_population
{
    static CandidatePopulateTrigger _trigger = null!;
    static Task _wait = null!;
    static bool _wasWaiting;

    Establish context = () =>
    {
        _trigger = new CandidatePopulateTrigger(TimeSpan.FromSeconds(30), NullLogger.Instance);
        _trigger.SetWhenToFetch(FetchStrategy.Wait);
    };

    Because of = async () =>
    {
        _wait = _trigger.Wait(CancellationToken.None);
        await Task.Delay(50);
        _wasWaiting = !_wait.IsCompleted;
        _trigger.Notify();
        await _wait.WaitAsync(TimeSpan.FromSeconds(1));
    };

    It should_wait_before_the_notification = () => PAssert.IsTrue(() => _wasWaiting);

    It should_wake_after_the_notification = () => PAssert.IsTrue(() => _wait.IsCompletedSuccessfully);
}
