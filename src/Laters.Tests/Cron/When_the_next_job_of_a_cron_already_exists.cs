namespace Laters.Tests.Cron;

using Contexts.Counted;
using Laters.Models;
using Laters.Tests.Infrastructure;
using Machine.Specifications;
using PowerAssert;
using static TakenNextJob;

/// <summary>
/// the next job of a cron has an id which comes from the cron and the job before it, so a row with that id can already be there:
/// the next job of a job which ran twice (a repeated dispatch), a job which an operator revived after it was dead lettered, a row
/// which was kept. "The next job exists" means nothing to store: the handler runs ONCE, the job completes, and the cron keeps
/// exactly one live job. (Measured before the fix: the job never completed, its handler ran 59 times in 60 seconds, and for a
/// revived dead letter 29 times in 30 seconds.)
/// </summary>
[Tags("correctness")]
[Subject("cron")]
class When_the_next_job_of_a_cron_already_exists
{
    static DefaultTestServer _testServer = null!;
    static List<Job> _jobs = null!;
    static string _nextId = null!;
    static int _runs;

    Establish context = async () =>
    {
        CountedJobHandler.Reset();
        _nextId = NextId("exists-live", "exists-live-job");
        _testServer = Server();
        await _testServer.Settle();
        await _testServer.Seed(Cron("exists-live"),
            Job("exists-live-job", "exists-live", DateTime.UtcNow.AddSeconds(-1)),
            Job(_nextId, "exists-live", Tomorrow));
    };

    Because of = async () =>
    {
        await Task.Delay(Watch);
        _runs = CountedJobHandler.RunsOf("exists-live");
        _jobs = await _testServer.JobsOf("exists-live");
    };

    It should_run_the_handler_once = () =>
        PAssert.IsTrue(() => _runs == 1);

    It should_complete_the_job = () =>
        PAssert.IsTrue(() => _jobs.All(x => x.Id != "exists-live-job"));

    It should_leave_the_job_which_is_there_as_it_is = () =>
        PAssert.IsTrue(() => _jobs.Count == 1 && _jobs[0].Id == _nextId && !_jobs[0].DeadLettered && _jobs[0].Attempts == 0);

    Cleanup after = () => _testServer?.Dispose();
}

/// <summary>a row which was kept after its job ran (a job which is run again later, with its attempts counted) is live too</summary>
[Tags("correctness")]
[Subject("cron")]
class When_the_next_job_of_a_cron_was_kept
{
    static DefaultTestServer _testServer = null!;
    static List<Job> _jobs = null!;
    static string _nextId = null!;
    static int _runs;

    Establish context = async () =>
    {
        CountedJobHandler.Reset();
        _nextId = NextId("exists-kept", "exists-kept-job");
        _testServer = Server();
        await _testServer.Settle();
        await _testServer.Seed(Cron("exists-kept"),
            Job("exists-kept-job", "exists-kept", DateTime.UtcNow.AddSeconds(-1)),
            Job(_nextId, "exists-kept", Tomorrow, attempts: 2));
    };

    Because of = async () =>
    {
        await Task.Delay(Watch);
        _runs = CountedJobHandler.RunsOf("exists-kept");
        _jobs = await _testServer.JobsOf("exists-kept");
    };

    It should_run_the_handler_once = () =>
        PAssert.IsTrue(() => _runs == 1);

    It should_complete_the_job = () =>
        PAssert.IsTrue(() => _jobs.All(x => x.Id != "exists-kept-job"));

    It should_leave_the_kept_job_as_it_is = () =>
        PAssert.IsTrue(() => _jobs.Count == 1 && _jobs[0].Id == _nextId && _jobs[0].Attempts == 2 && !_jobs[0].DeadLettered);

    Cleanup after = () => _testServer?.Dispose();
}

/// <summary>
/// the row which has the id of the next job is a dead letter (the same job ran before and its next job ran out of retries):
/// it is not a job which will run, so it must not hold the cron's future. Decision: it is REPLACED by the next job (in place, the
/// same row: not live, so nothing is lost but a dead letter of an occurrence which has since run again)
/// </summary>
[Tags("correctness")]
[Subject("cron")]
class When_the_next_job_of_a_cron_is_a_dead_letter
{
    static DefaultTestServer _testServer = null!;
    static List<Job> _jobs = null!;
    static string _nextId = null!;
    static int _runs;

    Establish context = async () =>
    {
        CountedJobHandler.Reset();
        _nextId = NextId("exists-dead", "exists-dead-job");
        _testServer = Server();
        await _testServer.Settle();
        await _testServer.Seed(Cron("exists-dead"),
            Job("exists-dead-job", "exists-dead", DateTime.UtcNow.AddSeconds(-1)),
            Job(_nextId, "exists-dead", DateTime.UtcNow.AddDays(-2), dead: true, attempts: 4));
    };

    Because of = async () =>
    {
        await Task.Delay(Watch);
        _runs = CountedJobHandler.RunsOf("exists-dead");
        _jobs = await _testServer.JobsOf("exists-dead");
    };

    It should_run_the_handler_once = () =>
        PAssert.IsTrue(() => _runs == 1);

    It should_complete_the_job = () =>
        PAssert.IsTrue(() => _jobs.All(x => x.Id != "exists-dead-job"));

    It should_have_one_live_job_which_is_the_next_occurrence = () =>
        PAssert.IsTrue(() => _jobs.Count == 1 && _jobs[0].Id == _nextId && !_jobs[0].DeadLettered && _jobs[0].Attempts == 0
                             && _jobs[0].ScheduledFor > DateTime.UtcNow);

