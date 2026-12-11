namespace Laters.Tests.ServerSide.Engine;

using Laters.Configuration;
using Laters.Data;
using Laters.Data.Postgres.Notification;
using Laters.ServerProcessing;
using Laters.ServerProcessing.Engine;
using Machine.Specifications;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using PowerAssert;

[Subject(typeof(PostgresNotificationHostedService))]
class When_postgres_notifications_wait_for_leadership
{
    static int _connectionFactoryCalls;
    static PostgresNotificationHostedService _service = null!;
    static CancellationTokenSource _cancellation = null!;
    static Task _running = null!;

    Establish context = () =>
    {
        _connectionFactoryCalls = 0;
        var setup = new UsePostgresNotification
        {
            ConnectionStringFactory = _ =>
            {
                Interlocked.Increment(ref _connectionFactoryCalls);
                return "Host=localhost;Database=laters";
            },
            EnsureDatabaseObjects = false,
            InitialRetryDelaySeconds = 1,
            MaxRetryDelaySeconds = 1
        };

        var leaderContext = new LeaderContext();
        var configuration = new LatersConfiguration
        {
            CheckLeaderInSeconds = 1,
            WorkerEndpoint = "http://localhost"
        };

        _service = new PostgresNotificationHostedService(
            new ServiceCollection().BuildServiceProvider(),
            setup,
            new JobMeta("jobs"),
            new CandidatePopulateTrigger(TimeSpan.FromSeconds(30), NullLogger.Instance),
            leaderContext,
            configuration,
            NullLogger<PostgresNotificationHostedService>.Instance);

        _cancellation = new CancellationTokenSource();
        _running = _service.StartAsync(_cancellation.Token);
    };

    Because of = async () => await Task.Delay(TimeSpan.FromMilliseconds(1200));

    It should_not_open_a_listener_while_not_leader = () =>
        PAssert.IsTrue(() => _connectionFactoryCalls == 0);

    Cleanup after = async () =>
    {
        await _cancellation.CancelAsync();
        try
        {
            await _running;
        }
        catch (OperationCanceledException)
        {
        }

        _cancellation.Dispose();
        await _service.StopAsync(CancellationToken.None);
        _service.Dispose();
    };
}
