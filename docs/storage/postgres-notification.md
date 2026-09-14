# PostgreSQL Notifications

`Laters.Data.Postgres.Notification` reduces the delay between inserting a job and the leader discovering it. It uses PostgreSQL `LISTEN`/`NOTIFY` in addition to the existing database polling loop. Polling remains enabled as the fallback when notifications are unavailable.

## Configuration

Install the notification package alongside either the Marten or Entity Framework Core storage package, then add it to the Laters setup:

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

The service creates a dedicated Npgsql connection and applies a 30-second keepalive when the connection string does not already specify one. Configure `KeepAliveSeconds` to change that default.

Worker-only instances do not register the listener because they do not run the candidate population queue. On leader/worker hosts, only the elected leader opens the `LISTEN` connection; other instances wait until they become leader, and the listener disconnects when leadership is lost.

## Database Objects

By default, startup ensures a trigger function and row-level `AFTER INSERT` trigger exist on the mapped Job table. Marten aliases and per-document schemas, and Entity Framework table/schema mappings, are resolved from their respective storage metadata.

The database role needs permission to create functions and triggers in the Job table schema. When these objects are provisioned by migrations or infrastructure instead, disable application provisioning:

```csharp
notification.EnsureDatabaseObjects = false;
```

With provisioning disabled, create a trigger that sends an empty payload to the `laters_job_inserted` channel for each inserted row. PostgreSQL coalesces duplicate channel/payload notifications within a transaction, so batch inserts still produce one delivered notification.

## Failure Behavior

Connection failures use bounded exponential retries controlled by `InitialRetryDelaySeconds` and `MaxRetryDelaySeconds`. A missing Job table is checked quietly while startup migrations or Marten create it. Any notification outage only affects wake-up latency; normal polling continues.
