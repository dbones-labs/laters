namespace Laters.ServerProcessing;

using System.Diagnostics;
using Microsoft.Extensions.Logging.Abstractions;
using Triggers;

/// <summary>
/// this is how we can run a function when a trigger is met
/// </summary>
/// <remarks>
/// the loop survives any exception from the function (or the trigger): it is logged, the loop waits for an
/// exponential back off (<see cref="ErrorDelay"/>, so a database which is down is not hammered) and carries on.
/// only the cancellation token (or <see cref="Dispose"/>, <see cref="StopAsync"/>) stops it.
/// <br />a failure which goes on is not logged every time (an hour of a database which is down would be hundreds of errors, each
/// with a stack trace): the first failure is logged as an error with its exception, then one line each
/// <see cref="DefaultSummaryInterval"/> says it is still failing, and one line says how long it lasted when it is over.
/// <br />a call which did nothing because the function was not active (a loop of the leader, called on a node which is not the
/// leader, see <c>isActive</c>) is not a success: it does not end a failure with a "works again" line, and it is not a failure.
/// </remarks>
public class ContinuousLambda : IDisposable
{
    /// <summary>
    /// the default wait after the first failure
    /// </summary>
    public static readonly TimeSpan DefaultErrorDelay = TimeSpan.FromSeconds(1);

    /// <summary>
    /// the default longest wait after a failure
    /// </summary>
    public static readonly TimeSpan DefaultMaxErrorDelay = TimeSpan.FromSeconds(30);

    /// <summary>
    /// the default time between two lines about a failure which goes on
    /// </summary>
    public static readonly TimeSpan DefaultSummaryInterval = TimeSpan.FromMinutes(1);

    /// <summary>
    /// the longest wait <c>Task.Delay</c> accepts (a little less than 49.7 days)
    /// </summary>
    const double LongestDelayInMilliseconds = uint.MaxValue - 1.0;

    readonly string _name; // for debug purposes
    readonly Func<Task> _func;
    readonly ITrigger _trigger;
    readonly ILogger _logger;
    readonly TimeSpan _errorDelay;
    readonly TimeSpan _maxErrorDelay;
    readonly TimeSpan _summaryInterval;
    readonly Func<bool>? _isActive;
    bool _initialWait;
    bool _isRunning;
    Task? _backgroundWorker;
    CancellationTokenSource? _stop;

    /// <summary>
    /// creates a lambda that will run when the trigger is met
    /// </summary>
    /// <param name="name">name of the lamabda, really used for readability</param>
    /// <param name="func">the function which will run when the trigger is invoked</param>
    /// <param name="trigger">used to trigger the passed in lambda</param>
    /// <param name="runAtStart">if to kick off when we start the the lambda, before the trigger is invoked</param>
    /// <param name="logger">where a failure of the function is logged (null: not logged)</param>
    /// <param name="errorDelay">how long to wait after the first failure, each failure in a row doubles it (default <see cref="DefaultErrorDelay"/>)</param>
    /// <param name="maxErrorDelay">the longest wait after a failure (default <see cref="DefaultMaxErrorDelay"/>); never more than about 49 days</param>
    /// <param name="summaryInterval">the time between two lines about a failure which goes on (default <see cref="DefaultSummaryInterval"/>)</param>
    /// <param name="isActive">if the function does its work now (default: always). A call made while it says no did nothing (it
    /// returns early, as a loop of the leader does on a node which is not the leader): it is not counted as having worked, so it
    /// does not log that the function "works again" after a failure</param>
    public ContinuousLambda(
        string name,
        Func<Task> func,
        ITrigger trigger,
        bool runAtStart = true,
        ILogger? logger = null,
        TimeSpan? errorDelay = null,
        TimeSpan? maxErrorDelay = null,
        TimeSpan? summaryInterval = null,
        Func<bool>? isActive = null)
    {
        _name = name;
        _func = func;
        _trigger = trigger;
        _initialWait = !runAtStart;
        _logger = logger ?? NullLogger.Instance;
        _errorDelay = errorDelay ?? DefaultErrorDelay;
        _maxErrorDelay = maxErrorDelay ?? DefaultMaxErrorDelay;
        _summaryInterval = summaryInterval ?? DefaultSummaryInterval;
        _isActive = isActive;
    }

