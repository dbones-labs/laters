---
outline: deep
---

# Many For Later - CRON

This allows you to enqueue work which happens multiple times (such as every wednesday), defined use the Cron Syntax

there are a few commands we can do, here are some to give you a feel of the API.

## ManyForLater - Configure Dynamically

In any part of your code, within a transaction, you can setup a CRON job

```csharp
var midnight = "0 0 * * *";
schedule.ManyForLater("greetings", new Hello { Name = "dave" },  midnight)
```

once a CRON job has been created, it will initiate the first job (which will be delayed execution, to the fisrt occourance of the CRON schedule).

### The Payload

Similar to ForLater, the payload `new Hello { Name = "dave" }` in the example, is important as this is passed into the `Handler`, to prodive it all the information it rquires to execute.

```csharp
app.MapHandler<Hello>(async (JobContext<Hello> ctx) =>
{
   //the hello object is passed into the handler, via the JobContext.
});
```

## When a CRON job fails

A CRON always has its next job waiting, whatever became of the previous one:

- the job succeeds: the next job is created when it is done.
- the job fails: it is retried (see [retries](../processing/retries.md)), and the next job is created when the retry succeeds.
- the job fails more than `MaxRetries` times and is dead-lettered: the next job is created at the same time (in the same transaction), so the CRON carries on at its next occurrence. The dead-lettered job stays in storage, as for any job.

A job created by a CRON gets the `MaxRetries` (and retry delays) of the CRON.

If a CRON has no job left to run (an older version did not create the next job when a job was dead-lettered, or the job was deleted by hand), the leader creates one when it starts leading, and then every 5 minutes. It is due at the next occurrence of the CRON: occurrences which were missed are not run. This looks at every CRON, so a CRON must not be left without a job in order to pause it: use `ForgetAboutAllOfIt` to stop one.

A CRON has one chain of jobs. The job which follows a job has an id which comes from the CRON and that job (the same on every run), so when a job is run twice (a dispatch which was repeated, see the lease in the [architecture](../overview/architecture.md)) both runs store the same next job: one next job for each occurrence, not two chains. **The next job which already exists is nothing to store**: the job completes and its handler is not run again (a revived dead-lettered job, a job which ran twice). A dead letter which has the id of the next job is replaced by it (it is not a job which will run, and it must not hold the CRON's future); a live job with that id is left as it is. If a CRON does have more than one live job (a second chain, left by an older version, or by two leaders which both gave it a job), the leader (when it starts leading and every 5 minutes, as above) keeps the job which is due first and removes the others which are **not due yet**, except the deterministic successor of a live due job (its worker may be committing its completion), and logs a warning `cron ... has ... live jobs`. A job which is due on the healer's clock is never removed (nothing marks a job as sent, so it may be running). This protection assumes node clocks agree within the polling interval (`CheckDatabaseInSeconds`). Two jobs which are both due are both kept and run, each stores its next job, and a later pass can remove the later of those if it is still in the future and is not the successor of a live due job, so an occurrence which was duplicated can run twice. Make the handlers of CRON jobs idempotent. A job whose CRON has been removed (`ForgetAboutAllOfIt` without removing the jobs) runs its handler once and completes, with a warning, and no next job.

If the leader cannot work out the next occurrence of a CRON when creating its job (i.e. an invalid expression), it logs an error with the CRON id and expression, leaves it as it is, and tries again after 5 minutes. This does not stop the other CRONs from being given their next job.

## ForgetAboutIt - Removing the CRON

> [!NOTE]
> There is an option to keep or delete orphined tasks, as a CRON will always have 1 task (the next) waiting to be processed.

This will allow you to delete any CRON job you have setup

```csharp
schedule.ForgetAboutAllOfIt<Hello>("greetings")
```