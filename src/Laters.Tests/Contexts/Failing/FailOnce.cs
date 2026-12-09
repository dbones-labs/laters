namespace Laters.Tests.Contexts.Failing;

using ClientProcessing;
using Infrastructure;

/// <summary>
/// a job that fails the first time it is processed, and succeeds after that
/// </summary>
public class FailOnce
{
    public string Name { get; set; } = string.Empty;
}

public class FailOnceJobHandler : IJobHandler<FailOnce>
{
    readonly TestMonitor _monitor;

    public FailOnceJobHandler(TestMonitor monitor)
    {
        _monitor = monitor;
    }

    public Task Execute(JobContext<FailOnce> jobContext)
    {
        _monitor.AddCallTick(this);
        if (_monitor.NumberOfCallTicksFor<FailOnceJobHandler>() == 1)
        {
            throw new InvalidOperationException("the first attempt fails");
        }

        return Task.CompletedTask;
    }
}
