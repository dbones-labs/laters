namespace Laters.Tests.Infrastructure;

/// <summary>
/// looks at who leads, every few milliseconds: the time during which more than one node acts as the leader, and when
/// a node led
/// </summary>
public class LeaderSampler : IDisposable
{
    readonly Func<bool>[] _nodes;
    readonly CancellationTokenSource _stop = new();
    readonly List<(DateTime At, bool[] Leads)> _samples = new();
    readonly object _lock = new();

    public LeaderSampler(params Func<bool>[] nodes)
    {
        _nodes = nodes;
        Task.Run(async () =>
        {
            while (!_stop.IsCancellationRequested)
            {
                //(the nodes are read one after the other: when this thread is held up in between, by a machine which is busy with
                //something else, two nodes can look to lead together although the first had stopped by the time of the second.
                //Such a sample says nothing, it is not kept)
                var before = DateTime.UtcNow;
                var leads = _nodes.Select(node => node()).ToArray();
                var after = DateTime.UtcNow;
                if (after - before < TimeSpan.FromMilliseconds(20))
                {
                    lock (_lock) _samples.Add((before, leads));
                }
                await Task.Delay(5);
            }
        });
    }

    /// <summary>
    /// the time (in milliseconds) between the two times during which two nodes or more led
    /// </summary>
    public double MillisecondsWithMoreThanOneLeader(DateTime from, DateTime to)
    {
        List<(DateTime At, bool[] Leads)> samples;
        lock (_lock) samples = _samples.Where(x => x.At >= from && x.At <= to).ToList();

        double total = 0;
        for (var i = 1; i < samples.Count; i++)
        {
            if (samples[i - 1].Leads.Count(x => x) > 1) total += (samples[i].At - samples[i - 1].At).TotalMilliseconds;
        }

        return total;
    }

    /// <summary>
    /// if the node led at any time between the two times
    /// </summary>
    public bool Led(int node, DateTime from, DateTime to)
    {
        lock (_lock) return _samples.Any(x => x.At >= from && x.At <= to && x.Leads[node]);
    }

    public void Dispose() => _stop.Cancel();
}
