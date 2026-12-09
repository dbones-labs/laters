namespace Laters.Tests.ServerSide.Engine;

using Laters.Configuration;
using Laters.Data.Postgres.Notification;
using Laters.Models;
using Laters.Tests.Infrastructure;
using Machine.Specifications;
using Marten;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using PowerAssert;

[Tags("postgres")]
[Subject("postgres-notification")]
class When_marten_updates_an_existing_job
{
    static DefaultTestServer _testServer = null!;
    static NpgsqlConnection _listener = null!;
    static string _jobId = null!;
    static int _notifications;

    Establish context = async () =>
    {
        _testServer = new DefaultTestServer(role: Roles.Leader);
        _testServer.ConfigureMarten(options =>
            options.Schema.For<Job>().DocumentAlias("laters_notification_job"));
        _testServer.AdditionalOverrideLaters((_, setup) =>
        {
            setup.UseNotification(notification =>
            {
                notification.ConnectionStringFactory = _ => _testServer.ConnectionString;
            });
        });
        await _testServer.Setup();

        _listener = new NpgsqlConnection(_testServer.ConnectionString);
        await _listener.OpenAsync();
        await using var listen = new NpgsqlCommand("LISTEN laters_job_inserted", _listener);
        await listen.ExecuteNonQueryAsync();
        _listener.Notification += (_, _) => Interlocked.Increment(ref _notifications);

        using var triggerTimeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        var triggerExists = false;
        while (!triggerExists)
        {
            await using var trigger = new NpgsqlCommand(@"
SELECT EXISTS (
    SELECT 1
    FROM pg_trigger
    WHERE tgname = 'laters_notify_job_inserted_trigger'
      AND tgrelid = to_regclass('thisisatest.mt_doc_laters_notification_job')
      AND NOT tgisinternal
)", _listener);
            triggerExists = (bool)(await trigger.ExecuteScalarAsync(triggerTimeout.Token))!;
            if (!triggerExists)
            {
                await Task.Delay(50, triggerTimeout.Token);
            }
        }
    };

    Because of = async () =>
    {
        _jobId = Guid.NewGuid().ToString("N");
        await _testServer.InScope(async services =>
        {
            var session = services.GetRequiredService<IDocumentSession>();
            session.Store(new Job
            {
                Id = _jobId,
                JobType = "notification-regression",
                Payload = "{}",
                ScheduledFor = DateTime.UtcNow.AddHours(1)
            });
            await session.SaveChangesAsync();
        });

        using (var inserted = new CancellationTokenSource(TimeSpan.FromSeconds(5)))
        {
            await _listener.WaitAsync(inserted.Token);
        }

        await _testServer.InScope(async services =>
        {
            var session = services.GetRequiredService<IDocumentSession>();
            var job = await session.LoadAsync<Job>(_jobId);
            job!.Attempts++;
            job.LastAttempted = DateTime.UtcNow;
            await session.SaveChangesAsync();
        });

        using var updated = new CancellationTokenSource(TimeSpan.FromMilliseconds(500));
        try
        {
            await _listener.WaitAsync(updated.Token);
        }
        catch (OperationCanceledException)
        {
        }
    };

    It should_notify_for_the_insert_only = () => PAssert.IsTrue(() => _notifications == 1);

    Cleanup after = () =>
    {
        _listener?.Dispose();
        _testServer?.Dispose();
    };
}
