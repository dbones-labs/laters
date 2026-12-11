namespace Laters.Tests.Cron;

using Contexts.Simple;
using Laters.Configuration;
using Laters.Infrastructure.Cron;
using Laters.Models;
using Laters.ServerProcessing;
using Laters.Tests.Infrastructure;
using Machine.Specifications;
using Marten;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;
using PowerAssert;

/// <summary>
/// one cron whose expression throws when its next time is worked out must not stop the others from getting their next job (it
/// stopped the healing of every cron, and was only tried again 5 minutes later), and is reported once, not each time
/// </summary>
[Tags("correctness")]
[Subject("cron")]
class When_a_cron_has_an_expression_which_cannot_be_worked_out
{
    const string Broken = "this is not a cron";

    static DefaultTestServer _seed = null!;
    static DefaultTestServer _testServer = null!;
    static CapturingLogger<EnsureJobInstancesForCron> _log = null!;
    static readonly Dictionary<string, List<Job>> _jobs = new();

    class CrontabWhichThrows : ICrontab
    {
        readonly DefaultCrontab _inner = new();

        public DateTime Next(string cron)
        {
            if (cron == Broken) throw new FormatException("the crontab cannot work out when '" + cron + "' is due");
            return _inner.Next(cron);
        }
    }

    Establish context = async () =>
    {
        _seed = new DefaultTestServer(role: Roles.Worker);
        await _seed.Setup();
        await _seed.InScope(async services =>
        {
            var session = services.GetRequiredService<IDocumentSession>();
            var yesterday = DateTime.UtcNow.AddDays(-1);

            CronJob MakeCron(string name, string cron, bool isGlobal, DateTime synced) => new()
            {
                Id = name, JobType = typeof(Hello).FullName!, Payload = "{\"Name\":\"" + name + "\"}", Cron = cron,
                IsGlobal = isGlobal, LastTimeJobSynced = synced, MaxRetries = 3
            };

            Job Dead(string cron) => new()
            {
                Id = "dead-" + cron, JobType = typeof(Hello).FullName!, Payload = "{}", ParentCron = cron, DeadLettered = true, Attempts = 4
            };

            //no live job left (as 0017 leaves it): the one in front of the others cannot be worked out
            session.Store(MakeCron("a-broken", Broken, false, yesterday));
            session.Store(Dead("a-broken"));
            session.Store(MakeCron("b-good", "0 3 * * *", false, yesterday));
            session.Store(Dead("b-good"));
            //never given a job (a new cron, which is looked for on every pass): same. (Not global: a global cron which is not set up
            //by an ISetupSchedule is removed when the host starts)
            session.Store(MakeCron("c-broken-new", Broken, false, DateTime.MinValue.ToUniversalTime()));
            session.Store(MakeCron("d-good-new", "0 3 * * *", false, DateTime.MinValue.ToUniversalTime()));
            await session.SaveChangesAsync();
        });

        _log = new CapturingLogger<EnsureJobInstancesForCron>();
        _testServer = new DefaultTestServer(data: TestData.Keep);
        _testServer.OverrideServices(services =>
        {
            services.RemoveAll<ICrontab>();
            services.AddSingleton<ICrontab, CrontabWhichThrows>();
            services.AddSingleton<ILogger<EnsureJobInstancesForCron>>(_log);
        });
    };

    Because of = async () =>
    {
        await _testServer.Setup();
        await Rig.Wait(() => _testServer.Leader.IsLeader);
        await Rig.Wait(() => _log.Entries.Any(e => e.Message.Contains("b-good")), TimeSpan.FromSeconds(15));
        //(the cron loop runs every second)
        await Task.Delay(TimeSpan.FromSeconds(5));

        foreach (var cron in new[] { "a-broken", "b-good", "c-broken-new", "d-good-new" })
        {
            _jobs[cron] = await _testServer.JobsOf(cron);
        }
    };

    It should_give_the_cron_after_the_broken_one_its_job = () =>
        PAssert.IsTrue(() => _jobs["b-good"].Live() == 1);

    It should_give_the_new_cron_after_the_broken_one_its_job = () =>
        PAssert.IsTrue(() => _jobs["d-good-new"].Live() == 1);

    It should_leave_the_broken_crons_as_they_are = () =>
        PAssert.IsTrue(() => _jobs["a-broken"].Live() == 0 && _jobs["a-broken"].Dead() == 1 && _jobs["c-broken-new"].Count == 0);

    It should_report_each_broken_cron_once_with_its_exception = () =>
        PAssert.IsTrue(() =>
            _log.Entries.Count(e => e.Level == LogLevel.Error && e.Exception != null && e.Message.Contains("a-broken")) == 1
            && _log.Entries.Count(e => e.Level == LogLevel.Error && e.Exception != null && e.Message.Contains("c-broken-new")) == 1);

    Cleanup after = () =>
    {
        _testServer?.Dispose();
        _seed?.Dispose();
    };
}
