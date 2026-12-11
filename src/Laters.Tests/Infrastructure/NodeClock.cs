namespace Laters.Tests.Infrastructure;

using System.Collections.Concurrent;
using Laters.Infrastructure;

/// <summary>
/// gives each node of a spec its own clock: <see cref="SystemDateTime"/> is one static for the whole process, so the nodes
/// which are started inside <see cref="Run"/> (their loops inherit the name) read the real time plus the skew set for their name.
/// The skew can be changed while the node runs (a clock which is stepped, as by NTP).
/// </summary>
public static class NodeClock
{
    static readonly AsyncLocal<string?> _node = new();
    static readonly ConcurrentDictionary<string, double> _skewInSeconds = new();

    /// <summary>
    /// use the clock of the node in <see cref="SystemDateTime"/> (the specs are cleaned up with <c>SystemDateTime.Reset</c>)
    /// </summary>
    public static void Install()
    {
        _skewInSeconds.Clear();
        SystemDateTime.Set(() =>
        {
            var skew = _node.Value is { } node && _skewInSeconds.TryGetValue(node, out var seconds) ? seconds : 0;
            return DateTime.UtcNow.AddSeconds(skew);
        });
    }

    /// <summary>
    /// run the code (start the node) so that everything it starts reads the clock of the named node
    /// </summary>
    public static async Task Run(string node, Func<Task> start)
    {
        _node.Value = node;
        await start();
    }

    /// <summary>
    /// set the clock of the named node to the real time plus this many seconds
    /// </summary>
    public static void Skew(string node, double seconds) => _skewInSeconds[node] = seconds;
}
