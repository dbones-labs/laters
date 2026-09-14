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

## Database Objects

By default, the listener creates a trigger function and an `AFTER INSERT` trigger on the mapped Job table. It uses the table and schema configured by the storage provider.

The database role must be able to create functions in the schema and triggers on the Job table. To provision these objects through migrations or infrastructure instead, disable automatic creation:

```csharp
notification.EnsureDatabaseObjects = false;
```

The externally managed trigger must notify the `laters_job_inserted` channel after rows are inserted.

## Failure Behavior

If the table is not ready or the connection fails, the listener retries. Configure the retry range with `InitialRetryDelaySeconds` and `MaxRetryDelaySeconds`. Notification failures only increase wake-up latency because polling continues normally.
