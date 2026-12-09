namespace Laters.Tests.ManyForLater;

using System.Text.Json;
using Laters.Infrastructure.Cron;
using Laters.Models;
using Machine.Specifications;
using PowerAssert;

/// <summary>
/// the job a cron creates gets the delivery options of the cron (its retries), not the default of a job
/// </summary>
[Tags("correctness")]
[Subject(typeof(CronJob))]
class When_a_cron_creates_a_job
{
    static Job _job = null!;
    static Job _jobOfAStoredCronWithoutMaxRetries = null!;

    Because of = () =>
    {
        var cron = new CronJob
        {
            Id = "greetings",
            Cron = "0 0 * * *",
            JobType = "hello",
            Payload = "{}",
            MaxRetries = 15,
            TimeToLiveInSeconds = 60,
            RetryInitialDelayInSeconds = 2,
            RetryMaxDelayInSeconds = 30,
            WindowName = "named"
        };
        _job = cron.GetNextJob(new DefaultCrontab());

        // a cron stored before it had a max retries has none in its document, it keeps the default (5) it always had
        var stored = JsonSerializer.Deserialize<CronJob>(
            """{"Id":"old","Cron":"0 0 * * *","JobType":"hello","Payload":"{}","WindowName":"global"}""")!;
        _jobOfAStoredCronWithoutMaxRetries = stored.GetNextJob(new DefaultCrontab());
    };

    It should_use_the_max_retries_of_the_cron = () =>
        PAssert.IsTrue(() => _job.MaxRetries == 15);

    // compatibility, it passes before the fix as well: the stored crons which have no value behave as they did
    It should_keep_the_default_when_the_stored_cron_has_no_max_retries = () =>
        PAssert.IsTrue(() => _jobOfAStoredCronWithoutMaxRetries.MaxRetries == 5);
}
