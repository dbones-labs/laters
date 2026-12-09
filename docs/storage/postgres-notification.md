# PostgreSQL Notifications

`Laters.Data.Postgres.Notification` uses PostgreSQL `LISTEN`/`NOTIFY` to wake the leader when a job is inserted. Database polling remains enabled as a fallback.

## Configuration

Install the package alongside the Marten or Entity Framework Core storage provider:

```sh
dotnet add package Laters.Data.Postgres.Notification
```

Register notifications and provide the PostgreSQL connection string:

```csharp
using Laters.Data.Postgres.Notification;

builder.WebHost.ConfigureLaters((context, setup) =>
{
    setup.UseStorage<UseMarten>();
    setup.UseNotification(notification =>
    {
        notification.ConnectionStringFactory = _ =>
            context.Configuration.GetConnectionString("Laters")!;
    });
});
```

The listener uses a dedicated Npgsql connection. If the connection string does not specify a keepalive interval, it uses `KeepAliveSeconds`, which defaults to 30 seconds.

`Roles.Worker` instances do not register the listener. With `Roles.All`, only the elected leader listens; the connection closes when leadership is lost. A `Roles.Leader` instance always listens.

## Read Replicas

A notification is raised by the primary as soon as the job is inserted. If the storage provider reads jobs from a streaming replica (for example Marten with `ReadSessionPreference = PreferStandby`), the replica may not have replayed the insert yet, so the leader finds nothing and the job waits for the next poll.

Set `WakeDelayMilliseconds` to give the replica time to catch up before the leader looks:

```csharp
notification.WakeDelayMilliseconds = 100;
```

The default is `0`, which wakes the leader immediately. Notifications that arrive while a wake is pending are folded into one further wake, so a burst of inserts costs at most two scans. If the replica is further behind than the delay, the job is picked up by the next poll; nothing is lost.

The `LISTEN` connection itself must reach the primary. With a multi-host connection string, set `Target Session Attributes=primary` on the string returned by `ConnectionStringFactory`.

## Database Objects

By default, the listener creates a trigger function and an `AFTER INSERT` trigger on the mapped Job table. It uses the table and schema configured by the storage provider.

The database role must be able to create functions in the schema and triggers on the Job table. To provision these objects through migrations or infrastructure instead, disable automatic creation:

```csharp
notification.EnsureDatabaseObjects = false;
```

The externally managed trigger must notify the `laters_job_inserted` channel after rows are inserted.

## Failure Behavior

If the table is not ready or the connection fails, the listener retries. Configure the retry range with `InitialRetryDelaySeconds` and `MaxRetryDelaySeconds`. Notification failures only increase wake-up latency because polling continues normally.
