namespace Laters.Tests.Contexts.Failing;

using ClientProcessing;
using Infrastructure;

/// <summary>
/// a job that fails every time it is processed
/// </summary>
public class AlwaysFail
{
    public string Name { get; set; } = string.Empty;
}

public class AlwaysFailJobHandler : IJobHandler<AlwaysFail>
{
    readonly TestMonitor _monitor;

    public AlwaysFailJobHandler(TestMonitor monitor)
    {
        _monitor = monitor;
    }

    public Task Execute(JobContext<AlwaysFail> jobContext)
    {
        _monitor.AddCallTick(this);
        throw new InvalidOperationException("this job always fails");
    }
}
