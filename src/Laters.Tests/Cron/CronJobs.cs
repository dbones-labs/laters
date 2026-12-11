namespace Laters.Tests.Cron;

using Laters.Infrastructure;
using Laters.Models;
using Marten;
using Microsoft.Extensions.DependencyInjection;
using Tests.Infrastructure;

/// <summary>
/// what the cron specs look at in the storage
/// </summary>
public static class CronJobs
{
    /// <summary>a clock which runs a minute for each second of real time, from 1999-01-02 01:01</summary>
    public static void RunTheClockAMinuteASecond()
    {
        var start = new DateTime(1999, 1, 2, 1, 1, 0, DateTimeKind.Utc);
        var started = DateTime.UtcNow;
        SystemDateTime.Set(() => start.AddSeconds((DateTime.UtcNow - started).TotalSeconds * 60));
    }

    public static async Task<List<Job>> JobsOf(this DefaultTestServer server, string cron)
    {
        var jobs = new List<Job>();
        await server.InScope(async services =>
        {
            await using var session = services.GetRequiredService<IDocumentStore>().QuerySession();
            jobs = (await session.Query<Job>().Where(x => x.ParentCron == cron).ToListAsync()).ToList();
        });
        return jobs;
    }

    public static int Live(this List<Job> jobs) => jobs.Count(x => !x.DeadLettered);

    public static int Dead(this List<Job> jobs) => jobs.Count(x => x.DeadLettered);
}
