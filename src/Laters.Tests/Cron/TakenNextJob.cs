namespace Laters.Tests.Cron;

using Laters.Infrastructure;
using Laters.Models;
using Laters.Tests.Infrastructure;
using Marten;
using Microsoft.Extensions.DependencyInjection;

/// <summary>
/// what the specs of a cron whose next job is already stored share: a node which runs a cron job, a cron which is due at 03:00
/// (so the next job is tomorrow), a job which is due now, and a row which already has the id the next job is given
/// </summary>
public static class TakenNextJob
{
    /// <summary>
    /// how long a spec watches the handler after the job was due (LATERS_SPEC_WATCH_SECONDS: 60 for the long runs, 15 in the suite,
    /// which is 14 retries of a job which is retried every second)
    /// </summary>
    public static TimeSpan Watch =>
        TimeSpan.FromSeconds(int.TryParse(Environment.GetEnvironmentVariable("LATERS_SPEC_WATCH_SECONDS"), out var seconds) ? seconds : 15);

    /// <summary>a node (leader and worker) which retries a failed job after a second</summary>
    public static DefaultTestServer Server()
    {
        var server = new DefaultTestServer();
        server.AdditionalOverrideLaters((_, setup) =>
        {
            setup.Configuration.Retry.InitialDelayInSeconds = 1;
            setup.Configuration.Retry.MinDelayInSeconds = 1;
            setup.Configuration.Retry.MaxDelayInSeconds = 1;
            setup.Configuration.Retry.JitterFactor = 0;
        });
        return server;
    }

    /// <summary>
    /// starts the node and waits until it leads and has made its first pass over the crons (the healer, which removes the extra live
    /// jobs of a cron, runs when a node starts to lead and then every five minutes): what the spec stores afterwards is not touched by it
    /// </summary>
    public static async Task Settle(this DefaultTestServer server)
    {
        await server.Setup();
        await Rig.Wait(() => server.Leader.IsLeader);
        await Task.Delay(TimeSpan.FromSeconds(3));
    }

    /// <summary>the id which the job after <paramref name="jobId"/> of the cron is given</summary>
    public static string NextId(string cron, string jobId) => EntityIdGenerator.IdFor($"{cron}\n{jobId}");

    public static CronJob Cron(string name, int maxRetries = 3) => new()
    {
        Id = name, JobType = typeof(Contexts.Counted.Counted).FullName!, Payload = "{\"Name\":\"" + name + "\"}", Cron = "0 3 * * *",
        IsGlobal = false, LastTimeJobSynced = DateTime.UtcNow, MaxRetries = maxRetries
    };

    public static Job Job(string id, string cron, DateTime scheduledFor, bool dead = false, int attempts = 0, int maxRetries = 3) => new()
    {
        Id = id, JobType = typeof(Contexts.Counted.Counted).FullName!, Payload = "{\"Name\":\"" + cron + "\"}", ParentCron = cron,
        ScheduledFor = scheduledFor, DeadLettered = dead, Attempts = attempts, MaxRetries = maxRetries
    };

    public static async Task Seed(this DefaultTestServer server, CronJob cron, params Job[] jobs)
    {
        await server.InScope(async services =>
        {
            var session = services.GetRequiredService<IDocumentSession>();
            session.Store(cron);
            session.Store(jobs);
            await session.SaveChangesAsync();
        });
    }

    /// <summary>changes a stored job (a revival, as an operator would do it)</summary>
    public static async Task Change(this DefaultTestServer server, string jobId, Action<Job> change)
    {
        await server.InScope(async services =>
        {
            var session = services.GetRequiredService<IDocumentSession>();
            var job = await session.LoadAsync<Job>(jobId);
            change(job!);
            session.Store(job!);
            await session.SaveChangesAsync();
        });
    }

    public static DateTime Tomorrow => DateTime.UtcNow.Date.AddDays(1).AddHours(3);
}
