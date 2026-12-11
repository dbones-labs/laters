namespace Laters.Tests.Infrastructure;

using System.Collections.Concurrent;
using Microsoft.Extensions.Logging;

/// <summary>
/// keeps what was logged, so a spec can check a failure was reported
/// </summary>
public class CapturingLogger : ILogger
{
    public ConcurrentQueue<(LogLevel Level, Exception? Exception, string Message)> Entries { get; } = new();

    public int Errors => Entries.Count(e => e.Level == LogLevel.Error);

    public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

    public bool IsEnabled(LogLevel logLevel) => true;

    public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter) =>
        Entries.Enqueue((logLevel, exception, formatter(state, exception)));
}

/// <summary>
/// a <see cref="CapturingLogger"/> for a component which asks the container for its <c>ILogger&lt;T&gt;</c>
/// </summary>
public class CapturingLogger<T> : CapturingLogger, ILogger<T>
{
}
