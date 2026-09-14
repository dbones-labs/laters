namespace Laters.ServerProcessing.Engine;

using Triggers;

/// <summary>
/// this is to control the reader
/// </summary>
public class CandidatePopulateTrigger : ITrigger
{
    readonly ILogger _logger;
    readonly TimeSpan _waitTime;
    volatile FetchStrategy _fetchStrategy;
    volatile bool _firstRun = true;
    readonly TimeTrigger _firstWaitTrigger;
    readonly object _notificationLock = new();
    TaskCompletionSource _notification = CreateNotification();

    public CandidatePopulateTrigger(TimeSpan waitTime, ILogger logger)
    {
        _logger = logger;
        _waitTime = waitTime;
        _firstWaitTrigger = new TimeTrigger(TimeSpan.FromMilliseconds(250));
    }
    
    public async Task Wait(CancellationToken cancellationToken)
    {
        if (_firstRun)
        {
            _logger.LogDebug("using {Waiter}", _firstWaitTrigger.GetType());
            await _firstWaitTrigger.Wait(cancellationToken);
            return;
        }

        if (_fetchStrategy == FetchStrategy.Continue)
        {
            return;
        }

        TaskCompletionSource notification;
        lock (_notificationLock)
        {
            notification = _notification;
        }

        _logger.LogDebug("waiting for a database notification or the polling timeout");
        using var timeoutCancellation = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        var timeout = Task.Delay(_waitTime, timeoutCancellation.Token);
        await Task.WhenAny(notification.Task, timeout);
        await timeoutCancellation.CancelAsync();
        cancellationToken.ThrowIfCancellationRequested();
        lock (_notificationLock)
        {
            if (ReferenceEquals(_notification, notification))
            {
                _notification = CreateNotification();
            }
        }

        _logger.LogDebug("Lets gooo!");
    }

    /// <summary>
    /// Wakes the candidate population loop before its polling timeout.
    /// </summary>
    public void Notify()
    {
        lock (_notificationLock)
        {
            _notification.TrySetResult();
        }
    }


    public void SetWhenToFetch(FetchStrategy fetchStrategy)
    {
        _firstRun = false;
        _fetchStrategy = fetchStrategy;
    }

    static TaskCompletionSource CreateNotification() =>
        new(TaskCreationOptions.RunContinuationsAsynchronously);
}

public enum FetchStrategy
{
    Wait,
    Continue
}
