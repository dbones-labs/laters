namespace Laters.ServerProcessing;

using Microsoft.Extensions.Logging.Abstractions;
using Triggers;

/// <summary>
/// this is how we can run a function when a trigger is met
/// </summary>
/// <remarks>
/// the loop survives any exception from the function (or the trigger): it is logged, the loop waits for an
/// exponential back off (<see cref="ErrorDelay"/>, so a database which is down is not hammered) and carries on.
/// only the cancellation token (or <see cref="Dispose"/>) stops it.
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

    readonly string _name; // for debug purposes
    readonly Func<Task> _func;
    readonly ITrigger _trigger;
    readonly ILogger _logger;
    readonly TimeSpan _errorDelay;
    readonly TimeSpan _maxErrorDelay;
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
    /// <param name="maxErrorDelay">the longest wait after a failure (default <see cref="DefaultMaxErrorDelay"/>)</param>
    public ContinuousLambda(
        string name,
        Func<Task> func,
        ITrigger trigger,
        bool runAtStart = true,
        ILogger? logger = null,
        TimeSpan? errorDelay = null,
        TimeSpan? maxErrorDelay = null)
    {
        _name = name;
        _func = func;
        _trigger = trigger;
        _initialWait = !runAtStart;
        _logger = logger ?? NullLogger.Instance;
        _errorDelay = errorDelay ?? DefaultErrorDelay;
        _maxErrorDelay = maxErrorDelay ?? DefaultMaxErrorDelay;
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
    /// <returns>errorDelay * 2^(failuresInARow - 1), never more than maxErrorDelay</returns>
    public static TimeSpan ErrorDelay(int failuresInARow, TimeSpan errorDelay, TimeSpan maxErrorDelay)
    {
        var first = Math.Max(errorDelay.TotalMilliseconds, 0);
        var max = Math.Max(maxErrorDelay.TotalMilliseconds, 0);
        var exponential = first * Math.Pow(2, Math.Clamp(failuresInARow, 1, 62) - 1);
        return TimeSpan.FromMilliseconds(Math.Min(exponential, max));
    }

    async Task Do(CancellationToken stop)
    {
        bool IsRunning() => _isRunning && !stop.IsCancellationRequested;
        var failuresInARow = 0;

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

                await _func();
                failuresInARow = 0;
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
                _logger.LogError(
                    exception,
                    "{Lambda} failed ({Failures} in a row), trying again in {Delay}",
                    _name,
                    failuresInARow,
                    delay);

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
    /// clean up
    /// </summary>
    public void Dispose()
    {
        if (!_isRunning) return;
        _isRunning = false;
        _stop?.Cancel();
    }
}
