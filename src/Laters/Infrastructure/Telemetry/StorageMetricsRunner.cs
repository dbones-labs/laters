namespace Laters.Infrastructure.Telemetry;

using System.Diagnostics.Metrics;
using Laters.Configuration;
using Laters.Data;
using Laters.ServerProcessing;
using Laters.ServerProcessing.Triggers;

/// <summary>
/// we will use this class to control how we get the metrics from the storage
/// </summary>
public class StorageMetricsRunner : IDisposable
{
    readonly IServiceProvider _serviceProvider;
    readonly LeaderContext _leaderContext;
    readonly ContinuousLambda _populateCountersLambda;
    readonly ILogger<StorageMetricsRunner> _logger;
    readonly bool _enabled;
    int _scanning;
    CancellationToken _token = default;

    /// <summary>
    /// create a new instance of the <see cref="StorageMetricsRunner"/>
    /// </summary>
    /// <param name="serviceProvider">service provider</param>
    /// <param name="configuration">laters configuration</param> 
    /// <param name="leaderContext">leader context</param>
    /// <param name="logger">the logger</param>
    public StorageMetricsRunner(
        IServiceProvider serviceProvider,
        LatersConfiguration configuration,
        LeaderContext leaderContext,
        ILogger<StorageMetricsRunner> logger)
    {
        //the minimum is checked at start-up (LatersConfiguration.ValidateTelemetry), this keeps a runner built by hand from reading back to back
        var seconds = Math.Max(configuration.CheckTelemetryInSeconds, 1);
        var getMetricsTrigger = new TimeTrigger(TimeSpan.FromSeconds(seconds));

        _enabled = configuration.EnableStorageMetrics;
        _serviceProvider = serviceProvider;
        _leaderContext = leaderContext;
        _logger = logger;
        _populateCountersLambda = new ContinuousLambda(nameof(Scan), async () => await Scan(), getMetricsTrigger, logger: _logger,
            summaryInterval: configuration.FailureSummaryInterval, isActive: () => _leaderContext.IsLeader);

        Ready = new List<Measurement<long>>();
        Scheduled = new List<Measurement<long>>();
        Deadlettered = new List<Measurement<long>>();
    }

    /// <summary>
    /// initialize the component
    /// </summary>
    public void Initialize(CancellationToken token)
    {
        //set some empty lists
        Ready = new List<Measurement<long>>();
        Scheduled = new List<Measurement<long>>();
        Deadlettered = new List<Measurement<long>>();

        _token = token;
        if (!_enabled)
        {
            _logger.LogInformation($"the {nameof(StorageMetricsRunner)} is turned off ({nameof(LatersConfiguration.EnableStorageMetrics)}), the job gauges report nothing");
            return;
        }

        _logger.LogInformation($"Initialize the {nameof(StorageMetricsRunner)} component");
        _populateCountersLambda.Start(token);
    }

    /// <summary>
    /// scan the database for the latest metrics (one read of the storage). Only one scan runs at a time: a call while
    /// another is running does nothing.
    /// </summary>
    public async Task Scan()
    {
        if (!_enabled || !_leaderContext.IsLeader)
        {
            return;
        }

        if (Interlocked.CompareExchange(ref _scanning, 1, 0) != 0)
        {
            _logger.LogWarning("the previous metrics scan is still running, skipping this one");
            return;
        }

        try
        {
            using var scope = _serviceProvider.CreateScope();
            ITelemetrySession session = scope.ServiceProvider.GetRequiredService<ITelemetrySession>();

            var counts = await session.GetJobCounts();

            Ready = ToMeasurements(counts.Ready);
            Scheduled = ToMeasurements(counts.Scheduled);
            Deadlettered = ToMeasurements(counts.Deadlettered);
        }
        finally
        {
            Volatile.Write(ref _scanning, 0);
        }
    }

    static List<Measurement<long>> ToMeasurements(List<JobCounter> counters) =>
        counters.Select(x => new Measurement<long>(x.Count, new KeyValuePair<string, object?>[] { new(Telemetry.JobType, x.JobType) })).ToList();

    /// <summary>
    /// stops the loop (it would otherwise outlive a disposed host)
    /// </summary>
    public void Dispose()
    {
        _populateCountersLambda.Dispose();
    }

    /// <summary>
    /// <see cref="Telemetry.Ready"/>
    /// </summary>
    public List<Measurement<long>> Ready { get; private set; }

    /// <summary>
    /// <see cref="Telemetry.Scheduled"/>
    /// </summary>
    public List<Measurement<long>> Scheduled { get; private set; }

    /// <summary>
    /// <see cref="Telemetry.Deadletter"/>
    /// </summary>
    public List<Measurement<long>> Deadlettered { get; private set; }

}