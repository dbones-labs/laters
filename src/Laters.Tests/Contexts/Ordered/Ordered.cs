namespace Laters.Tests.Contexts.Ordered;

using System.Collections.Concurrent;
using ClientProcessing;

/// <summary>
/// a job that records the order it was processed in
/// </summary>
public class Ordered
{
    public string Name { get; set; } = string.Empty;
}

public class OrderedJobHandler : IJobHandler<Ordered>
{
    public static ConcurrentQueue<string> Processed { get; } = new();

    public Task Execute(JobContext<Ordered> jobContext)
    {
        Processed.Enqueue(jobContext.Payload.Name);
        return Task.CompletedTask;
    }
}
