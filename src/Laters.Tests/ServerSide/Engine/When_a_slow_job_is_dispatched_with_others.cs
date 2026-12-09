namespace Laters.Tests.ServerSide.Engine;

using System.Collections.Concurrent;
using Laters.Infrastructure;
using Machine.Specifications;
using PowerAssert;

/// <summary>
/// the dispatch of a batch: a slow job holds only the worker running it, the other workers run the rest of the batch.
/// </summary>
[Tags("correctness")]
[Subject(typeof(EnumerableExtensions))]
class When_a_slow_job_is_dispatched_with_others
{
    static ConcurrentQueue<string> _finished = null!;
    static int _fastJobsFinishedAfterTheSlowJob;

    Because of = async () =>
    {
        _finished = new ConcurrentQueue<string>();
        // a batch large enough that the partitions take items in growing chunks, the slow job in the middle
        var items = Enumerable.Range(1, 40).Select(i => $"fast-{i}").ToList();
        items.Insert(20, "slow");

        await items.ParallelForEachAsync(async item =>
        {
            await Task.Delay(item == "slow" ? 2000 : 10);
            _finished.Enqueue(item);
        }, maxDegreeOfParallelism: 4);

        _fastJobsFinishedAfterTheSlowJob = _finished.SkipWhile(x => x != "slow").Count() - 1;
    };

    It should_run_every_fast_job_before_the_slow_job_finishes = () =>
        PAssert.IsTrue(() => _fastJobsFinishedAfterTheSlowJob == 0);
}
