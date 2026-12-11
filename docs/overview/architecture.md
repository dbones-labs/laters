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

### When there is a backlog of jobs.

With Marten and Entity Framework, the leader fetches the jobs which are due in order of `ScheduledFor` (oldest first). If there are more jobs due than `InMemoryWorkerQueueMax`, the older jobs get picked up first rather than being left behind by new jobs.

The jobs in a batch are sent in parallel, each available dispatcher takes the next job rather than a chunk of jobs. A slow job does not hold up the other jobs in its batch when there is a dispatcher available. The leader still waits for the whole batch to finish dispatching before fetching the next one. The order in which jobs finish is not guaranteed.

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

The leader runs a few loops (electing the leader, polling for jobs, creating the jobs for the crons, reading the metrics, and the clean up of the windows of the throttle). An error in one of them, for example the database failing over or refusing connections (`53300 too many clients`), does not stop it. The loop waits 1 second, then 2, 4, 8 ... up to 30 seconds while the errors continue (so a database which is down is not hammered), and the first call which works returns it to its normal pace. (The election is the exception: it tries again at every check, `CheckLeaderInSeconds`, so that the lease is renewed as soon as the storage is back.)

The errors are logged once for each outage, not each time (an hour of a database which is down was about 360 errors, each with a stack trace):

- the first failure of a loop: an error with its exception, `{Lambda} failed ({Failures} in a row), trying again in {Delay}`;
- while it goes on: one error a minute (`FailureSummaryIntervalInSeconds`), `{Lambda} is still failing ({Failures} in a row over {Elapsed}) ... the last error: ...`;
- when it is over: one information line, `{Lambda} works again after {Failures} failures in a row over {Elapsed}`, which says how long it lasted.

A call which did nothing because this node is not the leader (the loops of the leader return at once on a node which does not lead) is **not** a success: it does not log that the loop works again. A new failure after the line which says it works again is a first failure again. `{Lambda}` is `ElectLeader`, `PopulateCandidates` (the poll), `EnsureJobInstances` (the crons) or `Scan` (the metrics).

What an outage looks like, and what to alert on (the numbers are those of a 5 minute outage with the default summary interval of a minute, measured with the specs `When_the_job_table_is_down_for_a_long_time` and `When_the_storage_is_down_for_every_node_for_a_long_time`):

- **Part of the storage is down** (the job table cannot be read, the leader record can: the node keeps its lease and stays the leader). Each of `PopulateCandidates`, `EnsureJobInstances` and `Scan` logs one `failed` error with its exception, then one `is still failing` error about a minute (3 or 4 of them in 5 minutes), then one `works again`. The election says nothing. In all, 14 warnings and errors in 5 minutes, 3 of them with a stack trace.
- **All of it is down** (the database is down, a failover, `53300` for every connection). The election cannot renew the lease: it logs `ElectLeader failed` with its exception once, then `ElectLeader is still failing` once a minute (4 in 5 minutes), and `No longer leader` (a warning: the node LOST its lease) after about 4 seconds, once. In all, 8 warnings and errors in 5 minutes, 3 of them with a stack trace (before: about 100 election warnings, each with a stack trace, and `works again` from each loop 3 seconds in). The other loops log their first failure, if they had one, and nothing more: from then on this node is not the leader, they do nothing, and that is neither a failure nor a recovery. When the storage is back the election logs `ElectLeader works again`, `Promoted to leader`, and each other loop logs `works again` at its first call which works as the leader.

**What to alert on.** Alert cluster-wide, not per node, and not on the first failure: a single failed call which works a second later (a blip) logs `{Lambda} failed (` once and `{Lambda} works again` a second later, and must not page anyone.

- Open the alert when the outage summary line appears: the Error `{Lambda} is still failing (` (it is logged after the first minute of an outage, then once a minute) for any of the four loops, and clear it, per loop, on `{Lambda} works again after`. A loop which stopped because the node stepped down stays open until the node leads and works again, which is the right moment. (`{Lambda} failed (` is the first failure, with its exception: keep it for diagnosis, do not page on it.)
- Or, and this is the signal for "nothing is leading", alert when the cluster has had no leader for N seconds (30 is a good N: a renewal is every second, the lease 5 seconds, a hand over takes seconds). The leader record holds the database time of its last renewal, so one query on the application's database tells (Marten; use the schema of your document store; `mt_doc_leader` is the table of the `Leader` document):

  ```sql
  select count(*) = 0 as no_leader_for_30_seconds
    from <schema>.mt_doc_leader
   where (data ->> 'Updated')::timestamptz > clock_timestamp() - interval '30 seconds';
  ```

  (no row is the same answer: a leader which is stopped deletes its record). Run it with the monitoring user, once a few seconds, from outside the application, on the primary.
- The Warning `No longer leader` means a node LOST its lease (its renewal did not get through within 4 seconds): one a day is a slow renewal, see the lease below; a node which has lost it and does not log `Promoted to leader` for a long time is worth a look. A node which is STOPPED (a deploy, a restart) gives its lease up and logs `Gave up the lease: this node is stopping and no longer leads` at Information: it is intended and is not a signal. A per-node alert on `No longer leader` is therefore safe for a deploy; one on the first `{Lambda} failed (` is not.

Stopping the host (`StopAsync`) stops the loops of the leader (the election, the poll, the crons and the metrics, also while they wait) and gives the lease up (logged at Information, `Gave up the lease`), so that another node leads without waiting for it to run out. A call which is running at that moment ends by itself. The clean up of the windows of the throttle stops too; `StartAsync` starts it again (one loop for each window, however often the host is started). Disposing the components stops the loops too, and is safe to do twice.

