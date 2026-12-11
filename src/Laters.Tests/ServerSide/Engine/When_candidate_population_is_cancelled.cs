namespace Laters.Tests.ServerSide.Engine;

using Laters.ServerProcessing.Engine;
using Machine.Specifications;
using Microsoft.Extensions.Logging.Abstractions;
using PowerAssert;

[Subject(typeof(CandidatePopulateTrigger))]
class When_candidate_population_is_cancelled
{
    static CandidatePopulateTrigger _trigger = null!;
    static Exception? _exception;

    Establish context = () =>
    {
        _trigger = new CandidatePopulateTrigger(TimeSpan.FromSeconds(30), NullLogger.Instance);
        _trigger.SetWhenToFetch(FetchStrategy.Wait);
    };

    Because of = async () =>
    {
        using var cancellation = new CancellationTokenSource(TimeSpan.FromMilliseconds(50));
        try
        {
            await _trigger.Wait(cancellation.Token);
        }
        catch (Exception exception)
        {
            _exception = exception;
        }
    };

    It should_preserve_cancellation_semantics = () =>
        PAssert.IsTrue(() => _exception is OperationCanceledException);
}
