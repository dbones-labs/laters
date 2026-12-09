---
outline: deep
---

# Archiecture Overview.

## Concepts.

`Laters` is split into 2 main flows (+ a couple of others, which we will cover)

### Schedule.

While your application processes logic it will queue Jobs to be processed for later. this can be in the form of a fire-and-forget or a CRON, these are ways to queue work to be processed.

![An image](./overview-schedule.png)

All scheduled work is stored in a data store, to allow it to be processed by different instances of the same application.

### Process.

Processes in which a Leader will scan the Datastore to jobs to be processed, and send them to the workers to process, the workers update the job accordingly.

![An image](./overview-process.png)

## Target Architectures.

> [!NOTE]
> you can run this with a `single instance` and no load balancer (by targeting localhost)

Although `Laters` is a .NET package, it takes `advantage` of a common architecture style, with many services behind a `load balancer` (Service in Kubernetes).

![An image](./arch-overview.png)

so we can apply `Laters` in a few different ways

- all services can be all roles
- dedicated leaders and workers

### All Roles.

> [!NOTE]
> Any node can be elected leader

This solution is designed to be simpler, where one instance will be elected leader, and all instances are workers

![An image](./all-roles.png)

- blue - Leader
- green - Worker

### Dedicated Roles.

> [!NOTE]
> The leader does not process jobs (at all)

This solutions is designed for niche situations (massive performance), where one instance is designated as the leader (cordoned off from the load balancer), and the worker only concentrate on processing

![An image](./dedicated-roles.png)

- blue - Leader
- green - Worker

## When the storage fails.

The leader runs a few loops (electing the leader, polling for jobs, creating the jobs for the crons, reading the metrics, and the clean up of the windows of the throttle). An error in one of them, for example the database failing over or refusing connections (`53300 too many clients`), does not stop it. The loop waits 1 second, then 2, 4, 8 ... up to 30 seconds while the errors continue (so a database which is down is not hammered), and the first call which works returns it to its normal pace.

The errors are logged once for each outage, not each time (an hour of a database which is down was about 360 errors, each with a stack trace):

- the first failure: an error with its exception, `{Lambda} failed ({Failures} in a row), trying again in {Delay}`;
- while it goes on: one error a minute, `{Lambda} is still failing ({Failures} in a row over {Elapsed}) ... the last error: ...`;
- when it is over: one information line, `{Lambda} works again after {Failures} failures in a row over {Elapsed}`, which says how long it lasted.

Alert on the two errors. A new failure after the line which says it works again is a first failure again.

Stopping the host (`StopAsync`) stops the loops of the leader (the election, the poll, the crons and the metrics, also while they wait) and gives the lease up, so that another node leads without waiting for it to run out. A call which is running at that moment ends by itself. (The windows of the throttle only stop when the container is disposed.) Disposing the components stops the loops too, and is safe to do twice.

With the in process client (`UseInProcessClient`) a job which fails is logged and is retried according to its [retries](../processing/retries.md), it does not stop the leader's loop.

### The lease

The leader holds a lease: a record in the storage which it renews at every check (`CheckLeaderInSeconds`, default 1: one write of the record a second by the leader, and one read a second by every node; it was 3). Another node takes the lease over when it has not been renewed for `LeaderTimeToLiveInSeconds` (default 5).

The two settings must fit: both more than 0, and `CheckLeaderInSeconds` shorter than 80% of `LeaderTimeToLiveInSeconds` (the leader acts for 80% of its lease, see below). Otherwise the application does not start (`InvalidLeaderConfigurationException`, the message names both settings, their values and a valid pair): a lease of 0 never leads, and a check of 30 seconds with a lease of 5 leads 14% of the time. A short check is cheap protection against a slow renewal: with a lease of 5 and a check of 3, a single healthy node pauses when one renewal takes more than about a second; with a check of 1 it does not (stalls of up to 2 seconds cost nothing, measured).

A leader acts as the leader (polls for jobs, sends them to the workers, creates the jobs of the crons, reads the metrics) only while it has **confirmed** its lease: it wrote it to the storage less than 80% of `LeaderTimeToLiveInSeconds` ago. A leader which cannot write it (the storage is unreachable from this node, its connection pool is exhausted ...) stops leading by itself, before the lease can be taken by another node, and logs `No longer leader`. A lease which lapsed between two checks (a renewal which took longer than 80% of the lease) is logged the same way when the next check finds it, and `Promoted to leader` when it leads again. It does not need to reach the storage to do that, so there is never a second leader dispatching the same jobs. It takes part in the election again as any node:

- if another node has taken the lease, it is a standby;
- if nobody did (the storage is down for every node), it leads again when it can write its lease, and not before.

Failing polls alone (the lease is fine) do not make a leader give up the lease: it keeps renewing it and keeps trying, and the error is logged as above.

If the storage is down for every node, no node leads, and no job is sent, until it is back.
