namespace Laters.Data.Postgres.Notification;

/// <summary>
/// Wakes the candidate population loop a short time after a notification, instead of immediately.
/// </summary>
/// <remarks>
/// A notification is raised by the primary as soon as the job is inserted. When jobs are read from a
/// streaming replica, the replica may not have replayed that insert yet, so an immediate scan finds
/// nothing and the job waits for the next poll. A small delay gives the replica time to catch up.
/// Notifications which arrive while a wake is pending are folded into one further wake, so a burst
/// of inserts costs at most two scans and the last insert still gets the full delay.
/// </remarks>
internal sealed class DelayedWake
{
    readonly TimeSpan _delay;
    readonly Action _wake;
    readonly object _lock = new();

    bool _pending;
    bool _again;

    public DelayedWake(int delayMilliseconds, Action wake)
    {
        _delay = TimeSpan.FromMilliseconds(delayMilliseconds);
        _wake = wake;
    }

    /// <summary>
    /// Requests a wake. With no delay configured the wake happens before this returns.
    /// </summary>
    public void Request(CancellationToken cancellationToken)
    {
        if (_delay <= TimeSpan.Zero)
        {
            _wake();
            return;
        }

        lock (_lock)
        {
            if (_pending)
            {
                _again = true;
                return;
            }

            _pending = true;
        }

        _ = Run(cancellationToken);
    }

    async Task Run(CancellationToken cancellationToken)
    {
        try
        {
            while (true)
            {
                await Task.Delay(_delay, cancellationToken);
                _wake();

                lock (_lock)
                {
                    if (!_again)
                    {
                        _pending = false;
                        return;
                    }

                    _again = false;
                }
            }
        }
        catch (OperationCanceledException)
        {
            // the listener is stopping (shutdown or lost leadership); polling carries on as the fallback
            lock (_lock)
            {
                _pending = false;
                _again = false;
            }
        }
    }
}