    Cleanup after = () => _testServer?.Dispose();
}

/// <summary>
/// a dead lettered cron job is revived (as an operator or a tool does: not dead lettered, no attempts, due) while the next job it made
/// before is live: it runs once, completes, and the cron keeps the one live job it had
/// </summary>
[Tags("correctness")]
[Subject("cron")]
class When_a_dead_lettered_cron_job_is_revived
{
    static DefaultTestServer _testServer = null!;
    static List<Job> _jobs = null!;
    static string _nextId = null!;
    static int _runs;

    Establish context = async () =>
    {
        CountedJobHandler.Reset();
        _nextId = NextId("revived", "revived-job");
        _testServer = Server();
        await _testServer.Settle();
        await _testServer.Seed(Cron("revived"),
            Job("revived-job", "revived", DateTime.UtcNow.AddDays(-1), dead: true, attempts: 4),
            Job(_nextId, "revived", Tomorrow));
    };

    Because of = async () =>
    {
        await Task.Delay(TimeSpan.FromSeconds(2));
        await _testServer.Change("revived-job", job =>
        {
            job.DeadLettered = false;
            job.Attempts = 0;
            job.ScheduledFor = DateTime.UtcNow.AddSeconds(-1);
        });
        await Task.Delay(Watch);
        _runs = CountedJobHandler.RunsOf("revived");
        _jobs = await _testServer.JobsOf("revived");
    };

    It should_run_the_handler_once = () =>
        PAssert.IsTrue(() => _runs == 1);

    It should_complete_the_revived_job = () =>
        PAssert.IsTrue(() => _jobs.All(x => x.Id != "revived-job"));

    It should_have_the_one_live_job_it_had = () =>
        PAssert.IsTrue(() => _jobs.Count == 1 && _jobs[0].Id == _nextId && !_jobs[0].DeadLettered);

    Cleanup after = () => _testServer?.Dispose();
}

/// <summary>
/// the job FAILS (it is retried as it was, and dead lettered when its retries are gone) and its next job is already live: the dead
/// letter is stored, the handler is not run again for the next job, the live job is left alone
/// </summary>
[Tags("correctness")]
[Subject("cron")]
class When_a_cron_job_is_dead_lettered_and_its_next_job_exists
{
    static DefaultTestServer _testServer = null!;
    static List<Job> _jobs = null!;
    static string _nextId = null!;
    static int _runs;

    Establish context = async () =>
    {
        CountedJobHandler.Reset();
        _nextId = NextId("fail-live", "fail-live-job");
        _testServer = Server();
        await _testServer.Settle();
        await _testServer.Seed(Cron("fail-live", 1),
            Job("fail-live-job", "fail-live", DateTime.UtcNow.AddSeconds(-1), maxRetries: 1),
            Job(_nextId, "fail-live", Tomorrow));
    };

    Because of = async () =>
    {
        await Task.Delay(Watch);
        _runs = CountedJobHandler.RunsOf("fail-live");
        _jobs = await _testServer.JobsOf("fail-live");
    };

    It should_retry_as_it_does_and_stop_when_the_retries_are_gone = () =>
        PAssert.IsTrue(() => _runs == 2);

    It should_dead_letter_the_job = () =>
        PAssert.IsTrue(() => _jobs.Count(x => x.Id == "fail-live-job" && x.DeadLettered && x.Attempts == 2) == 1);

    It should_leave_the_live_next_job_alone = () =>
        PAssert.IsTrue(() => _jobs.Count(x => x.Id == _nextId && !x.DeadLettered && x.Attempts == 0) == 1);

    Cleanup after = () => _testServer?.Dispose();
}

/// <summary>as above, and the row which has the id of the next job is a dead letter: it is replaced, the cron has its next job</summary>
[Tags("correctness")]
[Subject("cron")]
class When_a_cron_job_is_dead_lettered_and_its_next_job_is_a_dead_letter
{
    static DefaultTestServer _testServer = null!;
    static List<Job> _jobs = null!;
    static string _nextId = null!;
    static int _runs;

    Establish context = async () =>
    {
        CountedJobHandler.Reset();
        _nextId = NextId("fail-dead", "fail-dead-job");
        _testServer = Server();
        await _testServer.Settle();
        await _testServer.Seed(Cron("fail-dead", 1),
            Job("fail-dead-job", "fail-dead", DateTime.UtcNow.AddSeconds(-1), maxRetries: 1),
            Job(_nextId, "fail-dead", DateTime.UtcNow.AddDays(-2), dead: true, attempts: 4));
    };

    Because of = async () =>
    {
        await Task.Delay(Watch);
        _runs = CountedJobHandler.RunsOf("fail-dead");
        _jobs = await _testServer.JobsOf("fail-dead");
    };

    It should_retry_as_it_does_and_stop_when_the_retries_are_gone = () =>
        PAssert.IsTrue(() => _runs == 2);

    It should_dead_letter_the_job = () =>
        PAssert.IsTrue(() => _jobs.Count(x => x.Id == "fail-dead-job" && x.DeadLettered) == 1);

    It should_give_the_cron_its_next_job_in_the_place_of_the_dead_letter = () =>
        PAssert.IsTrue(() => _jobs.Count(x => x.Id == _nextId && !x.DeadLettered && x.Attempts == 0 && x.ScheduledFor > DateTime.UtcNow) == 1);

    Cleanup after = () => _testServer?.Dispose();
}
