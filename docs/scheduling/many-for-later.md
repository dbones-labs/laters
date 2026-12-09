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

## ForgetAboutIt - Removing the CRON

> [!NOTE]
> There is an option to keep or delete orphined tasks, as a CRON will always have 1 task (the next) waiting to be processed.

This will allow you to delete any CRON job you have setup

```csharp
schedule.ForgetAboutAllOfIt<Hello>("greetings")
```