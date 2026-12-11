namespace Laters.Tests.Storage;

using System.Reflection;
using Laters.Configuration;
using Laters.Data.Marten;
using Laters.Tests.Infrastructure;
using Machine.Specifications;
using Marten;
using Marten.Storage;
using Microsoft.Extensions.DependencyInjection;
using PowerAssert;

/// <summary>
/// the application may have Marten read from a standby (<c>MultiHostSettings.ReadSessionPreference</c>, as Hookd has outside of
/// development): the job gauges are a read, they must be read on the connection Marten gives its read sessions
/// (<c>ConnectionUsage.Read</c>, which is what the read preference applies to). The gauge query was read on the connection of the
/// store without a usage, which is the primary's: the queries it replaced ran on a standby.
/// <br />The spec watches which usage the gauge query asks the database of the query session for. (That Marten gives a standby
/// for <c>Read</c> and the primary for the other was shown against a server with two hosts, see the notes; there is only one
/// server here.)
/// </summary>
[Tags("correctness")]
[Subject("telemetry")]
class When_reading_the_metrics_with_a_read_preference
{
    static DefaultTestServer _testServer = null!;
    static readonly List<ConnectionUsage?> _connections = new();

    /// <summary>
    /// passes every call on to the real object, and hands out the same kind of proxy for the Marten objects it returns
    /// </summary>
    public class Spy : DispatchProxy
    {
        object _target = null!;
        List<ConnectionUsage?> _log = null!;

        public static T Wrap<T>(T target, List<ConnectionUsage?> log) where T : class
        {
            var proxy = Create<T, Spy>();
            var spy = (Spy)(object)proxy;
            spy._target = target;
            spy._log = log;
            return proxy;
        }

        protected override object? Invoke(MethodInfo? method, object?[]? args)
        {
            if (method!.Name == nameof(IMartenDatabase.CreateConnection) && method.DeclaringType == typeof(IMartenDatabase))
            {
                lock (_log) _log.Add(args is { Length: > 0 } && args[0] is ConnectionUsage usage ? usage : null);
            }

            object? result;
            try
            {
                result = method.Invoke(_target, args);
            }
            catch (TargetInvocationException exception)
            {
                throw exception.InnerException!;
            }

            //(by what the member says it returns: the real objects are more than one of these)
            if (result is null) return null;
            if (method.ReturnType == typeof(IMartenDatabase)) return Wrap((IMartenDatabase)result, _log);
            if (method.ReturnType == typeof(IMartenStorage)) return Wrap((IMartenStorage)result, _log);
            if (method.ReturnType == typeof(IDocumentStore)) return Wrap((IDocumentStore)result, _log);
            return result;
        }
    }

    Establish context = async () =>
    {
        _testServer = new DefaultTestServer(role: Roles.Worker);
        await _testServer.Setup();
    };

    Because of = async () =>
    {
        await _testServer.InScope(async services =>
        {
            var store = services.GetRequiredService<IDocumentStore>();
            await using var querySession = store.QuerySession();
            var spied = Spy.Wrap<IQuerySession>(querySession, _connections);
            await new TelemetrySession(spied).GetJobCounts();
        });
    };

    It should_open_the_connection_for_the_gauge_query_on_the_database_of_the_query_session = () =>
        PAssert.IsTrue(() => _connections.Count == 1);

    It should_open_it_for_reading = () =>
        PAssert.IsTrue(() => _connections.All(x => x == ConnectionUsage.Read));

    Cleanup after = () => _testServer?.Dispose();
}