With the in process client (`UseInProcessClient`) a job which fails is logged and is retried according to its [retries](../processing/retries.md), it does not stop the leader's loop.

### The lease

The leader holds a lease: a record in the storage which it renews at every check (`CheckLeaderInSeconds`, default 1: one write of the record a second by the leader, and one read a second by every node; it was 3). Another node takes the lease over when it has not been renewed for `LeaderTimeToLiveInSeconds` (default 5).

The two settings must fit: both more than 0, and `CheckLeaderInSeconds` shorter than 80% of `LeaderTimeToLiveInSeconds` (the leader acts for 80% of its lease, see below). Otherwise the application does not start (`InvalidLeaderConfigurationException`, the message names both settings, their values and a valid pair): a lease of 0 never leads, and a check of 30 seconds with a lease of 5 leads 14% of the time. A short check is cheap protection against a slow renewal: with a lease of 5 and a check of 3, a single healthy node pauses when one renewal takes more than about a second; with a check of 1 it does not (stalls of up to 2 seconds cost nothing, measured).

A leader acts as the leader (polls for jobs, sends them to the workers, creates the jobs of the crons, reads the metrics) only while it has **confirmed** its lease: it wrote it to the storage less than 80% of `LeaderTimeToLiveInSeconds` ago (4 seconds with the defaults), counted from before the renewal was sent, so a slow renewal never lengthens it. A leader which cannot write it (the storage is unreachable from this node, its connection pool is exhausted ...) stops leading by itself, before the lease can be taken by another node, and logs the Warning `No longer leader`. It does not need to reach the storage to do that. A lease which lapsed between two checks (a renewal which took longer than 80% of the lease) is logged the same way when the next check finds it, and `Promoted to leader` when it leads again. It takes part in the election again as any node:

- if another node has taken the lease, it is a standby;
- if nobody did (the storage is down for every node), it leads again when it can write its lease, and not before.

Failing polls alone (the lease is fine) do not make a leader give up the lease: it keeps renewing it and keeps trying, and the error is logged as above.

#### Whose clock

The lease is written and judged on the clock of the **database** (`clock_timestamp()` for Marten and PostgreSQL, `sysutcdatetime()` for SQL Server, `utc_timestamp(6)` for MySQL; `ISession.GetStorageTime`), never on the clock of a node: `Updated` is the database time of the renewal, and a node takes a lease over only when the database says its last renewal is `LeaderTimeToLiveInSeconds` old. **The clocks of the nodes may differ by any amount for the ELECTION only** (specs: a standby 1.5, 3, 5 and 30 seconds ahead and 30 seconds behind, healthy and with a leader cut off from its lease: no healthy leader's lease taken, no moment with two nodes acting). They do **not** for the work: whether a job is due is judged on the clock of the node which polls (`ScheduledFor <= now` in the poll, and the next time of a cron is worked out by the worker which ran the job), as before. A leader whose own clock is 30 seconds behind leads, and sends no job while it leads: every job waits until that clock reaches the job's time (measured). Keep the clocks of the nodes close (NTP) for the jobs to run on time; the election will not be harmed by a node which does not. The cron healer, which never removes a job which is due, judges that on its own clock too: a job sent by a node whose clock is ahead can look not due yet to it, and be removed while it runs. (Judging "due" on the database clock too is a change to every poll and to the specs which move the clock; it is not part of this change.) A storage with no clock of its own (in memory) uses the clock of the node (`SystemDateTime`), as before; with the default session, an Entity Framework provider other than Npgsql, SqlServer, MySql and Sqlite stops the application when it starts, with a message which names the provider (it used to use the clock of the node without saying so).

The leader measures how long it may still act with the clocks of its own node only, never against the clock of another node or of the database: the age of its lease is the larger of the time which passed on the monotonic clock and on the wall clock since just before the renewal was sent. (A monotonic clock alone is not enough: a machine which is suspended or paused, or whose wall clock is stepped by a time synchronisation, advances the wall clock and the database's clock but not the monotonic one. It happened every 30 seconds on the development machine of this library.) Taking the larger can only make a leader stop earlier.

#### What is guaranteed

At any moment at most one node acts as the leader, that is, polls, dispatches, creates cron jobs or reads the metrics, provided that:

- the database is the one the leader record is written to, and a node which cannot reach it does not lead (a leader cut off from the database stops after 80% of the lease; a standby cut off from it cannot take the lease). Reachable by one side only is covered;
- the clock of the **database host** slews and does not step: it does not jump forward by more than the margin (20% of the lease, 1 second with the defaults) during a lease. Slewing (NTP with slew, a managed database) is fine; a step of the clock of the database host is not. Measured, with the database clock stepped forward as every node reads it, one node cut off from its lease: +0.5 s and +1.5 s: no moment with two leaders; **+3 s: two leaders for 1.3 seconds**; **+5 s: a healthy leader's lease was taken (both acted for up to a second), and with the leader cut off both acted for 3.1 seconds and 25 jobs were handled twice**. (Configure the time service of the database host to slew: `chronyd` with `makestep` off after start-up, `ntpd -x`; do not run a time sync which sets the clock on a running database server.);
- no node is stopped between the moment it checks that it is the leader and the moment the job leaves it for longer than the margin (a garbage collection or a frozen virtual machine of more than a second at that instant can let one job be sent after the lease has moved; the check is made for every job just before it is sent).

What is **not** guaranteed: that a job is sent once. A job which a worker is still running when the lease moves to another node (a deploy, a partition) is sent again by the new leader, because Laters does not mark a job as sent (at least once). Make jobs which are not safe to repeat idempotent.

If the storage is down for every node, no node leads, and no job is sent, until it is back.
