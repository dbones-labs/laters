---
outline: deep
---

# Retries

> [!NOTE]
> All jobs are delivered once or more, ensure your handlers are idempotent.

When a handler throws, Laters records the failed attempt and schedules the job again after a back off. Once the job has failed more than `MaxRetries` times it is dead-lettered: it stays in storage, marked `DeadLettered`, and is no longer processed.

## The back off

The delay grows exponentially from an initial delay, up to a cap, and each delay is made up to 20% shorter at random (jitter), so jobs that failed together (i.e. the service they call was down) do not all retry at the same moment.

```
delay(attempt) = clamp(InitialDelay * Multiplier^(attempt - 1) * (1 - JitterFactor * random), MinDelay, MaxDelay)
```

With the defaults (before jitter):

| failed attempt | delay   | failed attempt | delay   |
| -------------- | ------- | -------------- | ------- |
| 1              | 5s      | 9              | 21m 20s |
| 2              | 10s     | 10             | 42m 40s |
| 3              | 20s     | 11             | 1h      |
| 4              | 40s     | 12             | 1h      |
| 5              | 1m 20s  | 13             | 1h      |
| 6              | 2m 40s  | 14             | 1h      |
| 7              | 5m 20s  | 15             | 1h      |
| 8              | 10m 40s |                |         |

- the default `MaxRetries` (3): the job is dead-lettered after about 35 seconds of retries.
- `MaxRetries = 15`: the job is dead-lettered after about 6 hours 25 minutes of retries (at least about 5 hours 8 minutes with the most jitter).

## Configuration

`RetryConfiguration`, under `Retry` in the Laters configuration:

| property                | default | meaning                                                                       |
| ----------------------- | ------- | ----------------------------------------------------------------------------- |
| `InitialDelayInSeconds` | 5       | the delay before the first retry                                              |
| `Multiplier`            | 2       | each retry waits this many times longer than the one before                   |
| `MaxDelayInSeconds`     | 3600    | the cap                                                                       |
| `MinDelayInSeconds`     | 1       | the floor                                                                     |
| `JitterFactor`          | 0.2     | the fraction of each delay that may be taken off at random, 0 turns it off    |

```json
"Laters": {
  "Retry": {
    "InitialDelayInSeconds": 5,
    "MaxDelayInSeconds": 3600
  }
}
```

```csharp
builder.WebHost.ConfigureLaters("Laters", (context, setup) =>
{
    setup.Configuration.Retry.InitialDelayInSeconds = 10;
});
```

## Per job

The initial and max delay can be set for a single job, they are stored with the job:

```csharp
schedule.ForLater(new SendEmail { Id = id }, new OnceOptions
{
    Delivery = new QualityDelivery
    {
        MaxRetries = 10,
        RetryInitialDelayInSeconds = 30,
        RetryMaxDelayInSeconds = 600
    }
});
```

> [!NOTE]
> The Entity Framework provider does not store the per job delays (it would need a migration), jobs stored with it always use the configuration.

## Replacing the calculation

The delay is calculated by `RetryBackoff`, registered as a singleton. Register your own sub class before calling `ConfigureLaters` to change it.
