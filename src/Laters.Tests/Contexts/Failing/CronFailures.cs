namespace Laters.Tests.Contexts.Failing;

using ClientProcessing;
using Infrastructure;

/// <summary>
/// a cron job which fails every time
/// </summary>
public class CronAlwaysFails
{
    public string Name { get; set; } = string.Empty;
}

public class CronAlwaysFailsJobHandler : IJobHandler<CronAlwaysFails>
{
    readonly TestMonitor _monitor;

    public CronAlwaysFailsJobHandler(TestMonitor monitor)
    {
        _monitor = monitor;
    }

    public Task Execute(JobContext<CronAlwaysFails> jobContext)
    {
        _monitor.AddCallTick(this);
        throw new InvalidOperationException("this cron job always fails");
    }
}

/// <summary>
/// a cron job which fails its first three calls (an outage), and works after that
/// </summary>
public class CronRecovers
{
    public string Name { get; set; } = string.Empty;
}

/// <summary>marks the calls which worked</summary>
public class CronRecoveredCall
{
}

public class CronRecoversJobHandler : IJobHandler<CronRecovers>
{
    readonly TestMonitor _monitor;

    public CronRecoversJobHandler(TestMonitor monitor)
    {
        _monitor = monitor;
    }

    public Task Execute(JobContext<CronRecovers> jobContext)
    {
        _monitor.AddCallTick(this);
        if (_monitor.NumberOfCallTicksFor<CronRecoversJobHandler>() <= 3)
        {
            throw new InvalidOperationException("the outage");
        }

        _monitor.AddCallTick(new CronRecoveredCall());
        return Task.CompletedTask;
    }
}