    /// <summary>
    /// completes when the loop has stopped (cancelled or disposed), null before <see cref="Start"/>.
    /// it never faults: the loop does not stop because of a failure.
    /// </summary>
    public Task? Completion => _backgroundWorker;

    /// <summary>
    /// this will start the lambda running
    /// </summary>
    /// <param name="cancellationToken">this will stop the lambda loop</param>
    public void Start(CancellationToken cancellationToken)
    {
        _stop = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        var stop = _stop.Token;
        _isRunning = true;
        _backgroundWorker = Task.Run(async () => await Do(stop));
    }

    /// <summary>
    /// how long to wait after a failure
    /// </summary>
    /// <param name="failuresInARow">1 for the first failure</param>
    /// <param name="errorDelay">the wait after the first failure</param>
    /// <param name="maxErrorDelay">the longest wait</param>
    /// <returns>errorDelay * 2^(failuresInARow - 1), never more than maxErrorDelay, and never more than a delay can be (about 49 days)</returns>
    public static TimeSpan ErrorDelay(int failuresInARow, TimeSpan errorDelay, TimeSpan maxErrorDelay)
    {
        var first = Math.Max(errorDelay.TotalMilliseconds, 0);
        var max = Math.Max(maxErrorDelay.TotalMilliseconds, 0);
        var exponential = first * Math.Pow(2, Math.Clamp(failuresInARow, 1, 62) - 1);
        return TimeSpan.FromMilliseconds(Math.Min(Math.Min(exponential, max), LongestDelayInMilliseconds));
    }

    async Task Do(CancellationToken stop)
    {
        bool IsRunning() => _isRunning && !stop.IsCancellationRequested;
        var failuresInARow = 0;
        long failingSince = 0;
        long lastLogged = 0;

        while (IsRunning())
        {
            try
            {
                //in a rare case we actually do not want want to do this.
                if (_initialWait)
                {
                    await _trigger.Wait(stop);
                    _initialWait = false;
                }

                var active = _isActive?.Invoke() ?? true;
                await _func();
                if (active && failuresInARow > 0)
                {
                    _logger.LogInformation(
                        "{Lambda} works again after {Failures} failures in a row over {Elapsed}",
                        _name,
                        failuresInARow,
                        Stopwatch.GetElapsedTime(failingSince));
                    failuresInARow = 0;
                }

                await _trigger.Wait(stop);
            }
            catch (OperationCanceledException) when (stop.IsCancellationRequested)
            {
                //we are being shutdown, this is not a failure
                return;
            }
            catch (Exception exception)
            {
                //anything else (including a cancellation which was not ours, i.e. a http timeout) must not stop the loop,
                //if it did nothing would restart it and (on the leader) all the jobs would stop being processed.
                failuresInARow++;
                var delay = ErrorDelay(failuresInARow, _errorDelay, _maxErrorDelay);
                var now = Stopwatch.GetTimestamp();
                if (failuresInARow == 1)
                {
                    failingSince = lastLogged = now;
                    _logger.LogError(
                        exception,
                        "{Lambda} failed ({Failures} in a row), trying again in {Delay}",
                        _name,
                        failuresInARow,
                        delay);
                }
                else if (Stopwatch.GetElapsedTime(lastLogged, now) >= _summaryInterval)
                {
                    lastLogged = now;
                    _logger.LogError(
                        "{Lambda} is still failing ({Failures} in a row over {Elapsed}), trying again in {Delay}, the last error: {Error}",
                        _name,
                        failuresInARow,
                        Stopwatch.GetElapsedTime(failingSince, now),
                        delay,
                        exception.Message);
                }

                try
                {
                    await Task.Delay(delay, stop);
                }
                catch (OperationCanceledException)
                {
                    return;
                }
            }
        }
    }

    /// <summary>
    /// stop the loop and wait for it to end (a call which is running is not interrupted, the loop ends when it is done)
    /// </summary>
    /// <param name="cancellationToken">how long to wait</param>
    public async Task StopAsync(CancellationToken cancellationToken = default)
    {
        Dispose();
        if (_backgroundWorker is null) return;

        try
        {
            await _backgroundWorker.WaitAsync(cancellationToken);
        }
        catch (OperationCanceledException)
        {
            //we were not willing to wait any longer
        }
    }

    /// <summary>
    /// clean up
    /// </summary>
    public void Dispose()
    {
        if (!_isRunning) return;
        _isRunning = false;
        _stop?.Cancel();
    }
}
