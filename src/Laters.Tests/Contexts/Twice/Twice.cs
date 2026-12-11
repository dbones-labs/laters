namespace Laters.Tests.Contexts.Twice;

using ClientProcessing;
using Models;

public class Twice : Entity
{
    public string Name { get; set; } = string.Empty;
}

/// <summary>
/// a handler which only finishes once two runs of it are inside it at the same time
/// </summary>
public class TwiceJobHandler : IJobHandler<Twice>
{
    public static Barrier Meeting = new(2);
    public static int Runs;

    public Task Execute(JobContext<Twice> jobContext)
    {
        Interlocked.Increment(ref Runs);
        Meeting.SignalAndWait(TimeSpan.FromSeconds(20));
        return Task.CompletedTask;
    }
}
