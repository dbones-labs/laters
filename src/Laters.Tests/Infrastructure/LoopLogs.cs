namespace Laters.Tests.Infrastructure;

using Laters.Infrastructure.Telemetry;
using Laters.ServerProcessing;
using Laters.ServerProcessing.Engine;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

/// <summary>
/// what the loops of the leader (the election, the poll, the crons, the metrics) log
/// </summary>
public class LoopLogs
{
    public CapturingLogger<LeaderElectionService> Election { get; } = new();
    public CapturingLogger<JobWorkerQueue> Poll { get; } = new();
    public CapturingLogger<EnsureJobInstancesForCron> Cron { get; } = new();
    public CapturingLogger<StorageMetricsRunner> Metrics { get; } = new();

    public void Apply(IServiceCollection services)
    {
        services.AddSingleton<ILogger<LeaderElectionService>>(Election);
        services.AddSingleton<ILogger<JobWorkerQueue>>(Poll);
        services.AddSingleton<ILogger<EnsureJobInstancesForCron>>(Cron);
        services.AddSingleton<ILogger<StorageMetricsRunner>>(Metrics);
    }

    public IEnumerable<CapturingLogger> All => new CapturingLogger[] { Election, Poll, Cron, Metrics };

    /// <summary>
    /// the warnings and errors of every loop
    /// </summary>
    public int WarningsAndErrors => All.Sum(x => x.Entries.Count(e => e.Level >= LogLevel.Warning));

    /// <summary>
    /// the lines which come with a stack trace
    /// </summary>
    public int WithAnException => All.Sum(x => x.Entries.Count(e => e.Exception != null));

    public static int Count(CapturingLogger logger, Func<string, bool> message) => logger.Entries.Count(e => message(e.Message));

    public static int Failed(CapturingLogger logger) => Count(logger, m => m.Contains(" failed ("));
    public static int StillFailing(CapturingLogger logger) => Count(logger, m => m.Contains(" is still failing ("));
    public static int WorksAgain(CapturingLogger logger) => Count(logger, m => m.Contains(" works again after "));
}
