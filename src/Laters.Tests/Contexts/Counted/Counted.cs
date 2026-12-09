namespace Laters.Tests.Contexts.Counted;

using System.Collections.Concurrent;
using ClientProcessing;
using Models;

/// <summary>
/// a job whose runs are counted by its name. A name which starts with "fail" throws
/// </summary>
public class Counted : Entity
{
    public string Name { get; set; } = string.Empty;
}

public class CountedJobHandler : IJobHandler<Counted>
{
    static readonly ConcurrentDictionary<string, int> _runs = new();

    /// <summary>how often the handler ran for a name</summary>
    public static int RunsOf(string name) => _runs.GetValueOrDefault(name);

    /// <summary>a job whose name starts with "hold" does not end until <see cref="Release"/> (it is "in flight")</summary>
    static SemaphoreSlim _gate = new(0);

    public static void Reset()
    {
        _runs.Clear();
        _gate = new SemaphoreSlim(0);
    }

    public static void Release() => _gate.Release(100);

    public Task Execute(JobContext<Counted> jobContext)
    {
        var name = jobContext.Payload.Name;
        _runs.AddOrUpdate(name, 1, (_, runs) => runs + 1);
        if (name.StartsWith("hold")) _gate.Wait(TimeSpan.FromSeconds(60));
        if (name.StartsWith("fail")) throw new InvalidOperationException($"the job {name} fails");
        return Task.CompletedTask;
    }
}
